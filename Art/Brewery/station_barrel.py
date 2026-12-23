"""The beer barrel on its cradle, the tap and the hammer, the crate, and what is carried: bucket, bottles, recipe."""
import math

from kit import Model, axes, turn
from mathutils import Vector
from station_kettle import mash

AXIS_Y, BACK, FRONT = .74, -.56, .38
STAVES = 22


def belly(t):
    """The barrel's radius along its length, 0 to 1."""
    return .300 + .066 * math.sin(math.pi * min(max(t, 0), 1)) ** .85


def barrel():
    m = Model("barrel", 13)
    r = m.r
    length = FRONT - BACK
    parts = 12
    # Every stave is a plank of its own, bent with the belly and cut at its long edges.
    for k in range(STAVES):
        a0, a1 = 2 * math.pi * k / STAVES, 2 * math.pi * (k + 1) / STAVES
        gap, out = .0042, r.uniform(-.0015, .0020)
        stave(m, a0, a1, gap, out, length, parts)
    for z, face in ((FRONT - .034, 1), (BACK + .034, -1)):
        head(m, z, belly(0) - .024, face)
    ahead = axes((0, 0, 1))
    for t, wide in ((.030, .046), (.150, .036), (.270, .036), (.730, .036), (.850, .036), (.970, .046)):
        a, b = max(0, t - wide / 2 / length), min(1, t + wide / 2 / length)
        m.lathe([(belly(a) - .008, length * a), (belly(a) + .0075, length * a), (belly(b) + .0075, length * b), (belly(b) - .008, length * b)], "iron", m.tone(.5, .08), 66, (0, AXIS_Y, BACK), ahead, cut=.0025)
        spot = r.uniform(.5, 1.1)
        for q in (-1, 1):
            for w in (-.28, .28):
                a_ = spot + q * .040
                out = Vector((math.cos(a_), math.sin(a_), 0))
                m.rivet(Vector((0, AXIS_Y, BACK + length * (a + b) / 2 + w * wide)) + out * (belly((a + b) / 2) + .0070), out, .0068, "iron", .85)
    # The bung's wooden collar on top.
    m.lathe([(.024, -.02), (.050, -.02), (.050, .008), (.042, .014), (.024, .014)], "darkoak", .8, 24, (0, AXIS_Y + .3645, -.09), cut=.003)
    cradle(m)
    return m


def stave(m, a0, a1, gap, out, length, parts):
    import bmesh
    bm = bmesh.new()
    rings = []
    thick, cut = .024, .0045
    for i in range(parts + 1):
        t = i / parts
        rad = belly(t) + out
        half = (a1 - a0) / 2 - gap / 2 / rad
        mid = (a0 + a1) / 2
        ring = []
        for ang, rr in ((-half, rad - cut), (-half + cut / rad, rad), (0, rad + .0012), (half - cut / rad, rad), (half, rad - cut), (half, rad - thick), (-half, rad - thick)):
            ring.append(bm.verts.new((math.cos(mid + ang) * rr, math.sin(mid + ang) * rr, length * t)))
        rings.append(ring)
    n = len(rings[0])
    for low, high in zip(rings, rings[1:]):
        for k in range(n):
            bm.faces.new((low[k], low[(k + 1) % n], high[(k + 1) % n], high[k]))
    bm.faces.new(rings[0])
    bm.faces.new(rings[-1])
    m._done(bm, "oak", m.tone(.5, .24), "z", None, (0, AXIS_Y, BACK), sharp=30)


def head(m, z, radius, face):
    """A round end of boards, each cut at its edges."""
    # An odd number: the brand stands on a board, not on a joint.
    count = 7
    wide = 2 * radius / count
    for i in range(count):
        x0, x1 = -radius + i * wide + .0016, -radius + (i + 1) * wide - .0016
        half = lambda x: math.sqrt(max(0.0, radius * radius - x * x))
        steps = 7
        xs = [x0 + (x1 - x0) * q / steps for q in range(steps + 1)]
        ring = [(x, -half(x)) for x in xs] + [(x, half(x)) for x in reversed(xs)]
        clean = [p for j, p in enumerate(ring) if j == 0 or (Vector(p) - Vector(ring[j - 1])).length > .0015]
        m.plate(clean, .020, "oak", m.tone(.55, .22), bevel=.0045, at=(0, AXIS_Y, z - face * .003 + m.r.uniform(-.0012, .0012)), grain="y")


