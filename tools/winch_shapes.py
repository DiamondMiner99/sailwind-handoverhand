"""The drum measure the mod uses (Tails.RingOf), on every winch mesh of a level file and on made-up shapes.

python -I tools/winch_shapes.py "<game>/Sailwind_Data/level24"

Needs UnityPy and numpy. The rows it prints for meshes that cannot be read while the game runs (read False) are
Tails.StockDrums: bounds half sizes, ring, the round part's z from and to, barrel, and where the handle starts.
"""
import sys, math
import numpy as np
import UnityPy

THIN, GAP, BAND, OVER = 0.10, math.radians(70), 0.12, 1.03


def goes_round(ang):
    if len(ang) < 5:
        return False
    ang = np.sort(ang)
    return np.diff(np.r_[ang, ang[0] + 2 * math.pi]).max() <= GAP


def ring_of(v):
    """Ring, and the z the round part runs from and to (Tails.RingOf's first half)."""
    r = np.hypot(v[:, 0], v[:, 1])
    a = np.arctan2(v[:, 1], v[:, 0]) % (2 * math.pi)
    order = np.argsort(-r, kind="stable")
    tried = -1
    for i in order:
        top = r[i]
        if not top > 1e-5:
            break
        if tried > 0 and top > tried * 0.999:
            continue
        tried = top
        sel = (r <= top + 1e-7) & (r >= top * (1 - THIN))
        if not goes_round(a[sel]):
            continue
        # the round part itself: the least radius by which the band's points already go all the way round, so a point
        # or two just outside it (a handle's root) do not widen it; unless what lies outside it goes round too (a
        # second flange a little wider, or the flange outside a bevel). Not looked for among very many points.
        rs, an = r[sel], a[sel]
        ring = top
        if sel.sum() <= 601:
            for cand in np.unique(rs)[:-1]:
                if not goes_round(an[rs <= cand * 1.0005]):
                    continue
                outer = rs > cand * OVER
                if not outer.any() or not goes_round(an[outer]):
                    ring = cand
                break
        body = (r <= ring * OVER) & (r >= ring * (1 - BAND))
        return float(ring), float(v[body, 2].min()), float(v[body, 2].max())
    return 0.0, 0.0, 0.0


def groove_of(v, ring, lo, hi):
    """The gap to a handle toward z and against it: (barrel, width, clear) each, 0 for none (Tails.RingOf's second
    half). clear is how far from the round part's face the barrel runs before the mesh gets wider (a collar)."""
    r = np.hypot(v[:, 0], v[:, 1])
    out = []
    skin = 0.015 * ring
    for sign in (1, -1):
        z = v[:, 2] * sign
        face = hi if sign > 0 else -lo
        far = (r > ring * 1.1) & (z > face + skin)
        if not far.any() or z[far].min() - face < 0.07 * ring:
            out += [0.0, 0.0, 0.0]
            continue
        near = z[far].min()
        inside = (z >= face - skin) & (z < near - skin) & ~((z <= face + skin) & (r >= 0.75 * ring))
        inner = inside & (z <= face + 0.5 * (near - face))
        if not inner.any():
            inner = inside
        if not inner.any() or r[inner].max() <= 0:
            out += [0.0, 0.0, 0.0]
            continue
        barrel = r[inner].max()
        # the barrel runs clear to the last of its own points before the mesh gets wider (a collar under the handle,
        # which may start with a slope from there)
        wider = inside & (r > barrel * 1.15)
        clear = near - face
        if wider.any():
            own = inside & (r <= barrel * 1.15) & (z < z[wider].min() - skin)
            clear = (z[own].max() if own.any() else face) - face
        out += [float(barrel), float(near - face), float(clear)]
    return tuple(out)


def poly(n, rad, z, turn=0.0):
    return [[rad * math.cos(turn + k * 2 * math.pi / n), rad * math.sin(turn + k * 2 * math.pi / n), z] for k in range(n)]


def cross(arms, length, width, z, turn=0.0):
    out = []
    for k in range(arms):
        t = turn + k * 2 * math.pi / arms
        for s in (-1, 1):
            for l in (0.0, length):
                out.append([l * math.cos(t) - s * width / 2 * math.sin(t), l * math.sin(t) + s * width / 2 * math.cos(t), z])
    return out


def bar(length, width, z0, z1, turn=0.0):
    return cross(2, length, width, z0, turn) + cross(2, length, width, z1, turn)


