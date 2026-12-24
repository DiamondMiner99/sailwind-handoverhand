using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SailwindHandOverHand
{
    /// <summary>
    /// Ropes led to lamp hooks. A finished coil let go of while looking at an empty lamp hook on its boat hangs there, and
    /// its rope is led to it from its winch: it runs from the winch along the deck to under the hook (LeadPath), which is
    /// rope the hook adds, and up to the hook. Past the hook the rope is its tail as at a winch, so it hangs, is held, let
    /// go of, coiled and falls from the hook, and hauling goes by the hand's distance from the hook (Grip, through Belay).
    /// Taken from its coil on the hook, the coil stays hung while the rope is worked (BuildHookHeld), and let go near the
    /// hook it is all coiled on it again. Coiled and hung on its winch, it is led there no more. A hook picked up or given a
    /// lantern lets its rope go back to its winch, lying along the run it had; one the game unloads with its boat's items is
    /// waited for.
    ///
    /// Leads are saved with the game (GameState.modData) by the boat's saved object, the winch's place among the boat's
    /// winches and where the hook holds the rope on the boat, and led again once that rope and a hook there are found.
    /// Not sent to crewmates: a crewmate's hold, coil or lay is not drawn on a led rope.
    /// </summary>
    internal static partial class Tails
    {
        private const string SavedLeadsKey = "com.diamondminer99.handoverhand.leads";
        private const string SavedLeadsFormat = "1";
        // The view passes this near (meters) where a lamp hook holds a rope to aim at it, within AimReach and a little.
        private const float HookAimSlop = 0.25f;
        // A saved lead's hook is the lamp hook on its boat holding a rope this near where it was saved (meters).
        private const float SavedHookNear = 0.15f;
        // Taken from its coil on a hook, the coil stays hung while it has at least this much rope (meters); once off, it hangs
        // there again with the second, so it does not go on and off with every small move.
        private const float LeastHookHank = 0.3f;
        private const float HookHankAgain = 0.6f;
        // The run to a lamp hook goes from lying to tight in the first of these (seconds) once the rope is pulled, and back
        // down onto the deck in the second.
        private const float LeadTightens = 0.2f;
        private const float LeadSlackens = 0.35f;
        // The run on its way between the two is drawn in this many pieces.
        private const int LeadPieces = 40;
        // The most looks along a line FindTaut takes to follow the way a run lies, and again to draw its corners in; and how
        // many places along that way, this far up off the deck (meters), it looks to at a time.
        private const int TautLooks = 300;
        private const int TautPlaces = 24;
        private const float TautRise = 0.1f;
        // Looked for this far out round a hook (meters) for what it is on (HookOutward).
        private const float HookWallReach = 0.4f;

        private sealed class SavedLead
        {
            public int Boat, Winch;
            public Vector3 HookLocal;
            // Scans it has waited for its winch's rail edge and deck, its hook found (SavedLeadWaits).
            public int Waits;
        }

        // A saved lead waits this many scans for its winch's side, rail edge and deck to be told, so its run goes over the
        // rail; past that it is led as things are, and laid again if they are told later (ReLayLead).
        private const int SavedLeadWaits = 5;

        private static readonly List<SavedLead> _savedLeads = new List<SavedLead>();
        private static readonly List<ShipItemLampHook> _hooks = new List<ShipItemLampHook>();
        private static readonly List<GPButtonRopeWinch> _boatWinchList = new List<GPButtonRopeWinch>();
        private static readonly List<Tail> _unlead = new List<Tail>();
        // The run from the winch to the hook as drawn in front of the rope (Commit).
        private static readonly List<Vector3> _leadPts = new List<Vector3>();
        // Whether a lantern hangs on a hook (its private occupied). Unread (a game update renamed it), no hook counts as
        // having one.
        private static readonly AccessTools.FieldRef<ShipItemLampHook, bool> _hookOccupied = HookOccupiedField();

        private static AccessTools.FieldRef<ShipItemLampHook, bool> HookOccupiedField()
        {
            try
            {
                FieldInfo field = AccessTools.DeclaredField(typeof(ShipItemLampHook), "occupied");
                if (field == null || field.FieldType != typeof(bool) || field.IsStatic) return null;
                return AccessTools.FieldRefAccess<ShipItemLampHook, bool>(field);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Whether t's rope is led to a lamp hook (the hook may be gone since; CheckLeads lets it go then).</summary>
        private static bool Led(Tail t)
        {
            return !ReferenceEquals(t.Lead, null);
        }

        /// <summary>Where t's tail starts: the lamp hook it is led to, or its winch's belay.</summary>
        private static Vector3 BelayOf(Tail t)
        {
            if (!Led(t)) return t.Rope.transform.position;
            return t.Lead != null ? HookPoint(t.Lead) : t.Frame.TransformPoint(t.LeadHookLocal);
        }

        /// <summary>
        /// Where the rope held on this winch is held from (Grip): the lamp hook it is led to while the tails are drawn, or
        /// the rope's own belay.
        /// </summary>
        internal static Vector3 Belay(GPButtonRopeWinch winch, RopeController rope)
        {
            try
            {
                Tail t;
                if (!_stoodDown && winch != null && Showing() && _tails.TryGetValue(winch, out t) && Led(t) && Intact(t))
                    return BelayOf(t);
            }
            catch
            {
            }
            return rope.transform.position;
        }

        /// <summary>The lamp hook this winch's rope is led to while the tails are drawn, or null (Grip's hold ends when it changes).</summary>
        internal static object LeadOf(GPButtonRopeWinch winch)
        {
            try
            {
                Tail t;
                if (!_stoodDown && winch != null && Showing() && _tails.TryGetValue(winch, out t) && Led(t)) return t.Lead;
            }
            catch
            {
            }
            return null;
        }

        /// <summary>Where a lamp hook holds what hangs on it: its joint's anchor, as a lantern hangs, or the hook itself.</summary>
        private static Vector3 HookPoint(ShipItemLampHook hook)
        {
            ConfigurableJoint joint = hook.GetComponent<ConfigurableJoint>();
            if (joint != null)
            {
                Vector3 at = hook.transform.TransformPoint(joint.anchor);
                if ((at - hook.transform.position).sqrMagnitude < 1f) return at;
            }
            return hook.transform.position;
        }

        /// <summary>The boat's saved object, which items on it are kept under (ShipItem.EnterBoat).</summary>
        private static Transform Root(Tail t)
        {
            if (t.Root == null && t.Frame != null)
            {
                SaveableObject saved = t.Frame.GetComponentInParent<SaveableObject>();
                t.Root = saved != null ? saved.transform : t.Frame;
            }
            return t.Root;
        }

        /// <summary>
        /// Whether a lamp hook is placed on t's boat: the player's own (the game's sold: bought, no longer the shop's) and
        /// not picked up.
        /// </summary>
        private static bool HookOn(Tail t, ShipItemLampHook hook)
        {
            if (hook == null || !hook.gameObject.activeInHierarchy || hook.held != null || !hook.sold || t.Frame == null) return false;
            Transform boat = hook.currentActualBoat;
            Transform root = Root(t);
            if (boat == null || root == null) return false;
            if (boat.parent == root || boat.IsChildOf(root) || hook.transform.IsChildOf(t.Frame)) return true;
            // The boat the game files the hook under (ShipItem.EnterBoat: its saved object), told by its save index.
            SaveableObject hookBoat = boat.parent != null ? boat.parent.GetComponent<SaveableObject>() : null;
            SaveableObject ropeBoat = root.GetComponent<SaveableObject>();
            return hookBoat != null && ropeBoat != null && hookBoat.sceneIndex == ropeBoat.sceneIndex;
        }

        private static bool Occupied(ShipItemLampHook hook)
        {
            if (_hookOccupied == null) return false;
            try
            {
                return _hookOccupied(hook);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>A lamp hook on t's boat with nothing on it: no lantern, and no other rope led to it.</summary>
        private static bool HookFree(Tail t, ShipItemLampHook hook)
        {
            if (!HookOn(t, hook) || Occupied(hook)) return false;
            foreach (var o in _tails.Values)
                if (!ReferenceEquals(o, t) && ReferenceEquals(o.Lead, hook)) return false;
            return true;
        }

        /// <summary>
        /// The lamp hook a finished coil in the hand is let go of at (FinishCoil): the one the pointer is on, or the one the
        /// view passes nearest, on t's boat, within HangReach of the hand, free or the one t is led to already. Null for none.
        /// </summary>
        private static ShipItemLampHook AimedHook(Tail t, Vector3 hand)
        {
            if (_mouse == null || !Plugin.HookLeads.Value) return null;
            GoPointerButton on = _pointedAt != null ? _pointedAt(_mouse) : null;
            // Looking at its own winch: meant for the winch, with a hook beside it or not.
            if (on != null && ReferenceEquals(on, t.Winch)) return null;
            ShipItemLampHook pointed = on as ShipItemLampHook;
            if (pointed != null && (ReferenceEquals(pointed, t.Lead) || HookFree(t, pointed))
                && Vector3.Distance(hand, HookPoint(pointed)) <= HangReach)
                return pointed;
            Transform view = _mouse.transform;
            Vector3 origin = view.position, dir = view.forward;
            ShipItemLampHook best = null;
            float bestOff = HookAimSlop;
            RefreshHooks(false);
            foreach (var h in _allHooks)
            {
                if (h == null || !(ReferenceEquals(h, t.Lead) || HookFree(t, h))) continue;
                Vector3 p = HookPoint(h);
                if (Vector3.Distance(hand, p) > HangReach) continue;
                Vector3 v = p - origin;
                float along = Vector3.Dot(v, dir);
                if (along <= 0f || along > AimReach + LowReach) continue;
                float off = (v - dir * along).magnitude;
                if (off < bestOff && HookSeen(origin, h, p))
                {
                    bestOff = off;
                    best = h;
                }
            }
            return best;
        }

        /// <summary>Whether nothing is between the view and a lamp hook (a bulkhead it is behind, the deck over it), but the hook itself.</summary>
        private static bool HookSeen(Vector3 origin, ShipItemLampHook hook, Vector3 at)
        {
            Vector3 way = at - origin;
            float far = way.magnitude - 0.1f;
            RaycastHit hit;
            return far <= 0f || !Physics.Raycast(origin, way.normalized, out hit, far, PointerLayers, QueryTriggerInteraction.Ignore)
                || hit.collider.transform.IsChildOf(hook.transform);
        }

        // Every lamp hook in the scene, looked for again at most once a second (a whole-scene search), only while a coil is
        // being finished or hung.
        private static ShipItemLampHook[] _allHooks = new ShipItemLampHook[0];
        private static float _allHooksAt = -100f;

        private static void RefreshHooks(bool now)
        {
            if (!now && Time.unscaledTime < _allHooksAt) return;
            _allHooks = Object.FindObjectsOfType<ShipItemLampHook>();
            _allHooksAt = Time.unscaledTime + 1f;
        }

        /// <summary>
        /// While a finished coil is in the hand, the lamp hook it would hang on if let go now is shown as looked at, outlined
        /// as the game outlines what the view is on.
        /// </summary>
        private static void ShowAimedHook(Tail t)
        {
            if (_mouse == null || _carryFrom < 0f || !Plugin.HookLeads.Value) return;
            ShipItemLampHook hook = AimedHook(t, CoilHand());
            if (hook != null) hook.Look(_mouse);
        }

        // Finished coils that went to their winch or dropped with lamp hooks near, logged with why each hook took nothing.
        private static int _hookLogs;
        private const int LoggedHookMisses = 20;

        /// <summary>For reports: each lamp hook within 4 m of the hand when a finished coil was not hung on one, and why.</summary>
        private static void LogHookMiss(Tail t, Vector3 hand)
        {
            if (_hookLogs >= LoggedHookMisses || _mouse == null || !Plugin.HookLeads.Value) return;
            try
            {
                RefreshHooks(true);
                Transform view = _mouse.transform;
                Transform root = Root(t);
                GoPointerButton on = _pointedAt != null ? _pointedAt(_mouse) : null;
                var sb = new StringBuilder();
                int near = 0;
                foreach (var h in _allHooks)
                {
                    if (h == null) continue;
                    Vector3 p = HookPoint(h);
                    float d = Vector3.Distance(hand, p);
                    if (d > 4f) continue;
                    near++;
                    Vector3 v = p - view.position;
                    float along = Vector3.Dot(v, view.forward);
                    float off = (v - view.forward * along).magnitude;
                    Vector3 under;
                    bool deck = TryDeck(t, p, 0.05f, 3f, out under, true);
                    Transform cab = h.currentActualBoat;
                    sb.Append(" [").Append(h.name)
                        .Append(": hand ").Append(d.ToString("0.00", CultureInfo.InvariantCulture))
                        .Append(" m, off the view ").Append(off.ToString("0.00", CultureInfo.InvariantCulture))
                        .Append(" m at ").Append(along.ToString("0.00", CultureInfo.InvariantCulture))
                        .Append(" m, active ").Append(h.gameObject.activeInHierarchy)
                        .Append(", held ").Append(h.held != null).Append(", bought ").Append(h.sold)
                        .Append(", on ").Append(cab != null ? cab.name + " in " + (cab.parent != null ? cab.parent.name + " #" + cab.parent.GetInstanceID() : "nothing") : "no boat")
                        .Append(", same boat ").Append(HookOn(t, h)).Append(", lantern ").Append(Occupied(h))
                        .Append(", deck under ").Append(deck)
                        .Append(", hold point ").Append((p - h.transform.position).magnitude.ToString("0.00", CultureInfo.InvariantCulture)).Append(" m off it]");
                }
                _hookLogs++;
                // Items near the hand, with their kind: a hanger that is not the game's lamp hook shows here.
                var items = new StringBuilder();
                int count = 0;
                foreach (var item in Object.FindObjectsOfType<ShipItem>())
                {
                    if (item == null || item.held != null || Vector3.Distance(hand, item.transform.position) > 2.5f) continue;
                    if (count++ >= 12) break;
                    items.Append(" ").Append(item.name).Append(" (").Append(item.GetType().Name).Append(")");
                }
                Plugin.Log.LogInfo("Coil of " + t.Rope.name + " (rope's boat " + (root != null ? root.name + " #" + root.GetInstanceID() : "unknown")
                    + ", frame " + (t.Frame != null ? t.Frame.name + " #" + t.Frame.GetInstanceID() : "none") + ") not hung on a lamp hook; pointer on "
                    + (on != null ? on.name + " (" + on.GetType().Name + ")" : "nothing") + ";"
                    + (near > 0 ? sb.ToString() : " no lamp hook within 4 m.") + " Items near the hand:" + (count > 0 ? items.ToString() : " none") + ".");
            }
            catch
            {
            }
        }

        /// <summary>
        /// Leads t's rope to a lamp hook: its run from under the winch (over its rail's edge, when it is on one) along the
        /// deck to under the hook, laid as rope let go of is (LayTo). False, and nothing changed, when the hook is not free
        /// or there is no deck under it.
        /// </summary>
        private static bool LeadTo(Tail t, ShipItemLampHook hook)
        {
            if (!Intact(t) || !HookFree(t, hook)) return false;
            float radius = Radius(t);
            Vector3 up = t.Frame.up;
            Vector3 at = HookPoint(hook);
            Vector3 under;
            if (!TryDeck(t, at, 0.05f, 3f, out under, true)) return false;
            Vector3 outward = HookOutward(t, at);
            LayLead(t, under + up * radius, radius);
            t.Lead = hook;
            t.LeadHookLocal = t.Frame.InverseTransformPoint(at);
            t.LeadPull = 0f;
            t.LeadOutLocal = t.Frame.InverseTransformDirection(outward);
            t.HookHeld = t.HookTaken = false;
            ForgetSaved(t);
            t.Dirty = true;
            return true;
        }

        /// <summary>
        /// Lays t's run (LeadPath) from under its winch, over its rail's edge when it is on one, along the deck to end (under
        /// its lamp hook).
        /// </summary>
        private static void LayLead(Tail t, Vector3 end, float radius)
        {
            // Pulled tight from here, it is worked out again.
            t.LeadTight.Clear();
            // Laid in the tail's Path, as the winch's own (its lead taken off for that), the Path kept as it was.
            ShipItemLampHook had = t.Lead;
            _moved.Clear();
            _moved.AddRange(t.Path);
            int mid = t.MidIndex, foot = t.FootIndex;
            bool guessed = t.PathGuessed;
            try
            {
                t.Lead = null;
                t.Path.Clear();
                Vector3 winchDeck = WinchDeck(t, radius);
                t.Path.Add(t.Frame.InverseTransformPoint(winchDeck));
                Vector3 from = OverEdge(t, winchDeck, radius, false);
                LayTo(t, from, end, radius);
                t.LeadPath.Clear();
                t.LeadPath.AddRange(t.Path);
                t.LeadFoot = Mathf.Clamp(t.FootIndex, 0, t.LeadPath.Count - 1);
            }
            finally
            {
                t.Path.Clear();
                t.Path.AddRange(_moved);
                t.MidIndex = mid;
                t.FootIndex = foot;
                t.PathGuessed = guessed;
                t.Lead = had;
            }
        }

        /// <summary>
        /// The rail edge or the deck under a led rope's winch found, moved or lost since its run was laid: the run is laid
        /// again, to where it ends under the hook.
        /// </summary>
        private static void ReLayLead(Tail t)
        {
            if (!Led(t) || t.LeadPath.Count == 0) return;
            LayLead(t, t.Frame.TransformPoint(t.LeadPath[t.LeadPath.Count - 1]), Radius(t));
            t.Dirty = true;
        }

        /// <summary>
        /// The way out from what a lamp hook is on, level: away from the nearest of the boat within HookWallReach round it,
        /// or toward the boat's middle when nothing is that near.
        /// </summary>
        private static Vector3 HookOutward(Tail t, Vector3 at)
        {
            Vector3 up = t.Frame.up;
            Vector3 ahead = Vector3.ProjectOnPlane(t.Frame.forward, up);
            if (ahead.sqrMagnitude < 1e-6f) ahead = Vector3.ProjectOnPlane(t.Frame.right, up);
            ahead.Normalize();
            Transform visual, walk;
            if (DeckSpace(t, out visual, out walk))
            {
                float nearest = float.MaxValue;
                Vector3 wall = Vector3.zero;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 dir = Quaternion.AngleAxis(45f * k, up) * ahead;
                    Vector3 hit;
                    float d = CastOnBoat(visual, walk, at, dir, HookWallReach, out hit);
                    if (d < nearest)
                    {
                        nearest = d;
                        wall = dir;
                    }
                }
                if (nearest < float.MaxValue) return -wall;
            }
            Vector3 local = t.Frame.InverseTransformPoint(at);
            Vector3 middle = Vector3.ProjectOnPlane(t.Frame.TransformDirection(new Vector3(local.x >= 0f ? -1f : 1f, 0f, 0f)), up);
            return middle.sqrMagnitude > 1e-6f ? middle.normalized : ahead;
        }

        /// <summary>The way out from what t's lamp hook is on, level, in world space.</summary>
        private static Vector3 LeadOut(Tail t)
        {
            Vector3 up = t.Frame.up;
            Vector3 o = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.LeadOutLocal), up);
            if (o.sqrMagnitude < 1e-6f) o = Vector3.ProjectOnPlane(t.Frame.forward, up);
            return o.normalized;
        }

        /// <summary>A coil all in the hand hung back on its winch: led to a lamp hook no more.</summary>
        private static void ClearLead(Tail t)
        {
            // Nor when its lamp hook is found again, for one still waited for (ApplySavedLeads).
            ForgetSaved(t);
            if (!Led(t)) return;
            t.Lead = null;
            t.LeadPath.Clear();
            t.HookHeld = t.HookTaken = false;
            t.Dirty = true;
        }

        /// <summary>
        /// Each frame: a rope led to a lamp hook that is picked up, off the boat or given a lantern goes back to
        /// its winch (Unlead). One still there is followed where it holds the rope. One the game took away with its boat's
        /// items (BoatLocalItems: the boat out of range, or recovered) is waited for (SuspendLead).
        /// </summary>
        private static void CheckLeads()
        {
            // Not while the game moves things about (a load, a shipyard), when a hook can seem off its boat for a moment.
            // Nor during a recovery, when the game takes the boat's items away and puts them back.
            if (GameState.currentlyLoading || GameState.currentShipyard != null || GameState.recovering) return;
            bool on = Plugin.HookLeads.Value;
            Vector3 me = Me();
            _unlead.Clear();
            foreach (var t in _tails.Values)
            {
                if (!Led(t)) continue;
                ShipItemLampHook hook = t.Lead;
                // Gone altogether: only with its boat's items, since one picked up (to sell it, say) let its rope go then.
                if (on && Intact(t) && hook == null)
                {
                    _unlead.Add(t);
                    continue;
                }
                // A hook switched off with its boat out of range, as far items can be, is not taken for gone.
                if (on && Intact(t) && hook != null && !hook.gameObject.activeInHierarchy) continue;
                if (on && Intact(t) && (t.Winch.transform.position - me).sqrMagnitude > ShowDistance * ShowDistance) continue;
                if (on && Intact(t) && hook != null && HookOn(t, hook) && !Occupied(hook))
                {
                    Vector3 at = t.Frame.InverseTransformPoint(HookPoint(hook));
                    if ((at - t.LeadHookLocal).sqrMagnitude * t.Frame.lossyScale.x * t.Frame.lossyScale.x > 1e-4f)
                    {
                        t.LeadHookLocal = at;
                        t.LeadTight.Clear();
                        t.Dirty = true;
                    }
                    continue;
                }
                _unlead.Add(t);
            }
            foreach (var t in _unlead)
            {
                if (on && Intact(t) && t.Lead == null) SuspendLead(t);
                else
                {
                    if (!Intact(t)) KeepLead(t);
                    Unlead(t);
                }
            }
            _unlead.Clear();
        }

        /// <summary>
        /// A led rope gone from its winch, which now has another (its sail changed at a shipyard): its lead kept as a saved one
        /// is, for the winch's new rope (ApplySavedLeads).
        /// </summary>
        private static void KeepLead(Tail t)
        {
            if (!Led(t) || !Plugin.HookLeads.Value || t.Frame == null || t.Winch == null || t.Winch.rope == null
                || ReferenceEquals(t.Winch.rope, t.Rope)) return;
            int boat, winch;
            if (!LeadIds(t, out boat, out winch)) return;
            ForgetSaved(t);
            _savedLeads.Add(new SavedLead { Boat = boat, Winch = winch, HookLocal = t.LeadHookLocal });
        }

        /// <summary>
        /// Its lamp hook taken away with its boat's items, which the game makes anew when the boat is back in range: the rope
        /// hangs on its winch, as after a load, and its lead is kept as a saved one is, led again once a hook is there
        /// (ApplySavedLeads).
        /// </summary>
        private static void SuspendLead(Tail t)
        {
            t.HookHeld = t.HookTaken = false;
            bool hung = t.Hung;
            if (Grip.Holds(t.Winch)) Grip.End(true);
            if (ReferenceEquals(_coiling, t)) FinishCoil(false);
            Vector3 hookLocal = t.LeadHookLocal;
            t.Lead = null;
            t.LeadPath.Clear();
            Hang(t);
            // For the crew it hung on its winch already, if it hung on the hook.
            t.LaySend = !hung;
            int boat, winch;
            if (!LeadIds(t, out boat, out winch)) return;
            ForgetSaved(t);
            _savedLeads.Add(new SavedLead { Boat = boat, Winch = winch, HookLocal = hookLocal });
        }

        /// <summary>
        /// Its lamp hook gone: the rope goes back to its winch. Held or coiled, it is let go of; hung on the hook, its coil
        /// falls under it; then the rope lies from under the winch along the run it had to the hook, and on as it lay, and
        /// falls there from as it was drawn.
        /// </summary>
        private static void Unlead(Tail t)
        {
            t.HookHeld = t.HookTaken = false;
            if (!Intact(t))
            {
                t.Lead = null;
                t.LeadPath.Clear();
                return;
            }
            if (Grip.Holds(t.Winch)) Grip.End(true);
            if (ReferenceEquals(_coiling, t)) FinishCoil(false);
            if (t.Hung) Capsize(t);
            bool moved = false;
            if (t.LeadPath.Count > 0)
            {
                int foot, mid;
                // The pile as the rope is now, which may not have been drawn since its winch last turned.
                SyncPile(t);
                JoinRun(t, _moved, out foot, out mid);
                moved = FitRun(t, _moved, ref foot, ref mid, ref t.MidMeters);
                t.Path.Clear();
                t.Path.AddRange(_moved);
                t.MidIndex = mid;
                t.FootIndex = foot;
                t.PathGuessed = false;
            }
            t.Lead = null;
            t.LeadPath.Clear();
            ForgetSaved(t);
            // The coil set down where the rope from the winch reaches.
            if (moved) SetMid(t, Radius(t), Mathf.Max(0f, Meters(t) - t.PileMeters));
            t.Dirty = true;
            // From as it was drawn, the run included, to as it lies now, for the crew too.
            StartFall(t);
            t.LaySend = true;
        }

        /// <summary>
        /// A led rope's Path as it lies from under the winch along the run to its hook and on, into into: Path itself starts on
        /// the deck under the hook, where the run ends. foot: where the rope the winch hauled in lies piled, under the hook as
        /// it lay; mid: a dropped coil's place (MidIndex).
        /// </summary>
        private static void JoinRun(Tail t, List<Vector3> into, out int foot, out int mid)
        {
            into.Clear();
            into.AddRange(t.LeadPath);
            for (int i = 1; i < t.Path.Count; i++) into.Add(t.Path[i]);
            foot = t.LeadPath.Count - 1;
            mid = t.MidIndex >= 0 ? t.MidIndex + foot : -1;
        }

        /// <summary>
        /// Fits a joined run (JoinRun) to the rope there is, since the run to a hook is rope the hook adds: where the rope from
        /// the winch does not reach, what the winch hauled in lies piled at its own foot, and a dropped coil lies nearer the
        /// winch, or is smaller, with nothing past it (CoilPlace). Whether the coil changed for that.
        /// </summary>
        private static bool FitRun(Tail t, List<Vector3> path, ref int foot, ref int mid, ref float midMeters)
        {
            float scale = Mathf.Max(1e-3f, t.Frame.lossyScale.x);
            float left = TailFor(t.Rope) - Vector3.Distance(t.Rope.transform.position, t.Frame.TransformPoint(path[0]))
                - Mathf.Max(0f, t.PileMeters);
            _coilAlong.Clear();
            _coilAlong.Add(0f);
            for (int i = 1; i < path.Count; i++) _coilAlong.Add(_coilAlong[i - 1] + Vector3.Distance(path[i - 1], path[i]) * scale);
            if (_coilAlong[Mathf.Clamp(foot, 0, path.Count - 1)] > left) foot = t.LeadFoot;
            if (mid < 0 || _coilAlong[mid] <= left - midMeters) return false;
            int place = CoilPlace(t, path, mid, left, midMeters);
            path.RemoveRange(place + 1, path.Count - place - 1);
            mid = place;
            foot = Mathf.Min(foot, mid);
            midMeters = Mathf.Max(0.05f, left - _coilAlong[place]);
            return true;
        }

        // How much rope lies along a joined run to each of its points (FitRun), reused.
        private static readonly List<float> _coilAlong = new List<float>();
        // A coil that has to lie nearer its winch for want of rope is made no smaller than this (meters) to reach room for it.
        private const float LeastMovedCoil = 0.5f;

        /// <summary>
        /// Which point of a joined run a dropped coil lies at, up to mid, for left meters of rope along it: the furthest that
        /// leaves the coil its size where the deck has room for it (CoilRoom); then one further on, for a smaller coil; and
        /// with room nowhere, the furthest it reaches that is not on a face. Never before the deck at the winch's foot.
        /// </summary>
        private static int CoilPlace(Tail t, List<Vector3> path, int mid, float left, float size)
        {
            float radius = Radius(t);
            int first = Mathf.Clamp(t.LeadFoot, 0, mid);
            float whole = left - size, most = left - Mathf.Min(size, LeastMovedCoil);
            for (int i = mid; i >= first; i--)
                if (_coilAlong[i] <= whole && CoilRoom(t, path, i, radius)) return i;
            for (int i = first; i <= mid && _coilAlong[i] <= most; i++)
                if (_coilAlong[i] > whole && CoilRoom(t, path, i, radius)) return i;
            for (int i = mid; i > first; i--)
                if (_coilAlong[i] <= most && !OnFace(path, i) && (i + 1 >= path.Count || !OnFace(path, i + 1))) return i;
            return first;
        }

        /// <summary>Whether path (Frame space) comes to its point i up or down a face, not along the deck.</summary>
        private static bool OnFace(List<Vector3> path, int i)
        {
            Vector3 way = path[i] - path[i - 1];
            return Mathf.Abs(way.y) > 0.7f * way.magnitude;
        }

        /// <summary>
        /// Whether a coil that ends the rope at path's point i has deck to lie on and nothing in its way, on the side of the
        /// way the rope comes to it that it is heaped on (AppendHeap).
        /// </summary>
        private static bool CoilRoom(Tail t, List<Vector3> path, int i, float radius)
        {
            Vector3 up = t.Frame.up;
            Vector3 at = t.Frame.TransformPoint(path[i]);
            Vector3 ahead = i > 0 ? Vector3.ProjectOnPlane(at - t.Frame.TransformPoint(path[i - 1]), up) : Vector3.zero;
            if (ahead.sqrMagnitude < 1e-6f && i + 1 < path.Count) ahead = Vector3.ProjectOnPlane(t.Frame.TransformPoint(path[i + 1]) - at, up);
            if (ahead.sqrMagnitude < 1e-6f) return false;
            ahead.Normalize();
            // The side AppendHeap lays it on.
            Vector3 side = Vector3.Cross(up, ahead);
            if (HeapBlocked(t, at, ahead, side, radius))
            {
                side = -side;
                if (HeapBlocked(t, at, ahead, side, radius)) return false;
            }
            // And between the ways that looks: a post by its far corners.
            Vector3 center = at + side * HeapRadius, found;
            float wide = (HeapRadius + 0.08f) * 0.7071f;
            return StaysOnDeck(t, at, center + (side + ahead) * wide, radius, out found)
                && StaysOnDeck(t, at, center + (side - ahead) * wide, radius, out found);
        }

        /// <summary>
        /// The run from the winch to its lamp hook (_leadPts, world space), drawn in front of the rope past the hook: down
        /// from the belay onto the deck (as Sag), along the deck to under the hook; the rope goes up from there to the hook,
        /// where what is built starts. Returns how many points; 0 with no lead.
        /// </summary>
        private static int LeadPrefix(Tail t)
        {
            _leadPts.Clear();
            if (!Led(t) || t.LeadPath.Count == 0 || t.Rope == null) return 0;
            Vector3 up = t.Frame.up;
            Vector3 belay = t.Rope.transform.position;
            _leadPts.Add(belay);
            Vector3 p0 = t.Frame.TransformPoint(t.LeadPath[0]);
            int next = 1;
            float want = Mathf.Min(SagMeters, Vector3.Dot(belay - p0, up) * 0.6f);
            if (want >= 0.05f && t.LeadPath.Count > 1)
            {
                // From a winch on a rail, onto the cap before the edge the run goes over, not through its corner (as Sag).
                int limit = t.LeadPath.Count - 1;
                if (t.HasEdge && (t.LeadPath[1] - t.EdgeLocal).sqrMagnitude * t.Frame.lossyScale.x * t.Frame.lossyScale.x < 0.01f)
                    limit = 1;
                Vector3 touch = t.Frame.TransformPoint(t.LeadPath[limit]);
                next = limit;
                float walked = 0f;
                Vector3 from = p0;
                for (int i = 1; i <= limit; i++)
                {
                    Vector3 to = t.Frame.TransformPoint(t.LeadPath[i]);
                    float d = Vector3.Distance(from, to);
                    if (walked + d >= want)
                    {
                        touch = Vector3.Lerp(from, to, d > 0f ? (want - walked) / d : 0f);
                        next = i;
                        break;
                    }
                    walked += d;
                    from = to;
                }
                for (int i = 1; i <= SagPieces; i++)
                {
                    float f = (float)i / SagPieces;
                    _leadPts.Add((1f - f) * (1f - f) * belay + 2f * (1f - f) * f * p0 + f * f * touch);
                }
            }
            else
            {
                _leadPts.Add(p0);
            }
            for (int i = next; i < t.LeadPath.Count; i++)
            {
                Vector3 p = t.Frame.TransformPoint(t.LeadPath[i]);
                if ((p - _leadPts[_leadPts.Count - 1]).sqrMagnitude > 1e-6f) _leadPts.Add(p);
            }
            if (t.LeadPull > 0f && t.LeadTight.Count >= 2) PullLead(t);
            return _leadPts.Count;
        }

        // ---- the run pulled tight ----

        // The run pulled tight, in world space, and rope lengths along a run, reused.
        private static readonly List<Vector3> _tightPts = new List<Vector3>();
        private static readonly List<Vector3> _pulled = new List<Vector3>();
        private static readonly List<float> _lieAlong = new List<float>();
        private static readonly List<float> _tightAlong = new List<float>();
        private static int _looks;

        /// <summary>
        /// Each frame a led rope is drawn: its run comes up tight off the deck once the rope is pulled from the hook
        /// (Grip.Tight), and goes back down as it lay when it is loose or let go of.
        /// </summary>
        private static void EaseLead(Tail t)
        {
            bool tight = Grip.Holds(t.Winch) && Grip.Tight;
            if (tight && t.LeadTight.Count == 0) FindTaut(t);
            float to = tight ? 1f : 0f;
            if (t.LeadPull == to) return;
            t.LeadPull = !tight && !Plugin.RopeFall.Value ? 0f
                : Mathf.MoveTowards(t.LeadPull, to, Time.deltaTime / (tight ? LeadTightens : LeadSlackens));
            // Drawn again resting too, all the way down.
            t.Dirty = true;
        }

        /// <summary>
        /// The run as built lying (_leadPts, without the hook) drawn as far toward tight as it is pulled (LeadPull): each
        /// part of it on its way to the same part of the run pulled tight.
        /// </summary>
        private static void PullLead(Tail t)
        {
            Vector3 hook = BelayOf(t);
            _tightPts.Clear();
            for (int i = 0; i < t.LeadTight.Count; i++) _tightPts.Add(t.Frame.TransformPoint(t.LeadTight[i]));
            _tightPts[0] = t.Rope.transform.position;
            _tightPts[_tightPts.Count - 1] = hook;
            _pulled.Clear();
            if (t.LeadPull >= 1f)
            {
                for (int i = 0; i < _tightPts.Count - 1; i++) _pulled.Add(_tightPts[i]);
            }
            else
            {
                _leadPts.Add(hook);
                Along(_leadPts, _lieAlong);
                Along(_tightPts, _tightAlong);
                float share = Mathf.SmoothStep(0f, 1f, t.LeadPull);
                int a = 0, b = 0;
                for (int i = 0; i < LeadPieces; i++)
                {
                    float u = (float)i / LeadPieces;
                    _pulled.Add(Vector3.Lerp(AtAlong(_leadPts, _lieAlong, ref a, u), AtAlong(_tightPts, _tightAlong, ref b, u), share));
                }
            }
            _leadPts.Clear();
            _leadPts.AddRange(_pulled);
        }

        /// <summary>
        /// Works out the run pulled tight (LeadTight): straight from the belay to the hook; round one side of what stands
        /// between them, a mast or a deckhouse's edge, by the shortest way; or failing both, along the way it lies, cutting
        /// across wherever nothing is in between. Its corners are then drawn in as close as the boat lets them.
        /// </summary>
        private static void FindTaut(Tail t)
        {
            Vector3 from = t.Rope.transform.position, to = BelayOf(t);
            _tightPts.Clear();
            _tightPts.Add(from);
            Transform visual, walk;
            if (DeckSpace(t, out visual, out walk) && !ClearWay(visual, walk, from, to))
            {
                Vector3 corner;
                if (RoundCorner(visual, walk, from, to, t.Frame.up, out corner)) _tightPts.Add(corner);
                else
                {
                    // A few places along it at a time, clear of the deck's own curve, on from the furthest that can be seen.
                    Vector3 at = from, rise = t.Frame.up * TautRise;
                    int next = 0, stride = Mathf.Max(1, t.LeadPath.Count / TautPlaces);
                    _looks = 0;
                    while (next < t.LeadPath.Count && !ClearWay(visual, walk, at, to))
                    {
                        int far = -1;
                        for (int j = t.LeadPath.Count - 1; j >= next && _looks < TautLooks; j -= stride)
                        {
                            if (!ClearWay(visual, walk, at, t.Frame.TransformPoint(t.LeadPath[j]) + rise)) continue;
                            far = j;
                            break;
                        }
                        // None of those: the nearest places in turn, or the next as the rope lies.
                        for (int j = Mathf.Min(next + stride, t.LeadPath.Count) - 1; far < 0 && j >= next; j--)
                            if (ClearWay(visual, walk, at, t.Frame.TransformPoint(t.LeadPath[j]) + rise)) far = j;
                        at = t.Frame.TransformPoint(t.LeadPath[far >= 0 ? far : next]) + (far >= 0 ? rise : Vector3.zero);
                        _tightPts.Add(at);
                        next = (far >= 0 ? far : next) + 1;
                    }
                }
                _tightPts.Add(to);
                _looks = 0;
                DrawIn(visual, walk);
            }
            else _tightPts.Add(to);
            t.LeadTight.Clear();
            for (int i = 0; i < _tightPts.Count; i++) t.LeadTight.Add(t.Frame.InverseTransformPoint(_tightPts[i]));
        }

        /// <summary>
        /// Whether nothing of the boat (its walk copy) is between a and b, looked at both ways, since a line from inside a
        /// part does not see it. What is within 0.1 m of either end is what the rope is on there.
        /// </summary>
        private static bool ClearWay(Transform visual, Transform walk, Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length <= 0.15f) return true;
            d /= length;
            _looks++;
            Vector3 hit;
            return CastOnBoat(visual, walk, a + d * 0.05f, d, length - 0.15f, out hit) == float.MaxValue
                && CastOnBoat(visual, walk, b - d * 0.05f, -d, length - 0.15f, out hit) == float.MaxValue;
        }

        /// <summary>
        /// One corner that takes the rope from a to b clear of what is between them: looked for out from the middle of it, in
        /// eight directions across the way, nearest first and there the shortest way, always over the boat's deck, so never
        /// round the outside of the hull.
        /// </summary>
        private static bool RoundCorner(Transform visual, Transform walk, Vector3 a, Vector3 b, Vector3 up, out Vector3 corner)
        {
            corner = a;
            Vector3 dir = b - a;
            float length = dir.magnitude;
            if (length < 0.2f) return false;
            dir /= length;
            Vector3 near, far, hit;
            if (CastOnBoat(visual, walk, a + dir * 0.05f, dir, length, out near) == float.MaxValue) near = a;
            if (CastOnBoat(visual, walk, b - dir * 0.05f, -dir, length, out far) == float.MaxValue) far = b;
            Vector3 middle = (near + far) * 0.5f;
            Vector3 side = Vector3.Cross(up, dir);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(dir, Mathf.Abs(dir.x) < 0.9f ? Vector3.right : Vector3.forward);
            side.Normalize();
            Vector3 over = Vector3.Cross(dir, side);
            for (int k = 0; k < 14; k++)
            {
                float best = float.MaxValue;
                for (int w = 0; w < 8; w++)
                {
                    float turn = w * 45f * Mathf.Deg2Rad;
                    Vector3 q = middle + (side * Mathf.Cos(turn) + over * Mathf.Sin(turn)) * (0.1f + 0.15f * k);
                    float way = Vector3.Distance(a, q) + Vector3.Distance(q, b);
                    if (way >= best || !ClearWay(visual, walk, a, q) || !ClearWay(visual, walk, q, b)) continue;
                    if (CastOnBoat(visual, walk, q, -up, 3f, out hit) == float.MaxValue) continue;
                    best = way;
                    corner = q;
                }
                if (best < float.MaxValue) return true;
            }
            return false;
        }

        /// <summary>Draws the corners of _tightPts in toward the straight line past each, as far as the boat lets them.</summary>
        private static void DrawIn(Transform visual, Transform walk)
        {
            for (int round = 0; round < 3; round++)
            {
                for (int i = _tightPts.Count - 2; i >= 1; i--)
                {
                    if (_looks >= TautLooks) return;
                    Vector3 a = _tightPts[i - 1], p = _tightPts[i], b = _tightPts[i + 1];
                    if (ClearWay(visual, walk, a, b))
                    {
                        _tightPts.RemoveAt(i);
                        continue;
                    }
                    Vector3 ab = b - a;
                    float f = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                    Vector3 straight = a + ab * f;
                    float clear = 0f, blocked = 1f;
                    for (int k = 0; k < 6; k++)
                    {
                        float half = (clear + blocked) * 0.5f;
                        Vector3 q = Vector3.Lerp(p, straight, half);
                        if (ClearWay(visual, walk, a, q) && ClearWay(visual, walk, q, b)) clear = half;
                        else blocked = half;
                    }
                    // A little short of touching, for the rope's own width.
                    _tightPts[i] = Vector3.Lerp(p, straight, clear * 0.95f);
                }
            }
        }

        /// <summary>
        /// A coil hung on a lamp hook, from the hook (the last of pts): up over it and down its front to the hank's top,
        /// a hand's width below, out from what it is on; then the hank, loops all the same size to the rope's end, shorter
        /// over a deck they would reach (as HungPoints). It does not swing.
        /// </summary>
        private static void HookHungPoints(Tail t, float meters, float radius, List<Vector3> pts)
        {
            t.SwingFree = false;
            t.SwingFrom = t.SwingTo = -1;
            Vector3 up = t.Frame.up;
            Vector3 at = pts[pts.Count - 1];
            Vector3 outward = LeadOut(t);
            Vector3 side = Vector3.Cross(up, outward).normalized;
            pts.Add(at + up * (radius * 2f) + outward * (radius * 2f));
            Vector3 top = HookHankTop(t, at, radius);
            pts.Add(top);
            float forLoops = meters - Length(pts);
            if (forLoops <= 0.01f)
            {
                Cut(pts, meters);
                return;
            }
            AppendHookHank(t, pts, top, side, outward, up, forLoops, radius);
        }

        /// <summary>The top of the hank on a lamp hook at at: a hand's width below it, out from what it is on.</summary>
        private static Vector3 HookHankTop(Tail t, Vector3 at, float radius)
        {
            return at - t.Frame.up * BightDrop + LeadOut(t) * (radius * 4f);
        }

        /// <summary>The loops of a hank on a lamp hook from its top, sized as a winch's are (HungPoints).</summary>
        private static void AppendHookHank(Tail t, List<Vector3> pts, Vector3 top, Vector3 side, Vector3 outward, Vector3 up,
            float forLoops, float radius)
        {
            Vector3 deck;
            bool hasDeck = TryDeck(t, top, 0.05f, 3f, out deck, true);
            float room = hasDeck ? Vector3.Dot(top - deck, up) - radius : float.MaxValue;
            float tall = room >= float.MaxValue * 0.5f ? CoilHeight : Mathf.Clamp((room - 0.08f) / 1.03f, CoilHeight * 0.25f, CoilHeight);
            float wide = CoilHalfWidth;
            for (int k = 0; k < 4 && forLoops > HankLoops * LoopLength(wide, tall); k++)
                wide = Mathf.Min(wide * forLoops / (HankLoops * LoopLength(wide, tall)), CoilHalfWidth * MostWide);
            AppendLoops(pts, top, side, outward, up, forLoops, wide, tall, radius, t.Seed, hasDeck, deck, Quaternion.identity, true);
        }

        /// <summary>
        /// The rope taken from its coil on a lamp hook, held: from the hook to the hand (sagging while it is loose), through
        /// the hands as posed with Player Model, and from the hand a bight hanging back to the coil, which stays hung with
        /// the rest. False, drawing nothing, while the coil would have less than LeastHookHank (HookHankAgain once it is
        /// off): then it is off the hook and the rope is held as any other is (BuildHeld).
        /// </summary>
        private static bool BuildHookHeld(Tail t, float meters, Vector3 belay, Vector3 hand, float sign)
        {
            if (!Led(t)) return false;
            float radius = Radius(t);
            Vector3 up = t.Frame.up;
            Vector3 toward = hand, grip = hand;
            Vector3 posedToward, posedAway;
            if (Grip.ShortBy <= 0f && PlayerModelLink.TryGetHands(out posedToward, out posedAway)
                && (posedToward - hand).sqrMagnitude < HandsNear * HandsNear && (posedAway - hand).sqrMagnitude < HandsNear * HandsNear)
            {
                toward = posedToward;
                grip = posedAway;
            }
            float loose = Grip.Loose;
            // Past the hand as the hold counts it: the bight back to the coil, and the coil.
            float past = meters - (Vector3.Distance(belay, hand) + loose);
            Vector3 outward = LeadOut(t);
            Vector3 side = Vector3.Cross(up, outward).normalized;
            Vector3 top = HookHankTop(t, belay, radius);
            // The bight hangs below both ends, no lower than a little over the deck under the feet.
            Vector3 middle = (grip + top) * 0.5f;
            float apart = Vector3.Distance(grip, top);
            float lowest = Vector3.Dot(Feet(t, radius), up) + 0.05f;
            float sag = Mathf.Clamp(0.15f + 0.2f * apart, 0f, Mathf.Max(0f, Vector3.Dot(middle, up) - lowest));
            Vector3 control = middle - up * (2f * sag);
            _curve.Clear();
            _curve.Add(grip);
            for (int i = 1; i <= 12; i++)
            {
                float f = i / 12f;
                _curve.Add((1f - f) * (1f - f) * grip + 2f * (1f - f) * f * control + f * f * top);
            }
            float hank = past - Length(_curve);
            if (hank < (t.HookHeld ? LeastHookHank : HookHankAgain)) return false;

            // As BuildHeld has it, for Grip's run: the rope through the hands as drawn, over the distance to the hand.
            Vector3 real;
            if (!Grip.TryGetHand(out real)) real = hand;
            _heldOver = Vector3.Distance(belay, toward) + Vector3.Distance(toward, grip) + KnotLength(radius) - Vector3.Distance(belay, real);
            _heldOverWinch = t.Winch;
            _heldOverFrame = Time.frameCount;

            _pts.Clear();
            _pts.Add(belay);
            if (loose > 0.02f) AppendSlack(t, _pts, belay, toward, loose, up, radius);
            else
            {
                AppendQuiver(_pts, belay, toward, up, Vector3.Distance(belay, toward));
                _pts.Add(toward);
            }
            if ((grip - toward).sqrMagnitude > 1e-6f) _pts.Add(grip);
            for (int i = 1; i < _curve.Count; i++) _pts.Add(_curve[i]);
            AppendHookHank(t, _pts, top, side, outward, up, hank, radius);
            t.Landed = false;
            Commit(t, radius, sign, EndKnot.None, 1f, false, RopeTube.HandSides);
            return true;
        }

        // ---- saving ----

        /// <summary>The boat's saved object's index and the winch's place among the boat's winches, for saving its lead.</summary>
        private static bool LeadIds(Tail t, out int boat, out int winch)
        {
            boat = t.SavedBoat;
            winch = t.SavedWinch;
            if (boat >= 0 && winch >= 0) return true;
            Transform root = Root(t);
            SaveableObject saved = root != null ? root.GetComponent<SaveableObject>() : null;
            if (saved == null || t.Winch == null) return false;
            root.GetComponentsInChildren(true, _boatWinchList);
            int index = _boatWinchList.IndexOf(t.Winch);
            _boatWinchList.Clear();
            if (index < 0) return false;
            t.SavedBoat = boat = saved.sceneIndex;
            t.SavedWinch = winch = index;
            return true;
        }

        /// <summary>A saved lead for t's rope not yet led again, dropped: t's lead as it is now is what is saved.</summary>
        private static void ForgetSaved(Tail t)
        {
            if (_savedLeads.Count == 0) return;
            int boat, winch;
            if (!LeadIds(t, out boat, out winch)) return;
            _savedLeads.RemoveAll(s => s.Boat == boat && s.Winch == winch);
        }

        /// <summary>
        /// Saved leads led again once their rope is drawn, hung on its winch (as every rope is after a load), and a lamp
        /// hook on its boat holds a rope where the saved one did. Kept until then.
        /// </summary>
        private static void ApplySavedLeads()
        {
            if (_savedLeads.Count == 0 || GameState.currentlyLoading || GameState.currentShipyard != null || !Plugin.HookLeads.Value) return;
            // A copy: leading a rope drops its saved lead from the list (ForgetSaved).
            foreach (SavedLead s in _savedLeads.ToArray())
            {
                foreach (var t in _tails.Values)
                {
                    if (!Intact(t) || Led(t)) continue;
                    int boat, winch;
                    if (!LeadIds(t, out boat, out winch) || boat != s.Boat || winch != s.Winch) continue;
                    if (!t.Hung || Grip.Holds(t.Winch) || ReferenceEquals(t, _coiling)) break;
                    ShipItemLampHook hook = SavedHook(t, s.HookLocal);
                    if (hook != null && (!t.SideKnown || !t.DeckFound) && s.Waits++ < SavedLeadWaits) break;
                    if (hook != null && LeadTo(t, hook))
                    {
                        Hang(t);
                        // LeadTo forgot it already.
                        _savedLeads.Remove(s);
                    }
                    break;
                }
            }
        }

        /// <summary>The free lamp hook on t's boat holding a rope within SavedHookNear of local (Frame space), or null.</summary>
        private static ShipItemLampHook SavedHook(Tail t, Vector3 local)
        {
            Vector3 at = t.Frame.TransformPoint(local);
            ShipItemLampHook best = null;
            float bestD = SavedHookNear * SavedHookNear;
            // Every hook in the scene: the game does not always keep a hook under its boat's own object.
            RefreshHooks(false);
            foreach (var h in _allHooks)
            {
                if (h == null || !HookFree(t, h)) continue;
                float d = (HookPoint(h) - at).sqrMagnitude;
                if (d <= bestD)
                {
                    bestD = d;
                    best = h;
                }
            }
            return best;
        }

        /// <summary>Writes the leads into the game's mod data, which the game saves with the rest (SaveLoadManager).</summary>
        private static void SaveLeads()
        {
            try
            {
                if (GameState.modData == null) GameState.modData = new Dictionary<string, string>();
                var sb = new StringBuilder();
                sb.Append(SavedLeadsFormat).Append(';').Append(SaveSlots.currentSlot.ToString(CultureInfo.InvariantCulture));
                int count = 0;
                foreach (var t in _tails.Values)
                {
                    if (!Led(t) || !Intact(t)) continue;
                    int boat, winch;
                    if (!LeadIds(t, out boat, out winch)) continue;
                    AppendSaved(sb, boat, winch, t.LeadHookLocal);
                    count++;
                }
                foreach (var s in _savedLeads)
                {
                    AppendSaved(sb, s.Boat, s.Winch, s.HookLocal);
                    count++;
                }
                if (count > 0) GameState.modData[SavedLeadsKey] = sb.ToString();
                else GameState.modData.Remove(SavedLeadsKey);
            }
            catch (Exception e)
            {
                Faults.LogOnce("saving ropes led to lamp hooks", e, "Ropes led to lamp hooks may not be saved.");
            }
        }

        private static void AppendSaved(StringBuilder sb, int boat, int winch, Vector3 local)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            sb.Append(';').Append(boat.ToString(c)).Append(',').Append(winch.ToString(c)).Append(',')
                .Append(local.x.ToString("R", c)).Append(',').Append(local.y.ToString("R", c)).Append(',').Append(local.z.ToString("R", c));
        }

        /// <summary>Reads the leads from the game's mod data as it was loaded, for this save slot only.</summary>
        private static void LoadLeads()
        {
            _savedLeads.Clear();
            try
            {
                string value;
                if (GameState.modData == null || !GameState.modData.TryGetValue(SavedLeadsKey, out value) || string.IsNullOrEmpty(value))
                    return;
                string[] parts = value.Split(';');
                int slot;
                if (parts.Length < 2 || parts[0] != SavedLeadsFormat
                    || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out slot) || slot != SaveSlots.currentSlot)
                    return;
                for (int i = 2; i < parts.Length; i++)
                {
                    string[] f = parts[i].Split(',');
                    int boat, winch;
                    float x, y, z;
                    if (f.Length != 5
                        || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out boat)
                        || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out winch)
                        || !float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                        || !float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                        || !float.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out z))
                        continue;
                    if (float.IsNaN(x + y + z) || float.IsInfinity(x + y + z)) continue;
                    _savedLeads.Add(new SavedLead { Boat = boat, Winch = winch, HookLocal = new Vector3(x, y, z) });
                }
                if (_savedLeads.Count > 0) Plugin.Log.LogInfo("Ropes led to lamp hooks in this save: " + _savedLeads.Count + ".");
            }
            catch (Exception e)
            {
                _savedLeads.Clear();
                Faults.LogOnce("loading ropes led to lamp hooks", e, "Ropes led to lamp hooks hang on their winches.");
            }
        }

        /// <summary>
        /// Saving and loading leads with the game: written before a save (SaveGame, and SaveModData as the save copies the
        /// mod data), read after a load (LoadGame, and LoadModData). Fail open: without these, leads are not saved.
        /// </summary>
        internal static void InstallSaving(Harmony harmony)
        {
            try
            {
                MethodInfo save = AccessTools.DeclaredMethod(typeof(SaveLoadManager), "SaveGame", new[] { typeof(bool) });
                MethodInfo saveData = AccessTools.DeclaredMethod(typeof(SaveLoadManager), "SaveModData", Type.EmptyTypes);
                MethodInfo load = AccessTools.DeclaredMethod(typeof(SaveLoadManager), "LoadGame", new[] { typeof(int) });
                MethodInfo loadData = AccessTools.DeclaredMethod(typeof(SaveLoadManager), "LoadModData", Type.EmptyTypes);
                var savePrefix = new HarmonyMethod(typeof(Tails), nameof(SavePrefix));
                var loadPostfix = new HarmonyMethod(typeof(Tails), nameof(LoadPostfix));
                if (save != null) harmony.Patch(save, prefix: savePrefix);
                if (saveData != null) harmony.Patch(saveData, prefix: savePrefix);
                if (load != null) harmony.Patch(load, postfix: loadPostfix);
                if (loadData != null) harmony.Patch(loadData, postfix: loadPostfix);
                if (save == null && saveData == null || load == null && loadData == null)
                    Plugin.Log.LogWarning("Ropes led to lamp hooks are not saved this session: the game's save could not be found.");
            }
            catch (Exception e)
            {
                Faults.LogOnce("hooking into the game's save", e, "Ropes led to lamp hooks are not saved this session.");
            }
        }

        private static void SavePrefix()
        {
            if (_stoodDown) return;
            SaveLeads();
        }

        private static void LoadPostfix()
        {
            LoadLeads();
        }
    }
}
