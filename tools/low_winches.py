"""Where the mod puts the coil of each winch with a level axle (Tails.FindUp, Tails.FindAside), run on a
boat's walk colliders as the game's files have them.

python -I tools/low_winches.py "<game>/Sailwind_Data/level24" "<boat name part>" "<model name>[|<walk copy name>]" [--all]

A winch whose coil has too little room to hang under it (AsideRoom) hangs it on its own rope above it when the rope runs up
from it (a halyard): the line says UP and how high. The game moves each sail's ropes to the winches of the mast it is set
on, so where a winch's rope runs goes by the sail set there; a halyard winch's ("reef" in its name) is taken to run
straight up the mast from its belay, as the main halyard of the sail the files have set runs within a degree of. Otherwise it is coiled down on the deck at
its foot, the rope falling straight into the coil's top: the line says ASIDE and where. One that hangs stays on its own
winch, close beside other winches or not. The boats' names
are in tools/rail_edges.py, which this reads the boat with. Every winch switched on in the file counts, and the larger
hulls' files have every rig option's winches switched on at once, so they come out more crowded there than any one rig
is. The game settles coils that depend on each other over a few scans; this runs the same rules to a fixed point, so a
place that depends on the order coils are looked at can still come out a little differently.
"""
import sys, os, math
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rail_edges as E

UP = E.UP
R = 0.025
STEP = 0.08
COIL_HALF, COIL_HEIGHT, BUNDLE = 0.14, 0.45, 7.0
BIGHT_DROP = 0.08
ASIDE_ROOM, ASIDE_GAP = 0.3, 0.06
ASIDE_FURTHER, ASIDE_DOWN = 0.25, 0.7
ASIDE_NEAR, ASIDE_LOW_WINCH, ASIDE_OTHER = 0.12, 0.7, 0.15
SAME_HEIGHT = 0.05
FLAT_LEAD = R * (3 + math.pi * 2.1 * 0.5 + 1.25 * math.sqrt((2 * math.pi * 2.1) ** 2 + 2.2 ** 2)) + 0.25 + 0.1
# bounds half sizes -> Ring, BandMin, BandMax, Barrel, handle start, clear end (Tails.StockDrums)
STOCK = [
    (0.110, 0.197, 0.096, 0.110, -0.055, -0.004, 0.057, 0.103, 0.085),
    (0.110, 0.197, 0.288, 0.110, -0.150, -0.004, 0.057, 0.103, 0.085),
    (0.125, 0.181, 0.091, 0.121, -0.053, -0.005, 0.065, 0.098, 0.078),
    (0.144, 0.142, 0.093, 0.104, -0.045, 0.064, 0.018, 0.105, 0.105),
    (0.158, 0.157, 0.116, 0.114, -0.049, 0.097, 0.020, 0.141, 0.141),
    (0.196, 0.192, 0.133, 0.145, -0.064, 0.092, 0.026, 0.152, 0.152),
    (0.216, 0.231, 0.146, 0.163, -0.070, 0.101, 0.028, 0.167, 0.167),
    (0.216, 0.231, 0.153, 0.163, -0.070, 0.116, 0.028, 0.182, 0.182),
    (0.240, 0.240, 0.116, 0.149, -0.064, -0.012, 0.077, 0.111, 0.078),
    (0.306, 0.306, 0.174, 0.189, -0.096, -0.018, 0.098, 0.166, 0.117),
]


def try_deck(p, above, below):
    d, hit, name = E.cast(p + UP * above, -UP, above + below)
    return None if d == math.inf else hit


def stays(a, b):
    step = b - a
    n = np.linalg.norm(step)
    if n > 1e-4 and E.cast(a + UP * STEP, step / n, n + R)[0] != math.inf:
        return None
    d, hit, name = E.cast(b + UP * STEP, -UP, STEP * 2 + R)
    return None if d == math.inf else hit + UP * R


def flat_fits(start, w, back):
    spread = R * BUNDLE
    across = np.cross(UP, w) * (COIL_HALF * 1.08 + spread)
    wide = start + w * (COIL_HEIGHT * 0.66)
    reach = COIL_HEIGHT * 1.08 + spread
    tip = np.cross(UP, w) * spread
    for name, b in (("tip", start + w * reach), ("tip+", start + w * reach + tip), ("tip-", start + w * reach - tip),
                    ("left", wide + across), ("right", wide - across), ("behind", start - w * back)):
        if stays(start, b) is None:
            return name
    return None


