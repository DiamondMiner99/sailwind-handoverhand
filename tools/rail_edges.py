"""The mod's search for the rail edge under an upright winch (Tails.FindEdge, EdgeLine), run on a boat's walk
colliders as the game's files have them, for every upright winch of that boat.

python -I tools/rail_edges.py "<game>/Sailwind_Data/level24" "<boat name part>" "<model name>[|<walk copy name>]" [--v] [--old]

  "dhow medium (20)" "dhow medium new"                       the Sanbuq
  "dhow large (30)" "dhow large"
  "dhow small (10)" "dhow"
  "junk large (70)" "junk large (3)|junk large WALK"
  "junk medium (80)" "junk medium (actual)"
  "junk small singleroof(90)" "junk small|junk small (single roof)"
  "medi medium (50)" "medi medium new|WALK medi medium new"   the brig
  "medi small (40)" "medi small|WALK medi small"

--v prints what each way found, --only=<name part> keeps to some winches, --sum one line a winch, and --old runs the
search as it was before the edge under a drum as wide as its rail, the look square across the boat and the line through
all the places found (which read the same rail differently port and starboard). Needs UnityPy and numpy. The boat's
triangles are kept in the temp folder between runs.
"""
import sys, math, pickle, os
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

level, boat_part, model_name = sys.argv[1], sys.argv[2].lower(), sys.argv[3]
walk_name = model_name.split("|")[1] if "|" in model_name else model_name
model_name = model_name.split("|")[0]
brief = "--sum" in sys.argv
skips = [s.lower() for s in sys.argv[4:] if not s.startswith("--")]
verbose = "--v" in sys.argv
fix = "--old" not in sys.argv
only = [s[7:].lower() for s in sys.argv if s.startswith("--only=")]

EDGE_REACH, EDGE_STEP, EDGE_DROP, MOST_FACE_OUT, EDGE_WAYS = 0.45, 0.03, 0.25, 0.3, 9
COIL_HALF, MOST_WIDE, BUNDLE_RADII, ROPE_R = 0.14, 1.5, 7.0, 0.025

import tempfile
cache_file = os.path.join(tempfile.gettempdir(), "edge_sim_%s.pkl" % "".join(ch if ch.isalnum() else "_" for ch in boat_part))


def trs(t):
    p, q, s = t.m_LocalPosition, t.m_LocalRotation, t.m_LocalScale
    x, y, z, w = q.x, q.y, q.z, q.w
    r = np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                  [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                  [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])
    m = np.eye(4)
    m[:3, :3] = r * np.array([s.x, s.y, s.z])
    m[:3, 3] = [p.x, p.y, p.z]
    return m


def go_of(t):
    return t.m_GameObject.read()


def comps(go):
    out = []
    for comp in go.m_Components:
        c = comp.component if hasattr(comp, "component") else comp
        try:
            out.append((c.type.name, c))
        except Exception:
            pass
    return out