def cradle(m):
    for z in (-.36, .18):
        rad = belly((z - BACK) / (FRONT - BACK))
        m.box((-.415, .280, z - .044), (.415, .368, z + .044), "darkoak", .62, .010, wob=.0016)
        for sx in (-1, 1):
            m.box((sx * .365 - .044, 0, z - .044), (sx * .365 + .044, .560, z + .044), "oak", m.tone(.42, .1), .010, wob=.0018)
            m.box((sx * .365 - .049, 0, z - .049), (sx * .365 + .049, .055, z + .049), "iron", .42, .005)
            for y in (.305, .343):
                m.bolt((sx * .365, y, z + .044), (0, 0, 1), .0095, "iron", .65)
            a = math.radians(-52)
            touch = Vector((sx * math.cos(a) * rad, AXIS_Y + math.sin(a) * rad, z))
            tilt = turn((0, 0, 1), math.degrees(math.atan2(math.sin(a), sx * math.cos(a))) - 90)
            m.box((-.095, -.004, -.038), (.095, .088, .038), "oak", .55, .009, tilt, touch, wob=.0012)
    for sx in (-1, 1):
        m.box((sx * .365 - .034, .095, -.38), (sx * .365 + .034, .175, .52), "darkoak", .55, .009, wob=.0016)
        m.box((sx * .20 - .026, .092, .14), (sx * .20 + .026, .158, .60), "darkoak", .65, .008, wob=.0014)
    m.box((-.37, .095, .11), (.37, .165, .165), "darkoak", .5, .008, wob=.0014)
    # The shelf for the bottle under the tap with its drip grate.
    for i in range(3):
        m.box((-.25, .152, .372 + i * .085 + .002), (.25, .181, .372 + (i + 1) * .085 - .002), "oak", m.tone(.58, .15), .007, wob=.0014)
    m.box((-.095, .176, .392), (.095, .187, .578), "iron", .30, .003)
    for x0, x1, z0, z1 in ((-.095, .095, .392, .404), (-.095, .095, .566, .578), (-.095, -.083, .392, .578), (.083, .095, .392, .578)):
        m.box((x0, .184, z0), (x1, .1965, z1), "iron", .55, .003)
    for i in range(7):
        m.rod((-.086, .1925, .420 + i * .0215), (.086, .1925, .420 + i * .0215), .0045, "steel", .5, 8, cut=0)


def cork():
    """The plug in the hole where the tap goes; its front at z 0."""
    m = Model("cork", 14)
    z = axes((0, 0, 1))
    m.lathe([(0, -.04), (.020, -.04), (.024, .014), (.020, .019), (0, .019)], "cork", .6, 20, (0, 0, 0), z)
    m.lathe([(.023, -.004), (.044, -.004), (.044, .006), (.038, .010), (.023, .010)], "brass", .5, 26, (0, 0, 0), z)
    for k in range(4):
        a = math.pi / 4 + k * math.pi / 2
        m.rivet((math.cos(a) * .0335, math.sin(a) * .0335, .0095), (0, 0, 1), .0040, "brass", .85)
    return m


def tap():
    """The brass tap, its thread at the origin, pointing to the player; the lever is a part of its own."""
    m = Model("tap", 15)
    z = axes((0, 0, 1))
    m.lathe([(0, -.045), (.013, -.045), (.019, .0), (.031, .002), (.031, .014), (.024, .020), (.0175, .024), (.0165, .046), (.021, .052), (.021, .058), (.017, .062), (.0215, .068), (.0265, .079), (.0215, .090), (.016, .096), (.016, .118), (.012, .127), (0, .130)],
            "brass", .56, 28, (0, 0, 0), z, cut=.0015)
    m.tube([(0, .0, .100), (0, -.010, .1075), (0, -.026, .108), (0, -.058, .108)], [.012, .0135, .0135, .0115], "brass", .6, 16)
    m.lathe([(.008, -.064), (.0155, -.064), (.0155, -.050), (.008, -.050)], "brass", .75, 20, (0, 0, .108), cut=.0015)
    m.lathe([(0, 0), (.0165, 0), (.0165, .012), (.0130, .016), (.0130, .028), (.0100, .034), (0, .034)], "brass", .7, 6, (0, .018, .079), cut=.0015, sharp=30)
    return m


