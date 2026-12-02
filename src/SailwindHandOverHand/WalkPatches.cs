using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// Slows the player walking away from the winch with a rope taken by its tail that is taut and coming in, by its load
    /// (Grip.WalkSlowing). Each frame the game's player controller adds the player's way to MoveThrottle
    /// (OVRPlayerController.UpdateMovement) and moves them by it after damping; of what it adds, the part away from the
    /// winch is cut to that share, so walking or running away settles at that share of its speed while walking toward the
    /// winch or across is not slowed. Looked up by name, so a game that changes it leaves walking alone.
    /// </summary>
    internal static class WalkPatches
    {
        private static bool _faulted;
        /// <summary>The walk is slowed (the patch is in and has not faulted); rope pulled in standing goes by the load only then.</summary>
        internal static bool Working => _installed && !_faulted;
        private static bool _installed;
        // The controller's own speeds, for how fast the player runs (RunSpeed); looked up with the patch.
        private static FieldInfo _acceleration, _damping, _simulationRate, _moveScaleMultiplier;
        private static object _controller;
        // Without the controller's speeds: the game's own defaults give about this (meters a second).
        private const float RunFallback = 3.6f;

        internal static void Install(Harmony harmony)
        {
            try
            {
                Type type = AccessTools.TypeByName("OVRPlayerController");
                MethodInfo update = type != null ? AccessTools.DeclaredMethod(type, "UpdateMovement", Type.EmptyTypes) : null;
                FieldInfo throttle = type != null ? AccessTools.Field(type, "MoveThrottle") : null;
                if (update == null || throttle == null || throttle.FieldType != typeof(Vector3))
                {
                    Plugin.Log.LogWarning("Could not find the player's movement: walking with a rope is not slowed by its load.");
                    return;
                }
                _acceleration = FloatField(type, "Acceleration");
                _damping = FloatField(type, "Damping");
                _simulationRate = FloatField(type, "SimulationRate");
                _moveScaleMultiplier = FloatField(type, "MoveScaleMultiplier");
                harmony.Patch(update, prefix: new HarmonyMethod(typeof(WalkPatches), nameof(MovePrefix)),
                    postfix: new HarmonyMethod(typeof(WalkPatches), nameof(MovePostfix)));
                _installed = true;
            }
            catch (Exception e)
            {
                _faulted = true;
                Faults.LogOnce("slowing the walk with a rope", e);
            }
        }

        private static FieldInfo FloatField(Type type, string name)
        {
            FieldInfo field = AccessTools.Field(type, name);
            return field != null && field.FieldType == typeof(float) ? field : null;
        }

        private static void MovePrefix(object __instance, Vector3 ___MoveThrottle, out Vector3 __state)
        {
            __state = ___MoveThrottle;
            _controller = __instance;
        }

        private static void MovePostfix(ref Vector3 ___MoveThrottle, Vector3 __state)
        {
            if (_faulted) return;
            try
            {
                float share;
                Vector3 away;
                if (!Grip.WalkSlowing(out share, out away)) return;
                float outward = Vector3.Dot(___MoveThrottle - __state, away);
                if (outward <= 0f) return;
                ___MoveThrottle -= away * (outward * (1f - share));
            }
            catch (Exception e)
            {
                _faulted = true;
                Faults.LogOnce("slowing the walk with a rope", e);
            }
        }

        /// <summary>
        /// How fast the player runs forward on the level (meters a second), from the controller's own speeds: each frame it
        /// adds Acceleration x 0.1 x MoveScaleMultiplier (x 1.8 running) a step and damps by Damping, so it settles at
        /// 0.18 x Acceleration x SimulationRate x MoveScaleMultiplier / Damping. RunFallback when they cannot be read.
        /// </summary>
        internal static float RunSpeed()
        {
            try
            {
                object c = _controller;
                if (c == null || _acceleration == null || _damping == null || _simulationRate == null) return RunFallback;
                float acceleration = (float)_acceleration.GetValue(c);
                float damping = (float)_damping.GetValue(c);
                float rate = (float)_simulationRate.GetValue(c);
                float scale = _moveScaleMultiplier != null ? (float)_moveScaleMultiplier.GetValue(c) : 1f;
                float speed = damping > 1e-4f ? 0.18f * acceleration * rate * scale / damping : RunFallback;
                if (float.IsNaN(speed) || float.IsInfinity(speed)) return RunFallback;
                return Mathf.Clamp(speed, 1f, 15f);
            }
            catch
            {
                return RunFallback;
            }
        }
    }
}