def load():
    env = UnityPy.load(level)
    model = walk = None
    for obj in env.objects:
        if obj.type.name != "Transform":
            continue
        t = obj.read()
        try:
            n = go_of(t).m_Name
        except Exception:
            continue
        if n in (model_name, walk_name) and t.m_Father.path_id != 0:
            par = go_of(t.m_Father.read()).m_Name
            if par == "walk cols" and n == walk_name:
                walk = t
            elif boat_part in par.lower() and n == model_name:
                model = t
    assert model is not None and walk is not None, (model, walk)
    model_m = trs(model)
    tris, names = [], []

    def walk_down(t, m, active):
        go = go_of(t)
        active = active and bool(go.m_IsActive)
        for kind, c in comps(go):
            if kind != "MeshCollider" or not active:
                continue
            col = c.read()
            if not col.m_Enabled or col.m_IsTrigger:
                continue
            try:
                mesh = col.m_Mesh.read()
            except Exception:
                continue
            h = MeshHandler(mesh)
            h.process()
            if not h.m_Vertices:
                print("collider mesh with no points, left out:", go.m_Name)
                continue
            v = np.array(h.m_Vertices, dtype=float)
            v = (m @ np.c_[v, np.ones(len(v))].T).T[:, :3]
            mirrored = np.linalg.det(m[:3, :3]) < 0
            for sub in h.get_triangles():
                f = np.array(sub, dtype=int)
                if mirrored:
                    f = f[:, ::-1]
                tris.append(v[f])
                names.extend([go.m_Name] * len(f))
        for ch in t.m_Children:
            c = ch.read()
            walk_down(c, m @ trs(c), active)

    walk_down(walk, model_m, True)
    winches = []

    def model_down(t, m, active):
        go = go_of(t)
        act = active and bool(go.m_IsActive)
        if "winch" in go.m_Name.lower():
            for kind, c in comps(go):
                if kind == "MeshFilter":
                    try:
                        mesh = c.read().m_Mesh.read()
                        bb = mesh.m_LocalAABB
                        winches.append((go.m_Name, mesh.m_Name, m, (bb.m_Center.x, bb.m_Center.y, bb.m_Center.z),
                                        (bb.m_Extent.x, bb.m_Extent.y, bb.m_Extent.z), act))
                    except Exception:
                        pass
        for ch in t.m_Children:
            c = ch.read()
            model_down(c, m @ trs(c), act)

    # From the boat itself: some boats have their winches beside the model, not under it.
    model_down(model.m_Father.read(), np.eye(4), True)
    data = (np.concatenate(tris), names, winches)
    pickle.dump(data, open(cache_file, "wb"))
    return data


TRIS, NAMES, WINCHES = pickle.load(open(cache_file, "rb")) if os.path.exists(cache_file) else load()
NAMES = np.array(NAMES)
keep = np.array([not any(s in n.lower() for s in skips) for n in NAMES])
TRIS, NAMES = TRIS[keep], NAMES[keep]
V0, E1, E2 = TRIS[:, 0], TRIS[:, 1] - TRIS[:, 0], TRIS[:, 2] - TRIS[:, 0]
# Unity: clockwise is the front; its normal by this cross points at the viewer.
NORM = np.cross(E1, E2)
LO, HI = TRIS.min(axis=1), TRIS.max(axis=1)


def cast_all(o, d, reach):
    """Front-face hits, nearest first: [(distance, point, name)]."""
    o, d = np.asarray(o, float), np.asarray(d, float)
    d = d / np.linalg.norm(d)
    e = o + d * reach
    lo, hi = np.minimum(o, e) - 1e-4, np.maximum(o, e) + 1e-4
    sel = np.where(np.all(HI >= lo, axis=1) & np.all(LO <= hi, axis=1) & (NORM @ d < 0))[0]
    if not len(sel):
        return []
    v0, e1, e2 = V0[sel], E1[sel], E2[sel]
    p = np.cross(d, e2)
    det = np.einsum("ij,ij->i", e1, p)
    ok = np.abs(det) > 1e-12
    inv = np.where(ok, 1.0 / np.where(ok, det, 1), 0)
    tv = o - v0
    u = np.einsum("ij,ij->i", tv, p) * inv
    q = np.cross(tv, e1)
    v = (q @ d) * inv
    t = np.einsum("ij,ij->i", e2, q) * inv
    hit = ok & (u >= -1e-6) & (v >= -1e-6) & (u + v <= 1 + 1e-6) & (t >= 0) & (t <= reach)
    ks = np.where(hit)[0]
    ks = ks[np.argsort(t[ks])]
    return [(float(t[k]), o + d * t[k], NAMES[sel[k]]) for k in ks]


def cast(o, d, reach):
    hits = cast_all(o, d, reach)
    return hits[0] if hits else (math.inf, np.asarray(o, float), None)


UP = np.array([0.0, 1.0, 0.0])


def rot_about_up(v, deg):
    a = math.radians(deg)
    c, s = math.cos(a), math.sin(a)
    return np.array([c * v[0] + s * v[2], v[1], -s * v[0] + c * v[2]])


