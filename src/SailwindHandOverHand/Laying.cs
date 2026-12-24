using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailwindHandOverHand
{
    // How rope let go of lies along the deck from one place to another: round what stands in its way, over what it cannot
    // go round, and on what is under it all along.
    internal static partial class Tails
    {
        // The rope is laid in steps this long (longer for a run of more than MostLaySteps of them), each at one of
        // LayLanes places LaneWide apart to either side of the straight line, or on it.
        private const float LayStep = 0.1f;
        private const int MostLaySteps = 100;
        private const int LayLanes = 8;
        private const float LaneWide = 0.1f;
        private const int LanesAcross = LayLanes * 2 + 1;
        // What a way costs besides its length: a climb or drop of more than a step (with twice its height), something
        // standing in it, no deck under it, and each meter of it for every meter it lies off the line.
        private const float ClimbCost = 0.6f;
        private const float BlockedCost = 4f;
        private const float NoDeckCost = 1000f;
        private const float AsideCost = 0.25f;
        // The way is worked out again, with what it ran into known, at most this many times: enough to know all of the longest
        // run, since each looks along more steps round what it ran into (LayWiden: one more to either side every so many).
        private const int MostLayTries = 40;
        private const int LayWiden = 4;
        // A raised deck the run goes up to is this near the height of the run's end on it, up or down, with its sheer and
        // camber: the width that laid rope best on the stock hulls (of 0.15, 0.3 and 0.45).
        private const float RaisedDeck = 0.3f;
        // Height differences up to this between two steps are a slope or a curve of the deck, not a face to go up or down.
        private const float LayLevel = 0.03f;

        // The run being laid: from its start along the line, to either side, and up; and the boat it lies on.
        private static Transform _layVisual, _layWalk;
        private static Vector3 _layFrom, _layAlong, _layAcross, _layUp;
        private static float _layRise, _layRadius;
        private static int _laySteps;

        private static float[] _layHeights = new float[0], _layCosts = new float[0], _layBlocked = new float[0];
        private static int[] _layBack = new int[0];
        private static float[] _layWander = new float[0], _layOff = new float[0];
        private static bool[] _layLooked = new bool[0];
        private static int[] _layWay = new int[0];
        private static readonly List<Vector3> _layRope = new List<Vector3>();

        /// <summary>
        /// Adds to Path the rope fallen along the deck from from (already in it) to to. Between its ends it wanders to
        /// either side in easy curves, as slack rope lies. Where something of the boat stands in the way of that (a mast, a
        /// pump, a post) it lies round it, and what it cannot get round within its lanes (a coaming, a step) it goes up and
        /// down the faces of; it lies on the deck all along, never drawn through it or up to a single raised point.
        /// </summary>
        private static void LayTo(Tail t, Vector3 from, Vector3 to, float radius)
        {
            Vector3 up = t.Frame.up;
            // Each winch, and each fall, lies its own way.
            float phase = (t.Seed % 97) * 0.37f + (_falls++ % 13) * 1.9f;
            Vector3 flat = Vector3.ProjectOnPlane(to - from, up);
            float length = flat.magnitude;
            if (length < 0.05f)
            {
                t.Path.Add(t.Frame.InverseTransformPoint(to));
                return;
            }
            int steps = Mathf.Clamp(Mathf.CeilToInt(length / LayStep), 1, MostLaySteps);
            _laySteps = steps;
            _layFrom = from;
            _layAlong = flat / steps;
            _layAcross = Vector3.Cross(up, flat / length);
            _layUp = up;
            _layRise = Vector3.Dot(to - from, up);
            _layRadius = radius;
            Room(ref _layWander, steps + 1);
            Room(ref _layOff, steps + 1);
            for (int k = 0; k <= steps; k++)
            {
                float f = (float)k / steps, along = f * length;
                _layWander[k] = _layOff[k] = k == 0 || k == steps ? 0f : WanderMeters * Mathf.Sin(Mathf.PI * f)
                    * (0.65f * Mathf.Sin(along * 2.7f + phase) + 0.35f * Mathf.Sin(along * 4.3f + phase * 1.7f));
            }
            _layRope.Clear();
            // On the boat's deck, found from aboard or not.
            if (!DeckSpace(t, out _layVisual, out _layWalk))
            {
                // Nothing to look on: along the line, as it wanders.
                for (int k = 1; k < steps; k++) _layRope.Add(LayPlace(k, _layOff[k]) + up * (_layRise * k / steps));
            }
            else
            {
                if (!LiesFreely()) FindLayWay();
                Vector3 last = from;
                for (int k = 1; k <= steps; k++)
                {
                    Vector3 q = to;
                    // Nothing under it there (a gap, a hatch open to below): straight on over it.
                    if (k < steps && !LayPoint(k, _layOff[k], out q)) continue;
                    LayBetween(_layRope, last, q, true);
                    if (k < steps) _layRope.Add(q);
                    last = q;
                }
            }
            for (int i = 0; i < _layRope.Count; i++) t.Path.Add(t.Frame.InverseTransformPoint(_layRope[i]));
            t.Path.Add(t.Frame.InverseTransformPoint(to));
        }

        private static void Room<T>(ref T[] array, int size)
        {
            if (array.Length < size) array = new T[size];
        }

        /// <summary>Step k of the run, off to the side of its line, at the height of its start.</summary>
        private static Vector3 LayPlace(int k, float off)
        {
            return _layFrom + _layAlong * k + _layAcross * off;
        }

        /// <summary>
        /// Rope lying on the deck at step k, off to the side: its height above the run's start, or NaN with nothing under
        /// it. The run's own ends are where they are.
        /// </summary>
        private static float LayHeight(int k, float off)
        {
            if (k <= 0) return 0f;
            if (k >= _laySteps) return _layRise;
            Vector3 place = LayPlace(k, off);
            float line = _layRise * k / _laySteps, higher = Mathf.Max(0f, _layRise);
            float height;
            // Up on the higher end's deck, where that is too far above the line between the ends to be found from it; only
            // about that deck's height, so what stands or hangs higher or lower over the lower one is not taken for it.
            if (higher - line > 0.5f - RaisedDeck && LayLook(place, higher + RaisedDeck, higher - RaisedDeck, out height)) return height;
            return LayLook(place, line + 0.5f, Mathf.Min(0f, _layRise) - 1f, out height) ? height : float.NaN;
        }

        /// <summary>Rope on what is under place between two heights above the run's start.</summary>
        private static bool LayLook(Vector3 place, float top, float low, out float height)
        {
            Vector3 hit;
            float d = CastOnBoat(_layVisual, _layWalk, place + _layUp * top, -_layUp, top - low, out hit);
            height = top - d + _layRadius;
            return d < float.MaxValue;
        }

        private static bool LayPoint(int k, float off, out Vector3 point)
        {
            float height = LayHeight(k, off);
            point = LayPlace(k, off);
            if (float.IsNaN(height)) return false;
            point += _layUp * height;
            return true;
        }

        /// <summary>Whether nothing stands between two places on the deck, looked at a step above the higher of them.</summary>
        private static bool LayClear(Vector3 a, Vector3 b)
        {
            float rise = Vector3.Dot(b - a, _layUp);
            Vector3 way = b - a - _layUp * rise;
            float length = way.magnitude;
            if (length < 1e-4f) return true;
            Vector3 hit;
            return CastOnBoat(_layVisual, _layWalk, a + _layUp * (Mathf.Max(0f, rise) + StepHeight), way / length, length + _layRadius, out hit)
                == float.MaxValue;
        }

        /// <summary>Whether the run lies as it wanders, with deck all along, no more than a step up or down, and nothing in the way.</summary>
        private static bool LiesFreely()
        {
            Vector3 last = _layFrom;
            for (int k = 1; k <= _laySteps; k++)
            {
                Vector3 q;
                if (!LayPoint(k, _layOff[k], out q) || Mathf.Abs(Vector3.Dot(q - last, _layUp)) > StepHeight || !LayClear(last, q)) return false;
                last = q;
            }
            return true;
        }

        /// <summary>
        /// Finds the easiest way along the run (_layOff): over its steps and lanes, the one of least length, climbing, and
        /// straying from how the rope would wander. What stands in the way is looked for only along the ways it tries, and
        /// the way is found again round it.
        /// </summary>
        private static void FindLayWay()
        {
            int steps = _laySteps;
            Room(ref _layHeights, (steps + 1) * LanesAcross);
            Room(ref _layCosts, (steps + 1) * LanesAcross);
            Room(ref _layBack, (steps + 1) * LanesAcross);
            Room(ref _layBlocked, steps * LanesAcross * 3);
            Room(ref _layLooked, steps);
            Room(ref _layWay, steps + 1);
            Array.Clear(_layBlocked, 0, steps * LanesAcross * 3);
            Array.Clear(_layLooked, 0, steps);
            for (int k = 0; k <= steps; k++)
                for (int j = 0; j < LanesAcross; j++)
                    _layHeights[k * LanesAcross + j] = (k == 0 || k == steps) && j != LayLanes ? float.NaN : LayHeight(k, Lane(j));
            float step = _layAlong.magnitude;
            for (int tries = 0; tries < MostLayTries; tries++)
            {
                for (int j = 0; j < LanesAcross; j++) _layCosts[j] = j == LayLanes ? 0f : float.MaxValue;
                for (int k = 1; k <= steps; k++)
                {
                    for (int j = 0; j < LanesAcross; j++)
                    {
                        float best = float.MaxValue;
                        int from = LayLanes;
                        float height = _layHeights[k * LanesAcross + j];
                        for (int m = -1; m <= 1; m++)
                        {
                            int i = j - m;
                            if (i < 0 || i >= LanesAcross) continue;
                            float cost = _layCosts[(k - 1) * LanesAcross + i];
                            if (cost == float.MaxValue) continue;
                            float climb = Mathf.Abs(height - _layHeights[(k - 1) * LanesAcross + i]);
                            if (float.IsNaN(climb)) cost += NoDeckCost;
                            else
                            {
                                cost += climb;
                                if (climb > StepHeight) cost += ClimbCost + 2f * climb;
                            }
                            cost += Mathf.Sqrt(step * step + m * m * LaneWide * LaneWide)
                                + AsideCost * step * Mathf.Abs(Lane(j) - _layWander[k])
                                + _layBlocked[((k - 1) * LanesAcross + i) * 3 + m + 1];
                            if (cost < best)
                            {
                                best = cost;
                                from = i;
                            }
                        }
                        _layCosts[k * LanesAcross + j] = best;
                        _layBack[k * LanesAcross + j] = from;
                    }
                }
                _layWay[steps] = LayLanes;
                for (int k = steps; k > 0; k--) _layWay[k - 1] = _layBack[k * LanesAcross + _layWay[k]];
                bool ran = false;
                int wide = tries / LayWiden;
                for (int k = 0; k < steps; k++)
                {
                    if (_layLooked[k] || LaneClear(k, _layWay[k], _layWay[k + 1])) continue;
                    // Ran into something here: every way on from this step is looked along, and from more of the steps round
                    // it the longer the way keeps running into things (a deckhouse's side).
                    ran = true;
                    for (int n = Mathf.Max(0, k - wide); n <= Mathf.Min(steps - 1, k + wide); n++) LookAlongLanes(n);
                }
                // Clear all along, but for what no way gets round.
                if (!ran) break;
            }
            for (int k = 0; k <= steps; k++) _layOff[k] = k == 0 || k == steps ? 0f : Lane(_layWay[k]);
            // Eased from its lanes into curves, where the deck is as level and as clear there.
            for (int pass = 0; pass < 3; pass++)
            {
                for (int k = 1; k < steps; k++)
                {
                    float eased = (_layOff[k - 1] + 2f * _layOff[k] + _layOff[k + 1]) * 0.25f;
                    if (Mathf.Abs(eased - _layOff[k]) < 0.002f) continue;
                    Vector3 was, now, before, after;
                    if (!LayPoint(k, _layOff[k], out was) || !LayPoint(k, eased, out now)
                        || Mathf.Abs(Vector3.Dot(now - was, _layUp)) > 0.02f
                        || !LayPoint(k - 1, _layOff[k - 1], out before) || !LayPoint(k + 1, _layOff[k + 1], out after)
                        || !LayClear(before, now) || !LayClear(now, after)) continue;
                    _layOff[k] = eased;
                }
            }
        }

        /// <summary>Looks along every way on from step k for what stands in it (_layBlocked), once a run.</summary>
        private static void LookAlongLanes(int k)
        {
            if (_layLooked[k]) return;
            _layLooked[k] = true;
            for (int j = 0; j < LanesAcross; j++)
                for (int m = -1; m <= 1; m++)
                    if (j + m >= 0 && j + m < LanesAcross && !LaneClear(k, j, j + m))
                        _layBlocked[(k * LanesAcross + j) * 3 + m + 1] = BlockedCost;
        }

        private static float Lane(int j)
        {
            return (j - LayLanes) * LaneWide;
        }

        /// <summary>Whether nothing stands between step k in lane i and the next step in lane j; so too where there is no deck.</summary>
        private static bool LaneClear(int k, int i, int j)
        {
            float a = _layHeights[k * LanesAcross + i], b = _layHeights[(k + 1) * LanesAcross + j];
            if (float.IsNaN(a) || float.IsNaN(b)) return true;
            return LayClear(LayPlace(k, Lane(i)) + _layUp * a, LayPlace(k + 1, Lane(j)) + _layUp * b);
        }

        /// <summary>
        /// Adds what rope lying from a to b (neither added) needs between them to lie on the deck: a strip it lies over in
        /// the middle (middle), and, where one is higher than the other, the face between them, up or down it a rope's
        /// radius off.
        /// </summary>
        private static void LayBetween(List<Vector3> pts, Vector3 a, Vector3 b, bool middle)
        {
            float rise = Vector3.Dot(b - a, _layUp);
            Vector3 at;
            if (Mathf.Abs(rise) <= LayLevel)
            {
                Vector3 mid = (a + b) * 0.5f;
                if (!middle || !LayFloor(mid, a, rise, out at) || Vector3.Dot(at - mid, _layUp) <= 0.012f) return;
                LayBetween(pts, a, at, false);
                pts.Add(at);
                LayBetween(pts, at, b, false);
                return;
            }
            // Where between them the height changes.
            Vector3 near = a, far = b;
            for (int i = 0; i < 5; i++)
            {
                if (!LayFloor((near + far) * 0.5f, a, rise, out at)) return;
                float height = Vector3.Dot(at - a, _layUp), low = Mathf.Min(0f, rise);
                if (height < low)
                {
                    // Over a gap between the two (by a coaming, between two planks): the rope does not go down into it.
                    at += _layUp * (low - height);
                    height = low;
                }
                if (Mathf.Abs(height - Vector3.Dot(near - a, _layUp)) < Mathf.Abs(height - Vector3.Dot(far - a, _layUp))) near = at;
                else far = at;
            }
            float face = Vector3.Dot(far - near, _layUp);
            // A slope: straight along it.
            if (Mathf.Abs(face) <= LayLevel) return;
            Vector3 way = b - a - _layUp * rise;
            way = way.sqrMagnitude > 1e-8f ? way.normalized : Vector3.zero;
            // No further off it than the rope lies from it, so it does not double back.
            if (face > 0f)
            {
                Vector3 foot = near - way * Mathf.Min(_layRadius, Mathf.Max(0f, Vector3.Dot(near - a, way)));
                pts.Add(foot);
                pts.Add(foot + _layUp * face);
            }
            else
            {
                Vector3 foot = far + way * Mathf.Min(_layRadius, Mathf.Max(0f, Vector3.Dot(b - far, way)));
                pts.Add(foot - _layUp * face);
                pts.Add(foot);
            }
        }

        /// <summary>
        /// Rope on the deck at p, between a and a place rise above it: looked for from a step above the higher, so what is
        /// overhead (a slanting brace) is not taken for deck.
        /// </summary>
        private static bool LayFloor(Vector3 p, Vector3 a, float rise, out Vector3 floor)
        {
            float top = Mathf.Max(0f, rise) + StepHeight, low = Mathf.Min(0f, rise) - 0.6f;
            Vector3 from = p + _layUp * (top - Vector3.Dot(p - a, _layUp));
            bool found = CastOnBoat(_layVisual, _layWalk, from, -_layUp, top - low, out floor) < float.MaxValue;
            floor += _layUp * _layRadius;
            return found;
        }
    }
}