def hang_of(name, mesh, m, c, e, act):
    """Where a level-axle winch's coil hangs (Tails.HangPoints), or None for an upright winch."""
    r = m[:3, :3]
    scale = np.linalg.norm(r[:, 0])
    z = r[:, 2] / np.linalg.norm(r[:, 2])
    if abs(z[1]) >= 0.7071:  # across.sqrMagnitude > 0.5: upright
        return None
    # The open side: nothing of the boat close beyond it.
    center = (m @ np.array([0, 0, c[2], 1.0]))[:3]
    reach = e[2] * scale + 0.5
    plus, minus = E.cast(center, z, reach)[0], E.cast(center, -z, reach)[0]
    out = 1.0 if plus > minus else -1.0
    axle = z * out
    row = [s for s in STOCK if abs(e[0] - s[0]) <= 0.002 and abs(e[1] - s[1]) <= 0.002 and abs(e[2] - s[2]) <= 0.002]
    drum = min(e[0], e[1]) * scale
    front = (m @ np.array([0, 0, (c[2] + e[2]) if out > 0 else (c[2] - e[2]), 1.0]))[:3] + axle * 0.02
    reach_h = max(abs(c[0]) + e[0], abs(c[1]) + e[1]) * scale
    grooved = bool(row) and out > 0
    if grooved:
        s = row[0]
        barrel = min(s[6], s[3]) * scale
        face = (m @ np.array([0, 0, s[5], 1.0]))[:3]
        hub = face + axle * (1.05 * R)
        drop = max(barrel + R + BIGHT_DROP, reach_h + R + 0.01)
    else:
        hub = front
        drop = drum + R + BIGHT_DROP
    across = UP - axle * (UP @ axle)
    across /= np.linalg.norm(across)
    hook = hub - across * drop
    deck = try_deck(hook, 0.02, 1.5)
    room = None if deck is None else (hook - deck) @ UP - R
    rim = (min(row[0][6], row[0][3]) * scale if grooved else drum) + R
    front_end = (m @ np.array([0, 0, (c[2] + e[2]) if out > 0 else (c[2] - e[2]), 1.0]))[:3]
    back_end = (m @ np.array([0, 0, (c[2] - e[2]) if out > 0 else (c[2] + e[2]), 1.0]))[:3]
    ax = axle - UP * (axle @ UP)
    ax /= np.linalg.norm(ax)
    return dict(name=name, mesh=mesh, m=m, act=act, axle=axle, ax=ax, side=np.cross(UP, ax), hub=hub, hook=hook,
                drop=drop, reach_h=reach_h, deck=deck, room=room, rim=rim, front=front_end, back=back_end,
                sweep=max(0.05, rim, reach_h))


def hank_box(h, hook):
    """Tails.HankBoxAt: center, axes (side, up, outward), half sizes."""
    tall = COIL_HEIGHT * 1.03
    if h["deck"] is not None:
        tall = min(max((hook - h["deck"]) @ UP - R, 0.05), tall)
    wide = COIL_HALF * 1.08 + R * 3
    deep = R * BUNDLE + R * 2
    c = hook - UP * (tall * 0.5) + h["ax"] * (deep * 0.5)
    return c, (h["side"], UP, h["ax"]), np.array([wide, tall * 0.5, deep * 0.5])


def boxes_meet(a, b):
    """Tails.BoxesMeet: both upright, so heights overlap and the level rectangles have no gap along any side's way."""
    (c, (x, y, z), h), (oc, (ox, oy, oz), oh) = a, b
    d = oc - c
    if abs(d @ y) > h[1] + oh[1]:
        return False
    for ax in (x, z, ox, oz):
        mine = h[0] * abs(x @ ax) + h[2] * abs(z @ ax)
        theirs = oh[0] * abs(ox @ ax) + oh[2] * abs(oz @ ax)
        if abs(d @ ax) > mine + theirs:
            return False
    return True


