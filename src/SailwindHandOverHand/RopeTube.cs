using System.Collections.Generic;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// A round rope along a line of points: rings of as many vertices as Begin is given, turned along the line without twisting (parallel
    /// transport), facing outward, closed at both ends by a point a little past each. The texture runs along the rope by
    /// the u given for each point and once around it, as a LineRenderer lays it along and across its strip.
    /// </summary>
    internal static class RopeTube
    {
        // Rope lying or hanging about the boat, and rope in the hand or falling from it, which is seen from close by.
        internal const int DeckSides = 6;
        internal const int HandSides = 10;
        private static int _sides = DeckSides;
        // A corner's ring is stretched no further than for this cosine of half its bend (2.5 times, a bend of about 130
        // degrees), so rope doubling back on itself does not spike.
        private const float MiterLeastCos = 0.4f;

        private static readonly List<Vector3> Verts = new List<Vector3>();
        private static readonly List<Vector3> Norms = new List<Vector3>();
        private static readonly List<Vector2> Uvs = new List<Vector2>();
        private static readonly List<Color> Colors = new List<Color>();
        private static readonly List<int> Tris = new List<int>();

        internal static void Build(Mesh mesh, List<Vector3> points, List<float> us, float radius, Color color, int sides = DeckSides)
        {
            Begin(sides);
            Strip(points, us, 0, points.Count - 1, radius, color, Vector3.zero);
            End(mesh);
        }

        /// <summary>Starts a mesh of one or more ropes (Strip), made by End, each this many sides round.</summary>
        internal static void Begin(int sides = DeckSides)
        {
            _sides = Mathf.Clamp(sides, 3, 24);
            Verts.Clear();
            Norms.Clear();
            Uvs.Clear();
            Colors.Clear();
            Tris.Clear();
        }

        /// <summary>
        /// Adds the rope along points[from] to points[to] to the mesh begun, less origin. Its rings start turned by
        /// normal when it is given (another strip's last, so the two meet ring to ring), and normal is left its last.
        /// </summary>
        internal static void Strip(List<Vector3> points, List<float> us, int from, int to, float radius, Color color, Vector3 origin)
        {
            Vector3 normal = Vector3.zero;
            Strip(points, us, from, to, radius, color, origin, ref normal);
        }

        internal static void Strip(List<Vector3> points, List<float> us, int from, int to, float radius, Color color, Vector3 origin,
            ref Vector3 carried)
        {
            from = Mathf.Max(0, from);
            to = Mathf.Min(points.Count - 1, to);
            int n = to - from + 1;
            if (n < 2) return;
            int start = Verts.Count;

            Vector3 normal = carried;
            Vector3 lastTangent = Vector3.forward;
            Vector3 firstTangent = Vector3.forward;
            for (int i = 0; i < n; i++)
            {
                int at = from + i;
                Vector3 t = Tangent(points, from, n, i, lastTangent);
                lastTangent = t;
                if (i == 0) firstTangent = t;
                Turn(ref normal, t);
                Vector3 binormal = Vector3.Cross(t, normal);
                // At a bend the ring lies across the bisector of the two pieces of rope, so it is stretched in the plane
                // of the bend (a miter), or the rope would be thinner at every corner, a flat band at a sharp one.
                Vector3 miter = Vector3.zero;
                float stretch = 0f;
                if (i > 0 && i < n - 1)
                {
                    Vector3 back = points[at] - points[at - 1];
                    if (back.sqrMagnitude > 1e-12f)
                    {
                        float shorter = Mathf.Min(back.magnitude, (points[at + 1] - points[at]).magnitude);
                        back.Normalize();
                        float cos = Vector3.Dot(back, t);
                        Vector3 across = back - t * cos;
                        if (cos < 0.999f && across.sqrMagnitude > 1e-10f)
                        {
                            miter = across.normalized;
                            // No further along either piece than half the shorter one, so the ring never passes its
                            // neighbors' (rope folded back on itself in short pieces, as at the hand).
                            float sin = Mathf.Sqrt(Mathf.Max(0f, 1f - cos * cos));
                            float least = Mathf.Max(MiterLeastCos, shorter > 1e-6f ? radius * sin / (0.5f * shorter) : 1f);
                            stretch = Mathf.Max(0f, 1f / Mathf.Clamp(Mathf.Max(cos, least), 1e-3f, 1f) - 1f);
                        }
                    }
                }
                for (int k = 0; k <= _sides; k++)
                {
                    float a = k * (2f * Mathf.PI / _sides);
                    Vector3 d = normal * Mathf.Cos(a) + binormal * Mathf.Sin(a);
                    Verts.Add(points[at] - origin + (d + miter * (Vector3.Dot(d, miter) * stretch)) * radius);
                    Norms.Add(d);
                    Uvs.Add(new Vector2(us[at], (float)k / _sides));
                    Colors.Add(color);
                }
            }

            // Unity's front face is the one whose (v1 - v0) x (v2 - v0) points at the viewer. Around the ring the angle
            // grows from the normal toward the binormal (t x normal), so (a, b, c) faces outward.
            int ring = _sides + 1;
            for (int i = 0; i < n - 1; i++)
            {
                for (int k = 0; k < _sides; k++)
                {
                    int a = start + i * ring + k, b = a + 1, c = a + ring, d = c + 1;
                    Tris.Add(a);
                    Tris.Add(b);
                    Tris.Add(c);
                    Tris.Add(b);
                    Tris.Add(d);
                    Tris.Add(c);
                }
            }
            // The ends: a point past each, its triangles facing out the way the sides' do (the tip lies ahead of the last
            // ring as each next ring does).
            int first = Verts.Count;
            Verts.Add(points[from] - origin - firstTangent * (radius * 0.6f));
            Norms.Add(-firstTangent);
            Uvs.Add(new Vector2(us[from], 0.5f));
            Colors.Add(color);
            int last = Verts.Count;
            Verts.Add(points[to] - origin + lastTangent * (radius * 0.6f));
            Norms.Add(lastTangent);
            Uvs.Add(new Vector2(us[to], 0.5f));
            Colors.Add(color);
            carried = normal;
            int end = start + (n - 1) * ring;
            for (int k = 0; k < _sides; k++)
            {
                Tris.Add(start + k + 1);
                Tris.Add(start + k);
                Tris.Add(first);
                Tris.Add(end + k);
                Tris.Add(end + k + 1);
                Tris.Add(last);
            }
        }

        /// <summary>
        /// How the rings of the rope along points[from] to points[to] end up turned (Strip's normal at its last point),
        /// starting from normal (zero to start afresh), without building them.
        /// </summary>
        internal static Vector3 Carry(List<Vector3> points, int from, int to, Vector3 normal)
        {
            from = Mathf.Max(0, from);
            to = Mathf.Min(points.Count - 1, to);
            int n = to - from + 1;
            if (n < 2) return normal;
            Vector3 lastTangent = Vector3.forward;
            for (int i = 0; i < n; i++)
            {
                Vector3 t = Tangent(points, from, n, i, lastTangent);
                lastTangent = t;
                Turn(ref normal, t);
            }
            return normal;
        }

        /// <summary>The way the rope runs at its point i (of n from from), or last's when it does not move there.</summary>
        private static Vector3 Tangent(List<Vector3> points, int from, int n, int i, Vector3 last)
        {
            int at = from + i;
            if (i == 0 || i == n - 1)
            {
                Vector3 end = i == 0 ? points[at + 1] - points[at] : points[at] - points[at - 1];
                return end.sqrMagnitude > 1e-12f ? end.normalized : last;
            }
            // Between two pieces, the bisector of their directions whatever their lengths, so a ring lies evenly across
            // a corner between a short piece and a long one (Strip's miter).
            Vector3 back = points[at] - points[at - 1], on = points[at + 1] - points[at];
            bool hasBack = back.sqrMagnitude > 1e-12f, hasOn = on.sqrMagnitude > 1e-12f;
            if (!hasBack && !hasOn) return last;
            if (!hasBack) return on.normalized;
            if (!hasOn) return back.normalized;
            Vector3 t = back.normalized + on.normalized;
            // Doubling straight back: across the fold, as the piece coming in runs.
            return t.sqrMagnitude > 1e-8f ? t.normalized : back.normalized;
        }

        /// <summary>The rings' turn carried on to a point where the rope runs along t, without twisting.</summary>
        private static void Turn(ref Vector3 normal, Vector3 t)
        {
            normal -= Vector3.Dot(normal, t) * t;
            if (normal.sqrMagnitude < 1e-8f)
                normal = Vector3.Cross(t, Mathf.Abs(t.y) < 0.9f ? Vector3.up : Vector3.right);
            normal.Normalize();
        }

        /// <summary>Makes the mesh from the ropes added since Begin; empty when there are none.</summary>
        internal static void End(Mesh mesh)
        {
            mesh.Clear();
            if (Verts.Count == 0) return;
            if (Verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(Verts);
            mesh.SetNormals(Norms);
            mesh.SetUVs(0, Uvs);
            mesh.SetColors(Colors);
            mesh.SetTriangles(Tris, 0);
            mesh.RecalculateBounds();
        }
    }
}
