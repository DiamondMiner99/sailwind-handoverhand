using System.Collections.Generic;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// Rope that swings, for the eye only: the rope hanging from the hand (Chain) and coils hanging free (Pendulum).
    /// Both are kept in the boat's Space, turned with it but not scaled, so the boat rolling turns gravity there, which
    /// is what swings them as it rolls, and the boat sailing on, or the world being moved back to the origin, does
    /// nothing to them. Hung coils swing on any boat in view; rope hanging from the hand swings only with the player
    /// aboard its own boat (Tails.SwingsHere). The hand moving, or the player walking, moves the top of what
    /// hangs from it, and the rest follows a moment later. The apparent wind (the wind less the boat's own speed, as the
    /// sails feel it) pushes them a little, in gusts. Rope that comes to the deck stops there and stays until the rope
    /// pulls it on. Nothing here is saved or sent anywhere.
    /// </summary>
    internal static class Swing
    {
        // A hanging rope is this many links.
        internal const int Links = 12;
        private const int Iterations = 16;
        // Hanging rope is this much longer than the curve it starts from, so it has slack to swing with.
        internal const float Slack = 1.08f;
        // Of a link's speed, what is left after a second (as exp(-rate)).
        private const float RopeDamping = 0.8f;
        private const float CoilDamping = 1.2f;
        // The wind's push for each (m/s) squared of apparent wind, and the most it pushes (m/s^2, gusts and all): on a rope,
        // about 8 degrees out of hanging straight at 15 m/s and 12 at the most; on a coil (heavier for its size) half that.
        internal const float RopeWind = 0.006f;
        internal const float RopeWindMost = 2f;
        internal const float CoilWind = 0.003f;
        internal const float CoilWindMost = 1f;
        // No wind pushes harder than this much of it (m/s).
        private const float MostWind = 25f;
        // Steps are no longer than this (seconds), and a frame is no longer than MostFrame.
        private const float LongestStep = 1f / 60f;
        private const float MostFrame = 0.05f;
        // A hanging end coming to lie at its spot on the deck (Chain, pinned) gets there at this speed (m/s), not at once.
        private const float SettleSpeed = 1.5f;
        // A spot that moves further than this in a frame (meters), and faster than FastestWalk (m/s), jumped, and the end
        // settles to it the same way.
        private const float SpotJump = 0.05f;
        private const float FastestWalk = 6f;
        // This many frames in a row gone wrong (not a number) is a fault, and the swinging stops.
        private const int MostBadFrames = 30;
        // A top moving this far in a frame (meters) is carried there, swing and all, rather than pulling the rope after it.
        private const float MostJump = 1f;

        /// <summary>
        /// What a link of hanging rope at world comes down on, raised by the rope's radius (in the world); false for
        /// nothing (over the side, the water).
        /// </summary>
        internal delegate bool FloorAt(Vector3 world, out Vector3 floor);

        /// <summary>Where swinging rope is kept: the boat's space, turned with it but not scaled.</summary>
        internal struct Space
        {
            public Vector3 Origin;
            public Quaternion Turn;

            internal static Space Of(Transform frame)
            {
                return new Space { Origin = frame.position, Turn = frame.rotation };
            }

            internal Vector3 ToSim(Vector3 world)
            {
                return Quaternion.Inverse(Turn) * (world - Origin);
            }

            internal Vector3 ToWorld(Vector3 sim)
            {
                return Origin + Turn * sim;
            }

            /// <summary>A turn in this space, in the world.</summary>
            internal Quaternion ToWorld(Quaternion turn)
            {
                return Turn * turn * Quaternion.Inverse(Turn);
            }

            /// <summary>Gravity here: straight down the mast with the boat upright, turned as it heels and rolls.</summary>
            internal Vector3 Gravity()
            {
                return Quaternion.Inverse(Turn) * Physics.gravity;
            }

            /// <summary>
            /// The push of the apparent wind here, for something pushed by push for each (m/s) squared of it and at most
            /// most, rising and falling in gusts (each seed its own way).
            /// </summary>
            internal Vector3 WindPush(Rigidbody body, float push, float most, int seed)
            {
                Vector3 wind = global::Wind.currentWind - (body != null ? body.velocity : Vector3.zero);
                float speed = Mathf.Min(wind.magnitude, MostWind);
                if (speed < 0.01f) return Vector3.zero;
                float gust = 0.7f + 0.6f * Mathf.PerlinNoise(Time.time * 0.35f, (seed % 1000) * 0.173f);
                return Quaternion.Inverse(Turn) * (wind.normalized * Mathf.Min(push * speed * speed * gust, most));
            }
        }

        /// <summary>This frame's time to step, none while the game is paused.</summary>
        private static float FrameTime()
        {
            float dt = Time.deltaTime;
            return dt > 0f ? Mathf.Min(dt, MostFrame) : 0f;
        }

        private static bool Bad(Vector3 v)
        {
            return float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y)
                || float.IsInfinity(v.z);
        }

        /// <summary>
        /// A rope hanging from its top: Links links of rope that stretch no further than their length but fold freely,
        /// its bottom held on the deck (pinned) or hanging free, each link stopping on what is under it (looked for once
        /// a frame), where it stays. One is kept for whatever hangs from the hand; it starts again from the shape it is
        /// given when that changes.
        /// </summary>
        internal sealed class Chain
        {
            private readonly Vector3[] _pos = new Vector3[Links + 1];
            private readonly Vector3[] _prev = new Vector3[Links + 1];
            // The height (in its space) of what is under each link, NegativeInfinity for nothing.
            private readonly float[] _floor = new float[Links + 1];

            /// <summary>How many links at the bottom end lie on what is under them, as last run.</summary>
            internal int Resting { get; private set; }
            private object _owner;
            private Transform _frame;
            // This run's look under a link, and the space it is in, for laying out rope on the deck (Solve).
            private FloorAt _floorAt;
            private Space _space;
            private int _mode;
            // The frame it was last run, stepped or not (paused).
            private int _seen = -10;
            private bool _live;
            private Vector3 _lastTop;
            private int _bad;
            // Pinned last run, and its end still on its way to its spot on the deck since it was; where the spot was.
            private bool _wasPinned, _settling;
            private Vector3 _lastSpot;
            private static readonly List<float> _along = new List<float>();

            internal void Forget()
            {
                _live = false;
                _owner = null;
                _frame = null;
                _bad = 0;
            }

            /// <summary>
            /// Steps once a frame and adds the rope below the top to pts, in the world, its last point the bottom: held at
            /// bottom when pinned, getting there over a moment when it was hanging free. length is the rope's, floor what
            /// its links come down on, accel what pushes it besides gravity (in space). start is the shape (top first, the
            /// world) to begin from when new. It is kept in frame's space.
            /// </summary>
            internal void Run(object owner, int mode, Transform frame, Vector3 top, Vector3 bottom, bool pinned, float length,
                FloorAt floor, Vector3 accel, List<Vector3> start, List<Vector3> pts)
            {
                Space space = Space.Of(frame);
                _space = space;
                _floorAt = floor;
                Vector3 topS = space.ToSim(top);
                Vector3 spotS = space.ToSim(bottom);
                bool fresh = !_live || !ReferenceEquals(owner, _owner) || mode != _mode || !ReferenceEquals(frame, _frame)
                    || Time.frameCount - _seen > 2;
                if (fresh) Begin(space, start);
                else if ((topS - _lastTop).sqrMagnitude > MostJump * MostJump)
                {
                    // Carried there: a step, or the view snapping round. Rope lying on the deck stays, and is pulled after.
                    Vector3 jump = topS - _lastTop;
                    for (int i = 0; i <= Links; i++)
                    {
                        if (i > 0 && _pos[i].y <= _floor[i] + 1e-3f) continue;
                        _pos[i] += jump;
                        _prev[i] += jump;
                    }
                    _lastTop = topS;
                }
                _owner = owner;
                _frame = frame;
                _mode = mode;
                float rest = Mathf.Max(1e-3f, length / Links);
                // Run once a frame; paused, it holds where it is.
                bool again = _seen == Time.frameCount;
                float dt = again ? 0f : FrameTime();
                _seen = Time.frameCount;
                if (!again || fresh)
                {
                    // What is under each link, where it is now. A link lying on it keeps the height it lies at unless that
                    // changed by more than a hair, so looking again does not lift it off or let it sink and slide.
                    for (int i = 1; i <= Links; i++)
                    {
                        Vector3 under;
                        float was = _floor[i];
                        bool lying = OnFloor(i);
                        _floor[i] = floor(space.ToWorld(_pos[i]), out under) ? space.ToSim(under).y : float.NegativeInfinity;
                        if (lying && Mathf.Abs(_floor[i] - was) < 0.002f) _floor[i] = was;
                    }
                }
                // Coming to lie on the deck from hanging free, its end goes to its spot there over a moment; after that it is
                // held there, wherever the spot goes.
                // So too when its spot jumps, faster than anyone walks (coiling picks the rope up somewhere else along the
                // deck); a spot moving as the feet walk is kept up with.
                float moved = Vector3.Distance(spotS, _lastSpot);
                // Judged by the frame's real time: walking at a low frame rate moves the spot far in one frame.
                bool jumped = moved > Mathf.Max(SpotJump, FastestWalk * Time.deltaTime);
                if (pinned && !fresh && (!_wasPinned || jumped)) _settling = true;
                if (!pinned || fresh) _settling = false;
                _wasPinned = pinned;
                Vector3 bottomS = spotS;
                if (_settling)
                {
                    // Down on the deck at once, so what lies on from it (a heap) is on the deck too, then along it to the
                    // spot at SettleSpeed, as well as keeping up with the spot as it moves; straight to the spot when
                    // there is no deck at that height where it is (hanging over the side).
                    Vector3 from = _pos[Links];
                    from.y = spotS.y;
                    Vector3 under;
                    bool onDeck = floor(space.ToWorld(from), out under) && Mathf.Abs(space.ToSim(under).y - spotS.y) < 0.1f;
                    bottomS = onDeck ? Vector3.MoveTowards(from, spotS, SettleSpeed * dt + (jumped ? 0f : moved)) : spotS;
                    // Never further from the top than the rope reaches, so it is not held stretched past its length.
                    Vector3 reach = bottomS - topS;
                    if (reach.magnitude > length) bottomS = topS + reach.normalized * length;
                    if ((bottomS - spotS).sqrMagnitude < 1e-4f) _settling = false;
                }
                _lastSpot = spotS;
                if (dt > 0f)
                {
                    int steps = Mathf.Clamp(Mathf.CeilToInt(dt / LongestStep), 1, 3);
                    float h = dt / steps;
                    float keep = Mathf.Exp(-RopeDamping * h);
                    Vector3 pull = (space.Gravity() + accel) * (h * h);
                    int last = pinned ? Links - 1 : Links;
                    for (int s = 1; s <= steps; s++)
                    {
                        for (int i = 1; i <= last; i++)
                        {
                            // Lying on what is under it, neither gravity nor the wind moves it; only the rope pulling it does.
                            if (OnFloor(i))
                            {
                                _prev[i] = _pos[i];
                                continue;
                            }
                            Vector3 v = (_pos[i] - _prev[i]) * keep;
                            _prev[i] = _pos[i];
                            _pos[i] += v + pull;
                        }
                        // The top moves through the steps to where the hand is now.
                        _pos[0] = Vector3.Lerp(_lastTop, topS, (float)s / steps);
                        if (pinned) _pos[Links] = bottomS;
                        Solve(rest, pinned, false);
                    }
                }
                _pos[0] = _prev[0] = topS;
                if (pinned) _pos[Links] = _prev[Links] = bottomS;
                Solve(rest, pinned, true);
                _lastTop = topS;
                int resting = 0;
                for (int i = Links; i >= 1 && _pos[i].y <= _floor[i] + 1e-3f; i--) resting++;
                Resting = resting;
                bool bad = false;
                for (int i = 0; i <= Links && !bad; i++) bad = Bad(_pos[i]);
                if (bad)
                {
                    // Gone wrong: drawn from the shape it started from, and a fault if it keeps going wrong.
                    if (++_bad > MostBadFrames)
                    {
                        _bad = 0;
                        throw new System.InvalidOperationException("Hanging rope keeps going wrong.");
                    }
                    Begin(space, start);
                }
                else _bad = 0;
                for (int i = 1; i <= Links; i++) pts.Add(space.ToWorld(_pos[i]));
            }

            /// <summary>The links laid evenly along start (the world, top first).</summary>
            private void Begin(Space space, List<Vector3> start)
            {
                _along.Clear();
                float total = 0f;
                _along.Add(0f);
                for (int i = 1; i < start.Count; i++)
                {
                    total += Vector3.Distance(start[i - 1], start[i]);
                    _along.Add(total);
                }
                int j = 1;
                for (int k = 0; k <= Links; k++)
                {
                    float want = total * k / Links;
                    while (j < start.Count - 1 && _along[j] < want) j++;
                    Vector3 p;
                    if (start.Count < 2) p = start.Count > 0 ? start[0] : space.Origin;
                    else
                    {
                        float a = _along[j - 1], b = _along[j];
                        p = Vector3.Lerp(start[j - 1], start[j], b > a ? Mathf.Clamp01((want - a) / (b - a)) : 0f);
                    }
                    _pos[k] = _prev[k] = space.ToSim(p);
                }
                _lastTop = _pos[0];
                _wasPinned = false;
                _settling = false;
                for (int k = 0; k <= Links; k++) _floor[k] = float.NegativeInfinity;
                _live = true;
            }

            /// <summary>
            /// Rope lying on what is under it laid out along it, then links pulled back to their length where stretched
            /// past it (they fold freely), the top held and the bottom too when pinned, then lifted onto what is under them
            /// where they went into it, and stopped there: only the rope pulling them moves them on. Laid out first, so
            /// pulling them back to length smooths what laying out moved, and only once a frame (layOut, its last solve),
            /// since that looks under the links it moves.
            /// </summary>
            private void Solve(float rest, bool pinned, bool layOut)
            {
                int last = pinned ? Links - 1 : Links;
                // Rope come down onto the deck lies out along it, each link most of its length from the one it came down
                // after, carrying on the way those before it lie, or toward under the top; not all on one spot.
                float apart = rest * 0.8f;
                for (int i = Mathf.Min(last, Links - 1); layOut && i >= 1; i--)
                {
                    if (!OnFloor(i) || !OnFloor(i + 1)) continue;
                    Vector3 d = _pos[i] - _pos[i + 1];
                    d.y = 0f;
                    if (d.sqrMagnitude >= apart * apart) continue;
                    Vector3 way = d;
                    if (way.sqrMagnitude < 1e-8f && i + 2 <= Links && OnFloor(i + 2)) way = _pos[i + 1] - _pos[i + 2];
                    way.y = 0f;
                    if (way.sqrMagnitude < 1e-8f) way = _pos[0] - _pos[i + 1];
                    way.y = 0f;
                    if (way.sqrMagnitude < 1e-8f) way = Vector3.forward;
                    // Only onto deck at about the height it lies at, not over the side or down a hatch.
                    Vector3 to = _pos[i + 1] + way.normalized * apart;
                    to.y = _floor[i];
                    Vector3 under;
                    if (_floorAt == null || !_floorAt(_space.ToWorld(to), out under)) continue;
                    float y = _space.ToSim(under).y;
                    if (Mathf.Abs(y - _floor[i]) > 0.05f) continue;
                    _floor[i] = y;
                    to.y = y;
                    _pos[i] = _prev[i] = to;
                }
                for (int it = 0; it < Iterations; it++)
                {
                    bool down = (it & 1) == 0;
                    for (int n = 0; n < Links; n++)
                    {
                        int i = down ? n : Links - 1 - n;
                        Vector3 d = _pos[i + 1] - _pos[i];
                        float len = d.magnitude;
                        if (len <= rest || len < 1e-6f) continue;
                        Vector3 fix = d * ((len - rest) / len);
                        bool heldA = i == 0;
                        bool heldB = pinned && i + 1 == Links;
                        if (heldA && heldB) continue;
                        if (heldA) _pos[i + 1] -= fix;
                        else if (heldB) _pos[i] += fix;
                        else
                        {
                            _pos[i] += fix * 0.5f;
                            _pos[i + 1] -= fix * 0.5f;
                        }
                    }
                }
                for (int i = 1; i <= last; i++)
                {
                    if (_pos[i].y > _floor[i]) continue;
                    _pos[i].y = _floor[i];
                    _prev[i] = _pos[i];
                }
            }

            private bool OnFloor(int i)
            {
                return _pos[i].y <= _floor[i] + 1e-3f;
            }
        }

        /// <summary>
        /// A coil swinging from its top, as a weight on a line of length: how far it has swung from hanging along down (a
        /// turn about its top, in its space, down being the boat's down it is drawn along). It swings at most swing degrees
        /// from plumb (where gravity and the wind hang it), and what is beside it holds it within most degrees of down,
        /// and, with back given (the way to what it hangs against, level), never toward that.
        /// </summary>
        internal sealed class Pendulum
        {
            private Vector3 _bob, _prev;
            private bool _live;
            // The frame it was last run, stepped or not (paused).
            private int _seen = -10;
            private int _bad;
            private Quaternion _turn = Quaternion.identity;

            internal void Forget()
            {
                _live = false;
                _turn = Quaternion.identity;
                _bad = 0;
            }

            /// <summary>
            /// Hung again from pivot on a line of length (its coil drawn again a new size, or its top moved), from from on
            /// one of was: swung as far, and moving as it was.
            /// </summary>
            internal void Rehang(Vector3 from, float was, Vector3 pivot, float length)
            {
                if (!_live || was <= 1e-4f) return;
                float k = length / was;
                _bob = pivot + (_bob - from) * k;
                _prev = pivot + (_prev - from) * k;
            }

            internal Quaternion Run(Vector3 pivot, Vector3 down, float length, Vector3 gravity, Vector3 accel, Vector3 back,
                float most, float swing)
            {
                Vector3 hang = gravity + accel;
                Vector3 plumb = hang.sqrMagnitude > 1e-6f ? hang.normalized : down.normalized;
                length = Mathf.Max(0.05f, length);
                down = down.normalized;
                bool bad = Bad(_bob) || Bad(pivot);
                if (bad && ++_bad > MostBadFrames)
                {
                    _bad = 0;
                    throw new System.InvalidOperationException("Swinging coil keeps going wrong.");
                }
                if (!bad) _bad = 0;
                if (!_live || bad || Time.frameCount - _seen > 2)
                {
                    // At rest where it hangs now (on a heeled boat, plumb, unless held off it), so it does not swing for
                    // starting.
                    _bob = pivot + plumb * length;
                    _prev = _bob;
                    _live = true;
                    Hold(pivot, down, plumb, length, back, most, swing, false);
                    _prev = _bob;
                }
                else
                {
                    // Carried along when its top jumps further than its line (the view snapping round): onto its line, swung
                    // the way it was, moving as it was.
                    Vector3 off = _bob - pivot;
                    float far = off.magnitude;
                    if (far > 2f * length)
                    {
                        Vector3 carry = off * (1f - length / far);
                        _bob -= carry;
                        _prev -= carry;
                    }
                }
                // Run once a frame; paused, it holds where it is.
                float dt = _seen == Time.frameCount ? 0f : FrameTime();
                _seen = Time.frameCount;
                if (dt > 0f)
                {
                    int steps = Mathf.Clamp(Mathf.CeilToInt(dt / LongestStep), 1, 3);
                    float h = dt / steps;
                    float keep = Mathf.Exp(-CoilDamping * h);
                    Vector3 pull = (gravity + accel) * (h * h);
                    for (int s = 0; s < steps; s++)
                    {
                        Vector3 v = (_bob - _prev) * keep;
                        _prev = _bob;
                        _bob += v + pull;
                        Hold(pivot, down, plumb, length, back, most, swing, true);
                    }
                }
                // Onto its line where its top is now; its speed is only taken at a stop as it steps.
                Hold(pivot, down, plumb, length, back, most, swing, false);
                Vector3 now = (_bob - pivot).normalized;
                _turn = Bad(now) ? Quaternion.identity : Quaternion.FromToRotation(down, now);
                return _turn;
            }

            /// <summary>
            /// Back on its line, within swing degrees of plumb and most of down, and not swung toward back; stepping, it
            /// loses speed at a stop.
            /// </summary>
            private void Hold(Vector3 pivot, Vector3 down, Vector3 plumb, float length, Vector3 back, float most, float swing,
                bool stepping)
            {
                Vector3 d = _bob - pivot;
                if (d.sqrMagnitude < 1e-8f) d = down;
                d.Normalize();
                if (Vector3.Angle(plumb, d) > swing)
                {
                    d = Vector3.RotateTowards(plumb, d, swing * Mathf.Deg2Rad, 0f);
                    if (stepping) _prev = Vector3.Lerp(_prev, _bob, 0.5f);
                }
                if (Vector3.Angle(down, d) > most)
                {
                    d = Vector3.RotateTowards(down, d, most * Mathf.Deg2Rad, 0f);
                    if (stepping) _prev = Vector3.Lerp(_prev, _bob, 0.5f);
                }
                // Last, so nothing above swings it back into what it hangs against.
                if (back != Vector3.zero)
                {
                    float into = Vector3.Dot(d - down, back);
                    if (into > 0f)
                    {
                        d = (d - back * into).normalized;
                        // Stepping, its speed toward what it hangs against is stopped there.
                        float toward = Vector3.Dot(_bob - _prev, back);
                        if (stepping && toward > 0f) _prev += back * toward;
                    }
                }
                // Moved onto its line; how far it moved is taken off its speed, as the line stops it.
                _bob = pivot + d * length;
            }
        }
    }
}