def box_meets_drum(box, back, front, radius):
    """Tails.BoxMeetsDrum: every 3 cm along the drum's axis, the box's nearest point to it."""
    c, (side, up, out), half = box
    axis = front - back
    length = np.linalg.norm(axis)
    if length < 1e-4:
        return False
    axis = axis / length
    to_c = c - back
    at = min(max(to_c @ axis, 0.0), length)
    if np.linalg.norm(to_c - axis * at) > radius + np.linalg.norm(half):
        return False
    n = min(max(int(math.ceil((length + 0.04) / 0.03)) + 1, 3), 60)
    for i in range(n):
        a = back + axis * (-0.02 + (length + 0.04) * i / (n - 1))
        d = a - c
        q = c + sum(ax * max(-hh, min(hh, d @ ax)) for ax, hh in zip((side, up, out), half))
        e = q - back
        along = e @ axis
        if along < -0.02 or along > length + 0.02:
            continue
        if np.linalg.norm(e - axis * along) < radius:
            return True
    return False


def same(a, b):
    return a["name"] == b["name"] and np.allclose(a["m"], b["m"])


def low(h):
    return h["room"] is not None and h["room"] < ASIDE_ROOM


# Every level-axle winch is looked at; only those switched on in the file are in another's way.
HANGS = [h for h in (hang_of(*w) for w in E.WINCHES) if h is not None]
SHIFT = {id(h): np.zeros(3) for h in HANGS}
ACT = {id(h): h["act"] for h in HANGS}
ASIDE = {}      # id -> (tag, spot, lie)
UPS = {}        # id -> (height, on, hook): hung on its own rope above it (Tails.FindUp)


def hook_now(h):
    return h["hook"] + SHIFT[id(h)]


FLAT_HIGH = 0.15


def flat_room(aside):
    """Tails.FlatRoom: a coil coiled down on the deck, as an upright box."""
    tag, spot, lie = aside
    reach_c = COIL_HEIGHT * 1.08 + R * BUNDLE
    half = COIL_HALF * 1.08 + R * BUNDLE
    back = R * (BUNDLE + 1)
    c = spot + lie * ((reach_c - back) * 0.5) + UP * (FLAT_HIGH * 0.5 - R)
    return c, (np.cross(UP, lie), UP, lie), np.array([half, FLAT_HIGH * 0.5, (reach_c + back) * 0.5])


def hangs_into(h, hook):
    """Tails.HangsInto."""
    box = hank_box(h, hook)
    for o in HANGS:
        if same(o, h) or not o["act"]:
            continue
        if np.linalg.norm(o["front"] - box[0]) > 3:
            continue
        if box_meets_drum(box, o["back"], o["front"], o["sweep"] + R):
            return "drum of " + o["name"]
        if id(o) in ASIDE:
            if boxes_meet(box, flat_room(ASIDE[id(o)])):
                return "coil on the deck of " + o["name"]
            continue
        if id(o) in UPS:
            if boxes_meet(box, hank_box(o, UPS[id(o)][2])):
                return "coil hung up the rope of " + o["name"]
            continue
        if (o["hook"] - h["hook"]) @ UP >= -SAME_HEIGHT:
            continue
        if boxes_meet(box, hank_box(o, hook_now(o))):
            return "coil of " + o["name"]
    return None


def pinned(o, h):
    """Tails.Pinned: o has another coil beside it on its far side from h."""
    obox = hank_box(o, o["hook"])
    way = (h["hook"] - o["hook"]) @ o["side"]
    for q in HANGS:
        if same(q, h) or same(q, o) or not q["act"] or id(q) in ASIDE or id(q) in UPS:
            continue
        if abs((q["hook"] - o["hook"]) @ UP) > SAME_HEIGHT or np.linalg.norm(q["hook"] - o["hook"]) > 2:
            continue
        if ((q["hook"] - o["hook"]) @ o["side"]) * way >= 0:
            continue
        if boxes_meet(obox, hank_box(q, q["hook"])):
            return True
    return False


def hangs_free(h, hook):
    """Tails.HangsFree: nothing of the boat from the drum to the top, and deck under it."""
    to = hook + UP * 0.02 - h["hub"]
    n = np.linalg.norm(to)
    if n > 1e-3 and E.cast(h["hub"], to / n, n)[0] != math.inf:
        return False
    across = hook - h["hook"]
    n = np.linalg.norm(across)
    if n > 1e-3 and E.cast(h["hook"] + UP * 0.02, across / n, n)[0] != math.inf:
        return False
    d, hit, _ = E.cast(hook + UP * 0.02, -UP, 1.52)
    if d == math.inf:
        return False
    return h["deck"] is None or abs((hit - h["deck"]) @ UP) <= STEP