def taphandle():
    m = Model("taphandle", 16)
    m.lathe([(0, 0), (.0085, 0), (.0070, .012), (.0085, .026), (0, .028)], "brass", .65, 16, cut=0)
    m.lathe([(0, -.056), (.0070, -.056), (.0125, -.046), (.0115, -.022), (.0085, -.006), (.0085, .006), (.0115, .022), (.0125, .046), (.0070, .056), (0, .056)], "darkoak", .75, 20, (0, .034, 0), axes((1, 0, 0)), cut=0, sharp=60)
    m.lathe([(.007, -.006), (.0118, -.006), (.0118, .006), (.007, .006)], "brass", .75, 18, (0, .034, 0), axes((1, 0, 0)), cut=.0012)
    return m


def mallet():
    """The wooden hammer; its grip's end at the origin, the head up, its face to -z."""
    m = Model("mallet", 17)
    m.tube([(0, 0, 0), (0, .006, 0), (0, .02, 0), (0, .10, 0), (0, .20, 0), (0, .262, 0), (0, .300, 0), (0, .404, 0), (0, .408, 0)], [.0125, .0155, .0178, .0152, .0132, .0150, .0170, .0165, .0145], "oak", .72, 24)
    for i in range(7):
        m.tube([(math.cos(a) * .0165, .045 + i * .0082, math.sin(a) * .0165) for a in [2 * math.pi * k / 14 for k in range(14)]], .0045, "rope", m.tone(.5), 8, ring=True)
    # The head is turned from one log: a round body, both ends sawn across and worn round at the edge.
    m.lathe([(0, -.074), (.0520, -.074), (.0555, -.050), (.0575, 0), (.0555, .050), (.0520, .074), (0, .074)], "oak", .42, 48, (0, .33, 0), axes((0, 0, 1)), cut=.0015)
    for s in (-1, 1):
        m.start = (0, .012 * s, .009)
        m.lathe([(0, .070), (.0500, .070), (.0500, .0835), (.0478, .0868), (.0440, .0882), (0, .0890)], "endgrain", .52, 48, (0, .33, 0), axes((0, 0, s)), cut=0, sharp=60)
    m.start = None
    # The handle goes through it: an iron eye below, the end with its wedge above.
    m.lathe([(.0160, -.0635), (.0235, -.0635), (.0245, -.0600), (.0245, -.0500), (.0160, -.0500)], "iron", .5, 28, (0, .33, 0), cut=.001)
    m.lathe([(.0160, .0500), (.0215, .0500), (.0215, .0585), (.0205, .0605), (.0160, .0605)], "iron", .5, 28, (0, .33, 0), cut=.001)
    for z in (-.060, .060):
        m.lathe([(.046, -.0095), (.0580, -.0095), (.0580, .0095), (.046, .0095)], "iron", .5, 48, (0, .33, z), axes((0, 0, 1)), cut=.0018)
        for k in range(3):
            a = 2 * math.pi * k / 3 + .5
            out = Vector((math.cos(a), math.sin(a), 0))
            m.rivet(Vector((0, .33, z)) + out * .0575, out, .0045, "iron", .85)
    # The wedge that spreads the handle in the head.
    m.box((-.0022, .400, -.0125), (.0022, .4105, .0125), "steel", .6, .001)
    return m


def airlock():
    """The bung and its brass collar on top of the barrel; the glass is a part of its own."""
    m = Model("airlock", 18)
    m.lathe([(0, -.03), (.021, -.03), (.029, .020), (.024, .027), (0, .027)], "cork", .6, 24)
    m.lathe([(0, .020), (.013, .020), (.013, .034), (.010, .038), (0, .038)], "brass", .65, 18)
    return m


