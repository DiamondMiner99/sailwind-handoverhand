using System.Collections.Generic;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// The rope the local player is holding, for other mods to read: Sailwind Player Model poses the body's hands on it,
    /// and through that body crewmates in Sailwind Co-op see it. Read it by reflection so this mod stays optional, for
    /// example by binding a delegate with the same signature as <see cref="TryGetHold"/>. Nothing here changes the hold.
    /// </summary>
    public static class HandOverHandApi
    {
        /// <summary>Goes up when a member's meaning changes.</summary>
        public const int Version = 5;

        /// <summary>
        /// False when no rope is held. Otherwise the winch whose rope is held; <paramref name="belay"/>, where the rope
        /// leaves the deck; <paramref name="hand"/>, where the hand holds it; <paramref name="ropeThroughHands"/>,
        /// meters of rope that have passed through the hands this session, growing as rope comes in through them and
        /// shrinking as it goes out, for driving a hand over hand stroke (a rope taken by its tail is held at one place,
        /// so walking away with it, or back toward the winch, moves none through the hands, while rope the hand moves
        /// by itself does); and <paramref name="running"/>, true while right click lets the rope out, which slides it
        /// through the hands rather than hand over hand.
        /// </summary>
        public static bool TryGetHold(out GPButtonRopeWinch winch, out Vector3 belay, out Vector3 hand, out float ropeThroughHands, out bool running)
        {
            if (!Grip.TryGetHold(out winch, out belay, out hand, out ropeThroughHands, out running)) return false;
            // The hand itself: once the rope is taut, the mod draws it stopped short of the hand.
            Vector3 itself;
            if (Grip.TryGetHand(out itself)) hand = itself;
            return true;
        }

        /// <summary>
        /// Whether the local player moves this rope with this mod now: the rope held, for as long as it is held; and the
        /// brace or sheet of the same sail that was cast off, while hauling the held one pays it out (its winch is not
        /// clicked); each for a third of a second after, for the last of the hauling. For Sailwind Co-op, which sends a
        /// rope's length only while the local player works it.
        /// </summary>
        public static bool MovesRope(RopeController rope)
        {
            return Grip.Moves(rope);
        }

        /// <summary>
        /// Meters of rope a hand moves to take this rope from one end of its range (currentLength 0) to the other (1), as
        /// this mod hauls it. For working out a crewmate's stroke from the change in the rope's length.
        /// </summary>
        public static float RopeMeters(RopeController rope)
        {
            return rope != null ? Grip.RopeMeters(rope) : 0f;
        }

        /// <summary>
        /// A crewmate holds this winch's rope with this mod, for Sailwind Player Model to call each frame it poses them on
        /// it (in LateUpdate): <paramref name="hand"/>, where their hold is (in front of their eyes, as this mod puts the
        /// local player's); <paramref name="toward"/> and <paramref name="away"/>, their two hands as posed, the one
        /// nearer the winch first; <paramref name="feet"/>, where they stand; <paramref name="holder"/>, the same object
        /// for the same crewmate every frame. True when this mod draws the rope held in those hands this frame (the
        /// caller then draws none of its own); false with the rope's tail not drawn here, held here, or held by someone
        /// else. Once not called for a couple of frames, the rope is let go of where they stood.
        /// </summary>
        public static bool ShowCrewHold(GPButtonRopeWinch winch, object holder, Vector3 hand, Vector3 toward, Vector3 away, Vector3 feet)
        {
            return Tails.ShowCrewHold(winch, holder, hand, toward, away, feet);
        }

        /// <summary>
        /// The rope the local player is coiling with right click: <paramref name="winch"/>, its winch;
        /// <paramref name="belay"/>, where the rope leaves it; <paramref name="hand"/>, where the coil is held (in front of
        /// the eyes); <paramref name="coiled"/>, meters in the coil so far, growing as it is coiled. False when not coiling.
        /// </summary>
        public static bool TryGetCoil(out GPButtonRopeWinch winch, out Vector3 belay, out Vector3 hand, out float coiled)
        {
            return Tails.TryGetCoil(out winch, out belay, out hand, out coiled);
        }

        /// <summary>
        /// A crewmate coils this winch's rope with this mod, for Sailwind Player Model to call each frame it poses them
        /// coiling (in LateUpdate): <paramref name="holding"/>, the hand the coil hangs from; <paramref name="right"/>, their
        /// right; <paramref name="feet"/>, where they stand; <paramref name="holder"/>, the same object every frame. Returns
        /// the meters in their coil when this mod draws the rope coming up into it this frame (it stops growing once all of
        /// the rope is in), below 0 when it does not. How it ends comes from their machine (SetRopeLay).
        /// </summary>
        public static float ShowCrewCoil(GPButtonRopeWinch winch, object holder, Vector3 holding, Vector3 right, Vector3 feet)
        {
            return Tails.ShowCrewCoil(winch, holder, holding, right, feet);
        }

        /// <summary>
        /// Adds to <paramref name="into"/> the winches whose rope the local player laid a new way (let go of, or coiled
        /// and hung or dropped) since last asked, now that it rests, for Sailwind Co-op to send with GetRopeLay. Rope laid
        /// by SetRopeLay, or let go of by a crewmate shown with ShowCrewHold, is not added.
        /// </summary>
        public static void TakeRopeLayChanges(List<GPButtonRopeWinch> into)
        {
            Tails.TakeLayChanges(into);
        }

        /// <summary>How the rope past this winch rests here, as bytes for SetRopeLay on another machine; null without one.</summary>
        public static byte[] GetRopeLay(GPButtonRopeWinch winch)
        {
            return Tails.RopeLay(winch);
        }

        /// <summary>
        /// Lays the rope past this winch as GetRopeLay gave it on another machine: it falls there from where it is drawn,
        /// or hangs as a coil. Ignored while it is held or coiled here, or shown held by a crewmate. True when laid.
        /// </summary>
        public static bool SetRopeLay(GPButtonRopeWinch winch, byte[] lay)
        {
            return Tails.SetRopeLay(winch, lay);
        }
    }
}