def outside(d, lie, acr, back, reach, half):
    al = d @ lie
    return math.hypot(max(0.0, -back - al, al - reach), max(0.0, abs(d @ acr) - half))


FALL_PIECES = 12


def fall_at(frm, to, f, out_first=False):
    """Tails.FallAt: straight down off the drum to a knee, curving onto the deck into the coil's top; or with out_first,
    out over a step's edge and down."""
    if out_first:
        over = to + UP * (((frm - to) @ UP) * 0.6)
        return (1 - f) ** 2 * frm + 2 * (1 - f) * f * over + f * f * to
    drop = max(0.0, (frm - to) @ UP)
    corner = frm - UP * drop
    across = np.linalg.norm(to - corner)
    knee_up = min(across, drop)
    knee = corner + UP * knee_up
    straight = drop - knee_up
    curved = (knee_up + across) * 0.8
    split = straight / (straight + curved) if straight + curved > 1e-4 else 0.0
    if f <= split and split > 0:
        return frm + (knee - frm) * (f / split)
    g = (f - split) / (1 - split) if split < 1 else 1.0
    return (1 - g) ** 2 * knee + 2 * (1 - g) * g * corner + g * g * to


def fall_misses_own(h, frm, to, out_first=False):
    """Tails.FallMissesOwn."""
    axis = h["front"] - h["back"]
    length = np.linalg.norm(axis)
    if length < 1e-4:
        return True
    axis = axis / length
    leaves = (frm - h["back"]) @ axis
    reach = max(h["reach_h"], h["rim"]) + R
    for i in range(1, FALL_PIECES + 1):
        d = fall_at(frm, to, i / FALL_PIECES, out_first) - h["back"]
        along = d @ axis
        if along <= leaves + 0.02 or along < length - 0.08 or along > length + 0.02:
            continue
        if np.linalg.norm(d - axis * along) < reach:
            return False
    return True


def drop_clear(frm, to, out_first=False):
    prev = frm
    for i in range(1, FALL_PIECES + 1):
        f = i / FALL_PIECES
        q = fall_at(frm, to, f, out_first)
        st = q - prev
        ln = np.linalg.norm(st) - (STEP if i == FALL_PIECES else 0)
        if ln > 1e-4 and E.cast(prev, st / np.linalg.norm(st), ln)[0] != math.inf:
            return False
        prev = q
    return True


def misses_drums(h, frm, to, out_first=False):
    for o in HANGS:
        if same(o, h) or not o["act"] or (o["hub"] - frm) @ UP > -0.05:
            continue
        sweep = o["sweep"] + R
        for i in range(1, FALL_PIECES + 1):
            q = fall_at(frm, to, i / FALL_PIECES, out_first)
            if np.linalg.norm(q - o["hub"]) < sweep:
                return False
    return True


UP_HEIGHTS = (1.35, 1.5, 1.2, 1.65, 1.8)
UP_LEAN = 0.6


def belay_of(h):
    """GPButtonRopeWinch.AttachToController: the rope's own end at the winch, 6 cm along its right."""
    m = h["m"]
    right = m[:3, 0] / np.linalg.norm(m[:3, 0])
    return m[:3, 3] + right * 0.06


