using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// The private parts of GPButtonRopeWinch this mod reads and writes, resolved once at load. If any of them is
    /// missing (a game update renamed it), nothing is patched and every winch keeps its stock controls.
    /// </summary>
    internal static class WinchAccess
    {
        // Stock input units: positive pulls the rope in, negative eases it. UpdateAudio reads it for volume and pitch,
        // and the stock input chain keeps whatever is left in it, so it must be zero whenever a grip ends.
        internal static AccessTools.FieldRef<GPButtonRopeWinch, float> CurrentInput;
        // The winch's last seen wheel angle. GetRotationDelta turns the change since then into rope, so it is rewritten
        // after every wheel turn this mod makes or the next stock interaction would jump the rope.
        internal static AccessTools.FieldRef<GPButtonRopeWinch, float> LastAngle;
        internal static AccessTools.FieldRef<GPButtonRopeWinch, PurchasableBoat> Boat;
        internal static AccessTools.FieldRef<GPButtonRopeWinch, LineRenderer> RopeEffect;

        internal static MethodInfo UpdateAudioMethod;
        internal static MethodInfo UpdateMaterialMethod;
        internal static Action<GPButtonRopeWinch> UpdateAudio;
        internal static Action<GPButtonRopeWinch> UpdateMaterial;

        internal static bool Bind()
        {
            try
            {
                CurrentInput = Field<float>("currentInput");
                LastAngle = Field<float>("lastAngle");
                Boat = Field<PurchasableBoat>("boat");
                RopeEffect = Field<LineRenderer>("ropeEffect");

                UpdateAudioMethod = AccessTools.DeclaredMethod(typeof(GPButtonRopeWinch), "UpdateAudio", Type.EmptyTypes);
                UpdateMaterialMethod = AccessTools.DeclaredMethod(typeof(GPButtonRopeWinch), "UpdateMaterial", Type.EmptyTypes);
                if (UpdateAudioMethod == null || UpdateMaterialMethod == null)
                {
                    Plugin.Log.LogWarning("Could not find the winch's sound and rope texture methods.");
                    return false;
                }
                // Open instance delegates over the cached MethodInfo: a plain call each frame, and an exception inside
                // comes out as itself rather than wrapped in TargetInvocationException.
                UpdateAudio = (Action<GPButtonRopeWinch>)Delegate.CreateDelegate(typeof(Action<GPButtonRopeWinch>), UpdateAudioMethod);
                UpdateMaterial = (Action<GPButtonRopeWinch>)Delegate.CreateDelegate(typeof(Action<GPButtonRopeWinch>), UpdateMaterialMethod);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not reach the winch's private state: " + e.Message);
                return false;
            }
        }

        private static AccessTools.FieldRef<GPButtonRopeWinch, T> Field<T>(string name)
        {
            FieldInfo field = AccessTools.DeclaredField(typeof(GPButtonRopeWinch), name);
            if (field == null || field.FieldType != typeof(T) || field.IsStatic)
                throw new MissingFieldException(nameof(GPButtonRopeWinch), name);
            return AccessTools.FieldRefAccess<GPButtonRopeWinch, T>(field);
        }

        /// <summary>The stock winch only turns on a purchased boat (ApplyRotation), so this mod only takes hold there.</summary>
        internal static bool Purchased(GPButtonRopeWinch winch)
        {
            PurchasableBoat boat = Boat(winch);
            return boat != null && boat.isPurchased();
        }

        /// <summary>
        /// How fast the stock winch moves its rope at full input (50), in rope length per second. ApplyRotation turns the
        /// wheel input * deltaTime * 1.4 * rotationSpeed * 0.75 degrees a frame and DeltaToLength takes 1/360/gearRatio of
        /// that off the rope. With the defaults (rotationSpeed 10, gearRatio 5) that is 0.29 a second, end to end in 3.4 s.
        /// </summary>
        internal static float StockTopRate(GPButtonRopeWinch winch)
        {
            float speed = winch.rotationSpeed > 0f ? winch.rotationSpeed : 10f;
            return 50f * 1.4f * speed * 0.75f / 360f / GearRatio(winch);
        }

        internal static float GearRatio(GPButtonRopeWinch winch)
        {
            return winch.gearRatio > 0f ? winch.gearRatio : 5f;
        }
    }
}
