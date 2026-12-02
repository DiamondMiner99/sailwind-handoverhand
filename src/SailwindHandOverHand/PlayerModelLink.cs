using System;
using System.Reflection;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// What Sailwind Player Model says, read by reflection, so without Player Model, or with one that does not say it,
    /// there is nothing: whether its third person follow view is up (that view runs on the game's ship camera, which
    /// otherwise ends a hold, so a rope taken in first person can be kept and hauled from there), and where its body's
    /// hands hold the rope, so the rope is drawn through them.
    /// </summary>
    internal static class PlayerModelLink
    {
        private delegate bool HandsReader(out Vector3 toward, out Vector3 away);
        private static HandsReader _coilHands;

        private static bool _looked;
        private static Func<bool> _following;
        private static HandsReader _hands;

        private static void Look()
        {
            if (_looked) return;
            _looked = true;
            try
            {
                // Through its plugin, not by name over every loaded type, which is slow and logs a warning without it.
                BepInEx.PluginInfo info;
                Type type = BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("com.diamondminer99.playermodel", out info)
                    && info != null && info.Instance != null
                    ? info.Instance.GetType().Assembly.GetType("SailwindPlayerModel.PlayerModel", false) : null;
                if (type == null) return;
                // Each on its own, so one that cannot be read does not lose the other.
                try
                {
                    PropertyInfo property = type.GetProperty("FollowCameraActive", BindingFlags.Public | BindingFlags.Static);
                    MethodInfo getter = property != null && property.PropertyType == typeof(bool) ? property.GetGetMethod() : null;
                    if (getter != null) _following = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter);
                }
                catch (Exception e)
                {
                    _following = null;
                    Faults.LogOnce("finding Player Model's follow view", e);
                }
                try
                {
                    Type byRef = typeof(Vector3).MakeByRefType();
                    MethodInfo hands = type.GetMethod("TryGetHaulHands", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { byRef, byRef }, null);
                    if (hands != null && hands.ReturnType == typeof(bool))
                        _hands = (HandsReader)Delegate.CreateDelegate(typeof(HandsReader), hands, false);
                }
                catch (Exception e)
                {
                    _hands = null;
                    Faults.LogOnce("finding Player Model's hands", e);
                }
                try
                {
                    Type byRef = typeof(Vector3).MakeByRefType();
                    MethodInfo coil = type.GetMethod("TryGetCoilHands", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { byRef, byRef }, null);
                    if (coil != null && coil.ReturnType == typeof(bool))
                        _coilHands = (HandsReader)Delegate.CreateDelegate(typeof(HandsReader), coil, false);
                }
                catch (Exception e)
                {
                    _coilHands = null;
                    Faults.LogOnce("finding Player Model's coiling hands", e);
                }
            }
            catch (Exception e)
            {
                Faults.LogOnce("finding Player Model", e);
            }
        }

        internal static bool Following()
        {
            Look();
            if (_following == null) return false;
            try
            {
                return _following();
            }
            catch (Exception e)
            {
                _following = null;
                Faults.LogOnce("reading Player Model's follow view", e);
                return false;
            }
        }

        /// <summary>
        /// The hand Player Model's body holds the coil in this frame, as posed, while it is shown coiling. False otherwise.
        /// </summary>
        internal static bool TryGetCoilHand(out Vector3 holding)
        {
            holding = Vector3.zero;
            Look();
            if (_coilHands == null) return false;
            try
            {
                Vector3 gathering;
                return _coilHands(out holding, out gathering);
            }
            catch (Exception e)
            {
                _coilHands = null;
                Faults.LogOnce("reading Player Model's coiling hands", e);
                return false;
            }
        }

        /// <summary>
        /// Where Player Model's body holds the rope this frame, as posed: toward, the hand nearer the winch, and away, the
        /// other. False unless its body is shown (the follow view) hauling the rope held.
        /// </summary>
        internal static bool TryGetHands(out Vector3 toward, out Vector3 away)
        {
            toward = away = Vector3.zero;
            Look();
            if (_hands == null) return false;
            try
            {
                return _hands(out toward, out away);
            }
            catch (Exception e)
            {
                _hands = null;
                Faults.LogOnce("reading Player Model's hands", e);
                return false;
            }
        }
    }
}