def place_up(h, why):
    """Tails.FindUp: (height, on, hook) or None, for a halyard winch, its rope straight up from its belay."""
    if "reef" not in h["name"].lower():
        why.append("rope runs across")
        return None
    belay = belay_of(h)
    foot_hit = try_deck(belay, 0.1, 2.5)
    if foot_hit is None:
        why.append("no deck under the belay")
        return None
    ax, side = h["ax"], h["side"]
    wide = COIL_HALF * 1.08 + R * 3
    deep = R * BUNDLE + R * 2
    tall = COIL_HEIGHT * 1.03
    heights = list(UP_HEIGHTS)
    if id(h) in UPS:
        heights.insert(0, UPS[id(h)][0])
    for height in heights:
        want = foot_hit @ UP + height
        rise = want - belay @ UP
        if rise < 0.05:
            why.append("%.2f below the belay" % height)
            continue
        on = belay + UP * rise
        hook = on + ax * (R * 2.2 + R)
        n = np.linalg.norm(hook - on)
        if E.cast(on, (hook - on) / n, n)[0] != math.inf:
            why.append("%.2f boat between the rope and the coil" % height)
            continue
        blocked = None
        for sx in (-1, 1):
            for z in (0.0, deep):
                base = hook + ax * z
                corner = base + side * (sx * wide)
                if E.cast(base, side * sx, wide)[0] != math.inf or E.cast(corner, -UP, tall)[0] != math.inf:
                    blocked = "boat in the coil's room"
        if E.cast(hook + ax * deep, -UP, tall)[0] != math.inf:
            blocked = "boat in the coil's room"
        if blocked:
            why.append("%.2f %s" % (height, blocked))
            continue
        d, hit, _ = E.cast(hook + UP * 0.02, -UP, height + 0.6)
        if d == math.inf or abs((hit - foot_hit) @ UP) > STEP:
            why.append("%.2f no deck under it at the winch's foot" % height)
            continue
        box = hank_box(h, hook)
        if box_meets_drum(box, h["back"], h["front"], h["sweep"] + R):
            why.append("%.2f its own drum" % height)
            continue
        into = None
        near = foot_hit + UP * 1.2
        for o in HANGS:
            if same(o, h) or not o["act"]:
                continue
            if np.linalg.norm(o["front"] - near) > 3:
                continue
            if box_meets_drum(box, o["back"], o["front"], o["sweep"] + R):
                into = "drum of " + o["name"]
                break
            if id(o) in ASIDE:
                if boxes_meet(box, flat_room(ASIDE[id(o)])):
                    into = "coil on the deck of " + o["name"]
                    break
                continue
            ohook = UPS[id(o)][2] if id(o) in UPS else o["hook"]
            if o["deck"] is not None and boxes_meet(box, hank_box(o, ohook)):
                into = "coil of " + o["name"]
                break
        if into:
            why.append("%.2f into %s" % (height, into))
            continue
        return (height, on, hook)
    return None