print("made up (ring, the round part's z, then barrel, gap and clear toward z and against it):")
cases = [
    ("octagon drum + cross on the axes", poly(8, .16, 0) + poly(8, .16, .1) + cross(4, .24, .02, .12), (.16, 0, .1, 0, 0, 0, 0, 0, 0)),
    ("octagon drum + cross at 45", poly(8, .16, 0) + poly(8, .16, .1) + cross(4, .24, .02, .12, math.radians(45)), (.16, 0, .1, 0, 0, 0, 0, 0, 0)),
    ("octagon drum + cross at 15", poly(8, .16, 0) + poly(8, .16, .1) + cross(4, .24, .02, .12, math.radians(15)), (.16, 0, .1, 0, 0, 0, 0, 0, 0)),
    ("hexagon drum + bar", poly(6, .12, 0) + poly(6, .12, .1) + cross(2, .2, .02, .12, math.radians(33)), (.12, 0, .1, 0, 0, 0, 0, 0, 0)),
    ("drum + stray grip just outside", poly(12, .16, 0) + poly(12, .16, .1) + [[.18, 0, .2], [.175, .01, .2]], (.16, 0, .1, 0, 0, 0, 0, 0, 0)),
    ("drum + 3 arms", poly(10, .1, 0) + poly(10, .1, .08) + cross(3, .25, .03, .1, .4), (.1, 0, .08, 0, 0, 0, 0, 0, 0)),
    ("plain drum", poly(16, .2, 0) + poly(16, .2, .1) + poly(16, .15, .1), (.2, 0, .1, 0, 0, 0, 0, 0, 0)),
    ("flange, barrel, bar handle", poly(12, .16, 0) + poly(12, .16, .02) + poly(12, .07, .02) + poly(12, .07, .12) + bar(.25, .03, .13, .15),
     (.16, 0, .02, .07, .11, .11, 0, 0, 0)),
    ("the same, handle toward -z", [[x, y, -z] for x, y, z in poly(12, .16, 0) + poly(12, .16, .02) + poly(12, .07, .02) + poly(12, .07, .12) + bar(.25, .03, .13, .15)],
     (.16, -.02, 0, 0, 0, 0, .07, .11, .11)),
    ("two flanges 0.15 and 0.16, handle", poly(12, .15, 0) + poly(12, .15, .01) + poly(12, .06, .01) + poly(12, .06, .09) + poly(12, .16, .09) + poly(12, .16, .1)
     + poly(12, .03, .1) + poly(12, .03, .15) + bar(.25, .03, .15, .17), (.16, 0, .1, .03, .05, .05, 0, 0, 0)),
    ("flange with a bevel ring", poly(12, .148, 0) + poly(12, .16, .005) + poly(12, .16, .02) + poly(12, .07, .02) + poly(12, .07, .12) + bar(.25, .03, .13, .15),
     (.16, 0, .02, .07, .11, .11, 0, 0, 0)),
    ("barrel with points only at its ends + a bolt", poly(12, .16, 0) + poly(12, .16, .04) + poly(12, .07, .04) + poly(12, .07, .15) + poly(6, .01, .06) + bar(.25, .03, .15, .17),
     (.16, 0, .04, .07, .11, .11, 0, 0, 0)),
    ("barrel with a collar under the handle", poly(12, .16, 0) + poly(12, .16, .02) + poly(12, .07, .02) + poly(12, .07, .09) + poly(12, .1, .1) + poly(12, .1, .13)
     + bar(.25, .03, .13, .15), (.16, 0, .02, .07, .11, .07, 0, 0, 0)),
]
bad = 0
for name, pts, want in cases:
    v = np.array(pts)
    ro = ring_of(v)
    got = ro + groove_of(v, *ro)
    ok = all(abs(g - w) < 0.006 for g, w in zip(got, want))
    bad += not ok
    print("  %-44s %s  %s" % (name, " ".join("%.3f" % g for g in got), "ok" if ok else "WRONG, want " + " ".join("%.3f" % w for w in want)))
print("  made-up shapes wrong: %d" % bad)

if len(sys.argv) > 1:
    env = UnityPy.load(sys.argv[1])
    done = {}
    for obj in env.objects:
        if obj.type.name != "MeshFilter":
            continue
        try:
            mf = obj.read()
            go = mf.m_GameObject.read()
            if "winch" not in go.m_Name.lower():
                continue
            m = mf.m_Mesh.read()
        except Exception:
            continue
        if m.m_Name in done or m.m_Name.startswith("Combined"):
            continue
        v = np.array([[float(x) for x in l.split()[1:4]] for l in m.export().splitlines() if l.startswith("v ")])
        e = m.m_LocalAABB.m_Extent
        ro = ring_of(v)
        done[m.m_Name] = (e.x, e.y, e.z) + ro + (bool(m.m_IsReadable),) + (groove_of(v, *ro) if ro[0] > 0 else (0, 0, 0, 0, 0, 0))
    seen = set()
    print("stock:")
    for name, d in sorted(done.items(), key=lambda kv: kv[1]):
        key = tuple(round(x, 3) for x in d[:6])
        mark = "" if key not in seen else " (same as above)"
        seen.add(key)
        print("  %-30s read %-5s bounds %.3f %.3f %.3f  ring %.3f  z %.3f..%.3f  barrel %.3f handle from %.3f barrel to %.3f  (against z: %.3f %.3f %.3f)%s" % (
            name, d[6], d[0], d[1], d[2], d[3], d[4], d[5], d[7], d[5] + d[8] if d[8] else 0, d[5] + d[9] if d[9] else 0, d[10], d[11], d[12], mark))