def edge_way(to_middle, i):
    return rot_about_up(to_middle, (i - EDGE_WAYS // 2) * 20.0)


def probe(p, reach, mount):
    d, hit, name = cast(p + UP * 0.05, -UP, reach)
    if d == math.inf:
        return -1, 0.0, None
    h = hit[1]
    if abs(h - mount) <= 0.04:
        return 1, h, name
    return (0 if h < mount - EDGE_DROP else -2), h, name


def find_edge(top, to_middle, drum, drum_height, log):
    reach = drum_height + 1.6
    ok, on_, mount_, below_ = [False] * EDGE_WAYS, [0] * EDGE_WAYS, [0] * EDGE_WAYS, [0] * EDGE_WAYS
    mounted = False
    cd, chit, cname = cast(top + UP * 0.05, -UP, reach)
    stands = cd != math.inf
    for i in range(EDGE_WAYS):
        d = edge_way(to_middle, i)
        near = drum + 0.01
        dist, hit, name = cast(top + d * near + UP * 0.05, -UP, reach)
        if dist == math.inf:
            log.append("  way %d: nothing under the side of the drum" % i)
            continue
        mounted = True
        mount = hit[1]
        inside = fix and stands and mount < chit[1] - EDGE_DROP
        if inside:
            mount = chit[1]
        far, fh, fname = probe(top - d * (drum + EDGE_REACH), reach, mount)
        if far in (1, -2):
            log.append("  way %d: mount %.2f on %s; far side state %d (%+.2f, %s): not a rail" % (i, mount, name, far, fh - mount, fname))
            continue
        on, off, below = near, -1.0, 0.0
        first, last = near + EDGE_STEP, drum + EDGE_REACH
        looks = min(max(math.ceil((last - first) / EDGE_STEP - 1e-3), 0), 100) + 1
        seq = []
        if inside:
            on, off, below, looks = 0.0, near, hit[1], 0
        for j in range(looks):
            dd = last if j == looks - 1 else first + j * EDGE_STEP
            st, h, hn = probe(top + d * dd, reach, mount)
            seq.append("%d" % st if st >= 0 else ("n" if st == -1 else "X(%s %+.2f)" % (hn, h - mount)))
            if st == 1:
                on = dd
                continue
            if st == 0:
                off, below = dd, h
            break
        if off < 0:
            log.append("  way %d: mount %.2f on %s; out: %s: no drop found" % (i, mount, name, " ".join(seq)))
            continue
        for k in range(5):
            mid = (on + off) * 0.5
            st, h, hn = probe(top + d * mid, reach, mount)
            if st == 1:
                on = mid
            elif st == 0:
                off, below = mid, h
            elif fix and inside:
                off = mid
            else:
                break
        ok[i], on_[i], mount_[i], below_[i] = True, on, mount, below
        log.append("  way %d: mount %.2f on %s; edge at %.2f, deck %.2f below" % (i, mount, name, on, mount - below))
    if not mounted:
        return -2, 0
    best = -1
    for i in range(EDGE_WAYS):
        if ok[i] and (best < 0 or on_[i] < on_[best]):
            best = i
    if best < 0:
        return 0, 0
    way = edge_way(to_middle, best)
    at = top + way * on_[best]
    if fix:
        oks = [i for i in range(EDGE_WAYS) if ok[i]]
        th = lambda i: math.radians((i - EDGE_WAYS // 2) * 20.0)
        o = lambda i: max(on_[i], 0.005)
        pick = None
        for x in range(len(oks)):
            for y in range(x + 1, len(oks)):
                i, j = oks[x], oks[y]
                if abs(mount_[i] - mount_[j]) > 0.04:
                    continue
                det = math.sin(th(j) - th(i))
                ca = (math.sin(th(j)) / o(i) - math.sin(th(i)) / o(j)) / det
                cb = (math.cos(th(i)) / o(j) - math.cos(th(j)) / o(i)) / det
                if math.hypot(ca, cb) < 1e-6:
                    continue
                phi, dist = math.atan2(cb, ca), 1 / math.hypot(ca, cb)
                if abs(phi) > math.radians(80):
                    continue
                inl = []
                for k in oks:
                    den = ca * math.cos(th(k)) + cb * math.sin(th(k))
                    if abs(mount_[k] - mount_[i]) <= 0.04 and den > 1e-3 and abs(1 / den - o(k)) <= 0.025:
                        inl.append(k)
                score = (len(inl), -abs(phi))
                if pick is None or score > pick[0]:
                    pick = (score, phi, dist, inl)
        if pick is None:
            best = min(oks, key=lambda i: (abs(i - EDGE_WAYS // 2), on_[i]))
            way = edge_way(to_middle, best)
            at = top + way * on_[best]
            log.append("  line: none, way %d alone" % best)
        else:
            _, phi, dist, inl = pick
            best = min(inl, key=lambda i: abs(th(i) - phi))
            way = rot_about_up(to_middle, math.degrees(phi))
            at = top + way * dist
            log.append("  line: square %.0f deg off across, %.3f out, through ways %s" % (math.degrees(phi), dist, inl))
    edge = at + UP * (mount_[best] - at[1])
    bottom = edge[1] - below_[best] - 0.04
    looks = min(max(math.ceil((bottom - 0.02) / 0.03 - 1e-3), 0), 100) + 1
    along = np.cross(UP, way)
    wide = COIL_HALF * MOST_WIDE * 1.08 + ROPE_R * BUNDLE_RADII
    most, what = 0.0, None
    for c in (-1, 0, 1):
        for k in range(looks):
            down = bottom if k == looks - 1 else 0.02 + 0.03 * k
            dist, hit, name = cast(edge + along * (wide * c) + way * 0.6 - UP * down, -way, 0.9)
            if dist != math.inf and 0.6 - dist > most:
                most, what = 0.6 - dist, "%s at %.2f down, side %d" % (name, down, c)
            if most > MOST_FACE_OUT:
                log.append("  face stands out %.2f (%s): too far" % (most, what))
                return 0, most
    log.append("  face out %.2f (%s)" % (most, what))
    return 1, most


if __name__ == "__main__":
    print("triangles", len(TRIS), "colliders", len(set(NAMES)))
    for name, mesh, m, c, e, act in sorted(WINCHES, key=lambda w: (w[2][2, 3], w[2][0, 3])):
        if only and not any(o in name.lower() for o in only):
            continue
        r = m[:3, :3]
        scale = np.linalg.norm(r[:, 0])
        z = r[:, 2] / np.linalg.norm(r[:, 2])
        if abs(z[1]) < 0.7071:  # across.sqrMagnitude > 0.5: a level axle (a rim)
            continue
        pos = m[:3, 3]
        out = 1.0 if z[1] > 0 else -1.0
        axle = z * out
        front = (m @ np.array([0, 0, (c[2] + e[2]) if out > 0 else (c[2] - e[2]), 1.0]))[:3] + axle * 0.02
        drum = min(e[0], e[1]) * scale
        to_middle = -np.array([front[0], 0, front[2]])
        if to_middle @ to_middle < 0.01:
            to_middle = np.array([0, 0, 1.0])
        old_middle = to_middle / np.linalg.norm(to_middle)
        if fix and abs(front[0]) > 0.1:
            to_middle = np.array([-np.sign(front[0]), 0, 0.0])
        to_middle /= np.linalg.norm(to_middle)
        log = []
        found, face = find_edge(front, to_middle, drum, e[2] * 2 * scale, log)
        if fix and found == 0 and old_middle @ to_middle < 0.866:
            log.append("  second look, toward the middle")
            found, face = find_edge(front, old_middle, drum, e[2] * 2 * scale, log)
            if found == 1:
                log.append("  FOUND ON SECOND LOOK")
        print("%-34s %-24s at %6.2f %5.2f %6.2f active %-5s -> %s" % (name[:34], mesh[:24], pos[0], pos[1], pos[2], act,
              {1: "EDGE, face out %.2f" % face, 0: "NO EDGE", -2: "nothing under it"}[found]))
        if verbose or (found != 1 and not brief):
            print("\n".join(log))