def place_aside(h, why):
    """Tails.FindAside for a winch with too little room: (tag, spot, lie) or None."""
    foot_hit = try_deck(h["hub"], 0.1, 2.5)
    if foot_hit is None:
        why.append("no deck under the belay")
        return None
    foot = foot_hit + UP * R
    belay = h["hub"]
    ax, side = h["ax"], h["side"]
    half = COIL_HALF * 1.08 + R * BUNDLE
    back = R * (BUNDLE + 1)
    reach_c = COIL_HEIGHT * 1.08 + R * BUNDLE
    inside = max(0.0, (h["front"] - foot) @ ax) + ASIDE_NEAR
    beside = max(h["reach_h"], h["rim"]) + ASIDE_NEAR * 0.5

    def room_toward(lie, toward):
        along = lie @ toward
        return back * max(0.0, along) + reach_c * max(0.0, -along) + half * abs(np.cross(UP, lie) @ toward)
    bow, starboard = np.array([0, 0, 1.0]), np.array([1.0, 0, 0])

    def try_at(tag, toward, lie, at):
        found = try_deck(foot + toward * at, 0.3, ASIDE_DOWN + 0.1)
        if found is None:
            why.append("%s no deck" % tag)
            return None
        spot = found + UP * R
        rise = (spot - foot) @ UP
        if rise > 0.25 or rise < -ASIDE_DOWN:
            why.append("%s deck %.2f off level" % (tag, rise))
            return None
        acr = np.cross(UP, lie)
        if box_meets_drum(flat_room((tag, spot, lie)), h["back"], h["front"], max(h["reach_h"], h["rim"]) + R):
            why.append("%s under its own drum" % tag)
            return None
        for oname, omesh, om, oc, oe, oact in E.WINCHES:
            if not oact or (oname == h["name"] and np.allclose(om, h["m"])):
                continue
            d = om[:3, 3] - spot
            if d @ UP < ASIDE_LOW_WINCH and outside(d - UP * (d @ UP), lie, acr, back, reach_c, half) < ASIDE_OTHER:
                why.append("%s too near %s" % (tag, oname))
                return None
        for o in HANGS:
            if same(o, h) or not o["act"] or id(o) in ASIDE:
                continue
            hc, _, hh = hank_box(o, UPS[id(o)][2] if id(o) in UPS else o["hook"])
            if (hc - spot) @ UP - hh[1] > 0.15:
                continue
            d = hc - spot
            if outside(d - UP * (d @ UP), lie, acr, back, reach_c, half) < hh[0] + ASIDE_OTHER:
                why.append("%s under %s's coil" % (tag, o["name"]))
                return None
        for oid, (otag, ospot, olie) in ASIDE.items():
            if oid == id(h) or not ACT[oid]:
                continue
            if (outside(ospot + olie * (reach_c * 0.5) - spot, lie, acr, back, reach_c, half) < half + ASIDE_OTHER
                    or outside(spot + lie * (reach_c * 0.5) - ospot, olie, np.cross(UP, olie), back, reach_c, half) < half + ASIDE_OTHER):
                why.append("%s too near another coil" % tag)
                return None
        land = spot
        out_first = rise < -STEP
        if out_first:
            land = None
            dd = 0.15
            while dd < at - 0.1 and land is None:
                f = try_deck(foot + toward * dd, 0.3, ASIDE_DOWN + 0.1)
                if f is not None and abs((f + UP * R - spot) @ UP) <= STEP:
                    land = f + UP * R
                dd += 0.1
            if land is None:
                why.append("%s no deck at the step's foot" % tag)
                return None
            run = spot - land
            if np.linalg.norm(run) > 1e-3 and E.cast(land + UP * STEP, run / np.linalg.norm(run), np.linalg.norm(run))[0] != math.inf:
                why.append("%s run on the lower deck blocked" % tag)
                return None
        if not drop_clear(belay, land, out_first):
            why.append("%s drop meets the boat" % tag)
            return None
        if not misses_drums(h, belay, land, out_first):
            why.append("%s drop meets a winch below" % tag)
            return None
        if not fall_misses_own(h, belay, land, out_first):
            why.append("%s drop through its own handles" % tag)
            return None
        bad = flat_fits(spot, lie, back)
        if bad:
            why.append("%s no room at %s" % (tag, bad))
            return None
        return (tag, spot, lie)

    # Its twin's place, mirrored, first; then where it lies now.
    mirror = np.array([-1.0, 1.0, 1.0])
    if abs(h["hub"][0]) >= 0.05:
        for o in HANGS:
            if id(o) not in ASIDE or o["mesh"] != h["mesh"] or np.linalg.norm(o["hub"] * mirror - h["hub"]) > 0.1 \
                    or (o["ax"] * mirror) @ h["ax"] < 0.95:
                continue
            otag, ospot, olie = ASIDE[id(o)]
            d = ospot * mirror - foot
            d = d - UP * (d @ UP)
            if np.linalg.norm(d) > 0.01:
                got = try_at("twin", d / np.linalg.norm(d), olie * mirror, np.linalg.norm(d))
                if got:
                    return got
            break
    if id(h) in ASIDE:
        otag, ospot, olie = ASIDE[id(h)]
        d = ospot - foot
        d = d - UP * (d @ UP)
        if np.linalg.norm(d) > 0.01:
            got = try_at(otag, d / np.linalg.norm(d), olie, np.linalg.norm(d))
            if got:
                return got
    off = h["hub"][0]
    outb = starboard * (1 if off > 0 else -1) if abs(off) > 0.05 else None
    cands = []
    for k, turn in enumerate((90.0, 45.0, 0.0, 135.0)):
        a, b = E.rot_about_up(ax, turn), E.rot_about_up(ax, -turn)
        ahead = (a - b) @ bow
        if ahead < -0.01 or (ahead <= 0.01 and (a - b) @ starboard < 0):
            a, b = b, a
        for s_i, toward in enumerate([a, b] if 0 < turn < 180 else [a]):
            across_it = outb is not None and toward @ outb < -0.01
            cands.append(((100 if across_it else 0) + k * 10 + s_i, turn, "ab"[s_i], toward))
    cands.sort(key=lambda c: c[0])
    for rank, turn, ab, toward in cands:
        if turn < 1:
            l = side if side @ bow >= 0 else -side
            lies = [ax, l, -l]
        else:
            lies = [toward, ax]
        for d_i in range(2):
            tag = "%d%s%s" % (turn, ab, "+" if d_i else "")
            for lie in lies:
                at = (inside if turn < 1 else beside) + room_toward(lie, toward) + d_i * ASIDE_FURTHER
                got = try_at(tag, toward, lie, at)
                if got:
                    return got
    return None


