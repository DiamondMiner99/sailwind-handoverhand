using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// The rope the player is holding. A left click on a sail rope's tail where it is drawn (its hung coil, the rope on the
    /// deck, its heap: Tails.AimedRope) takes hold of it, and the winch keeps its stock controls, mouse or keyboard. With no
    /// tails to take hold of (turned off, or stood down by a fault) and the winch controls on mouse, a click on the winch
    /// takes hold instead of locking the view (WinchPatches.OnActivatePrefix). The hand is a point in front of the view,
    /// moved by looking and walking. The rope runs from where it leaves the deck to the hand: the hand moving away from
    /// that point hauls rope in (a rope with no tail drawn slowed by the load), and moving toward it lets rope out. Letting go of the button makes the
    /// rope fast. Right click lets the rope out: a halyard runs on the sail's weight, and a sheet or brace is fed out by
    /// hand, or runs faster once the wind pulls it. The mouse wheel hauls rope in through the hands or lets it out, the
    /// hand kept still (ScrollHaul), and a key held hauls it in the same way at a steady pace (KeyHaul).
    ///
    /// Only the mouse pointer takes hold, and there is one of those, so there is at most one hold. Hauling runs from the
    /// held winch's own Update (WinchPatches.UpdatePrefix), in the frame slot of the stock input chain it replaces. The
    /// runner also checks the hold every frame, for the frames where that winch's Update does not run at all.
    /// </summary>
    internal static class Grip
    {
        // A hold that starts further out than MaxWalkDistance (a belay point well away from its winch) can still travel
        // this far before it lets go.
        private const float MinStroke = 0.5f;
        // Hand travel past the slack on a rope that gives no more (all the way in, or held by its sail's other sheet or
        // brace) before the hand lets go of it.
        private const float TautLetGo = 0.5f;
        // The same for a rope taken where it lies (its tail drawn): it goes taut from the winch to the hand, its most
        // from where it is held, and walking on this far past that lets go.
        private const float TautLetGoFromRope = 1f;
        // A rope taken where it lies comes in as fast as the hand goes, up to this many meters a second, so it keeps up
        // with walking, and never more than MostRangePerSecond of its range a second, so a fast sweep of the view still
        // moves a short rope's sail over a few frames.
        private const float HandFeedSpeed = 10f;
        private const float MostRangePerSecond = 2f;
        // A rope taken hold of where it lies slips from the hand once walking has taken the hand this far past its end
        // (_gap).
        private const float EndSlip = 0.5f;
        // How near a rope's length (currentLength) to where its end is at the hand counts as there (Drive's run stop).
        private const float AtEndLength = 1e-4f;
        // Hand movement smaller than this either way is play in the rope, not hauling, so boat roll and a steady hand do
        // not work the rope in and out.
        private const float Play = 0.05f;
        // The most hand travel past what moved the rope that is kept as slack, beyond Play.
        private const float MaxSlack = 0.15f;
        // A rope with no tail drawn never moves faster than this many times the stock winch's top speed from the hand
        // (one taken where it lies, HandFeedSpeed), so a fast sweep of the view moves the sail's limits over a few frames. It catches up over the next frames, for at most MaxFeedLag
        // of hand travel.
        private const float FeedRateOfStock = 4f;
        private const float MaxFeedLag = 0.5f;
        // Strokes kept for undoing (_strokes). Past this the oldest two are merged.
        private const int MaxStrokes = 32;
        // Right click lets the rope run up to this many times the stock winch's top speed. Shift on the winch runs at
        // WinchQuickRelease (the game's own 2).
        private const float RunRateOfStock = 5f;
        // A halyard runs at this share of HalyardDropSpeed in a strong wind (HalyardStrongWind, in the same units as
        // RunPullThreshold) and above, and proportionally between.
        private const float HalyardWindDrag = 0.66f;
        private const float HalyardStrongWind = 12f;
        // Smoothing for the stock audio input. Hand movement arrives in bursts, frame to frame.
        private const float AudioResponse = 12f;
        // Each hold's hand and rope totals go to the log for this many holds a session, for tuning.
        private const int LoggedHolds = 30;

        private static bool _active;
        // Taken hold of on the rope where it lies (Tails), rather than by a click on the winch with the controls on mouse.
        private static bool _fromRope;
        // Taken hold of where it lay in curves along the deck, the rope between the winch and the hand is loose: the hand
        // takes it up before it hauls, and coming back toward the winch only makes it looser (Drive). A rope run out with
        // right click takes it up too, the winch drawing it in before any passes through the hand. Once it is taut,
        // hauling is as usual.
        // A rope taken where it lies is held at one place: carried back toward the winch when no rope goes out with
        // the hand (it is all the way out, nothing pulls it out, or the hand outruns it), it goes loose too, and lies on
        // the deck between the winch and the hand (Tails) until the hand has taken it up again.
        private static bool _loose;
        // How much of the loose rope is not drawn as loose (Loose): the hand's own play for a hold begun loose, and for
        // one gone loose the slack it had by then, so the rope does not sag all at once.
        private static float _looseHid = Play;
        private static GPButtonRopeWinch _winch;
        private static RopeController _rope;
        // The main sheet's sail. RopeControllerSailAngle only refreshes currentResistance when its length changes, so
        // its load is read from the sail instead.
        private static Sail _sheetSail;
        private static GoPointer _pointer;
        private static Collider _collider;
        // HandReach as it was when the hold started. A change mid-hold would jump the hand and move the rope.
        private static float _handReach;
        private static float _travelMeters;
        private static float _startDistance;
        // Where the hand last moved the rope, as a distance from the belay point. The hand moves the rope only once it
        // gets more than Play past this either way.
        private static float _ref;
        private static float _audioInput;
        // The pointer whose current button press took hold. Kept after the hold ends, until the button is up, so a
        // carried item is not dropped or thrown by that press (WinchPatches.PointerLateUpdatePrefix).
        private static GoPointer _pressPointer;
        // The pointer whose right click was down while it held a rope; that press stays the rope's until it comes up.
        private static GoPointer _rightPointer;
        // Right click only runs the rope once it has been up during this hold.
        private static bool _runArmed;
        // Until when a rope taken where it lies counts as pulled out round its winch (Drive's inward step): PullHold past
        // the last frame something pulled it, so a lull of a moment does not turn it loose while it is being eased.
        private static float _pulledUntil = -100f;
        private const float PullHold = 0.75f;
        // Hand travel that moved rope and has not been given back, newest last: hand meters (x) and the load factor it
        // moved rope at (y). All of it goes the same way, _strokeSign (+1 hauling, -1 letting out). Hand travel the other
        // way undoes the newest first at its own load factor, so a hand moving out and back ends where it started even
        // when the load changed in between (HandToRope).
        private static readonly List<Vector2> _strokes = new List<Vector2>();
        private static float _strokeSign;
        // A brace or jib sheet that right click cast off while nothing pulled it, and its winch. It stays loose after it
        // is let go, until it is taken hold of again, and the other brace or sheet of its sail drags it out when hauled
        // (CastOffPartner).
        private static RopeController _castOff;
        private static GPButtonRopeWinch _castOffWinch;
        // The cast off rope's length when this mod last set it. Shorter than that means someone hauled it in (the stock
        // winch, a crewmate), which makes it fast.
        private static float _castOffLength;

        private static float _lastReach;
        // Meters of rope through the hands this session, in as positive (HandOverHandApi), and whether right click is
        // letting the rope out this frame.
        private static float _through;
        private static bool _running;
        // Whether right click ran the rope last frame; whether the sail pulled the rope when that run began, lately or
        // then (Drive).
        private static bool _runOn, _runPulled, _runKeeps;
        // Whether the game's ship camera was on at the last frame of the hold. Player Model's follow view runs on it and
        // moves the pointer, and the hand with it, when it comes on or goes off.
        private static bool _cameraOn;
        // How far past the usual let-go distance the hand was put by the last camera switch, so that switch does not let
        // go. Worked out again at each switch, never added up, so switching back and forth cannot stretch the reach.
        private static float _cameraReachBonus;
        // How far the player has walked on past the slack on a rope that gave no more (TautLetGo). Only walking counts,
        // so looking around, up at the sail for one, never lets go. Taken back first when the player comes back, and
        // cleared when the rope moves.
        private static float _strain;
        // The player's body's distance from the belay point at the last frame, for _strain.
        private static float _lastBody;
        private static float _handOut;
        private static float _handIn;
        private static float _metersIn;
        private static float _metersOut;
        private static float _metersRun;
        // Rope through the hands by the mouse wheel this hold (ScrollHaul), either way, for the log.
        private static float _metersScroll;
        // The same by the haul key (KeyHaul), in only.
        private static float _metersKey;
        private static float _loadSeen;
        private static float _pullSeen;
        private static int _holdsLogged;

        internal static bool Active => _active;

        // Whether this hold goes by the rope's end (a rope taken where it lies, its tail drawn as it was taken): it stays
        // the same for the whole hold.
        private static bool _endKnown;
        // For a rope taken where it lies, where the hand holds it along the rope is where it holds it from the belay
        // (_ref): it moves with every bit of hand travel that moves rope, and with the hand sliding along the rope (slack
        // past MaxSlack, travel the feed cap cannot take, rope run out with right click through a moving hand), so a hand
        // walking on past a rope gone taut reaches its end (EndGap).
        // How far past the end the hand counts as, for letting go: EndGap, less the hand's slides along the rope that
        // were not walking. Each frame the hand's slide (_ref's change, less the rope this hold moved) counts only as far
        // as the player walked the same way, as the strain does, so turning the view, the boat's roll and camera
        // switches move it neither way; rope moved by anything else (another player, a change of TravelScale, which
        // _endBonus takes back off) counts in full, as the rope is drawn.
        private static float _gap;
        // How far short of the hand the held rope is drawn (RopeHand): while the player walks on past a rope gone taut
        // (_strain above 0), as far as the hand is past where it went taut (_tautAt, from the belay), at once; back to
        // the hand at ShortBySpeed when that is over, so it never jumps.
        private static float _shortBy;
        private static float _tautAt;
        internal static float ShortBy => _active ? _shortBy : 0f;
        // When the rope last went taut (Time.time) and how fast the player was walking then (meters a second), for the
        // quiver it is drawn with (Tails); not again within TautAgain seconds, so stepping back and forth at its most
        // does not keep it shaking.
        private static float _tautTime = -100f;
        private static float _tautSpeed;
        private const float TautAgain = 0.6f;
        /// <summary>Seconds since the held rope last went taut in this hold, or below 0 with no hold.</summary>
        internal static float TautAge => _active ? Time.time - _tautTime : -1f;
        internal static float TautSpeed => _tautSpeed;
        private const float ShortBySpeed = 6f;
        // _ref and the tail as the last frame left them.
        private static float _refSeen;
        private static float _tailSeen;
        // How far past its end the hand was when it took hold (Tails.HoldGive, the hand being in front of the eyes), and
        // changes of the tail's travel (TravelScale) since, which change the tail with no rope moving: the end goes by
        // that much further out.
        private static float _endBonus;
        // How far past the rope's end the last camera switch (Player Model's follow view) put the hand, worked out again
        // at each switch: the end goes by that much further out, so right click can still run the rope there.
        private static float _cameraEnd;
        // The tail's travel (RopeMeters) the last frame.
        private static float _tailTravelSeen;
        // Walking away from the winch with the rope taut and coming in: the share of their speed the player keeps
        // (LoadFactor), the way away from the winch in the space the player walks in, and the frame it was worked out
        // (WalkSlowing, for WalkPatches).
        private static float _walkShare = 1f;
        private static Vector3 _walkAway;
        private static int _walkFrame = -10;
        // Rope pulled in standing follows the hand no slower than this (meters a second), however heavy the load.
        private const float LeastHandFeed = 0.3f;
        // Walking on against a rope that gives no more, the player keeps this share of their speed until their grip goes
        // (TautLetGo, TautLetGoFromRope).
        private const float StrainCrawl = 0.3f;

        // One click of the mouse wheel as the game reads it (GameInput.GetScrollAxis: its "Mouse ScrollWheel" axis, at the
        // sensitivity of 0.1 the game ships with).
        private const float WheelClick = 0.1f;
        // Rope the wheel has asked for and the rope has not yet given (ScrollHaul), in meters of hand rope, in as positive.
        // It comes at the pace of hauling hand over hand (HaulSpeed), so the rest waits, up to ScrollWaitMost (or one click if
        // that is more), and the rope stops soon after the wheel does.
        private static float _scrollWait;
        private const float ScrollWaitMost = 0.3f;
        // Reading the wheel faulted (ReadWheel): it is left alone for the rest of the session.
        private static bool _wheelFailed;

        /// <summary>
        /// Whether the player's walk away from the winch is slowed now (a hold this frame or the last, WalkLoad), to share
        /// of its speed, away being the way from the winch in the space the player walks in.
        /// </summary>
        internal static bool WalkSlowing(out float share, out Vector3 away)
        {
            share = _walkShare;
            away = _walkAway;
            return _active && Time.frameCount - _walkFrame <= 1 && share < 0.999f && away.sqrMagnitude > 0.5f;
        }

        /// <summary>
        /// The way from the rope's belay to the player, level, in the space the player walks in: aboard, the copy of the boat
        /// the game walks the player on (only aboard the rope's own boat); otherwise the world.
        /// </summary>
        private static bool TryWalkAway(RopeController rope, out Vector3 away)
        {
            away = Vector3.zero;
            CharacterController cc = Refs.charController;
            PlayerControllerMirror mirror = Refs.observerMirror;
            if (cc == null || mirror == null || rope == null) return false;
            Transform visual = mirror.transform.parent, walk = cc.transform.parent;
            Vector3 body = mirror.transform.position, belay = BelayPoint();
            if (visual != null && walk != null && visual != walk)
            {
                if (!rope.transform.IsChildOf(visual)) return false;
                Vector3 local = visual.InverseTransformPoint(body) - visual.InverseTransformPoint(belay);
                local.y = 0f;
                away = walk.TransformDirection(local);
                away = Vector3.ProjectOnPlane(away, walk.up);
            }
            else away = Vector3.ProjectOnPlane(body - belay, Vector3.up);
            if (away.sqrMagnitude < 1e-6f) return false;
            away.Normalize();
            return true;
        }

        /// <summary>How far past the rope's end the hand holds it, its tail this long (below 0 short of it).</summary>
        private static float EndGap(float tail)
        {
            return _ref - tail - _endBonus - _cameraEnd;
        }

        /// <summary>
        /// How much rope is past the winch (its tail), as Tails draws it (Tails.TailFor, with its travel of the moment,
        /// RopeMeters).
        /// </summary>
        private static float HeldTail(float tailTravel)
        {
            return Tails.TailFor(_rope.currentLength, tailTravel);
        }

        /// <summary>
        /// How far from the belay the hand can get before it lets go (without a camera switch's allowance): for a hold
        /// taken by clicking its winch (no tail to measure), MaxWalkDistance, or MinStroke past where the hold started. A
        /// rope taken where it lies has none: it goes as far as the rope reaches from where it is held, then goes taut and
        /// lets go once strained, or past its end (Drive).
        /// </summary>
        private static float UsualLimit()
        {
            return _endKnown ? float.MaxValue : Mathf.Max(Plugin.MaxWalkDistance.Value, _startDistance + MinStroke);
        }

        /// <summary>
        /// How much rope lies loose between the winch and the hand of the hold (see _loose), coming down to 0 as it goes
        /// taut (Drive), so the rope drawn sagging comes straight smoothly.
        /// </summary>
        internal static float Loose => _active && _loose ? Mathf.Max(0f, _ref - _looseHid - _lastReach) : 0f;

        // The press that just took hold of a rope lying in front of something the pointer is on: for that frame the pointer
        // is on nothing, so the press does not click it too (WinchPatches.PointerPressPrefix).
        private static GoPointer _suppressPointer;
        private static int _suppressFrame = -1;

        internal static void SuppressPress(GoPointer pointer)
        {
            _suppressPointer = pointer;
            _suppressFrame = Time.frameCount;
        }

        internal static bool Suppresses(GoPointer pointer)
        {
            return _suppressFrame == Time.frameCount && pointer != null && ReferenceEquals(pointer, _suppressPointer);
        }
        internal static GPButtonRopeWinch Winch => _winch;
        internal static GoPointer Pointer => _pointer;

        internal static bool Holds(GPButtonRopeWinch winch) => _active && ReferenceEquals(winch, _winch);

        // The held rope has been pulled tight: it came in, went out by the sail's pull, or was pulled on giving no more,
        // since it was taken hold of or last lay loose. Rope fed out by hand with nothing pulling it does not tighten it.
        private static bool _tight;

        /// <summary>Whether the rope held has been pulled tight from its winch to the hand (a lamp hook's run, Tails.EaseLead).</summary>
        internal static bool Tight => _active && _tight && !_loose;

        /// <summary>
        /// Whether this pointer's right click belongs to a rope: while it holds one with the button down, and after that
        /// for the rest of any right click press that was down during the hold, so letting go of the rope mid-press does
        /// not hand that press to the carried item (drinking, eating).
        /// </summary>
        internal static bool OwnsRightClick(GoPointer pointer)
        {
            bool rightDown = GameInput.GetKey(InputName.Activate);
            if (_active && ReferenceEquals(pointer, _pointer) && GameInput.GetKey(InputName.PickUp))
            {
                _rightPointer = rightDown ? pointer : null;
                return true;
            }
            if (_rightPointer != null && ReferenceEquals(pointer, _rightPointer) && rightDown && !Faults.StoodDown) return true;
            if (ReferenceEquals(pointer, _rightPointer)) _rightPointer = null;
            return false;
        }

        internal static bool CanTakeHold(GPButtonRopeWinch winch, GoPointer pointer)
        {
            if (!Plugin.Enabled.Value || Faults.StoodDown) return false;
            if (winch == null || pointer == null || pointer.type != GoPointer.PointerType.crosshairMouse) return false;
            if (Faults.IsStock(winch)) return false;
            RopeController rope = winch.rope;
            if (rope == null || rope is RopeControllerAnchor || rope is RopeControllerSteeringWheel) return false;
            if (winch.IsStickyClicked()) return false;
            if (!WinchAccess.Purchased(winch)) return false;
            // Without the guard, letting go while carrying an item would drop or throw it.
            if (!WinchPatches.DropGuarded && pointer.GetHeldItem() != null) return false;
            // Taken only in first person; once held, it is kept in the ship camera and the follow view (StillAllowed).
            if (BoatCamera.on) return false;
            return !Blocked();
        }

        /// <summary>
        /// True from the press that took hold until the LateUpdate after its button comes up, including the frame of
        /// GetKeyUp, which is the one GoPointer drops a carried item on.
        /// </summary>
        internal static bool OwnsPress(GoPointer pointer)
        {
            if (_pressPointer == null || !ReferenceEquals(pointer, _pressPointer)) return false;
            if (!Faults.StoodDown && (GameInput.GetKey(InputName.PickUp) || GameInput.GetKeyUp(InputName.PickUp))) return true;
            _pressPointer = null;
            return false;
        }

        internal static void ForgetPress()
        {
            _pressPointer = null;
            _rightPointer = null;
        }

        /// <summary>Things that end a hold, and that keep one from starting (or a coil, Tails).</summary>
        internal static bool IsBlocked() => Blocked();

        private static bool Blocked()
        {
            return GameState.inCursorMenu
                || Time.timeScale <= 0f
                || GameState.sleeping
                || GameState.inBed != null
                || PlayerSwimming.swimming
                || GameState.currentShipyard != null
                || GameState.currentlyLoading;
        }

        /// <summary>
        /// Takes hold of a winch's rope where it lies (Tails). The winch is clicked as the pointer clicks what it takes hold
        /// of, so the rope's texture runs as it is hauled (UpdateMaterial), once the hold is taken, so a fault taking hold
        /// leaves it as it was; letting go unclicks it (End).
        /// </summary>
        internal static void BeginFromRope(GPButtonRopeWinch winch, GoPointer pointer, float ropeTo)
        {
            Begin(winch, pointer, true, ropeTo);
            if (_active && ReferenceEquals(_winch, winch) && !winch.IsCliked()) winch.Click(pointer.movement);
        }

        /// <param name="ropeTo">
        /// How much rope runs from the winch to where it was taken hold of, as it lay (Tails.AimedRope); what of it is more
        /// than straight from the winch to the hand lies loose. 0 for none.
        /// </param>
        internal static void Begin(GPButtonRopeWinch winch, GoPointer pointer, bool fromRope, float ropeTo = 0f)
        {
            if (_active)
            {
                _endWhy = "took hold of another rope";
                End(false);
            }
            _fromRope = fromRope;
            _rope = winch.rope;
            // Taking hold of a cast off rope makes it fast again.
            if (ReferenceEquals(_castOff, _rope)) ForgetCastOff();
            _sheetSail = _rope is RopeControllerSailAngle sheet && sheet.sailHinge != null ? sheet.sailHinge.GetComponent<Sail>() : null;
            _pointer = pointer;
            _collider = winch.GetComponent<Collider>();
            _handReach = Plugin.HandReach.Value;
            _travelMeters = RopeTravel.Meters(_rope);
            _startDistance = Vector3.Distance(Tails.Belay(winch, _rope), HandPosition());
            // The hand holds the rope that much further along it than straight from the winch, no more than the hand can
            // take up before it lets go (Drive's limit), or for a rope taken where it lies, than reaches its end.
            float loose = float.IsNaN(ropeTo) || float.IsInfinity(ropeTo) || ropeTo <= 0f ? 0f : ropeTo - _startDistance;
            _endKnown = fromRope && Tails.Drawn(winch);
            _endBonus = 0f;
            _cameraEnd = 0f;
            _tailTravelSeen = _endKnown ? Mathf.Max(0.1f, _travelMeters * Plugin.TravelScale.Value) : 0f;
            float tailAt = _endKnown ? HeldTail(_tailTravelSeen) : 0f;
            float most = _endKnown ? Mathf.Max(0f, tailAt - _startDistance)
                : Mathf.Max(0f, UsualLimit() - _startDistance - MinStroke);
            loose = Mathf.Clamp(loose, 0f, most);
            _ref = _startDistance + loose;
            if (_endKnown) _endBonus = Mathf.Max(0f, EndGap(tailAt));
            _gap = _endKnown ? EndGap(tailAt) : 0f;
            _refSeen = _ref;
            _tailSeen = tailAt;
            _shortBy = 0f;
            _tautTime = -100f;
            _loose = loose > Play;
            _looseHid = Play;
            _lastReach = _startDistance;
            _strokes.Clear();
            _cameraOn = BoatCamera.on;
            _cameraReachBonus = 0f;
            _strain = 0f;
            _lastBody = Vector3.Distance(Tails.Belay(winch, _rope), BodyPosition());
            _running = false;
            _tight = false;
            _runArmed = !GameInput.GetKey(InputName.Activate);
            _pulledUntil = -100f;
            _audioInput = 0f;
            _handOut = _handIn = _metersIn = _metersOut = _metersRun = _metersScroll = _metersKey = _loadSeen = _pullSeen = 0f;
            _scrollWait = 0f;
            _endWhy = null;
            _lead = Tails.LeadOf(winch);
            _winch = winch;
            _active = true;
            _pressPointer = pointer;
            HandRope.Show(_rope);
            Tails.TookHold(winch);
            // The stock OnActivate plays this on every click, and it is skipped along with the view lock.
            if (UISoundPlayer.instance != null) UISoundPlayer.instance.PlayUISound(UISounds.winchClick, 0.33f, 0.85f);
        }

        private static Vector3 HandPosition()
        {
            Transform view = _pointer.transform;
            return view.position + view.forward * _handReach;
        }

        /// <summary>
        /// Where the held rope is held from: its winch's belay, or the lamp hook it is led to (Tails.Belay), which a rope
        /// led there is hauled from.
        /// </summary>
        private static Vector3 BelayPoint()
        {
            return Tails.Belay(_winch, _rope);
        }

        // The lamp hook the held rope was led to when the hold started (Tails.LeadOf); the hold ends if that changes.
        private static object _lead;

        /// <summary>
        /// Where the player's body is: the game's player mirror, which moves with walking and not with the view or Player
        /// Model's follow camera. The pointer when there is no mirror.
        /// </summary>
        private static Vector3 BodyPosition()
        {
            PlayerControllerMirror body = Refs.observerMirror;
            return body != null ? body.transform.position : _pointer.transform.position;
        }

        internal static bool StillAllowed()
        {
            if (!_active) return false;
            _endWhy = "mod off";
            if (!Plugin.Enabled.Value || Faults.StoodDown) return false;
            // Held by a click on the winch: only while that is how the winch is worked.
            _endWhy = "winch controls changed";
            if (!_fromRope && !Settings.winchesWithMouse) return false;
            _endWhy = "winch gone or hidden";
            if (_winch == null || !_winch.isActiveAndEnabled) return false;
            // ShowWinch(false) hides a winch by switching its renderers and collider off.
            if (_collider != null && !_collider.enabled) return false;
            if (_rope == null || !ReferenceEquals(_winch.rope, _rope)) return false;
            if (_pointer == null) return false;
            _endWhy = "boat not bought";
            if (!WinchAccess.Purchased(_winch)) return false;
            // Led to a lamp hook, or from one, since the hold started: it is hauled from somewhere else now.
            _endWhy = "lead changed";
            if (!ReferenceEquals(Tails.LeadOf(_winch), _lead)) return false;
            _endWhy = BlockedWhy();
            if (_endWhy != null) return false;
            // The release normally arrives as OnUnactivate, but GoPointer skips that while a menu is open or the ship
            // camera is on (Player Model's follow view), so the button itself is the backstop.
            bool held = GameInput.GetKey(InputName.PickUp);
            _endWhy = held ? null : "button up";
            return held;
        }

        // Why the hold is ending, for its line in the log (LogHold): set by StillAllowed, Drive's let go, or a release.
        private static string _endWhy;

        /// <summary>What of Blocked ends a hold now, or null.</summary>
        private static string BlockedWhy()
        {
            if (GameState.inCursorMenu) return "menu open";
            if (Time.timeScale <= 0f) return "paused";
            if (GameState.sleeping || GameState.inBed != null) return "sleeping or in bed";
            if (PlayerSwimming.swimming) return "in the water";
            if (GameState.currentShipyard != null) return "shipyard";
            if (GameState.currentlyLoading) return "loading";
            return null;
        }

        /// <summary>A release of the button that took hold (OnUnactivate), for the log.</summary>
        internal static void Released()
        {
            _endWhy = "released";
        }

        /// <summary>
        /// One frame of the held rope, in place of the stock input chain (LimitInput through SendLengthToRope).
        /// </summary>
        internal static void Drive(float dt)
        {
            if (dt <= 0f) return;
            GPButtonRopeWinch winch = _winch;
            RopeController rope = _rope;
            ReadWheel();

            // From the winch, or the lamp hook its rope is led to (Tails.Belay).
            Vector3 belayAt = BelayPoint();
            float distance = Vector3.Distance(belayAt, HandPosition());
            float bodyDistance = Vector3.Distance(belayAt, BodyPosition());
            float walked = bodyDistance - _lastBody;
            _lastBody = bodyDistance;
            // Rope tails turned off mid hold (or standing down): a rope with no tail drawn, from here on, its limit
            // (UsualLimit) as far as the hand is now and any rope lying loose if that is further, as a camera switch does,
            // so the change does not let go. A tail only hidden for a while (out of sight) keeps going by its end.
            if (_endKnown && !Tails.HoldsFromRope())
            {
                _endKnown = false;
                // Strained against the longer limit of a rope taken where it lies: started again against this one.
                _strain = 0f;
                float looseHad = _loose ? Mathf.Max(0f, _ref - distance) : 0f;
                _cameraReachBonus = Mathf.Max(0f, distance + looseHad + MinStroke - UsualLimit());
            }
            float travel = Mathf.Max(0.1f, _travelMeters * Plugin.TravelScale.Value);
            // The tail goes by the same travel as the hauling, so rope comes in and the tail grows together.
            float tailTravel = _endKnown ? travel : 0f;
            float tail = _endKnown ? HeldTail(tailTravel) : 0f;
            if (_endKnown)
            {
                float bonusWas = _endBonus;
                if (tailTravel != _tailTravelSeen)
                {
                    _endBonus += HeldTail(_tailTravelSeen) - tail;
                    _tailTravelSeen = tailTravel;
                }
                // Rope moved since the last frame by something else counts in full (_gap).
                _gap -= (tail - _tailSeen) + (_endBonus - bonusWas);
            }
            if (BoatCamera.on != _cameraOn)
            {
                // Player Model's follow view came on or went off and moved the pointer, and the hand with it. The hold
                // starts over from where the hand is now, so the switch moves no rope and does not let go; rope lying
                // loose stays as loose.
                _cameraOn = BoatCamera.on;
                float looseNow = _loose ? Mathf.Max(0f, _ref - _lastReach) : 0f;
                // A rope taken where it lies keeps what lies loose, no more than reaches its end (as Begin); the hand's
                // jump is not walking, so it does not count toward letting go (_gap).
                if (_endKnown) looseNow = Mathf.Min(looseNow, Mathf.Max(0f, tail + _endBonus - distance));
                float usual = UsualLimit();
                _cameraReachBonus = Mathf.Max(0f, distance + MinStroke - usual);
                // A hold taken by clicking its winch: still no more loose than the hand can take up before it lets go
                // from where it is now.
                if (!_endKnown) looseNow = Mathf.Min(looseNow, Mathf.Max(0f, usual + _cameraReachBonus - distance - MinStroke));
                _loose = looseNow > Play;
                // As much of it not drawn as before, so the rope does not sag further at the switch.
                if (!_loose) _looseHid = Play;
                _ref = distance + looseNow;
                _lastReach = distance;
                if (_endKnown)
                {
                    // The jump is not walking: not counted toward letting go (_gap).
                    _refSeen = _ref;
                    // A jump that put the hand past the end moves the end out to it, worked out again at each switch, so
                    // right click can still run the rope there.
                    _cameraEnd = 0f;
                    _cameraEnd = Mathf.Max(0f, EndGap(tail));
                }
                _strain = 0f;
                _lastBody = bodyDistance;
                _strokes.Clear();
            }
            // Walking away with the rope keeps hauling it for as long as there is rope to haul: a rope taken where it lies
            // in step with the hand, a rope with no tail drawn slowed by its load. A rope that gives no more goes taut and
            // lets go once strained (TautLetGoFromRope, TautLetGo), which is also how a hand carried away (the boat moving
            // off a dock) lets go of it.
            // Falling overboard lets go at once (Blocked).
            float limit = UsualLimit() + _cameraReachBonus;
            float reach = Mathf.Min(distance, limit);

            float resistance = Resistance(rope);
            if (float.IsNaN(resistance) || float.IsInfinity(resistance) || resistance < 0f) resistance = 0f;
            if (resistance > _loadSeen) _loadSeen = resistance;
            float pull = PullOf(rope, resistance);
            if (pull > _pullSeen) _pullSeen = pull;

            float stockTop = WinchAccess.StockTopRate(winch);
            float load = LoadFactor(resistance);
            // A rope taken where it lies comes in no faster than the player runs, slowed by its load as their walk away
            // with it is (WalkLoad): a pull of the hand under load takes that long to come in, while the hand waits.
            float handFeed = Plugin.WalkLoad.Value && WalkPatches.Working
                ? Mathf.Max(LeastHandFeed, WalkPatches.RunSpeed() * 1.25f * load) : HandFeedSpeed;
            float maxStep = (_endKnown ? Mathf.Min(handFeed / travel, MostRangePerSecond) : stockTop * FeedRateOfStock) * dt;
            // Let out by walking toward the winch, it goes as fast as the hand: the load pulls it out.
            float easeStep = (_endKnown ? Mathf.Min(HandFeedSpeed / travel, MostRangePerSecond) : stockTop * FeedRateOfStock) * dt;
            // A rope taken where it lies is held at one place along it: hauling moves rope one for one with the hand, with no
            // slipping through it, and so does easing while the sail pulls it out (Drive's inward step). Load slows
            // hauling and easing only on a rope with no tail drawn, so boat roll does not creep a loaded rope out.
            float haulLoad = _endKnown ? 1f : load;

            float moved = reach - _lastReach;
            if (moved > 0f) _handOut += moved;
            else _handIn -= moved;
            _lastReach = reach;
            // Walking back after pulling on a taut rope eases the strain first, without letting any rope out or using up
            // slack.
            if (walked < 0f && _strain > 0f)
            {
                float eased = Mathf.Min(-walked, _strain);
                _strain -= eased;
                _ref -= eased;
            }

            float old = rope.currentLength;
            float next = old;
            float over = pull - Plugin.RunPullThreshold.Value;
            // A brace's pull with its slack not counted (PullOf): a run of a brace the sail pulls keeps that pull for the
            // whole run, since running it out faster than the yard swings after it puts slack in it, which is the run's
            // own doing, not the sail letting go of it.
            float overRunning = PullOf(rope, resistance, false) - Plugin.RunPullThreshold.Value;
            // Right click lets the rope out. A halyard runs on the sail's weight. A sheet or brace is fed out by hand
            // at FeedSpeed while nothing pulls it, and runs faster once the wind pulls it past the threshold.
            // A right click press already down when the hold started (eating, drinking) does not count; it has to come
            // up first.
            RopeControllerSailReef halyard = rope as RopeControllerSailReef;
            if (over > 0f) _pulledUntil = Time.time + PullHold;
            bool rightDown = !GameState.inCursorMenu && GameInput.GetKey(InputName.Activate);
            if (!rightDown) _runArmed = true;
            bool running = rightDown && _runArmed && old < 1f;
            if (running && !_runOn)
            {
                _runPulled = over > 0f || Time.time < _pulledUntil;
                _runKeeps = over > 0f;
            }
            _runOn = running;
            _running = running;
            // The slack a run of a pulled brace puts in it is the run's: the brace still counts as pulled (PullHold) for a
            // press straight after, or easing by walking in, while the yard swings out after it. Only a run that began
            // with the sail pulling it renews that, so runs begun within PullHold of the last pull cannot chain it on.
            if (running && _runKeeps && overRunning > 0f) _pulledUntil = Time.time + PullHold;
            // The press on a brace or jib sheet that nothing pulls also casts it off: after it is let go, the other brace
            // or sheet of its sail can drag it out. Only the press itself casts off, so a lull while the rope runs does
            // not, nor a press within PullHold of the wind pulling it, and not while this rope's other side is the one
            // cast off (one rope of a sail is loose at a time).
            if (running && halyard == null && over <= 0f && Time.time >= _pulledUntil && GameInput.GetKeyDown(InputName.Activate)
                && !ReferenceEquals(_castOff, rope) && PairOf(rope) != null && CastOffPartner(rope) == null)
            {
                _castOff = rope;
                _castOffWinch = winch;
                _castOffLength = old;
                if (UISoundPlayer.instance != null) UISoundPlayer.instance.PlayUISound(UISounds.winchClick, 0.33f, 1.15f);
            }

            // _ref is where the hand holds the rope, as a distance from the belay point. It moves only by as much hand
            // travel as moved rope, so travel that moved nothing (rope already all the way in or out, a jib the other
            // sheet holds) is slack the hand takes up first on the way back, up to MaxSlack. Travel held back by the
            // feed cap is not slack: it moves rope over the next frames.
            // Loose until the hand has taken up what lay loose (it is taut again).
            if (_loose && reach >= _ref - Play) _loose = false;
            float outward = reach - (_ref + Play);
            float inward = _loose ? 0f : (_ref - Play) - reach;
            bool feedLimited = false;
            // Rope a run took out of what lay loose between the winch and the hand, which did not pass through the hands.
            float slackTaken = 0f;

            if (running)
            {
                // Right click: the rope runs out around the winch. The hand reference keeps up with the hand, so letting
                // go of right click does not jump the rope.
                if (halyard != null)
                {
                    // The sail comes down at HalyardDropSpeed meters of its height a second, so a tall sail takes longer
                    // than a short one, and wind pressing it against the rigging slows it.
                    float wind = Mathf.Max(0f, (resistance - halyard.weightMult) / Mathf.Max(halyard.windPullMult, 0.01f));
                    float drag = Mathf.Lerp(1f, HalyardWindDrag, wind / HalyardStrongWind);
                    next = old + Plugin.HalyardDropSpeed.Value * drag / Mathf.Max(_travelMeters, 0.1f) * dt;
                }
                else
                {
                    // Fed by hand while nothing pulls it, faster the harder the wind pulls it.
                    float metersPerSecond = Plugin.FeedSpeed.Value
                        + Plugin.RunRateGain.Value * Mathf.Max(0f, _runPulled ? overRunning : over);
                    next = old + Mathf.Min(metersPerSecond / travel, stockTop * RunRateOfStock) * dt;
                }
                if (outward > 0f) _ref += outward;
                else if (inward > 0f) _ref -= inward;
                // A rope taken where it lies runs through the hand toward its end, and stops once its end is at the hand,
                // which holds the end; then no rope runs through the hands (TryGetHold). As drawn, too: what lies loose
                // goes, and then rope past the hands down to its stopper knot below them, as posed with Player Model
                // (Tails.HeldOver), so the rope drawn gets shorter for as long as it runs.
                // Rope lying loose between the winch and the hand goes first, so the rope can run until its end is at the
                // hand and it is taut from the winch.
                float slack = _loose ? Mathf.Max(0f, _ref - Play - reach) : 0f;
                if (_endKnown)
                {
                    float endAt = EndAtLength(winch, tail, reach, tailTravel);
                    next = endAt <= old + AtEndLength ? old : Mathf.Min(next, endAt);
                }
                if (_loose && next > old)
                {
                    // The winch takes up the loose rope as it runs; once that is gone the rope is taut to the hand, and
                    // walking toward the winch lets more run (inward, above).
                    slackTaken = Mathf.Min((Mathf.Min(next, 1f) - old) * travel, slack);
                    _ref -= slackTaken;
                    if (slack - slackTaken <= 1e-4f) _loose = false;
                }
                if (next <= old) _running = false;
                // The rope moved on its own, so there is no stroke left to undo.
                _strokes.Clear();
            }
            else if (outward > 0f)
            {
                // As LimitTurning: no pulling past the end of the rope, and none while the rope says it cannot be
                // pulled (a jib or square sail whose other sheet or brace already holds it), unless that other rope is
                // cast off, which then pays out as the sail swings.
                bool canPull = rope.CanPull();
                RopeController partner = canPull ? null : CastOffPartner(rope);
                if (old > 0f && (canPull || partner != null))
                {
                    float ratio = partner != null ? PartnerRatio(rope, partner) : 1f;
                    float most = partner != null ? Mathf.Min(old, (1f - partner.currentLength) / ratio) : old;
                    float room = Mathf.Min(maxStep, most);
                    float step = HandToRope(outward, 1f, haulLoad, travel, room, out float used);
                    next = old - step;
                    _ref += used;
                    feedLimited = maxStep < most && step >= room * 0.9999f;
                    if (partner != null && step > 0f) PayOut(partner, step * ratio);
                    // Hauling a cast off rope in makes it fast again.
                    if (step > 0f && ReferenceEquals(_castOff, rope)) ForgetCastOff();
                }
            }
            else if (inward > 0f)
            {
                // A rope taken where it lies, the hand reaching back toward the winch by itself (not walking): it slides
                // along the taut rope for the next pull, as one hand holds while the other reaches, and moves no rope.
                // Only walking toward the winch takes rope with it (below).
                if (_endKnown)
                {
                    float reachBack = Mathf.Max(0f, inward - Mathf.Max(0f, -walked));
                    if (reachBack > 0f)
                    {
                        _ref -= reachBack;
                        inward -= reachBack;
                        _strokes.Clear();
                    }
                }
                // The hand goes toward the winch. A rope taken where it lies goes out with it, one for one, only while
                // something pulls it out round the winch: the wind past RunPullThreshold, or a halyard's sail by its
                // weight (for PullHold after the wind last did, through a lull). With nothing pulling it the rope does not
                // go out, and what the hand came back by is loose rope between the winch and the hand (below), as a sheet
                // does in a calm; it stays loose until the hand takes it up again. A rope held at its winch goes out
                // with the hand, scaled by the load like hauling so boat roll does not creep a loaded rope out. Right
                // click lets it out without moving the hand.
                bool pulled = !_endKnown || halyard != null || over > 0f || Time.time < _pulledUntil;
                if (inward > 0f && old < 1f && pulled)
                {
                    float room = Mathf.Min(easeStep, 1f - old);
                    float step = HandToRope(inward, -1f, _endKnown ? 1f : load, travel, room, out float used);
                    next = old + step;
                    _ref -= used;
                    feedLimited = easeStep < 1f - old && step >= room * 0.9999f;
                }
            }

            // The haul key (KeyHaul) and the mouse wheel (ScrollHaul): rope through the hands, the hand kept where it is.
            // Not while right click runs the rope.
            float nextHand = next;
            float placeThrough = 0f, placeSlide = 0f;
            bool byKey = !running && Plugin.KeyHaul.Value && Input.GetKey(Plugin.HaulKey.Value);
            if (running) _scrollWait = 0f;
            else if (byKey || _scrollWait != 0f)
            {
                // This frame's rope only, at the pace of hauling hand over hand (HaulSpeed): the key's stops with the key, and
                // the wheel's takes that much off what it has waiting, whether the rope gave it all or not. The key leaves
                // the wheel out of it.
                float pace = Plugin.HaulSpeed.Value * dt;
                float want = byKey ? pace : Mathf.Clamp(_scrollWait, -pace, pace);
                _scrollWait = byKey ? 0f : _scrollWait - want;
                // Hauling is slowed by the load as the hand's own is, which for a rope taken by its tail is WalkLoad's; let
                // out, that one goes at its own pace, the sail pulling it.
                float share = want < 0f ? haulLoad : _endKnown && !Plugin.WalkLoad.Value ? 1f : load;
                InPlaceStep(winch, rope, old, ref next, ref want, reach, travel, tailTravel, maxStep, easeStep, share, dt,
                    out placeThrough, out placeSlide);
            }

            // Slack is capped, so pulling on a rope that is already all the way in (or pushing one all the way out)
            // never stores more than MaxSlack that has to be given back before the rope moves the other way.
            // Walking on with a rope that gives no more strains it, and past TautLetGo the hand lets go. Only this frame's
            // walking counts, so neither turning the view nor feed lag left from a fast haul that just hit a stop does.
            float keep = Play + (feedLimited ? MaxFeedLag : MaxSlack);
            float past = reach - _ref - keep;
            if (past > 0f)
            {
                _ref = reach - keep;
                if (!running && !feedLimited)
                {
                    float more = Mathf.Min(past, Mathf.Max(0f, walked));
                    // Where the rope went taut: as far from the belay as the hand was before this walking past it.
                    if (_strain <= 0f && more > 0f)
                    {
                        _tautAt = reach - more;
                        if (Time.time - _tautTime > TautAgain)
                        {
                            _tautTime = Time.time;
                            // All of this frame's walking, not only what of it came after the rope went taut.
                            _tautSpeed = dt > 1e-5f ? Mathf.Max(0f, walked) / dt : 0f;
                        }
                    }
                    _strain += more;
                }
            }
            else if (!_loose && _ref - reach > keep)
            {
                // A rope taken where it lies does not slide through the hand: what the hand came back by is loose rope
                // between the winch and the hand from here on. A hold on the winch itself gives it up, and so does a
                // hand that only outran the rope going out (the feed cap), which goes on out after it.
                if (_endKnown && !feedLimited)
                {
                    _loose = true;
                    _looseHid = keep;
                }
                else _ref = reach + keep;
            }

            // As DeltaToLength.
            next = Mathf.Clamp01(next);
            if (_loose) _tight = false;
            else if (next < old || _strain > 0f || (next > old && (halyard != null || over > 0f || Time.time < _pulledUntil))) _tight = true;
            if (next != old)
            {
                _strain = 0f;
                Apply(winch, rope, old, next);
                // Rope through the hands: a rope taken where it lies is held at one place, so rope the hand carries with it
                // as the player walks away with it, or back toward the winch, does not pass through them; rope the hand
                // moves by itself (reaching, leaning, standing) goes hand over hand, and so does rope run out with right
                // click. The wheel's and the haul key's rope is counted below.
                float throughHands = (old - Mathf.Clamp01(nextHand)) * travel;
                if (running || !_endKnown) _through += throughHands + slackTaken;
                else
                {
                    if (throughHands > 0f && walked > 0f) throughHands = Mathf.Max(0f, throughHands - walked);
                    else if (throughHands < 0f && walked < 0f) throughHands = Mathf.Min(0f, throughHands - walked);
                    _through += throughHands;
                }
                // A cast off rope let further out is the new mark for telling whether someone hauls it back in.
                if (next > old && ReferenceEquals(_castOff, rope)) _castOffLength = next;
                float meters = Mathf.Abs(next - old) * travel;
                // A halyard runs in meters of its sail's height (HalyardDropSpeed), not of hand rope.
                if (running) _metersRun += halyard != null ? Mathf.Abs(next - old) * _travelMeters : meters;
                else if (next < old) _metersIn += meters;
                else _metersOut += meters;
            }
            // The wheel's and the haul key's rope goes through the hands, loose rope taken up included.
            _through += placeThrough;
            if (byKey) _metersKey += placeThrough;
            else _metersScroll += Mathf.Abs(placeThrough);

            // Stock input units for UpdateAudio: positive while hauling, negative while the rope goes out.
            float input = Mathf.Clamp((old - next) / dt / stockTop * 50f, -50f, 50f);
            _audioInput = Mathf.Lerp(_audioInput, input, 1f - Mathf.Exp(-AudioResponse * dt));
            if (input == 0f && Mathf.Abs(_audioInput) < 0.5f) _audioInput = 0f;
            WinchAccess.CurrentInput(winch) = _audioInput;

            // Walking away with a rope taken where it lies, taut and coming in, is slowed by its load (WalkPatches): not
            // while it lies loose, is all the way in or cannot be hauled, runs out with right click, or is held at its
            // winch (whose hauling the load slows itself).
            // Walking on against a rope that gives no more (all the way in, or held by its sail's other rope): a crawl, until
            // the grip goes (below).
            if (Plugin.WalkLoad.Value && _strain > 0f && !running)
            {
                Vector3 away;
                if (TryWalkAway(rope, out away))
                {
                    _walkShare = StrainCrawl;
                    _walkAway = away;
                    _walkFrame = Time.frameCount;
                }
            }
            else if (Plugin.WalkLoad.Value && _endKnown && !_loose && !running && next > 0f && (rope.CanPull() || CastOffPartner(rope) != null))
            {
                Vector3 away;
                if (load < 0.999f && TryWalkAway(rope, out away))
                {
                    _walkShare = load;
                    _walkAway = away;
                    _walkFrame = Time.frameCount;
                }
            }

            // Pulled on past a taut rope, carried out of reach, or, for a rope taken where it lies, walked EndSlip past its
            // end (as this frame's hauling left it): let go. The rope stays where it is.
            bool pastEnd = false;
            if (_endKnown)
            {
                float tailNow = HeldTail(tailTravel);
                // The wheel's or the haul key's slide is not the hand's own: it is not gated by walking.
                float slide = (_ref - _refSeen) - (tailNow - tail) - placeSlide;
                _gap += slide > 0f ? Mathf.Min(slide, Mathf.Max(0f, walked)) : Mathf.Max(slide, Mathf.Min(0f, walked));
                // Rope they haul through the hands takes the end further from them, in full. Rope the wheel lets out brings
                // the end to the hand as right click does, as drawn: going by that, rope let out after the hand slid back
                // along it by itself (which _gap does not count) cannot reach EndSlip before the end is at the hand.
                _gap += Mathf.Min(0f, placeSlide);
                if ((running && next > old) || placeSlide > 0f) _gap = Mathf.Max(_gap, EndGap(tailNow));
                _refSeen = _ref;
                _tailSeen = tailNow;
                // Not while it strains against a rope gone taut, which lets go by that (the hand has not slid along it).
                pastEnd = _gap > EndSlip && _strain <= 0f;
            }
            float shortNow = _strain > 0f ? Mathf.Max(0f, distance - _tautAt) : 0f;
            _shortBy = shortNow >= _shortBy ? shortNow : Mathf.MoveTowards(_shortBy, shortNow, ShortBySpeed * dt);
            float tautLetGo = _endKnown ? TautLetGoFromRope : TautLetGo;
            if (_strain > tautLetGo || distance > limit || pastEnd)
            {
                _endWhy = _strain > tautLetGo ? "rope gave no more" : pastEnd ? "past its end" : "out of reach";
                LogLetGo(rope, _endWhy, next, distance,
                    _endKnown ? HeldTail(tailTravel) : 0f);
                End(true);
            }
        }

        /// <summary>
        /// For a rope taken where it lies, its length once its end is at the hand, the tail this long: where rope let out
        /// through the hand (right click, the wheel) stops. What lies loose goes first, then rope past the hands down to its
        /// stopper knot below them, as drawn (Tails.HeldOver).
        /// </summary>
        private static float EndAtLength(GPButtonRopeWinch winch, float tail, float reach, float tailTravel)
        {
            float slack = _loose ? Mathf.Max(0f, _ref - Play - reach) : 0f;
            float endAt = Tails.LengthAtTail(_ref - slack - _endBonus - _cameraEnd, tailTravel);
            // What lies loose as drawn (Loose): a little less than slack after the rope went loose by walking back
            // (_looseHid), and only that much goes with nothing past the hands to give.
            float drawnLoose = _loose ? Mathf.Max(0f, _ref - _looseHid - reach) : 0f;
            float drawnOver;
            if (Tails.HeldOver(winch, out drawnOver))
                endAt = Mathf.Min(endAt, Tails.LengthAtTail(Mathf.Min(tail - drawnLoose, reach + drawnOver), tailTravel));
            return endAt;
        }

        /// <summary>
        /// Adds the mouse wheel's turn this frame to the rope waiting on it (_scrollWait). Toward you (down) hauls in, as
        /// a mooring rope in hand does. Not in the game's ship camera or Player Model's follow view, which zoom with the
        /// wheel, nor with an item in hand (a hold taken at its winch), which the game turns, reels or zooms with it.
        /// </summary>
        private static void ReadWheel()
        {
            if (_wheelFailed || !Plugin.ScrollHaul.Value || BoatCamera.on || GameState.inCursorMenu || _pointer.GetHeldItem() != null)
            {
                _scrollWait = 0f;
                return;
            }
            float axis;
            try
            {
                axis = GameInput.GetScrollAxis();
            }
            catch (Exception e)
            {
                // The wheel's own fault: hauling by hand goes on, without the wheel.
                _wheelFailed = true;
                _scrollWait = 0f;
                Faults.LogOnce("reading the mouse wheel", e, "The mouse wheel does not work ropes for the rest of this session.");
                return;
            }
            if (axis == 0f || float.IsNaN(axis) || float.IsInfinity(axis)) return;
            float meters = -axis / WheelClick * Plugin.ScrollMeters.Value;
            // A turn the other way drops what was still waiting.
            if (_scrollWait != 0f && Mathf.Sign(meters) != Mathf.Sign(_scrollWait)) _scrollWait = 0f;
            float most = Mathf.Max(ScrollWaitMost, Plugin.ScrollMeters.Value);
            _scrollWait = Mathf.Clamp(_scrollWait + meters, -most, most);
        }

        /// <summary>
        /// This frame's rope by the wheel or the haul key (HaulSpeed): rope through the hands, the hand kept where it is,
        /// as hauling hand over hand in place. In: rope lying loose between the winch and the hand is taken up first, then the rope comes
        /// in as hauling by hand does, within what this frame's hand hauling left of the feed cap (so the load slows it),
        /// and not past where the rope gives no more. Out: as right click lets it out, the winch taking up loose rope
        /// first, and a rope taken where it lies stops once its end is at the hand.
        /// </summary>
        /// <param name="wait">Meters of hand rope asked for, in as positive; what the rope did not give is left in it.</param>
        /// <param name="haulLoad">Share of what is asked for that a rope under load gives.</param>
        /// <param name="through">Meters of rope through the hands, in as positive.</param>
        /// <param name="slide">How far the rope's end moved toward the hand along the rope (EndGap), below 0 away from it.</param>
        private static void InPlaceStep(GPButtonRopeWinch winch, RopeController rope, float old, ref float next, ref float wait,
            float reach, float travel, float tailTravel, float maxStep, float easeStep, float haulLoad, float dt, out float through, out float slide)
        {
            through = 0f;
            slide = 0f;
            float load = Mathf.Max(haulLoad, 0.01f);
            float before = next;
            float refBefore = _ref;
            if (wait > 0f)
            {
                float want = wait;
                if (_loose)
                {
                    // Loose rope has no load on it: it comes as fast as a hand takes it.
                    float slack = Mathf.Max(0f, _ref - Play - reach);
                    float take = Mathf.Min(want, Mathf.Min(slack, HandFeedSpeed * dt));
                    _ref -= take;
                    want -= take;
                    through += take;
                    if (slack - take <= 1e-4f) _loose = false;
                }
                if (!_loose && want > 0f)
                {
                    // As hauling by hand (Drive's outward step): not past the end of the rope, nor while the rope says it
                    // cannot be pulled, unless its sail's other rope is cast off, which then pays out.
                    bool canPull = rope.CanPull();
                    RopeController partner = canPull ? null : CastOffPartner(rope);
                    if (next > 0f && (canPull || partner != null))
                    {
                        float ratio = partner != null ? PartnerRatio(rope, partner) : 1f;
                        float most = partner != null ? Mathf.Min(next, (1f - partner.currentLength) / ratio) : next;
                        float room = Mathf.Min(Mathf.Max(0f, maxStep - Mathf.Max(0f, old - next)), most);
                        float step = Mathf.Min(want * load / travel, room);
                        if (step > 0f)
                        {
                            next -= step;
                            want -= step * travel / load;
                            through += step * travel;
                            if (partner != null) PayOut(partner, step * ratio);
                            if (ReferenceEquals(_castOff, rope)) ForgetCastOff();
                        }
                        // At the stop there is nothing more to give.
                        if (most - step <= 1e-6f) want = 0f;
                    }
                    else want = 0f;
                }
                wait = Mathf.Max(0f, want);
            }
            else if (wait < 0f)
            {
                float want = -wait;
                float limit = 1f;
                if (_endKnown)
                {
                    float endAt = EndAtLength(winch, Tails.TailFor(next, tailTravel), reach, tailTravel);
                    limit = endAt <= next + AtEndLength ? next : Mathf.Min(1f, endAt);
                }
                float most = Mathf.Max(0f, limit - next);
                float room = Mathf.Min(Mathf.Max(0f, easeStep - Mathf.Max(0f, next - old)), most);
                float step = Mathf.Min(want * load / travel, room);
                if (step > 0f)
                {
                    // The winch takes up rope lying loose between it and the hand first, as right click does.
                    float slack = _loose ? Mathf.Max(0f, _ref - Play - reach) : 0f;
                    float taken = Mathf.Min(step * travel, slack);
                    next += step;
                    _ref -= taken;
                    if (_loose && slack - taken <= 1e-4f) _loose = false;
                    want -= step * travel / load;
                    through -= step * travel - taken;
                }
                if (most - step <= 1e-6f) want = 0f;
                wait = -Mathf.Max(0f, want);
            }
            if (_endKnown)
                slide = (_ref - refBefore) - (Tails.TailFor(next, tailTravel) - Tails.TailFor(before, tailTravel));
            // The rope moved through the hands, not with them: no hand stroke is left to undo.
            if (next != before || _ref != refBefore) _strokes.Clear();
        }

        // Let goes logged so far this session, and the most: why a hold ended on its own, for reports.
        private static int _letGosLogged;
        private const int LoggedLetGos = 30;

        private static void LogLetGo(RopeController rope, string why, float length, float distance, float tail)
        {
            try
            {
                if (_letGosLogged >= LoggedLetGos) return;
                _letGosLogged++;
                Plugin.Log.LogInfo("Let go of " + rope.name + " (" + rope.GetType().Name + "): " + why + "; rope in "
                    + _metersIn.ToString("0.00") + " m, out " + _metersOut.ToString("0.00") + " m; hand out " + _handOut.ToString("0.00")
                    + " m; length " + length.ToString("0.00") + ", can pull " + rope.CanPull() + ", hand " + distance.ToString("0.0")
                    + " m from the winch, by its end " + _endKnown + ", tail " + tail.ToString("0.0") + " m, past end "
                    + _gap.ToString("0.00") + " m, loose " + _loose + ".");
            }
            catch
            {
            }
        }

        /// <summary>
        /// Turns hand travel (meters, always positive) into rope (share of the rope's range) in one direction, +1 hauling
        /// and -1 letting out, moving at most maxRope. used is the hand travel that moved rope. Travel that undoes earlier
        /// strokes the other way moves rope at their load factors, newest first, and the rest at this frame's.
        /// </summary>
        private static float HandToRope(float hand, float dir, float load, float travel, float maxRope, out float used)
        {
            used = 0f;
            if (hand <= 0f || maxRope <= 0f) return 0f;
            load = Mathf.Max(load, 0.01f);
            float rope = 0f;

            if (_strokes.Count > 0 && _strokeSign != dir)
            {
                // Each pass uses up a stroke, the hand or the rope, so a few past the most strokes there can be is plenty.
                int guard = 0;
                while (_strokes.Count > 0 && hand > 0f && maxRope > 0f && guard++ < MaxStrokes + 8)
                {
                    int last = _strokes.Count - 1;
                    Vector2 stroke = _strokes[last];
                    // A stroke with nothing in it can never be used up below, and left in place it would stop the rope
                    // answering the hand this way for the rest of the hold.
                    if (stroke.x <= 0f) { _strokes.RemoveAt(last); continue; }
                    float strokeLoad = Mathf.Max(stroke.y, 0.01f);
                    float back = Mathf.Min(hand, stroke.x, maxRope * travel / strokeLoad);
                    float r = Mathf.Min(back * strokeLoad / travel, maxRope);
                    if (back <= 0f || r <= 0f)
                    {
                        // A leftover too small to move anything is dropped, or it would block the rope this way for the rest
                        // of the hold; otherwise this frame's rope is used up, and nothing more moves.
                        if (stroke.x < 1e-6f)
                        {
                            _strokes.RemoveAt(last);
                            continue;
                        }
                        break;
                    }
                    rope += r;
                    used += back;
                    hand -= back;
                    maxRope -= r;
                    if (back >= stroke.x) _strokes.RemoveAt(last);
                    else _strokes[last] = new Vector2(stroke.x - back, stroke.y);
                }
                if (_strokes.Count > 0 || hand <= 0f || maxRope <= 0f) return rope;
            }

            // Same direction as the strokes, or none left.
            float r2 = Mathf.Min(hand * load / travel, maxRope);
            float u2 = r2 * travel / load;
            // Checked as it is kept: the runtime may work u2 out to more places than a stroke holds, so a travel above
            // zero here can still be kept as zero.
            Vector2 added = new Vector2(u2, load);
            if (added.x > 0f)
            {
                _strokeSign = dir;
                int last = _strokes.Count - 1;
                // Strokes at about the same load join up, so a long haul is one entry.
                if (last >= 0 && Mathf.Abs(_strokes[last].y - load) < 0.01f)
                {
                    Vector2 joined = _strokes[last];
                    _strokes[last] = new Vector2(joined.x + u2, (joined.y * joined.x + load * u2) / (joined.x + u2));
                }
                else
                {
                    _strokes.Add(added);
                }
                if (_strokes.Count > MaxStrokes)
                {
                    Vector2 a = _strokes[0];
                    Vector2 b = _strokes[1];
                    _strokes[1] = new Vector2(a.x + b.x, (a.y * a.x + b.y * b.x) / (a.x + b.x));
                    _strokes.RemoveAt(0);
                }
                used += u2;
                return rope + r2;
            }
            // Too little to keep as a stroke: too little to move the rope either.
            return rope;
        }

        /// <summary>
        /// The other brace of a square sail or the other sheet of a jib: the rope whose limit closes the sail's swing
        /// against this one's (SquareAngleMaster.CanPull, JibAngleMaster.CanPull). Null for any other rope.
        /// </summary>
        private static object PairOf(RopeController rope)
        {
            if (rope is RopeControllerSailAngleSquare square) return square.squareAngleMaster;
            if (rope is RopeControllerSailAngleJib jib) return jib.jibAngleMaster;
            return null;
        }

        /// <summary>The cast off rope, when it is the other side of this rope's sail and still has rope to give.</summary>
        private static RopeController CastOffPartner(RopeController rope)
        {
            RopeController other = _castOff;
            if (other == null) return null;
            if (other.currentLength < _castOffLength - 0.01f)
            {
                // Hauled in by someone else since.
                ForgetCastOff();
                return null;
            }
            if (ReferenceEquals(other, rope) || other.currentLength >= 1f) return null;
            object pair = PairOf(rope);
            if (pair == null || !ReferenceEquals(pair, PairOf(other))) return null;
            if (rope is RopeControllerSailAngleSquare a && other is RopeControllerSailAngleSquare b && a.side != b.side) return other;
            if (rope is RopeControllerSailAngleJib c && other is RopeControllerSailAngleJib d && c.side != d.side) return other;
            return null;
        }

        /// <summary>
        /// How much the partner's length has to grow for each unit this rope's shrinks, so its limit moves out of the way
        /// by the same angle. Both braces of a square sail span the sail's whole range. A jib's right sheet sets the upper
        /// limit from closestAngle + padding to maxAngle, and its left sheet the lower one from closestAngle - padding to
        /// minAngle (RopeControllerSailAngleJib.LengthToLimits, JibAngleMaster.CanPull).
        /// </summary>
        private static float PartnerRatio(RopeController rope, RopeController partner)
        {
            if (rope is RopeControllerSailAngleJib held && partner is RopeControllerSailAngleJib other)
            {
                float ratio = JibSpan(held) / Mathf.Max(JibSpan(other), 0.01f);
                if (!float.IsNaN(ratio) && !float.IsInfinity(ratio) && ratio > 0f) return ratio;
            }
            return 1f;
        }

        private static float JibSpan(RopeControllerSailAngleJib jib)
        {
            JibAngleMaster master = jib.jibAngleMaster;
            float span = jib.side == RopeControllerSailAngleJib.JibWinch.right
                ? master.GetMaxAngle() - (jib.closestAngle + jib.closestAnglePadding)
                : (jib.closestAngle - jib.closestAnglePadding) - master.GetMinAngle();
            return Mathf.Abs(span);
        }

        /// <summary>Lets the cast off rope out by this share of its range, turning its winch as hauling turns the held one.</summary>
        private static void PayOut(RopeController partner, float amount)
        {
            try
            {
                float before = partner.currentLength;
                float after = Mathf.Min(1f, before + amount);
                if (after <= before) return;
                GPButtonRopeWinch winch = _castOffWinch;
                if (winch != null && ReferenceEquals(winch.rope, partner))
                {
                    Apply(winch, partner, before, after);
                }
                else
                {
                    partner.currentLength = after;
                    partner.changed = true;
                }
                _castOffLength = after;
                _paidPartner = partner;
                _paidLength = after;
                _paidUntil = Time.unscaledTime + MovedGrace;
                _paidFrame = Time.frameCount;
            }
            catch (Exception e)
            {
                // The fault is the cast off rope's, not the held one's, so only the cast off goes.
                ForgetCastOff();
                Faults.LogOnce("paying out a cast off rope", e);
            }
        }

        /// <summary>A click on the cast off rope's winch by any pointer makes it fast (WinchPatches.OnActivatePrefix).</summary>
        internal static void WinchClicked(GPButtonRopeWinch winch)
        {
            if (_castOffWinch != null && ReferenceEquals(winch, _castOffWinch)) ForgetCastOff();
        }

        internal static void ForgetCastOff()
        {
            _castOff = null;
            _castOffWinch = null;
        }

        /// <summary>The rope's stock load, live. See _sheetSail.</summary>
        private static float Resistance(RopeController rope)
        {
            if (_sheetSail != null && rope is RopeControllerSailAngle sheet)
                return _sheetSail.appliedWindForce * sheet.weightMult * sheet.windPullMult * 2.66f;
            return rope.currentResistance;
        }

        /// <summary>
        /// How hard this rope is pulled out, in about meters per second of wind across its sail: its stock load with the
        /// rope type's wind multiplier taken out. A sheet or brace is pulled by the wind alone (a jib's lazy sheet not at
        /// all, nor a brace with slack in it), a halyard also by the weight of its sail, so letting a halyard run always
        /// lowers the sail.
        /// </summary>
        private static float PullOf(RopeController rope, float resistance, bool slackCounts = true)
        {
            if (slackCounts && rope is RopeControllerSailAngleSquare brace && BraceSlack(brace) > SlackBrace) return 0f;
            float mult;
            if (rope is RopeControllerSailReef reef) mult = reef.windPullMult;
            else if (rope is RopeControllerSailAngle sheet) mult = sheet.weightMult * sheet.windPullMult * 2.66f;
            else if (rope is RopeControllerSailAngleJib || rope is RopeControllerSailAngleSquare) mult = 2.66f;
            else mult = 1.2f * 2.66f;
            if (float.IsNaN(mult) || mult < 0.01f) mult = 1.2f * 2.66f;
            return resistance / mult;
        }

        // Both braces of a square sail read the sail's whole wind force as their load (UpdateWindResistance), so the one
        // that holds nothing, the yard short of its limit, is told by its slack (its private currentSlack: 0 at the limit,
        // up to 1 slack, as a share of the sail's far angle), as a jib's lazy sheet reads no load at all. Past SlackBrace
        // of slack it is not pulled: a tenth, some 6 to 9 degrees on the game's sails, more than a roll or a gust lifts
        // the yard off the brace that holds it. Unread (a game update renamed it), every brace goes by its load, as before.
        private const float SlackBrace = 0.1f;
        private static readonly AccessTools.FieldRef<RopeControllerSailAngleSquare, float> _braceSlack = BraceSlackField();

        private static AccessTools.FieldRef<RopeControllerSailAngleSquare, float> BraceSlackField()
        {
            try
            {
                FieldInfo field = AccessTools.DeclaredField(typeof(RopeControllerSailAngleSquare), "currentSlack");
                if (field == null || field.FieldType != typeof(float) || field.IsStatic) return null;
                return AccessTools.FieldRefAccess<RopeControllerSailAngleSquare, float>(field);
            }
            catch
            {
                return null;
            }
        }

        private static float BraceSlack(RopeControllerSailAngleSquare brace)
        {
            if (_braceSlack == null) return 0f;
            // The game divides by the sail's far angle (UpdateSlack): at zero (a modded sail) it reads as all slack.
            SquareAngleMaster master = brace.squareAngleMaster;
            if (master == null) return 0f;
            float by = brace.side == RopeControllerSailAngleSquare.WinchSide.left ? master.GetMaxAngle() : master.GetMinAngle();
            if (Mathf.Abs(by) < 1f) return 0f;
            float slack = _braceSlack(brace);
            return float.IsNaN(slack) ? 0f : slack;
        }

        /// <summary>
        /// Share of the hand's travel that becomes rope under this load. The stock winch caps input at 50 minus the
        /// resistance (ApplyWindResistance), so its speed falls as 1 - resistance / 50. This falls LoadMultiplier times as
        /// fast, with no mechanical advantage to help, and stops at LoadFloor.
        /// </summary>
        private static float LoadFactor(float resistance)
        {
            float factor = 1f - Plugin.LoadMultiplier.Value * resistance / 50f;
            return Mathf.Clamp(factor, Mathf.Clamp01(Plugin.LoadFloor.Value), 1f);
        }

        /// <summary>The same writes as ShipwrightTransportation's WinchDrive.Apply.</summary>
        private static void Apply(GPButtonRopeWinch winch, RopeController rope, float old, float next)
        {
            rope.currentLength = next;
            rope.changed = true;
            // DeltaToLength takes deltaRotation / 360 / gearRatio off the rope, so the wheel turns the other way round.
            winch.transform.Rotate(Vector3.forward, -(next - old) * 360f * WinchAccess.GearRatio(winch), Space.Self);
            // GetRotationDelta keeps lastAngle in [-180, 180).
            WinchAccess.LastAngle(winch) = Mathf.DeltaAngle(0f, winch.transform.localEulerAngles.z);
        }

        /// <param name="letGoSound">
        /// The stock mouse winch plays PlayBigItemDropSound when it is let go (OnUnactivate). It is also the only sign
        /// that a hold ended on its own.
        /// </param>
        internal static void End(bool letGoSound)
        {
            if (!_active) return;
            GPButtonRopeWinch winch = _winch;
            try
            {
                LogHold();
                // A rope gone taut ended short of the hand (RopeHand), and falls from there.
                float shortBy = _shortBy;
                Clear();
                HandRope.Hide();
                Tails.LetGo(winch, shortBy);
                if (letGoSound && UISoundPlayer.instance != null) UISoundPlayer.instance.PlayBigItemDropSound();
            }
            finally
            {
                // Even when letting go faults partway: a winch taken hold of from its rope was clicked by this mod, and
                // nothing else would unclick it.
                if (winch != null)
                {
                    try
                    {
                        // The stock input chain runs on any leftover input while the winch is clicked, so this must be zero
                        // before stock Update runs again.
                        WinchAccess.CurrentInput(winch) = 0f;
                    }
                    finally
                    {
                        // When the hold ends with the button still down, GoPointer keeps the winch clicked until the button
                        // comes up. Unclicking it here puts its outline and rope texture back now; GoPointer's own Unclick
                        // later does nothing more.
                        if (winch.IsCliked()) winch.Unclick();
                    }
                }
            }
        }

        private static void LogHold()
        {
            if (_holdsLogged >= LoggedHolds) return;
            // A hold that moved no rope only when it ended by something other than letting go.
            bool letGo = _endWhy == null || _endWhy == "released" || _endWhy == "button up";
            if (_metersIn == 0f && _metersOut == 0f && _metersRun == 0f && _metersScroll == 0f && _metersKey == 0f && letGo) return;
            _holdsLogged++;
            string name = _rope != null ? _rope.name : "rope";
            string why = string.IsNullOrEmpty(_endWhy) ? "ended" : _endWhy;
            why += BoatCamera.on ? (PlayerModelLink.Following() ? ", in the follow view" : ", in the ship camera") : "";
            Plugin.Log.LogInfo("Hold on " + name + ": hand out " + _handOut.ToString("0.00") + " m, in " + _handIn.ToString("0.00")
                + " m; rope in " + _metersIn.ToString("0.00") + " m, out " + _metersOut.ToString("0.00") + " m, ran " + _metersRun.ToString("0.00")
                + " m, by the wheel " + _metersScroll.ToString("0.00") + " m, by the key " + _metersKey.ToString("0.00") + " m; travel " + _travelMeters.ToString("0.0") + " m; most load " + _loadSeen.ToString("0") + ", most pull " + _pullSeen.ToString("0.0")
                + "; ended: " + why + ".");
        }

        /// <summary>Meters of hand rope that take this rope from one end of its range to the other (Drive's travel).</summary>
        internal static float RopeMeters(RopeController rope)
        {
            return Mathf.Max(0.1f, RopeTravel.Meters(rope) * Plugin.TravelScale.Value);
        }

        /// <summary>
        /// Where the held rope ends: the hand, or for a rope gone taut, where it did, in the air, while the hand walks on
        /// (until it lets go, Drive).
        /// </summary>
        private static Vector3 RopeHand(Vector3 belay)
        {
            Vector3 hand = HandPosition();
            if (_shortBy <= 0f) return hand;
            Vector3 to = hand - belay;
            float far = to.magnitude;
            return far > 1e-4f ? belay + to * (Mathf.Max(0f, far - _shortBy) / far) : hand;
        }

        /// <summary>
        /// Whether a hold moves this rope now: the held rope, for the whole hold and MovedGrace after it ends; and the cast
        /// off brace or sheet of the same sail, only while hauling the held one pays it out (PayOut) and MovedGrace after
        /// it last did. So the last of the hauling reaches whoever reads this a moment later (Sailwind Co-op sends a rope's
        /// length ten times a second while it is worked), and a cast off rope this hold is not paying out (the held one
        /// eased, or still) is left to whoever else works it.
        /// </summary>
        internal static bool Moves(RopeController rope)
        {
            if (rope == null) return false;
            // Not once someone else has hauled it in since; kept through the cast off being forgotten (made fast), so the
            // last of what was paid out still counts.
            if (ReferenceEquals(rope, _paidPartner) && Recent(_paidUntil, _paidFrame) && rope.currentLength >= _paidLength - 0.01f)
                return true;
            if (ReferenceEquals(rope, _movedRope) && Recent(_movedUntil, _movedFrame)) return true;
            return _active && ReferenceEquals(rope, _rope);
        }

        // Within MovedGrace, or within MovedGraceFrames frames, so a hitch of the game straight after does not run out
        // the time before a reader looks again.
        private static bool Recent(float until, int frame)
        {
            return Time.unscaledTime < until || Time.frameCount <= frame + MovedGraceFrames;
        }

        // The rope the last hold held, and until when it still counts as moved by it (Moves).
        private static RopeController _movedRope;
        private static float _movedUntil = -100f;
        private static int _movedFrame = -100;
        // The cast off rope hauling last paid out (PayOut), to what length, and until when it counts as moved by it.
        private static RopeController _paidPartner;
        private static float _paidLength;
        private static float _paidUntil = -100f;
        private static int _paidFrame = -100;
        private const float MovedGrace = 0.35f;
        private const int MovedGraceFrames = 3;

        internal static bool TryGetHold(out GPButtonRopeWinch winch, out Vector3 belay, out Vector3 hand, out float through, out bool running)
        {
            winch = null;
            belay = hand = Vector3.zero;
            through = _through;
            running = false;
            if (!_active || _winch == null || _rope == null || _pointer == null) return false;
            winch = _winch;
            belay = BelayPoint();
            hand = RopeHand(belay);
            running = _running;
            return true;
        }

        /// <summary>Where the hand itself is, for a hold (TryGetHold gives where the rope ends, short of it once taut).</summary>
        internal static bool TryGetHand(out Vector3 hand)
        {
            hand = Vector3.zero;
            if (!_active || _pointer == null) return false;
            hand = HandPosition();
            return true;
        }

        private static void Clear()
        {
            if (_active)
            {
                // The rope it held still counts as moved for a moment (Moves).
                _movedRope = _rope;
                _movedUntil = Time.unscaledTime + MovedGrace;
                _movedFrame = Time.frameCount;
            }
            _active = false;
            _tight = false;
            _running = false;
            _runOn = false;
            _scrollWait = 0f;
            _winch = null;
            _rope = null;
            _sheetSail = null;
            _pointer = null;
            _collider = null;
            _audioInput = 0f;
        }

        /// <summary>End that cannot throw. Used on faults, scene changes and shutdown.</summary>
        internal static void ForceEnd()
        {
            GPButtonRopeWinch winch = _winch;
            try
            {
                End(false);
            }
            catch (Exception e)
            {
                Faults.LogOnce("letting go after a fault", e);
                Clear();
                try { HandRope.Hide(); } catch { }
                // A winch taken hold of from its rope was clicked by this mod, not the pointer, and nothing else unclicks
                // it; left clicked, its stock Update would turn it with the mouse.
                try
                {
                    if (winch != null && winch.IsCliked()) winch.Unclick();
                }
                catch { }
                try
                {
                    if (winch != null) WinchAccess.CurrentInput(winch) = 0f;
                }
                catch { }
            }
        }

        internal static void Tick()
        {
            // OwnsRightClick only runs from GoPointer, which skips its checks while a menu is open, so a right click let
            // go in a menu is only seen here.
            if (_rightPointer != null && !_active && !GameInput.GetKey(InputName.Activate)) _rightPointer = null;
            if (!_active) return;
            try
            {
                if (!StillAllowed()) End(true);
            }
            catch (Exception e)
            {
                Faults.Report("checking the hold", e, _winch);
            }
        }

        internal static void Draw()
        {
            if (!_active) return;
            try
            {
                if (_rope == null || _pointer == null)
                {
                    HandRope.Hide();
                    return;
                }
                // The rope's tail draws this length when it can, as part of the round rope.
                if (Tails.DrawsHeld(_winch)) HandRope.Conceal();
                else HandRope.Draw(BelayPoint(), RopeHand(BelayPoint()));
            }
            catch (Exception e)
            {
                Faults.Report("drawing the rope", e, _winch);
            }
        }
    }
}