def airlockglass():
    m = Model("airlockglass", 19)
    path = [(0, .02, 0), (0, .10, 0)]
    path += [(.030 - .030 * math.cos(t), .10 + .030 * math.sin(t), 0) for t in [.3 + (math.pi - .3) * k / 9 for k in range(10)]]
    path += [(.060, .075, 0)]
    path += [(.090 - .030 * math.cos(t), .070 - .030 * math.sin(t), 0) for t in [.2 + (math.pi - .2) * k / 9 for k in range(10)]]
    path += [(.120, .125, 0)]
    m.tube(path, .0068, "glass", .8, 14)
    for y, x in ((.085, .060), (.088, .120)):
        m.lathe([(0, -.020), (.009, -.017), (.0145, -.008), (.0155, 0), (.0145, .008), (.009, .017), (0, .020)], "glass", .85, 20, (x, y, 0), cut=0, sharp=0)
    m.lathe([(.004, -.004), (.0095, -.004), (.0095, .004), (.004, .004)], "glass", .9, 16, (.120, .125, 0), cut=.001)
    return m


CRATE = (.66, .40, .02)
SLOT = .092


def crate():
    """The crate for twelve bottles on its stand; the middle of its floor at CRATE."""
    m = Model("crate", 8)
    x, y, z = CRATE
    hx, hz = 1.5 * SLOT + .016, 2 * SLOT + .016
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.box((x + sx * (hx - .02) - .024, 0, z + sz * (hz - .02) - .024), (x + sx * (hx - .02) + .024, y - .02, z + sz * (hz - .02) + .024), "oak", m.tone(.4, .1), .007, wob=.0014)
        m.box((x + sx * (hx - .02) - .014, .115, z - hz + .02), (x + sx * (hx - .02) + .014, .175, z + hz - .02), "darkoak", .55, .006, wob=.0012)
    for sz in (-1, 1):
        m.box((x - hx + .02, .120, z + sz * (hz - .02) - .014), (x + hx - .02, .170, z + sz * (hz - .02) + .014), "darkoak", .55, .006, wob=.0012)
    m.box((x - hx - .018, y - .040, z - hz - .018), (x + hx + .018, y - .006, z + hz + .018), "darkoak", .75, .009, wob=.0014)
    for i in range(3):
        m.box((x - hx + 2 * hx / 3 * i + .001, y - .012, z - hz + .004), (x - hx + 2 * hx / 3 * (i + 1) - .001, y, z + hz - .004), "oak", m.tone(.4, .12), .002)
    for low, high in ((.002, .062), (.074, .136)):
        for sx in (-1, 1):
            m.box((x + sx * (hx - .013), y + low, z - hz - .002), (x + sx * hx, y + high, z + hz + .002), "oak", m.tone(.62, .18), .005, wob=.0012)
        for sz in (-1, 1):
            m.box((x - hx + .002, y + low, z + sz * (hz - .013)), (x + hx - .002, y + high, z + sz * hz), "oak", m.tone(.62, .18), .005, wob=.0012)
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.box((x + sx * (hx - .026) - .012, y, z + sz * (hz - .026) - .012), (x + sx * (hx - .026) + .012, y + .143, z + sz * (hz - .026) + .012), "darkoak", .7, .004)
            for low in (.032, .105):
                m.rivet((x + sx * (hx - .026), y + low, z + sz * hz), (0, 0, sz), .0050, "iron", .7)
                m.rivet((x + sx * hx, y + low, z + sz * (hz - .026)), (sx, 0, 0), .0050, "iron", .7)
    for i in (-1, 0, 1):
        m.box((x - hx + .012, y - .002, z + i * SLOT - .0035), (x + hx - .012, y + .088, z + i * SLOT + .0035), "oak", m.tone(.45, .1), .0015)
    for i in (-.5, .5):
        m.box((x + i * SLOT - .0035, y - .002, z - hz + .012), (x + i * SLOT + .0035, y + .092, z + hz - .012), "oak", m.tone(.5, .1), .0015)
    return m


