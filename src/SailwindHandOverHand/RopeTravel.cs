using System.Collections.Generic;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// How many meters of rope take a rope from one end of its range (currentLength 0) to the other (1). Rope moved by the
    /// mouse is divided by this, so a stroke on a big sail moves it less of its range than the same stroke on a small one.
    ///
    /// Sheets and braces: the arc the rope's attachment sweeps about the sail's hinge axis across the angles the rope's
    /// currentLength spans (see each controller's UpdateLimits, LengthToLimits or LengthToLimit). Reef ropes: the
    /// sail's height on its mast, Sail.GetScaledHeight, which the shipyard uses for the same thing and which does not
    /// change as the sail is furled. Anything else, or missing geometry, gets FallbackMeters.
    /// </summary>
    internal static class RopeTravel
    {
        internal const float MinMeters = 2f;
        internal const float MaxMeters = 20f;
        internal const float FallbackMeters = 8f;

        // Above this many entries, entries for destroyed ropes (sold or rebuilt boats) are dropped.
        private const int PruneAbove = 128;

        private struct Entry
        {
            public Sail Sail;
            public Transform Attachment;
            public float SweepDegrees;
            public float Height;
            public float Meters;
        }

        private static readonly Dictionary<RopeController, Entry> Cache = new Dictionary<RopeController, Entry>();
        private static readonly List<RopeController> Dead = new List<RopeController>();

        internal static float Meters(RopeController rope)
        {
            Sail sail = Describe(rope, out HingeJoint hinge, out float sweepDegrees);
            RopeEffect effect = rope.GetComponent<RopeEffect>();
            Transform attachment = effect != null ? effect.attachment : null;
            float height = sail != null ? sail.GetScaledHeight() : 0f;

            // A rope can be moved to a different sail or attachment, and a sail resized or given new limits, by the
            // shipyard or a mod, so the cache entry has to match all of them.
            if (Cache.TryGetValue(rope, out Entry entry)
                && ReferenceEquals(entry.Sail, sail)
                && ReferenceEquals(entry.Attachment, attachment)
                && entry.SweepDegrees == sweepDegrees
                && entry.Height == height)
                return entry.Meters;

            float measured = Measure(rope, hinge, sweepDegrees, attachment, height);
            float meters = measured;
            if (float.IsNaN(meters) || float.IsInfinity(meters) || meters <= 0f) meters = FallbackMeters;
            meters = Mathf.Clamp(meters, MinMeters, MaxMeters);

            if (Cache.Count >= PruneAbove) Prune();
            Cache[rope] = new Entry { Sail = sail, Attachment = attachment, SweepDegrees = sweepDegrees, Height = height, Meters = meters };
            Plugin.Log.LogInfo(rope.name + " (" + rope.GetType().Name + "): " + meters.ToString("0.0") + " m of travel"
                + (meters != measured ? " (measured " + measured.ToString("0.0") + ")" : "") + ".");
            return meters;
        }

        /// <summary>The sail a rope works, the hinge it swings on, and the angle its currentLength spans, in degrees.</summary>
        private static Sail Describe(RopeController rope, out HingeJoint hinge, out float sweepDegrees)
        {
            hinge = null;
            sweepDegrees = 0f;
            Sail sail = null;

            if (rope is RopeControllerSailReef reef)
            {
                return reef.sail;
            }
            if (rope is RopeControllerSailAngle sheet)
            {
                hinge = sheet.sailHinge;
                sail = hinge != null ? hinge.GetComponent<Sail>() : null;
                if (sail != null)
                {
                    // limitBoth: both limits open out from the closest angle, so the rope spans the wider side.
                    sweepDegrees = sheet.limitBoth
                        ? Mathf.Max(Mathf.Abs(sail.maxAngle - sheet.limitBothClosestAngle), Mathf.Abs(sail.minAngle - sheet.limitBothClosestAngle))
                        : Mathf.Abs(sail.maxAngle - sail.minAngle);
                }
            }
            else if (rope is RopeControllerSailAngleJib jib)
            {
                hinge = jib.jibAngleMaster != null ? jib.jibAngleMaster.sailHinge : null;
                sail = hinge != null ? hinge.GetComponent<Sail>() : null;
                if (sail != null)
                {
                    // LengthToLimits opens both limits out from closestAngle.
                    sweepDegrees = Mathf.Max(Mathf.Abs(sail.maxAngle - jib.closestAngle), Mathf.Abs(sail.minAngle - jib.closestAngle));
                }
            }
            else if (rope is RopeControllerSailAngleSquare brace)
            {
                hinge = brace.squareAngleMaster != null ? brace.squareAngleMaster.GetHinge() : null;
                sail = hinge != null ? hinge.GetComponent<Sail>() : null;
                if (sail != null) sweepDegrees = Mathf.Abs(sail.maxAngle - sail.minAngle);
            }
            return sail;
        }

        private static float Measure(RopeController rope, HingeJoint hinge, float sweepDegrees, Transform attachment, float height)
        {
            if (rope is RopeControllerSailReef)
                return height;

            if (hinge == null || attachment == null || sweepDegrees <= 0f) return 0f;
            Vector3 axis = hinge.transform.TransformDirection(hinge.axis);
            if (axis.sqrMagnitude < 1e-8f) return 0f;
            axis.Normalize();
            Vector3 pivot = hinge.transform.TransformPoint(hinge.anchor);
            float radius = Vector3.ProjectOnPlane(attachment.position - pivot, axis).magnitude;
            return radius * sweepDegrees * Mathf.Deg2Rad;
        }

        /// <summary>The shipyard resizes and swaps sails without changing which objects a rope points at.</summary>
        internal static void Tick()
        {
            if (GameState.currentShipyard != null && Cache.Count > 0) Cache.Clear();
        }

        internal static void Clear()
        {
            Cache.Clear();
        }

        private static void Prune()
        {
            Dead.Clear();
            foreach (RopeController key in Cache.Keys)
                if (key == null) Dead.Add(key);
            foreach (RopeController key in Dead) Cache.Remove(key);
            Dead.Clear();
        }
    }
}
