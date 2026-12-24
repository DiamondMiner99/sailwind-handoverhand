using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SailwindHandOverHand
{
    /// <summary>
    /// The rope past the winch. Every sail rope on a boat the player owns has a tail: SpareMeters, plus the rope hauled in
    /// (the share of its range it is in, times its hand travel), so it grows as the rope is hauled and shrinks as it goes
    /// out. It is drawn as a round rope with the rope's own material, whichever the game has on it (the winch swaps in
    /// a scrolling copy while it is clicked), and its texture carries on from where the rope's texture ends at the belay.
    ///
    /// A tail is in one of four states:
    /// - Hung: coiled and hung on its winch's drum as a coil is hung on a belaying pin: a hank of loops all the same
    ///   size, hanging by a strap, a bight of the rope pulled up through its top and dropped over the drum. A longer
    ///   rope makes a fatter hank. An upright drum on a rail hangs it over the rail's inner edge, down the bulwark,
    ///   outside frames that stand out below the edge; a hank that would reach the deck has shorter loops.
    ///   Every tail starts this way, after a load
    ///   too, since nothing about tails is saved, and after a shipyard, which can change the boat under it. If the rope
    ///   runs while hung (a crewmate, or hauling its pair), the coil falls off to the foot of the winch, or off its rail
    ///   onto the deck inside it.
    /// - Held: while Grip holds the rope, from the belay to the hand, then down into a heap at the player's feet.
    /// - On deck: after letting go, sagging from the winch onto the deck and lying along it in easy curves where it
    ///   fell (Path), ending in a heap, or lying out loose when too short for one. Let go from off the boat, it falls at
    ///   the foot of the winch, or off its rail onto the deck inside it.
    /// - Coiling: right click held on the winch or on the rope, with nothing in hand. As at a pin, the coil starts at the
    ///   belay end:
    ///   the hand takes up rope, picking it up off the deck nearest where the player stands, and the rest slides in
    ///   along the deck where it lay, its end last. Let go of right click near the winch once it is all up and the coil
    ///   hangs on it. Let go before that, or further off, and the coil drops flat at the player's feet, any rope not yet
    ///   up running on from it to where it still lies (off the boat, it all falls at the winch).
    ///
    /// The end of a rope not hung has a stopper knot (AddKnot); a hung coil's end is tucked over the drum or into its
    /// loops.
    ///
    /// Rope hanging from the hand, held or coiled, swings, and so does a coil hanging free on a winch (Swing): as the
    /// hand moves, as the boat rolls and in the wind. Rope lying on the deck never moves.
    ///
    /// The rope is taken hold of where it is drawn (AimedRope): a left click on its hung coil, the rope on the deck or its
    /// heap starts Grip's hold, and the winch keeps its stock controls, mouse or keyboard. Tails are drawn whichever the
    /// winch controls are set to.
    ///
    /// Only what is drawn changes; the rope's length and the sail are the game's. Faults stand the tails down for the
    /// session and leave hauling alone: a click on the winch takes hold again, with the winch controls on mouse, and Grip
    /// draws HandRope's strip.
    /// </summary>
    internal static partial class Tails
    {
        // Rope past the belay with the rope all the way out.
        private const float SpareMeters = 5f;
        private const float MaxMeters = 80f;
        // A coil's loops, hung or in the hand: teardrops this wide at their widest and this tall, about 1.1 m of rope
        // each, coiled by forearm's length, all the same size.
        private const float CoilHalfWidth = 0.14f;
        private const float CoilHeight = 0.45f;
        private const int LoopSegments = 24;
        // The most of sin(a) * sin(a / 2), the teardrop's width at its widest.
        private const float TeardropWidest = 0.7698f;
        // A hung hank's top is this far below its drum (or the edge it hangs over), a hand's width of strap.
        private const float BightDrop = 0.08f;
        // Meters of rope a second that coiling takes up.
        private const float CoilSpeed = 1.2f;
        // Right click let go this many seconds before the coil is all up still hangs it, and the rope left to coil then
        // (CoilState).
        private const float HangLeeway = 0.3f;
        private static float _coilLeft;
        // The hand has to be this close to the winch's hook for a finished coil to hang there.
        private const float HangReach = 2f;
        // Finished coils let go by right click that dropped instead of hanging, logged this session (FinishCoil), and the
        // most.
        private static int _coilDropsLogged;
        private const int LoggedCoilDrops = 20;
        // A hung coil whose rope runs this many meters (a crewmate easing it, or hauling its pair) falls off the winch.
        private const float CapsizeMeters = 0.05f;
        // No rope runs faster than this (the stock quick release on a long rope is about 12 m/s); a length that jumps
        // further in one frame, and at least JumpMeters, was set from outside (a crewmate's boat arriving), and a hung
        // coil stays hung.
        private const float FastestRun = 20f;
        private const float JumpMeters = 3f;
        private const float ShowDistance = 60f;
        private const float ScanSeconds = 2f;
        // A rope's loose end lies out in pieces this long (AppendLoose); a rope let go of wanders up to WanderMeters to
        // either side as it lies (LayTo).
        private const float DeckStep = 0.2f;
        private const float WanderMeters = 0.12f;
        // Slack rope from a winch comes down onto the deck this far along it at most.
        private const float SagMeters = 0.4f;
        // The points of that curve (Sag).
        private const int SagPieces = 8;
        // Rope let go of falls to the deck (BuildFalling): each part of it straight down as a thing dropped does, by how
        // far it has to drop, in no less than FallLeast seconds and no more than FallMost; from FallDrift of the way
        // through that it starts across to where it comes to lie, settling there FallSettle seconds a meter across after
        // it is down (FallSettleMost at most). Its points are no closer along it than FallStep meters.
        private const float FallGravity = 9.81f;
        private const float FallLeast = 0.1f;
        private const float FallMost = 0.7f;
        private const float FallDrift = 0.5f;
        private const float FallSettle = 0.3f;
        private const float FallSettleMost = 0.25f;
        // A part with more than FallSlide meters to go across (rope let go of out past a rail) starts across sooner, the
        // more so the further across it goes for how far it drops, and comes down the last of the way only as it gets
        // there, all of that from twice FallSlide across: so it does not land short and slide along the deck to its
        // place through what stands between.
        private const float FallSlide = 0.1f;
        private const float FallStep = 0.004f;
        // A rope gone taut quivers (BuildHeld): up to QuiverMost meters, QuiverPerSpeed for each meter a second the
        // player was walking, less on a span shorter than QuiverSpan; QuiverBeat times a second, dying away by
        // QuiverFade seconds, and not drawn past QuiverSeconds.
        private const float QuiverMost = 0.05f;
        private const float QuiverPerSpeed = 0.015f;
        private const float QuiverSpan = 2f;
        private const float QuiverBeat = 9f;
        private const float QuiverFade = 0.14f;
        private const float QuiverSeconds = 0.7f;
        private const int QuiverPieces = 14;
        // Rope on the deck goes over a rise or drop this high; anything taller is in its way.
        private const float StepHeight = 0.08f;
        private const float HeapRadius = 0.2f;
        // A heap stacks this many layers before it spreads instead.
        private const float HeapLayers = 4f;
        // An end this long or shorter lies out loose, bending this much (radians) back and forth every LooseWave meters;
        // a heap starts once there is more.
        private const float LooseMeters = 1.2f;
        private const float LooseBend = 0.6f;
        private const float LooseWave = 1.1f;
        // Polyline steps.
        private const float Step = 0.05f;
        // A coil's loops lie on a sunflower spiral of this many rope radii (BundleSpot), about 2.2 radii (just over a
        // rope's width) apart, out to BundleRadii from its middle.
        private const float LoopSpacing = 1.25f;
        private const float BundleRadii = 7f;
        // The loops a hank holds, out to BundleRadii (BundleSpot); a longer rope makes wider loops (HungPoints), up to
        // MostWide of CoilHalfWidth, the widest every room check (FindEdge, HookClear, SwingRoom) allows for.
        private const int HankLoops = 31;
        private const float MostWide = 1.5f;
        // An upright drum's coil hangs over the edge of what the drum stands on (FindEdge) when that is this near,
        // looked for in steps of EdgeStep.
        private const float EdgeReach = 0.45f;
        private const float EdgeStep = 0.03f;
        // Places an edge was found at are on one straight rail when they lie this near one line (meters, EdgeLine).
        private const float EdgeOnLine = 0.025f;
        // A hung coil with less than this under its top (meters: a drum low on a mast, its handles nearly at the deck)
        // is coiled down on the deck at its winch's foot instead (FindAside).
        private const float AsideRoom = 0.3f;
        // Where on its own rope a coil hangs (FindUp): its top this high over the deck at the winch's foot (meters), the
        // first of these that is clear. Standing, the eye is 1.65 m over the deck.
        private static readonly float[] UpHeights = { 1.35f, 1.5f, 1.2f, 1.65f, 1.8f };
        // The rope runs up from the winch to there leaning no more than this (meters out per meter up).
        private const float UpLean = 0.6f;
        // The strap round the rope it hangs by (rope radii out from the rope's middle).
        private const float UpRing = 2.2f;
        // The rope moved this far (meters) where the coil hangs on it: it is looked at again (CoilDeck). The game bends
        // its rope by the world's up, so a boat heeling moves the curve a little on the boat; this is past that, a sail
        // set differently.
        private const float UpMoved = 0.1f;
        // A coil coiled down at a winch's foot has its top this far (meters) in front of where the rope leaves the winch,
        // or past the drum beside it (FindAside); and other winches are in its way only when lower than AsideLowWinch
        // over the deck there.
        private const float AsideNear = 0.12f;
        private const float AsideLowWinch = 0.7f;
        // Two winches are twins across the boat (TwinOf) when one is within this (meters) of the other's mirror image.
        private const float TwinNear = 0.1f;
        // And it keeps this far (meters) from under the boat's other winches. It is looked for round the winch at these
        // turns from the way it faces (degrees, either way; 180 is behind it, where the mast is), at its least distance
        // and AsideFurther beyond, on deck up to AsideDown below the deck under the winch (a winch on a step or a
        // platform) or a little above it.
        private const float AsideOther = 0.15f;
        private static readonly float[] AsideTurns = { 90f, 45f, 0f, 135f };
        private const float AsideFurther = 0.25f;
        private const float AsideDown = 0.7f;
        // An edge drops at least this far to the deck below it, as a bulwark does; a lower step (a block a winch stands
        // on) is not one.
        private const float EdgeDrop = 0.25f;
        // A coil hangs out past what stands out from a bulwark's face under an edge (frames, a pin rail) up to this far;
        // further (a bench) there is no edge to hang from.
        private const float MostFaceOut = 0.3f;
        // A rope's stopper knot (AddKnot): the rope radii it runs on, the rope radii out from it its turns lie, the turns,
        // and how far back (meters) the rope eases up to it on the deck.
        private const float KnotCore = 3f;
        private const float KnotWrap = 2.1f;
        private const float KnotTurns = 1.25f;
        private const float KnotEase = 0.25f;
        // A hung coil swings at most this far (degrees) from hanging plumb, a coil in the hand HandCoilSwing (Swing); and,
        // with a heel, no further than MostHang from the boat's own down.
        private const float CoilSwing = 18f;
        private const float HandCoilSwing = 30f;
        private const float MostHang = 30f;

        /// <summary>
        /// What rope laid down at the start of a lay made of it (FitLay): one heap and the one run on from it to where the
        /// lay was when rope was first laid down (the anchor, AnchorLocal, After points from the lay's end), so rope laid
        /// down again and again adds to that, never runs on runs. The heap is the lay's first Count points, its top first
        /// and its foot (FootLocal, Frame space) last, Meters of rope laid from the foot up the way WayLocal with Seed, so
        /// more rope grows it from its top and rope taken up comes off its top (AppendHeap lays the same rope the same way,
        /// whatever its length); Count 0 once it is all taken up. Gone once the lay no longer has its anchor there (taken
        /// up past it).
        /// </summary>
        private sealed class LaidHeap
        {
            public int Count;
            public float Meters;
            public int Seed;
            public Vector3 FootLocal, WayLocal;
            public int After;
            public Vector3 AnchorLocal;

            public void Clear()
            {
                Count = 0;
                Meters = 0f;
                After = 0;
            }

            /// <summary>The lay still has the anchor what was laid down runs on to.</summary>
            public bool Laid(List<Vector3> lay)
            {
                return After >= 1 && After <= lay.Count && lay[lay.Count - After] == AnchorLocal;
            }

            /// <summary>The lay still starts with the heap, down to its foot, which is before the anchor or the anchor.</summary>
            public bool On(List<Vector3> lay)
            {
                return Count >= 2 && Count - 1 <= lay.Count - After && lay[Count - 1] == FootLocal;
            }
        }

        /// <summary>
        /// A crewmate's hold on a rope as Player Model poses them on it this frame (ShowCrewHold): drawn here as a hold of
        /// the player's own is (BuildHeld, with _who), from their hand, hands and feet.
        /// </summary>
        private sealed class CrewHold
        {
            public object Holder;
            public Vector3 Hand, Toward, Away, Feet;
            public bool Aboard;
            public int Frame = -10;
            public bool Started;
            // Rope lying loose between the winch and the hand, as worked out here: what lay further along the rope than
            // straight from the winch to the hand when it was taken, taken up as the hand goes away or rope runs out.
            public float Loose, LastReach, LastMeters;
            public readonly Swing.Chain Chain = new Swing.Chain();
            // Coiling (ShowCrewCoil): the rope in the coil so far, worked out here at CoilSpeed; the way to their right,
            // across the coil; and the coil swinging from their hand.
            public float Coiled;
            // All the rope there is for the coil, as last drawn (CoilState), below 0 until then; and when it was last shown.
            public float Most = -1f;
            public float SeenAt = -100f;
            public Vector3 Right;
            public readonly Swing.Pendulum CoilSwing = new Swing.Pendulum();
            public Transform CoilSwingFrame;
        }

        private sealed class Tail
        {
            public GPButtonRopeWinch Winch;
            public RopeController Rope;
            public RopeEffect Effect;
            public LineRenderer Line;
            public Collider WinchCollider;
            // The boat. Everything kept is in its space, so it moves and heels with it.
            public Transform Frame;
            // A hung coil: its loops hang from HookLocal, below the drum, across SideLocal, bundled along OutLocal (the
            // axle, away from what the winch is mounted on). OverLocal is the top of the drum.
            public Vector3 OverLocal, HookLocal, SideLocal, OutLocal;
            // Where HangPoints puts the hank's top (HookBaseLocal), which HookLocal is while it hangs on its winch. The
            // drum's two ends along its axle as its bounds have them (DrumFrontLocal the open one), for those beside it.
            public Vector3 HookBaseLocal, DrumFrontLocal, DrumBackLocal;
            // The deck under HookBaseLocal (CoilDeck), which whether it hangs at all (LowRoom) and how long its hank hangs
            // (HankBoxAt) go by, wherever it is moved to; and how far from its axle the winch reaches, handles and all.
            public Vector3 BaseDeckLocal;
            public bool BaseDeckFound;
            public float Reach;
            // An upright drum whose strap lies round a barrel under its handle (HangPoints): the rim of the round part
            // under that, which the rope lies out over on its way from the barrel. OverLocal otherwise.
            public Vector3 LipLocal;
            // The drum's edge the coil hangs from, at its open face: center, the way up it in its plane (both Frame
            // space) and the radius the rope lies at round it (meters). Not for a drum lying flat (HasRim false).
            public Vector3 RimLocal, RimUpLocal;
            public float RimRadius;
            // How far below the drum's middle the hank's top hangs (HangPoints), for where the strap's legs leave the drum.
            public float HookDrop;
            // Round a barrel behind a handle (HangPoints), the strap lies over the rope from the winch, not beside it.
            public bool StrapOver;
            public bool HasRim;
            // An upright drum standing near the edge of what it is mounted on (a rail's cap over a plain bulwark, FindEdge):
            // the edge's top toward the boat's middle and the way across it (Frame space). EdgeLooked once it has been
            // looked for from the drum's top at EdgeFrom.
            public Vector3 EdgeLocal, EdgeWayLocal, EdgeFrom;
            // Tries at telling its side and edge on Tick (every frame) since it was added or the boat changed; past
            // FastTries, only on Scan.
            public int Tries;
            // How far the face below the edge stands out past it at most, where the coil hangs (FindEdge).
            public float FaceOut;
            public bool HasEdge, EdgeLooked;
            // The deck under a hung coil, when there is one: loops that reach it lie on it.
            public Vector3 CoilDeckLocal;
            public bool CoilDeckFound;
            // A hung coil with no room to hang under its winch (FindAside) lies coiled down on the deck at its foot: the
            // rope falls off the drum to AsideLandLocal (FallAt; out first, over a step's edge, with AsideOutFirst) and,
            // when that is not the coil's top, runs on along the deck to AsideLocal, where its loops lie flat along
            // AsideWayLocal on the deck's slope there (AsideSlope). AsideLooked once that has been looked for with the
            // decks there to be found.
            public bool Aside, AsideLooked, AsideOutFirst;
            // A hung coil with no room to hang under its winch whose rope runs up from the winch (a halyard) hangs on that
            // rope above it instead (FindUp): its strap round the rope at UpOnLocal, UpHeight over the deck at the winch's
            // foot, the hank's top at HookLocal just in front of the rope.
            public bool Up;
            public Vector3 UpOnLocal;
            public float UpHeight;
            // Whether its winch was fitted at the last scan (Scan tells its neighbors when that changes).
            public bool WasActive;
            public Vector3 AsideLocal, AsideLandLocal, AsideWayLocal, AsideSlope;
            // An upright drum's top, in Frame space, and the radius a strap lies at round it (AppendStrap).
            public Vector3 DrumTopLocal;
            public float DrumRing;
            // The texture's density as first measured (StockTexture), kept so it does not slide along the tail.
            public float KeptUPerMeter;
            // The rope's currentLength when it was kept: measured again once the rope has run.
            public float KeptAtLength;
            // The outlines a rope in view is shown with (Highlight), on the tail and on its swinging piece.
            public cakeslice.Outline Lit, SwingLit;
            // The deck under the belay in Frame space: found by looking down from the belay while the player is aboard
            // (DeckFound), and until then a guess below the drum.
            public Vector3 BelayDeckLocal;
            public bool DeckFound;
            // Path[0] was laid at the guess; it moves to the deck once that is found.
            public bool PathGuessed;
            // The boat's own walk copy and the boat seen, for finding its deck while the player is not aboard.
            public BoatRefs BoatRefs;
            public bool Hung = true;
            // The rope's currentLength when its coil was hung, and at the last frame; the coil falls off once the rope
            // runs, but not when the length is set from outside in one go.
            public float HungLength, LastLength;
            public int WatchedFrame;
            // Whether the boat's walk copy told which side of the drum is open; HangPoints is tried again until it does.
            // OutSign is the last side it told (+1 along the winch's z, -1 against), 0 before it has.
            public float OutSign;
            public bool SideKnown;
            // Deck points from below the belay outward, in Frame space, without the heap at the end. Empty is a heap
            // under the belay.
            public readonly List<Vector3> Path = new List<Vector3>();
            // A coil dropped before it was all up lies at Path[MidIndex], MidMeters of it, and the rope runs on from it:
            // flat, its loops along MidWayLocal (Frame space), when MidFits, otherwise heaped.
            public int MidIndex = -1;
            // Rope the winch has hauled in since the rope was laid on the deck, piled under the winch as it comes off it
            // (and taken from there first as the winch lets rope out), so the rope lying on the deck stays where it lies;
            // and the rope's length (currentLength) the resting rope was last built at (below 0 for none since it was laid):
            // only the rope moving piles it, not a change of how much rope that is (TravelScale).
            public float PileMeters;
            public float RestLength = -1f;
            // The first point of Path on the deck past what it is mounted on (a rail's edge, OverEdge), where the pile is.
            public int FootIndex;
            public float MidMeters;
            public Vector3 MidWayLocal;
            public bool MidFits;
            // How the deck under it rises along it (x), across it (y) and back from its top (z), a meter at a time (FlatWay).
            public Vector3 MidSlope;
            public GameObject Go;
            public MeshRenderer Renderer;
            public Mesh Mesh;
            // The mesh's texture runs by UPerMeter a meter, in BuiltSign's direction, to 0 at the rope's end, so it stays
            // with the rope where the rope lies still and moves with it where it moves; BuiltBelayU is where it starts at
            // the belay as last built. TexPhase is where the texture is at the end, set once (Draw), not scrolled.
            public float BuiltBelayU;
            public float TexPhase;
            public bool TexPhased;
            public float UPerMeter = 1f;
            public float BuiltUPerMeter = 1f;
            public float BuiltSign = 1f;
            // For a tiled texture, the u a meter of this rope gets as Unity lays it, measured once; 0 until then.
            public float TileRate;
            public float BuiltMeters = -1f;
            public bool Dirty = true;
            public int Seed;
            // A hung coil hanging free (SwingFree, HungPoints) swings from its top (Pendulum): the rope from
            // _pts[SwingFrom] (its top, at SwingPivotLocal) to _pts[SwingTo] is a piece of its own (SwingGo) that turns
            // there, its weight SwingLength below it, never swinging back toward SwingBackLocal (what it hangs against,
            // level). SwingBuilt while that piece is drawn.
            public bool SwingFree, SwingBuilt;
            public int SwingFrom = -1, SwingTo = -1;
            public Vector3 SwingPivotLocal, SwingBackLocal;
            public float SwingLength;
            // The top and weight's line it was last drawn swinging with (Commit).
            public Vector3 SwingBuiltPivot;
            public float SwingBuiltLength;
            // How far (degrees) it can swing before meeting the boat beside it (SwingClear), whether the boat could be
            // looked at for that (and when to look again if not), and how far its loops reach out to either side of its
            // middle.
            public float SwingClear;
            public bool SwingClearKnown;
            public float SwingClearAt;
            // The top and width it was last looked for at, and the room beside it from the coils near it (SwingRoom), kept
            // a moment.
            public Vector3 SwingClearPivot;
            public float SwingClearWide, SwingClearTall;
            public float SwingRoomKept, SwingRoomAt;
            public float SwingWide = CoilHalfWidth * 1.08f;
            public readonly Swing.Pendulum Pendulum = new Swing.Pendulum();
            public GameObject SwingGo;
            public MeshRenderer SwingRenderer;
            public Mesh SwingMesh;
            // The boat's body, for the wind it feels (Swing.WindPush); looked for again every few seconds until found.
            public Rigidbody Body;
            public float BodyLookAt;
            // The rope as last drawn (Commit), in Frame space, for aiming at it (AimedRope); DrawnSwingFrom to DrawnSwingTo of
            // it is the swinging piece of a hung coil, turned as SwingGo is, or -1 for none.
            public readonly List<Vector3> Drawn = new List<Vector3>();
            public int DrawnSwingFrom = -1, DrawnSwingTo = -1;
            // Held, whether the rope down from the hand last came to the feet (a heap there) rather than hanging free;
            // HeldStart until the first build of a hold, which goes by the middle of the dead band.
            public bool HeldPinned, HeldStart;
            // Held with more loose rope than hangs between the winch and the hand, the rest lies on the deck in a bight
            // toward TowardLocal (Frame space): where the player last stood with the rope taut, or, until it has been,
            // the far end of where the rope lay when it was taken. BightLocal is the bight's far end as last drawn, at
            // frame BightFrame, for laying the rope there when it is let go.
            public Vector3 TowardLocal, BightLocal;
            // From that far end, how far the bight's two stretches lie to either side of it (the one from the winch on
            // this side) and how far its round end reaches on (Frame space).
            public Vector3 BightAcrossLocal, BightWayLocal;
            public bool HasToward;
            // Let go of from the hand aboard (LetGo): what was in the hand lies heaped where it fell at the feet, along
            // EndWayLocal (away from the winch, as it was heaped while held, BuildHeld), not out loose the way the rope
            // last ran (RestingPoints). Until the rope is laid some other way.
            public bool EndDropped;
            public Vector3 EndWayLocal;
            // A hold taken where the rope lay (TookHold, KeepLay): the rope as it lay, which stays where it lies while held
            // (BuildHeld), in Frame space, each list from its end at the hand. WinchLay runs back to the belay (its last
            // LayAir points the belay and the rope hanging from it, the rest on the deck); HeldLay runs on to the rope's
            // end. The hand pulls rope up off each from the end at the hand, and rope it brings back lies down there
            // (FitLay). WinchLay is emptied once the rope from the winch is pulled straight, which is then held as
            // before (straight, sagging, in a bight); HeldLay keeps at least the rope's end, dragged along once all the
            // rest is up, and is emptied once that end hangs from the hand.
            public readonly List<Vector3> WinchLay = new List<Vector3>();
            public readonly List<Vector3> HeldLay = new List<Vector3>();
            public int LayAir;
            // The heap rope was last laid down into at the start of each (FitLay), so more laid down there grows it.
            public readonly LaidHeap WinchHeap = new LaidHeap();
            public readonly LaidHeap HeldHeap = new LaidHeap();
            // Where the rope from the hand came down onto the deck as last drawn (BuildHeld, Frame space), for letting go.
            public Vector3 LandLocal;
            public bool Landed;
            // The player's own let go or coil laid it a new way: once it rests, it goes out to the crew (TakeLayChanges).
            public bool LaySend;
            // A crewmate's coil just ended: drawn as last seen (in their hand) until their lay comes (SetRopeLay), or this
            // time (Time.time) passes.
            public float KeepDrawnUntil;
            // A lay from another machine that came while this rope was held, coiled or shown held here (SetRopeLay), laid
            // once that ends, unless the player lays it a new way first.
            public byte[] PendingLay;
            public int BightFrame = -10;
            // How many of Drawn are the rope itself, before the knot at its end, and how much of the rope's length that
            // knot took up past them (Commit; none for a knot drawn past the rope's end, or no knot).
            public int DrawnBody;
            public float DrawnKnot;
            // Falling to the deck (StartFall): from the rope as it was drawn when let go (FallSource, Frame space, without
            // its knot) to the rope as it comes to lie. Once laid out (FallLaid), FallFrom and FallTo are the two at the
            // same places along the rope, FallTime how long each takes to drop and FallSettle how long after that it
            // takes to settle where it lies; all of it at rest at FallStart + FallSeconds (Time.time).
            public bool Falling, FallLaid;
            public float FallStart, FallSeconds;
            public List<Vector3> FallSource, FallFrom, FallTo;
            public List<float> FallTime, FallSettle;
            // The rope's length the fall was laid out for.
            public float FallMeters;
            // Led to a lamp hook (Leads): the hook, where it holds the rope as last seen (Frame space), the way out from
            // what it is on (level, Frame space), and the rope's run along the deck from under the winch to under the hook
            // (Frame space, its last point under the hook). The rope past the hook is the tail as at a winch: every
            // drawing of it starts at the hook, and the run is drawn in front of it (Commit), as rope the hook adds.
            public ShipItemLampHook Lead;
            public Vector3 LeadHookLocal, LeadOutLocal;
            public readonly List<Vector3> LeadPath = new List<Vector3>();
            // The run pulled tight (Frame space): from the belay to the hook, round what stands between (FindTaut), empty until
            // it is first needed; and how far the run is drawn from lying (0) to tight (1), EaseLead.
            public readonly List<Vector3> LeadTight = new List<Vector3>();
            public float LeadPull;
            // Where in LeadPath the rope from the winch first lies on the deck, past a rail's edge (FootIndex).
            public int LeadFoot;
            // Taken hold of from its coil on the hook: the coil stays hung while the rope is worked (BuildHookHeld), and
            // let go near the hook, it is all coiled on it again (LetGo). HookTaken for the whole hold, HookHeld while the coil
            // has rope enough to hang there.
            public bool HookTaken, HookHeld;
            // Where the hook's point is in Drawn (the run before it is not taken hold of), 0 with no lead.
            public int DrawnLead;
            // The boat's saved object and the winch's place among its winches, for saving the lead (LeadIds).
            public Transform Root;
            public int SavedBoat = -1, SavedWinch = -1;
        }

        /// <summary>The knot at a rope's end (AddKnot): none, hanging, lying on the deck, or past the end in the hand.</summary>
        private enum EndKnot
        {
            None,
            InAir,
            OnDeck,
            PastEnd,
        }

        private static readonly Dictionary<GPButtonRopeWinch, Tail> _tails = new Dictionary<GPButtonRopeWinch, Tail>();
        private static readonly List<GPButtonRopeWinch> _gone = new List<GPButtonRopeWinch>();
        private static readonly List<Vector3> _pts = new List<Vector3>();
        private static readonly List<Vector3> _deck = new List<Vector3>();
        private static readonly List<Vector3> _end = new List<Vector3>();
        private static readonly List<Vector3> _drop = new List<Vector3>();
        private static readonly List<Vector3> _moved = new List<Vector3>();
        // The pile under a winch, laid out before it is added from its top down (RestingPoints).
        private static readonly List<Vector3> _pile = new List<Vector3>();
        // The rope last aimed at to take hold of (AimedRope, not only looking or coiling), how far along it as drawn the
        // aim was (meters, every piece counted), and in which frame: TookHold keeps the rope as it lay from there.
        private static Tail _takeTail;
        private static float _takeAlong;
        private static int _takeFrame = -10;
        // How much further from the winch than the hand the held rope as last drawn needs to reach before its end, with its
        // stopper knot, is at the hands (HeldOver), the winch it was drawn for, and the frame.
        private static float _heldOver;
        private static GPButtonRopeWinch _heldOverWinch;
        private static int _heldOverFrame = -100;
        // Crewmates' holds shown here (ShowCrewHold), by winch; let go once not shown for a couple of frames (EndCrewHolds).
        private static readonly Dictionary<GPButtonRopeWinch, CrewHold> _crew = new Dictionary<GPButtonRopeWinch, CrewHold>();
        // Crewmates coiling a rope shown here (ShowCrewCoil), by winch; gone once not shown for a couple of frames.
        private static readonly Dictionary<GPButtonRopeWinch, CrewHold> _crewCoils = new Dictionary<GPButtonRopeWinch, CrewHold>();
        private static readonly List<GPButtonRopeWinch> _crewDone = new List<GPButtonRopeWinch>();
        // Whose hold is being taken, drawn or let go of now: a crewmate's, which Feet, Aboard, TryDeck, AppendHanging,
        // AppendQuiver and BuildHeld go by; null for the player's own.
        private static CrewHold _who;
        // Ropes the player's own let go or coil laid a new way, now resting, for Sailwind Co-op to send (TakeLayChanges).
        private static readonly List<GPButtonRopeWinch> _layOut = new List<GPButtonRopeWinch>();
        // The lay's layout (RopeLay), and the most points of it sent.
        private const byte LayFormat = 1;
        // A let go whose fall is still drawn this long after it began (seconds) goes out to the crew anyway.
        private const float FallGiveUp = 6f;
        private const int MostLayPoints = 2000;
        // The rope as it lies, split where it is taken (KeepLay), measured (LayOn), or laid down by the hand (FitLay).
        private static readonly List<Vector3> _layPts = new List<Vector3>();
        private static readonly List<Vector3> _layRun = new List<Vector3>();
        private static readonly List<Vector3> _layLocal = new List<Vector3>();
        // Rope from the winch up off the deck to the hand, drawn as rope hanging from the hand comes down (BuildHeld).
        private static readonly List<Vector3> _leg = new List<Vector3>();
        // Rope the hand brings back lies down once there is this much of it (meters), and then a little at a time onto the
        // same heap (FitLay, LaidHeap).
        private const float FirstLayDown = 0.02f;
        // Rope down from the hand meets the deck this far (meters) from under the hand toward where the rope lies.
        private const float LandToward = 0.3f;
        // A held rope's run along the deck to where it lies is drawn in pieces this long (meters), and no more than
        // MostRunPieces of them (each looks for the deck), however long.
        private const float RunStep = 0.25f;
        private const int MostRunPieces = 24;
        // Player Model's hands are only taken for the hand this near it (meters); further is a pose gone wrong.
        private const float HandsNear = 1f;
        // A held rope's bight on the deck (AppendBight), and its last stretch up to the hand.
        private static readonly List<Vector3> _bight = new List<Vector3>();
        private static readonly List<Vector3> _bightUp = new List<Vector3>();
        // Loose rope the sag between winch and hand cannot show, past which it lies in a bight (meters).
        private const float BightLeast = 0.15f;
        // A rope's fall (LayFall): where it comes to lie, and how far along each line its points are (0 to 1).
        private static readonly List<Vector3> _fallTarget = new List<Vector3>();
        private static readonly List<float> _fallAlongFrom = new List<float>();
        private static readonly List<float> _fallAlongTo = new List<float>();
        private static readonly List<float> _fallAlong = new List<float>();
        // Falling stopped for the session after a fault (BuildFalling): rope lies on the deck at once.
        private static bool _fallDown;
        // FindEdge's looks: the ways it looks along (EdgeWay), and along each whether an edge was found, how far out, the
        // height of what the drum stands on there, and of the deck below.
        private const int EdgeWays = 9;
        private const int EdgeLooksAFrame = 2;
        private const int FastTries = 30;
        private static int _edgeFrame = -1, _edgeLooks;
        private static readonly bool[] _edgeOk = new bool[EdgeWays];
        private static readonly float[] _edgeOn = new float[EdgeWays];
        private static readonly float[] _edgeMount = new float[EdgeWays];
        private static readonly float[] _edgeBelow = new float[EdgeWays];
        private static readonly List<Vector3> _local = new List<Vector3>();
        private static readonly List<float> _us = new List<float>();
        private static readonly RaycastHit[] _hits = new RaycastHit[16];
        private static readonly int MainTexSt = Shader.PropertyToID("_MainTex_ST");
        private static MaterialPropertyBlock _block;
        // The deck the player walks on can be on Ignore Raycast (layer 2), as Player Model's seating found.
        private static readonly int DeckLayers = Physics.DefaultRaycastLayers | (1 << 2);

        private static GoPointer _mouse;
        private static float _nextScan;
        private static bool _stoodDown;
        private static Tail _coiling;
        private static float _coiled;
        // The index in _deck of the first point on the deck past the winch's slack (CoilState).
        private static int _deckTouch;
        // Where coiling takes up the rope still on deck: _pick, on _deck between _pickIndex and the next (PickUp).
        private static Vector3 _pick;
        private static int _pickIndex;
        // The rope BuildCoiling last drew on the deck, for which tail and at which frame, so a coil let go of leaves the
        // rope on deck as it was seen.
        private static float _drawnOnDeck;
        private static Vector3 _drawnPickLocal;
        private static int _drawnPickIndex;
        private static Tail _drawnTail;
        private static int _drawnFrame = -10;
        private static float _drawnMeters;
        // In a shipyard last frame: on leaving, every winch looks again where its coil hangs.
        private static bool _inYard;
        // Falls so far, so each lies a little differently.
        private static int _falls;
        // What hangs from the hand swings (Swing): the rope down from it (_chain), and a coil in it. Off for the session
        // after a fault (_swingDown), or with RopeSwing off; _swingWas is whether it swung last frame, so every tail is
        // drawn again when that changes.
        private static readonly Swing.Chain _chain = new Swing.Chain();
        private static readonly Swing.Pendulum _handCoil = new Swing.Pendulum();
        private static readonly List<Vector3> _curve = new List<Vector3>();
        private static bool _swingDown, _swingWas = true;
        private static int _swingFaults;
        private static float _lastSwingFault = -1000f;
        private const int MostSwingFaults = 3;
        private const float SwingFaultsForget = 600f;
        private const float SwingFaultGap = 5f;
        // The boat the coil in the hand last swung with.
        private static Transform _handCoilFrame;
        // Where the player's own coil was last drawn (BuildCoiling, the tail's Frame space), and when, so it is finished and
        // kept from the hand it is drawn in (CoilHand), the body's when Player Model shows it.
        private static Vector3 _coilDrawnHand;
        private static int _coilDrawnFrame = -10;
        private static Tail _coilDrawnTail;

        /// <summary>The hand the player's own coil is drawn in: as last drawn (a frame or two ago), else in front of the eyes.</summary>
        private static Vector3 CoilHand()
        {
            Tail t = _coilDrawnTail;
            if (t != null && ReferenceEquals(t, _coiling) && t.Frame != null && Time.frameCount - _coilDrawnFrame <= 2)
                return t.Frame.TransformPoint(_coilDrawnHand);
            return HandPosition();
        }
        // HitOn's list of a button's colliders.
        private static readonly List<Collider> _hitColliders = new List<Collider>();
        // The tail outlined as the one a click would take hold of (Highlight), and whether outlining faulted (until the
        // next scene). The last look for it: its frame, what the pointer was on, and the tail found.
        private static Tail _lit;
        private static bool _litDown;
        private static int _aimFrame = -10;
        private static Vector3 _aimDir, _aimPos;
        private static GoPointerButton _aimOn;
        private static Tail _aimTail;
        // The winch whose rope is outlined, shown as looked at though the view is on its rope (Readout): what other
        // mods put in its text (SailInfo's trim and efficiency) fills in, and the game's look text for it shows at the
        // winch, where it does when the winch itself is looked at (WinchPatches.PointerLateUpdatePostfix). It is not
        // outlined itself (WinchPatches.HidesOutline), so only the rope is. The frame it was last looked at in, and its
        // tail.
        private static GPButtonRopeWinch _readout;
        private static Tail _readoutTail;
        private static int _readoutFrame = -10;
        // Where each of _pts went in _local (Commit).
        private static readonly List<int> _map = new List<int>();

        private static bool _bound;
        private static AccessTools.FieldRef<GoPointer, GoPointerButton> _pointedAt;
        // What the pointer is sticky clicked on (a winch with the winch controls on keyboard): its next press only lets go.
        private static AccessTools.FieldRef<GoPointer, GoPointerButton> _stickyAt;
        // What the pointer has clicked, while its button is down.
        private static AccessTools.FieldRef<GoPointer, GoPointerButton> _clickedAt;
        // Whether a button is looked at, which outlines it (GoPointerButton.UpdateColor); cleared for one behind the rope
        // outlined instead (Highlight).
        private static AccessTools.FieldRef<GoPointerButton, bool> _lookedAt;

        private static void Bind()
        {
            if (_bound) return;
            _bound = true;
            // Each on its own, so one a game update renamed takes only what needs it.
            _pointedAt = ButtonField("pointedAtButton");
            _stickyAt = ButtonField("stickyClickedButton");
            _clickedAt = ButtonField("clickedButton");
            try
            {
                FieldInfo looked = AccessTools.DeclaredField(typeof(GoPointerButton), "isLookedAt");
                if (looked != null && looked.FieldType == typeof(bool) && !looked.IsStatic)
                    _lookedAt = AccessTools.FieldRefAccess<GoPointerButton, bool>(looked);
            }
            catch
            {
                _lookedAt = null;
            }
        }

        private static AccessTools.FieldRef<GoPointer, GoPointerButton> ButtonField(string name)
        {
            try
            {
                FieldInfo field = AccessTools.DeclaredField(typeof(GoPointer), name);
                if (field == null || field.FieldType != typeof(GoPointerButton) || field.IsStatic) return null;
                return AccessTools.FieldRefAccess<GoPointer, GoPointerButton>(field);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Whether the tail draws the held rope, so Grip does not draw its strip as well.</summary>
        internal static bool DrawsHeld(GPButtonRopeWinch winch)
        {
            if (_stoodDown || winch == null || !Showing()) return false;
            Tail t;
            return _tails.TryGetValue(winch, out t) && Visible(t, Me());
        }

        /// <summary>While the mouse pointer coils a rope its right click does nothing else.</summary>
        internal static bool OwnsRightClick(GoPointer pointer)
        {
            if (!ReferenceEquals(pointer, _mouse)) return false;
            if (!_stoodDown && _coiling != null) return true;
            // The rest of a right click press that was coiling (a coil let go, or slipping from the hand, before it came
            // up), so it does not go on to the item behind the rope.
            if (_rightKept && GameInput.GetKey(InputName.Activate)) return true;
            _rightKept = false;
            return false;
        }

        // A right click press that coiled is still down after the coil ended (OwnsRightClick).
        private static bool _rightKept;

        /// <summary>Grip took hold of this winch's rope: its coil comes off the winch, and any coiling stops.</summary>
        internal static void TookHold(GPButtonRopeWinch winch)
        {
            if (_stoodDown) return;
            try
            {
                if (_coiling != null) FinishCoil(false);
                _heldOverWinch = null;
                Tail t;
                // No tail is made while tails are not shown (Scan makes them once they are).
                if (!_tails.TryGetValue(winch, out t)) t = Showing() ? Add(winch) : null;
                if (t == null || !Intact(t)) return;
                // Shown held by a crewmate until now: the player's own hold draws it from here.
                _crew.Remove(winch);
                Take(t, ReferenceEquals(_takeTail, t) && Time.frameCount - _takeFrame <= 1 && Aboard(t), _takeAlong);
                _takeTail = null;
            }
            catch (Exception e)
            {
                Fail("taking a rope's tail", e);
            }
        }

        /// <summary>
        /// A hold taken on t's rope, the player's own (TookHold) or a crewmate's (CrewTook): with keep, taken along meters
        /// along it as drawn, it lies where it lay (KeepLay).
        /// </summary>
        private static void Take(Tail t, bool keep, float along)
        {
            // Taking hold is almost always from aboard, which finds the deck under the belay for a later let go.
            BelayDeck(t, Radius(t));
            // Loose rope lies toward the far end of where it lay, until the hold has been taut somewhere.
            t.HasToward = false;
            t.BightFrame = -10;
            if (!t.Hung && t.Path.Count >= 2)
            {
                float far = 0f;
                for (int i = 1; i < t.Path.Count; i++)
                {
                    float d = (t.Path[i] - t.Path[0]).sqrMagnitude;
                    if (d <= far) continue;
                    far = d;
                    t.TowardLocal = t.Path[i];
                    t.HasToward = true;
                }
            }
            // Taken where it lay: the rope stays lying as it was, a coil with it, and comes up off the deck only as the
            // hand pulls it up (BuildHeld).
            t.WinchLay.Clear();
            t.HeldLay.Clear();
            t.WinchHeap.Clear();
            t.HeldHeap.Clear();
            t.Landed = false;
            // Taken from its coil on a lamp hook: the coil stays hung, paying out and taking back as the rope is worked
            // (BuildHookHeld).
            t.HookTaken = t.HookHeld = _who == null && t.Hung && Led(t);
            if (keep && !t.HookHeld) KeepLay(t, along);
            t.Hung = false;
            t.HeldStart = true;
            t.Dirty = true;
        }

        // ---- crewmates' holds ----

        /// <summary>
        /// A crewmate holds this winch's rope with this mod, posed this frame by Sailwind Player Model: hand, where their
        /// hold is (in front of their eyes, as the player's own); toward and away, their two hands as posed, the one
        /// nearer the winch first; feet, where they stand. True when it is drawn here, held in those hands, until it is
        /// not shown for a couple of frames, when it is let go of here as they let go. False (and not drawn) with the
        /// tails off or out of sight, held here by the player, coiled here, or held by another crewmate.
        /// </summary>
        internal static bool ShowCrewHold(GPButtonRopeWinch winch, object holder, Vector3 hand, Vector3 toward, Vector3 away, Vector3 feet)
        {
            if (_stoodDown || winch == null || holder == null) return false;
            try
            {
                if (!Plugin.CrewHolds.Value || !Showing() || Grip.Holds(winch)) return false;
                if (!Finite(hand) || !Finite(toward) || !Finite(away) || !Finite(feet)) return false;
                Tail t;
                if (!_tails.TryGetValue(winch, out t) || !Intact(t) || t.Go == null || ReferenceEquals(t, _coiling) || !Visible(t, Me()))
                    return false;
                // Led to a lamp hook here, it is not drawn in a crewmate's hand: their machine does not have the lead.
                if (Led(t)) return false;
                CrewHold c;
                bool live = _crew.TryGetValue(winch, out c) && Time.frameCount - c.Frame <= 2;
                if (live && !ReferenceEquals(c.Holder, holder)) return false;
                if (c == null)
                {
                    c = new CrewHold();
                    _crew[winch] = c;
                }
                if (!live)
                {
                    c.Holder = holder;
                    c.Started = false;
                }
                c.Hand = hand;
                c.Toward = toward;
                c.Away = away;
                c.Feet = feet;
                c.Frame = Time.frameCount;
                return true;
            }
            catch (Exception e)
            {
                Faults.LogOnce("showing a crewmate's hold", e);
                return false;
            }
        }

        /// <summary>
        /// The rope the player is coiling with right click: its winch, where the rope leaves it, the hand holding the coil,
        /// and the meters in the coil so far. False when not coiling.
        /// </summary>
        internal static bool TryGetCoil(out GPButtonRopeWinch winch, out Vector3 belay, out Vector3 hand, out float coiled)
        {
            winch = null;
            belay = hand = Vector3.zero;
            coiled = 0f;
            Tail t = _coiling;
            if (_stoodDown || t == null || !Intact(t)) return false;
            winch = t.Winch;
            belay = BelayOf(t);
            hand = HandPosition();
            coiled = _coiled;
            return true;
        }

        // A crewmate's coil shown again within this many seconds by the same crewmate goes on from where it was.
        private const float CoilResume = 3f;
        // A crewmate's coil that ended is left as drawn this long (seconds) for their lay to come.
        private const float KeepCoilDrawn = 4f;

        /// <summary>
        /// A crewmate coils this winch's rope with this mod, posed this frame by Sailwind Player Model: holding, the hand the
        /// coil hangs from; right, their right; feet, where they stand. Returns the meters in their coil when it is drawn
        /// here, coming up off the deck into the coil at this mod's own pace and stopping once all of it is in, until it is
        /// not shown for a couple of frames; how it ends (hung, dropped) comes as their lay (SetRopeLay). Below 0 when it is
        /// not drawn: the tails off or out of sight, the rope held, coiled or hung here, or held or coiled by another
        /// crewmate.
        /// </summary>
        internal static float ShowCrewCoil(GPButtonRopeWinch winch, object holder, Vector3 holding, Vector3 right, Vector3 feet)
        {
            if (_stoodDown || winch == null || holder == null) return -1f;
            try
            {
                if (!Plugin.CrewHolds.Value || !Showing() || Grip.Holds(winch)) return -1f;
                if (!Finite(holding) || !Finite(right) || !Finite(feet)) return -1f;
                Tail t;
                if (!_tails.TryGetValue(winch, out t) || !Intact(t) || t.Go == null || t.Hung || ReferenceEquals(t, _coiling))
                    return -1f;
                // Led to a lamp hook here, it is not drawn in a crewmate's hand: their machine does not have the lead.
                if (Led(t)) return -1f;
                CrewHold hauled;
                if (_crew.TryGetValue(winch, out hauled) && Time.frameCount - hauled.Frame <= 2) return -1f;
                CrewHold c;
                _crewCoils.TryGetValue(winch, out c);
                if (c != null && !ReferenceEquals(c.Holder, holder) && Time.frameCount - c.Frame <= 2) return -1f;
                if (c == null)
                {
                    c = new CrewHold();
                    _crewCoils[winch] = c;
                }
                // The same crewmate's coil, shown again after a moment out of view, goes on from where it was.
                bool resumed = ReferenceEquals(c.Holder, holder) && Time.time - c.SeenAt <= CoilResume;
                if (!resumed)
                {
                    c.Holder = holder;
                    c.Coiled = 0f;
                    c.Most = -1f;
                    c.CoilSwing.Forget();
                    c.Chain.Forget();
                }
                else if (c.Frame != Time.frameCount)
                {
                    c.Coiled += CoilSpeed * Mathf.Max(0f, Time.time - c.SeenAt);
                    if (c.Most >= 0f) c.Coiled = Mathf.Min(c.Coiled, c.Most);
                }
                c.SeenAt = Time.time;
                c.Hand = holding;
                c.Right = right;
                c.Feet = feet;
                c.Frame = Time.frameCount;
                return Visible(t, Me()) ? c.Coiled : -1f;
            }
            catch (Exception e)
            {
                Faults.LogOnce("showing a crewmate's coiling", e);
                return -1f;
            }
        }

        /// <summary>A crewmate's coiling drawn as the player's own is (BuildCoiling), the coil in their hand as posed.</summary>
        private static void BuildCrewCoil(Tail t, CrewHold c, float meters, float sign)
        {
            Vector3 deck;
            _who = c;
            try
            {
                c.Aboard = TryDeck(t, c.Feet, 0.4f, 0.6f, out deck, true);
                BuildCoiling(t, meters, sign);
            }
            finally
            {
                _who = null;
            }
        }

        private static bool Finite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
        }

        /// <summary>
        /// Crewmates' holds not shown for a couple of frames are let go of, as theirs were (LetGo, by their feet); one on a
        /// rope the player has taken hold of here is dropped.
        /// </summary>
        private static void EndCrewHolds()
        {
            if (_crewCoils.Count > 0)
            {
                _crewDone.Clear();
                foreach (var kv in _crewCoils)
                    if (Time.frameCount - kv.Value.Frame > 2 || kv.Key == null || Grip.Holds(kv.Key) || !Plugin.CrewHolds.Value)
                        _crewDone.Add(kv.Key);
                foreach (var winch in _crewDone)
                {
                    _crewCoils.Remove(winch);
                    // Left as last drawn, in their hand, until their lay comes (hung, or falling from there), for a moment.
                    Tail done;
                    if (winch != null && _tails.TryGetValue(winch, out done))
                    {
                        done.KeepDrawnUntil = Time.time + KeepCoilDrawn;
                        done.Dirty = true;
                    }
                }
            }
            if (_crew.Count == 0) return;
            _crewDone.Clear();
            foreach (var kv in _crew)
                if (Time.frameCount - kv.Value.Frame > 2 || kv.Key == null || Grip.Holds(kv.Key) || !Plugin.CrewHolds.Value)
                    _crewDone.Add(kv.Key);
            foreach (var winch in _crewDone)
            {
                CrewHold c = _crew[winch];
                _crew.Remove(winch);
                Tail t;
                if (!c.Started || winch == null || Grip.Holds(winch) || !_tails.TryGetValue(winch, out t) || !Intact(t)) continue;
                _who = c;
                try
                {
                    LetGo(winch);
                }
                finally
                {
                    _who = null;
                }
            }
        }

        /// <summary>A crewmate's hold drawn as the player's own is (BuildHeld), taken where they took it the first time.</summary>
        private static void BuildCrew(Tail t, CrewHold c, float meters, float sign)
        {
            Vector3 belay = BelayOf(t);
            Vector3 deck;
            _who = c;
            try
            {
                // On this boat: standing on its deck.
                c.Aboard = TryDeck(t, c.Feet, 0.4f, 0.6f, out deck, true);
                if (!c.Started) CrewTook(t, c, belay, meters);
                float reach = Vector3.Distance(belay, c.Hand);
                float away = reach - c.LastReach, ran = c.LastMeters - meters;
                if (away > 0f) c.Loose -= away;
                if (ran > 0f) c.Loose -= ran;
                c.Loose = Mathf.Clamp(c.Loose, 0f, Mathf.Max(0f, meters - reach));
                c.LastReach = reach;
                c.LastMeters = meters;
                BuildHeld(t, meters, belay, c.Hand, sign);
            }
            finally
            {
                _who = null;
            }
        }

        /// <summary>
        /// A crewmate took hold: where the rope as drawn here comes nearest their hand, as they aim at it, lying where it
        /// lay; a hung coil comes off onto the deck (KeepLay). What lay further along the rope than straight to the hand
        /// lies loose, as for the player's own (Grip.Begin).
        /// </summary>
        private static void CrewTook(Tail t, CrewHold c, Vector3 belay, float meters)
        {
            float along;
            bool found = NearestAlong(t, c.Hand, out along);
            bool hung = t.Hung;
            Take(t, found && c.Aboard, along);
            float reach = Vector3.Distance(belay, c.Hand);
            float ropeTo = hung || !found ? 0f : along;
            c.Loose = Mathf.Clamp(ropeTo - reach, 0f, Mathf.Max(0f, meters - reach));
            c.LastReach = reach;
            c.LastMeters = meters;
            c.Chain.Forget();
            c.Started = true;
        }

        /// <summary>How far along the rope as last drawn (meters, every piece counted) it comes nearest to p.</summary>
        private static bool NearestAlong(Tail t, Vector3 p, out float along)
        {
            along = 0f;
            if (t.Drawn.Count < 2 || t.Frame == null) return false;
            Transform go = t.Frame;
            Quaternion turn = t.DrawnSwingFrom >= 0 && t.SwingGo != null ? t.SwingGo.transform.localRotation : Quaternion.identity;
            Vector3 prev = DrawnPoint(t, go, 0, turn);
            float walked = 0f, best = float.MaxValue;
            for (int i = 1; i < t.Drawn.Count; i++)
            {
                Vector3 q = DrawnPoint(t, go, i, turn);
                Vector3 ab = q - prev;
                float piece = ab.magnitude;
                float f = piece > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - prev, ab) / (piece * piece)) : 0f;
                float d = (prev + ab * f - p).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    along = walked + piece * f;
                }
                walked += piece;
                prev = q;
            }
            return true;
        }

        // ---- the lay, shared with the crew ----

        /// <summary>Ropes the player's own let go or coil laid a new way since last asked, now resting.</summary>
        internal static void TakeLayChanges(List<GPButtonRopeWinch> into)
        {
            if (into == null) return;
            into.AddRange(_layOut);
            _layOut.Clear();
        }

        /// <summary>
        /// How the rope past this winch rests: hung as a coil, or lying on the deck (where, any coil dropped or heap along
        /// it, what is piled under the winch), in the boat's own space, as bytes for SetRopeLay on another machine. Null
        /// without a tail for it.
        /// </summary>
        internal static byte[] RopeLay(GPButtonRopeWinch winch)
        {
            if (_stoodDown || winch == null) return null;
            try
            {
                Tail t;
                if (!_tails.TryGetValue(winch, out t) || !Intact(t)) return null;
                // A lead to a lamp hook is this machine's own. For the crew, a coil on the hook hangs on its winch, and rope let
                // go of past the hook lies from the winch along the run to it.
                List<Vector3> path = t.Path;
                int foot = t.FootIndex, mid = t.MidIndex;
                bool guessed = t.PathGuessed, fits = t.MidFits;
                float midMeters = t.MidMeters;
                if (Led(t) && !t.Hung && t.LeadPath.Count > 0)
                {
                    path = _moved;
                    SyncPile(t);
                    JoinRun(t, path, out foot, out mid);
                    // A coil moved or made smaller for them lies in a heap: whether it fits flat there was not looked at.
                    if (FitRun(t, path, ref foot, ref mid, ref midMeters)) fits = false;
                    guessed = false;
                }
                using (var stream = new System.IO.MemoryStream())
                using (var w = new System.IO.BinaryWriter(stream))
                {
                    w.Write(LayFormat);
                    w.Write((byte)((t.Hung ? 1 : 0) | (guessed ? 2 : 0) | (t.EndDropped ? 4 : 0) | (fits ? 8 : 0)));
                    w.Write(t.Seed);
                    w.Write(t.PileMeters);
                    w.Write(t.RestLength);
                    w.Write(foot);
                    w.Write(mid);
                    w.Write(midMeters);
                    WriteVector(w, t.MidWayLocal);
                    WriteVector(w, t.MidSlope);
                    WriteVector(w, t.EndWayLocal);
                    int count = Mathf.Min(path.Count, MostLayPoints);
                    w.Write((ushort)count);
                    for (int i = 0; i < count; i++) WriteVector(w, path[i]);
                    w.Flush();
                    return stream.ToArray();
                }
            }
            catch (Exception e)
            {
                Faults.LogOnce("writing how a rope lies", e);
                return null;
            }
        }

        /// <summary>
        /// Lays the rope past this winch as RopeLay gave it on another machine: it falls to there from where it is drawn,
        /// or hangs as a coil. Not while it is held or coiled here, or shown held by a crewmate (that hold's let go lays
        /// it). False when it was not laid.
        /// </summary>
        internal static bool SetRopeLay(GPButtonRopeWinch winch, byte[] lay)
        {
            if (_stoodDown || winch == null || lay == null || lay.Length < 2) return false;
            try
            {
                Tail t;
                if (!_tails.TryGetValue(winch, out t) || !Intact(t)) return false;
                // Led to a lamp hook here: a crewmate's lay has no lead, and would lay the rope from the winch.
                if (Led(t)) return false;
                CrewHold c;
                if (Grip.Holds(winch) || ReferenceEquals(t, _coiling) || (_crew.TryGetValue(winch, out c) && Time.frameCount - c.Frame <= 2)
                    || (_crewCoils.TryGetValue(winch, out c) && Time.frameCount - c.Frame <= 2))
                {
                    // Laid once that hold or coil ends (Draw), unless the player lays it a new way first.
                    t.PendingLay = lay;
                    return false;
                }
                t.PendingLay = null;
                t.KeepDrawnUntil = 0f;
                using (var stream = new System.IO.MemoryStream(lay, false))
                using (var r = new System.IO.BinaryReader(stream))
                {
                    if (r.ReadByte() != LayFormat) return false;
                    byte flags = r.ReadByte();
                    int seed = r.ReadInt32();
                    float pile = r.ReadSingle(), restLength = r.ReadSingle();
                    int foot = r.ReadInt32(), mid = r.ReadInt32();
                    float midMeters = r.ReadSingle();
                    Vector3 midWay = ReadVector(r), midSlope = ReadVector(r), endWay = ReadVector(r);
                    int count = r.ReadUInt16();
                    bool hung = (flags & 1) != 0;
                    // A hung coil has no path (Hang clears it); rope lying on the deck has at least its first point.
                    if ((!hung && count < 1) || count > MostLayPoints) return false;
                    _layPts.Clear();
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 p = ReadVector(r);
                        if (!Finite(p)) return false;
                        _layPts.Add(p);
                    }
                    if (!Finite(midWay) || !Finite(midSlope) || !Finite(endWay) || float.IsNaN(pile) || float.IsInfinity(pile)
                        || float.IsNaN(midMeters) || float.IsInfinity(midMeters) || float.IsNaN(restLength)
                        || float.IsInfinity(restLength)) return false;
                    t.WinchLay.Clear();
                    t.HeldLay.Clear();
                    t.WinchHeap.Clear();
                    t.HeldHeap.Clear();
                    t.Landed = false;
                    t.LaySend = false;
                    t.Seed = seed & 0x7fff;
                    if (hung)
                    {
                        // Hung on its winch, as on that machine, the same way a coil is hung here.
                        _layPts.Clear();
                        Hang(t);
                        t.WatchedFrame = Time.frameCount;
                        return true;
                    }
                    t.Hung = false;
                    t.PathGuessed = (flags & 2) != 0;
                    t.EndDropped = (flags & 4) != 0;
                    t.MidFits = (flags & 8) != 0;
                    t.PileMeters = Mathf.Max(0f, pile);
                    t.RestLength = Mathf.Clamp(restLength, -1f, 1f);
                    t.FootIndex = Mathf.Clamp(foot, 0, count - 1);
                    t.MidIndex = mid >= 0 && mid < count ? mid : -1;
                    t.MidMeters = Mathf.Max(0f, midMeters);
                    t.MidWayLocal = midWay;
                    t.MidSlope = midSlope;
                    t.EndWayLocal = endWay;
                    t.Path.Clear();
                    t.Path.AddRange(_layPts);
                    _layPts.Clear();
                    t.Dirty = true;
                    StartFall(t);
                    return true;
                }
            }
            catch (Exception e)
            {
                Faults.LogOnce("laying a rope as another machine has it", e);
                return false;
            }
        }

        private static void WriteVector(System.IO.BinaryWriter w, Vector3 v)
        {
            w.Write(v.x);
            w.Write(v.y);
            w.Write(v.z);
        }

        private static Vector3 ReadVector(System.IO.BinaryReader r)
        {
            float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle();
            return new Vector3(x, y, z);
        }

        /// <summary>Grip let go: the rope from the belay to the hand falls to the deck, and the heap stays at the feet.</summary>
        internal static void LetGo(GPButtonRopeWinch winch, float shortBy = 0f)
        {
            if (_stoodDown || winch == null) return;
            try
            {
                Tail t;
                if (!_tails.TryGetValue(winch, out t) || !Intact(t)) return;
                // Taken from its coil on a lamp hook and let go within reach of the hook: all of it goes back on the coil,
                // what was hauled in with it. Further off, it lies where it is let go, the coil with it.
                bool fromHook = t.HookTaken && _who == null;
                t.HookTaken = t.HookHeld = false;
                if (fromHook && Led(t) && Vector3.Distance(HandPosition(), BelayOf(t)) <= HangReach)
                {
                    Hang(t);
                    t.LaySend = true;
                    return;
                }
                float radius = Radius(t);
                Vector3 belayDeck = BelayDeck(t, radius);
                t.Path.Clear();
                ForgetPile(t);
                t.MidIndex = -1;
                t.EndDropped = false;
                t.Path.Add(t.Frame.InverseTransformPoint(belayDeck));
                t.PathGuessed = !t.DeckFound;
                // Off the boat (on a dock, say) the feet are not on its deck, and the rope falls at the foot of the winch, or
                // off its rail onto the deck inside it.
                bool aboard = Aboard(t);
                // Taken where it lay, what lay past the hand stays where it lies (LayOn), on from where the rope from the hand
                // met the deck; and what lay back to the winch, from where it came up off the deck to the hand down to there.
                bool lay = aboard && t.Landed && t.HeldLay.Count >= 1;
                Vector3 land = lay ? t.Frame.TransformPoint(t.LandLocal) : Vector3.zero;
                if (aboard && t.WinchLay.Count - t.LayAir >= 2)
                {
                    for (int i = t.WinchLay.Count - 1 - t.LayAir; i >= 0; i--) t.Path.Add(t.WinchLay[i]);
                    Vector3 rise = t.Frame.TransformPoint(t.WinchLay[0]);
                    if (lay) LayTo(t, rise, land, radius);
                    else
                    {
                        // Nothing past the hand lay (it hung from the hand): what was in the hand falls in a heap at the feet.
                        Vector3 feet = Feet(t, radius);
                        LayTo(t, rise, feet, radius);
                        DropEnd(t, feet - belayDeck);
                    }
                }
                else
                {
                    Vector3 from = OverEdge(t, belayDeck, radius, !aboard);
                    if (aboard)
                    {
                        // To the feet; or, for a rope gone taut, which ended shortBy short of the hand, that much short of
                        // them, where it was drawn coming down (BuildHeld).
                        Vector3 feet = Feet(t, radius);
                        if (shortBy > 0f)
                        {
                            Vector3 up = t.Frame.up;
                            Vector3 back = Vector3.ProjectOnPlane(belayDeck - feet, up);
                            // On the deck there (a step down from the feet's, say); left at the feet where there is none.
                            Vector3 deck;
                            if (back.sqrMagnitude > 1e-6f
                                && TryDeck(t, feet - up * radius + back.normalized * Mathf.Min(shortBy, back.magnitude), 0.4f, 1.5f, out deck))
                                feet = deck + up * radius;
                        }
                        // Loose rope lying in a bight when it was let go stays in it, round its far end as it was drawn.
                        if (Time.frameCount - t.BightFrame <= 2)
                        {
                            Vector3 tip = t.Frame.TransformPoint(t.BightLocal);
                            Vector3 across = t.Frame.TransformVector(t.BightAcrossLocal);
                            Vector3 way = t.Frame.TransformVector(t.BightWayLocal);
                            LayTo(t, from, tip + across, radius);
                            t.Path.Add(t.Frame.InverseTransformPoint(tip + way));
                            t.Path.Add(t.Frame.InverseTransformPoint(tip - across));
                            LayTo(t, tip - across, feet, radius);
                        }
                        else LayTo(t, from, feet, radius);
                        if (lay)
                        {
                            // On to where the rope from the hand met the deck.
                            if (Vector3.ProjectOnPlane(land - feet, t.Frame.up).sqrMagnitude > 0.0025f) LayTo(t, feet, land, radius);
                        }
                        else DropEnd(t, feet - belayDeck);
                    }
                }
                if (lay) LayOn(t, radius);
                t.WinchLay.Clear();
                t.HeldLay.Clear();
                t.Landed = false;
                t.BightFrame = -10;
                t.Hung = false;
                t.Dirty = true;
                // The player's own let go goes out to the crew once it rests; a crewmate's is theirs to send.
                t.LaySend = _who == null;
                StartFall(t);
            }
            catch (Exception e)
            {
                Fail("dropping a rope's tail", e);
            }
        }

        /// <summary>What was in the hand falls in a heap at the feet, lying away from the winch as it did while held (away).</summary>
        private static void DropEnd(Tail t, Vector3 away)
        {
            away = Vector3.ProjectOnPlane(away, t.Frame.up);
            if (away.sqrMagnitude <= 1e-6f) return;
            t.EndDropped = true;
            t.EndWayLocal = t.Frame.InverseTransformDirection(away.normalized);
        }

        internal static void Clear()
        {
            _coiling = null;
            _crew.Clear();
            _crewCoils.Clear();
            _layOut.Clear();
            _who = null;
            _coiled = 0f;
            foreach (var t in _tails.Values) DestroyTail(t);
            _tails.Clear();
            _mouse = null;
            _nextScan = 0f;
            _boats = null;
            Readout(null);
            _lit = null;
            _litDown = false;
            _aimTail = null;
            _aimOn = null;
            _takeTail = null;
            _chain.Forget();
            _handCoil.Forget();
            _swingFaults = 0;
            _rightKept = false;
            _shapes.Clear();
        }

        // ---- per frame ----

        internal static void Tick()
        {
            // OwnsRightClick only runs from GoPointer, which skips it while a menu is open, so a right click let go in a
            // menu is only seen here.
            if (_rightKept && !GameInput.GetKey(InputName.Activate)) _rightKept = false;
            // A winch shown as looked at through its rope that nothing looked at since goes back to stock.
            if (_readout != null && Time.frameCount - _readoutFrame > 1) Readout(null);
            // Without the winch's fields bound (a game update the mod does not know), no winch can be looked at.
            if (_stoodDown || WinchAccess.Boat == null) return;
            try
            {
                Bind();
                if (GameState.currentShipyard != null) _inYard = true;
                else if (_inYard)
                {
                    // Back from a shipyard: the boat may have changed under the winches and the ropes, so every rope is coiled
                    // and hung again, as after a load, and each winch looks again where its coil hangs (Retry), keeping
                    // what it had until the new look answers.
                    _inYard = false;
                    foreach (var t in _tails.Values)
                    {
                        t.EdgeLooked = false;
                        t.SideKnown = false;
                        t.Tries = 0;
                        // What stands beside a coil may have changed too, and the rope itself.
                        t.SwingClearKnown = false;
                        t.KeptUPerMeter = 0f;
                        t.TileRate = 0f;
                        t.SwingRoomAt = 0f;
                        if (Intact(t)) Hang(t);
                        // What is fitted on the boat may have changed, and with it which coils crowd which, its winches' places
                        // among the rest (LeadIds), and what stands in the way of a run to a lamp hook.
                        t.AsideLooked = false;
                        t.SavedBoat = t.SavedWinch = -1;
                        if (Intact(t)) ReLayLead(t);
                    }
                    _nextScan = 0f;
                    // A shipyard can swap a boat out for another.
                    _boats = null;
                }
                if (!Showing())
                {
                    if (_coiling != null) FinishCoil(false);
                    Unlight();
                    Readout(null);
                    return;
                }
                // A lamp hook picked up or given a lantern lets its rope go back to its winch.
                CheckLeads();
                if (Time.unscaledTime >= _nextScan) Scan();
                // A winch whose open side or rail edge could not be told yet (its part inactive, its colliders not there,
                // or the edge search's share of this frame used up) is tried again each frame for a while, then on Scan.
                foreach (var t in _tails.Values)
                {
                    // The rest wait for the next frame, without using a try.
                    if (_edgeFrame == Time.frameCount && _edgeLooks >= EdgeLooksAFrame) break;
                    if (t.SideKnown || !Intact(t) || t.Tries >= FastTries) continue;
                    t.Tries++;
                    Retry(t);
                }

                if (_coiling != null)
                {
                    // A finished coil carried further than it was, on its way to a lamp hook: as much rope added as it needs to
                    // keep its size.
                    _carryExtra = _carryFrom >= 0f && Plugin.HookLeads.Value && Intact(_coiling)
                        ? Mathf.Clamp(Vector3.Distance(BelayOf(_coiling), CoilHand()) - _carryFrom, 0f, MostCarry) : 0f;
                    // Kept on into the game's ship camera and Player Model's follow view, as a hold is, the hand going with the
                    // body (the game parents the pointer to it there). A coil is started only in first person (Pick).
                    bool keep = _coiling.Frame != null && _coiling.Winch != null && _coiling.Rope != null && _mouse != null
                        && !Grip.Active && !Grip.IsBlocked() && GameInput.GetKey(InputName.Activate)
                        && _mouse.GetHeldItem() == null
                        && !Worked(_coiling) && !PointerBusy()
                        && Visible(_coiling, Me())
                        // A rope too short to reach from its winch (or lamp hook) to the hand slips out of it.
                        && Vector3.Distance(BelayOf(_coiling), CoilHand()) <= Meters(_coiling);
                    if (keep)
                    {
                        _coiled += CoilSpeed * Time.deltaTime;
                        // The lamp hook a finished coil would hang on, outlined.
                        ShowAimedHook(_coiling);
                    }
                    // Only letting go of right click hangs a coil, in first person or either camera view; a menu, a bed or
                    // the rope slipping drops it.
                    else FinishCoil(!GameInput.GetKey(InputName.Activate) && !Grip.IsBlocked());
                }
                else if (_mouse != null && !Grip.Active && !Grip.IsBlocked() && GameInput.GetKeyDown(InputName.Activate)
                    && _mouse.GetHeldItem() == null)
                {
                    Tail t = Pick();
                    if (t != null)
                    {
                        _coiling = t;
                        _coiled = 0f;
                        _carryFrom = -1f;
                        _carryExtra = 0f;
                        _handCoil.Forget();
                        t.Dirty = true;
                    }
                }
                if (_coiling == null && !Grip.Active && GameInput.GetKeyDown(InputName.PickUp)) TakeFromDeck();
                Highlight();
            }
            catch (Exception e)
            {
                Fail("coiling a rope", e);
            }
        }

        internal static void Draw()
        {
            if (_stoodDown) return;
            try
            {
                bool showing = Showing();
                Vector3 me = Me();
                bool swings = Swings();
                if (swings != _swingWas)
                {
                    // Hung coils are drawn again, in one piece or in two to swing.
                    _swingWas = swings;
                    foreach (var t in _tails.Values) t.Dirty = true;
                }
                EndCrewHolds();
                foreach (var t in _tails.Values)
                {
                    if (t.Go == null) continue;
                    // Watched near or far, so a coil whose rope a crewmate eases out of sight is off the winch when the
                    // boat is back in view.
                    if (showing && t.Hung && Intact(t)) WatchHung(t);
                    // Laid a new way by the player's own let go or coil, and resting now (or out of sight, where its fall is not
                    // drawn on): out to the crew, in place of any lay from another machine still waiting.
                    if (t.LaySend && !Grip.Holds(t.Winch) && !ReferenceEquals(t, _coiling)
                        && (!t.Falling || t.Renderer == null || !t.Renderer.enabled || Time.time - t.FallStart > FallGiveUp))
                    {
                        t.LaySend = false;
                        t.PendingLay = null;
                        if (t.Winch != null && !_layOut.Contains(t.Winch)) _layOut.Add(t.Winch);
                    }
                    // A lay from another machine that came while it was held or coiled here: laid now that that is over.
                    if (t.PendingLay != null && !Grip.Holds(t.Winch) && !ReferenceEquals(t, _coiling))
                    {
                        CrewHold shown, coiled;
                        if ((!_crew.TryGetValue(t.Winch, out shown) || Time.frameCount - shown.Frame > 2)
                            && (!_crewCoils.TryGetValue(t.Winch, out coiled) || Time.frameCount - coiled.Frame > 2))
                        {
                            byte[] pending = t.PendingLay;
                            t.PendingLay = null;
                            SetRopeLay(t.Winch, pending);
                        }
                    }
                    if (!showing || !Visible(t, me))
                    {
                        if (t.Renderer.enabled) t.Renderer.enabled = false;
                        if (t.SwingRenderer != null && t.SwingRenderer.enabled) t.SwingRenderer.enabled = false;
                        // Not outlined while hidden, this frame already.
                        if (t.Lit != null || t.SwingLit != null) Light(t, false);
                        continue;
                    }

                    // The rope's own material (Visible checks there is one): the winch swaps in its scrolling copy while
                    // it is clicked.
                    Material material = t.Line.sharedMaterial;
                    if (!ReferenceEquals(t.Renderer.sharedMaterial, material)) t.Renderer.sharedMaterial = material;
                    float u0, sign;
                    StockTexture(t, out u0, out sign);
                    // The texture's density is kept once measured (StockTexture); rebuilt when it is first, or is again.
                    if (sign != t.BuiltSign || Mathf.Abs(t.UPerMeter - t.BuiltUPerMeter) > 0.05f * t.BuiltUPerMeter) t.Dirty = true;
                    if (Led(t)) EaseLead(t);

                    float meters = Meters(t);
                    GPButtonRopeWinch heldWinch;
                    Vector3 belay, hand;
                    float through;
                    bool running;
                    CrewHold crewHold;
                    if (Grip.Holds(t.Winch) && Grip.TryGetHold(out heldWinch, out belay, out hand, out through, out running))
                    {
                        t.Falling = false;
                        BuildHeld(t, meters, belay, hand, sign);
                    }
                    else if (_crew.TryGetValue(t.Winch, out crewHold) && Time.frameCount - crewHold.Frame <= 2)
                    {
                        t.Falling = false;
                        BuildCrew(t, crewHold, meters, sign);
                    }
                    else if (ReferenceEquals(t, _coiling))
                    {
                        t.Falling = false;
                        BuildCoiling(t, meters, sign);
                    }
                    else if (_crewCoils.TryGetValue(t.Winch, out crewHold) && Time.frameCount - crewHold.Frame <= 2)
                    {
                        t.Falling = false;
                        BuildCrewCoil(t, crewHold, meters, sign);
                    }
                    else if (t.Falling)
                        BuildFalling(t, meters, sign);
                    else if (Time.time < t.KeepDrawnUntil)
                    {
                        // A crewmate's coil that just ended: as last drawn until their lay comes (SetRopeLay).
                    }
                    else if (t.Dirty || Mathf.Abs(meters - t.BuiltMeters) > 0.01f)
                        BuildResting(t, meters, sign);

                    // The rope's tiling, and its texture fixed to the rope's end (Commit), not scrolled as the winch scrolls
                    // its own rope by its length while worked: rope lying still keeps its texture still. The first time it
                    // is drawn it picks up where the rope's own texture is at the belay.
                    if (material.HasProperty("_MainTex"))
                    {
                        if (_block == null) _block = new MaterialPropertyBlock();
                        Vector2 tiling = material.mainTextureScale;
                        Vector2 offset = material.mainTextureOffset;
                        if (!t.TexPhased)
                        {
                            t.TexPhase = offset.x + (u0 - t.BuiltBelayU) * tiling.x;
                            t.TexPhased = true;
                        }
                        _block.Clear();
                        _block.SetVector(MainTexSt, new Vector4(tiling.x, tiling.y, t.TexPhase, offset.y));
                        t.Renderer.SetPropertyBlock(_block);
                    }
                    else
                    {
                        t.Renderer.SetPropertyBlock(null);
                    }

                    t.Go.transform.SetPositionAndRotation(t.Frame.position, t.Frame.rotation);
                    t.Go.transform.localScale = t.Frame.lossyScale;
                    if (!t.Renderer.enabled) t.Renderer.enabled = true;
                    DrawSwing(t, material);
                }
            }
            catch (Exception e)
            {
                Fail("drawing a rope's tail", e);
            }
        }

        /// <summary>A hung coil hanging free, turned as far as it has swung (Swing.Pendulum), and shown.</summary>
        private static void DrawSwing(Tail t, Material material)
        {
            try
            {
                if (!t.SwingBuilt || t.SwingGo == null)
                {
                    if (t.SwingRenderer != null && t.SwingRenderer.enabled) t.SwingRenderer.enabled = false;
                    return;
                }
                if (!ReferenceEquals(t.SwingRenderer.sharedMaterial, material)) t.SwingRenderer.sharedMaterial = material;
                // The texture as the rest of the tail has it (Draw set the block for this tail just now).
                t.SwingRenderer.SetPropertyBlock(material.HasProperty("_MainTex") ? _block : null);
                Quaternion turn = Quaternion.identity;
                if (Swings())
                {
                    if (!t.SwingClearKnown && Time.unscaledTime >= t.SwingClearAt)
                    {
                        // Built before the boat could be looked at: its room beside it is looked for again.
                        Vector3 back = t.Frame.TransformDirection(t.SwingBackLocal);
                        t.SwingClear = SwingClear(t, t.Frame.TransformPoint(t.SwingPivotLocal), t.Frame.up,
                            t.Frame.TransformDirection(t.SideLocal).normalized, -back, t.SwingLength / 0.55f, out t.SwingClearKnown);
                        t.SwingClearAt = Time.unscaledTime + 3f;
                    }
                    Swing.Space space = Swing.Space.Of(t.Frame);
                    turn = t.Pendulum.Run(space.ToSim(t.Frame.TransformPoint(t.SwingPivotLocal)), Vector3.down, t.SwingLength,
                        space.Gravity(), space.WindPush(Body(t), Swing.CoilWind, Swing.CoilWindMost, t.Seed), t.SwingBackLocal, KeptSwingRoom(t), CoilSwing);
                }
                t.SwingGo.transform.localRotation = turn;
                if (!t.SwingRenderer.enabled) t.SwingRenderer.enabled = true;
            }
            catch (Exception e)
            {
                // Hanging still until it is drawn again (in one piece once the swinging stops).
                t.Pendulum.Forget();
                SwingFailed("a hung coil", e);
                try
                {
                    if (t.SwingGo != null) t.SwingGo.transform.localRotation = Quaternion.identity;
                    if (t.SwingBuilt && t.SwingRenderer != null && !t.SwingRenderer.enabled) t.SwingRenderer.enabled = true;
                }
                catch
                {
                }
            }
        }

        /// <summary>SwingRoom, worked out again every half second (it changes only as coils near it are hung or taken).</summary>
        private static float KeptSwingRoom(Tail t)
        {
            if (Time.unscaledTime >= t.SwingRoomAt)
            {
                t.SwingRoomAt = Time.unscaledTime + 0.5f;
                t.SwingRoomKept = SwingRoom(t);
            }
            return Mathf.Min(t.SwingRoomKept, MostHang, t.SwingClear);
        }

        /// <summary>
        /// How far (degrees) from the boat's down a hung coil may swing: MostHang, or as far as the boat beside it leaves
        /// room for (SwingClear),
        /// or less with another hung coil beside it on the same boat
        /// (along its axle, at about its height and depth): half the room between them when that one swings too, all of
        /// it when that one hangs still.
        /// </summary>
        private static float SwingRoom(Tail t)
        {
            float most = Mathf.Min(MostHang, t.SwingClear);
            Vector3 hook = t.Frame.TransformPoint(t.SwingPivotLocal);
            Vector3 up = t.Frame.up;
            Vector3 side = t.Frame.TransformDirection(t.SideLocal).normalized;
            Vector3 outward = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.OutLocal), up).normalized;
            float tall = t.SwingLength / 0.55f;
            foreach (var o in _tails.Values)
            {
                if (ReferenceEquals(o, t) || !o.Hung || o.Aside || Led(o) || o.Go == null || !Intact(o) || !ReferenceEquals(o.Frame, t.Frame))
                    continue;
                // From where it swings (its top as drawn), or its hook.
                Vector3 d = t.Frame.TransformPoint(o.SwingBuilt ? o.SwingPivotLocal : o.HookLocal) - hook;
                if (Mathf.Abs(Vector3.Dot(d, up)) > tall || Mathf.Abs(Vector3.Dot(d, outward)) > 0.3f) continue;
                // The other coil's width as it was last drawn swinging, or the widest one could be.
                float otherWide = o.SwingBuilt ? o.SwingWide : CoilHalfWidth * MostWide * 1.08f + Radius(o) * BundleRadii;
                // Half the room when that one swings too; all of it when it hangs still (not drawn to swing, or with no
                // room of its own).
                bool moves = o.SwingBuilt && o.SwingClearKnown && o.SwingClear > 0.5f;
                float free = (Mathf.Abs(Vector3.Dot(d, side)) - t.SwingWide - otherWide) * (moves ? 0.5f : 1f);
                if (free >= tall) continue;
                most = Mathf.Min(most, free <= 0f ? 0f : Mathf.Asin(free / tall) * Mathf.Rad2Deg);
            }
            return most;
        }

        /// <summary>Whether a tail is drawn this frame (Showing aside).</summary>
        private static bool Visible(Tail t, Vector3 me)
        {
            // With no material on the rope, Grip draws its own strip for the held length instead.
            return t.Go != null && Intact(t) && ReferenceEquals(t.Winch.rope, t.Rope) && t.Line.sharedMaterial != null
                && t.Winch.isActiveAndEnabled && (t.WinchCollider == null || t.WinchCollider.enabled)
                && t.Effect != null && t.Effect.attachment != null
                && (t.Winch.transform.position - me).sqrMagnitude < ShowDistance * ShowDistance;
        }

        /// <summary>The game objects a tail is drawn from are all still there.</summary>
        private static bool Intact(Tail t)
        {
            return t != null && t.Frame != null && t.Winch != null && t.Rope != null && t.Line != null;
        }

        // ---- finding winches ----

        private static void Scan()
        {
            _nextScan = Time.unscaledTime + ScanSeconds;
            if (_mouse == null)
            {
                foreach (var p in Object.FindObjectsOfType<GoPointer>())
                {
                    if (p.type == GoPointer.PointerType.crosshairMouse)
                    {
                        _mouse = p;
                        break;
                    }
                }
            }

            _gone.Clear();
            foreach (var kv in _tails)
                if (kv.Key == null || kv.Value.Frame == null || !ReferenceEquals(kv.Key.rope, kv.Value.Rope) || !Eligible(kv.Key))
                    _gone.Add(kv.Key);
            foreach (var w in _gone)
            {
                Tail t = _tails[w];
                KeepLead(t);
                // Its neighbors' coils may have room now.
                Recrowd(t);
                if (ReferenceEquals(t, _coiling)) _coiling = null;
                DestroyTail(t);
                _tails.Remove(w);
            }

            // The deck under each belay, once it can be found, sizes hung coils to clear it and takes a rope laid at the
            // guess down onto it.
            foreach (var t in _tails.Values)
            {
                if (!Intact(t)) continue;
                if (!t.SideKnown) Retry(t);
                // A winch fitted or taken away (a rig part switched): the coils beside it may be crowded now, or not.
                bool active = t.Winch.isActiveAndEnabled;
                if (active != t.WasActive)
                {
                    t.WasActive = active;
                    Recrowd(t);
                }
                // The boat under a hung coil can change (a shipyard), so it is looked at again each scan.
                if (t.Hung && CoilDeck(t)) t.Dirty = true;
                if (t.DeckFound) continue;
                float radius = Radius(t);
                if (Led(t))
                {
                    // Its tail lies from the hook; only its run starts from the deck under the winch.
                    WinchDeck(t, radius);
                    if (t.DeckFound) ReLayLead(t);
                    continue;
                }
                Vector3 deck = BelayDeck(t, radius);
                if (!t.DeckFound) continue;
                if (t.PathGuessed && t.Path.Count > 0)
                {
                    t.Path[0] = t.Frame.InverseTransformPoint(deck);
                    // Laid off a rail before the deck was found: laid again over the rail's edge.
                    if (t.HasEdge) ReLayOverEdge(t, deck, radius);
                }
                t.PathGuessed = false;
                t.Dirty = true;
            }

            Vector3 me = Me();
            // Every boat in the scene is looked for only every BoatsSeconds (a whole-scene search); whether each is owned
            // and near, and its winches, on every scan.
            if (_boats == null || Time.unscaledTime >= _nextBoats)
            {
                _boats = Object.FindObjectsOfType<PurchasableBoat>();
                _nextBoats = Time.unscaledTime + BoatsSeconds;
            }
            foreach (var boat in _boats)
            {
                if (boat == null || !boat.isPurchased()) continue;
                // A boat is a few tens of meters at most, so one well out of range has no winch in range.
                if ((boat.transform.position - me).sqrMagnitude > (ShowDistance + 40f) * (ShowDistance + 40f)) continue;
                boat.GetComponentsInChildren(true, _scanWinches);
                foreach (var w in _scanWinches)
                {
                    if (_tails.ContainsKey(w)) continue;
                    if ((w.transform.position - me).sqrMagnitude > ShowDistance * ShowDistance) continue;
                    if (Eligible(w)) Add(w);
                }
                _scanWinches.Clear();
            }
            // Coils whose neighbors changed (Recrowd) look again now, so one crowded by a winch just added does not hang
            // there until the next scan.
            foreach (var t in _tails.Values)
                if (t.Hung && !t.AsideLooked && Intact(t) && CoilDeck(t)) t.Dirty = true;
            // Leads from the save, once their ropes and hooks are here.
            ApplySavedLeads();
        }

        // The boats in the scene as last looked for (Scan), and when they are looked for again.
        private static PurchasableBoat[] _boats;
        private static float _nextBoats;
        private const float BoatsSeconds = 10f;
        private static readonly List<GPButtonRopeWinch> _scanWinches = new List<GPButtonRopeWinch>();

        /// <summary>
        /// A rope lying on deck from a winch on a rail, laid before its edge (or the deck under its belay, the edge's top)
        /// was known, or over an edge since lost: laid again from belayDeck (over the edge, while there is one) to where it
        /// first lay on a deck well in from the edge, or to a dropped coil if that comes first, or else to its end, the
        /// rest as it lay, a dropped coil set down again for the new way to it (SetMid). Not while it is hung, held or being coiled; those
        /// lay it afresh.
        /// </summary>
        private static void ReLayOverEdge(Tail t, Vector3 belayDeck, float radius)
        {
            if (t.Hung || ReferenceEquals(t, _coiling) || Grip.Holds(t.Winch) || t.Path.Count == 0) return;
            // Led to a lamp hook, its rope lies from the hook, not over the winch's rail.
            if (Led(t)) return;
            t.Path[0] = t.Frame.InverseTransformPoint(belayDeck);
            if (t.Path.Count == 1)
            {
                // A heap at the foot of the winch: off the rail, out across the deck inside it.
                OverEdge(t, belayDeck, radius, true);
                t.Dirty = true;
                return;
            }
            // The rope as it lay from where it first lies on a deck well in from the edge (0.3 m, past the bulwark); what
            // lay before that (on the rail, down an earlier over-edge drop, a coil dropped there) is laid again.
            Vector3 up = t.Frame.up;
            Vector3 edge = t.Frame.TransformPoint(t.EdgeLocal);
            Vector3 way = t.Frame.TransformDirection(t.EdgeWayLocal).normalized;
            int first = 1;
            for (; first < t.Path.Count; first++)
            {
                Vector3 q = t.Frame.TransformPoint(t.Path[first]);
                if (Vector3.Dot(q - edge, way) < 0.3f) continue;
                Vector3 deck;
                if (TryDeck(t, q, 0.05f, StepHeight + radius, out deck, true)
                    && Mathf.Abs(Vector3.Dot(q - deck, up) - radius) < StepHeight)
                    break;
            }
            // Never past a dropped coil, which is kept where it lies; with nowhere found, the rope's end as it lay.
            if (t.MidIndex >= 1) first = Mathf.Min(first, t.MidIndex);
            first = Mathf.Min(first, t.Path.Count - 1);
            _moved.Clear();
            for (int i = first; i < t.Path.Count; i++) _moved.Add(t.Path[i]);
            t.Path.RemoveRange(1, t.Path.Count - 1);
            Vector3 from = OverEdge(t, belayDeck, radius, false);
            if (_moved.Count > 0)
            {
                // Over the edge to there, the rest as it lay.
                LayTo(t, from, t.Frame.TransformPoint(_moved[0]), radius);
                int at = t.Path.Count - 1;
                for (int i = 1; i < _moved.Count; i++) t.Path.Add(_moved[i]);
                if (t.MidIndex >= first)
                {
                    // The rope comes to a dropped coil a new way: it is set down again for it.
                    t.MidIndex = at + (t.MidIndex - first);
                    // Without the pile under the winch (as the rope is now), which RestingPoints adds back.
                    SyncPile(t);
                    SetMid(t, radius, Mathf.Max(0f, Meters(t) - t.PileMeters));
                }
            }
            t.Dirty = true;
        }

        /// <summary>
        /// Tells a winch's side and edge again (HangPoints). When the coil's top moved, the deck under a hung coil is looked
        /// for again at once, and it is drawn again; a rope on deck from a rail edge found now is laid over it.
        /// </summary>
        private static void Retry(Tail t)
        {
            Vector3 hook = t.HookLocal;
            bool hadEdge = t.HasEdge;
            Vector3 edge = t.EdgeLocal;
            HangPoints(t, t.Winch, t.Frame);
            // An edge found now, moved or lost, under a rope already lying on deck from it: the rope is laid again for it.
            bool changed = t.HasEdge ? !hadEdge || (t.EdgeLocal - edge).sqrMagnitude > 1e-6f : hadEdge;
            if (changed && Led(t)) ReLayLead(t);
            else if (changed && t.DeckFound) ReLayOverEdge(t, BelayDeck(t, Radius(t)), Radius(t));
            bool moved = (t.HookLocal - hook).sqrMagnitude > 1e-6f;
            if (moved && t.Hung) CoilDeck(t);
            if (moved || t.SideKnown) t.Dirty = true;
        }

        /// <summary>The ropes Grip can take hold of: sail ropes on a boat the player owns, drawn by the stock rope.</summary>
        private static bool Eligible(GPButtonRopeWinch w)
        {
            if (w == null || Faults.IsStock(w)) return false;
            RopeController rope = w.rope;
            if (rope == null || rope is RopeControllerAnchor || rope is RopeControllerSteeringWheel) return false;
            if (!WinchAccess.Purchased(w)) return false;
            return rope.GetComponent<LineRenderer>() != null && rope.GetComponent<RopeEffect>() != null;
        }

        private static Tail Add(GPButtonRopeWinch w)
        {
            if (!Eligible(w)) return null;
            LineRenderer line = w.rope.GetComponent<LineRenderer>();
            Material material = line.sharedMaterial;
            if (material == null) return null;

            PurchasableBoat boat = WinchAccess.Boat(w);
            Transform frame = boat != null && w.transform.IsChildOf(boat.transform) ? boat.transform : w.transform.parent;
            if (frame == null) frame = w.transform;

            var t = new Tail
            {
                Winch = w,
                Rope = w.rope,
                Effect = w.rope.GetComponent<RopeEffect>(),
                Line = line,
                WinchCollider = w.GetComponent<Collider>(),
                Frame = frame,
                Seed = w.GetInstanceID() & 0x7fff,
                BoatRefs = w.GetComponentInParent<BoatRefs>(),
            };

            HangPoints(t, w, frame);
            CoilDeck(t);
            t.HungLength = t.LastLength = w.rope.currentLength;
            // Until the deck under the belay is found, a guess half a meter below the coil's hook stands in for it.
            Vector3 belayLocal = frame.InverseTransformPoint(w.rope.transform.position);
            float scale = Mathf.Max(1e-3f, frame.lossyScale.y);
            t.BelayDeckLocal = new Vector3(belayLocal.x, Mathf.Min(belayLocal.y, t.HookLocal.y) - 0.5f / scale, belayLocal.z);
            BelayDeck(t, 0f);

            t.Go = new GameObject("HandOverHandTail");
            if (Runner.Root != null) t.Go.transform.SetParent(Runner.Root, false);
            else Object.DontDestroyOnLoad(t.Go);
            t.Go.layer = line.gameObject.layer;
            t.Mesh = new Mesh { name = "HandOverHandTail" };
            t.Mesh.MarkDynamic();
            t.Go.AddComponent<MeshFilter>().sharedMesh = t.Mesh;
            t.Renderer = t.Go.AddComponent<MeshRenderer>();
            t.Renderer.sharedMaterial = material;
            t.Renderer.shadowCastingMode = line.shadowCastingMode;
            t.Renderer.receiveShadows = line.receiveShadows;
            t.Renderer.enabled = false;
            _tails[w] = t;
            // The coils beside it may lie differently now (FindAside).
            Recrowd(t);
            return t;
        }

        /// <summary>
        /// Where a coil hangs on its winch: from the drum's edge just in front of its face (Rim), its top a little below
        /// the drum (Hook), its loops across the axle and bundled along it. An upright drum's coil hangs toward the boat's
        /// middle, over the edge of what the drum stands on when that is near (FindEdge), or else from the drum's rim.
        /// The winch spins about its local z (stock Update), so only that axis and points on it are used. The drum is the
        /// winch's own mesh, or failing that its collider (both on the winch's object). The side it faces is the open one:
        /// of the two ends of its axle, the one with nothing of the boat (its walk copy) close beyond it; failing that,
        /// the side its bounds lie on. Kept in the boat's space.
        /// </summary>
        private static void HangPoints(Tail t, GPButtonRopeWinch w, Transform frame)
        {
            Transform wt = w.transform;
            float winchScale = Mathf.Max(1e-3f, Mathf.Abs(wt.lossyScale.x));
            Bounds b;
            if (!DrumBounds(t, w, out b)) b = new Bounds(Vector3.zero, Vector3.one * (0.2f / winchScale));
            // Taken from points, so a mirrored winch (a negative scale) still gets the axle its faces lie along.
            Vector3 center = wt.TransformPoint(new Vector3(0f, 0f, b.center.z));
            Vector3 plusZ = (wt.TransformPoint(new Vector3(0f, 0f, b.center.z + 1f)) - center).normalized;
            float outSign = OpenSide(t, center, plusZ, b.extents.z * winchScale + 0.5f);
            t.SideKnown = outSign != 0f;
            // Not told now: the side told before, or the side its bounds lie on.
            if (outSign != 0f) t.OutSign = outSign;
            else outSign = t.OutSign != 0f ? t.OutSign : b.center.z >= 0f ? 1f : -1f;
            Vector3 axle = plusZ * outSign;
            Vector3 front = wt.TransformPoint(new Vector3(0f, 0f, outSign > 0f ? b.max.z : b.min.z)) + axle * 0.02f;
            // The round part of the drum; anything that reaches further (a handle) turns with it. The rope lies round it.
            // By the mesh's bounds, a drum with handles both ways across it (a cross, an arm on a hub) comes out as wide
            // as its handles, which is still the room looked for beside it (FindEdge); the rope goes by the drum itself
            // (ShapeOf), never wider than the bounds.
            float drum = Mathf.Min(b.extents.x, b.extents.y) * winchScale;
            DrumShape shape = ShapeOf(w, b);
            float round = shape.Ring > 0f ? Mathf.Min(shape.Ring * winchScale, drum) : drum;
            // A drum with its handle standing off it (the game's own are a flange against what they are mounted on, a
            // barrel, and the handle out in front): the strap hangs on the barrel in the gap between them, behind the
            // handle, as a coil dropped over a winch does, where the barrel runs clear far enough for the rope (its
            // strap lying over the rope from the winch round a level axle, beside it on an upright drum).
            Vector3 up = frame.up;
            Vector3 across = Vector3.ProjectOnPlane(up, axle);
            // A level axle (a drum on a mast or a bulwark's face) leans more than 45 degrees from upright. The game's own
            // winches lean up to 32 degrees (on a bowsprit or a sloping deck) or from 65 (on a mast), none between; at 17.5
            // degrees, as before, a winch and its twin across the boat leaning 16.9 and 17.9 were told apart.
            t.HasRim = across.sqrMagnitude > 0.5f;
            // Along the axle by the winch's own scale that way (a winch under a boat part scaled unevenly).
            float along = (wt.TransformPoint(new Vector3(0f, 0f, 1f)) - wt.TransformPoint(Vector3.zero)).magnitude;
            float gap = (outSign > 0f ? shape.GrooveWide : shape.GrooveWideBack) * along;
            float clearRun = (outSign > 0f ? shape.Clear : shape.ClearBack) * along;
            float shaft = (outSign > 0f ? shape.Barrel : shape.BarrelBack) * winchScale;
            Vector3 roundFace = wt.TransformPoint(new Vector3(0f, 0f, outSign > 0f ? shape.BandMax : shape.BandMin));
            bool hasGap = shape.HasBand && shaft > 0f && gap > 0f;
            // Round a level axle, only with the rope leaving the winch inside that gap, so it does not come to the
            // barrel through the handle or the flange.
            float belayOut = t.Rope != null ? Vector3.Dot(t.Rope.transform.position - roundFace, axle) : float.MaxValue;
            bool grooved = hasGap && t.HasRim && clearRun >= (RimStrapAt + 1.25f) * Radius(t)
                && belayOut >= -Radius(t) && belayOut <= gap;
            Vector3 face = grooved ? roundFace : front;
            float barrel = grooved ? Mathf.Min(shaft, round) : round;
            float rim = barrel + Radius(t);
            Vector3 over, hook, side, step, lip;
            t.StrapOver = false;
            if (t.HasRim)
            {
                across.Normalize();
                // Round the barrel just in front of the flange's face, or in front of the whole winch without a gap.
                Vector3 hub = grooved ? face + axle * (RimStrapAt * Radius(t)) : front;
                over = hub + across * rim;
                // The hank's top hangs below whatever turns with the drum, so no handle sweeps through it: under the
                // bounds' own radius in front of the winch; or, behind the handle, under the handle's reach (the
                // bounds' far side from the axle), in front of the flange, its loops bundled out from there
                // (AppendLoops).
                float drop = drum + Radius(t) + BightDrop;
                Vector3 hang = hub;
                if (grooved)
                {
                    float reach = Mathf.Max(Mathf.Abs(b.center.x) + b.extents.x, Mathf.Abs(b.center.y) + b.extents.y) * winchScale;
                    drop = Mathf.Max(rim + BightDrop, reach + Radius(t) + 0.01f);
                    t.StrapOver = true;
                }
                hook = hang - across * drop;
                t.HookDrop = drop;
                lip = over;
                side = Vector3.Cross(up, axle).normalized;
                step = axle;
                t.RimLocal = frame.InverseTransformPoint(hub);
                t.RimUpLocal = frame.InverseTransformDirection(across);
                t.RimRadius = rim;
            }
            else
            {
                // An upright drum: the coil hangs on its side toward the boat's middle. Near the edge of what it stands on
                // (a rail's cap), over that edge and down the face below; otherwise from the drum's rim, leaning onto what
                // is under it. Looked for once from where the drum's top is.
                // Square across the boat toward its centerline: toward its middle point, a winch well fore or aft
                // looks along the boat more than across it, and the same rail was read differently on either side.
                Vector3 toMiddle = Vector3.ProjectOnPlane(frame.position - front, up);
                Vector3 toCenter = toMiddle.sqrMagnitude >= 0.01f ? toMiddle.normalized : Vector3.zero;
                Vector3 athwart = Vector3.ProjectOnPlane(frame.right, up);
                if (athwart.sqrMagnitude > 1e-6f)
                {
                    athwart.Normalize();
                    float off = Vector3.Dot(toMiddle, athwart);
                    if (Mathf.Abs(off) > 0.1f) toMiddle = athwart * off;
                }
                if (toMiddle.sqrMagnitude < 0.01f) toMiddle = Vector3.ProjectOnPlane(frame.forward, up);
                toMiddle.Normalize();
                Vector3 fromLocal = frame.InverseTransformPoint(front);
                if (!t.EdgeLooked || (fromLocal - t.EdgeFrom).sqrMagnitude > 1e-6f)
                {
                    Vector3 way, edge;
                    float faceOut;
                    int found = FindEdge(t, front, up, toMiddle, drum, b.extents.z * 2f * winchScale, out way, out edge, out faceOut);
                    // None across the boat from it: one more look toward the boat's middle, for a rail that runs across
                    // the boat (a stern rail), whose inner edge is fore or aft of the drum.
                    if (found == 0 && toCenter != Vector3.zero && Vector3.Dot(toCenter, toMiddle) < 0.866f)
                        found = FindEdge(t, front, up, toCenter, drum, b.extents.z * 2f * winchScale, out way, out edge, out faceOut);
                    if (found < 0)
                    {
                        // The walk copy could not be looked at, or had nothing under the drum yet; looked for again on the
                        // next scan, until it has. An edge found from where the drum was before is kept only while the drum
                        // is still there.
                        t.SideKnown = false;
                        if ((fromLocal - t.EdgeFrom).sqrMagnitude > 1e-6f) t.HasEdge = false;
                    }
                    else
                    {
                        t.EdgeLooked = true;
                        t.EdgeFrom = fromLocal;
                        t.HasEdge = found > 0;
                        t.EdgeLocal = frame.InverseTransformPoint(edge);
                        t.EdgeWayLocal = frame.InverseTransformDirection(way);
                        t.FaceOut = faceOut;
                    }
                }
                Vector3 dir = t.HasEdge ? frame.TransformDirection(t.EdgeWayLocal).normalized : toMiddle;
                // The strap lies round the drum's top; or, with a gap under its handle, round the barrel there, on the
                // round part's own top, and out over that part's rim (lip). Without a gap, it still lies on the round
                // part's top, below a handle or cap standing up from it, never round the handle above it.
                Vector3 seat = front;
                grooved = hasGap && clearRun >= 2.4f * Radius(t);
                if (grooved)
                {
                    seat = roundFace;
                    barrel = Mathf.Min(shaft, round);
                }
                else if (shape.HasBand)
                {
                    // Only below something standing up from the round part: front is 2 cm off the drum's own face.
                    if (Vector3.Dot(front - roundFace, axle) > 0.03f) seat = roundFace;
                }
                // Round a barrel, the rope lies against it; at a drum's top, on its edge.
                float ringAt = grooved ? barrel + Radius(t) : barrel;
                over = seat + dir * ringAt + up * Radius(t);
                lip = grooved ? seat + dir * Mathf.Max(round, ringAt) + up * Radius(t) : over;
                t.DrumTopLocal = frame.InverseTransformPoint(seat);
                t.DrumRing = ringAt + Radius(t);
                // A hand's width under the edge, out past what stands out from the face below it (its strap lying over
                // that), so the hank hangs down outside it; or clear of the drum (HookClear).
                float clear = HookClear(t);
                hook = t.HasEdge
                    ? frame.TransformPoint(t.EdgeLocal) + dir * (t.FaceOut + clear) - up * BightDrop
                    : lip + dir * clear - up * 0.04f;
                side = Vector3.Cross(up, dir).normalized;
                step = dir;
            }
            t.OverLocal = frame.InverseTransformPoint(over);
            t.LipLocal = frame.InverseTransformPoint(lip);
            // Moved, so the deck under the coil is looked for again, and where it goes (FindAside).
            Vector3 hookLocal = frame.InverseTransformPoint(hook);
            if ((hookLocal - t.HookBaseLocal).sqrMagnitude > 1e-6f)
            {
                t.CoilDeckFound = false;
                t.BaseDeckFound = false;
                t.Aside = false;
                t.Up = false;
                t.AsideLooked = false;
                Recrowd(t);
            }
            t.HookBaseLocal = hookLocal;
            t.Reach = Mathf.Max(Mathf.Abs(b.center.x) + b.extents.x, Mathf.Abs(b.center.y) + b.extents.y) * winchScale;
            // Hung up its rope (FindUp), its top stays there.
            if (!t.Up) t.HookLocal = hookLocal;
            t.DrumFrontLocal = frame.InverseTransformPoint(wt.TransformPoint(new Vector3(0f, 0f, outSign > 0f ? b.max.z : b.min.z)));
            t.DrumBackLocal = frame.InverseTransformPoint(wt.TransformPoint(new Vector3(0f, 0f, outSign > 0f ? b.min.z : b.max.z)));
            t.SideLocal = frame.InverseTransformDirection(side);
            t.OutLocal = frame.InverseTransformDirection(step);
        }

        /// <summary>
        /// The near edge of what an upright drum stands on, toward the boat's middle (within 80 degrees of toMiddle), when
        /// it is within EdgeReach of the drum and there is deck below it: a rail's cap. edge is the edge's top, way the way
        /// square across it toward the deck below (from where it was found either side of the nearest), and faceOut how far
        /// the face below stands out past it at most (frames, a ledge), across a coil's width and down to the deck, which
        /// the coil hangs out past. A face standing out more than MostFaceOut, or a drum standing on more than a rail
        /// (what it stands on goes on past it the other way, or runs into something taller), has none, and its coil hangs
        /// from its rim. 1 when found, 0 when there is none, -1 when the boat's walk copy cannot be looked at or this
        /// frame's looks are used up (EdgeLooksAFrame), -2 when nothing at all is found under the drum (its colliders may
        /// not be there yet).
        /// A drum as wide as its rail has the rail's edge under it: beside the drum is already the deck below, and the
        /// edge is looked for between the drum's middle and its side. The edge's line is taken through all the places
        /// it was found at (EdgeLine).
        /// Checked against the walk copies in the game's files for every upright winch of six of its boats: before
        /// those two, winches on the same rail port and starboard came out differently (three of the Sanbuq's six
        /// midship jib winches had an edge and three had none).
        /// </summary>
        private static int FindEdge(Tail t, Vector3 top, Vector3 up, Vector3 toMiddle, float drum, float drumHeight,
            out Vector3 way, out Vector3 edge, out float faceOut)
        {
            way = toMiddle;
            edge = top;
            faceOut = 0f;
            Transform visual, walk;
            if (!DeckSpace(t, out visual, out walk)) return -1;
            // A few hundred casts each: at most EdgeLooksAFrame winches with something under them a frame, the rest on
            // the frames after.
            if (_edgeFrame != Time.frameCount)
            {
                _edgeFrame = Time.frameCount;
                _edgeLooks = 0;
            }
            float reach = drumHeight + 1.6f;
            // What the drum stands on, under its middle (the walk copy has no winches; anything met within the drum's
            // own height is not what it stands on).
            Vector3 under;
            bool stands = CastOnBoat(visual, walk, top + up * 0.05f, -up, reach, out under) < float.MaxValue
                && Vector3.Dot(top - under, up) >= drumHeight * 0.8f;
            float standsAt = Vector3.Dot(under, up);
            bool mounted = false;
            for (int i = 0; i < EdgeWays; i++)
            {
                _edgeOk[i] = false;
                Vector3 dir = EdgeWay(up, toMiddle, i);
                // What the drum stands on, just beside it.
                float near = drum + 0.01f;
                Vector3 hit;
                if (CastOnBoat(visual, walk, top + dir * near + up * 0.05f, -up, reach, out hit) == float.MaxValue) continue;
                if (!mounted)
                {
                    // Something under the drum: a full look, counted against this frame's share.
                    if (_edgeLooks >= EdgeLooksAFrame) return -1;
                    _edgeLooks++;
                    mounted = true;
                }
                float mount = Vector3.Dot(hit, up);
                // A drum as wide as its rail: beside it this way is already the deck below, and the rail's edge is
                // under the drum itself, between its middle and its side.
                float beside = mount;
                bool inside = stands && mount < standsAt - EdgeDrop;
                if (inside) mount = standsAt;
                // A rail's cap is narrow: what the drum stands on drops away the other way too, or has nothing below it
                // there (over the side). A deck going on past the drum, or a bulwark standing beside it (a deck winch),
                // is not a rail.
                float other;
                int far = EdgeProbe(visual, walk, top - dir * (drum + EdgeReach), up, reach, mount, out other);
                if (far == 1 || far == -2) continue;
                float on = near, off = -1f, below = 0f, h;
                // Counted out like the looks down the face, the last one at EdgeReach itself: stepped by a float, the
                // last look fell short of it by most of a step, and an edge in that gap was never found.
                float first = near + EdgeStep, last = drum + EdgeReach;
                int outLooks = Mathf.Clamp(Mathf.CeilToInt((last - first) / EdgeStep - 1e-3f), 0, 100) + 1;
                if (inside)
                {
                    on = 0f;
                    off = near;
                    below = beside;
                    outLooks = 0;
                }
                for (int j = 0; j < outLooks; j++)
                {
                    float d = j == outLooks - 1 ? last : first + j * EdgeStep;
                    int state = EdgeProbe(visual, walk, top + dir * d, up, reach, mount, out h);
                    if (state == 1)
                    {
                        on = d;
                        continue;
                    }
                    if (state == 0)
                    {
                        off = d;
                        below = h;
                    }
                    break;
                }
                if (off < 0f) continue;
                for (int k = 0; k < 5; k++)
                {
                    float mid = (on + off) * 0.5f;
                    int state = EdgeProbe(visual, walk, top + dir * mid, up, reach, mount, out h);
                    if (state == 1) on = mid;
                    else if (state == 0)
                    {
                        off = mid;
                        below = h;
                    }
                    // Under the drum, anything that is not the cap is off it (a molding under its side), so the edge
                    // is never left at the drum's middle, which was not looked at.
                    else if (inside) off = mid;
                    else break;
                }
                _edgeOk[i] = true;
                _edgeOn[i] = on;
                _edgeMount[i] = mount;
                _edgeBelow[i] = below;
            }
            // Nothing under the drum at all: the walk copy's colliders may not be there yet.
            if (!mounted) return -2;
            // The rail's edge through where it was found along the ways, and square across it.
            int best;
            float out_;
            if (!EdgeLine(up, toMiddle, out way, out out_, out best)) return 0;
            Vector3 at = top + way * out_;
            edge = at + up * (_edgeMount[best] - Vector3.Dot(at, up));
            float lower = _edgeBelow[best];
            // What stands out from the face below (frames, a ledge, a flare), looked at from 0.6 m out every 3 cm down to
            // just above the deck, along the middle and to either side as far as the widest coil reaches.
            // The looks are counted out, the last one at the bottom. Stepping down until a depth equals the bottom can run
            // forever: the game's runtime may work a float out to more places than it keeps, so the bottom kept and the
            // bottom worked out again for the check need not be equal.
            float bottom = Vector3.Dot(edge, up) - lower - 0.04f;
            int looks = Mathf.Clamp(Mathf.CeilToInt((bottom - 0.02f) / 0.03f - 1e-3f), 0, 100) + 1;
            Vector3 along = Vector3.Cross(up, way);
            float wide = CoilHalfWidth * MostWide * 1.08f + Radius(t) * BundleRadii;
            float most = 0f;
            for (int c = -1; c <= 1; c++)
            {
                for (int k = 0; k < looks; k++)
                {
                    float down = k == looks - 1 ? bottom : 0.02f + 0.03f * k;
                    Vector3 hit;
                    float d = CastOnBoat(visual, walk, edge + along * (wide * c) + way * 0.6f - up * down, -way, 0.9f, out hit);
                    if (d != float.MaxValue) most = Mathf.Max(most, 0.6f - d);
                    if (most > MostFaceOut) return 0;
                }
            }
            faceOut = most;
            return 1;
        }

        /// <summary>
        /// The rail edge through where FindEdge found it along its ways (_edgeOk, _edgeOn, _edgeMount): of the straight
        /// lines through two of those places at one height, the one the most of them lie on (within EdgeOnLine along
        /// their ways), and among equals the one most square across the boat. The nearest place alone will not do: at
        /// the end of a rail piece, or a notch in it, a way off to one side finds an edge nearer than the rail's own,
        /// and the coil hung askew on one side of the boat and not the other. way is square across the line toward the
        /// deck below, reach how far out from the drum's middle it is, best the way on it nearest square (for its height
        /// and the deck below it). With no two at one height, the way nearest toMiddle alone. False with none found.
        /// </summary>
        private static bool EdgeLine(Vector3 up, Vector3 toMiddle, out Vector3 way, out float reach, out int best)
        {
            way = toMiddle;
            reach = 0f;
            best = -1;
            int most = 0;
            float lineA = 0f, lineB = 0f, lineTurn = 0f, lineMount = 0f;
            for (int i = 0; i < EdgeWays; i++)
            {
                if (!_edgeOk[i]) continue;
                float ti = EdgeTurn(i) * Mathf.Deg2Rad, oi = Mathf.Max(_edgeOn[i], 0.005f);
                for (int j = i + 1; j < EdgeWays; j++)
                {
                    if (!_edgeOk[j] || Mathf.Abs(_edgeMount[i] - _edgeMount[j]) > 0.04f) continue;
                    float tj = EdgeTurn(j) * Mathf.Deg2Rad, oj = Mathf.Max(_edgeOn[j], 0.005f);
                    // Along a straight edge, 1 / (how far out it is along a way turned t) = a cos t + b sin t.
                    float det = Mathf.Sin(tj - ti);
                    float a = (Mathf.Sin(tj) / oi - Mathf.Sin(ti) / oj) / det;
                    float b = (Mathf.Cos(ti) / oj - Mathf.Cos(tj) / oi) / det;
                    float size = Mathf.Sqrt(a * a + b * b);
                    if (size < 1e-4f) continue;
                    float turn = Mathf.Atan2(b, a);
                    if (Mathf.Abs(turn) > 80f * Mathf.Deg2Rad) continue;
                    int count = 0;
                    for (int k = 0; k < EdgeWays; k++)
                        if (OnEdgeLine(k, a, b, _edgeMount[i])) count++;
                    if (count < most || (count == most && Mathf.Abs(turn) >= Mathf.Abs(lineTurn))) continue;
                    most = count;
                    lineA = a;
                    lineB = b;
                    lineTurn = turn;
                    lineMount = _edgeMount[i];
                }
            }
            if (most < 2)
            {
                for (int i = 0; i < EdgeWays; i++)
                {
                    if (!_edgeOk[i]) continue;
                    int d = Mathf.Abs(i - EdgeWays / 2), bd = Mathf.Abs(best - EdgeWays / 2);
                    if (best < 0 || d < bd || (d == bd && _edgeOn[i] < _edgeOn[best])) best = i;
                }
                if (best < 0) return false;
                way = EdgeWay(up, toMiddle, best);
                reach = _edgeOn[best];
                return true;
            }
            float nearest = float.MaxValue;
            for (int k = 0; k < EdgeWays; k++)
            {
                if (!OnEdgeLine(k, lineA, lineB, lineMount)) continue;
                float d = Mathf.Abs(EdgeTurn(k) * Mathf.Deg2Rad - lineTurn);
                if (d >= nearest) continue;
                nearest = d;
                best = k;
            }
            if (best < 0) return false;
            way = Quaternion.AngleAxis(lineTurn * Mathf.Rad2Deg, up) * toMiddle;
            reach = 1f / Mathf.Sqrt(lineA * lineA + lineB * lineB);
            return true;
        }

        /// <summary>Whether the edge FindEdge found along way k lies on the line (a, b) at height mount (EdgeLine).</summary>
        private static bool OnEdgeLine(int k, float a, float b, float mount)
        {
            if (!_edgeOk[k] || Mathf.Abs(_edgeMount[k] - mount) > 0.04f) return false;
            float t = EdgeTurn(k) * Mathf.Deg2Rad;
            float den = a * Mathf.Cos(t) + b * Mathf.Sin(t);
            return den > 1e-3f && Mathf.Abs(1f / den - Mathf.Max(_edgeOn[k], 0.005f)) <= EdgeOnLine;
        }

        /// <summary>How far FindEdge's way i is turned from toMiddle about up, in degrees.</summary>
        private static float EdgeTurn(int i)
        {
            return (i - EdgeWays / 2) * 20f;
        }

        /// <summary>The way FindEdge looks along at step i: toMiddle turned (i - 4) * 20 degrees about up.</summary>
        private static Vector3 EdgeWay(Vector3 up, Vector3 toMiddle, int i)
        {
            return Quaternion.AngleAxis(EdgeTurn(i), up) * toMiddle;
        }

        /// <summary>
        /// Looks down at p (from 5 cm above it) on the walk copy, against mount, the height an upright drum stands at: 1
        /// when still on it (within 4 cm), 0 when off it over a deck at least EdgeDrop lower (its height in h), -1 when
        /// there is nothing below, -2 otherwise (something taller, or a step too low for a bulwark).
        /// </summary>
        private static int EdgeProbe(Transform visual, Transform walk, Vector3 p, Vector3 up, float reach, float mount, out float h)
        {
            h = 0f;
            Vector3 hit;
            if (CastOnBoat(visual, walk, p + up * 0.05f, -up, reach, out hit) == float.MaxValue) return -1;
            h = Vector3.Dot(hit, up);
            if (Mathf.Abs(h - mount) <= 0.04f) return 1;
            return h < mount - EdgeDrop ? 0 : -2;
        }

        /// <summary>
        /// Rope coming from from over the top of an edge (its top at edge, the way across it way) and round it to hang
        /// straight down, round meters out from the edge, in steps of 15 degrees or less; the other way round with reverse.
        /// </summary>
        private static void AppendEdge(List<Vector3> pts, Vector3 edge, Vector3 up, Vector3 way, Vector3 from, float round, bool reverse)
        {
            Vector3 d = edge + up * round - from;
            // Where the rope coming in meets the round: square to the way it comes.
            float first = Mathf.Clamp(Mathf.Atan2(-Vector3.Dot(d, up), Vector3.Dot(d, way)) * Mathf.Rad2Deg, 0f, 90f);
            int steps = Mathf.Max(1, Mathf.CeilToInt((90f - first) / 15f));
            for (int i = 0; i <= steps; i++)
            {
                float f = reverse ? 1f - (float)i / steps : (float)i / steps;
                float a = Mathf.Lerp(first, 90f, f) * Mathf.Deg2Rad;
                pts.Add(edge + (up * Mathf.Cos(a) + way * Mathf.Sin(a)) * round);
            }
        }

        /// <summary>
        /// For a winch standing near an edge (HasEdge), with the deck under its belay at that edge's top or above it (from,
        /// the last of Path), adds to Path the rope over the edge and down the face below to the deck, and out across it with walkOut
        /// (when the rope ends there, so a heap clears the bulwark), and returns where it ends; otherwise from.
        /// </summary>
        private static Vector3 OverEdge(Tail t, Vector3 from, float radius, bool walkOut)
        {
            // Where the rope first lies on the deck (the pile under the winch, RestingPoints): from the start, unless the
            // drop over the edge below finds its foot.
            t.FootIndex = 0;
            // Led to a lamp hook, the rope lies from the deck under the hook.
            if (!t.HasEdge || Led(t)) return from;
            Vector3 up = t.Frame.up;
            Vector3 edge = t.Frame.TransformPoint(t.EdgeLocal);
            // From the edge's top, or from higher (a block the drum stands on); from lower, the rope is already off it.
            if (Vector3.Dot(from - edge, up) - radius < -0.05f) return from;
            Vector3 way = t.Frame.TransformDirection(t.EdgeWayLocal).normalized;
            // Out over what stands out from the face (FaceOut), then down it to the deck below.
            Vector3 face = edge + way * (t.FaceOut + radius);
            Vector3 below;
            if (!TryDeck(t, face + way * 0.02f, 0.02f, 2f, out below, true) || Vector3.Dot(edge - below, up) < EdgeDrop) return from;
            below += up * radius;
            _drop.Clear();
            AppendEdge(_drop, edge, up, way, from, radius, false);
            if (t.FaceOut > 0.01f) _drop.Add(face);
            // Down the face to the deck, then out across it far enough that a heap there (HeapRadius and its spread)
            // clears the bulwark, looked at every 0.1 m and stopping where the deck changes level.
            _drop.Add(face - up * (Vector3.Dot(face - below, up) * 0.5f));
            int foot = _drop.Count;
            _drop.Add(below + way * 0.06f);
            float level = Vector3.Dot(below, up) - radius;
            for (int k = 1; walkOut && k <= 6; k++)
            {
                Vector3 q;
                if (!TryDeck(t, face + way * (0.1f * k), 0.02f, 2f, out q, true) || Mathf.Abs(Vector3.Dot(q, up) - level) > StepHeight) break;
                _drop.Add(q + up * radius);
            }
            t.FootIndex = t.Path.Count + foot;
            foreach (Vector3 q in _drop) t.Path.Add(t.Frame.InverseTransformPoint(q));
            return _drop[_drop.Count - 1];
        }

        /// <summary>
        /// How far the top of an upright drum's coil hangs out from the face or drum it hangs by: the rope itself and the
        /// widest loop (8% over the largest size) turned its most (6 degrees, AppendLoops). The bundle stands off from
        /// there by its own size (AppendLoops).
        /// </summary>
        private static float HookClear(Tail t)
        {
            return Radius(t) * 1.2f + CoilHalfWidth * MostWide * 1.08f * 0.105f;
        }

        /// <summary>
        /// A winch's drum as its mesh has it, in the mesh's own measure about its axle (local z): the radius of its round
        /// part (Ring, 0 when not known) and, with HasBand, how far along the axle that round part runs.
        /// </summary>
        private struct DrumShape
        {
            public float Ring, BandMin, BandMax;
            public bool HasBand;
            // The gap between the round part and a handle standing off it along the axle, toward local z (GrooveWide,
            // Barrel, Clear) and against it (GrooveWideBack, BarrelBack, ClearBack): how wide the gap is (0 for none),
            // the radius of the barrel or shaft in it, which a strap dropped over the handle hangs on, and how far
            // from the round part that barrel runs before the mesh gets wider (a collar under the handle).
            public float Barrel, GrooveWide, Clear, BarrelBack, GrooveWideBack, ClearBack;
        }

        // The game's own winches whose meshes cannot be read while it runs, measured from its files (the same measure as
        // RingOf): half sizes of the mesh's bounds across (x, y) and along the axle (z), then Ring, BandMin, BandMax,
        // Barrel, where the handle starts along the axle (the gap runs to it from BandMax; all have theirs toward z),
        // and where the barrel stops running clear.
        private const int StockRow = 9;
        private static readonly float[] StockDrums =
        {
            0.110f, 0.197f, 0.096f, 0.110f, -0.055f, -0.004f, 0.057f, 0.103f, 0.085f,
            0.110f, 0.197f, 0.288f, 0.110f, -0.150f, -0.004f, 0.057f, 0.103f, 0.085f,
            0.125f, 0.181f, 0.091f, 0.121f, -0.053f, -0.005f, 0.065f, 0.098f, 0.078f,
            0.144f, 0.142f, 0.093f, 0.104f, -0.045f, 0.064f, 0.018f, 0.105f, 0.105f,
            0.158f, 0.157f, 0.116f, 0.114f, -0.049f, 0.097f, 0.020f, 0.141f, 0.141f,
            0.196f, 0.192f, 0.133f, 0.145f, -0.064f, 0.092f, 0.026f, 0.152f, 0.152f,
            0.216f, 0.231f, 0.146f, 0.163f, -0.070f, 0.101f, 0.028f, 0.167f, 0.167f,
            0.216f, 0.231f, 0.153f, 0.163f, -0.070f, 0.116f, 0.028f, 0.182f, 0.182f,
            0.240f, 0.240f, 0.116f, 0.149f, -0.064f, -0.012f, 0.077f, 0.111f, 0.078f,
            0.306f, 0.306f, 0.174f, 0.189f, -0.096f, -0.018f, 0.098f, 0.166f, 0.117f,
        };
        private static readonly Dictionary<int, DrumShape> _shapes = new Dictionary<int, DrumShape>();
        private static readonly List<Vector3> _meshPoints = new List<Vector3>();
        // Winch meshes whose round part could not be told, logged this session, and the most.
        private static int _shapesLogged;
        private const int LoggedShapes = 20;

        /// <summary>
        /// The drum of a winch's mesh, worked out once for each mesh: from its points when they can be read (RingOf), or
        /// one of the game's own (StockDrums), or for bounds off the axle (a handle on one side) what of them is on
        /// both sides of it. Not known (Ring 0) otherwise, and the caller goes by the bounds.
        /// </summary>
        private static DrumShape ShapeOf(GPButtonRopeWinch w, Bounds b)
        {
            try
            {
                return FindShape(w, b);
            }
            catch (Exception e)
            {
                // The bounds, as for a mesh not known.
                Faults.LogOnce("measuring a winch's drum", e, "Coils go by their winches' bounds where this happens; nothing else is affected.");
                return default(DrumShape);
            }
        }

        private static DrumShape FindShape(GPButtonRopeWinch w, Bounds b)
        {
            DrumShape shape = default(DrumShape);
            MeshFilter filter = w.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            // Without a mesh the bounds are a collider's (DrumBounds), which tell nothing more.
            if (mesh == null) return shape;
            int id = mesh.GetInstanceID();
            if (_shapes.TryGetValue(id, out shape)) return shape;
            Vector3 e = b.extents;
            float across = Mathf.Min(e.x, e.y);
            string how = null;
            bool read = false;
            try
            {
                if (mesh.isReadable && mesh.vertexCount >= 12 && mesh.vertexCount <= 6000)
                {
                    mesh.GetVertices(_meshPoints);
                    read = true;
                    shape = RingOf(_meshPoints);
                    _meshPoints.Clear();
                }
            }
            catch (Exception)
            {
                shape = default(DrumShape);
            }
            // A round part under 0.4 of the bounds is something else (a hub, a pin).
            if (shape.Ring < 0.4f * across) shape = default(DrumShape);
            if (shape.Ring <= 0f)
            {
                for (int i = 0; i + StockRow <= StockDrums.Length; i += StockRow)
                {
                    if (Mathf.Abs(e.x - StockDrums[i]) > 0.002f || Mathf.Abs(e.y - StockDrums[i + 1]) > 0.002f
                        || Mathf.Abs(e.z - StockDrums[i + 2]) > 0.002f)
                        continue;
                    shape.Ring = StockDrums[i + 3];
                    shape.BandMin = StockDrums[i + 4];
                    shape.BandMax = StockDrums[i + 5];
                    shape.HasBand = true;
                    shape.Barrel = StockDrums[i + 6];
                    shape.GrooveWide = StockDrums[i + 7] - shape.BandMax;
                    shape.Clear = StockDrums[i + 8] - shape.BandMax;
                    break;
                }
            }
            if (shape.Ring <= 0f)
            {
                // Bounds whose middle is off the axle have a handle on one side: the drum is no wider than what of
                // them is on the other.
                float near = Mathf.Min(e.x - Mathf.Abs(b.center.x), e.y - Mathf.Abs(b.center.y));
                if (near < 0.95f * across && near >= 0.4f * across) shape.Ring = near;
                // Square about the axle, it is a plain drum or one with handles both ways, and there is no telling.
                else if (Mathf.Abs(e.x - e.y) <= 0.08f * Mathf.Max(e.x, e.y)) how = "its handles may be taken for its drum";
            }
            if (how != null && _shapesLogged < LoggedShapes)
            {
                _shapesLogged++;
                Plugin.Log.LogInfo("Winch mesh " + mesh.name + (read ? " has no round part the mod can tell" : " cannot be read and is not one known")
                    + " (bounds " + e.x.ToString("0.000") + " x "
                    + e.y.ToString("0.000") + " x " + e.z.ToString("0.000") + "): " + how + ", and a coil hung on it may hang wide of it.");
            }
            _shapes[id] = shape;
            return shape;
        }

        /// <summary>
        /// The round part of a winch mesh, from its points: the widest radius about the axle (local z) at which they go
        /// all the way round, none of them more than RingGap degrees from the next (taking those within RingThin of
        /// that radius), which a drum's flange does and a handle, a cross of handles or an arm does not. Its radius is
        /// the least by which those points already go all the way round, so a point or two just outside it (a handle's
        /// root) do not widen it; and BandMin to BandMax is how far along the axle the points of it run (from RingBand
        /// inside it to RingOver outside). Ring 0 when nothing goes round.
        /// Then the gap between it and a handle (Groove): toward whichever end of the axle has points well outside the
        /// round part (a handle), the widest the mesh is in the half of that gap nearer the round part, which is the
        /// barrel or shaft a strap dropped over the handle comes to hang on.
        /// Checked against every winch in the game's files and made-up drums with handles at any angle
        /// (tools/winch_shapes.py, the same measure).
        /// </summary>
        private static DrumShape RingOf(List<Vector3> points)
        {
            DrumShape shape = default(DrumShape);
            int n = points.Count;
            if (n < 6) return shape;
            float[] radius = new float[n];
            float[] angle = new float[n];
            int[] order = new int[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 p = points[i];
                radius[i] = Mathf.Sqrt(p.x * p.x + p.y * p.y);
                angle[i] = Mathf.Atan2(p.y, p.x) * Mathf.Rad2Deg;
                // A point that is not a number has no place round the axle.
                if (float.IsNaN(radius[i]) || float.IsInfinity(radius[i]) || float.IsNaN(p.z) || float.IsInfinity(p.z)) return shape;
                order[i] = i;
            }
            Array.Sort(order, (x, y) => radius[y].CompareTo(radius[x]));
            float tried = -1f;
            for (int k = 0; k < n; k++)
            {
                float top = radius[order[k]];
                if (!(top > 1e-5f)) break;
                // The same radius again tells nothing new.
                if (tried > 0f && top > tried * 0.999f) continue;
                tried = top;
                int last = k;
                while (last + 1 < n && radius[order[last + 1]] >= top * (1f - RingThin)) last++;
                if (!GoesRound(order, angle, k, last)) continue;
                // The least radius by which they go round: from the innermost of them outward (order runs outermost
                // first). Not looked for among very many points, which only a mesh far finer than a winch has.
                float ring = top;
                if (last - k <= 600)
                {
                    float was = -1f;
                    for (int q = last; q > k; q--)
                    {
                        float inner = radius[order[q]];
                        if (was > 0f && inner < was * 1.0005f) continue;
                        was = inner;
                        int first = q;
                        while (first - 1 >= k && radius[order[first - 1]] <= inner * 1.0005f) first--;
                        if (!GoesRound(order, angle, first, last)) continue;
                        // Unless what lies outside it goes all the way round too: a second flange a little wider, or
                        // the flange itself outside a bevel, which is then the round part.
                        int outer = k;
                        while (outer < first && radius[order[outer]] > inner * RingOver) outer++;
                        if (outer == k || !GoesRound(order, angle, k, outer - 1)) ring = inner;
                        break;
                    }
                }
                float low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i < n; i++)
                {
                    if (radius[i] > ring * RingOver || radius[i] < ring * (1f - RingBand)) continue;
                    float z = points[i].z;
                    if (z < low) low = z;
                    if (z > high) high = z;
                }
                if (low > high) break;
                shape.Ring = ring;
                shape.BandMin = low;
                shape.BandMax = high;
                shape.HasBand = true;
                break;
            }
            _ringAngles.Clear();
            if (!shape.HasBand) return shape;
            // Lengths along the axle go by the round part's size, whatever the mesh's own measure.
            float skin = 0.015f * shape.Ring;
            for (int sign = 1; sign >= -1; sign -= 2)
            {
                float face = sign > 0 ? shape.BandMax : -shape.BandMin;
                float near = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    float z = points[i].z * sign;
                    if (radius[i] > shape.Ring * 1.1f && z > face + skin && z < near) near = z;
                }
                if (near == float.MaxValue || near - face < 0.07f * shape.Ring) continue;
                float half = face + 0.5f * (near - face);
                float barrel = 0f, any = 0f;
                for (int i = 0; i < n; i++)
                {
                    float z = points[i].z * sign;
                    if (z < face - skin || z >= near - skin) continue;
                    // On the round part's own face, only what is well inside it: where a barrel with no points along
                    // it starts.
                    if (z <= face + skin && radius[i] >= 0.75f * shape.Ring) continue;
                    if (radius[i] > any) any = radius[i];
                    if (z <= half && radius[i] > barrel) barrel = radius[i];
                }
                if (barrel <= 0f) barrel = any;
                if (barrel <= 0f) continue;
                // The barrel runs clear to the last of its own points before the mesh gets wider (a collar under the
                // handle, which may start with a slope from there).
                float wider = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    float z = points[i].z * sign;
                    if (z < face - skin || z >= near - skin || radius[i] <= barrel * 1.15f) continue;
                    if (z <= face + skin && radius[i] >= 0.75f * shape.Ring) continue;
                    if (z < wider) wider = z;
                }
                float clear = near - face;
                if (wider != float.MaxValue)
                {
                    clear = 0f;
                    for (int i = 0; i < n; i++)
                    {
                        float z = points[i].z * sign;
                        if (z < face - skin || z >= wider - skin || radius[i] > barrel * 1.15f) continue;
                        if (z <= face + skin && radius[i] >= 0.75f * shape.Ring) continue;
                        if (z - face > clear) clear = z - face;
                    }
                }
                if (sign > 0)
                {
                    shape.Barrel = barrel;
                    shape.GrooveWide = near - face;
                    shape.Clear = clear;
                }
                else
                {
                    shape.BarrelBack = barrel;
                    shape.GrooveWideBack = near - face;
                    shape.ClearBack = clear;
                }
            }
            return shape;
        }

        /// <summary>
        /// Whether the points order[from] to order[to] go all the way round the axle: five or more, none more than RingGap
        /// degrees from the next.
        /// </summary>
        private static bool GoesRound(int[] order, float[] angle, int from, int to)
        {
            if (to - from + 1 < 5) return false;
            _ringAngles.Clear();
            for (int j = from; j <= to; j++) _ringAngles.Add(angle[order[j]]);
            _ringAngles.Sort();
            float gap = _ringAngles[0] + 360f - _ringAngles[_ringAngles.Count - 1];
            for (int j = 1; j < _ringAngles.Count && gap <= RingGap; j++) gap = Mathf.Max(gap, _ringAngles[j] - _ringAngles[j - 1]);
            return gap <= RingGap;
        }

        // Round a barrel behind a handle on a level axle: how far off the round part's face the rope from the winch lies,
        // and how far out from it the strap lies over it (rope radii).
        private const float RimStrapAt = 1.05f;
        private const float RimStrapOver = 2.05f;
        private const float RingThin = 0.10f;
        private const float RingBand = 0.12f;
        private const float RingOver = 1.03f;
        private const float RingGap = 70f;
        private static readonly List<float> _ringAngles = new List<float>();

        /// <summary>The drum's shape in the winch's own space: its mesh, or its collider.</summary>
        private static bool DrumBounds(Tail t, GPButtonRopeWinch w, out Bounds b)
        {
            MeshFilter filter = w.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                b = filter.sharedMesh.bounds;
                return true;
            }
            Collider c = t.WinchCollider;
            if (c != null && c.transform == w.transform)
            {
                if (c is BoxCollider box)
                {
                    b = new Bounds(box.center, box.size);
                    return true;
                }
                if (c is SphereCollider sphere)
                {
                    b = new Bounds(sphere.center, Vector3.one * (sphere.radius * 2f));
                    return true;
                }
                if (c is CapsuleCollider capsule)
                {
                    Vector3 size = Vector3.one * (capsule.radius * 2f);
                    size[Mathf.Clamp(capsule.direction, 0, 2)] = Mathf.Max(capsule.height, capsule.radius * 2f);
                    b = new Bounds(capsule.center, size);
                    return true;
                }
                if (c is MeshCollider mesh && mesh.sharedMesh != null)
                {
                    b = mesh.sharedMesh.bounds;
                    return true;
                }
            }
            b = default(Bounds);
            return false;
        }

        private static Vector3[] _linePoints = new Vector3[32];

        /// <summary>
        /// Where the stock rope's texture is at the belay (u0, before the material's tiling), and which way it runs on
        /// into the tail (sign). The LineRenderer lays its texture from its first point to its last, and RopeEffect puts
        /// the higher end first, so the belay is usually the last point. Also sets the tail's UPerMeter to the rope's own
        /// density.
        /// </summary>
        private static void StockTexture(Tail t, out float u0, out float sign)
        {
            LineRenderer line = t.Line;
            u0 = 0f;
            sign = 1f;
            int count = line.positionCount;
            if (count < 2)
            {
                // Nothing to measure: as kept, or the docs' rate.
                t.UPerMeter = t.KeptUPerMeter > 0f ? t.KeptUPerMeter : 1f;
                return;
            }
            if (_linePoints.Length < count) _linePoints = new Vector3[Mathf.NextPowerOfTwo(count)];
            Vector3[] points = _linePoints;
            line.GetPositions(points);
            Transform space = line.useWorldSpace ? null : line.transform;
            Vector3 first = space != null ? space.TransformPoint(points[0]) : points[0];
            Vector3 last = first;
            float length = 0f;
            for (int i = 1; i < count; i++)
            {
                Vector3 p = space != null ? space.TransformPoint(points[i]) : points[i];
                length += Vector3.Distance(last, p);
                last = p;
            }
            Vector3 belay = t.Rope.transform.position;
            bool belayLast = (last - belay).sqrMagnitude <= (first - belay).sqrMagnitude;
            bool measured = length >= 0.5f;
            length = Mathf.Max(0.5f, length);

            float whole;
            switch (line.textureMode)
            {
                case LineTextureMode.Tile:
                    // Repeats along the rope's length (Unity's docs say once a world unit; measured to be sure).
                    t.UPerMeter = TileRate(t, length);
                    whole = t.UPerMeter * length;
                    break;
                case LineTextureMode.RepeatPerSegment:
                    t.UPerMeter = (count - 1) / length;
                    whole = count - 1;
                    break;
                default:
                    // Stretch and DistributePerSegment: once over the whole rope.
                    t.UPerMeter = 1f / length;
                    whole = 1f;
                    break;
            }
            // Kept while the rope does not run. The rope's own length, and with it a stretched texture's density, changes as
            // the sail swings and the boat rocks; followed, the texture would slide along the tail under a still hand.
            // Measured again as the rope runs (hauled or let out, when the texture moves along it anyway), so it keeps
            // matching the rope at the belay.
            bool real = measured && (line.textureMode != LineTextureMode.Tile || t.TileRate > 0f);
            if (real && (t.KeptUPerMeter <= 0f || Mathf.Abs(t.Rope.currentLength - t.KeptAtLength) > 1e-4f))
            {
                t.KeptUPerMeter = t.UPerMeter;
                t.KeptAtLength = t.Rope.currentLength;
            }
            if (t.KeptUPerMeter > 0f) t.UPerMeter = t.KeptUPerMeter;
            u0 = belayLast ? whole : 0f;
            sign = belayLast ? 1f : -1f;
        }

        private static readonly List<Vector2> _uvs = new List<Vector2>();
        private static bool _tileLogged;

        /// <summary>
        /// The u a meter of a tiled rope gets. Unity's docs say once a world unit; this bakes the rope's line once and
        /// reads its texture coordinates, so the tail follows whatever Unity does. 1 when it cannot be measured.
        /// </summary>
        private static float TileRate(Tail t, float length)
        {
            if (t.TileRate > 0f) return t.TileRate;
            Camera camera = Camera.main;
            // Measured on a rope of some length, with a camera to bake it for; until then, the docs' rate.
            if (camera == null || length < 1f) return 1f;
            float rate = 1f;
            Mesh probe = null;
            try
            {
                probe = new Mesh();
                t.Line.BakeMesh(probe, camera, false);
                probe.GetUVs(0, _uvs);
                if (_uvs.Count >= 2)
                {
                    float min = float.MaxValue, max = float.MinValue;
                    foreach (var uv in _uvs)
                    {
                        if (uv.x < min) min = uv.x;
                        if (uv.x > max) max = uv.x;
                    }
                    float measured = (max - min) / length;
                    if (measured > 0.01f && measured < 1000f) rate = measured;
                }
            }
            catch (Exception e)
            {
                Faults.LogOnce("measuring a tiled rope's texture", e);
            }
            finally
            {
                if (probe != null) Object.Destroy(probe);
                _uvs.Clear();
            }
            t.TileRate = rate;
            if (!_tileLogged)
            {
                _tileLogged = true;
                Plugin.Log.LogInfo("Tiled rope texture: " + rate.ToString("0.00") + " a meter, rope width "
                    + t.Line.startWidth.ToString("0.000") + ".");
            }
            return rate;
        }

        private static void DestroyTail(Tail t)
        {
            if (t.Go != null) Object.Destroy(t.Go);
            if (t.Mesh != null) Object.Destroy(t.Mesh);
            if (t.SwingMesh != null) Object.Destroy(t.SwingMesh);
            t.Go = null;
            t.Mesh = null;
            t.SwingGo = null;
            t.SwingRenderer = null;
            t.SwingMesh = null;
            t.SwingBuilt = false;
        }

        // ---- coiling ----

        /// <summary>
        /// The tail a right click starts coiling: one lying on deck, whose winch or rope (AimedRope) is aimed at. Without the
        /// pointer's target there is no telling what is aimed at, so nothing starts.
        /// </summary>
        private static Tail Pick()
        {
            // A winch sticky clicked (keyboard controls) has the player's hands; and nothing is coiled from the boat camera
            // (Player Model's follow view), as nothing is taken hold of from it.
            if (PointerBusy()) return null;
            if (BoatCamera.on || GameState.wasInSettingsMenu) return null;
            GoPointerButton on = _pointedAt != null ? _pointedAt(_mouse) : null;
            GPButtonRopeWinch aimed = on as GPButtonRopeWinch;
            // On nothing, or with a rope clearly in front of what it is on (as a left click takes hold of): the rope, where
            // it lies. In front of something that is not a winch, only when right click can be kept from it (it is, while
            // coiling: OwnsRightClick).
            float at;
            if (_pointedAt != null && (on == null || aimed != null || WinchPatches.AltGuarded))
            {
                GPButtonRopeWinch rope = AimedRope(_mouse, true, out at);
                if (rope != null && (on == null || at <= HitOn(on, _mouse) - 0.03f)) aimed = rope;
            }
            Tail t;
            if (aimed == null || !_tails.TryGetValue(aimed, out t) || t.Hung || !t.Renderer.enabled || !Intact(t) || Worked(t)
                || Faults.IsStock(aimed))
                return null;
            // Out of the rope's reach from the winch (or lamp hook), the coil would slip from the hand at once (Tick).
            return Vector3.Distance(BelayOf(t), HandPosition()) <= Meters(t) ? t : null;
        }

        /// <summary>
        /// Whether the mouse pointer is working something (a winch with its stock controls, anything clicked or sticky
        /// clicked), which takes the hands off a coil.
        /// </summary>
        private static bool PointerBusy()
        {
            if (_mouse == null) return false;
            // A click counts only while its button is down: GoPointer leaves it set after a release in a menu or the boat
            // camera.
            return (_stickyAt != null && _stickyAt(_mouse) != null)
                || (_clickedAt != null && _clickedAt(_mouse) != null && GameInput.GetKey(InputName.PickUp));
        }

        /// <summary>Whether a tail's winch is being worked with its stock controls (clicked, or sticky clicked on keyboard).</summary>
        private static bool Worked(Tail t)
        {
            return t.Winch.IsCliked() || t.Winch.IsStickyClicked();
        }

        /// <summary>
        /// Coiling ends. A finished coil let go of near its winch hangs there. Otherwise the rope from the winch falls to
        /// the deck as far as the player's feet, the coil lies there flat as it was in the hand, and any rope not yet up
        /// runs on from it to where it still lies, from where it was being picked up (PickUp). Off the boat, it all falls
        /// at the foot of the winch.
        /// </summary>
        private static void FinishCoil(bool mayHang)
        {
            Tail t = _coiling;
            _coiling = null;
            // The rope added to carry it is gone (Meters goes by _coiling, now cleared): hung on a lamp hook, the hook adds
            // its run instead. Dropped, the coil is the size it was carried at, as near the feet as its rope goes (below).
            bool carried = _carryExtra > 0.01f && Intact(t);
            float carriedSize = carried ? Mathf.Max(0f, TailFor(t.Rope) - _carryFrom) : 0f;
            _carryFrom = -1f;
            _carryExtra = 0f;
            if (GameInput.GetKey(InputName.Activate)) _rightKept = true;
            if (t == null) return;
            // However it ends, the coil lies or hangs a new way, which goes out to the crew once it rests.
            t.LaySend = true;
            if (!Intact(t))
            {
                // The winch or its boat went away mid-coil; the next scan drops the tail.
                _coiled = 0f;
                t.Dirty = true;
                return;
            }
            float meters = Meters(t);
            Vector3 hand = CoilHand();
            float onDeck;
            bool complete;
            CoilState(t, meters, hand, out onDeck, out complete);
            // The rope on deck as last drawn, from where it was picked up then, if it was drawn just now (the drop drawn from
            // the coil's last loop, not the hand) and the rope lies as it did.
            if (ReferenceEquals(_drawnTail, t) && Time.frameCount - _drawnFrame <= 2 && _drawnPickIndex < _deck.Count - 1
                && Mathf.Abs(meters - _drawnMeters) < 0.01f)
            {
                onDeck = _drawnOnDeck;
                _pick = t.Frame.TransformPoint(_drawnPickLocal);
                _pickIndex = _drawnPickIndex;
            }
            _drawnTail = null;
            float coiled = Mathf.Max(_coiled, carriedSize);
            _coiled = 0f;
            t.Dirty = true;
            t.MidIndex = -1;
            t.MidMeters = 0f;
            t.Falling = false;
            // Near the winch: its hook, or the winch itself (a hook hung well below or out from the drum).
            float nearWinch = Mathf.Min(Vector3.Distance(hand, t.Frame.TransformPoint(t.HookLocal)),
                Vector3.Distance(hand, t.Winch.transform.position));
            // Let go a moment early: the last of it comes up as the coil goes on the winch.
            if (!complete && _coilLeft <= CoilSpeed * HangLeeway && coiled >= CoilSpeed * HangLeeway) complete = true;
            if (mayHang && complete)
            {
                // Looking at an empty lamp hook on its boat: hung there, the rope led to it from its winch. Near the lamp
                // hook it is led to already: hung on it again, unless its winch is looked at or nearer the hand.
                ShipItemLampHook hook = AimedHook(t, hand);
                float nearHook = Led(t) ? Vector3.Distance(hand, BelayOf(t)) : float.MaxValue;
                bool atWinch = nearWinch <= HangReach && (nearWinch < nearHook
                    || (_mouse != null && _pointedAt != null && ReferenceEquals(_pointedAt(_mouse), t.Winch)));
                if ((hook != null && (ReferenceEquals(hook, t.Lead) || LeadTo(t, hook)))
                    || (hook == null && nearHook <= HangReach && !atWinch))
                {
                    Hang(t);
                    if (UISoundPlayer.instance != null) UISoundPlayer.instance.PlayUISound(UISounds.winchClick, 0.33f, 1f);
                    return;
                }
                LogHookMiss(t, hand);
            }
            if (mayHang && complete && nearWinch <= HangReach)
            {
                // Hung back on its winch, a rope led to a lamp hook is led there no more.
                ClearLead(t);
                Hang(t);
                if (UISoundPlayer.instance != null) UISoundPlayer.instance.PlayUISound(UISounds.winchClick, 0.33f, 1f);
                return;
            }

            if (mayHang && complete && _coilDropsLogged < LoggedCoilDrops)
            {
                _coilDropsLogged++;
                Plugin.Log.LogInfo("Coil of " + t.Rope.name + " dropped, not hung: hand " + nearWinch.ToString("0.0") + " m from the winch or its hook (hangs within " + HangReach.ToString("0.0") + ").");
            }
            // The coil falls from the hand to where it comes to lie (laid below).
            StartFall(t);

            // The rope still on deck, as it lies from where it was being picked up.
            _end.Clear();
            if (onDeck > 0.05f)
            {
                _end.Add(_pick);
                for (int i = _pickIndex + 1; i < _deck.Count; i++) _end.Add(_deck[i]);
            }
            float radius = Radius(t);
            Vector3 belayDeck = BelayDeck(t, radius);
            t.Path.Clear();
            ForgetPile(t);
            t.EndDropped = false;
            t.Path.Add(t.Frame.InverseTransformPoint(belayDeck));
            t.PathGuessed = !t.DeckFound;
            // Off the boat, the whole rope falls at the foot of the winch (off its rail onto the deck inside it), as a rope
            // let go of there does.
            bool aboard = Aboard(t);
            Vector3 from = OverEdge(t, belayDeck, radius, !aboard);
            if (!aboard) return;
            Vector3 feet = Feet(t, radius);
            float most = float.MaxValue;
            if (carried)
            {
                // Carried further than its rope reaches: as near the feet as leaves at least half of the coil.
                most = Mathf.Max(0f, meters - Vector3.Distance(BelayOf(t), belayDeck) - Laid(t, 0) - coiled * 0.5f);
                feet = WithinRope(t, from, feet, most, radius);
            }
            int run = t.Path.Count - 1;
            for (int tries = 0; ; tries++)
            {
                LayTo(t, from, feet, radius);
                // Round and over what is in the way takes more rope than straight there: nearer, then.
                float laid = Laid(t, run);
                if (tries == 3 || laid <= most * 1.02f || feet == from) break;
                t.Path.RemoveRange(run + 1, t.Path.Count - run - 1);
                feet = WithinRope(t, from, feet, Vector3.Distance(from, feet) * most / laid, radius);
            }
            int mid = t.Path.Count - 1;
            if (_end.Count > 0)
            {
                // From the coil to the rope still on deck, which stays where it lay, as long as it lay. It is taken up from
                // the point of it nearest the feet, so it does not run back over itself to where it was being picked up
                // (the coil takes what lay before that).
                Cut(_end, onDeck);
                // Only along its first meter: further on, rope that curls back near the feet still lies where it lay.
                int skip = 0;
                float nearest = float.MaxValue, along = 0f;
                for (int i = 0; i < _end.Count; i++)
                {
                    if (i > 0) along += Vector3.Distance(_end[i - 1], _end[i]);
                    if (along > 1f) break;
                    float d = (_end[i] - feet).sqrMagnitude;
                    if (d < nearest)
                    {
                        nearest = d;
                        skip = i;
                    }
                }
                if (skip > 0) _end.RemoveRange(0, skip);
                LayTo(t, feet, _end[0], radius);
                for (int i = 1; i < _end.Count; i++) t.Path.Add(t.Frame.InverseTransformPoint(_end[i]));
            }
            if (coiled <= 0.05f) return;
            t.MidIndex = mid;
            t.MidMeters = coiled;
            SetMid(t, radius, meters);
        }

        /// <summary>How much rope lies along Path from its point first on, in meters.</summary>
        private static float Laid(Tail t, int first)
        {
            float total = 0f;
            for (int i = first + 1; i < t.Path.Count; i++)
                total += Vector3.Distance(t.Frame.TransformPoint(t.Path[i - 1]), t.Frame.TransformPoint(t.Path[i]));
            return total;
        }

        /// <summary>
        /// On the deck along the way from from to to, no further than most meters of rope lies (a tenth more than straight,
        /// for its curves, LayTo): to itself when that reaches, or from when no deck is found nearer.
        /// </summary>
        private static Vector3 WithinRope(Tail t, Vector3 from, Vector3 to, float most, float radius)
        {
            float lies = Vector3.Distance(from, to) * 1.1f;
            if (lies <= most) return to;
            Vector3 up = t.Frame.up;
            float share = lies > 1e-3f ? Mathf.Clamp01(most / lies) : 0f;
            for (int k = 4; k >= 1; k--)
            {
                Vector3 deck;
                if (TryDeck(t, Vector3.Lerp(from, to, share * k / 4f) - up * radius, 0.5f, 2.5f, out deck, true))
                    return deck + up * radius;
            }
            return from;
        }

        /// <summary>
        /// Lays a dropped coil (at Path[MidIndex]) for the rope as it lies to it and on from it: the way it lies flat, or
        /// that it heaps (FlatWay), then its size (FitMid).
        /// </summary>
        private static void SetMid(Tail t, float radius, float meters)
        {
            int mid = t.MidIndex;
            Vector3 at = t.Frame.TransformPoint(t.Path[mid]);
            // Judged from rope a quarter meter or more away: the point next to the coil can be a few millimeters off it.
            Vector3 arrive = t.Frame.TransformDirection(t.OutLocal);
            for (int i = mid - 1; i >= 0; i--)
            {
                Vector3 q = t.Frame.TransformPoint(t.Path[i]);
                arrive = at - q;
                if (Vector3.ProjectOnPlane(arrive, t.Frame.up).sqrMagnitude >= 0.0625f) break;
            }
            Vector3 onward = Vector3.zero;
            for (int i = mid + 1; i < t.Path.Count; i++)
            {
                Vector3 d = t.Frame.TransformPoint(t.Path[i]) - at;
                if (Vector3.ProjectOnPlane(d, t.Frame.up).sqrMagnitude < 0.0625f) continue;
                onward = d;
                break;
            }
            // Nothing goes on further than that: the coil ends the rope (its knot lies out behind it, AppendFlatCoil), and
            // takes the little rope that lay on past it.
            if (onward == Vector3.zero && mid + 1 < t.Path.Count) t.Path.RemoveRange(mid + 1, t.Path.Count - mid - 1);
            Vector3 way;
            t.MidFits = FlatWay(t, at, arrive, onward, t.Frame.up, radius, out way, out t.MidSlope);
            t.MidWayLocal = t.Frame.InverseTransformDirection(way);
            FitMid(t, meters);
        }

        /// <summary>
        /// Sizes a dropped coil (MidMeters) to take what the rope's lie from the winch to it and on from it does not, so
        /// the far end stays put. Measured as drawn (RestingPoints without its end), twice, since the coil's own end moves
        /// with its size.
        /// </summary>
        private static void FitMid(Tail t, float meters)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                _drop.Clear();
                RestingPoints(t, meters, _drop, false);
                t.MidMeters = Mathf.Max(0.05f, t.MidMeters - (Length(_drop) - meters));
            }
        }

        private static void Hang(Tail t)
        {
            // Its texture's density is measured again (StockTexture), from the rope as it is now.
            t.KeptUPerMeter = 0f;
            // One with no room under its winch goes by how much rope there is to hang up its rope (FindUp).
            if (LowRoom(t)) t.AsideLooked = false;
            CoilDeck(t);
            t.Hung = true;
            t.HungLength = t.LastLength = t.Rope.currentLength;
            t.Path.Clear();
            ForgetPile(t);
            t.EndDropped = false;
            t.MidIndex = -1;
            t.MidMeters = 0f;
            t.Falling = false;
            t.Dirty = true;
        }

        /// <summary>
        /// A rope running out of a hung coil would foul it, so the coil comes off and falls at the winch, as a coil is
        /// cast down on deck before its line is let go. A length set from outside in one go (the game putting the reef
        /// ropes in for the first moments after a load, a crewmate's boat arriving), or changed while nothing watched
        /// (in a shipyard), leaves it hung.
        /// </summary>
        private static void WatchHung(Tail t)
        {
            float now = t.Rope.currentLength;
            float meters = Grip.RopeMeters(t.Rope);
            float step = Mathf.Abs(now - t.LastLength) * meters;
            // Per second of game time: in the game's sped-up sleep a rope runs many times as far a frame.
            bool jumped = step > JumpMeters && step > FastestRun * Mathf.Max(Time.deltaTime, Time.unscaledDeltaTime);
            bool unwatched = Time.frameCount - t.WatchedFrame > 1;
            t.LastLength = now;
            t.WatchedFrame = Time.frameCount;
            if (GameState.justStarted || GameState.justStarted2 || jumped || unwatched)
            {
                t.HungLength = now;
                return;
            }
            if (Mathf.Abs(now - t.HungLength) * meters > CapsizeMeters)
            {
                // Coiled down on the deck, it pays out of the coil, or takes more onto it, where it lies (AsidePoints), until
                // too little is left to reach it from the winch.
                if (t.Aside && !Led(t) && Meters(t) > AsideReach(t)) t.HungLength = now;
                else Capsize(t);
            }
        }

        /// <summary>The rope from the winch to a coil coiled down on its deck (FindAside), with some to spare.</summary>
        private static float AsideReach(Tail t)
        {
            Vector3 belay = t.Rope.transform.position;
            Vector3 land = t.Frame.TransformPoint(t.AsideLandLocal);
            Vector3 spot = t.Frame.TransformPoint(t.AsideLocal);
            return Vector3.Distance(belay, land) * 1.5f + Vector3.Distance(land, spot) + 0.3f;
        }

        /// <summary>The hung coil comes off its winch and falls at the winch's foot, or off its rail onto the deck inside it.</summary>
        private static void Capsize(Tail t)
        {
            t.Hung = false;
            t.Path.Clear();
            ForgetPile(t);
            t.EndDropped = false;
            t.MidIndex = -1;
            t.MidMeters = 0f;
            Vector3 belayDeck = BelayDeck(t, Radius(t));
            t.Path.Add(t.Frame.InverseTransformPoint(belayDeck));
            t.PathGuessed = !t.DeckFound;
            if (Led(t))
            {
                // Off its lamp hook, onto the deck under it.
                t.PathGuessed = false;
                t.Dirty = true;
                StartFall(t);
                return;
            }
            if (t.Aside)
            {
                // Coiled down at a low winch's foot with too little left to reach it (WatchHung): what is left lies out from
                // the winch toward where its coil lay, not in a heap under the winch, which could not be reached standing.
                Vector3 spot = t.Frame.TransformPoint(t.AsideLocal);
                Vector3 land = t.Frame.TransformPoint(t.AsideLandLocal);
                if (t.AsideOutFirst && (!t.DeckFound || Vector3.Dot(belayDeck - land, t.Frame.up) <= StepHeight))
                {
                    // The deck under the winch not known now, or no longer a step above the foot: from the foot on.
                    t.Path[0] = t.AsideLandLocal;
                    t.PathGuessed = false;
                    LayTo(t, land, spot, Radius(t));
                }
                else if (t.AsideOutFirst)
                {
                    // Across the step it stands on and over its edge, down to the deck at the step's foot (the edge is
                    // within one of FindAside's looks of it), and on from there; not across the step's corner.
                    Vector3 brink = land + t.Frame.up * Vector3.Dot(belayDeck - land, t.Frame.up);
                    t.Path.Add(t.Frame.InverseTransformPoint(brink));
                    t.Path.Add(t.AsideLandLocal);
                    LayTo(t, land, spot, Radius(t));
                }
                else LayTo(t, belayDeck, spot, Radius(t));
                t.Dirty = true;
                StartFall(t);
                return;
            }
            // A winch on a rail: off the rail onto the deck inside it.
            OverEdge(t, belayDeck, Radius(t), true);
            t.Dirty = true;
            StartFall(t);
        }

        /// <summary>
        /// Fills _deck with the rope as it lies (the belay, its slack down to the deck from _deckTouch on, then along the
        /// deck to its end) and works out the coil. As at a pin, the hand takes up rope from the belay end: from the belay
        /// to the hand, then the loops (_coiled), then the rest hangs from the hand down to where it is picked up off the
        /// deck (PickUp) and lies on along the deck from there. onDeck is how much of it still lies on deck; complete once
        /// all of it is in the loops.
        /// </summary>
        private static void CoilState(Tail t, float meters, Vector3 hand, out float onDeck, out bool complete)
        {
            _deck.Clear();
            _deckTouch = RestingPoints(t, meters, _deck);
            float toHand = Vector3.Distance(_deck[0], hand);
            float most = Mathf.Max(0f, meters - toHand);
            float rest;
            if (_who != null)
            {
                // A crewmate's coil (BuildCrewCoil): its own count, the player's left alone.
                _who.Most = most;
                _who.Coiled = Mathf.Clamp(_who.Coiled, 0f, most);
                complete = _who.Coiled >= most - 0.01f;
                rest = most - _who.Coiled;
            }
            else
            {
                _coiled = Mathf.Clamp(_coiled, 0f, most);
                complete = _coiled >= most - 0.01f;
                _coilLeft = most - _coiled;
                rest = most - _coiled;
                // Finished: carried on at this size from here (Meters, _carryExtra).
                if (complete && _carryFrom < 0f && ReferenceEquals(t, _coiling)) _carryFrom = toHand;
            }
            PickUp(t, hand, Feet(t, Radius(t)), rest);
            _drop.Clear();
            onDeck = rest - AppendDrop(_drop, hand, _pick, t.Frame.up) * DropSlack(t);
        }

        /// <summary>
        /// Where coiling takes up the rope still on deck (_pick, on _deck between _pickIndex and the next point): of the
        /// rope past the winch's slack, the point nearest the player's feet (height and all, so not rope on another deck
        /// level) among those with rope enough lying past them for rest (the rope on from the hand) less the drop from the
        /// hand to them, so its far end slides in rather than out; where the slack meets the deck when there is none.
        /// Walking along the rope while coiling picks it up where it lies, at the player's feet, where a coil let go of
        /// drops.
        /// </summary>
        private static void PickUp(Tail t, Vector3 hand, Vector3 feet, float rest)
        {
            Vector3 up = t.Frame.up;
            int touch = Mathf.Clamp(_deckTouch, 0, _deck.Count - 1);
            _pickIndex = touch;
            _pick = _deck[touch];
            float total = 0f;
            for (int i = touch + 1; i < _deck.Count; i++) total += Vector3.Distance(_deck[i - 1], _deck[i]);
            float best = float.MaxValue, walked = 0f;
            for (int i = touch; i < _deck.Count - 1; i++)
            {
                Vector3 a = _deck[i];
                Vector3 ab = _deck[i + 1] - a;
                float length = ab.magnitude;
                Vector3 flat = Vector3.ProjectOnPlane(ab, up);
                float f = flat.sqrMagnitude > 1e-8f
                    ? Mathf.Clamp01(Vector3.Dot(Vector3.ProjectOnPlane(feet - a, up), flat) / flat.sqrMagnitude) : 0f;
                Vector3 q = a + ab * f;
                float lies = total - walked - length * f;
                // The drop curves a little (AppendDrop), and has slack when it swings.
                float drop = Vector3.Distance(hand, q) * 1.05f * DropSlack(t);
                float across = (feet - q).sqrMagnitude;
                if (rest - drop <= lies + 0.01f && across < best)
                {
                    best = across;
                    _pick = q;
                    _pickIndex = i;
                }
                walked += length;
            }
        }

        /// <summary>
        /// Rope hanging from from down to to, curving onto the deck there: adds its points after from, to last. Returns
        /// its length.
        /// </summary>
        private static float AppendDrop(List<Vector3> pts, Vector3 from, Vector3 to, Vector3 up)
        {
            Vector3 control = to + up * (Vector3.Dot(from - to, up) * 0.6f);
            float length = 0f;
            Vector3 prev = from;
            for (int i = 1; i <= 8; i++)
            {
                float f = i / 8f;
                Vector3 q = (1 - f) * (1 - f) * from + 2 * (1 - f) * f * control + f * f * to;
                length += Vector3.Distance(prev, q);
                pts.Add(q);
                prev = q;
            }
            return length;
        }

        // ---- shapes ----

        /// <summary>
        /// The rope held: from the belay to the hand, and from the hand on to its end. Taken where it lay, it lies there
        /// still (WinchLay, HeldLay), coming up off the deck to the hand; otherwise straight or sagging from the winch to the
        /// hand, and from the hand down to a heap at the feet. Shown in the follow view with Player Model, through the
        /// body's two hands as posed.
        /// </summary>
        private static void BuildHeld(Tail t, float meters, Vector3 belay, Vector3 hand, float sign)
        {
            // Taken from its coil on a lamp hook: the coil stays hung while it has rope; once the rope past the hand is all
            // out of it, it comes off the hook and the rope is held as any other is, until there is rope for it again.
            if (t.HookTaken && _who == null)
            {
                t.HookHeld = BuildHookHeld(t, meters, belay, hand, sign);
                if (t.HookHeld) return;
            }
            float radius = Radius(t);
            Vector3 up = t.Frame.up;
            _pts.Clear();
            _pts.Add(belay);
            // From the hand down to the deck just in front of the feet, then the heap.
            Vector3 feet = Feet(t, radius);
            // A rope gone taut stops short of the hand (Grip.RopeHand), and what hangs from it lands that much short of the
            // feet, so it does not follow the player walking on.
            float tautShort = _who != null ? 0f : Grip.ShortBy;
            if (tautShort > 0f)
            {
                Vector3 toBelay = Vector3.ProjectOnPlane(belay - feet, up);
                if (toBelay.sqrMagnitude > 1e-6f) feet += toBelay.normalized * Mathf.Min(tautShort, toBelay.magnitude);
            }
            bool aboard = Aboard(t);
            // Shown in the follow view with Sailwind Player Model, the rope runs through the body's two hands as posed:
            // from the winch into the one nearer it (toward), on to the other (grip), and down from there. Not while a
            // taut rope is drawn stopped short of the hand, slipping out of them.
            Vector3 toward = hand, grip = hand;
            Vector3 posedToward, posedAway;
            bool posed;
            if (_who != null)
            {
                // A crewmate's hands as Player Model poses them (ShowCrewHold).
                posedToward = _who.Toward;
                posedAway = _who.Away;
                posed = true;
            }
            else posed = PlayerModelLink.TryGetHands(out posedToward, out posedAway);
            if (tautShort <= 0f && posed
                && (posedToward - hand).sqrMagnitude < HandsNear * HandsNear && (posedAway - hand).sqrMagnitude < HandsNear * HandsNear)
            {
                toward = posedToward;
                grip = posedAway;
            }
            // The rope it takes from the winch through the hands as drawn, and its stopper knot below them, over the
            // distance from the winch to the hand itself: right click runs no rope past that (Grip.Drive), so the rope as
            // drawn gets shorter for as long as it runs, and its end with the knot comes to the hands.
            if (_who == null)
            {
                Vector3 real;
                if (!Grip.TryGetHand(out real)) real = hand;
                _heldOver = Vector3.Distance(belay, toward) + Vector3.Distance(toward, grip) + KnotLength(radius) - Vector3.Distance(belay, real);
                _heldOverWinch = t.Winch;
                _heldOverFrame = Time.frameCount;
            }
            // Lying where it lay from the winch to where it comes up off the deck to the hand, or straight to the hand, or
            // sagging to the deck while the rope taken hold of where it lay is still loose. Pulled straight, what lay there
            // is up off the deck for the rest of the hold.
            float loose = _who != null ? _who.Loose : Grip.Loose;
            if (loose <= 0.02f) t.WinchLay.Clear();
            // What lies is fitted to the hold's own hand point (Grip), not to the hands as posed or the view, so neither
            // moves rope on the deck: as much rope as the hold has between the winch and the hand, the rest pulled up off
            // what lay, or laid down under the hand. Pulled up into the rope that hung from the winch when it was taken, it
            // is held as rope pulled straight is (the sag below).
            if (aboard && t.WinchLay.Count >= 1)
            {
                float holds = Vector3.Distance(belay, hand) + loose;
                FitLay(t, t.WinchLay, t.WinchHeap, hand, true, DeckBelow(t, hand, feet, radius), holds, true, true, radius);
                if (t.WinchLay.Count <= t.LayAir + 1) t.WinchLay.Clear();
            }
            float span;
            if (aboard && t.WinchLay.Count >= 1)
            {
                for (int i = t.WinchLay.Count - 2; i >= 0; i--) _pts.Add(t.Frame.TransformPoint(t.WinchLay[i]));
                Vector3 rise = _pts[_pts.Count - 1];
                _leg.Clear();
                _leg.Add(toward);
                AppendDrop(_leg, toward, rise, up);
                for (int i = _leg.Count - 2; i >= 0; i--) _pts.Add(_leg[i]);
                span = Length(_pts);
            }
            else if (loose > 0.02f)
            {
                Vector3 from = belay;
                bool fromDeck = false;
                if (t.HasEdge && Aboard(t))
                {
                    // From a winch on a rail, over its edge and down the inside of the bulwark first, as rope let go of
                    // there lies (OverEdge): where there is a deck the bulwark's height below its face. Held from off the
                    // boat, it sags straight out to the hand.
                    Vector3 edge = t.Frame.TransformPoint(t.EdgeLocal);
                    Vector3 way = t.Frame.TransformDirection(t.EdgeWayLocal).normalized;
                    Vector3 face = edge + way * (t.FaceOut + radius);
                    Vector3 below;
                    if (Vector3.Dot(belay - edge, up) - radius >= -0.05f && TryDeck(t, face + way * 0.02f, 0.02f, 2f, out below, true)
                        && Vector3.Dot(edge - below, up) >= EdgeDrop)
                    {
                        _drop.Clear();
                        _drop.Add(belay);
                        AppendEdge(_drop, edge, up, way, belay, radius, false);
                        if (t.FaceOut > 0.01f) _drop.Add(face);
                        Vector3 foot = below + up * radius + way * 0.06f;
                        _drop.Add(foot);
                        // Only with rope enough for that way and back up to the hand; otherwise straight from the winch.
                        if (Vector3.Distance(belay, toward) + loose >= Length(_drop) + Vector3.Distance(foot, toward))
                        {
                            for (int i = 1; i < _drop.Count; i++) _pts.Add(_drop[i]);
                            from = foot;
                            fromDeck = true;
                        }
                    }
                }
                // The rope the hold has between the winch and the hand; what the route over the edge leaves of its
                // slack sags across to the hand.
                float held = Vector3.Distance(belay, toward) + loose;
                float route = Length(_pts);
                int slackFrom = _pts.Count;
                float drawn = route + AppendSlack(t, _pts, from, toward, Mathf.Max(0f, held - route - Vector3.Distance(from, toward)), up, radius);
                // More loose rope than can hang between them (a rope carried back toward its winch): it lies on the deck
                // in a bight, out the way it came from and back to the feet.
                // Once in a bight it stays in one until nearly all of that is taken up, so it does not go back and forth
                // between the two at the edge.
                bool inBight = Time.frameCount - t.BightFrame <= 2;
                if (held - drawn > (inBight ? BightLeast * 0.3f : BightLeast) && Aboard(t))
                {
                    _bight.Clear();
                    float lies = AppendBight(t, _bight, from, fromDeck, toward, held - route, up, radius, inBight ? 0.02f : 0.1f);
                    if (lies > 0f)
                    {
                        _pts.RemoveRange(slackFrom, _pts.Count - slackFrom);
                        _pts.AddRange(_bight);
                        drawn = route + lies;
                        t.BightFrame = Time.frameCount;
                    }
                }
                // The heap has what the hold does not, however much of it lying on the deck is drawn shorter.
                span = Mathf.Max(drawn, held);
            }
            else
            {
                span = Vector3.Distance(belay, toward);
                AppendQuiver(_pts, belay, toward, up, span);
                _pts.Add(toward);
                // Taut: rope that goes loose from here lies back toward where the player stands now (AppendBight).
                t.TowardLocal = t.Frame.InverseTransformPoint(feet);
                t.HasToward = true;
            }
            // What a quiver adds to the rope as drawn from the winch to the hand, so the rest of it is drawn no shorter
            // for it and its end stays where it is.
            float quiver = loose > 0.02f ? 0f : Mathf.Max(0f, Length(_pts) - span);
            // On from the one hand to the other.
            if ((grip - toward).sqrMagnitude > 1e-6f)
            {
                span += Vector3.Distance(toward, grip);
                _pts.Add(grip);
            }

            // Past the hand, lying where it lay (HeldLay): down from the hand to the deck toward it, along the deck to it,
            // and along it, as much of it as the rope past the hand reaches, the rest pulled up off it from its near end,
            // or what the hand brings back laid down there. Fitted from the hold's hand point, as the rope from the winch
            // is, and drawn from the hands.
            float past = meters - (Vector3.Distance(belay, hand) + loose);
            if (aboard && t.HeldLay.Count >= 1 && past > 0.01f)
            {
                Vector3 nearFit = t.Frame.TransformPoint(t.HeldLay[0]);
                Vector3 landFit = Landing(t, DeckBelow(t, hand, feet, radius), nearFit, radius);
                float downFit = Join(hand, landFit, up, true) * DropSlack(t);
                if (past > downFit + 0.01f)
                {
                    FitLay(t, t.HeldLay, t.HeldHeap, landFit, false, landFit, past - downFit, false, true, radius);
                    Vector3 near = t.Frame.TransformPoint(t.HeldLay[0]);
                    Vector3 land = (grip - hand).sqrMagnitude < 1e-6f ? landFit : Landing(t, DeckBelow(t, grip, feet, radius), near, radius);
                    _curve.Clear();
                    _curve.Add(grip);
                    float down = AppendDrop(_curve, grip, land, up) * DropSlack(t);
                    t.HeldPinned = true;
                    t.HeldStart = false;
                    float hangShort;
                    AppendHanging(t, HeldDrop, _pts, land, true, down, _curve, out hangShort);
                    AppendRun(t, _pts, land, near, radius);
                    for (int i = 1; i < t.HeldLay.Count; i++) _pts.Add(t.Frame.TransformPoint(t.HeldLay[i]));
                    t.LandLocal = t.Frame.InverseTransformPoint(land);
                    t.Landed = true;
                    // Not cut: what the hands as posed add to the rope as drawn is not taken off its far end.
                    Commit(t, radius, sign, EndKnot.OnDeck, 1f, false, RopeTube.HandSides);
                    return;
                }
                // Too little past the hand to reach the deck: it hangs from the hand, and lies nowhere any more.
                t.HeldLay.Clear();
            }
            t.Landed = false;

            Vector3 toWinch = Vector3.ProjectOnPlane(belay - feet, up);
            Vector3 away = toWinch.sqrMagnitude > 1e-4f ? -toWinch.normalized : t.Frame.TransformDirection(t.OutLocal);
            Vector3 landing = feet - away * 0.15f;
            _curve.Clear();
            _curve.Add(grip);
            float drop = AppendDrop(_curve, grip, landing, up) * DropSlack(t);
            // The heap moves with the player while held, so it stays a heap at the feet; a short end lies out loose once
            // the rope rests and can be checked against the boat once.
            float rest = meters - span - drop;
            float knot = KnotLength(radius);
            // Swinging, it comes to the feet once there are a few centimeters to spare and hangs free once a few short, so
            // a rope that just reaches does not switch between the two from frame to frame.
            bool pinned = SwingsHere(t) && !t.HeldStart ? (t.HeldPinned ? rest > -0.03f : rest > 0.05f) : rest > 0.01f;
            // Too short to reach the feet even straight (a hand held low), it hangs free.
            if (meters - span < Vector3.Distance(grip, landing)) pinned = false;
            t.HeldPinned = pinned;
            t.HeldStart = false;
            if (pinned)
            {
                // No longer than the rope there is, a few centimeters short of the drop at most (the dead band).
                float shortBy;
                int resting = AppendHanging(t, HeldDrop, _pts, landing, true, Mathf.Min(drop, meters - span), _curve, out shortBy);
                int end = _pts.Count - 1;
                float lying = 0f;
                // Between resting points: one fewer piece than points.
                for (int i = end, n = 1; n < resting && i > 2; i--, n++) lying += Vector3.Distance(_pts[i - 1], _pts[i]);
                // Sized by the rope's own length, not the swinging rope as drawn (a little shorter, as links fold), so the
                // knot does not creep about as it swings; but when swinging failed this frame and the drop was drawn as its
                // shorter curve, the heap takes what is left of the rope.
                float heap = shortBy > 0f ? Mathf.Max(0f, meters - Length(_pts)) : rest;
                AppendHeap(_pts, t, _pts[end], away, up, heap, radius, t.Seed, false);
                // At the feet, raised clear of the deck, or up the drop to them, less so the further up it is.
                Cut(_pts, meters + quiver);
                Commit(t, radius, sign, EndKnot.OnDeck, KnotLift(Mathf.Max(0f, rest) + lying, radius), false, RopeTube.HandSides);
            }
            else if (meters - knot >= span)
            {
                // Its end hangs below the hand, or, swinging, lies on the deck under it, its knot raised clear of it.
                float shortBy;
                int resting = AppendHanging(t, HeldDrop, _pts, landing, false, meters - span, _curve, out shortBy);
                float lying = 0f;
                for (int i = _pts.Count - 1, n = 1; n < resting && i > 2; i--, n++) lying += Vector3.Distance(_pts[i - 1], _pts[i]);
                Cut(_pts, meters + quiver);
                // Its end on the deck (a link or more resting there): the knot lies on it, raised clear.
                Commit(t, radius, sign, resting > 0 ? EndKnot.OnDeck : EndKnot.InAir,
                    resting > 0 ? KnotLift(lying + KnotLength(radius), radius) : 1f, false, RopeTube.HandSides);
            }
            else
            {
                // The hand holds its end, drawn whole from the belay even when the tail is shorter, the knot just past it.
                Cut(_pts, span + quiver);
                Commit(t, radius, sign, EndKnot.PastEnd, 1f, false, RopeTube.HandSides);
            }
        }

        /// <summary>
        /// Keeps the rope as it lies for a hold taken along meters along it as drawn (TookHold): back from there to the
        /// winch (WinchLay) and on to its end (HeldLay), each list from that point. A coil hung on its winch is capsized onto
        /// the deck under it first, as before working its rope, and one coiled down at its winch's foot stays there; either
        /// is taken where its rope comes onto the deck, so it runs off the coil's top. A rope still falling is kept as it
        /// comes to lie.
        /// </summary>
        private static void KeepLay(Tail t, float along)
        {
            float meters = Meters(t);
            if (t.Hung)
            {
                if (!t.Aside || Led(t)) Capsize(t);
                along = -1f;
            }
            _layPts.Clear();
            int touch = RestingPoints(t, meters, _layPts);
            if (_layPts.Count < 2) return;
            if (along < 0f)
            {
                along = 0f;
                for (int i = 1; i <= touch && i < _layPts.Count; i++) along += Vector3.Distance(_layPts[i - 1], _layPts[i]);
            }
            float walked = 0f;
            int k = _layPts.Count - 1;
            Vector3 at = _layPts[k];
            for (int i = 1; i < _layPts.Count; i++)
            {
                float piece = Vector3.Distance(_layPts[i - 1], _layPts[i]);
                if (walked + piece >= along)
                {
                    k = i - 1;
                    at = Vector3.Lerp(_layPts[i - 1], _layPts[i], piece > 1e-6f ? (along - walked) / piece : 0f);
                    break;
                }
                walked += piece;
            }
            Transform frame = t.Frame;
            t.WinchLay.Add(frame.InverseTransformPoint(at));
            for (int i = k; i >= 0; i--) t.WinchLay.Add(frame.InverseTransformPoint(_layPts[i]));
            // Its first points are the belay and the rope hanging from it, down to where it meets the deck (touch).
            t.LayAir = Mathf.Clamp(touch, 0, k + 1);
            t.HeldLay.Add(frame.InverseTransformPoint(at));
            for (int i = k + 1; i < _layPts.Count; i++) t.HeldLay.Add(frame.InverseTransformPoint(_layPts[i]));
        }

        /// <summary>
        /// Fits rope lying where it lay (lay, Frame space, from its end at the hand) to budget meters, joined at that end to
        /// from: by rope coming down from the hand in the air onto the deck there (rises, as AppendDrop), or by a straight
        /// run along the deck. With too much, rope comes up off it from that end, which moves on along it; all of it but
        /// its last point if need be, which then stays (keepLast: the belay) or is dragged straight after from. With
        /// layDown and too little, the rest lies down (heap keeps what it made, LaidHeap): the first time, once there is
        /// FirstLayDown of it, in a heap at downAt on the deck with a run on from there to the lay; then onto that heap, a
        /// little at a time; with that heap all taken up, in a new one where the rope from the hand meets the run, with no
        /// run of its own. Without heap, the first way each time.
        /// </summary>
        private static void FitLay(Tail t, List<Vector3> lay, LaidHeap heap, Vector3 from, bool rises, Vector3 downAt, float budget,
            bool keepLast, bool layDown, float radius)
        {
            if (lay.Count == 0 || float.IsNaN(budget) || float.IsInfinity(budget)) return;
            // Laid down here before, and still lying at the start of the lay: the run on to the anchor, and its heap.
            bool laid = heap != null && heap.Laid(lay);
            bool heaped = laid && heap.On(lay);
            if (heap != null && !laid) heap.Clear();
            else if (heap != null && !heaped)
            {
                heap.Count = 0;
                heap.Meters = 0f;
            }
            Transform frame = t.Frame;
            Vector3 up = frame.up;
            float total = 0f;
            Vector3 prev = frame.TransformPoint(lay[0]);
            Vector3 first = prev;
            for (int i = 1; i < lay.Count; i++)
            {
                Vector3 p = frame.TransformPoint(lay[i]);
                total += Vector3.Distance(prev, p);
                prev = p;
            }
            float now = Join(from, first, up, rises) + total;
            if (now > budget + 0.001f)
            {
                // Rope on along the lay from the start of each piece.
                float rest = total;
                for (int i = 0; i < lay.Count - 1; i++)
                {
                    Vector3 a = frame.TransformPoint(lay[i]), b = frame.TransformPoint(lay[i + 1]);
                    float piece = Vector3.Distance(a, b);
                    if (Join(from, b, up, rises) + rest - piece <= budget)
                    {
                        // Somewhere along this piece: halved down to well under a millimeter.
                        float lo = 0f, hi = 1f;
                        for (int n = 0; n < 16; n++)
                        {
                            float mid = (lo + hi) * 0.5f;
                            if (Join(from, Vector3.Lerp(a, b, mid), up, rises) + rest - piece * mid <= budget) hi = mid;
                            else lo = mid;
                        }
                        Vector3 cut = frame.InverseTransformPoint(Vector3.Lerp(a, b, hi));
                        lay.RemoveRange(0, i + 1);
                        lay.Insert(0, cut);
                        // Taken up off the heap's top: what is left of it is the heap that much rope makes; past its foot,
                        // what is left is the run on from it, the anchor kept.
                        if (heaped && i + 1 < heap.Count)
                        {
                            heap.Count -= i;
                            heap.Meters = LocalLength(frame, lay, heap.Count);
                        }
                        else if (heaped)
                        {
                            heap.Count = 0;
                            heap.Meters = 0f;
                        }
                        return;
                    }
                    rest -= piece;
                }
                Vector3 last = lay[lay.Count - 1];
                lay.Clear();
                if (heap != null) heap.Clear();
                if (!keepLast)
                {
                    // Its end dragged straight after the hand, on the deck.
                    Vector3 end = frame.TransformPoint(last);
                    Vector3 away = end - from;
                    float far = away.magnitude;
                    float reach = Mathf.Max(0f, budget);
                    if (far > reach && far > 1e-4f)
                    {
                        end = from + away * (reach / far);
                        Vector3 deck;
                        if (TryDeck(t, end - up * radius, 0.3f, 0.6f, out deck, true)) end = deck + up * radius;
                        last = frame.InverseTransformPoint(end);
                    }
                }
                lay.Add(last);
                return;
            }
            if (!layDown || budget - now <= 0.001f) return;
            if (heaped)
            {
                // Onto the heap it last lay down in, from its top: laid again that much bigger, the same way, so the rope
                // already in it stays where it is.
                Vector3 foot = frame.TransformPoint(heap.FootLocal);
                Vector3 heapWay = frame.TransformDirection(heap.WayLocal);
                float grown = heap.Meters + (budget - now);
                for (int pass = 0; pass < 2; pass++)
                {
                    _layRun.Clear();
                    _layRun.Add(foot);
                    AppendHeap(_layRun, t, foot, heapWay, up, grown, radius, heap.Seed, false);
                    // The rope from the hand comes down onto its new top: what that adds or saves, once.
                    float longer = Join(from, _layRun[_layRun.Count - 1], up, rises) - Join(from, first, up, rises);
                    if (pass == 1 || Mathf.Abs(longer) <= 0.003f) break;
                    grown = Mathf.Max(heap.Meters, grown - longer);
                }
                if (grown <= heap.Meters + 0.001f || _layRun.Count < 2) return;
                lay.RemoveRange(0, heap.Count);
                _layLocal.Clear();
                for (int i = _layRun.Count - 1; i >= 0; i--) _layLocal.Add(frame.InverseTransformPoint(_layRun[i]));
                // Its foot exactly as before, so the lay still has it (LaidHeap.On).
                _layLocal[_layLocal.Count - 1] = heap.FootLocal;
                lay.InsertRange(0, _layLocal);
                heap.Count = _layLocal.Count;
                heap.Meters = LocalLength(frame, lay, heap.Count);
                return;
            }
            if (budget - now < FirstLayDown) return;
            int seed = t.Seed + 3 + (_falls++ % 13) * 7;
            if (laid)
            {
                // Its heap all taken up, the run on from it left: a new heap where the rope from the hand comes down onto
                // that run, its front, with no run of its own, so rope laid down again and again leaves no runs behind.
                // Drawn top first, it leaves the front the other way from the lay going on from there.
                Vector3 onFrom = lay.Count >= 2 ? frame.TransformPoint(lay[1]) - first : first - downAt;
                Vector3 heapWay = Vector3.ProjectOnPlane(-onFrom, up);
                float over = budget - now;
                for (int pass = 0; pass < 2; pass++)
                {
                    _layRun.Clear();
                    _layRun.Add(first);
                    AppendHeap(_layRun, t, first, heapWay, up, over, radius, seed, false);
                    float longer = Join(from, _layRun[_layRun.Count - 1], up, rises) - Join(from, first, up, rises);
                    if (pass == 1 || Mathf.Abs(longer) <= 0.003f) break;
                    over -= longer;
                    if (over < FirstLayDown * 0.5f) return;
                }
                if (_layRun.Count < 2) return;
                _layLocal.Clear();
                for (int i = _layRun.Count - 1; i >= 1; i--) _layLocal.Add(frame.InverseTransformPoint(_layRun[i]));
                lay.InsertRange(0, _layLocal);
                heap.Count = _layLocal.Count + 1;
                heap.FootLocal = lay[heap.Count - 1];
                heap.WayLocal = frame.InverseTransformDirection(heapWay.sqrMagnitude > 1e-8f ? heapWay.normalized : Vector3.zero);
                heap.Seed = seed;
                heap.Meters = LocalLength(frame, lay, heap.Count);
                return;
            }
            // Laid down the first time: from downAt, a heap of what is over, then on along the deck to the lay, which is
            // the anchor from then on. Only once there is more over than the way round by downAt takes.
            float run = Vector3.Distance(downAt, first);
            float extra = budget - Join(from, downAt, up, rises) - run - total;
            if (extra < FirstLayDown) return;
            // Drawn top first, the run going on from its foot to the lay: laid from its foot the other way.
            Vector3 way = Vector3.ProjectOnPlane(downAt - first, up);
            for (int pass = 0; pass < 2; pass++)
            {
                _layRun.Clear();
                _layRun.Add(downAt);
                AppendHeap(_layRun, t, downAt, way, up, extra, radius, seed, false);
                // The rope from the hand comes down onto the heap's top, not its foot: the heap is laid again that much
                // smaller, once.
                float more = Join(from, _layRun[_layRun.Count - 1], up, rises) - Join(from, downAt, up, rises);
                if (pass == 1 || more <= 0.02f || extra - more < 0.05f) break;
                extra -= more;
            }
            // From the end at the hand: the heap from its top down to its foot (downAt), then the run along the deck on to
            // the lay, which ends on the lay's own first point, which it keeps.
            int after = lay.Count;
            Vector3 anchor = lay[0];
            _layLocal.Clear();
            for (int i = _layRun.Count - 1; i >= 0; i--) _layLocal.Add(frame.InverseTransformPoint(_layRun[i]));
            int heapPoints = _layLocal.Count;
            _layRun.Clear();
            AppendRun(t, _layRun, downAt, first, radius);
            for (int i = 0; i < _layRun.Count - 1; i++) _layLocal.Add(frame.InverseTransformPoint(_layRun[i]));
            lay.InsertRange(0, _layLocal);
            if (heap == null) return;
            heap.After = after;
            heap.AnchorLocal = anchor;
            if (heapPoints >= 2)
            {
                heap.Count = heapPoints;
                heap.FootLocal = lay[heapPoints - 1];
                heap.WayLocal = frame.InverseTransformDirection(way.sqrMagnitude > 1e-8f ? way.normalized : Vector3.zero);
                heap.Seed = seed;
                heap.Meters = LocalLength(frame, lay, heapPoints);
            }
            else
            {
                heap.Count = 0;
                heap.Meters = 0f;
            }
        }

        /// <summary>The length of the first count points of a Frame-space list, in the world.</summary>
        private static float LocalLength(Transform frame, List<Vector3> pts, int count)
        {
            float length = 0f;
            count = Mathf.Min(count, pts.Count);
            for (int i = 1; i < count; i++) length += Vector3.Distance(frame.TransformPoint(pts[i - 1]), frame.TransformPoint(pts[i]));
            return length;
        }

        /// <summary>Rope from from to p: hanging down from the hand onto the deck there (rises, AppendDrop), or straight.</summary>
        private static float Join(Vector3 from, Vector3 p, Vector3 up, bool rises)
        {
            if (!rises) return Vector3.Distance(from, p);
            Vector3 control = p + up * (Vector3.Dot(from - p, up) * 0.6f);
            float length = 0f;
            Vector3 prev = from;
            for (int i = 1; i <= 8; i++)
            {
                float f = i / 8f;
                Vector3 q = (1 - f) * (1 - f) * from + 2 * (1 - f) * f * control + f * f * p;
                length += Vector3.Distance(prev, q);
                prev = q;
            }
            return length;
        }

        /// <summary>
        /// Adds a straight run along the deck from from (not added) to to (added, always), in RunStep pieces, each on the
        /// deck within a step of the line's ends.
        /// </summary>
        private static void AppendRun(Tail t, List<Vector3> pts, Vector3 from, Vector3 to, float radius)
        {
            Vector3 up = t.Frame.up;
            float length = Vector3.Distance(from, to);
            int pieces = Mathf.Clamp(Mathf.CeilToInt(length / RunStep), 1, MostRunPieces);
            // Between two decks, from a step above the higher to a step below the lower.
            float rise = Vector3.Dot(to - from, up);
            for (int i = 1; i < pieces; i++)
            {
                float f = (float)i / pieces;
                Vector3 p = Vector3.Lerp(from, to, f);
                Vector3 onDeck;
                if (TryDeck(t, p - up * radius, StepHeight + Mathf.Max(-rise * f, rise * (1f - f)),
                    StepHeight + Mathf.Max(rise * f, -rise * (1f - f)), out onDeck, true)) p = onDeck + up * radius;
                pts.Add(p);
            }
            pts.Add(to);
        }

        /// <summary>
        /// The deck under a point in the air (a hand), looked for from the feet's height so not a rail cap or ledge between,
        /// rope's radius up; the feet where there is none (a hand held out over the side).
        /// </summary>
        private static Vector3 DeckBelow(Tail t, Vector3 p, Vector3 feet, float radius)
        {
            Vector3 up = t.Frame.up;
            Vector3 level = p - up * Vector3.Dot(p - feet, up);
            Vector3 found;
            if (TryDeck(t, level - up * radius, 0.3f, 0.6f, out found, true)) return found + up * radius;
            return feet;
        }

        /// <summary>Where rope down from a hand over under meets the deck: LandToward from under toward near, or near itself.</summary>
        private static Vector3 Landing(Tail t, Vector3 under, Vector3 near, float radius)
        {
            Vector3 up = t.Frame.up;
            Vector3 to = Vector3.ProjectOnPlane(near - under, up);
            float far = to.magnitude;
            if (far <= LandToward) return near;
            Vector3 land = under + to * (LandToward / far);
            Vector3 found;
            if (TryDeck(t, land - up * radius, 0.3f, 0.6f, out found, true)) land = found + up * radius;
            return land;
        }

        /// <summary>
        /// Let go of with the rope past the hand lying where it lay (LetGo): on from Path's last point (where the rope from
        /// the hand met the deck) along the deck to HeldLay, and along it to the rope's end; what hung from the hand, and
        /// what the rope from the winch takes less lying than it did held, in a heap there (MidIndex), so the rope that lay
        /// stays where it lies. Up off its near end first when the rope from the winch takes more.
        /// </summary>
        private static void LayOn(Tail t, float radius)
        {
            float meters = Meters(t);
            _layPts.Clear();
            RestingPoints(t, meters, _layPts, false);
            float rest = meters - Length(_layPts);
            int at = t.Path.Count - 1;
            Vector3 last = t.Frame.TransformPoint(t.Path[at]);
            FitLay(t, t.HeldLay, null, last, false, last, rest, false, false, radius);
            if (t.HeldLay.Count == 0) return;
            Vector3 near = t.Frame.TransformPoint(t.HeldLay[0]);
            _layRun.Clear();
            _layRun.Add(last);
            AppendRun(t, _layRun, last, near, radius);
            for (int i = 1; i < _layRun.Count; i++) t.Path.Add(t.Frame.InverseTransformPoint(_layRun[i]));
            for (int i = 1; i < t.HeldLay.Count; i++) t.Path.Add(t.HeldLay[i]);
            float laid = Length(_layRun);
            for (int i = 1; i < t.HeldLay.Count; i++)
                laid += Vector3.Distance(t.Frame.TransformPoint(t.HeldLay[i - 1]), t.Frame.TransformPoint(t.HeldLay[i]));
            float over = rest - laid;
            if (over > 0.01f)
            {
                t.MidIndex = at;
                t.MidMeters = over;
                t.MidFits = false;
            }
        }

        /// <summary>
        /// The rope from from (the belay, or with fromDeck where it comes onto the deck from its rail) to the hand, length
        /// of it, when that is more than reaches between them by spare or more: down onto the deck, along it out to a
        /// bight's far end and back to the deck by the feet, and up to the hand. The bight lies toward where the rope
        /// was last taut (TowardLocal), as rope carried back along itself does, as far out as its length takes it; or as
        /// far as there is deck that way at the feet's height, the rest of it then not drawn. Adds its points after
        /// from (not from itself), keeps the far end for a let go (BightLocal and the two with it), and returns the
        /// points' length; 0, with nothing added or kept, when the rope is not long enough for one, there is no deck
        /// to lie it on, or something stands between the winch and its far end.
        /// </summary>
        private static float AppendBight(Tail t, List<Vector3> pts, Vector3 from, bool fromDeck, Vector3 hand, float length, Vector3 up,
            float radius, float spare)
        {
            int first = pts.Count;
            Vector3 feet = Feet(t, radius);
            Vector3 start = fromDeck ? from : BelayDeck(t, radius);
            Vector3 toward = t.HasToward ? t.Frame.TransformPoint(t.TowardLocal) : feet + (feet - start);
            Vector3 way = Vector3.ProjectOnPlane(toward - (start + feet) * 0.5f, up);
            if (way.sqrMagnitude < 1e-4f) way = Vector3.ProjectOnPlane(feet - start, up);
            if (way.sqrMagnitude < 1e-4f) way = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.OutLocal), up);
            if (way.sqrMagnitude < 1e-6f) return 0f;
            way.Normalize();
            // Down from the winch it leans the way it lies on from there, and comes up to the hand from that side of the
            // feet.
            const float lean = 0.25f;
            Vector3 a = start;
            float down = 0f;
            if (!fromDeck)
            {
                a = OnDeck(t, start - up * radius + way * lean, 0.3f, 0.5f) + up * radius;
                down = AppendDrop(pts, from, a, up);
            }
            Vector3 c = OnDeck(t, feet - up * radius + way * lean, 0.3f, 0.5f) + up * radius;
            _bightUp.Clear();
            _bightUp.Add(hand);
            float rise = AppendDrop(_bightUp, hand, c, up);
            // Its round end, a little apart, takes about this much more rope than a sharp one would.
            float apart = Mathf.Max(2.2f * radius, 0.06f);
            float lying = length - down - rise - 2.8f * apart;
            if (lying <= Vector3.Distance(a, c) + spare)
            {
                pts.RemoveRange(first, pts.Count - first);
                return 0f;
            }
            // The far end: out along way from between the two, at the height of the deck by the feet, where going
            // there and back takes the length lying.
            Vector3 mid = (a + c) * 0.5f;
            mid += up * Vector3.Dot(c - mid, up);
            float near = 0f, far = lying;
            for (int i = 0; i < 24; i++)
            {
                float k = (near + far) * 0.5f;
                Vector3 p = mid + way * k;
                if (Vector3.Distance(p, a) + Vector3.Distance(p, c) < lying) near = k;
                else far = k;
            }
            // On the deck the feet are on, with nothing in the way; where the deck ends short of it or something
            // stands there, as far out as it goes.
            Vector3 tip;
            if (!StaysOnDeck(t, c, mid + way * near, radius, out tip))
            {
                float good = 0f, bad = 1f;
                Vector3 found = c;
                for (int i = 0; i < 6; i++)
                {
                    float f = (good + bad) * 0.5f;
                    Vector3 at;
                    if (StaysOnDeck(t, c, mid + way * (near * f), radius, out at))
                    {
                        good = f;
                        found = at;
                    }
                    else bad = f;
                }
                if (good <= 0f)
                {
                    pts.RemoveRange(first, pts.Count - first);
                    return 0f;
                }
                tip = found;
            }
            // Nothing of the boat between where it comes down from the winch and its far end (a mast, a cabin).
            Transform visual, walk;
            Vector3 leg = tip - a;
            Vector3 hit;
            if (leg.sqrMagnitude > 1e-4f && DeckSpace(t, out visual, out walk)
                && CastOnBoat(visual, walk, a + up * StepHeight, leg.normalized, leg.magnitude, out hit) < float.MaxValue)
            {
                pts.RemoveRange(first, pts.Count - first);
                return 0f;
            }
            // Round its end, the stretch from the winch on the winch's side of it.
            Vector3 across = Vector3.Cross(up, way);
            if (Vector3.Dot(a - mid, across) < 0f) across = -across;
            AppendOnDeck(t, pts, pts.Count > first ? pts[pts.Count - 1] : from, tip + across * apart, up, radius);
            pts.Add(tip + way * apart);
            pts.Add(tip - across * apart);
            AppendOnDeck(t, pts, tip - across * apart, c, up, radius);
            for (int i = _bightUp.Count - 2; i >= 0; i--) pts.Add(_bightUp[i]);
            t.BightLocal = t.Frame.InverseTransformPoint(tip);
            t.BightAcrossLocal = t.Frame.InverseTransformVector(across * apart);
            t.BightWayLocal = t.Frame.InverseTransformVector(way * apart);
            float total = 0f;
            Vector3 last = from;
            for (int i = first; i < pts.Count; i++)
            {
                total += Vector3.Distance(last, pts[i]);
                last = pts[i];
            }
            return total;
        }

        /// <summary>Adds the rope lying on the deck from a (not added) to b, in a few pieces, each on the deck under it.</summary>
        private static void AppendOnDeck(Tail t, List<Vector3> pts, Vector3 a, Vector3 b, Vector3 up, float radius)
        {
            int pieces = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(a, b) / 0.2f), 1, 16);
            // From no higher than a step above the higher end, so a piece passing under or beside something is not drawn up
            // onto it.
            float rise = Vector3.Dot(b - a, up);
            for (int i = 1; i <= pieces; i++)
            {
                float f = (float)i / pieces;
                Vector3 p = Vector3.Lerp(a, b, f);
                Vector3 deck;
                if (i < pieces && TryDeck(t, p - up * radius, StepHeight + Mathf.Max(-rise * f, rise * (1f - f)),
                    Mathf.Max(0.4f, StepHeight + Mathf.Max(rise * f, -rise * (1f - f))), out deck)) p = deck + up * radius;
                pts.Add(p);
            }
        }

        /// <summary>
        /// The points between the belay and the hand of a rope that has just gone taut (Grip.TautAge), which quivers as a
        /// plucked string does and comes still; none once it is still, or with swinging off. The hand is added after.
        /// </summary>
        private static void AppendQuiver(List<Vector3> pts, Vector3 belay, Vector3 hand, Vector3 up, float span)
        {
            // Only the player's own rope quivers; a crewmate's going taut is not known here.
            float age = _who != null ? -1f : Grip.TautAge;
            if (age < 0f || age > QuiverSeconds || span < 0.2f || !Swings()) return;
            float most = Mathf.Min(QuiverMost, QuiverPerSpeed * Grip.TautSpeed) * Mathf.Clamp01(span / QuiverSpan)
                * Mathf.Exp(-age / QuiverFade);
            if (!(most > 0.001f)) return;
            Vector3 along = (hand - belay) / span;
            // Up and down mostly, across the rope, and a little from side to side.
            Vector3 rise = up - along * Vector3.Dot(up, along);
            if (rise.sqrMagnitude < 1e-4f) rise = Vector3.Cross(along, Mathf.Abs(along.x) < 0.9f ? Vector3.right : Vector3.forward);
            rise.Normalize();
            Vector3 side = Vector3.Cross(along, rise);
            float beat = 2f * Mathf.PI * QuiverBeat * age;
            for (int i = 1; i < QuiverPieces; i++)
            {
                float f = (float)i / QuiverPieces;
                float whole = Mathf.Sin(Mathf.PI * f), halves = Mathf.Sin(2f * Mathf.PI * f);
                pts.Add(Vector3.Lerp(belay, hand, f)
                    + rise * (most * (whole * Mathf.Sin(beat) + 0.35f * halves * Mathf.Sin(beat * 1.9f)))
                    + side * (most * 0.3f * whole * Mathf.Sin(beat * 0.8f + 1f)));
            }
        }

        // The tail and rope radius the hanging rope's links look under (LinkFloor), and the look itself, made once.
        private static Tail _floorTail;
        private static float _floorRadius;
        private static readonly Swing.FloorAt _linkFloor = LinkFloor;

        /// <summary>
        /// What a link of the rope hanging from the hand comes down on: the boat's deck under it, raised by the rope's
        /// radius; nothing over the side. Looked for from a step (StepHeight) above the link as it last lay, so rope
        /// drawn over a coaming or a step comes up onto it, and a ledge or rail cap higher than that, which it hangs under,
        /// is not taken for it.
        /// </summary>
        private static bool LinkFloor(Vector3 world, out Vector3 floor)
        {
            bool found = TryDeck(_floorTail, world, StepHeight, 2.5f, out floor);
            if (found) floor += _floorTail.Frame.up * _floorRadius;
            return found;
        }

        /// <summary>
        /// Whether rope hanging from the hand swings: with swinging on (Swings), and the player aboard the rope's own boat,
        /// whose space it swings in. Held or coiled from off the boat, it keeps the drop's curve.
        /// </summary>
        private static bool SwingsHere(Tail t)
        {
            return Swings() && Aboard(t);
        }

        /// <summary>
        /// The rope from the belay to the hand with slack in it (Grip.Loose): sagging between them by as much as that
        /// slack takes, lying on the boat where it would sag through it (each point on what is under it, looked for from
        /// where the rope would run pulled straight, so not on a rail cap or ledge it sags below; not over the side). Adds
        /// its points after the belay, the hand last, and returns its length.
        /// </summary>
        private static float AppendSlack(Tail t, List<Vector3> pts, Vector3 belay, Vector3 hand, float slack, Vector3 up, float radius)
        {
            float span = Mathf.Max(0.1f, Vector3.Distance(belay, hand));
            // A shallow curve sagging h is about 8 h^2 / 3 span longer than straight.
            float sag = Mathf.Sqrt(3f * span * slack / 8f);
            Vector3 control = (belay + hand) * 0.5f - up * (2f * sag);
            const int pieces = 24;
            int first = pts.Count;
            _slackHeld.Clear();
            Transform visual, walk;
            bool look = DeckSpace(t, out visual, out walk), lies = false;
            Vector3 prev = belay;
            float at = 0f;
            for (int i = 1; i <= pieces; i++)
            {
                float f = (float)i / pieces;
                Vector3 q = SlackAt(belay, control, hand, f), sagged = q;
                bool held = look && i < pieces && SlackLies(visual, walk, belay, hand, f, up, radius, ref q);
                if (look && !held && !lies)
                {
                    // Something thin between two points that both hang clear (a rail): over it, wherever along the piece it
                    // is, so it is not found and lost as the hand moves.
                    Vector3 step = sagged - prev, hit;
                    float far = step.magnitude;
                    float d = far > 1e-4f ? CastOnBoat(visual, walk, prev, step / far, far, out hit) : float.MaxValue;
                    if (d < float.MaxValue)
                    {
                        float over = Mathf.Lerp(at, f, Mathf.Clamp01((d + 0.01f) / far));
                        Vector3 top = SlackAt(belay, control, hand, over);
                        if (over < f && SlackLies(visual, walk, belay, hand, over, up, radius, ref top))
                        {
                            pts.Add(top);
                            _slackHeld.Add(true);
                        }
                    }
                }
                pts.Add(q);
                _slackHeld.Add(held);
                lies = held;
                prev = sagged;
                at = f;
            }
            DrapeSlack(pts, first, belay, hand, up);
            float length = 0f;
            prev = belay;
            for (int i = first; i < pts.Count; i++)
            {
                length += Vector3.Distance(prev, pts[i]);
                prev = pts[i];
            }
            return length;
        }

        // Which of the slack's points lie on the boat (AppendSlack), reused.
        private static readonly List<bool> _slackHeld = new List<bool>();
        // Rope lying over a rail or an edge comes down from it to either side no steeper than this.
        private const float DrapeSlope = 0.6f;

        private static Vector3 SlackAt(Vector3 belay, Vector3 control, Vector3 hand, float f)
        {
            return (1f - f) * (1f - f) * belay + 2f * (1f - f) * f * control + f * f * hand;
        }

        /// <summary>
        /// Raises q, the slack's point f of the way from belay to hand, onto what of the boat it sags into, looked for from
        /// where the rope would run pulled straight. Whether it did.
        /// </summary>
        private static bool SlackLies(Transform visual, Transform walk, Vector3 belay, Vector3 hand, float f, Vector3 up, float radius,
            ref Vector3 q)
        {
            float above = Mathf.Max(0.02f, Vector3.Dot(Vector3.Lerp(belay, hand, f) - q, up) + 0.02f);
            Vector3 under;
            if (CastOnBoat(visual, walk, q + up * above, -up, above + 3f, out under) == float.MaxValue) return false;
            float below = Vector3.Dot(under - q, up) + radius;
            if (below <= 0f) return false;
            q += up * below;
            return true;
        }

        /// <summary>
        /// The slack's points from first on, either side of those that lie on something, raised to come down from it as
        /// draped rope does (DrapeSlope), not hang on as if it were not there with one point standing up on a rail; never
        /// above the rope pulled straight.
        /// </summary>
        private static void DrapeSlack(List<Vector3> pts, int first, Vector3 belay, Vector3 hand, Vector3 up)
        {
            if (!_slackHeld.Contains(true)) return;
            Vector3 flat = Vector3.ProjectOnPlane(hand - belay, up);
            float span = flat.sqrMagnitude;
            // Nearly straight up and down: there is no side to come down on.
            if (span < 0.01f) return;
            float rise = Vector3.Dot(hand - belay, up);
            for (int way = 1; way >= -1; way -= 2)
            {
                bool over = false;
                float height = 0f;
                Vector3 last = belay;
                for (int n = 0; n < pts.Count - first; n++)
                {
                    int i = way > 0 ? first + n : pts.Count - 1 - n;
                    Vector3 p = pts[i];
                    float h = Vector3.Dot(p - belay, up);
                    if (over) height -= DrapeSlope * Vector3.ProjectOnPlane(p - last, up).magnitude;
                    last = p;
                    if (_slackHeld[i - first] && (!over || h >= height))
                    {
                        over = true;
                        height = h;
                        continue;
                    }
                    if (!over || i == pts.Count - 1) continue;
                    float straight = rise * Mathf.Clamp01(Vector3.Dot(p - belay, flat) / span);
                    float to = Mathf.Min(height, straight);
                    if (to > h) pts[i] = p + up * (to - h);
                }
            }
        }

        /// <summary>
        /// How much longer than its curve (AppendDrop) rope hanging from the hand is: its slack to swing with (Swing), or
        /// none when it does not swing.
        /// </summary>
        private static float DropSlack(Tail t)
        {
            return SwingsHere(t) ? Swing.Slack : 1f;
        }

        // What hangs from the hand (AppendHanging): the rope down from a hold, or from a coil in the hand.
        private const int HeldDrop = 1;
        private const int CoilDrop = 2;

        /// <summary>
        /// Adds to pts, after the top of curve (already last in it), the rope hanging from it (what), length of it: swinging
        /// (Swing.Chain, SwingsHere) down to bottom on the deck when pinned or hanging free, each link stopping on the deck
        /// under it (LinkFloor); or, not swinging, along curve (the drop's curve, top first, AppendDrop), its end hanging
        /// along it when not pinned. Returns how many of its last points lie on the deck (none when not swinging); shortBy
        /// is how much shorter than length it drew (the curve, without slack, when swinging fails).
        /// </summary>
        private static int AppendHanging(Tail t, int what, List<Vector3> pts, Vector3 bottom, bool pinned, float length,
            List<Vector3> curve, out float shortBy)
        {
            int before = pts.Count;
            shortBy = 0f;
            // A crewmate's hold (_who) swings in its own chain, so it does not take over the player's.
            Swing.Chain chain = _who != null ? _who.Chain : _chain;
            if (SwingsHere(t))
            {
                try
                {
                    // Hanging free, it starts along the curve as far as it reaches.
                    if (!pinned) Cut(curve, length);
                    _floorTail = t;
                    _floorRadius = Radius(t);
                    chain.Run(t, what, t.Frame, curve[0], bottom, pinned, length, _linkFloor,
                        Swing.Space.Of(t.Frame).WindPush(Body(t), Swing.RopeWind, Swing.RopeWindMost, t.Seed), curve, pts);
                    return chain.Resting;
                }
                catch (Exception e)
                {
                    pts.RemoveRange(before, pts.Count - before);
                    chain.Forget();
                    SwingFailed("the rope from the hand", e);
                }
                finally
                {
                    _floorTail = null;
                }
            }
            for (int i = 1; i < curve.Count; i++) pts.Add(curve[i]);
            if (pinned) shortBy = Mathf.Max(0f, length - Length(curve));
            return 0;
        }

        private static void BuildCoiling(Tail t, float meters, float sign)
        {
            // Only a resting build marks bunches (RestingPoints); none are left from one that faulted.
            float radius = Radius(t);
            // A crewmate's (_who): the hand their coil hangs from, as Player Model poses them. The player's own: in front of
            // the eyes, or with Player Model's body shown, the hand it holds the coil in.
            Vector3 hand = _who != null ? _who.Hand : HandPosition();
            Vector3 holding;
            if (_who == null && PlayerModelLink.TryGetCoilHand(out holding) && (holding - hand).sqrMagnitude < HandsNear * HandsNear)
                hand = holding;
            if (_who == null)
            {
                _coilDrawnHand = t.Frame.InverseTransformPoint(hand);
                _coilDrawnFrame = Time.frameCount;
                _coilDrawnTail = t;
            }
            float onDeck;
            bool complete;
            CoilState(t, meters, hand, out onDeck, out complete);
            float coiled = _who != null ? _who.Coiled : _coiled;
            Swing.Pendulum handCoil = _who != null ? _who.CoilSwing : _handCoil;
            _pts.Clear();
            _pts.Add(_deck[0]);
            _pts.Add(hand);
            Transform view = _mouse != null ? _mouse.transform : null;
            Vector3 up = t.Frame.up;
            Vector3 side = _who != null ? Vector3.ProjectOnPlane(_who.Right, up)
                : view != null ? Vector3.ProjectOnPlane(view.right, up) : t.Frame.TransformDirection(t.SideLocal);
            if (side.sqrMagnitude < 1e-6f) side = t.Frame.TransformDirection(t.SideLocal);
            // Away from the player, level, from the side (which stays level however far down the player looks).
            Vector3 outward = Vector3.Cross(side, up);
            // Held low (looking down, or crouched), the loops' bottoms rest on the deck under the hand, looked for from
            // just above it, so a hand a little into the deck still finds it and a roof or boom above it is not hit.
            Vector3 handDeck;
            bool underHand = TryDeck(t, hand, 0.1f, 2.5f, out handDeck);
            // Swinging from the hand as it moves, as the boat rolls and in the wind (SwingsHere); less as its bottom comes
            // down to the deck, and not at all resting on it, so loops lying on the deck stay put.
            Quaternion tilt = Quaternion.identity;
            if (SwingsHere(t))
            {
                try
                {
                    if (_who != null)
                    {
                        if (!ReferenceEquals(t.Frame, _who.CoilSwingFrame)) handCoil.Forget();
                        _who.CoilSwingFrame = t.Frame;
                    }
                    else
                    {
                        if (!ReferenceEquals(t.Frame, _handCoilFrame)) handCoil.Forget();
                        _handCoilFrame = t.Frame;
                    }
                    float clear = underHand ? Vector3.Dot(hand - handDeck, up) - CoilHeight * 1.03f - radius : 1f;
                    if (clear <= 0f)
                    {
                        // Resting on the deck: still, and starting from rest once it is lifted off.
                        handCoil.Forget();
                    }
                    else
                    {
                        Swing.Space space = Swing.Space.Of(t.Frame);
                        Quaternion turn = handCoil.Run(space.ToSim(hand), Vector3.down, CoilHeight * 0.55f, space.Gravity(),
                            space.WindPush(Body(t), Swing.CoilWind, Swing.CoilWindMost, t.Seed), Vector3.zero, 180f, HandCoilSwing);
                        turn = Quaternion.Slerp(Quaternion.identity, turn, Mathf.Clamp01(clear / 0.15f));
                        tilt = space.ToWorld(turn);
                    }
                }
                catch (Exception e)
                {
                    handCoil.Forget();
                    SwingFailed("the coil in the hand", e);
                }
            }
            else
            {
                handCoil.Forget();
            }
            AppendLoops(_pts, hand, side.normalized, outward.normalized, up, coiled, CoilHalfWidth, CoilHeight, radius, t.Seed,
                underHand, handDeck, tilt);
            // The rope still to come: down from the coil to where it is picked up off the deck (PickUp) and on along where
            // it lies, cut to what is left, so its end comes in along the deck as the coil grows.
            Vector3 coilEnd = _pts[_pts.Count - 1];
            _curve.Clear();
            _curve.Add(coilEnd);
            float hanging = AppendDrop(_curve, coilEnd, _pick, up) * DropSlack(t);
            float shortBy;
            AppendHanging(t, CoilDrop, _pts, _pick, true, hanging, _curve, out shortBy);
            // The rope on deck runs on from where it is picked up, even while the hanging end is still on its way there.
            if ((_pts[_pts.Count - 1] - _pick).sqrMagnitude > 1e-6f) _pts.Add(_pick);
            int restAt = _pts.Count - 1;
            for (int i = _pickIndex + 1; i < _deck.Count; i++) _pts.Add(_deck[i]);
            Cut(_pts, meters);
            float drawn = 0f;
            for (int i = restAt + 1; i < _pts.Count; i++) drawn += Vector3.Distance(_pts[i - 1], _pts[i]);
            // Kept for how the player's own coil ends (FinishCoil); a crewmate's ends with their lay.
            if (_who == null)
            {
                _drawnOnDeck = drawn;
                _drawnPickLocal = t.Frame.InverseTransformPoint(_pick);
                _drawnPickIndex = _pickIndex;
                _drawnTail = t;
                _drawnFrame = Time.frameCount;
                _drawnMeters = meters;
            }
            // Lying on the deck, or hanging down to it, the knot is raised clear of it; one in the coil hangs free.
            Commit(t, radius, sign, drawn > 0.01f ? EndKnot.OnDeck : EndKnot.InAir, KnotLift(drawn, radius), false, RopeTube.HandSides);
        }

        private static void BuildResting(Tail t, float meters, float sign)
        {
            float radius = Radius(t);
            // Rope the winch hauls in comes off it under the winch; rope it lets out goes from there first.
            if (t.Hung) ForgetPile(t);
            else SyncPile(t);
            _pts.Clear();
            RestingPoints(t, meters, _pts);
            // A hung coil's end lies in its hank, with no knot, and so does the end of one coiled down at its winch's foot.
            Commit(t, radius, sign, t.Hung ? EndKnot.None : EndKnot.OnDeck, 1f, t.Hung);
            t.BuiltMeters = meters;
            t.Dirty = false;
        }

        /// <summary>
        /// The rope as it is drawn now starts falling to where it comes to lie (BuildFalling): let go of, a coil dropped,
        /// a hung coil come off its winch. Not when it is not drawn (out of view), or with RopeFall off.
        /// </summary>
        private static void StartFall(Tail t)
        {
            t.Falling = false;
            if (_fallDown || !Plugin.RopeFall.Value || t.Go == null || t.Renderer == null || !t.Renderer.enabled) return;
            int body = Mathf.Min(t.DrawnBody, t.Drawn.Count);
            // Led to a lamp hook, the run to it stays where it is and the rope falls from the hook on.
            int first = Led(t) ? Mathf.Clamp(t.DrawnLead, 0, body) : 0;
            if (body - first < 2) return;
            if (t.FallSource == null)
            {
                t.FallSource = new List<Vector3>();
                t.FallFrom = new List<Vector3>();
                t.FallTo = new List<Vector3>();
                t.FallTime = new List<float>();
                t.FallSettle = new List<float>();
            }
            // A hung coil's swinging piece as far round as it has swung (DrawnPoint).
            bool swung = t.DrawnSwingFrom >= 0 && t.SwingBuilt && t.SwingGo != null;
            Quaternion turn = swung ? t.SwingGo.transform.localRotation : Quaternion.identity;
            t.FallSource.Clear();
            for (int i = first; i < body; i++)
            {
                Vector3 local = t.Drawn[i];
                if (swung && i >= t.DrawnSwingFrom && (i < t.DrawnSwingTo || (i == t.DrawnSwingTo && i == t.Drawn.Count - 1)))
                    local = t.SwingPivotLocal + turn * (local - t.SwingPivotLocal);
                t.FallSource.Add(local);
            }
            // With the rope its knot took up, straight on from its end, so it falls as long as it will lie (the fall's
            // own knot takes that much again, Commit).
            if (t.DrawnKnot > 0f && t.Frame != null)
            {
                int last = t.FallSource.Count - 1;
                Vector3 end = t.FallSource[last];
                Vector3 on = Vector3.zero;
                for (int i = last - 1; i >= 0 && on.sqrMagnitude < 1e-10f; i--) on = end - t.FallSource[i];
                if (on.sqrMagnitude >= 1e-10f)
                    t.FallSource.Add(end + on.normalized * (t.DrawnKnot / Mathf.Max(1e-3f, t.Frame.lossyScale.x)));
            }
            t.Falling = true;
            t.FallLaid = false;
            t.FallStart = Time.time;
        }

        /// <summary>
        /// A rope on its way down to the deck (StartFall): each part of it drops straight down to the height it comes to
        /// lie at, as fast as a thing dropped that far falls, and goes across to where it lies only from partway down
        /// (FallDrift), settling there once down; so it falls as rope does, rather than sliding through the air to its
        /// place. A part with far to go across (FallSlide) comes down onto the deck only as it gets there. Once it is all down, or if it cannot be laid out, it rests (BuildResting). A fault ends falling for the
        /// session; rope then lies on the deck at once.
        /// </summary>
        private static void BuildFalling(Tail t, float meters, float sign)
        {
            try
            {
                // A rope that runs while it falls (its winch worked, its pair hauled) lies as it then is, at once.
                if (!t.Hung && !_fallDown && Plugin.RopeFall.Value && (t.FallLaid || LayFall(t, meters))
                    && Mathf.Abs(meters - t.FallMeters) <= 0.01f)
                {
                    float age = Time.time - t.FallStart;
                    if (age >= 0f && age < t.FallSeconds)
                    {
                        _pts.Clear();
                        float scale = Mathf.Max(1e-3f, t.Frame.lossyScale.x);
                        for (int i = 0; i < t.FallFrom.Count; i++)
                        {
                            // Down (Frame's own up, its y) as a thing dropped; across from partway down, eased in and out.
                            Vector3 from = t.FallFrom[i], to = t.FallTo[i];
                            float drop = t.FallTime[i], settle = t.FallSettle[i];
                            Vector3 move = to - from;
                            float down = Mathf.Abs(move.y) * scale;
                            move.y = 0f;
                            float across = move.magnitude * scale;
                            float f = Mathf.Clamp01(age / drop);
                            float driftFrom = drop * FallDrift * Mathf.Clamp01(1f - across / Mathf.Max(down, 0.05f));
                            float g = Mathf.Clamp01((age - driftFrom) / Mathf.Max(1e-3f, drop + settle - driftFrom));
                            g = g * g * (3f - 2f * g);
                            float last = Mathf.Clamp01((across - FallSlide) / FallSlide);
                            Vector3 at = Vector3.Lerp(from, to, g);
                            at.y = Mathf.Lerp(from.y, to.y, Mathf.Min(f * f, 1f - (1f - g) * last));
                            _pts.Add(t.Frame.TransformPoint(at));
                        }
                        // Its knot raised clear of the deck as it comes down onto it: the end as it was drawn had its own
                        // raising already.
                        Commit(t, Radius(t), sign, EndKnot.OnDeck, Mathf.Clamp01(age / t.FallSeconds), false, RopeTube.HandSides);
                        // The rope at rest is still to draw.
                        t.Dirty = true;
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                _fallDown = true;
                Faults.LogOnce("dropping a rope to the deck", e,
                    "Rope let go of lies on the deck at once for the rest of this session; rope tails and hauling are not affected.");
            }
            t.Falling = false;
            BuildResting(t, meters, sign);
        }

        /// <summary>
        /// Lays out a fall: the rope as it was (FallSource) and as it comes to lie (RestingPoints), each at the same
        /// places along the rope, which are every point of either, so it starts exactly as it was drawn and ends exactly
        /// as it will lie. False when there is nothing to fall (either is no line).
        /// </summary>
        private static bool LayFall(Tail t, float meters)
        {
            // As BuildResting lays it, in _pts, so what of it is bunched up is marked (RestingPoints).
            SyncPile(t);
            t.FallMeters = meters;
            _pts.Clear();
            RestingPoints(t, meters, _pts);
            _fallTarget.Clear();
            for (int i = 0; i < _pts.Count; i++) _fallTarget.Add(t.Frame.InverseTransformPoint(_pts[i]));
            _pts.Clear();
            float scale = Mathf.Max(1e-3f, t.Frame.lossyScale.x);
            float fromLength = Along(t.FallSource, _fallAlongFrom) * scale, toLength = Along(_fallTarget, _fallAlongTo) * scale;
            // No line, or one that is not a number anywhere (which the loop below would never get past).
            if (!(fromLength >= 0.05f) || !(toLength >= 0.05f) || float.IsInfinity(fromLength) || float.IsInfinity(toLength))
            {
                return false;
            }
            t.FallFrom.Clear();
            t.FallTo.Clear();
            t.FallTime.Clear();
            t.FallSettle.Clear();
            _fallAlong.Clear();
            float step = FallStep / Mathf.Max(fromLength, toLength);
            int a = 0, b = 0, ka = 0, kb = 0;
            int na = _fallAlongFrom.Count, nb = _fallAlongTo.Count;
            float last = -1f, longest = FallLeast;
            // Each pass takes at least one point of one line or the other.
            for (int pass = 0; (a < na || b < nb) && pass <= na + nb; pass++)
            {
                float u = Mathf.Min(a < na ? _fallAlongFrom[a] : 2f, b < nb ? _fallAlongTo[b] : 2f);
                int taken = a + b;
                while (a < na && _fallAlongFrom[a] <= u) a++;
                while (b < nb && _fallAlongTo[b] <= u) b++;
                if (a + b == taken) break;
                // Points closer than FallStep are passed over, but for the rope's end.
                bool ends = a >= na && b >= nb;
                if (!ends && u - last < step) continue;
                last = u;
                Vector3 from = AtAlong(t.FallSource, _fallAlongFrom, ref ka, u), to = AtAlong(_fallTarget, _fallAlongTo, ref kb, u);
                // Down (Frame's y) as a thing dropped that far, then across to its place.
                Vector3 move = to - from;
                float time = Mathf.Clamp(Mathf.Sqrt(2f * Mathf.Abs(move.y) * scale / FallGravity), FallLeast, FallMost);
                move.y = 0f;
                float settle = Mathf.Min(FallSettleMost, move.magnitude * scale * FallSettle);
                if (time + settle > longest) longest = time + settle;
                t.FallFrom.Add(from);
                t.FallTo.Add(to);
                t.FallTime.Add(time);
                t.FallSettle.Add(settle);
                _fallAlong.Add(u);
            }
            if (t.FallFrom.Count < 2) return false;
            t.FallSeconds = longest;
            t.FallLaid = true;
            return true;
        }

        /// <summary>Fills along with how far along the line each of its points is, 0 to 1, and returns its length.</summary>
        private static float Along(List<Vector3> pts, List<float> along)
        {
            along.Clear();
            float total = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                if (i > 0) total += Vector3.Distance(pts[i - 1], pts[i]);
                along.Add(total);
            }
            if (total > 1e-6f)
                for (int i = 0; i < along.Count; i++) along[i] /= total;
            if (along.Count > 0) along[along.Count - 1] = 1f;
            return total;
        }

        /// <summary>
        /// The point u (0 to 1) along a line (Along); k is the piece it was last found on, for asking in order.
        /// </summary>
        private static Vector3 AtAlong(List<Vector3> pts, List<float> along, ref int k, float u)
        {
            int n = pts.Count;
            if (n < 2) return n == 1 ? pts[0] : Vector3.zero;
            while (k < n - 2 && along[k + 1] < u) k++;
            float span = along[k + 1] - along[k];
            return span > 1e-9f ? Vector3.Lerp(pts[k], pts[k + 1], (u - along[k]) / span) : pts[k + 1];
        }

        private static void ForgetPile(Tail t)
        {
            t.PileMeters = 0f;
            t.RestLength = t.Rope != null ? Mathf.Clamp01(t.Rope.currentLength) : -1f;
            t.FootIndex = 0;
        }

        /// <summary>The pile under the winch brought up to the rope as it is now (what the winch moved since).</summary>
        private static void SyncPile(Tail t)
        {
            // As much as the tail grew or shrank (TailFor, capped at MaxMeters).
            float length = Mathf.Clamp01(t.Rope.currentLength);
            float travel = Grip.RopeMeters(t.Rope);
            if (t.RestLength >= 0f)
                t.PileMeters = Mathf.Max(0f, t.PileMeters + TailFor(length, travel) - TailFor(t.RestLength, travel));
            t.RestLength = length;
        }

        /// <summary>
        /// A hung coil with no room under its winch (FindAside), from the belay (the last of pts): down off the drum
        /// straight into the top of the coil coiled down flat at the winch's foot, its end tucked into the coil, with no
        /// knot lying out, as a hung coil's end stays in its hank. The loops take what the way down does not (as FitMid
        /// sizes a dropped coil), so nothing of it is cut off. Returns the index of the first point on the deck.
        /// </summary>
        private static int AsidePoints(Tail t, float meters, float radius, List<Vector3> pts)
        {
            t.SwingFree = false;
            t.SwingFrom = t.SwingTo = -1;
            Vector3 up = t.Frame.up;
            Vector3 spot = t.Frame.TransformPoint(t.AsideLocal);
            Vector3 land = t.Frame.TransformPoint(t.AsideLandLocal);
            Vector3 way = t.Frame.TransformDirection(t.AsideWayLocal);
            Vector3 from = pts[pts.Count - 1];
            for (int i = 1; i <= FallPieces; i++) pts.Add(FallAt(from, land, up, (float)i / FallPieces, t.AsideOutFirst));
            int touch = pts.Count - 1;
            if ((spot - land).sqrMagnitude > 1e-6f) AppendOnDeck(t, pts, land, spot, up, radius);
            int bunch = pts.Count - 1;
            float loops = meters - Length(pts);
            for (int pass = 0; pass < 3; pass++)
            {
                if (pass > 0)
                {
                    loops = Mathf.Max(0.05f, loops - (Length(pts) - meters));
                    pts.RemoveRange(bunch + 1, pts.Count - bunch - 1);
                }
                AppendFlatCoil(pts, spot, way, up, loops, radius, t.Seed, 0f, t.AsideSlope, true);
            }
            Cut(pts, meters);
            return Mathf.Clamp(touch, 0, pts.Count - 1);
        }

        /// <summary>
        /// The tail as it rests, hung or on deck, from the belay, cut to its length. Without end (on deck), the rope lying
        /// along Path is all there is: no heap or loose end past it, and not cut, for measuring. Returns the index of the
        /// first point on the deck past the slack from the winch.
        /// </summary>
        private static int RestingPoints(Tail t, float meters, List<Vector3> pts, bool end = true)
        {
            float radius = Radius(t);
            Vector3 up = t.Frame.up;
            // From the winch, or from the lamp hook it is led to (its run there is drawn in front of it, Commit).
            Vector3 belay = BelayOf(t);
            pts.Add(belay);
            int touch = 1;
            if (t.Hung && Led(t))
            {
                HookHungPoints(t, meters, radius, pts);
                return touch;
            }
            if (t.Hung && t.Aside)
            {
                // Coiled down on the deck beside a winch with no room under it.
                return AsidePoints(t, meters, radius, pts);
            }
            if (t.Hung)
            {
                // Its loops run to the rope's end, so it is not cut.
                HungPoints(t, meters, radius, pts);
                return touch;
            }
            else
            {
                if (t.Path.Count == 0) t.Path.Add(t.Frame.InverseTransformPoint(BelayDeck(t, radius)));
                int next = Sag(t, belay, up, pts);
                // Where the rope first meets the deck under the winch (past a rail it is mounted on), what the winch has
                // hauled in lies piled. The rope from the winch comes down onto the top of the pile, where it lays more
                // on (and takes it off again), and runs on along the deck from the bottom of it, so the rope lying on
                // the deck stays where it lies. Not bunched: it is rope between the winch and a hand taking it further out.
                bool pile = end && t.PileMeters > 0.01f, piled = false;
                int foot = Mathf.Max(next, Mathf.Min(t.FootIndex, t.Path.Count - 1));
                // Without a sag, the first point on deck is Path[0], added next.
                touch = next == 0 ? pts.Count : pts.Count - 1;
                if (pile && next > 0 && (foot == next || next >= t.Path.Count) && pts.Count > SagPieces)
                {
                    // Under the sag: the sag comes down onto the pile's top instead of the deck beside it.
                    piled = true;
                    Vector3 at = pts[pts.Count - 1];
                    Vector3 ahead = next < t.Path.Count ? t.Frame.TransformPoint(t.Path[next]) - at : Vector3.zero;
                    if (Vector3.ProjectOnPlane(ahead, up).sqrMagnitude < 1e-6f) ahead = at - pts[pts.Count - 2];
                    _pile.Clear();
                    // Drawn top first, the rope going on from its foot (ahead): laid from there the other way.
                    AppendHeap(_pile, t, at, -ahead, up, t.PileMeters, radius, t.Seed + 2, false);
                    if (_pile.Count > 0)
                    {
                        Vector3 top = _pile[_pile.Count - 1];
                        Vector3 under = t.Frame.TransformPoint(t.Path[0]);
                        int first = pts.Count - SagPieces;
                        for (int k = 1; k <= SagPieces; k++)
                        {
                            float f = (float)k / SagPieces;
                            pts[first + k - 1] = (1f - f) * (1f - f) * belay + 2f * (1f - f) * f * under + f * f * top;
                        }
                        for (int k = _pile.Count - 2; k >= 0; k--) pts.Add(_pile[k]);
                        pts.Add(at);
                    }
                }
                for (int i = next; i < t.Path.Count; i++)
                {
                    Vector3 p = t.Frame.TransformPoint(t.Path[i]);
                    if (pile && !piled && i == foot)
                    {
                        piled = true;
                        // At the foot of a rail's bulwark, out from its face; otherwise laid from its foot the other way from
                        // the rope going on, since it is drawn top first.
                        Vector3 ahead = t.HasEdge && t.FootIndex > 0 && i == t.FootIndex
                            ? Vector3.Cross(t.Frame.TransformDirection(t.EdgeWayLocal), up)
                            : i + 1 < t.Path.Count ? p - t.Frame.TransformPoint(t.Path[i + 1])
                            : -t.Frame.TransformDirection(t.OutLocal);
                        _pile.Clear();
                        AppendHeap(_pile, t, p, ahead, up, t.PileMeters, radius, t.Seed + 2, false);
                        for (int k = _pile.Count - 1; k >= 0; k--) pts.Add(_pile[k]);
                    }
                    // The sag can end on a path point; it is not drawn twice.
                    if ((p - pts[pts.Count - 1]).sqrMagnitude > 1e-6f) pts.Add(p);
                    if (i == t.MidIndex && t.MidMeters > 0.01f)
                    {
                        // A coil dropped here lies flat as it was in the hand, the way FinishCoil found room for, or heaps
                        // where there was none; the rope runs on from it to the next point.
                        if (t.MidFits)
                        {
                            // The rope goes on toward the next point, or at the rope's end lies out past the coil, long
                            // enough for its knot (AddKnot) to lie on the deck.
                            bool endsHere = i + 1 >= t.Path.Count;
                            AppendFlatCoil(pts, p, t.Frame.TransformDirection(t.MidWayLocal), up, t.MidMeters, radius, t.Seed,
                                endsHere ? FlatLead(radius) : 0f, t.MidSlope);
                        }
                        else
                        {
                            // Heaped square to the rope going on from it, so that rope does not run through it.
                            Vector3 ahead = i + 1 < t.Path.Count ? t.Frame.TransformPoint(t.Path[i + 1]) - p
                                : pts.Count >= 2 ? p - pts[pts.Count - 2] : t.Frame.TransformDirection(t.OutLocal);
                            AppendHeap(pts, t, p, ahead, up, t.MidMeters, radius, t.Seed + 1, false);
                        }
                    }
                }
                if (!end) return Mathf.Clamp(touch, 0, pts.Count - 1);
                // No path left for it (a sag too short to curve, on a path of one point): where the rope ends up on the deck.
                if (pile && !piled)
                {
                    Vector3 at = pts[pts.Count - 1];
                    Vector3 ahead = pts.Count >= 2 ? at - pts[pts.Count - 2] : t.Frame.TransformDirection(t.OutLocal);
                    _pile.Clear();
                    AppendHeap(_pile, t, at, ahead, up, t.PileMeters, radius, t.Seed + 2, false);
                    for (int k = _pile.Count - 1; k >= 0; k--) pts.Add(_pile[k]);
                    if (_pile.Count > 0) pts.Add(at);
                }
                Vector3 last = pts[pts.Count - 1];
                Vector3 way = pts.Count >= 2 ? last - pts[pts.Count - 2] : t.Frame.TransformDirection(t.OutLocal);
                // Let go of from the hand: heaped where it fell, lying as it did while held (EndDropped); otherwise a short
                // end lies out loose on along the way the rope ran.
                bool dropped = t.EndDropped;
                if (dropped)
                {
                    Vector3 held = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.EndWayLocal), up);
                    if (held.sqrMagnitude > 1e-6f) way = held;
                }
                AppendHeap(pts, t, last, way, up, meters - Length(pts), radius, t.Seed, !dropped);
            }
            Cut(pts, meters);
            return Mathf.Clamp(touch, 0, pts.Count - 1);
        }

        /// <summary>
        /// The slack from the belay (the last of pts) down to the deck: hanging from the winch and curving onto the deck
        /// along where the rope lies (Path), up to SagMeters along it but not past a dropped coil, or out from under the
        /// winch, away from what it is mounted on, when the rope lies in a heap there. Adds the curve, ending on the
        /// deck, and returns the first Path index still to add; 0 when there is no slack to curve (the belay is at the
        /// deck, or a coil lies right under it).
        /// </summary>
        private static int Sag(Tail t, Vector3 belay, Vector3 up, List<Vector3> pts)
        {
            Vector3 p0 = t.Frame.TransformPoint(t.Path[0]);
            float want = Mathf.Min(SagMeters, Vector3.Dot(belay - p0, up) * 0.6f);
            if (want < 0.05f || t.MidIndex == 0) return 0;
            Vector3 touch;
            int next;
            if (t.Path.Count == 1)
            {
                // Out from what the winch, or the lamp hook it is led to, is on.
                Vector3 away = Vector3.ProjectOnPlane(t.Frame.TransformDirection(Led(t) ? t.LeadOutLocal : t.OutLocal), up);
                if (away.sqrMagnitude < 1e-6f) return 0;
                // On the deck there, or straight down when that is over the side or against something.
                if (!StaysOnDeck(t, p0, p0 + away.normalized * want, Radius(t), out touch)) return 0;
                next = 1;
            }
            else
            {
                int limit = t.MidIndex > 0 ? Mathf.Min(t.MidIndex, t.Path.Count - 1) : t.Path.Count - 1;
                // From a winch on a rail, onto the cap before the edge the rope goes over (OverEdge, whose first point is
                // round the edge), not through its corner.
                if (t.HasEdge && t.Path.Count > 1 && (t.Path[1] - t.EdgeLocal).sqrMagnitude * t.Frame.lossyScale.x * t.Frame.lossyScale.x < 0.01f)
                    limit = Mathf.Min(limit, 1);
                // Off a step to a capsized coil below it (Capsize): onto the step's top to over its edge (Path[1]), not
                // down the drop past it and so through the step's corner.
                if (!t.Hung && t.Aside && t.AsideOutFirst && t.Path.Count > 2 && (t.Path[2] - t.AsideLandLocal).sqrMagnitude < 1e-8f)
                    limit = Mathf.Min(limit, 1);
                touch = t.Frame.TransformPoint(t.Path[limit]);
                next = limit;
                float walked = 0f;
                Vector3 from = p0;
                for (int i = 1; i <= limit; i++)
                {
                    Vector3 to = t.Frame.TransformPoint(t.Path[i]);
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
            }
            // Down from the belay toward the deck under it, coming onto the deck along the rope.
            for (int i = 1; i <= SagPieces; i++)
            {
                float f = (float)i / SagPieces;
                pts.Add((1f - f) * (1f - f) * belay + 2f * (1f - f) * f * p0 + f * f * touch);
            }
            return next;
        }

        /// <summary>
        /// A hung coil, from the belay (the last of pts), hung as a coil is on a belaying pin: the rope round the drum's
        /// edge on the belay's side and down to the hank's top (Hook), or for an upright drum near an edge, over the drum's
        /// rim, across to the edge and round it; the strap it hangs by (AppendStrap); then the hank, loops all the same
        /// size to the rope's end, so a longer rope makes a fatter hank. Over a deck they would reach, the loops are
        /// shorter, to hang clear of it. Hung over a rail's edge with frames standing out below it (FaceOut), the hank
        /// hangs down outside them, its strap lying over them.
        /// </summary>
        private static void HungPoints(Tail t, float meters, float radius, List<Vector3> pts)
        {
            t.SwingFree = false;
            t.SwingFrom = t.SwingTo = -1;
            Vector3 up = t.Frame.up;
            Vector3 hook = t.Frame.TransformPoint(t.HookLocal);
            Vector3 side = t.Frame.TransformDirection(t.SideLocal).normalized;
            Vector3 outward = t.Frame.TransformDirection(t.OutLocal).normalized;
            Vector3 belay = pts[pts.Count - 1];
            bool hasDeck = t.CoilDeckFound;
            Vector3 deck = hasDeck ? t.Frame.TransformPoint(t.CoilDeckLocal) : Vector3.zero;

            // Hung up its rope (FindUp): up beside it to the hank. With too little rope for that (its length set while it
            // hung, as on a load), under its winch for now, and it is placed again (on the deck, CoilDeck).
            bool upRope = t.Up && UpRoute(t, meters, radius, pts, up, outward);
            if (t.Up && !upRope)
            {
                t.Up = false;
                t.HookLocal = t.HookBaseLocal;
                t.AsideLooked = false;
                hook = t.Frame.TransformPoint(t.HookLocal);
            }
            // Round the drum's edge and down, on the side of it the rope comes from.
            if (!upRope && t.HasRim)
            {
                Vector3 c = t.Frame.TransformPoint(t.RimLocal);
                Vector3 rimUp = t.Frame.TransformDirection(t.RimUpLocal).normalized;
                Vector3 b = belay - c;
                float across = Vector3.Dot(b, side);
                float upward = Vector3.Dot(b, rimUp);
                float leg = LegAngle(t);
                float from = 0f, sgn = 1f;
                // A belay near the axle tells nothing of a side: the rope comes over the top, the same way every time.
                if (across * across + upward * upward >= 0.25f * t.RimRadius * t.RimRadius)
                {
                    sgn = across >= 0f ? 1f : -1f;
                    from = Mathf.Atan2(Mathf.Abs(across), upward) * Mathf.Rad2Deg;
                }
                if (from < leg - 5f) AppendRim(pts, c, rimUp, side * sgn, t.RimRadius, Mathf.Max(0f, from), leg, Vector3.zero);
            }
            else if (!upRope)
            {
                // Out over the drum's rim (the rim of its round part, with the strap on a barrel above that).
                Vector3 over = t.Frame.TransformPoint(t.LipLocal);
                pts.Add(over);
                // Over the drum's rim, across to the edge it stands near and round it, out over what stands out from the
                // face below (FaceOut) and down to the hank's top.
                if (t.HasEdge)
                {
                    Vector3 edge = t.Frame.TransformPoint(t.EdgeLocal);
                    AppendEdge(pts, edge, up, outward, over, radius, false);
                    if (t.FaceOut > 0.01f) pts.Add(edge + outward * (t.FaceOut + radius));
                }
            }
            if (!upRope)
            {
                // A drum right down by the deck: the hank's top lies on it.
                if (hasDeck) hook = OntoDeck(hook, deck, up, outward, radius);
                pts.Add(hook);
                AppendStrap(t, pts, hook, up, side, outward, radius);
            }
            int top = pts.Count - 1;

            float forLoops = meters - Length(pts);
            if (forLoops <= 0.01f)
            {
                // Too short for a hank at all: no more rope drawn than there is.
                Cut(pts, meters);
                return;
            }
            // The deck is this far below the hank's top: its loops are shorter, down to a quarter, to hang clear of it.
            float room = hasDeck ? Vector3.Dot(hook - deck, up) - radius : float.MaxValue;
            float tall = room >= float.MaxValue * 0.5f ? CoilHeight : Mathf.Clamp((room - 0.08f) / 1.03f, CoilHeight * 0.25f, CoilHeight);
            // No more loops than the hank holds (HankLoops): a longer rope is coiled in wider loops, as a long rope is,
            // up to MostWide as wide.
            float wide = CoilHalfWidth;
            for (int k = 0; k < 4 && forLoops > HankLoops * LoopLength(wide, tall); k++)
                wide = Mathf.Min(wide * forLoops / (HankLoops * LoopLength(wide, tall)), CoilHalfWidth * MostWide);
            AppendLoops(pts, hook, side, outward, up, forLoops, wide, tall, radius, t.Seed, hasDeck, deck, Quaternion.identity, true);
            int end = pts.Count - 1;
            // Hanging free, clear of any deck below it, it swings from its top (DrawSwing), never back toward the bulwark
            // or the frames standing out from it (SwingBackLocal, SwingClear).
            Vector3 scale = t.Frame.lossyScale;
            bool even = Mathf.Abs(scale.x - scale.y) < 1e-3f * Mathf.Abs(scale.x) && Mathf.Abs(scale.x - scale.z) < 1e-3f * Mathf.Abs(scale.x);
            t.SwingFree = Swings() && even && room > tall * 1.03f + 0.05f && end > top;
            if (!t.SwingFree) return;
            try
            {
                SetSwing(t, top, end, hook, up, side, outward, wide, tall, radius);
            }
            catch (Exception e)
            {
                t.SwingFree = false;
                SwingFailed("setting a coil to swing", e);
            }
        }

        /// <summary>
        /// The strap a hung hank hangs by, as on a belaying pin: a bight of the rope pulled up through the hank's top,
        /// given a twist and dropped over the drum. From hook up one side, over the drum and down the other, back to hook.
        /// Over a drum on a mast (a rim), round its edge in front of the rope already on it; over an upright drum, round
        /// its top, and over the edge it hangs from when it hangs from one, beside the rope coming down it.
        /// </summary>
        private static void AppendStrap(Tail t, List<Vector3> pts, Vector3 hook, Vector3 up, Vector3 side, Vector3 outward, float radius)
        {
            if (t.HasRim)
            {
                Vector3 c = t.Frame.TransformPoint(t.RimLocal);
                Vector3 rimUp = t.Frame.TransformDirection(t.RimUpLocal).normalized;
                float leg = LegAngle(t);
                if (t.StrapOver)
                {
                    // Over the rope already round the barrel, from where a line from the hank's top touches it there.
                    float outer = t.RimRadius + radius * RimStrapOver;
                    float outerLeg = 180f - Mathf.Acos(Mathf.Clamp01(outer / Mathf.Max(outer, t.HookDrop))) * Mathf.Rad2Deg;
                    AppendRim(pts, c, rimUp, side, outer, outerLeg, -outerLeg, Vector3.zero);
                }
                else AppendRim(pts, c, rimUp, side, t.RimRadius, leg, -leg, outward * (radius * 2.2f));
            }
            else
            {
                Vector3 beside = side * (radius * 1.1f);
                Vector3 over = t.Frame.TransformPoint(t.OverLocal);
                // In over the rim of the round part to the barrel, with the strap on one (HangPoints).
                Vector3 lip = t.Frame.TransformPoint(t.LipLocal);
                bool lipped = (lip - over).sqrMagnitude > 1e-6f;
                Vector3 edge = t.Frame.TransformPoint(t.EdgeLocal);
                Vector3 outOver = outward * (t.FaceOut + radius);
                if (t.HasEdge)
                {
                    if (t.FaceOut > 0.01f) pts.Add(edge + beside + outOver);
                    AppendEdge(pts, edge + beside, up, outward, lip + beside, radius, true);
                }
                if (lipped) pts.Add(lip + beside);
                pts.Add(over + beside);
                // Round the drum's top.
                Vector3 center = t.Frame.TransformPoint(t.DrumTopLocal) + up * radius;
                Vector3 toOver = Vector3.ProjectOnPlane(over - center, up);
                if (toOver.sqrMagnitude > 1e-6f && t.DrumRing > 0f)
                {
                    // At the radius the rope comes onto the drum's top at, so it runs on round without a step.
                    float ring = toOver.magnitude;
                    toOver.Normalize();
                    Vector3 round = Vector3.Cross(up, toOver);
                    const int pieces = 16;
                    for (int k = 1; k < pieces; k++)
                    {
                        float a = k * (2f * Mathf.PI / pieces);
                        pts.Add(center + (toOver * Mathf.Cos(a) + round * Mathf.Sin(a)) * ring);
                    }
                }
                pts.Add(over - beside);
                if (lipped) pts.Add(lip - beside);
                if (t.HasEdge)
                {
                    AppendEdge(pts, edge - beside, up, outward, lip - beside, radius, false);
                    if (t.FaceOut > 0.01f) pts.Add(edge - beside + outOver);
                }
            }
            pts.Add(hook);
        }

        /// <summary>A hung coil's swinging piece and how it swings (HungPoints): its ends, top, line, width and room.</summary>
        private static void SetSwing(Tail t, int top, int end, Vector3 hook, Vector3 up, Vector3 side, Vector3 outward,
            float wide, float tall, float radius)
        {
            // The hank swings from its top, where the strap holds it, to the rope's end in it.
            t.SwingFrom = top;
            t.SwingTo = end;
            t.SwingPivotLocal = t.Frame.InverseTransformPoint(hook);
            Vector3 back = -Vector3.ProjectOnPlane(outward, up);
            t.SwingBackLocal = back.sqrMagnitude > 1e-6f ? t.Frame.InverseTransformDirection(back.normalized) : Vector3.zero;
            t.SwingLength = tall * 0.55f;
            // Its widest loop (8% over its size) and its bundle out from its middle (BundleSpot).
            t.SwingWide = wide * 1.08f + radius * BundleRadii;
            // Looked for again only for a coil hung differently (its top, width or length changed).
            if (t.SwingClearKnown && (t.SwingClearPivot - t.SwingPivotLocal).sqrMagnitude < 1e-6f
                && Mathf.Abs(t.SwingClearWide - t.SwingWide) < 1e-3f && Mathf.Abs(t.SwingClearTall - tall) < 1e-3f)
                return;
            t.SwingClearPivot = t.SwingPivotLocal;
            t.SwingClearTall = tall;
            t.SwingClearWide = t.SwingWide;
            t.SwingClear = SwingClear(t, hook, up, side, back.sqrMagnitude > 1e-6f ? -back.normalized : Vector3.zero, tall,
                out t.SwingClearKnown);
            t.SwingClearAt = Time.unscaledTime + 3f;
        }

        /// <summary>
        /// How far (degrees, up to MostHang) a hung coil from hook, tall tall, can swing before its lower half meets the
        /// boat (its walk copy): looked along side both ways and out along outward from a little below its middle, the
        /// coil's half width less. None while the boat's colliders are not there to look at (known false: looked for again,
        /// DrawSwing), so it does not swing into what it could not see.
        /// </summary>
        private static float SwingClear(Tail t, Vector3 hook, Vector3 up, Vector3 side, Vector3 outward, float tall, out bool known)
        {
            Transform visual, walk;
            // The boat's colliders are there to look at when the deck under the winch can be found now; a coil hanging
            // over the side, with no deck under it, is looked beside all the same.
            Vector3 belayDeck;
            known = DeckSpace(t, out visual, out walk) && TryDeck(t, t.Rope.transform.position, 0.1f, 4f, out belayDeck, true);
            if (!known) return 0f;
            float arm = tall * 0.7f;
            Vector3 from = hook - up * arm;
            float wide = t.SwingWide;
            float reach = wide + arm * Mathf.Sin(MostHang * Mathf.Deg2Rad);
            float most = MostHang;
            for (int k = 0; k < 3; k++)
            {
                Vector3 dir = k == 0 ? side : k == 1 ? -side : outward;
                if (dir.sqrMagnitude < 1e-6f) continue;
                Vector3 hit;
                float d = CastOnBoat(visual, walk, from, dir.normalized, reach, out hit);
                if (d == float.MaxValue) continue;
                float free = d - wide;
                most = Mathf.Min(most, free <= 0f ? 0f : Mathf.Asin(Mathf.Clamp01(free / arm)) * Mathf.Rad2Deg);
            }
            return most;
        }

        /// <summary>
        /// Rope round the drum's edge from fromDeg to toDeg (0 at the top, positive toward dir), in steps of 15 degrees
        /// or less, both ends included.
        /// </summary>
        private static void AppendRim(List<Vector3> pts, Vector3 center, Vector3 rimUp, Vector3 dir, float rim, float fromDeg, float toDeg,
            Vector3 offset)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(toDeg - fromDeg) / 15f));
            for (int i = 0; i <= steps; i++)
            {
                float a = Mathf.Lerp(fromDeg, toDeg, (float)i / steps) * Mathf.Deg2Rad;
                pts.Add(center + offset + dir * (rim * Mathf.Sin(a)) + rimUp * (rim * Mathf.Cos(a)));
            }
        }

        /// <summary>Where on the drum's edge (degrees from its top) the rope leaves it for the coil's top below.</summary>
        private static float LegAngle(Tail t)
        {
            float rim = Mathf.Max(1e-3f, t.RimRadius);
            // Where a line from the hank's top just touches the rope round the drum.
            float drop = t.HookDrop > rim ? t.HookDrop : rim + BightDrop;
            return 180f - Mathf.Acos(Mathf.Clamp01(rim / drop)) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Where loop i of a coil lies in its bundle, across the coil (x) and along it (y): packed just over a rope's width
        /// apart round its middle, as a sunflower's seeds are, the first loops nearest the middle, so a coil gets fatter as
        /// it grows and its loops do not run together, out to BundleRadii, past which they go round its edge.
        /// </summary>
        private static Vector2 BundleSpot(float radius, int seed, int i)
        {
            // Out to BundleRadii (about 31 loops), the room the hank is given (SwingWide, FlatWay); further loops go round
            // its edge.
            float rho = Mathf.Min(BundleReach(radius, i), radius * BundleRadii);
            float phi = i * 2.39996f + (seed % 17) * 0.37f;
            return new Vector2(Mathf.Cos(phi), Mathf.Sin(phi)) * rho;
        }

        /// <summary>How far from a bundle's middle its loop i lies (BundleSpot), before the most it is given.</summary>
        private static float BundleReach(float radius, float i)
        {
            return radius * LoopSpacing * Mathf.Sqrt(i + 0.5f);
        }

        /// <summary>The rope in one loop of the given size as AppendLoops lays it (its small differences aside).</summary>
        private static float LoopLength(float halfWidth, float height)
        {
            float a = halfWidth / TeardropWidest;
            float total = 0f;
            Vector3 prev = Vector3.zero;
            for (int i = 1; i <= LoopSegments; i++)
            {
                float ang = i * (2f * Mathf.PI / LoopSegments);
                float x = a * Mathf.Sin(ang) * Mathf.Sin(ang * 0.5f);
                float y = height * (1f - Mathf.Cos(ang)) * 0.5f;
                var p = new Vector3(x, -y, 0f);
                total += Vector3.Distance(prev, p);
                prev = p;
            }
            return total;
        }

        /// <summary>
        /// Loops hanging from top in the plane of side and up until meters of rope are used, the rope's end where it runs
        /// out. Each is a teardrop: gathered at the top, halfWidth to either side two thirds of the way down, height tall.
        /// They lie together in a hank, each in its place across and along it (BundleSpot, less at the top, where they are
        /// gathered), each a little different in width (with its height made up so its rope is the same), turn and lean,
        /// as a coil laid by hand. Leaning by tilt about the top, and with a deck, rope that would go through it lies on
        /// it instead.
        /// </summary>
        private static void AppendLoops(List<Vector3> pts, Vector3 top, Vector3 side, Vector3 outward, Vector3 up, float meters,
            float halfWidth, float height, float radius, int seed, bool hasDeck, Vector3 deck, Quaternion tilt, bool against = false)
        {
            if (meters <= 0.01f) return;
            // Hung against something (a mast, a bulwark's face), the bundle stands off it by as far as its own loops
            // spread, so a small hank hangs close against it and none of a fat one's loops go into it.
            float stand = against
                ? Mathf.Min(BundleReach(radius, meters / Mathf.Max(0.05f, LoopLength(halfWidth, height))), radius * BundleRadii) : 0f;
            float a = halfWidth / TeardropWidest;
            float used = 0f;
            Vector3 prev = top;
            // Enough loops for the whole length, with room to spare.
            int most = Mathf.Max(200, Mathf.CeilToInt(meters / Mathf.Max(0.05f, LoopLength(halfWidth, height) * 0.8f)) + 2);
            for (int loop = 0; loop < most; loop++)
            {
                // Wider by this share, and shorter by about a quarter of it (for a loop this shape), keeps its length.
                float wider = 0.08f * Noise(seed, loop, 0);
                float wide = a * (1f + wider);
                float tall = height * (1f - 0.27f * wider);
                Vector3 s = Quaternion.AngleAxis(6f * Noise(seed, loop, 2), up) * side;
                Quaternion lean = Quaternion.AngleAxis(4f * Noise(seed, loop, 3), outward);
                Vector2 spot = BundleSpot(radius, seed, loop);
                Vector3 shift = side * spot.x + outward * (spot.y + stand);
                for (int i = 1; i <= LoopSegments; i++)
                {
                    float ang = i * (2f * Mathf.PI / LoopSegments);
                    float down = (1f - Mathf.Cos(ang)) * 0.5f;
                    Vector3 v = lean * (s * (wide * Mathf.Sin(ang) * Mathf.Sin(ang * 0.5f)) - up * (tall * down))
                        + shift * (0.35f + 0.65f * down);
                    Vector3 p = top + tilt * v;
                    if (hasDeck) p = OntoDeck(p, deck, up, outward, radius);
                    float d = Vector3.Distance(prev, p);
                    if (used + d >= meters)
                    {
                        pts.Add(Vector3.Lerp(prev, p, d > 0f ? (meters - used) / d : 0f));
                        return;
                    }
                    used += d;
                    pts.Add(p);
                    prev = p;
                }
            }
        }

        /// <summary>
        /// The way a coil dropped at start lies flat (AppendFlatCoil): square to the rope coming to it (forward), on the
        /// side away from the rope going on from it (onward), or either side when nothing goes on; with deck (StaysOnDeck)
        /// under all of it (its widest loops and its bundle) and back from its top for the rope leaving it, and, when
        /// nothing goes on from it, its knot's lead (FlatLead). slope is how the deck rises along it, across it and back
        /// from its top. False when there is no such way, and it heaps instead.
        /// </summary>
        private static bool FlatWay(Tail t, Vector3 start, Vector3 forward, Vector3 onward, Vector3 up, float radius, out Vector3 way,
            out Vector3 slope)
        {
            slope = Vector3.zero;
            forward = Vector3.ProjectOnPlane(forward, up);
            if (forward.sqrMagnitude < 1e-6f) forward = HeapWay(t, start, up, radius);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.ProjectOnPlane(Vector3.forward, up);
            forward.Normalize();
            way = forward;
            Vector3 right = Vector3.Cross(up, forward);
            if (Vector3.Dot(right, onward) > 0f) right = -right;
            float back = radius * (BundleRadii + 3f) + (onward == Vector3.zero ? FlatLead(radius) : 0f);
            for (int i = 0; i < (onward == Vector3.zero ? 2 : 1); i++)
            {
                Vector3 w = i == 0 ? right : -right;
                if (!FlatFits(t, start, w, back, up, radius, out slope)) continue;
                way = w;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a coil dropped at start has deck (StaysOnDeck) under all of it lying along w (level, unit): its
        /// widest loops and its bundle, and back behind its top for the rope leaving it. slope is how the deck rises
        /// along it, across it and back from its top.
        /// </summary>
        private static bool FlatFits(Tail t, Vector3 start, Vector3 w, float back, Vector3 up, float radius, out Vector3 slope)
        {
            slope = Vector3.zero;
            float spread = radius * BundleRadii;
            Vector3 across = Vector3.Cross(up, w) * (CoilHalfWidth * 1.08f + spread);
            Vector3 wide = start + w * (CoilHeight * 0.66f);
            float reach = CoilHeight * 1.08f + spread;
            Vector3 tipSide = Vector3.Cross(up, w) * spread;
            Vector3 end, left, rightSide, behind, tip;
            if (!StaysOnDeck(t, start, start + w * reach, radius, out end)
                || !StaysOnDeck(t, start, start + w * reach + tipSide, radius, out tip)
                || !StaysOnDeck(t, start, start + w * reach - tipSide, radius, out tip)
                || !StaysOnDeck(t, start, wide + across, radius, out left)
                || !StaysOnDeck(t, start, wide - across, radius, out rightSide)
                || !StaysOnDeck(t, start, start - w * back, radius, out behind))
                return false;
            slope = new Vector3(Vector3.Dot(end - start, up) / reach,
                Vector3.Dot(left - rightSide, up) / (2f * across.magnitude),
                Vector3.Dot(behind - start, up) / back);
            return true;
        }

        /// <summary>
        /// How far the deck under a dropped coil at start has risen at q: along way (slope.x), or back from its top
        /// (slope.z), and across it (slope.y) (FlatWay).
        /// </summary>
        private static float Rise(Vector3 q, Vector3 start, Vector3 way, Vector3 side, Vector3 slope)
        {
            float along = Vector3.Dot(q - start, way);
            return (along >= 0f ? slope.x * along : -slope.z * along) + slope.y * Vector3.Dot(q - start, side);
        }

        /// <summary>The rope a dropped coil at the rope's end lays out past it, so its knot (AddKnot) lies on the deck.</summary>
        private static float FlatLead(float radius)
        {
            return KnotLength(radius) + KnotEase + 0.1f;
        }

        /// <summary>
        /// A coil dropped on the deck at start: its loops lie flat as they were in the hand (AppendLoops), along way (level),
        /// each in its place in the bundle (BundleSpot) and over and under the others. Up to meters of it, then the rope
        /// leaves it up over its loops, back over its top and down to the deck just outside it, away from its loops (the
        /// side the rope goes on from, FlatWay), and lies lead further out along the deck. It follows the deck's slope
        /// under it and back from its top (slope, FlatWay). With tuck, its end is tucked into the loops instead, where the
        /// last of them ends (a coil coiled down at its winch's foot, FindAside).
        /// </summary>
        private static void AppendFlatCoil(List<Vector3> pts, Vector3 start, Vector3 way, Vector3 up, float meters, float radius,
            int seed, float lead, Vector3 slope, bool tuck = false)
        {
            if (meters <= 0.01f) return;
            way = Vector3.ProjectOnPlane(way, up);
            if (way.sqrMagnitude < 1e-6f) way = Vector3.ProjectOnPlane(Vector3.forward, up);
            way.Normalize();
            Vector3 side = Vector3.Cross(up, way);
            float a = CoilHalfWidth / TeardropWidest;
            float used = 0f;
            Vector3 prev = start;
            int most = Mathf.CeilToInt(meters / Mathf.Max(0.05f, LoopLength(CoilHalfWidth, CoilHeight) * 0.8f)) + 2;
            for (int loop = 0; loop < most; loop++)
            {
                float wider = 0.08f * Noise(seed, loop, 0);
                float wide = a * (1f + wider);
                float tall = CoilHeight * (1f - 0.27f * wider);
                // Lying square: each a little different in width and place, not turned, so FlatWay's room is theirs.
                Vector3 s = side;
                Vector3 f = way;
                Vector2 spot = BundleSpot(radius, seed, loop);
                Vector3 shift = side * spot.x + way * spot.y;
                for (int i = 1; i <= LoopSegments; i++)
                {
                    float ang = i * (2f * Mathf.PI / LoopSegments);
                    // Over and under: each loop rises a rope's width over the one before, and every other comes back down.
                    float rise = radius * 2.1f * Mathf.PingPong(loop + (float)i / LoopSegments, 2f);
                    Vector3 p = start + shift + s * (wide * Mathf.Sin(ang) * Mathf.Sin(ang * 0.5f))
                        + f * (tall * (1f - Mathf.Cos(ang)) * 0.5f) + up * rise;
                    // On the deck as it rises under the coil.
                    p += up * Rise(p, start, way, side, slope);
                    float d = Vector3.Distance(prev, p);
                    if (used + d >= meters)
                    {
                        Vector3 last = Vector3.Lerp(prev, p, d > 0f ? (meters - used) / d : 0f);
                        pts.Add(last);
                        if (tuck) return;
                        // Up over the loops (they rise to 4.2 radii, a rope's width each), back over the coil's top and down
                        // to the deck just outside it, away from its loops, then lead more out along the deck; all on the
                        // deck's slope.
                        pts.Add(last + up * (radius * 6.4f - (Vector3.Dot(last - start, up) - Rise(last, start, way, side, slope))));
                        pts.Add(start + up * (radius * 6.4f));
                        // Past the back of the bundle (BundleRadii behind its top) before coming down.
                        Vector3 past = start - way * (radius * (BundleRadii + 1f)) + up * (radius * 6.4f);
                        pts.Add(past + up * Rise(past, start, way, side, slope));
                        Vector3 outside = start - way * (radius * (BundleRadii + 3f));
                        pts.Add(outside + up * Rise(outside, start, way, side, slope));
                        if (lead > 0f)
                        {
                            Vector3 end = outside - way * lead;
                            pts.Add(end + up * Rise(end, start, way, side, slope));
                        }
                        return;
                    }
                    used += d;
                    pts.Add(p);
                    prev = p;
                }
            }
        }

        /// <summary>
        /// A point of a hung coil below the deck lies on it instead, pushed out along outward the further it was below,
        /// as the bottom of a coil too long for its winch slumps onto the deck.
        /// </summary>
        private static Vector3 OntoDeck(Vector3 p, Vector3 deck, Vector3 up, Vector3 outward, float radius)
        {
            float under = radius - Vector3.Dot(p - deck, up);
            return under > 0f ? p + up * under + outward * (under * 0.6f) : p;
        }

        /// <summary>A steady pseudo-random number from -1 to 1 for seed, i and salt.</summary>
        private static float Noise(int seed, int i, int salt)
        {
            float v = Mathf.Sin(seed * 0.0173f + i * 12.9898f + salt * 78.233f) * 43758.547f;
            return (v - Mathf.Floor(v)) * 2f - 1f;
        }

        /// <summary>
        /// A loose heap on the deck from start: rope laid round and round, stacking a few layers, then spreading. It leaves
        /// start along forward, so rope going on from start the other way (a heap drawn top first, its rope going on from
        /// its foot) runs on without folding back. It goes round on whichever side of forward has deck and nothing of the
        /// boat in the way (the first side tried with t), and each point lies on the deck under it (within a step). A
        /// rope's end (loose) of LooseMeters or less lies out loose instead; up to twice that, the heap starts from a
        /// loose lead that shortens as it grows, so a heap being hauled into changes shape smoothly.
        /// </summary>
        private static void AppendHeap(List<Vector3> pts, Tail t, Vector3 start, Vector3 forward, Vector3 up, float meters, float radius,
            int seed, bool loose)
        {
            if (meters <= 0.01f) return;
            forward = Vector3.ProjectOnPlane(forward, up);
            // Straight down into it: the first of the boat's own ways (away from what the winch is mounted on, back
            // toward it, along the boat either way) with deck to lie on, so it turns with the boat and stays aboard.
            if (forward.sqrMagnitude < 1e-6f && t != null) forward = HeapWay(t, start, up, radius);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.ProjectOnPlane(Vector3.forward, up);
            forward.Normalize();
            if (loose)
            {
                float lead = meters <= LooseMeters ? meters : Mathf.Max(0f, 2f * LooseMeters - meters);
                if (lead > 0.01f)
                {
                    // Any it could not lay out heaps up where it stopped.
                    meters -= AppendLoose(pts, t, ref start, ref forward, up, lead, radius, seed);
                    if (meters <= 0.01f) return;
                }
            }
            Vector3 right = Vector3.Cross(up, forward);
            if (t != null && HeapBlocked(t, start, forward, right, radius) && !HeapBlocked(t, start, forward, -right, radius)) right = -right;
            Vector3 center = start + right * HeapRadius;
            // The deck under it followed only where it is not flat there (a few looks round its first turn), and then
            // every HeapDeckStride points, the heap easing to the height last found.
            bool follow = t != null && !HeapFlat(t, start, center, forward, right, up, radius);
            float lift = 0f, liftTo = 0f;
            int counted = 0;
            float wobble = 2f + (seed % 7) * 0.15f;
            float rise = radius * 1.6f;
            float used = 0f, phi = 0f;
            Vector3 prev = start;
            int guard = 0;
            while (used < meters && guard++ < 20000)
            {
                float r = HeapRadiusAt(phi / (2f * Mathf.PI), radius) + 0.03f * Mathf.Sin(wobble * phi);
                phi += Mathf.Min(0.35f, Step / r);
                float layer = phi / (2f * Mathf.PI);
                r = HeapRadiusAt(layer, radius) + 0.03f * Mathf.Sin(wobble * phi);
                // Up a layer a turn to HeapLayers, down to the deck over the next turn, then flat round the outside.
                float height = layer <= HeapLayers ? layer : HeapLayers * Mathf.Max(0f, 1f - (layer - HeapLayers));
                Vector3 p = center + (-right * Mathf.Cos(phi) + forward * Mathf.Sin(phi)) * r;
                // On the deck under it: a raised strip by a rail, a step, a deck not quite level.
                if (follow && counted++ % HeapDeckStride == 0)
                {
                    Vector3 deck;
                    if (TryDeck(t, p - up * radius, StepHeight, StepHeight, out deck, true))
                        liftTo = Vector3.Dot(deck + up * radius - p, up);
                }
                // Up and down over a couple of points: rope laid over a raised strip does not bend sharply at it.
                lift = Mathf.MoveTowards(lift, liftTo, Step * 0.5f);
                p += up * (lift + rise * height);
                float d = Vector3.Distance(prev, p);
                if (used + d >= meters)
                {
                    pts.Add(Vector3.Lerp(prev, p, d > 0f ? (meters - used) / d : 0f));
                    return;
                }
                used += d;
                pts.Add(p);
                prev = p;
            }
        }

        // A heap on deck that is not flat finds the deck under every this many of its points (AppendHeap).
        private const int HeapDeckStride = 4;

        /// <summary>
        /// Whether the deck under a heap from start round center is flat at start's height (within a centimeter) at its
        /// center and four points round its first turn, or cannot be looked at (no boat to look on).
        /// </summary>
        private static bool HeapFlat(Tail t, Vector3 start, Vector3 center, Vector3 forward, Vector3 right, Vector3 up, float radius)
        {
            Vector3 deckLevel = start - up * radius;
            float wide = HeapRadius + 0.08f;
            for (int i = 0; i < 5; i++)
            {
                Vector3 at = i == 0 ? center : center + (i == 1 ? right : i == 2 ? -right : i == 3 ? forward : -forward) * wide;
                at += up * Vector3.Dot(deckLevel - at, up);
                Vector3 deck;
                if (!TryDeck(t, at, StepHeight, StepHeight, out deck, true)) continue;
                if (Mathf.Abs(Vector3.Dot(deck - deckLevel, up)) > 0.01f) return false;
            }
            return true;
        }

        /// <summary>
        /// Whether a heap from start going round on side's side of forward would lie off the deck or into the boat (a mast,
        /// a bulwark, a deckhouse): across from start to the far side of its first turn, and out to either side of that
        /// turn, each as rope lying on the deck reaches (StaysOnDeck).
        /// </summary>
        private static bool HeapBlocked(Tail t, Vector3 start, Vector3 forward, Vector3 side, float radius)
        {
            float wide = HeapRadius + 0.08f;
            Vector3 center = start + side * HeapRadius;
            Vector3 found;
            return !StaysOnDeck(t, start, center + side * wide, radius, out found)
                || !StaysOnDeck(t, start, center + forward * wide, radius, out found)
                || !StaysOnDeck(t, start, center - forward * wide, radius, out found);
        }

        /// <summary>
        /// A way for a heap at start to lie with nothing to go by: away from what t's winch is mounted on, back toward
        /// it, then along the boat either way; the first with deck to lie on for a heap's width (StaysOnDeck), or the
        /// first of them when none has. Zero when none is level (an upright axle and no boat).
        /// </summary>
        private static Vector3 HeapWay(Tail t, Vector3 start, Vector3 up, float radius)
        {
            Vector3 first = Vector3.zero;
            for (int i = 0; i < 4; i++)
            {
                Vector3 way = i < 2 ? t.Frame.TransformDirection(t.OutLocal) : t.Frame.forward;
                if (i % 2 == 1) way = -way;
                way = Vector3.ProjectOnPlane(way, up);
                if (way.sqrMagnitude < 1e-6f) continue;
                way.Normalize();
                if (first == Vector3.zero) first = way;
                Vector3 found;
                if (StaysOnDeck(t, start, start + way * (HeapRadius * 1.5f), radius, out found)) return way;
            }
            return first;
        }

        /// <summary>
        /// Rope lying out loose on the deck from at along forward, bending back and forth, up to meters of it; at and
        /// forward are left where it ends and the way it runs there. With t given, it is checked against t's boat every
        /// DeckStep along it, at the same places whatever its length, so a longer end only adds to a shorter one's shape:
        /// it keeps to the deck's height, and where the deck ends or something stands in the way it folds back on itself
        /// from where it was last on the deck. Blocked after two folds, or in its last stretch short of a DeckStep, it
        /// stops where it was last on the deck, and the rest heaps there. Returns the rope laid.
        /// </summary>
        private static float AppendLoose(List<Vector3> pts, Tail t, ref Vector3 at, ref Vector3 forward, Vector3 up, float meters,
            float radius, int seed)
        {
            Vector3 right = Vector3.Cross(up, forward);
            float phase = (seed % 13) * 0.48f;
            float bias = Mathf.Sin(phase);
            int every = Mathf.Max(1, Mathf.RoundToInt(DeckStep / Step));
            Vector3 dir = forward;
            float used = 0f, folded = 0f;
            int folds = 0, steps = 0;
            // Where it was last known to be on the deck: the rope and steps laid to there and the way it ran.
            Vector3 known = at, knownDir = dir;
            float knownUsed = 0f;
            int knownCount = pts.Count, knownSteps = 0;
            while (used < meters - 1e-4f)
            {
                float d = Mathf.Min(Step, meters - used);
                used += d;
                steps++;
                // Starts the way the rope comes in, and bends from there.
                float natural = LooseBend * (Mathf.Sin(used * (2f * Mathf.PI / LooseWave) + phase) - bias);
                float bend = natural + folded;
                dir = forward * Mathf.Cos(bend) + right * Mathf.Sin(bend);
                at += dir * d;
                pts.Add(at);
                bool stretch = steps - knownSteps >= every;
                if (t == null || (!stretch && used < meters - 1e-4f)) continue;
                Vector3 found;
                if (StaysOnDeck(t, known, at, radius, out found))
                {
                    // Eased onto the deck's height over the stretch since the last check.
                    Vector3 lift = up * Vector3.Dot(found - at, up);
                    int laid = pts.Count - knownCount;
                    for (int i = 0; i < laid; i++) pts[knownCount + i] += lift * ((i + 1f) / laid);
                    at += lift;
                    known = at;
                    knownDir = dir;
                    knownUsed = used;
                    knownCount = pts.Count;
                    knownSteps = steps;
                    continue;
                }
                pts.RemoveRange(knownCount, pts.Count - knownCount);
                at = known;
                dir = knownDir;
                used = knownUsed;
                steps = knownSteps;
                if (!stretch || folds == 2) break;
                folds++;
                folded += Mathf.PI * 0.8f * (natural >= 0f ? 1f : -1f);
            }
            forward = dir;
            return used;
        }

        /// <summary>
        /// Whether rope lying on the deck at a goes on to b: nothing of t's boat (its walk copy) in the way above a step's
        /// height (StepHeight), and deck under b within a step of a's height (found: b on it, raised by the rope's
        /// radius). Without the walk copy to look at, it does, with b as it is.
        /// </summary>
        private static bool StaysOnDeck(Tail t, Vector3 a, Vector3 b, float radius, out Vector3 found)
        {
            found = b;
            Transform visual, walk;
            if (!DeckSpace(t, out visual, out walk)) return true;
            Vector3 up = t.Frame.up;
            Vector3 step = b - a;
            float length = step.magnitude;
            Vector3 hit;
            if (length > 1e-4f && CastOnBoat(visual, walk, a + up * StepHeight, step / length, length + radius, out hit) < float.MaxValue)
                return false;
            if (CastOnBoat(visual, walk, b + up * StepHeight, -up, StepHeight * 2f + radius, out hit) == float.MaxValue) return false;
            found = hit + up * radius;
            return true;
        }

        private static float HeapRadiusAt(float layer, float radius)
        {
            const float spread = HeapRadius + 0.1f;
            if (layer <= HeapLayers) return HeapRadius + 0.08f * Mathf.PingPong(layer * 0.37f, 1f);
            // Out to the spread over the turn that steps down to the deck, so the radius has no jump.
            if (layer <= HeapLayers + 1f)
                return Mathf.Lerp(HeapRadius + 0.08f * Mathf.PingPong(HeapLayers * 0.37f, 1f), spread, layer - HeapLayers);
            // Past the stack, each turn lies a rope's width further out than the last.
            return spread + radius * 2.2f * (layer - HeapLayers - 1f);
        }

        /// <summary>
        /// Turns _pts (world, from the belay) into the mesh, in the boat's space, with knot at its end (AddKnot). The
        /// texture runs by UPerMeter a meter in sign's direction to 0 at the end, so rope lying still keeps it as rope
        /// before it comes and goes; Draw adds the texture's place (TexPhase).
        /// </summary>
        private static void Commit(Tail t, float radius, float sign, EndKnot knot, float lifted = 1f, bool hung = false,
            int sides = RopeTube.DeckSides)
        {
            int unknotted = _pts.Count;
            int body = _pts.Count;
            _knotTook = 0f;
            if (knot != EndKnot.None) body = AddKnot(_pts, t.Frame.up, radius, knot, lifted);
            float knotTook = _knotTook;
            // Led to a lamp hook: everything built starts at the hook; the run from the winch to it goes in front.
            int lead = LeadPrefix(t);
            if (lead > 0)
            {
                _pts.InsertRange(0, _leadPts);
                body += lead;
                unknotted += lead;
            }
            _map.Clear();
            t.BuiltSign = sign;
            t.BuiltUPerMeter = t.UPerMeter;
            _local.Clear();
            _us.Clear();
            // A hung coil hanging free: its swinging piece's ends (HungPoints) are kept, and where they are in _local.
            bool split = hung && t.Hung && t.SwingFree && Swings() && t.SwingFrom >= 0 && t.SwingTo > t.SwingFrom
                && t.SwingTo + lead < _pts.Count;
            int from = split ? t.SwingFrom + lead : -1, to = split ? t.SwingTo + lead : -1;
            int localFrom = -1, localTo = -1;
            float s = 0f;
            Vector3 prev = _pts[0];
            for (int i = 0; i < _pts.Count; i++)
            {
                Vector3 p = _pts[i];
                if (i > 0)
                {
                    float d = Vector3.Distance(prev, p);
                    if (d < 0.002f && i < _pts.Count - 1)
                    {
                        if (i != from && i != to)
                        {
                            _map.Add(_local.Count - 1);
                            continue;
                        }
                        // An end of the swinging piece is kept, in place of a point just before it (not the other end), so
                        // no two lie a hair apart.
                        int before = _local.Count - 1;
                        if (before > 0 && before != localFrom)
                        {
                            _local.RemoveAt(before);
                            _us.RemoveAt(before);
                        }
                    }
                    s += d;
                }
                if (i == from) localFrom = _local.Count;
                if (i == to) localTo = _local.Count;
                _map.Add(_local.Count);
                _local.Add(t.Frame.InverseTransformPoint(p));
                _us.Add(sign * s * t.UPerMeter);
                prev = p;
            }
            // Measured from the end.
            float endU = sign * s * t.UPerMeter;
            for (int i = 0; i < _us.Count; i++) _us[i] -= endU;
            t.BuiltBelayU = _us.Count > 0 ? _us[0] : 0f;
            t.DrawnLead = lead > 0 && lead < _map.Count ? _map[lead] : 0;
            // The rope before its knot, for a fall from here (StartFall).
            t.DrawnBody = body > 0 && body <= _map.Count ? Mathf.Clamp(_map[body - 1] + 1, 0, _local.Count) : _local.Count;
            t.DrawnKnot = knotTook;
            float scale = Mathf.Max(1e-3f, t.Frame.lossyScale.x);
            float r = radius / scale;
            Color color = t.Line.startColor;
            if (split && localFrom >= 0 && localTo > localFrom)
            {
                try
                {
                    if (EnsureSwing(t))
                    {
                        // Swinging: the hank, about its top; and still, from the belay to the hank's top (and anything after
                        // the swinging piece), their rings meeting the hank's.
                        Vector3 ring = RopeTube.Carry(_local, 0, localFrom, Vector3.zero);
                        RopeTube.Begin();
                        RopeTube.Strip(_local, _us, localFrom, localTo, r, color, t.SwingPivotLocal, ref ring);
                        RopeTube.End(t.SwingMesh);
                        RopeTube.Begin();
                        RopeTube.Strip(_local, _us, 0, localFrom, r, color, Vector3.zero);
                        RopeTube.Strip(_local, _us, localTo, _local.Count - 1, r, color, Vector3.zero, ref ring);
                        RopeTube.End(t.Mesh);
                        // Drawn again (a new size, or its top moved): it swings on from where it was.
                        if (t.SwingBuilt)
                        {
                            Swing.Space space = Swing.Space.Of(t.Frame);
                            t.Pendulum.Rehang(space.ToSim(t.Frame.TransformPoint(t.SwingBuiltPivot)), t.SwingBuiltLength,
                                space.ToSim(t.Frame.TransformPoint(t.SwingPivotLocal)), t.SwingLength);
                        }
                        t.SwingBuiltPivot = t.SwingPivotLocal;
                        t.SwingBuiltLength = t.SwingLength;
                        t.SwingGo.transform.localPosition = t.SwingPivotLocal;
                        t.SwingBuilt = true;
                        KeepDrawn(t, localFrom, localTo);
                        return;
                    }
                }
                catch (Exception e)
                {
                    // Drawn in one piece, as without swinging.
                    t.Pendulum.Forget();
                    SwingFailed("drawing a coil in two", e);
                }
            }
            RopeTube.Build(t.Mesh, _local, _us, r, color, sides);
            StopSwing(t);
            KeepDrawn(t, -1, -1);
        }

        /// <summary>The rope as just drawn (_local), kept for aiming at it (AimedRope), from to to of it swinging.</summary>
        private static void KeepDrawn(Tail t, int from, int to)
        {
            t.Drawn.Clear();
            t.Drawn.AddRange(_local);
            t.DrawnSwingFrom = from;
            t.DrawnSwingTo = to;
        }

        // A rope is taken hold of or coiled where it is within AimReach of the view (meters: as far as the game's own
        // pointer reaches) and the line of sight passes within AimSlop of it, past its radius.
        private const float AimReach = 1.8f;
        private const float AimSlop = 0.05f;
        // Rope lying low is reached up to LowReach further (meters): none of it LowFrom below the eye, all of it from
        // LowTo below. Standing, the eye is 1.65 m over the deck, and AimReach from there is the deck within 0.7 m of
        // the feet; with this it is the deck within 1.4 m of them (a rope at chest height is reached from 1.75 m).
        // Crouched, nothing is that far below the eye.
        private const float LowReach = 0.35f;
        private const float LowFrom = 0.9f;
        private const float LowTo = 1.5f;
        // Rope within this of where it leaves its winch (meters) is not taken hold of: that is the winch.
        private const float AtWinch = 0.25f;
        // A rope is taken hold of where it reaches the hand, or nearly: the hand is a little in front of the eyes and
        // above the deck (meters); taken just past its end, the hand holds the end.
        internal const float HoldGive = 0.3f;
        // The layers the game's pointer looks along (GoPointer.DoRaycast): what it would hit first hides a rope behind it.
        private const int PointerLayers = -67713029;

        /// <summary>
        /// Whether ropes are taken hold of where their tails are drawn (AimedRope): tails up, the winch patches in (which
        /// drive a held rope), and the pointer's parts this needs found, so a game update that renamed them falls back to
        /// clicking the winch, or to the stock winches.
        /// </summary>
        /// <summary>
        /// Whether a rope in front of a winch can be outlined as the one a click takes (the winch's own outline can be
        /// hidden); without it, a click on a winch works the winch (WinchPatches.OnActivatePrefix).
        /// </summary>
        internal static bool TakesInFrontOfWinch()
        {
            Bind();
            return _lookedAt != null;
        }

        internal static bool HoldsFromRope()
        {
            Bind();
            return !_stoodDown && Plugin.Enabled.Value && Plugin.RopeTails.Value && !Faults.StoodDown && WinchPatches.Installed
                && _pointedAt != null && _stickyAt != null;
        }

        /// <summary>
        /// Whether this winch's rope has a tail drawn now to take hold of (HoldsFromRope). With none (not built yet, a rope
        /// with no rope effect, material or attachment, a modded boat), a click on the winch takes hold of its rope
        /// instead, so a rope with no tail can still be hauled by hand.
        /// </summary>
        internal static bool Drawn(GPButtonRopeWinch winch)
        {
            if (!HoldsFromRope() || !Showing() || winch == null) return false;
            Tail t;
            return _tails.TryGetValue(winch, out t) && Intact(t) && t.Renderer != null && t.Renderer.enabled && t.Drawn.Count >= 2;
        }

        /// <summary>
        /// How far along the pointer's line of sight it meets a button's colliders (a winch, an item); far when it does not.
        /// </summary>
        internal static float HitOn(Component button, GoPointer pointer)
        {
            Transform view = pointer.transform;
            Ray ray = new Ray(view.position, view.forward);
            float best = float.MaxValue;
            // Read fresh each time (a shipyard can change them), into a kept list (Highlight asks every frame).
            button.GetComponentsInChildren(false, _hitColliders);
            foreach (Collider c in _hitColliders)
            {
                RaycastHit hit;
                if (c != null && c.enabled && c.Raycast(ray, out hit, 3f) && hit.distance < best) best = hit.distance;
            }
            return best;
        }

        /// <summary>
        /// A press of the main button on a rope not in front of a winch (a click on a winch is the winch's,
        /// WinchPatches.OnActivatePrefix) takes hold of it where it lies, when the press is free (FreePress). In front of
        /// something else the pointer is on, only when clearly nearer than that, and then the press is kept from it.
        /// </summary>
        private static void TakeFromDeck()
        {
            GPButtonRopeWinch taking = null;
            try
            {
                GoPointerButton on;
                if (!FreePress(out on)) return;
                float at, ropeTo;
                GPButtonRopeWinch w = AimedRope(_mouse, false, out at, out ropeTo);
                if (w != null && on != null && at > HitOn(on, _mouse) - 0.03f) w = null;
                if (w == null || !Grip.CanTakeHold(w, _mouse)) return;
                taking = w;
                Grip.BeginFromRope(w, _mouse, ropeTo);
                // Taken: the press is kept from what is behind the rope.
                if (on != null && Grip.Holds(w)) Grip.SuppressPress(_mouse);
            }
            catch (Exception e)
            {
                // That winch's while it was being taken hold of: it keeps its stock controls. The tails stay up either way.
                if (taking != null) Faults.Report("taking hold of a rope on the deck", e, taking);
                else Faults.LogOnce("looking for a rope on the deck to take hold of", e);
            }
        }

        /// <summary>
        /// The rope a left click would take hold of now (as TakeFromDeck and WinchPatches.OnActivatePrefix find it),
        /// outlined as the game outlines a winch looked at (cakeslice.Outline); a winch the pointer is on behind it is not.
        /// Nothing while a rope is held or coiled, or with something in hand. A fault stops the outlining for the session.
        /// </summary>
        private static void Highlight()
        {
            if (_litDown) return;
            try
            {
                Tail aim = null;
                if (_coiling == null && !Grip.Active && _mouse != null && _pointedAt != null && HoldsFromRope() && !Grip.IsBlocked()
                    && !BoatCamera.on && !GameState.wasInSettingsMenu && !PointerBusy() && _mouse.GetHeldItem() == null)
                {
                    GoPointerButton on = _pointedAt(_mouse);
                    // In front of a winch only when its own outline can be hidden (_lookedAt), so the two are never both lit.
                    if (on == null || (on is GPButtonRopeWinch ? _lookedAt != null : WinchPatches.PressGuarded))
                    {
                        // Looked for every third frame, the rope found kept between, as long as the pointer is on the
                        // same thing (a click looks for itself, TakeFromDeck and WinchPatches.OnActivatePrefix).
                        // Again at once when the view has turned or moved a little since.
                        Transform view = _mouse.transform;
                        bool moved = Vector3.Angle(view.forward, _aimDir) > 0.5f || (view.position - _aimPos).sqrMagnitude > 0.0004f;
                        int since = Time.frameCount - _aimFrame;
                        if ((moved && since >= 2) || since >= 3 || !ReferenceEquals(on, _aimOn))
                        {
                            _aimFrame = Time.frameCount;
                            _aimOn = on;
                            _aimDir = view.forward;
                            _aimPos = view.position;
                            float at, ropeTo;
                            GPButtonRopeWinch w = AimedRope(_mouse, false, out at, out ropeTo, true);
                            if (w != null && on != null && at > HitOn(on, _mouse) - 0.03f) w = null;
                            _aimTail = null;
                            if (w != null) _tails.TryGetValue(w, out _aimTail);
                        }
                        aim = _aimTail != null && Intact(_aimTail) && !Grip.Holds(_aimTail.Winch) ? _aimTail : null;
                        // A winch behind the rope is not outlined as looked at (its look is all it uses that for); anything
                        // else keeps its own. The rope's own winch is looked at through it (Readout), not outlined.
                        if (aim != null && on is GPButtonRopeWinch && _lookedAt != null
                            && !(ReadsOut() && ReferenceEquals(on, aim.Winch)))
                            _lookedAt(on) = false;
                    }
                }
                if (!ReferenceEquals(aim, _lit)) Unlight();
                _lit = aim;
                if (aim != null) Light(aim, true);
                Readout(ReadsOut() ? aim : null);
            }
            catch (Exception e)
            {
                _litDown = true;
                Unlight();
                try
                {
                    Readout(null);
                }
                catch
                {
                }
                Faults.LogOnce("outlining the rope in view", e);
            }
        }

        /// <summary>Whether the winch of the rope in view can be shown as looked at (Readout): both patches it needs are in.</summary>
        private static bool ReadsOut()
        {
            return _lookedAt != null && WinchPatches.LooksThroughRope;
        }

        /// <summary>
        /// The winch of the rope outlined (t's, or none) looked at this frame, as the game's pointer looks at what it is on
        /// (GoPointerButton.Look), so what other mods show for a looked-at winch shows while its rope is looked at. One no
        /// longer looked at through its rope is not looked at, unless the pointer is on it.
        /// </summary>
        private static void Readout(Tail t)
        {
            GPButtonRopeWinch w = t != null ? t.Winch : null;
            if (!ReferenceEquals(w, _readout))
            {
                GPButtonRopeWinch old = _readout;
                _readout = null;
                _readoutTail = null;
                if (old != null && _lookedAt != null && (_mouse == null || _pointedAt == null || !ReferenceEquals(_pointedAt(_mouse), old)))
                    _lookedAt(old) = false;
            }
            if (w == null || _mouse == null) return;
            _readout = w;
            _readoutTail = t;
            _readoutFrame = Time.frameCount;
            w.Look(_mouse);
        }

        /// <summary>The winch of the rope pointer's view is on, shown as looked at this frame (Readout). False for none.</summary>
        internal static bool Readout(GoPointer pointer, out GPButtonRopeWinch winch)
        {
            winch = null;
            if (_readout == null || !ReferenceEquals(pointer, _mouse) || Time.frameCount != _readoutFrame) return false;
            winch = _readout;
            return true;
        }

        /// <summary>
        /// Whether a button looked at is kept from being outlined for it: the winch looked at through its rope (Readout),
        /// this frame or the last (the next Tick lets an older one go).
        /// </summary>
        internal static bool HidesOutline(GoPointerButton button)
        {
            return _readout != null && ReferenceEquals(button, _readout) && Time.frameCount - _readoutFrame <= 1;
        }

        private static void Unlight()
        {
            try
            {
                Light(_lit, false);
            }
            catch
            {
            }
            _lit = null;
        }

        private static void Light(Tail t, bool on)
        {
            if (t == null) return;
            t.Lit = Outline(t.Go, t.Lit, on && t.Renderer != null && t.Renderer.enabled);
            t.SwingLit = Outline(t.SwingGo, t.SwingLit, on && t.SwingBuilt && t.SwingRenderer != null && t.SwingRenderer.enabled);
        }

        /// <summary>
        /// The outline on go while it is wanted, made when it is and taken away when it is not. Only switched off, the
        /// game would switch it on again with every other outline when the player wakes (OutlineEffect.OnEnable).
        /// </summary>
        private static cakeslice.Outline Outline(GameObject go, cakeslice.Outline outline, bool on)
        {
            if (!on || go == null)
            {
                if (outline != null) Object.Destroy(outline);
                return null;
            }
            if (outline == null) outline = go.AddComponent<cakeslice.Outline>();
            // As a button looked at (GoPointerButton.UpdateColor).
            outline.color = 1;
            if (!outline.enabled) outline.enabled = true;
            return outline;
        }

        /// <summary>
        /// Whether a press of the main button with the mouse pointer is free for taking hold of a rope: tails up, the
        /// pointer not on a winch, and on nothing else unless the press can be kept from it (WinchPatches.PressGuarded),
        /// nothing sticky clicked (that press lets go of it), not from the boat camera, not the click that closed a menu,
        /// and empty hands, since with something in hand a press there sets it down. on is what the pointer is on.
        /// </summary>
        private static bool FreePress(out GoPointerButton on)
        {
            on = null;
            if (_mouse == null || _pointedAt == null || _stickyAt == null || !HoldsFromRope() || Grip.IsBlocked()) return false;
            on = _pointedAt(_mouse);
            if (on is GPButtonRopeWinch || (on != null && !WinchPatches.PressGuarded)) return false;
            if (_stickyAt(_mouse) != null || BoatCamera.on) return false;
            // A click that closed a menu is not one in the world (as GoPointer has it).
            if (GameState.wasInSettingsMenu) return false;
            return _mouse.GetHeldItem() == null;
        }

        /// <summary>
        /// The winch whose rope the view is on: a tail drawn (hung, lying on deck, its heap; not one held or being coiled)
        /// that can be taken hold of (Grip.CanTakeHold), or with forCoiling coiled (not hung, its winch not worked or on
        /// its stock controls after a fault), that the pointer's line of sight passes within AimSlop and its radius of, within
        /// AimReach, the nearest along it, with nothing the game's pointer would hit in front of it (a rail, the winch
        /// itself). Null for none; distance is how far along the line of sight it is.
        /// </summary>
        internal static GPButtonRopeWinch AimedRope(GoPointer pointer, bool forCoiling, out float distance)
        {
            float ropeTo;
            return AimedRope(pointer, forCoiling, out distance, out ropeTo);
        }

        /// <summary>
        /// AimedRope, and ropeTo: how much rope runs from its winch to where it is aimed at, along the deck as it lies, a
        /// heap or a dropped coil on the way counting in full (it stays lying there, KeepLay); 0 for a hung coil, which is
        /// taken where its rope comes onto the deck. Grip takes up what of it lies loose before it hauls.
        /// </summary>
        internal static GPButtonRopeWinch AimedRope(GoPointer pointer, bool forCoiling, out float distance, out float ropeTo,
            bool lookOnly = false)
        {
            distance = float.MaxValue;
            ropeTo = 0f;
            if (_stoodDown || pointer == null) return null;
            try
            {
                Transform view = pointer.transform;
                Ray ray = new Ray(view.position, view.forward);
                float best = AimReach + LowReach;
                float bestRope = 0f, bestAlong = 0f;
                Tail found = null;
                foreach (var t in _tails.Values)
                {
                    if (!Intact(t) || t.Go == null || t.Renderer == null || !t.Renderer.enabled || t.Drawn.Count < 2) continue;
                    if (Grip.Holds(t.Winch) || ReferenceEquals(t, _coiling)) continue;
                    // Only a rope that can be taken hold of, or coiled (reaching the hand), so one that cannot does not hide
                    // one that can.
                    Vector3 belay = BelayOf(t);
                    float toHand = Vector3.Distance(belay, HandPosition());
                    if (forCoiling
                        ? t.Hung || Worked(t) || Faults.IsStock(t.Winch) || toHand > Meters(t)
                        : !Grip.CanTakeHold(t.Winch, pointer) || !Drawn(t.Winch) || toHand > Meters(t) + HoldGive)
                        continue;
                    // Led to a lamp hook: its run there is not taken hold of, and the rope past the hook is measured from it.
                    int skip = Led(t) ? Mathf.Clamp(t.DrawnLead, 0, t.Drawn.Count - 1) : 0;
                    float slop = Radius(t) + AimSlop;
                    if (!InView(t, ray, slop, best)) continue;
                    // Where the boat is now: the tail's own object is moved to it only as it is drawn, after this.
                    Transform go = t.Frame;
                    Quaternion turn = t.DrawnSwingFrom >= 0 && t.SwingGo != null ? t.SwingGo.transform.localRotation : Quaternion.identity;
                    Vector3 prev = DrawnPoint(t, go, skip, turn);
                    float walked = 0f;
                    for (int i = skip + 1; i < t.Drawn.Count; i++)
                    {
                        Vector3 p = DrawnPoint(t, go, i, turn);
                        float along, at;
                        float piece = Vector3.Distance(prev, p);
                        if (RayToSegment(ray, prev, p, out along, out at) <= slop && along < best
                            // The rope right where it leaves the winch is the winch's: a click there works the winch. A lamp
                            // hook has nothing to work, and its coil hangs right under it.
                            && (Led(t) || (Vector3.Lerp(prev, p, at) - belay).sqrMagnitude >= AtWinch * AtWinch)
                            // Within reach for how low it lies.
                            && along <= AimReach + LowReach * Mathf.InverseLerp(LowFrom, LowTo,
                                Vector3.Dot(ray.origin - Vector3.Lerp(prev, p, at), t.Frame.up)))
                        {
                            best = along;
                            found = t;
                            bestAlong = walked + piece * at;
                            bestRope = t.Hung ? 0f : bestAlong;
                        }
                        walked += piece;
                        prev = p;
                    }
                }
                if (found == null) return null;
                // Hidden by anything the pointer would hit first, the winch itself included: a click on the drum works the
                // winch, and the rope (which the pointer passes through) is taken below it.
                RaycastHit hit;
                if (Physics.Raycast(ray, out hit, Mathf.Max(0f, best - 0.05f), PointerLayers)) return null;
                distance = best;
                ropeTo = bestRope;
                if (!lookOnly && !forCoiling)
                {
                    _takeTail = found;
                    _takeAlong = bestAlong;
                    _takeFrame = Time.frameCount;
                }
                return found.Winch;
            }
            catch (Exception e)
            {
                // Only looking (Highlight): its own fault, which stops only the outlining.
                if (lookOnly) throw;
                // The tails stand down, and a click on the winch takes hold again (with the controls on mouse).
                Fail("finding the rope in view", e);
                return null;
            }
        }

        /// <summary>
        /// Whether the line of sight comes near a tail's drawn rope at all, nearer than best: its bounds as last drawn,
        /// moved to where the boat is now and given room for the boat turning since.
        /// </summary>
        private static bool InView(Tail t, Ray ray, float slop, float best)
        {
            Bounds b = t.Renderer.bounds;
            if (t.DrawnSwingFrom >= 0 && t.SwingRenderer != null && t.SwingRenderer.enabled) b.Encapsulate(t.SwingRenderer.bounds);
            b.center += t.Frame.position - t.Go.transform.position;
            b.Expand(slop * 2f + 0.2f);
            float d;
            return b.IntersectRay(ray, out d) && d <= best;
        }

        /// <summary>
        /// Point i of a tail's rope as drawn, in the world, its swinging piece turned as it is now (but for its last point
        /// when the still rope starts from it, rather than it ending the rope).
        /// </summary>
        private static Vector3 DrawnPoint(Tail t, Transform go, int i, Quaternion turn)
        {
            Vector3 local = t.Drawn[i];
            if (t.DrawnSwingFrom >= 0 && i >= t.DrawnSwingFrom
                && (i < t.DrawnSwingTo || (i == t.DrawnSwingTo && i == t.Drawn.Count - 1)))
                local = t.SwingPivotLocal + turn * (local - t.SwingPivotLocal);
            return go.TransformPoint(local);
        }

        /// <summary>
        /// How near the ray comes to the segment from a to b, how far along the ray (along) that is, and where on the
        /// segment (at, 0 at a to 1 at b).
        /// </summary>
        private static float RayToSegment(Ray ray, Vector3 a, Vector3 b, out float along, out float at)
        {
            Vector3 u = ray.direction;
            Vector3 v = b - a;
            Vector3 w = ray.origin - a;
            float vv = Vector3.Dot(v, v), uv = Vector3.Dot(u, v), uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float den = vv - uv * uv;
            float s = den > 1e-9f ? Mathf.Clamp01((vw - uw * uv) / den) : 0f;
            along = Mathf.Max(0f, s * uv - uw);
            at = s;
            return (w + u * along - v * s).magnitude;
        }

        /// <summary>A hung coil's swinging piece put away (Commit), its rope drawn in the tail's own mesh again.</summary>
        private static void StopSwing(Tail t)
        {
            if (!t.SwingBuilt) return;
            t.SwingBuilt = false;
            if (t.SwingLit != null)
            {
                Object.Destroy(t.SwingLit);
                t.SwingLit = null;
            }
            t.Pendulum.Forget();
            try
            {
                if (t.SwingMesh != null) t.SwingMesh.Clear();
                if (t.SwingRenderer != null) t.SwingRenderer.enabled = false;
            }
            catch (Exception e)
            {
                SwingFailed("putting a coil's swing away", e);
            }
        }

        /// <summary>
        /// The piece a hung coil hanging free swings in (SwingGo, under the tail's object, drawn as the tail is), made the
        /// first time; false when the tail's object is gone.
        /// </summary>
        private static bool EnsureSwing(Tail t)
        {
            if (t.Go == null) return false;
            if (t.SwingGo != null) return true;
            t.SwingGo = new GameObject("HandOverHandCoil");
            t.SwingGo.transform.SetParent(t.Go.transform, false);
            t.SwingGo.layer = t.Go.layer;
            t.SwingMesh = new Mesh { name = "HandOverHandCoil" };
            t.SwingMesh.MarkDynamic();
            t.SwingGo.AddComponent<MeshFilter>().sharedMesh = t.SwingMesh;
            t.SwingRenderer = t.SwingGo.AddComponent<MeshRenderer>();
            t.SwingRenderer.sharedMaterial = t.Renderer.sharedMaterial;
            t.SwingRenderer.shadowCastingMode = t.Renderer.shadowCastingMode;
            t.SwingRenderer.receiveShadows = t.Renderer.receiveShadows;
            t.SwingRenderer.enabled = false;
            return true;
        }

        /// <summary>
        /// How far a knot is raised (0 to 1 of clear of the deck, AddKnot) with onDeck of rope lying on the deck: all the
        /// way while the knot is on it, fading out over the first 0.1 m up the rope hanging down to it.
        /// </summary>
        private static float KnotLift(float onDeck, float radius)
        {
            return Mathf.Clamp01(1f + (onDeck - KnotLength(radius)) / 0.1f);
        }

        /// <summary>The rope a stopper knot takes (AddKnot), for a rope of this radius.</summary>
        private static float KnotLength(float radius)
        {
            float turn = Mathf.Sqrt(2f * Mathf.PI * KnotWrap * (2f * Mathf.PI * KnotWrap) + 2.2f * 2.2f);
            return radius * (KnotCore + Mathf.PI * KnotWrap * 0.5f + KnotTurns * turn);
        }

        /// <summary>
        /// A stopper knot at the end of pts, as a rope's end has so it cannot run out through a block: the rope runs on a
        /// little, turns back and goes KnotTurns times round itself toward where it came from, a rope's width and a bit on
        /// each turn, its end on top. It takes the last KnotLength of the rope, none when the rope is too short for it, or
        /// with PastEnd goes on past the end. Lying on the deck, it is raised to rest on it (by lifted of that), the rope
        /// easing up to it.
        /// Checked numerically: no two parts of it come closer than 2.07 rope radii.
        /// Returns how many of pts are the rope before the knot (all of them when none is made), and leaves in _knotTook
        /// the length of rope it took from the end of pts.
        /// </summary>
        private static int AddKnot(List<Vector3> pts, Vector3 up, float r, EndKnot knot, float lifted)
        {
            _knotTook = 0f;
            if (knot != EndKnot.PastEnd)
            {
                float total = Length(pts);
                if (total < KnotLength(r) + 0.2f) return pts.Count;
                Cut(pts, total - KnotLength(r));
                _knotTook = KnotLength(r);
            }
            int n = pts.Count;
            if (n < 2) return n;
            Vector3 end = pts[n - 1];
            Vector3 u = Vector3.zero;
            for (int i = n - 2; i >= 0 && u.sqrMagnitude < 1e-8f; i--) u = end - pts[i];
            if (u.sqrMagnitude < 1e-8f) return n;
            u.Normalize();
            Vector3 v = Vector3.Cross(up, u);
            if (v.sqrMagnitude < 1e-4f) v = Vector3.Cross(u, Mathf.Abs(u.x) < 0.9f ? Vector3.right : Vector3.forward);
            v.Normalize();
            Vector3 w = Vector3.Cross(u, v);
            if (knot == EndKnot.OnDeck)
            {
                // Its turns reach KnotWrap rope radii below the rope, which lies a radius above the deck.
                Vector3 lift = up * (r * KnotWrap * Mathf.Clamp01(lifted));
                float back = 0f;
                Vector3 after = pts[n - 1];
                for (int i = n - 1; i >= 0; i--)
                {
                    // Measured before it is raised.
                    Vector3 here = pts[i];
                    if (i < n - 1) back += Vector3.Distance(here, after);
                    after = here;
                    if (back >= KnotEase) break;
                    float f = 1f - back / KnotEase;
                    pts[i] += lift * (f * f * (3f - 2f * f));
                }
                end = pts[n - 1];
            }
            for (int k = 1; k <= KnotCore; k++) pts.Add(end + u * (r * k));
            Vector3 core = end + u * (r * KnotCore);
            // Back round, to lie KnotWrap radii out from itself.
            Vector3 c = core + v * (r * KnotWrap * 0.5f);
            for (int k = 1; k <= 12; k++)
            {
                float a = k * Mathf.PI / 12f;
                pts.Add(c + (-v * Mathf.Cos(a) + u * Mathf.Sin(a)) * (r * KnotWrap * 0.5f));
            }
            // Round itself, back toward where it came from.
            int steps = Mathf.CeilToInt(KnotTurns * 18f);
            for (int k = 1; k <= steps; k++)
            {
                float phi = k * (KnotTurns * 2f * Mathf.PI / steps);
                pts.Add(core - u * (r * 2.2f * phi / (2f * Mathf.PI)) + (v * Mathf.Cos(phi) + w * Mathf.Sin(phi)) * (r * KnotWrap));
            }
            return n;
        }

        private static float _knotTook;

        // ---- helpers ----

        private static bool Showing()
        {
            // Without the winch patches every winch is stock (WinchPatches.Install), and no tail is drawn either.
            return Plugin.Enabled.Value && Plugin.RopeTails.Value && !Faults.StoodDown && WinchPatches.Installed && GameState.playing
                && !GameState.currentlyLoading && GameState.currentShipyard == null;
        }

        private static bool Swings()
        {
            return !_swingDown && Plugin.RopeSwing.Value;
        }

        /// <summary>
        /// A fault while swinging (what faulted starts again, at the caller): after MostSwingFaults of them, each within
        /// SwingFaultsForget seconds of the last, the swinging stops for the session, so a one-off (a boat going away
        /// mid-frame) does not end it.
        /// </summary>
        private static void SwingFailed(string where, Exception e)
        {
            // Faults far apart are one-offs each; only ones close together add up, and one that keeps coming every frame
            // counts once every SwingFaultGap seconds, so it takes a while of it to stop the swinging.
            float now = Time.unscaledTime;
            if (now - _lastSwingFault > SwingFaultsForget) _swingFaults = 0;
            if (_swingFaults > 0 && now - _lastSwingFault < SwingFaultGap)
            {
                Faults.LogOnce("swinging " + where, e);
                return;
            }
            _lastSwingFault = now;
            if (++_swingFaults < MostSwingFaults)
            {
                Faults.LogOnce("swinging " + where, e);
                return;
            }
            _swingDown = true;
            Faults.LogOnce("swinging " + where + ", again", e,
                "Rope stops swinging for the rest of this session; rope tails and hauling are not affected.");
        }

        /// <summary>
        /// The boat's body, for its speed through the wind; until it is found (a part inactive at first), looked for
        /// again every few seconds.
        /// </summary>
        private static Rigidbody Body(Tail t)
        {
            if (t.Body == null && t.Frame != null && Time.unscaledTime >= t.BodyLookAt)
            {
                t.BodyLookAt = Time.unscaledTime + 3f;
                t.Body = t.Frame.GetComponentInParent<Rigidbody>();
            }
            return t.Body;
        }

        private static float Meters(Tail t)
        {
            // A finished coil carried further from its winch than its rope reaches has what it needs added (_carryExtra).
            return TailFor(t.Rope) + (ReferenceEquals(t, _coiling) ? _carryExtra : 0f);
        }

        // A coil all in the hand is carried on at the size it had then: once the hand is further from the belay than it
        // was when the coil was finished (_carryFrom, meters, below 0 until it is), that much rope is added to the tail
        // (_carryExtra, up to MostCarry), so a coil can be taken to a lamp hook (Leads) however far it is from its winch.
        // Gone when the coil ends: hung on a lamp hook, the rope's run there is rope the hook adds. None with HookLeads off.
        private static float _carryFrom = -1f, _carryExtra;
        private const float MostCarry = 40f;

        /// <summary>
        /// The rope's length (currentLength, unclamped) with this much rope past its winch, for this many meters of hand
        /// rope over its whole range: TailFor the other way, without its MaxMeters cap.
        /// </summary>
        internal static float LengthAtTail(float tail, float travel)
        {
            return 1f - (tail - SpareMeters) / Mathf.Max(0.1f, travel);
        }

        /// <summary>
        /// How much further from its winch than the hand the rope held on this winch has to reach, as last drawn, before its
        /// end with its stopper knot is at the hands (through the body's hands as posed, with Player Model), for a hold drawn
        /// this frame or the one before; false otherwise (not drawn lately, as while hidden).
        /// </summary>
        internal static bool HeldOver(GPButtonRopeWinch winch, out float over)
        {
            over = _heldOver;
            return winch != null && ReferenceEquals(winch, _heldOverWinch) && Time.frameCount - _heldOverFrame <= 2
                && !float.IsNaN(over) && !float.IsInfinity(over);
        }

        /// <summary>How much rope is past a rope's winch: SpareMeters, and what is hauled in (its tail's length).</summary>
        internal static float TailFor(RopeController rope)
        {
            return TailFor(rope.currentLength, Grip.RopeMeters(rope));
        }

        /// <summary>TailFor, for a rope this long (currentLength) with this many meters of hand rope over its range.</summary>
        internal static float TailFor(float length, float travel)
        {
            return Mathf.Clamp(SpareMeters + (1f - Mathf.Clamp01(length)) * travel, 0f, MaxMeters);
        }

        private static float Radius(Tail t)
        {
            return Mathf.Max(0.004f, t.Line.startWidth * t.Line.widthMultiplier * 0.5f);
        }

        private static Vector3 Me()
        {
            if (Refs.observerMirror != null) return Refs.observerMirror.transform.position;
            return _mouse != null ? _mouse.transform.position : Vector3.zero;
        }

        private static Vector3 HandPosition()
        {
            if (_mouse == null) return Me();
            Transform view = _mouse.transform;
            return view.position + view.forward * Plugin.HandReach.Value;
        }

        /// <summary>The deck under the player's feet, raised by the rope's radius.</summary>
        private static Vector3 Feet(Tail t, float radius)
        {
            Vector3 up = t.Frame.up;
            // A crewmate's (_who), where Player Model has them stand.
            if (_who != null) return OnDeck(t, _who.Feet, 0.4f, 0.6f) + up * radius;
            Vector3 feet;
            CharacterController cc = Refs.charController;
            if (Refs.observerMirror != null)
            {
                float gap = cc != null ? cc.height * 0.5f - cc.center.y : 0.9f;
                feet = Refs.observerMirror.transform.position - up * gap;
            }
            else
            {
                feet = HandPosition() - up * 1.4f;
            }
            return OnDeck(t, feet, 0.4f, 0.6f) + up * radius;
        }

        /// <summary>
        /// Whether the player stands on t's boat. Aboard, the player walks on a copy of the boat kept elsewhere (walk),
        /// and the boat seen (visual) is the observer's parent.
        /// </summary>
        private static bool Aboard(Tail t, out Transform visual, out Transform walk)
        {
            visual = Refs.observerMirror != null ? Refs.observerMirror.transform.parent : null;
            walk = Refs.charController != null ? Refs.charController.transform.parent : null;
            return visual != null && walk != null && visual != walk && GameState.currentBoat != null
                && t.Winch != null && t.Winch.transform.IsChildOf(visual);
        }

        private static bool Aboard(Tail t)
        {
            // A crewmate's hold (_who): whether they stand on the rope's boat.
            if (_who != null) return _who.Aboard;
            Transform visual, walk;
            return Aboard(t, out visual, out walk);
        }

        /// <summary>The deck below p, searched from above above down to below below, or p itself when there is none.</summary>
        private static Vector3 OnDeck(Tail t, Vector3 p, float above, float below)
        {
            Vector3 found;
            return TryDeck(t, p, above, below, out found) ? found : p;
        }

        /// <summary>
        /// The boat seen and the copy of it whose colliders are its deck: the player's own pair when aboard, otherwise
        /// the boat's BoatRefs (boatModel, the frame the game embarks the player in, and walkCol). Only for points on
        /// the boat itself (under its belays, around its winches); the player's feet are on its deck only aboard.
        /// </summary>
        private static bool DeckSpace(Tail t, out Transform visual, out Transform walk)
        {
            if (Aboard(t, out visual, out walk)) return true;
            // Looked up again until found: GetComponentInParent passes over a part that was inactive when the tail
            // was added.
            if (t.BoatRefs == null && t.Frame != null && t.Winch != null)
            {
                t.BoatRefs = t.Frame.GetComponent<BoatRefs>();
                if (t.BoatRefs == null) t.BoatRefs = t.Winch.GetComponentInParent<BoatRefs>();
            }
            BoatRefs refs = t.BoatRefs;
            visual = refs != null ? refs.boatModel : null;
            walk = refs != null ? refs.walkCol : null;
            return visual != null && walk != null && visual != walk && t.Winch != null && t.Winch.transform.IsChildOf(visual);
        }

        /// <summary>
        /// The nearest hit on the boat's walk copy along a line from p in dir, up to reach, as a distance; or
        /// float.MaxValue when there is none.
        /// </summary>
        private static float CastOnBoat(Transform visual, Transform walk, Vector3 p, Vector3 dir, float reach, out Vector3 point)
        {
            point = p;
            Vector3 origin = walk.TransformPoint(visual.InverseTransformPoint(p));
            Vector3 along = walk.TransformDirection(visual.InverseTransformDirection(dir));
            int n = Physics.RaycastNonAlloc(origin, along, _hits, reach, DeckLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            Transform player = Refs.charController != null ? Refs.charController.transform : null;
            for (int i = 0; i < n; i++)
            {
                Collider c = _hits[i].collider;
                if (c == null || !c.transform.IsChildOf(walk) || (player != null && c.transform.IsChildOf(player)) || IsItem(c))
                    continue;
                if (_hits[i].distance < best)
                {
                    best = _hits[i].distance;
                    point = visual.TransformPoint(walk.InverseTransformPoint(_hits[i].point));
                }
            }
            return best;
        }

        /// <summary>
        /// An item set down aboard. Its body is moved into the boat's walk copy (ItemRigidbody.EnterBoat), on Ignore
        /// Raycast like the deck can be, but it is cargo, not deck: a coil laid on it was left in the air once the item
        /// was picked up or slid away. Its colliders hang off its own Rigidbody, which carries the ItemRigidbody.
        /// </summary>
        private static bool IsItem(Collider c)
        {
            Rigidbody body = c.attachedRigidbody;
            return body != null && body.GetComponent<ItemRigidbody>() != null;
        }

        /// <summary>
        /// The deck below p, from the boat's walk copy, brought back to the boat seen. Only aboard, unless p is on the
        /// boat itself (onBoat: under a belay), which DeckSpace can search from anywhere.
        /// </summary>
        private static bool TryDeck(Tail t, Vector3 p, float above, float below, out Vector3 found, bool onBoat = false)
        {
            found = p;
            Transform visual, walk;
            // For a crewmate's hold (_who), the boat's own deck, whether or not the player is aboard it.
            if (onBoat || _who != null ? !DeckSpace(t, out visual, out walk) : !Aboard(t, out visual, out walk)) return false;
            Vector3 up = t.Frame.up;
            return CastOnBoat(visual, walk, p + up * above, -up, above + below, out found) < float.MaxValue;
        }

        /// <summary>
        /// Which end of a winch's axle is open: +1 along axle, -1 against it, 0 when the boat's walk copy cannot tell
        /// (nothing within reach either way, or it is not there). The other end is what the winch is mounted on.
        /// </summary>
        private static float OpenSide(Tail t, Vector3 center, Vector3 axle, float reach)
        {
            Transform visual, walk;
            if (!DeckSpace(t, out visual, out walk)) return 0f;
            Vector3 hit;
            float plus = CastOnBoat(visual, walk, center, axle, reach, out hit);
            float minus = CastOnBoat(visual, walk, center, -axle, reach, out hit);
            if (Mathf.Abs(plus - minus) < 0.05f) return 0f;
            return plus > minus ? 1f : -1f;
        }

        /// <summary>
        /// The deck under the belay, raised by the rope's radius. Looked for on the boat's walk copy each time and kept
        /// for when it cannot be; until it is first found, a guess below the drum.
        /// </summary>
        private static Vector3 BelayDeck(Tail t, float radius)
        {
            // Led to a lamp hook: the deck under the hook, where its run ends (raised by the rope's radius as laid).
            if (Led(t) && t.LeadPath.Count > 0) return t.Frame.TransformPoint(t.LeadPath[t.LeadPath.Count - 1]);
            return WinchDeck(t, radius);
        }

        /// <summary>The deck under the winch's own belay, raised by the rope's radius (BelayDeck without a lead).</summary>
        private static Vector3 WinchDeck(Tail t, float radius)
        {
            Vector3 found;
            if (TryDeck(t, t.Rope.transform.position, 0.1f, 2.5f, out found, true))
            {
                t.BelayDeckLocal = t.Frame.InverseTransformPoint(found);
                t.DeckFound = true;
            }
            return t.Frame.TransformPoint(t.BelayDeckLocal) + t.Frame.up * radius;
        }

        // The stock rope from a winch as last drawn (StandingLine), reused.
        private static readonly List<Vector3> _standing = new List<Vector3>();

        /// <summary>
        /// The stock rope from a winch toward its sail, in world space, as RopeEffect.DisplayRope draws it (its ends'
        /// facing as RopeEffect.UpdateTension left them): a curve from its higher end to its lower, out along each end's
        /// forward as far as its sag (curveRate) has it, drawn straight between every tenth of the way
        /// (BezierCurve.GetBezierCurve). From the winch's end. False for a sheet (drawn from its far end whichever end is
        /// higher) or a rope with no far end.
        /// </summary>
        private static bool StandingLine(Tail t, List<Vector3> pts)
        {
            pts.Clear();
            RopeEffect e = t.Effect;
            if (e == null || e.attachment == null || e.sheet || e.jibSheet) return false;
            Transform own = e.transform, far = e.attachment;
            bool ownFirst = own.position.y >= far.position.y;
            Transform one = ownFirst ? own : far, two = ownFirst ? far : own;
            Vector3 a = one.position, d = two.position;
            float span = (a - d).magnitude;
            Vector3 b = a + one.forward * (span * e.curveRate);
            Vector3 c = d + two.forward * (span * e.curveRate);
            for (int k = 0; k < 10; k++)
            {
                float u = k * 0.1f, v = 1f - u;
                pts.Add(v * v * v * a + 3f * v * v * u * b + 3f * v * u * u * c + u * u * u * d);
            }
            pts.Add(d);
            if (!ownFirst) pts.Reverse();
            return true;
        }

        /// <summary>
        /// Where a line, from its first point on, first comes up to height (along up), and the index of the point before
        /// that. False when it never does.
        /// </summary>
        private static bool LineAtHeight(List<Vector3> line, Vector3 up, float height, out Vector3 at, out int before)
        {
            at = Vector3.zero;
            before = -1;
            for (int i = 0; i + 1 < line.Count; i++)
            {
                float h0 = Vector3.Dot(line[i], up), h1 = Vector3.Dot(line[i + 1], up);
                if (!(h0 < height && h1 >= height)) continue;
                at = Vector3.Lerp(line[i], line[i + 1], (height - h0) / (h1 - h0));
                before = i;
                return true;
            }
            return false;
        }

        /// <summary>
        /// For a winch with no room to hang its coil under it (LowRoom) whose rope runs up from it (a halyard): hangs the
        /// coil on that rope above the winch, as a halyard's coil is hung on the halyard itself (a bight of it pulled
        /// through the coil, twisted and dropped over its top), where it can be taken standing. Its top UpHeights over the
        /// deck at the winch's foot (the height it hangs at now, wasHeight, first, so it keeps its place while that stays
        /// clear), just in front of the rope (along the winch's axle, away from what it is mounted on), the rope below it
        /// behind it; the rope up to there leaning no more than UpLean; nothing of the boat between the rope and it or
        /// where it hangs, and the deck under it at the height of the winch's foot; clear of its own drum and handles, and
        /// of the other winches near it and their coils (GatherUpObstacles). Whether it hangs there (t.Up, its places set).
        /// </summary>
        private static bool FindUp(Tail t, Transform visual, Transform walk, float wasHeight, Vector3 up, float radius)
        {
            if (!StandingLine(t, _standing)) return false;
            Vector3 side = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.SideLocal), up);
            Vector3 outward = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.OutLocal), up);
            if (side.sqrMagnitude < 1e-6f || outward.sqrMagnitude < 1e-6f) return false;
            side.Normalize();
            outward.Normalize();
            Vector3 foot = t.Frame.TransformPoint(t.BelayDeckLocal);
            GatherUpObstacles(t, up);
            for (int k = -1; k < UpHeights.Length; k++)
            {
                float height = k < 0 ? wasHeight : UpHeights[k];
                if (!(height > 0f) || (k >= 0 && Mathf.Abs(height - wasHeight) < 1e-4f)) continue;
                if (TryUp(t, visual, walk, foot, side, outward, up, height, radius)) return true;
            }
            return false;
        }

        /// <summary>One height FindUp tries.</summary>
        private static bool TryUp(Tail t, Transform visual, Transform walk, Vector3 foot, Vector3 side, Vector3 outward,
            Vector3 up, float height, float radius)
        {
            Vector3 belay = _standing[0];
            float want = Vector3.Dot(foot, up) + height;
            if (want - Vector3.Dot(belay, up) < 0.1f) return false;
            Vector3 on;
            int below;
            if (!LineAtHeight(_standing, up, want, out on, out below)) return false;
            // It runs up from the winch to there, not out across the boat first.
            for (int i = 1; i <= below + 1; i++)
            {
                Vector3 d = (i <= below ? _standing[i] : on) - belay;
                float rise = Vector3.Dot(d, up);
                if ((d - up * rise).magnitude > UpLean * Mathf.Max(rise, 0.1f)) return false;
            }
            // Its back just in front of the rope from there down past its foot, with the strap round the rope between.
            float tall = CoilHeight * 1.03f;
            float lowest = want - tall - 0.05f;
            Vector3 low;
            float behind = 0f;
            if (LineAtHeight(_standing, up, lowest, out low, out int _)) behind = Vector3.Dot(low - on, outward);
            else behind = Vector3.Dot(belay - on, outward);
            for (int i = 0; i <= below; i++)
                if (Vector3.Dot(_standing[i], up) >= lowest) behind = Mathf.Max(behind, Vector3.Dot(_standing[i] - on, outward));
            Vector3 hook = on + outward * (Mathf.Max(0f, behind) + radius * (UpRing + 1f));
            // Nothing of the boat between the rope and the coil's top, across its top, or down where it hangs.
            float wide = CoilHalfWidth * 1.08f + radius * 3f;
            float deep = radius * BundleRadii + radius * 2f;
            Vector3 hit;
            Vector3 strap = hook - on;
            if (strap.sqrMagnitude > 1e-6f
                && CastOnBoat(visual, walk, on, strap.normalized, strap.magnitude, out hit) < float.MaxValue)
                return false;
            for (int s = -1; s <= 1; s += 2)
            {
                for (int z = 0; z < 2; z++)
                {
                    Vector3 topAt = hook + outward * (z * deep);
                    if (CastOnBoat(visual, walk, topAt, side * s, wide, out hit) < float.MaxValue
                        || CastOnBoat(visual, walk, topAt + side * (s * wide), -up, tall, out hit) < float.MaxValue)
                        return false;
                }
            }
            if (CastOnBoat(visual, walk, hook + outward * deep, -up, tall, out hit) < float.MaxValue) return false;
            // The deck under it at the height of the winch's foot: not over the side, or over something standing up from it.
            if (CastOnBoat(visual, walk, hook + up * 0.02f, -up, height + 0.6f, out hit) == float.MaxValue
                || Mathf.Abs(Vector3.Dot(hit - foot, up)) > StepHeight)
                return false;
            // Clear of its own drum and handles, and of the other winches near it and their coils.
            HankBoxAt(t, hook, out Vector3 c, out Vector3 boxSide, out Vector3 _, out Vector3 boxOut, out Vector3 half);
            if (BoxMeetsDrum(c, boxSide, up, boxOut, half, t.Frame.TransformPoint(t.DrumBackLocal),
                    t.Frame.TransformPoint(t.DrumFrontLocal), DrumSweep(t) + radius))
                return false;
            if (BoxInto(c, boxSide, up, boxOut, half)) return false;
            // Rope enough for the way up there along the rope as it bends (UpRoute draws it beside the rope), round the
            // rope and out to the hank's top, and a loop of the hank, with some to spare.
            float route = 0f;
            Vector3 prev = belay;
            for (int i = 1; i <= below; i++)
            {
                route += Vector3.Distance(prev, _standing[i]);
                prev = _standing[i];
            }
            route += Vector3.Distance(prev, on) + 2.5f * Mathf.PI * radius * UpRing + Vector3.Distance(on, hook);
            if (Meters(t) - route < LoopLength(CoilHalfWidth, CoilHeight) + 0.3f) return false;
            t.Up = true;
            t.UpHeight = height;
            t.UpOnLocal = t.Frame.InverseTransformPoint(on);
            t.HookLocal = t.Frame.InverseTransformPoint(hook);
            return true;
        }

        /// <summary>
        /// What a coil hung up its rope (FindUp) keeps clear of: the drums and handles of the other winches with a level
        /// axle near it, and their coils, each as it hangs on its winch, as it lies on the deck, or where it hangs up its own
        /// rope.
        /// </summary>
        private static void GatherUpObstacles(Tail t, Vector3 up)
        {
            _drumBacks.Clear();
            _drumFronts.Clear();
            _drumReach.Clear();
            _lowerHanks.Clear();
            float r = Radius(t);
            // From halfway up the heights it hangs at, as far as anything that could reach it.
            Vector3 near = t.Frame.TransformPoint(t.BelayDeckLocal) + up * 1.2f;
            foreach (var o in _tails.Values)
            {
                if (!OnMastWith(o, t)) continue;
                Vector3 front = o.Frame.TransformPoint(o.DrumFrontLocal);
                if ((front - near).sqrMagnitude > 9f) continue;
                _drumBacks.Add(o.Frame.TransformPoint(o.DrumBackLocal));
                _drumFronts.Add(front);
                _drumReach.Add(DrumSweep(o) + r);
                if (o.Aside)
                {
                    _lowerHanks.Add(FlatRoom(o, up));
                    continue;
                }
                HankBoxAt(o, o.Frame.TransformPoint(o.Up ? o.HookLocal : o.HookBaseLocal), out Vector3 oc, out Vector3 oSide,
                    out Vector3 oUp, out Vector3 oOut, out Vector3 oHalf);
                _lowerHanks.Add(new HankRoom { C = oc, X = oSide, Y = oUp, Z = oOut, H = oHalf });
            }
        }

        /// <summary>
        /// Whether the rope a coil hangs up (FindUp) is no longer where its strap goes round it (UpMoved), or is not drawn
        /// to be found.
        /// </summary>
        private static bool UpRopeMoved(Tail t)
        {
            Vector3 up = t.Frame.up;
            Vector3 on;
            float height = Vector3.Dot(t.Frame.TransformPoint(t.BelayDeckLocal), up) + t.UpHeight;
            if (!StandingLine(t, _standing) || !LineAtHeight(_standing, up, height, out on, out int _)) return true;
            return (on - t.Frame.TransformPoint(t.UpOnLocal)).sqrMagnitude > UpMoved * UpMoved;
        }

        /// <summary>
        /// A coil hung up its rope (FindUp), from the belay (the last of pts): up beside the rope as it is drawn now to
        /// where it hangs on it, once round it and on round to its front, and out to the hank's top: the twisted bight it
        /// hangs by. False, with nothing added, with too little rope for a loop of the hank past that (it then hangs under
        /// its winch).
        /// </summary>
        private static bool UpRoute(Tail t, float meters, float radius, List<Vector3> pts, Vector3 up, Vector3 outward)
        {
            int first = pts.Count;
            Vector3 belay = pts[first - 1];
            Vector3 on = t.Frame.TransformPoint(t.UpOnLocal);
            Vector3 hook = t.Frame.TransformPoint(t.HookLocal);
            Vector3 across = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.SideLocal), up);
            Vector3 front = Vector3.ProjectOnPlane(outward, up);
            if (across.sqrMagnitude < 1e-6f || front.sqrMagnitude < 1e-6f) return false;
            across.Normalize();
            front.Normalize();
            float ring = radius * UpRing;
            float onHeight = Vector3.Dot(on, up);
            if (StandingLine(t, _standing))
            {
                for (int i = 1; i < _standing.Count && Vector3.Dot(_standing[i], up) < onHeight - 0.02f; i++)
                    pts.Add(_standing[i] + across * ring);
            }
            pts.Add(on + across * ring);
            Vector3 axis = on - belay;
            axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : up;
            Vector3 e1 = Vector3.ProjectOnPlane(across, axis);
            if (e1.sqrMagnitude < 1e-6f) e1 = Vector3.ProjectOnPlane(front, axis);
            e1.Normalize();
            Vector3 e2 = Vector3.Cross(axis, e1);
            if (Vector3.Dot(e2, front) < 0f) e2 = -e2;
            const int pieces = 15;
            for (int k = 1; k <= pieces; k++)
            {
                float a = k * (2.5f * Mathf.PI / pieces);
                pts.Add(on + (e1 * Mathf.Cos(a) + e2 * Mathf.Sin(a)) * ring);
            }
            if ((hook - pts[pts.Count - 1]).sqrMagnitude > 1e-6f) pts.Add(hook);
            if (meters - Length(pts) < LoopLength(CoilHalfWidth, CoilHeight))
            {
                pts.RemoveRange(first, pts.Count - first);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Looks again for the deck under a hung coil's top on the boat's walk copy (from anywhere): loops that reach it
        /// lie on it, taken as level there. Anything between the drum and the top comes first (a drum right down by the
        /// deck, a ledge right under it), since the coil could not hang through it; otherwise the surface straight below
        /// the top. A coil hanging past the edge of something narrow (a rail cap) lies at its height; one hanging over the
        /// side has nothing under it and hangs free. A miss keeps what was found before while the walk copy's colliders
        /// may be away (nothing under the belay either), and forgets it when they are there; the coil's top moving
        /// forgets it too (HangPoints). Whether it changed.
        /// </summary>
        private static bool CoilDeck(Tail t)
        {
            Transform visual, walk;
            if (!DeckSpace(t, out visual, out walk)) return false;
            Vector3 found;
            // Under where HangPoints puts the top: whether the coil hangs at all and how far it may move go by this.
            if (!DeckUnder(t, visual, walk, t.Frame.TransformPoint(t.HookBaseLocal), out found))
            {
                // Nothing under it, with the deck under the belay there to be found: the surface it lay on is gone (a
                // shipyard). Otherwise the walk copy's colliders may just be away for now, and it is kept.
                Vector3 belayDeck;
                // Nothing under it known: nothing to lay it on either until a deck is found (which looks again). One
                // kept while the walk copy is away keeps any look still to come.
                if (!t.BaseDeckFound)
                {
                    t.AsideLooked = true;
                    return false;
                }
                if (!TryDeck(t, t.Rope.transform.position, 0.1f, 2.5f, out belayDeck, true)) return false;
                t.BaseDeckFound = false;
                t.CoilDeckFound = false;
                t.Aside = false;
                t.Up = false;
                t.AsideLooked = false;
                t.HookLocal = t.HookBaseLocal;
                Recrowd(t);
                return true;
            }
            Vector3 local = t.Frame.InverseTransformPoint(found);
            bool changed = !t.BaseDeckFound || (local - t.BaseDeckLocal).sqrMagnitude > 1e-4f;
            t.BaseDeckFound = true;
            t.BaseDeckLocal = local;
            // Hung up its rope, which has moved there since (its sail set differently): it looks again.
            if (t.Up && UpRopeMoved(t)) t.AsideLooked = false;
            if (changed || !t.AsideLooked) changed |= FindAside(t);
            // Under where the top is drawn: hung up its rope, the deck under it there.
            Vector3 drawn = t.BaseDeckLocal;
            if (t.Up)
            {
                // Hung up its rope: the deck straight under its top, which FindUp found at the height of the winch's foot.
                Vector3 up = t.Frame.up;
                Vector3 top = t.Frame.TransformPoint(t.HookLocal) + up * 0.02f;
                if (CastOnBoat(visual, walk, top, -up, t.UpHeight + 0.6f, out found) < float.MaxValue)
                    drawn = t.Frame.InverseTransformPoint(found);
                else
                {
                    // Nothing under it now (the boat seen differently): back under its winch.
                    t.Up = false;
                    t.HookLocal = t.HookBaseLocal;
                    t.AsideLooked = false;
                    t.Dirty = true;
                    changed = true;
                }
            }
            if (!t.CoilDeckFound || (drawn - t.CoilDeckLocal).sqrMagnitude > 1e-4f) changed = true;
            t.CoilDeckFound = true;
            t.CoilDeckLocal = drawn;
            // The coils beside it go by where its coil is and what is under it (FindAside).
            if (changed) Recrowd(t);
            return changed;
        }

        /// <summary>
        /// The deck under a hung coil's top at hook, on the boat's walk copy: anything between the drum and the top first
        /// (a drum right down by the deck, a ledge right under it), since the coil could not hang through it; otherwise
        /// the surface straight below the top. False when there is none.
        /// </summary>
        private static bool DeckUnder(Tail t, Transform visual, Transform walk, Vector3 hook, out Vector3 found)
        {
            Vector3 up = t.Frame.up;
            // From the drum to the coil's top (along the drum's own up, which leans with a leaning axle), then down.
            Vector3 from = t.HasRim ? t.Frame.TransformPoint(t.RimLocal) : hook + up * 0.06f;
            Vector3 toHook = hook + up * 0.02f - from;
            float reach = toHook.magnitude;
            return (reach > 1e-3f && CastOnBoat(visual, walk, from, toHook / reach, reach, out found) < float.MaxValue)
                || CastOnBoat(visual, walk, hook + up * 0.02f, -up, 1.52f, out found) < float.MaxValue;
        }

        /// <summary>
        /// Where a coil on a winch with a level axle (on a mast, or on a bulwark's face) goes. With room under it, it
        /// hangs on its winch, as any coil does, close beside other winches or not. With too little (AsideRoom: a drum low
        /// on a mast, its handles nearly at the deck), where hung under the winch it could not be taken hold of
        /// standing, every line of sight down to it meeting the winch first, it hangs on its own rope above the winch
        /// when that runs up from it (FindUp); otherwise it is coiled down flat on the deck at the winch's foot, as a
        /// sheet is coiled down by its pin. The rope falls straight down off the drum and curves into the coil's top
        /// (its narrow end, FallAt), just clear of the drum and its handles: beside it first, where the rope falls
        /// behind the handles, then in front of it where the rope can pass under them (FallMissesOwn) (AsideTurns),
        /// each near and then a little further out (AsideFurther), its own side of the boat first (OrderAside), so
        /// twins across the boat lie as mirror images. On deck near the level of the deck under the winch or lower (a
        /// winch on a platform), the rope down to it clear of the boat (DropClear) and of the winches below it
        /// (DropMissesDrums), with room for the whole coil (FlatFits), and clear of the other low winches and coils on
        /// the deck (AsideClear). With no such place it hangs as it can. Whether the coil's lie changed. Checked
        /// against the walk copies in the game's files for all eight of its hulls (tools/low_winches.py).
        /// </summary>
        private static bool FindAside(Tail t)
        {
            bool was = t.Aside;
            Vector3 before = t.AsideLocal;
            Vector3 beforeWay = t.AsideWayLocal;
            Vector3 beforeLand = t.AsideLandLocal;
            bool beforeOut = t.AsideOutFirst;
            bool wasUp = t.Up;
            float upHeight = t.Up ? t.UpHeight : 0f;
            Vector3 upHook = t.HookLocal;
            t.Aside = false;
            if (t.Up)
            {
                t.Up = false;
                t.HookLocal = t.HookBaseLocal;
            }
            if (!t.BaseDeckFound) return was || wasUp;
            if (!t.HasRim)
            {
                t.AsideLooked = true;
                return was || wasUp;
            }
            Transform visual, walk;
            if (!DeckSpace(t, out visual, out walk)) return was || wasUp;
            Vector3 up = t.Frame.up;
            float radius = Radius(t);
            if (!LowRoom(t))
            {
                // It hangs on its winch.
                t.AsideLooked = true;
                return was || wasUp;
            }
            Vector3 foot = BelayDeck(t, radius);
            // The deck under the winch not found yet: looked for again (CoilDeck, each scan).
            if (!t.DeckFound) return was || wasUp;
            t.AsideLooked = true;
            // Its rope running up from the winch (a halyard): hung on that, above the winch.
            if (FindUp(t, visual, walk, upHeight, up, radius))
                return !wasUp || was || (t.HookLocal - upHook).sqrMagnitude > 1e-6f;
            Vector3 axle = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.OutLocal), up);
            Vector3 side = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.SideLocal), up);
            if (axle.sqrMagnitude < 1e-6f || side.sqrMagnitude < 1e-6f) return was || wasUp;
            axle.Normalize();
            side.Normalize();
            float half = CoilHalfWidth * 1.08f + radius * BundleRadii;
            // Its end tucked in, the coil takes no room behind its top but for its bundle's spread.
            float back = radius * (BundleRadii + 1f);
            // Measured from under the axle, which the belay can be to one side of.
            Vector3 hub = t.Frame.TransformPoint(t.RimLocal);
            Vector3 belay = t.Rope.transform.position;
            Vector3 under = foot + side * Vector3.Dot(hub - belay, side);
            // Its top beside the drum past its handles' reach, or in front of the drum's front end, and as much further as
            // the coil's room reaches back toward the winch the way it lies (RoomToward).
            float inFront = Mathf.Max(0f, Vector3.Dot(t.Frame.TransformPoint(t.DrumFrontLocal) - under, axle)) + AsideNear;
            float beside = DrumOuter(t) + AsideNear * 0.5f;
            float reachC = CoilHeight * 1.08f + radius * BundleRadii;
            Vector3 bow = Vector3.ProjectOnPlane(t.Frame.forward, up);
            Vector3 starboard = Vector3.ProjectOnPlane(t.Frame.right, up);
            // Off the boat's centerline, its own side of the boat is out (OrderAside).
            float off = Vector3.Dot(hub - t.Frame.position, starboard.normalized);
            Vector3 outboard = Mathf.Abs(off) > 0.05f ? starboard * Mathf.Sign(off) : Vector3.zero;
            int ways = OrderAside(axle, up, bow, starboard, outboard);
            t.Frame.GetComponentsInChildren(false, _boatWinches);
            try
            {
                // Its twin across the boat lies where it does already: the mirror image of that first, so the two match
                // whichever was laid first.
                Tail twin = TwinOf(t);
                if (twin != null && twin.Aside)
                {
                    Vector3 spot = t.Frame.TransformPoint(MirrorX(twin.AsideLocal));
                    Vector3 lie = t.Frame.TransformDirection(MirrorX(twin.AsideWayLocal));
                    Vector3 toward = Vector3.ProjectOnPlane(spot - under, up);
                    float at = toward.magnitude;
                    lie = Vector3.ProjectOnPlane(lie, up);
                    if (at > 0.01f && lie.sqrMagnitude > 1e-6f)
                        TryAside(t, visual, walk, toward / at, lie.normalized, at, foot, under, belay, half, back, up, radius);
                }
                // Then where it lies now, while it still fits there, so coils that keep clear of each other do not move
                // each other round when they look again.
                if (!t.Aside && was)
                {
                    Vector3 toward = Vector3.ProjectOnPlane(t.Frame.TransformPoint(before) - under, up);
                    float at = toward.magnitude;
                    Vector3 lie = Vector3.ProjectOnPlane(t.Frame.TransformDirection(beforeWay), up);
                    if (at > 0.01f && lie.sqrMagnitude > 1e-6f)
                        TryAside(t, visual, walk, toward / at, lie.normalized, at, foot, under, belay, half, back, up, radius);
                }
                for (int k = 0; k < ways && !t.Aside; k++)
                {
                    Vector3 toward = _asideWays[k];
                    float turn = _asideTurn[k];
                    // Beside the winch its loops straight out from it, or the way it faces; in front of it the way it
                    // faces, or to either side (toward the bow first).
                    Vector3 l = Vector3.Dot(side, bow) >= 0f ? side : -side;
                    int lies = turn < 1f ? 3 : 2;
                    for (int d = 0; d < 2 && !t.Aside; d++)
                    {
                        for (int n = 0; n < lies && !t.Aside; n++)
                        {
                            Vector3 lie = turn < 1f ? (n == 0 ? axle : n == 1 ? l : -l) : (n == 0 ? toward : axle);
                            float at = (turn < 1f ? inFront : beside) + RoomToward(lie, toward, up, back, reachC, half) + d * AsideFurther;
                            TryAside(t, visual, walk, toward, lie, at, foot, under, belay, half, back, up, radius);
                        }
                    }
                }
            }
            finally
            {
                _boatWinches.Clear();
            }
            return t.Aside != was || wasUp || (t.Aside && ((t.AsideLocal - before).sqrMagnitude > 1e-6f
                || (t.AsideWayLocal - beforeWay).sqrMagnitude > 1e-6f || (t.AsideLandLocal - beforeLand).sqrMagnitude > 1e-6f
                || t.AsideOutFirst != beforeOut));
        }

        /// <summary>
        /// One place FindAside tries: the coil's top at out from under the axle (under) toward toward, its loops along lie,
        /// the rope falling to it off the drum (from belay, FallAt), clear of the boat, of the winches below and of what
        /// turns with its own drum. Sets the tail's place when it fits.
        /// </summary>
        private static bool TryAside(Tail t, Transform visual, Transform walk, Vector3 toward, Vector3 lie, float out_,
            Vector3 foot, Vector3 under, Vector3 belay, float half, float back, Vector3 up, float radius)
        {
            Vector3 found;
            if (!TryDeck(t, under + toward * out_, 0.3f, AsideDown + 0.1f, out found, true)) return false;
            Vector3 spot = found + up * radius;
            float rise = Vector3.Dot(spot - foot, up);
            if (rise > 0.25f || rise < -AsideDown) return false;
            if (!AsideClear(t, spot, lie, back, half, up)) return false;
            if (UnderOwnSphere(t, spot, lie, back, half, up)) return false;
            // Clear of its own drum and handles above it (a winch this low can have them nearly on the deck).
            float reachC = CoilHeight * 1.08f + radius * BundleRadii;
            if (BoxMeetsDrum(spot + lie * ((reachC - back) * 0.5f) + up * (FlatHigh * 0.5f - radius), Vector3.Cross(up, lie), up, lie,
                    new Vector3(half, FlatHigh * 0.5f, (reachC + back) * 0.5f), t.Frame.TransformPoint(t.DrumBackLocal),
                    t.Frame.TransformPoint(t.DrumFrontLocal), DrumOuter(t) + radius))
                return false;
            // Below a step the winch stands on: the rope comes off over the step's edge to the nearest deck toward the
            // place at its level, and runs on along it to the coil.
            Vector3 land = spot;
            bool outFirst = rise < -StepHeight;
            if (outFirst)
            {
                bool onLower = false;
                for (float d = 0.15f; d < out_ - 0.1f && !onLower; d += 0.1f)
                {
                    if (!TryDeck(t, under + toward * d, 0.3f, AsideDown + 0.1f, out found, true)) continue;
                    if (Mathf.Abs(Vector3.Dot(found + up * radius - spot, up)) > StepHeight) continue;
                    land = found + up * radius;
                    onLower = true;
                }
                if (!onLower) return false;
                Vector3 run = spot - land;
                Vector3 hit;
                if (run.sqrMagnitude > 1e-6f && CastOnBoat(visual, walk, land + up * StepHeight, run.normalized, run.magnitude, out hit) < float.MaxValue)
                    return false;
            }
            if (!DropClear(visual, walk, belay, land, up, outFirst) || !DropMissesDrums(t, belay, land, up, outFirst)
                || !FallMissesOwn(t, belay, land, up, outFirst))
                return false;
            Vector3 slope;
            if (!FlatFits(t, spot, lie, back, up, radius, out slope)) return false;
            t.Aside = true;
            t.AsideLocal = t.Frame.InverseTransformPoint(spot);
            t.AsideLandLocal = t.Frame.InverseTransformPoint(land);
            t.AsideOutFirst = outFirst;
            t.AsideWayLocal = t.Frame.InverseTransformDirection(lie);
            t.AsideSlope = slope;
            return true;
        }

        /// <summary>
        /// How far a coil's room (FlatFits: back behind its top along lie, reach on along it, half to either side) reaches
        /// back from its top toward the winch it is out from, along toward.
        /// </summary>
        private static float RoomToward(Vector3 lie, Vector3 toward, Vector3 up, float back, float reach, float half)
        {
            float along = Vector3.Dot(lie, toward);
            return back * Mathf.Max(0f, along) + reach * Mathf.Max(0f, -along) + half * Mathf.Abs(Vector3.Dot(Vector3.Cross(up, lie), toward));
        }

        /// <summary>How far from its axle a winch reaches at most, handles and all (its bounds across it).</summary>
        private static float DrumOuter(Tail t)
        {
            return t.Reach > 0f ? Mathf.Max(t.Reach, t.RimRadius) : Mathf.Max(0.15f, t.RimRadius);
        }

        // The ways FindAside tries, best first (OrderAside), and each one's turn from the way the winch faces.
        private static readonly Vector3[] _asideWays = new Vector3[8];
        private static readonly float[] _asideTurn = new float[8];
        private static readonly int[] _asideRank = new int[8];

        /// <summary>
        /// The ways round a winch facing axle (level) its coil is looked for in (_asideWays), and how many: each of
        /// AsideTurns either way, those toward its own side of the boat (outboard, zero on the centerline) before any
        /// across it, so its rope does not cross the mast; then in AsideTurns' order; of a pair alike so far, the one
        /// further toward the bow, then toward starboard. A winch and its twin across the boat try mirror images.
        /// </summary>
        private static int OrderAside(Vector3 axle, Vector3 up, Vector3 bow, Vector3 starboard, Vector3 outboard)
        {
            int n = 0;
            for (int k = 0; k < AsideTurns.Length; k++)
            {
                float turn = AsideTurns[k];
                Vector3 a = Quaternion.AngleAxis(turn, up) * axle;
                Vector3 b = Quaternion.AngleAxis(-turn, up) * axle;
                float ahead = Vector3.Dot(a - b, bow);
                if (ahead < -0.01f || (ahead <= 0.01f && Vector3.Dot(a - b, starboard) < 0f))
                {
                    Vector3 swap = a;
                    a = b;
                    b = swap;
                }
                for (int s = 0; s < (turn > 0f && turn < 180f ? 2 : 1); s++)
                {
                    Vector3 w = s == 0 ? a : b;
                    bool across = outboard != Vector3.zero && Vector3.Dot(w, outboard) < -0.01f;
                    _asideWays[n] = w;
                    _asideTurn[n] = turn;
                    _asideRank[n] = (across ? 100 : 0) + k * 10 + s;
                    n++;
                }
            }
            // A few: sorted in place by rank.
            for (int i = 1; i < n; i++)
            {
                for (int j = i; j > 0 && _asideRank[j] < _asideRank[j - 1]; j--)
                {
                    Vector3 w = _asideWays[j];
                    _asideWays[j] = _asideWays[j - 1];
                    _asideWays[j - 1] = w;
                    float f = _asideTurn[j];
                    _asideTurn[j] = _asideTurn[j - 1];
                    _asideTurn[j - 1] = f;
                    int r = _asideRank[j];
                    _asideRank[j] = _asideRank[j - 1];
                    _asideRank[j - 1] = r;
                }
            }
            return n;
        }

        /// <summary>
        /// Whether the rope falling from from down to to (FallAt) keeps clear of the drums and handles of
        /// the other winches on a mast on t's boat (DrumSweep), as one coming down from a winch above another does not
        /// pass through that one's handles.
        /// </summary>
        private static bool DropMissesDrums(Tail t, Vector3 from, Vector3 to, Vector3 up, bool outFirst)
        {
            foreach (var o in _tails.Values)
            {
                if (!OnMastWith(o, t)) continue;
                Vector3 hub = o.Frame.TransformPoint(o.RimLocal);
                // Only those below where the rope leaves its drum: one beside it at its height it passes in front of.
                if (Vector3.Dot(hub - from, up) > -0.05f) continue;
                float sweep = DrumSweep(o) + Radius(t);
                if ((hub - from).sqrMagnitude > (sweep + 3f) * (sweep + 3f)) continue;
                for (int i = 1; i <= FallPieces; i++)
                {
                    Vector3 q = FallAt(from, to, up, (float)i / FallPieces, outFirst);
                    if ((q - hub).sqrMagnitude < sweep * sweep) return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Whether o is another winch with a level axle (on a mast or a bulwark's face) of t's boat, fitted now: one whose
        /// drum and coil t's coil keeps clear of when it lies on the deck or hangs up its rope (DropMissesDrums, FindUp).
        /// </summary>
        private static bool OnMastWith(Tail o, Tail t)
        {
            return !ReferenceEquals(o, t) && o.HasRim && Intact(o) && ReferenceEquals(o.Frame, t.Frame) && o.Winch.isActiveAndEnabled;
        }

        /// <summary>How far from its axle a winch on a mast sweeps: its handles' reach (DrumOuter), or its drum.</summary>
        private static float DrumSweep(Tail o)
        {
            return Mathf.Max(Mathf.Max(0.05f, o.RimRadius), DrumOuter(o));
        }

        /// <summary>
        /// Whether a hung coil has less than AsideRoom under its top where HangPoints puts it (FindAside coils it down on
        /// the deck at the winch's foot).
        /// </summary>
        private static bool LowRoom(Tail t)
        {
            if (!t.BaseDeckFound) return false;
            return Vector3.Dot(t.Frame.TransformPoint(t.HookBaseLocal) - t.Frame.TransformPoint(t.BaseDeckLocal), t.Frame.up)
                - Radius(t) < AsideRoom;
        }

        // What a coil is to keep out of, gathered once a look: the drums and handles of the winches near it, each from end to
        // end and its reach, and the hanks of those hung lower.
        private struct HankRoom
        {
            public Vector3 C, X, Y, Z, H;
        }
        private static readonly List<Vector3> _drumBacks = new List<Vector3>();
        private static readonly List<Vector3> _drumFronts = new List<Vector3>();
        private static readonly List<float> _drumReach = new List<float>();
        private static readonly List<HankRoom> _lowerHanks = new List<HankRoom>();

        /// <summary>
        /// The room a coil coiled down on the deck at its winch's foot takes (FindAside, FlatFits): back behind its top and
        /// reach on along its lie, half to either side, FlatHigh high.
        /// </summary>
        private static HankRoom FlatRoom(Tail o, Vector3 up)
        {
            float r = Radius(o);
            float reach = CoilHeight * 1.08f + r * BundleRadii;
            float half = CoilHalfWidth * 1.08f + r * BundleRadii;
            float back = r * (BundleRadii + 1f);
            Vector3 spot = o.Frame.TransformPoint(o.AsideLocal);
            Vector3 lie = Vector3.ProjectOnPlane(o.Frame.TransformDirection(o.AsideWayLocal), up).normalized;
            return new HankRoom
            {
                C = spot + lie * ((reach - back) * 0.5f) + up * (FlatHigh * 0.5f - r),
                X = Vector3.Cross(up, lie),
                Y = up,
                Z = lie,
                H = new Vector3(half, FlatHigh * 0.5f, (reach + back) * 0.5f),
            };
        }

        /// <summary>Whether a hank's box (HankBoxAt) meets what GatherObstacles or GatherUpObstacles found.</summary>
        private static bool BoxInto(Vector3 c, Vector3 side, Vector3 up, Vector3 outward, Vector3 half)
        {
            for (int i = 0; i < _drumBacks.Count; i++)
                if (BoxMeetsDrum(c, side, up, outward, half, _drumBacks[i], _drumFronts[i], _drumReach[i])) return true;
            foreach (var h in _lowerHanks)
                if (BoxesMeet(c, side, up, outward, half, h.C, h.X, h.Y, h.Z, h.H)) return true;
            return false;
        }

        /// <summary>
        /// Whether a box (middle c, level axes side and outward, half sizes half) comes within radius of the line from back
        /// to front, between its ends: a drum and the circle its handles sweep. Looked at every 3 cm along the line, by the
        /// box's nearest point to it.
        /// </summary>
        private static bool BoxMeetsDrum(Vector3 c, Vector3 side, Vector3 up, Vector3 outward, Vector3 half, Vector3 back,
            Vector3 front, float radius)
        {
            Vector3 axis = front - back;
            float length = axis.magnitude;
            if (length < 1e-4f) return false;
            axis /= length;
            // Nowhere near: the box's middle further from the drum's line than the drum's reach and the box's own size.
            Vector3 toC = c - back;
            float at = Mathf.Clamp(Vector3.Dot(toC, axis), 0f, length);
            if ((toC - axis * at).magnitude > radius + half.magnitude) return false;
            // Along the axis every 3 cm, the box's nearest point to it, inside the cylinder or not.
            int n = Mathf.Clamp(Mathf.CeilToInt((length + 0.04f) / 0.03f) + 1, 3, 60);
            for (int i = 0; i < n; i++)
            {
                Vector3 a = back + axis * (-0.02f + (length + 0.04f) * i / (n - 1));
                Vector3 d = a - c;
                Vector3 q = c + side * Mathf.Clamp(Vector3.Dot(d, side), -half.x, half.x)
                    + up * Mathf.Clamp(Vector3.Dot(d, up), -half.y, half.y)
                    + outward * Mathf.Clamp(Vector3.Dot(d, outward), -half.z, half.z);
                Vector3 e = q - back;
                float along = Vector3.Dot(e, axis);
                if (along < -0.02f || along > length + 0.02f) continue;
                if ((e - axis * along).sqrMagnitude < radius * radius) return true;
            }
            return false;
        }

        /// <summary>
        /// The room a coil hung on a winch on a mast takes (HungPoints, AppendLoops), its top at hook: as wide as its loops
        /// and a little of its bundle across the axle (side), from its top down as far as its loops hang (to the deck under
        /// it at most), and from its top out along the axle as far as its bundle stands. c is its middle, half its half
        /// sizes along side, up and outward.
        /// </summary>
        private static void HankBoxAt(Tail t, Vector3 hook, out Vector3 c, out Vector3 side, out Vector3 up, out Vector3 outward,
            out Vector3 half)
        {
            up = t.Frame.up;
            side = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.SideLocal), up);
            outward = Vector3.ProjectOnPlane(t.Frame.TransformDirection(t.OutLocal), up);
            side = side.sqrMagnitude > 1e-6f ? side.normalized : Vector3.Cross(up, Vector3.forward);
            outward = outward.sqrMagnitude > 1e-6f ? outward.normalized : Vector3.Cross(side, up);
            float r = Radius(t);
            float tall = CoilHeight * 1.03f;
            // By the deck under where it hangs by itself, wherever it is moved to, so its size does not change with that.
            if (t.BaseDeckFound)
                tall = Mathf.Clamp(Vector3.Dot(hook - t.Frame.TransformPoint(t.BaseDeckLocal), up) - r, 0.05f, tall);
            float wide = CoilHalfWidth * 1.08f + r * 3f;
            float deep = r * BundleRadii + r * 2f;
            half = new Vector3(wide, tall * 0.5f, deep * 0.5f);
            c = hook - up * (tall * 0.5f) + outward * (deep * 0.5f);
        }

        /// <summary>HankBoxAt for the coil as it hangs now (HookLocal).</summary>
        private static void HankBox(Tail t, out Vector3 c, out Vector3 side, out Vector3 up, out Vector3 outward, out Vector3 half)
        {
            HankBoxAt(t, t.Frame.TransformPoint(t.HookLocal), out c, out side, out up, out outward, out half);
        }

        /// <summary>
        /// Whether two boxes (middle, axes, half sizes) meet. Both stand upright (y is the boat's up, HankBox), so they
        /// meet when their heights overlap and their level rectangles do (no gap along any of their four sides' ways).
        /// </summary>
        private static bool BoxesMeet(Vector3 c, Vector3 x, Vector3 y, Vector3 z, Vector3 h,
            Vector3 oc, Vector3 ox, Vector3 oy, Vector3 oz, Vector3 oh)
        {
            Vector3 d = oc - c;
            if (Mathf.Abs(Vector3.Dot(d, y)) > h.y + oh.y) return false;
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = i == 0 ? x : i == 1 ? z : i == 2 ? ox : oz;
                float mine = h.x * Mathf.Abs(Vector3.Dot(x, a)) + h.z * Mathf.Abs(Vector3.Dot(z, a));
                float theirs = oh.x * Mathf.Abs(Vector3.Dot(ox, a)) + oh.z * Mathf.Abs(Vector3.Dot(oz, a));
                if (Mathf.Abs(Vector3.Dot(d, a)) > mine + theirs) return false;
            }
            return true;
        }

        /// <summary>
        /// The winch across the boat from t's (on a mast of the same boat, the same mesh, at the mirror image of its place
        /// and facing the mirror image of its way, within TwinNear), or null.
        /// </summary>
        private static Tail TwinOf(Tail t)
        {
            MeshFilter filter = t.Winch.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null) return null;
            Vector3 at = MirrorX(t.RimLocal);
            Vector3 way = MirrorX(t.OutLocal).normalized;
            if (Mathf.Abs(t.RimLocal.x) * Mathf.Abs(t.Frame.lossyScale.x) < 0.05f) return null;
            foreach (var o in _tails.Values)
            {
                if (!OnMastWith(o, t)) continue;
                if ((o.RimLocal - at).sqrMagnitude * t.Frame.lossyScale.x * t.Frame.lossyScale.x > TwinNear * TwinNear) continue;
                if (Vector3.Dot(o.OutLocal.normalized, way) < 0.95f) continue;
                MeshFilter of = o.Winch.GetComponent<MeshFilter>();
                if (of != null && ReferenceEquals(of.sharedMesh, mesh)) return o;
            }
            return null;
        }

        private static Vector3 MirrorX(Vector3 v)
        {
            return new Vector3(-v.x, v.y, v.z);
        }

        /// <summary>
        /// The coils of the other winches on t's boat look again for where they lie (FindAside, at the end of this Scan or
        /// on the next). It settles: a coil goes by those hung higher than it, and two at one height by each other alike.
        /// </summary>
        private static void Recrowd(Tail t)
        {
            if (t == null || t.Frame == null) return;
            foreach (var o in _tails.Values)
                if (!ReferenceEquals(o, t) && ReferenceEquals(o.Frame, t.Frame)) o.AsideLooked = false;
        }

        /// <summary>
        /// The rope falling off a drum (from) to the top of a coil coiled down on the deck (to), at f from 0 to 1 (FallPieces
        /// steps): straight down off the drum to a knee as high over the deck as the coil's top lies out from under the
        /// drum, then curving down onto the deck and into the coil's top, so it passes under handles in front of it. With
        /// outFirst (to on the deck below a step the winch stands on), out from the drum first and down over the step's
        /// edge.
        /// </summary>
        private static Vector3 FallAt(Vector3 from, Vector3 to, Vector3 up, float f, bool outFirst = false)
        {
            if (outFirst)
            {
                // Down off a step: out from the drum first, over the step's edge, then down to the deck below it.
                Vector3 over = to + up * (Vector3.Dot(from - to, up) * 0.6f);
                return (1 - f) * (1 - f) * from + 2 * (1 - f) * f * over + f * f * to;
            }
            float drop = Mathf.Max(0f, Vector3.Dot(from - to, up));
            Vector3 corner = from - up * drop;
            float across = (to - corner).magnitude;
            float kneeUp = Mathf.Min(across, drop);
            Vector3 knee = corner + up * kneeUp;
            float straight = drop - kneeUp;
            float curved = (kneeUp + across) * 0.8f;
            float split = straight + curved > 1e-4f ? straight / (straight + curved) : 0f;
            if (f <= split && split > 0f) return Vector3.Lerp(from, knee, f / split);
            float g = split < 1f ? (f - split) / (1f - split) : 1f;
            return (1 - g) * (1 - g) * knee + 2 * (1 - g) * g * corner + g * g * to;
        }

        // How many pieces the rope falling to a coil on the deck is drawn and looked along in (FallAt).
        private const int FallPieces = 12;
        // How high a coil coiled down on the deck stands (meters: its loops over and under each other, AppendFlatCoil).
        private const float FlatHigh = 0.15f;
        // How far back from a winch's front end its handles turn (meters; the game's own have their handle bar or cross
        // within this of the end of their bounds).
        private const float HandleBand = 0.08f;

        /// <summary>
        /// Whether the rope falling from where it leaves t's drum (from) to to (FallAt) keeps out of what turns with that
        /// drum: its handles, within their reach (DrumOuter) of the axle at the drum's front end (the last HandleBand of
        /// it), in front of where the rope leaves it. Between there and the handles is only the barrel.
        /// </summary>
        private static bool FallMissesOwn(Tail t, Vector3 from, Vector3 to, Vector3 up, bool outFirst)
        {
            Vector3 back = t.Frame.TransformPoint(t.DrumBackLocal);
            Vector3 axis = t.Frame.TransformPoint(t.DrumFrontLocal) - back;
            float length = axis.magnitude;
            if (length < 1e-4f) return true;
            axis /= length;
            float leaves = Vector3.Dot(from - back, axis);
            float reach = DrumOuter(t) + Radius(t);
            for (int i = 1; i <= FallPieces; i++)
            {
                Vector3 d = FallAt(from, to, up, (float)i / FallPieces, outFirst) - back;
                float along = Vector3.Dot(d, axis);
                if (along <= leaves + 0.02f || along < length - HandleBand || along > length + 0.02f) continue;
                if ((d - axis * along).sqrMagnitude < reach * reach) return false;
            }
            return true;
        }

        /// <summary>Whether the rope falling from from to to (FallAt) meets nothing of the boat.</summary>
        private static bool DropClear(Transform visual, Transform walk, Vector3 from, Vector3 to, Vector3 up, bool outFirst)
        {
            Vector3 prev = from;
            Vector3 hit;
            for (int i = 1; i <= FallPieces; i++)
            {
                float f = (float)i / FallPieces;
                Vector3 q = FallAt(from, to, up, f, outFirst);
                Vector3 step = q - prev;
                float length = step.magnitude;
                // The last piece ends on the deck: it is looked along short of it.
                if (i == FallPieces) length -= StepHeight;
                if (length > 1e-4f && CastOnBoat(visual, walk, prev, step.normalized, length, out hit) < float.MaxValue) return false;
                prev = q;
            }
            return true;
        }

        private static readonly List<GPButtonRopeWinch> _boatWinches = new List<GPButtonRopeWinch>();

        /// <summary>
        /// Whether a coil laid at spot along lie (FindAside) keeps clear of the boat's other winches low enough to reach
        /// near the deck (_boatWinches: AsideOther from under each that is within AsideLowWinch of the deck there; one
        /// higher hangs its coil above it), of the hanks of others that hang down to near the deck, and of the coils laid
        /// beside them. The walk copy that the room is looked for on has no winches.
        /// </summary>
        private static bool AsideClear(Tail t, Vector3 spot, Vector3 lie, float back, float half, Vector3 up)
        {
            float reach = CoilHeight * 1.08f + Radius(t) * BundleRadii;
            Vector3 across = Vector3.Cross(up, lie);
            foreach (GPButtonRopeWinch w in _boatWinches)
            {
                if (w == null || ReferenceEquals(w, t.Winch)) continue;
                Vector3 d = w.transform.position - spot;
                if (Vector3.Dot(d, up) < AsideLowWinch && OutsideFlat(Vector3.ProjectOnPlane(d, up), lie, across, back, reach, half) < AsideOther)
                    return false;
                Tail o;
                if (!_tails.TryGetValue(w, out o) || !ReferenceEquals(o.Frame, t.Frame)) continue;
                if (!o.Aside)
                {
                    // A hank hanging down to near the deck there, or that will when it is hung again.
                    if (!o.HasRim) continue;
                    // Where it hangs on its winch, or one hung up its rope (FindUp), where it hangs there.
                    Vector3 oHook = o.Frame.TransformPoint(o.Up ? o.HookLocal : o.HookBaseLocal);
                    HankBoxAt(o, oHook, out Vector3 hc, out Vector3 hSide, out Vector3 hUp,
                        out Vector3 hOut, out Vector3 hHalf);
                    if (Vector3.Dot(hc - spot, up) - hHalf.y > 0.15f) continue;
                    if (OutsideFlat(Vector3.ProjectOnPlane(hc - spot, up), lie, across, back, reach, half) < hHalf.x + AsideOther) return false;
                    continue;
                }
                // Each one's middle kept out of the other's room alike, each room by its own rope, so which looked first
                // makes no difference and neither finds the other in its way the next time it looks.
                float oR = Radius(o);
                float oReach = CoilHeight * 1.08f + oR * BundleRadii;
                float oHalf = CoilHalfWidth * 1.08f + oR * BundleRadii;
                float oBack = oR * (BundleRadii + 1f);
                Vector3 oSpot = o.Frame.TransformPoint(o.AsideLocal);
                Vector3 oLie = Vector3.ProjectOnPlane(o.Frame.TransformDirection(o.AsideWayLocal), up).normalized;
                Vector3 other = oSpot + oLie * (oReach * 0.5f);
                if (OutsideFlat(other - spot, lie, across, back, reach, half) < oHalf + AsideOther) return false;
                Vector3 mine = spot + lie * (reach * 0.5f);
                if (OutsideFlat(mine - oSpot, oLie, Vector3.Cross(up, oLie), oBack, oReach, oHalf) < half + AsideOther) return false;
            }
            return true;
        }

        // How far a coil's room laid on the deck (FindAside) may reach in under the edge of its own winch's click sphere: the
        // room is wider than the rope in it by its bundle's spread. The game's own spheres reach at most about 3 cm past
        // where a coil in front of its winch starts.
        private const float OwnSphereLeeway = 0.05f;

        /// <summary>
        /// Whether a coil laid at spot along lie (FindAside) lies under its own winch's click sphere (the game's winches
        /// have a SphereCollider), looked at from above, by more than OwnSphereLeeway. Rope there is behind the winch from
        /// where a player stands, and a click on it takes the winch (AimedRope).
        /// </summary>
        private static bool UnderOwnSphere(Tail t, Vector3 spot, Vector3 lie, float back, float half, Vector3 up)
        {
            SphereCollider sphere = t.WinchCollider as SphereCollider;
            if (sphere == null || !sphere.enabled) return false;
            Transform w = sphere.transform;
            Vector3 scale = w.lossyScale;
            float r = sphere.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            Vector3 center = w.TransformPoint(sphere.center);
            float reach = CoilHeight * 1.08f + Radius(t) * BundleRadii;
            return OutsideFlat(Vector3.ProjectOnPlane(center - spot, up), lie, Vector3.Cross(up, lie), back, reach, half)
                < r - OwnSphereLeeway;
        }

        /// <summary>
        /// How far outside a flat coil's room a point at d from its top is, level: the room runs back behind the top
        /// and reach on along lie, and half to either side (across). 0 inside it.
        /// </summary>
        private static float OutsideFlat(Vector3 d, Vector3 lie, Vector3 across, float back, float reach, float half)
        {
            float along = Vector3.Dot(d, lie);
            float a = Mathf.Max(0f, Mathf.Max(-back - along, along - reach));
            float s = Mathf.Max(0f, Mathf.Abs(Vector3.Dot(d, across)) - half);
            return Mathf.Sqrt(a * a + s * s);
        }

        private static float Length(List<Vector3> pts)
        {
            float total = 0f;
            for (int i = 1; i < pts.Count; i++) total += Vector3.Distance(pts[i - 1], pts[i]);
            return total;
        }


        /// <summary>Shortens the line to meters, from its far end; the first point always stays.</summary>
        private static void Cut(List<Vector3> pts, float meters)
        {
            float walked = 0f;
            for (int i = 1; i < pts.Count; i++)
            {
                float d = Vector3.Distance(pts[i - 1], pts[i]);
                if (walked + d > meters)
                {
                    pts[i] = Vector3.Lerp(pts[i - 1], pts[i], d > 0f ? Mathf.Max(0f, meters - walked) / d : 0f);
                    pts.RemoveRange(i + 1, pts.Count - i - 1);
                    return;
                }
                walked += d;
            }
        }

        private static void Fail(string where, Exception e)
        {
            _stoodDown = true;
            _coiling = null;
            _lit = null;
            _rightKept = false;
            try
            {
                Readout(null);
            }
            catch
            {
            }
            try
            {
                foreach (var t in _tails.Values) DestroyTail(t);
                _tails.Clear();
            }
            catch { }
            Faults.LogOnce(where, e, "Rope tails are off for the rest of this session; with the winch controls on mouse, click a winch to take hold of its rope.");
        }
    }
}