# ----------------------------------------------------------------------------------------------------------------------
# What is carried
# ----------------------------------------------------------------------------------------------------------------------

def wort(name="wort", full=True):
    """A wooden bucket of black wort: staves, two hoops, a rope with wooden grip."""
    m = Model(name, 6)
    staves, high = 14, .235
    q = lambda y: .097 + .031 * y / high
    for k in range(staves):
        mid, half = 2 * math.pi * (k + .5) / staves, math.pi / staves
        top = high + m.r.uniform(-.002, .003)
        points = []
        for y in (.0, top):
            for s in (-1, 1):
                gap = .0014 / q(y)
                for rad in (q(y), q(y) - .014):
                    a = mid + s * (half - gap)
                    points.append((math.cos(a) * rad, y, math.sin(a) * rad))
            points.append((math.cos(mid) * (q(y) + .0028), y, math.sin(mid) * (q(y) + .0028)))
        m.hull(points, "oak", m.tone(.56, .2), .0032, "y")
    m.lathe([(0, .010), (.094, .010), (.095, .026), (0, .026)], "darkoak", .5, 28)
    for y0, y1 in ((.028, .054), (.158, .184)):
        m.lathe([(q(y0) - .004, y0), (q(y0) + .0062, y0), (q(y1) + .0062, y1), (q(y1) - .004, y1)], "iron", .5, 42, cut=.0015)
        for s in (-.05, .05):
            out = Vector((math.cos(1.2 + s), 0, math.sin(1.2 + s)))
            m.rivet(out * (q((y0 + y1) / 2) + .0058) + Vector((0, (y0 + y1) / 2, 0)), out, .0045, "iron", .85)
    if full:
        surface(m, .1875)
    for s in (-1, 1):
        ear = [(-.017, -.060), (.017, -.060), (.017, .008), (.010, .020), (-.010, .020), (-.017, .008)]
        m.plate(ear, .008, "iron", .5, bevel=.002, spin=turn((0, 1, 0), 90), at=(s * (q(high - .02) + .004), high, 0), grain="y")
        m.rivet((s * (q(high - .04) + .0075), high - .042, 0), (s, 0, 0), .0050, "iron", .85)
        m.lathe([(.0045, -.008), (.0085, -.008), (.0085, .008), (.0045, .008)], "steel", .6, 12, (s * (q(high) + .002), high + .004, 0), axes((1, 0, 0)), cut=.001)
    hoop = [(math.cos(t) * .131, high + .004 + math.sin(t) * .092, math.sin(t) * -.035) for t in [math.pi * k / 18 for k in range(19)]]
    m.tube(hoop, .0072, "rope", .55, 10)
    a = [(math.cos(t) * .131, high + .004 + math.sin(t) * .092, math.sin(t) * -.035) for t in [math.pi * (.36 + .28 * k / 6) for k in range(7)]]
    m.tube(a, [.0110, .0135, .0140, .0140, .0140, .0135, .0110], "oak", .78, 14)
    return m


def surface(m, y):
    """The wort's surface in the bucket with its ring of foam."""
    m.lathe([(0, y - .0375), (.108, y - .0375), (.112, y + .0005), (.055, y - .001), (0, y - .0015)], "mash", .5, 32, cut=0)
    r = m.r
    for i in range(64):
        a = r.uniform(0, 2 * math.pi)
        s = r.uniform(.004, .010)
        d = (.108 - s * r.uniform(.8, 1.4)) if i < 52 else r.uniform(.02, .09)
        m.lump((math.cos(a) * d, y, math.sin(a) * d), (s, s * .5, s), "foam", m.tone(.6, .25), detail=1)


def bucket():
    """The same bucket empty; C# puts the surface into it."""
    return wort("bucket", full=False)


def wortskin():
    """The surface alone, at the origin."""
    m = Model("wortskin", 6)
    surface(m, 0.0)
    return m


NECK = .213  # the height of the bottle's mouth