# Settle: the low ones laid down, the rest moved clear, until nothing changes.
WHY = {}
MOVED_CLEAR = {}
for rnd in range(6):
    changed = False
    for h in sorted(HANGS, key=lambda h: (h["m"][2, 3], h["m"][0, 3])):
        if h["deck"] is None:
            continue
        if low(h):
            why = []
            up = place_up(h, why)
            if up:
                if id(h) not in UPS or not np.allclose(UPS[id(h)][2], up[2]):
                    UPS[id(h)] = up
                    changed = True
                if id(h) in ASIDE:
                    del ASIDE[id(h)]
                    changed = True
                WHY[id(h)] = why
                continue
            if id(h) in UPS:
                del UPS[id(h)]
                changed = True
            got = place_aside(h, why)
            WHY[id(h)] = why
            if got and (id(h) not in ASIDE or not np.allclose(ASIDE[id(h)][1], got[1])):
                ASIDE[id(h)] = got
                changed = True
            elif not got and id(h) in ASIDE:
                del ASIDE[id(h)]
                changed = True
            continue
        # It hangs on its own winch (the mod no longer moves crowded coils out).
        shift, first = np.zeros(3), None
        MOVED_CLEAR[id(h)] = first
        if not np.allclose(shift, SHIFT[id(h)], atol=1e-6):
            SHIFT[id(h)] = shift
            changed = True
    if not changed:
        break
else:
    print("NOT SETTLED: coils were still moving after 6 rounds; the game may keep moving them too.")

for h in sorted(HANGS, key=lambda h: (h["m"][2, 3], h["m"][0, 3])):
    pos = h["m"][:3, 3]
    if h["deck"] is None:
        print("%-34s at %6.2f %5.2f %6.2f: no deck under its hook" % (h["name"][:34], *pos))
        continue
    line = "%-34s %-22s at %6.2f %5.2f %6.2f axle %5.2f %5.2f %5.2f hub %.2f over the deck, room %.2f" % (
        h["name"][:34], h["mesh"][:22], *pos, *h["axle"], (h["hub"] - h["deck"]) @ UP, h["room"])
    if low(h):
        if id(h) in UPS:
            height, on, hook = UPS[id(h)]
            print(line, "-> UP its rope, top %.2f over the deck, %.2f out from it (%s)" % (
                height, (hook - on) @ h["ax"], "; ".join(WHY.get(id(h), [])[:4]) or "first height"))
            continue
        if id(h) in ASIDE:
            tag, spot, lie = ASIDE[id(h)]
            d = spot - h["hub"]
            ups = [w for w in WHY.get(id(h), []) if w[:1].isdigit() and "." in w.split(" ")[0] or w.startswith("rope ")]
            print(line, "-> ASIDE %s at %.2f %.2f %.2f, %.2f out from the drum, lying %.0f %.0f %.0f%s" % (
                tag, *spot, math.hypot(d[0], d[2]), *lie, (" (not up: %s)" % "; ".join(ups[:9])) if ups else ""))
        else:
            print(line, "-> no place:", "; ".join(WHY.get(id(h), [])[:10]))
        continue
    sh = SHIFT[id(h)]
    out_m, across_m = sh @ h["ax"], abs(sh @ h["side"])
    if np.linalg.norm(sh) < 1e-6:
        if "--all" in sys.argv or MOVED_CLEAR.get(id(h)):
            print(line, "-> hangs" + ("" if not MOVED_CLEAR.get(id(h)) else
                                     " (into %s, nothing clears)" % MOVED_CLEAR[id(h)]))
        continue
    print(line, "-> hangs out %.2f across %.2f (clear of %s)" % (out_m, across_m, MOVED_CLEAR.get(id(h)) or "a coil beside it"))

# Coils at one height still hanging through each other after settling (rows of three or more, unevenly spaced).
hung = [h for h in HANGS if h["act"] and h["deck"] is not None and id(h) not in ASIDE]
for i, a in enumerate(hung):
    for b in hung[i + 1:]:
        if abs((a["hook"] - b["hook"]) @ UP) > SAME_HEIGHT:
            continue
        if boxes_meet(hank_box(a, hook_now(a)), hank_box(b, hook_now(b))):
            print("STILL OVERLAP: %s and %s" % (a["name"], b["name"]))