def glass(m):
    m.lathe([(0, .004), (.024, .001), (.0325, .004), (.034, .014), (.034, .112), (.0332, .126), (.0295, .142), (.0225, .158), (.0170, .172), (.0145, .186), (.0140, .196), (.0172, .1985), (.0176, .2085), (.0145, NECK), (.0095, NECK), (.0095, .196), (0, .195)],
            "bottle", .55, 32, cut=.0012, sharp=50)
    parts, reach, high, low, radius = 12, math.radians(168), .108, .030, .0346
    quads = []
    for i in range(parts):
        a, b = math.pi / 2 + reach / 2 - reach * i / parts, math.pi / 2 + reach / 2 - reach * (i + 1) / parts
        p, q = ((math.cos(t) * radius, math.sin(t) * radius) for t in (a, b))
        # From the front the bottle's left is at +x in the game.
        u0, u1 = .5 * (1 - i / parts), .5 * (1 - (i + 1) / parts)
        quads.append(([(q[0], low, q[1]), (p[0], low, p[1]), (p[0], high, p[1]), (q[0], high, q[1])], [(u1, .5), (u0, .5), (u0, 0), (u1, 0)]))
    m.picture(quads)


def topper(m, at, tilt):
    """The swing top: white china with a red rubber ring."""
    spin = turn((0, 0, 1), tilt)
    m.lathe([(0, -.005), (.0095, -.005), (.0105, .0005), (0, .0005)], "rubber", .7, 18, at, spin, cut=.001)
    m.lathe([(0, 0), (.0130, 0), (.0142, .006), (.0120, .014), (.0070, .019), (0, .020)], "china", .75, 22, at, spin, cut=.001)


def wires(m, top, shut):
    for s in (-1, 1):
        low = Vector((s * .0165, .183, 0))
        high = Vector((s * .0150, NECK + .010, 0)) if shut else Vector(top) + turn((0, 0, 1), -118) @ Vector((0, .008, s * .014))
        m.tube([low, (low + high) / 2 + Vector((s * .003 if shut else 0, 0, 0)), high], .0015, "steel", .7, 7)
    m.tube([(math.cos(a) * .0164, .183, math.sin(a) * .0164) for a in [2 * math.pi * k / 18 for k in range(18)]], .0016, "steel", .7, 7, ring=True)


def beer():
    m = Model("beer", 20)
    glass(m)
    topper(m, (0, NECK, 0), 0)
    wires(m, (0, NECK, 0), True)
    return m


def beeropen():
    m = Model("beer-open", 21)
    glass(m)
    at = (.030, .176, 0)
    topper(m, at, -118)
    wires(m, at, False)
    return m


def recipe():
    """The recipe's sheet, lying flat, its top to +z."""
    m = Model("recipe", 2)
    nx, nz, w, h = 6, 8, .21, .29
    lift = [[abs(math.sin(i * .9 + 1) * .004) + (i in (0, nx)) * (j in (0, nz)) * .012 + m.r.uniform(0, .0015) for i in range(nx + 1)] for j in range(nz + 1)]
    spot = lambda i, j: (w * (i / nx - .5), .002 + lift[j][i], h * (j / nz - .5))
    quads = []
    for i in range(nx):
        for j in range(nz):
            ring = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]
            quads.append(([spot(*q) for q in ring], [(.36 * a / nx, 1 - .5 * b / nz) for a, b in ring]))
    m.picture(quads)
    return m


def funnel():
    """The copper funnel in the bung hole; its foot at the origin."""
    m = Model("funnel", 22)
    m.lathe([(.013, -.03), (.020, -.03), (.020, .030), (.034, .052), (.112, .118), (.112, .124), (.104, .124), (.028, .058), (.013, .036)], "copper", .6, 40, cut=.0015, sharp=50)
    m.tube([(math.cos(a) * .110, .122, math.sin(a) * .110) for a in [2 * math.pi * k / 40 for k in range(40)]], .0065, "copper", .8, 10, ring=True)
    m.tube([(.108, .112, 0), (.140, .108, 0), (.148, .086, 0), (.126, .072, 0), (.072, .080, 0)], [.006, .0055, .0055, .0055, .006], "brass", .6, 10)
    return m
