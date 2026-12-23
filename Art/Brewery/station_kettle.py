"""The brew kettle on its hearth, the mill beside it and what moves on them. Places: BrewModels.cs holds the same."""
import math
import random

from kit import Model, axes, turn
from mathutils import Vector

KZ = -.04                      # the kettle's middle
MX, MZ = .72, -.06             # the mill's middle
CRANK = (.775, 1.095, .205)    # the big gear with the crank
PINION = (.635, 1.095, .205)
GEAR_R, PINION_R = .095, .045
ARCH = .19


def bricks(m):
    r = m.r
    x1, z0, z1, high = .47, -.50, .42, .44
    courses, tall, joint = 6, .0735, .009
    core = .014
    for lo, hi in (((-x1 + core, 0, z0 + core), (-ARCH - .03, high, z1 - core)), ((ARCH + .03, 0, z0 + core), (x1 - core, high, z1 - core)),
                   ((-ARCH - .04, .36, z0 + core), (ARCH + .04, high, z1 - core)), ((-ARCH - .04, 0, z0 + core), (ARCH + .04, .37, z0 + .12))):
        m.box(lo, hi, "mortar", .4, 0)
    m.box((-ARCH - .04, 0, z0 + .1), (ARCH + .04, .02, z1 - core), "soot", .4, 0)

    def course(c, start, end, place, half=None):
        s, i, y = start, 0, c * tall
        first = .105 if (c % 2 if half is None else half) else .21
        while s < end - .02:
            e = min(end, s + (first if i == 0 else .21))
            if end - e < .05:
                e = end
            place(s + joint / 2, e - joint / 2, y + joint / 2, y + tall - joint / 2)
            s, i = e, i + 1

    out = lambda: r.uniform(-.005, .006)
    for c in range(courses):
        # The front's bricks run up to the jambs and behind the arch's stones.
        top = (c + 1) * tall - .157
        reach = ARCH + .115 if c * tall < .14 else math.sqrt(max(0, .285 ** 2 - (max(top, 0) / .92) ** 2)) - .012 if top < .262 else 0
        front = lambda a, b, y0, y1: m.box((a, y0, z1 - .06), (b, y1, z1 + r.uniform(-.004, .002)), "brick", m.tone(.5, .36), .008, wob=.0022)
        if reach > .02:
            course(c, reach, x1, front, not c % 2)
            course(c, reach, x1, lambda a, b, y0, y1: front(-b, -a, y0, y1), not c % 2)
        else:
            course(c, -x1, x1, front)
        course(c, -x1, x1, lambda a, b, y0, y1: m.box((a, y0, z0 + out()), (b, y1, z0 + .06), "brick", m.tone(.5, .36), .008, wob=.0022))
        for side in (-1, 1):
            course(c, z0 + .063, z1 - .063, lambda a, b, y0, y1: m.box((side * (x1 - .06), y0, a), (side * (x1 + out()), y1, b), "brick", m.tone(.5, .36), .008, wob=.0022))
        if c * tall < .16:
            for side in (-1, 1):
                m.box((side * ARCH, c * tall + joint / 2, z1 - .12), (side * (ARCH + .115), (c + 1) * tall - joint / 2, z1 + .012), "brick", m.tone(.35, .2), .008, wob=.002)
    foot, inner, outer, wedges = 2 * tall + .01, ARCH, ARCH + .105, 11
    for k in range(wedges):
        a, b = math.pi * k / wedges + .018, math.pi * (k + 1) / wedges - .018
        key = k == wedges // 2
        far = outer + (.026 if key else r.uniform(-.004, .004))
        ring = [(math.cos(t) * q, foot + math.sin(t) * q * .92) for t, q in ((a, inner), (a, far), (b, far), (b, inner))]
        front = z1 + (.026 if key else .014 + r.uniform(-.002, .003))
        m.hull([(x, y, z) for x, y in ring for z in (z1 - .12, front)], "stone" if key else "brick", .7 if key else m.tone(.45, .3), .009 if key else .008, "y")
    # The stone rim the kettle sits in: three slabs a side.
    for side in range(4):
        spin = turn((0, 1, 0), 90 * side)
        wide, reach = (.49, .487) if side % 2 == 0 else (.292, .49)
        count = 3 if side % 2 == 0 else 2
        for i in range(count):
            a, b = -wide + 2 * wide * i / count, -wide + 2 * wide * (i + 1) / count
            m.box((a + .003, high - .006, .295), (b - .003, high + .050 + r.uniform(-.004, .004), reach), "stone", m.tone(.6, .18), .012, spin, (0, 0, -.04), wob=.002)
    # An iron plate with a round hole closes the square under the kettle.
    around = [(math.cos(-a) * .352, math.sin(-a) * .352) for a in [2 * math.pi * k / 48 for k in range(48)]]
    m.plate([(-.31, -.31), (.31, -.31), (.31, .31), (-.31, .31)], .014, "iron", .4, [around], .003, turn((1, 0, 0), 90), (0, .474, -.04))
    # The grate in the mouth and the burner behind it.
    for i in range(5):
        x = -.14 + i * .07
        m.rod((x, .02, z1 - .05), (x, .075, z1 - .05), .008, "iron", .45, 8)
    m.box((-ARCH, .068, z1 - .06), (ARCH, .082, z1 - .04), "iron", .55, .003)
    ring = [(math.cos(a) * .13, .13, math.sin(a) * .13 + .02) for a in [2 * math.pi * k / 24 for k in range(24)]]
    m.tube(ring, .017, "iron", .45, 10, ring=True)
    for k in range(12):
        a = 2 * math.pi * k / 12
        m.rod((math.cos(a) * .13, .140, math.sin(a) * .13 + .02), (math.cos(a) * .13, .152, math.sin(a) * .13 + .02), .006, "brass", .6, 8)
    for a in (.5, 2.6, 4.7):
        m.rod((math.cos(a) * .13, 0, math.sin(a) * .13 + .02), (math.cos(a) * .13, .13, math.sin(a) * .13 + .02), .009, "iron", .35, 8)
    # The gas pipe comes out of the bricks at the tap.
    m.lathe([(0, 0), (.040, 0), (.040, .010), (.030, .016), (.030, .022), (0, .022)], "brass", .5, 20, (.34, .30, .414), axes((0, 0, 1)))
    for k in range(4):
        a = math.pi / 4 + k * math.pi / 2
        m.bolt((.34 + math.cos(a) * .033, .30 + math.sin(a) * .033, .424), (0, 0, 1), .0045, "iron", .7)


def pot(m):
    r = m.r
    c = (0, 0, KZ)
    sides = 56
    dents = [[r.uniform(-.0016, .0016) for _ in range(sides)] for _ in range(40)]
    m.lathe([(.0, .445), (.20, .446), (.27, .458), (.335, .500), (.375, .560), (.400, .630), (.408, .690), (.405, .760), (.397, .820), (.390, .870), (.388, .905), (.391, .940),
             (.384, .946), (.376, .940), (.374, .905), (.375, .870), (.384, .815), (.393, .755), (.396, .690), (.388, .640), (.362, .575), (.320, .525), (.255, .505), (0, .500)],
            "copper", .52, sides, c, dent=lambda i, k: dents[i % 40][k], cut=0, sharp=60)
    # The rolled rim lies round the wall like a rope of copper.
    m.tube([(math.cos(a) * .398, .940, math.sin(a) * .398 + KZ) for a in [2 * math.pi * k / 64 for k in range(64)]], .023, "copper", .78, 14, ring=True)
    # The seam's band with its rivets, and the ring of rivets inside that marks how high the water belongs.
    m.lathe([(.398, .674), (.4175, .676), (.4175, .736), (.396, .738)], "copper", .26, sides, c, cut=.004)
    for k in range(28):
        a = 2 * math.pi * (k + .5) / 28
        out = Vector((math.cos(a), 0, math.sin(a)))
        if abs(a - math.pi / 2) > .24:
            m.rivet(Vector(c) + out * .4170 + Vector((0, .706, 0)), out, .0125, "brass", .7)
    for k in range(24):
        a = 2 * math.pi * (k + .5) / 24
        out = Vector((math.cos(a), 0, math.sin(a)))
        m.rivet(Vector(c) + out * .3775 + Vector((0, .838, 0)), -out + Vector((0, -.15, 0)), .0125, "brass", .85)
    # Two ring handles on riveted shields.
    for a in (math.radians(36), math.radians(144)):
        out = Vector((math.cos(a), 0, math.sin(a)))
        side = Vector((0, 1, 0)).cross(out)
        at = Vector(c) + out * .379 + Vector((0, .850, 0))
        frame = axes(out)
        spin = turn((0, 1, 0), 90 - math.degrees(a))
        shield = [(-.085, .016), (-.070, .034), (.070, .034), (.085, .016), (.085, -.016), (.070, -.034), (-.070, -.034), (-.085, -.016)]
        m.plate(shield, .012, "brass", .45, bevel=.003, spin=spin @ turn((1, 0, 0), -7), at=at + out * .015)
        for s in (-1, 1):
            foot = at + side * s * .055
            m.lathe([(0, 0), (.019, 0), (.019, .026), (.013, .034), (.015, .048), (0, .051)], "brass", .62, 16, foot, frame)
            m.rivet(at + side * s * .077 + out * .0205, out, .006, "brass", .8)
        hoop = [at + out * (.040 + .034 * math.sin(t)) + side * math.cos(t) * .055 + Vector((0, -.062 * math.sin(t), 0)) for t in [math.pi * k / 14 for k in range(15)]]
        m.tube(hoop, [.0105 + .0025 * math.sin(math.pi * k / 14) for k in range(15)], "brass", .72, 12)
    # The thermometer: a brass housing, the painted dial and a cut rim over it.
    face = Vector((0, .800, .365))
    look = axes((0, -.10, 1))
    m.lathe([(0, -.03), (.060, -.03), (.066, -.012), (.078, -.006), (.078, .018), (.070, .026), (.063, .026), (.063, .012), (0, .012)], "brass", .60, 36, face, look, cut=.003)
    p = lambda x, y: face + look @ Vector((0, .0135, 0)) + Vector((1, 0, 0)) * x + (look @ Vector((0, 0, -1))) * -y
    up = (look @ Vector((0, 1, 0))).cross(Vector((1, 0, 0)))
    if up.y < 0:
        up = -up
    p = lambda x, y: face + look @ Vector((0, .0135, 0)) + Vector((1, 0, 0)) * x + up * y
    s = .0640
    m.picture([p(s, -s), p(-s, -s), p(-s, s), p(s, s)], (.5, .5, 1, 1))
    for k in range(6):
        a = 2 * math.pi * k / 6 + .52
        m.rivet(face + look @ Vector((math.cos(a) * .0705, .025, math.sin(a) * .0705)), look @ Vector((0, 1, 0)), .0042, "steel", .7)


def outlet(m):
    # A brass pipe out of the belly, a gland where it leaves the copper, the tap over the bucket.
    m.lathe([(0, 0), (.040, 0), (.040, .012), (.030, .020), (.030, .036), (0, .036)], "brass", .5, 6, (-.352, .575, .07), axes((-1, 0, 0)), sharp=30)
    m.tube([(-.36, .575, .07), (-.62, .575, .07), (-.62, .528, .07)], .020, "copper", .55, 16, bend=.045)
    m.lathe([(.018, 0), (.028, 0), (.028, .020), (.024, .026), (.018, .026)], "brass", .62, 18, (-.62, .520, .07))
    m.lathe([(0, -.036), (.026, -.036), (.031, -.026), (.031, .026), (.026, .036), (0, .036)], "brass", .55, 18, (-.50, .575, .07), axes((1, 0, 0)))
    m.lathe([(0, 0), (.022, 0), (.022, .030), (.026, .034), (.026, .046), (.012, .052), (.010, .078), (0, .078)], "brass", .62, 18, (-.50, .585, .07))
    m.tube([(-.555, .668, .07), (-.530, .660, .07), (-.50, .656, .07), (-.470, .660, .07), (-.445, .668, .07)], [.010, .0085, .011, .0085, .010], "red", .6, 10)
    # The stool the bucket stands on.
    x, z, high = -.66, .07, .285
    for i in range(3):
        m.box((x - .175, high - .034, z - .15 + i * .10 + .003), (x + .175, high + m.r.uniform(-.003, .001), z - .05 + i * .10 - .003), "oak", m.tone(.5, .2), .007, wob=.0016)
    for sx in (-1, 1):
        m.box((x + sx * .128 - .020, high - .085, z - .135), (x + sx * .128 + .020, high - .030, z + .135), "darkoak", .6, .006, wob=.0012)
        for sz in (-1, 1):
            m.box((-.024, 0, -.024), (.024, high - .030, .024), "oak", m.tone(.35), .006, turn((1, 0, 0), sz * 4) @ turn((0, 0, 1), -sx * 4), (x + sx * .150, 0, z + sz * .125), wob=.0014)
    m.box((x - .140, .095, z - .016), (x + .140, .130, z + .016), "darkoak", .55, .006, wob=.0012)


def mill(m):
    """An oak mill: posts with iron shoes, a shelf with a sack, the box with its gear plate, a wide hopper of planks."""
    r = m.r
    x, z = MX, MZ
    p = .152
    for sx in (-1, 1):
        for sz in (-1, 1):
            m.box((x + sx * p - .029, .0, z + sz * p - .029), (x + sx * p + .029, .955, z + sz * p + .029), "oak", m.tone(.42), .008, wob=.0016)
            m.box((x + sx * p - .034, .0, z + sz * p - .034), (x + sx * p + .034, .060, z + sz * p + .034), "iron", .4, .005)
            m.bolt((x + sx * p, .032, z + sz * p + (.034 if sz > 0 else -.034)), (0, 0, sz), .0075, "iron", .7)
        m.box((x + sx * p - .017, .150, z - .13), (x + sx * p + .017, .215, z + .13), "darkoak", .6, .006, wob=.0014)
        m.box((x + sx * p - .017, .815, z - .13), (x + sx * p + .017, .900, z + .13), "darkoak", .6, .006, wob=.0014)
    for sz in (-1, 1):
        m.box((x - .13, .160, z + sz * p - .017), (x + .13, .225, z + sz * p + .017), "darkoak", .62, .006, wob=.0014)
        m.box((x - .13, .815, z + sz * p - .017), (x + .13, .900, z + sz * p + .017), "darkoak", .62, .006, wob=.0014)
    for sx in (-1, 1):
        # Struts lean from the posts under the box.
        m.box((-.018, 0, -.014), (.018, .24, .014), "oak", .5, .006, turn((0, 0, 1), sx * 45), (x + sx * .165, .665, z + p), wob=.001)
    for i in range(3):
        m.box((x - .165, .222, z - .165 + i * .11 + .003), (x + .165, .250 + r.uniform(-.002, .002), z - .055 + i * .11 - .003), "oak", m.tone(.55, .15), .006, wob=.0014)
    sack(m, (x, .248, z))
    # The box: thick planks between four corner posts, iron straps over the corners.
    m.box((x - .215, .945, z - .215), (x + .215, .985, z + .215), "darkoak", .72, .010, wob=.0014)
    for side in range(4):
        spin = turn((0, 1, 0), 90 * side)
        for i, (y0, y1) in enumerate(((.988, 1.052), (1.057, 1.121), (1.126, 1.188))):
            # The side to the kettle leaves the lowest plank out: there the grist comes out.
            if side == 3 and i == 0:
                for s in (-1, 1):
                    m.box((s * .088, y0, .150), (s * .168, y1, .184), "oak", m.tone(.5, .16), .007, spin, (x, 0, z), wob=.0014)
                continue
            m.box((-.168, y0, .150), (.168, y1, .184 + r.uniform(-.002, .002)), "oak", m.tone(.52, .20), .007, spin, (x, 0, z), wob=.0016)
        m.box((.156, .984, .156), (.200, 1.190, .200), "oak", m.tone(.40), .008, spin, (x, 0, z), wob=.0012)
        for y in (1.012, 1.158):
            m.box((.120, y - .013, .180), (.206, y + .013, .2045), "iron", .5, .003, spin, (x, 0, z))
            m.box((.180, y - .013, .120), (.2045, y + .013, .206), "iron", .5, .003, spin, (x, 0, z))
            m.rivet(Vector((x, 0, z)) + spin @ Vector((.135, y, .2040)), spin @ Vector((0, 0, 1)), .0065, "iron", .85)
            m.rivet(Vector((x, 0, z)) + spin @ Vector((.2040, y, .135)), spin @ Vector((1, 0, 0)), .0065, "iron", .85)
    m.box((x - .150, .985, z - .150), (x + .150, .995, z + .150), "soot", .4, 0)
    m.box((x - .222, 1.186, z - .222), (x + .222, 1.216, z + .222), "darkoak", .75, .009, wob=.0012)
    # The gear plate on the front with the two bearings.
    gx = (CRANK[0] + PINION[0]) / 2
    a, b, k = .150, .078, .026
    m.plate([(-a + k, -b), (a - k, -b), (a, -b + k), (a, b - k), (a - k, b), (-a + k, b), (-a, b - k), (-a, -b + k)], .012, "iron", .34, bevel=.003, at=(gx - .012, 1.092, z + .190))
    for sx in (-1, 1):
        for sy in (-1, 1):
            m.bolt((gx - .012 + sx * .128, 1.092 + sy * .057, z + .1955), (0, 0, 1), .0080, "steel", .5)
    for place, size in ((CRANK, .034), (PINION, .024)):
        m.lathe([(0, 0), (size, 0), (size, .014), (size * .72, .022), (size * .72, .034), (0, .034)], "brass", .5, 22, (place[0], place[1], z + .196), axes((0, 0, 1)))
    hopper(m)
    chute(m)


HOPPER_LOW, HOPPER_HIGH, HOPPER_FOOT, HOPPER_TOP = .105, .232, 1.214, 1.440


def hopper(m):
    r = m.r
    x, z = MX, MZ
    thick = .022
    wide = lambda y: HOPPER_LOW + (HOPPER_HIGH - HOPPER_LOW) * (y - HOPPER_FOOT) / (HOPPER_TOP - HOPPER_FOOT)
    for side in range(4):
        spin = turn((0, 1, 0), 90 * side)
        put = lambda q: Vector((x, 0, z)) + spin @ Vector(q)
        planks = 3
        for i in range(planks):
            y0 = HOPPER_FOOT + (HOPPER_TOP - HOPPER_FOOT) * i / planks + .0015
            y1 = HOPPER_FOOT + (HOPPER_TOP - HOPPER_FOOT) * (i + 1) / planks - .0015
            w0, w1, o = wide(y0), wide(y1), r.uniform(-.0015, .0025)
            points = [(s * (w + (thick if d else .0)), y - (.006 if d else 0), w + (thick + o if d else 0)) for s in (-1, 1) for y, w in ((y0, w0), (y1, w1)) for d in (0, 1)]
            m.hull([put(q) for q in points], "oak", m.tone(.55, .2), .005, "x" if side % 2 == 0 else "z")
        # Irons along the corners, bolted.
        slope = Vector((wide(HOPPER_TOP) - wide(HOPPER_FOOT), HOPPER_TOP - HOPPER_FOOT, wide(HOPPER_TOP) - wide(HOPPER_FOOT)))
        a, b = Vector((wide(HOPPER_FOOT) + thick, HOPPER_FOOT + .004, wide(HOPPER_FOOT) + thick)), Vector((wide(HOPPER_TOP) + thick, HOPPER_TOP - .010, wide(HOPPER_TOP) + thick))
        for turned in (0, 1):
            flip = (lambda q: q) if turned == 0 else (lambda q: Vector((q[2], q[1], q[0])))
            strip = []
            for q in (a, b):
                for across in (-.036, .004):
                    for out in (-.003, .0080):
                        strip.append(put(flip(Vector((q.x + across, q.y, q.z + out)))))
            m.hull(strip, "iron", .48, .002, "y")
            for t in (.18, .5, .82):
                q = a.lerp(b, t)
                m.rivet(put(flip(Vector((q.x - .017, q.y, q.z + .0080)))), spin @ flip(Vector((0, -.5, 1))), .0062, "iron", .85)
        # The rim: a thick rail on every side, mitred by an iron corner.
        w = wide(HOPPER_TOP)
        m.box((-w - .038, HOPPER_TOP - .012, w - .004), (w + .004, HOPPER_TOP + .022, w + .036), "darkoak", m.tone(.8, .1), .008, spin, (x, 0, z), wob=.0014)
        m.box((w - .030, HOPPER_TOP - .016, w - .030), (w + .040, HOPPER_TOP + .0255, w + .040), "iron", .45, .004, spin, (x, 0, z))
        m.rivet(put((w + .006, HOPPER_TOP + .0250, w + .006)), (0, 1, 0), .0085, "iron", .85)
    # Down in the throat two ribbed rollers wait.
    for s in (-1, 1):
        m.lathe([(0, -.095), (.046, -.095), (.046, .095), (0, .095)], "steel", .45, 36, (x + s * .048, 1.200, z), axes((0, 0, 1)), dent=lambda i, k: .0035 if k % 2 else -.0035, cut=0)


def chute(m):
    """A trough from the box over the kettle's rim."""
    z = MZ
    spin = turn((0, 0, 1), 15)
    at = (.555, 1.030, z)
    m.box((-.275, -.018, -.080), (.0, .0, .080), "oak", .66, .005, spin, at, wob=.001)
    for s in (-1, 1):
        m.box((-.268, -.026, s * .080 - .011), (.004, .056, s * .080 + .011), "oak", m.tone(.5), .006, spin, at, wob=.001)
        m.bolt(Vector(at) + spin @ Vector((-.215, .016, s * .0905)), (0, 0, s), .0065, "iron", .7)
        m.bolt(Vector(at) + spin @ Vector((-.050, .016, s * .0905)), (0, 0, s), .0065, "iron", .7)
    m.box((-.284, -.026, -.096), (-.262, -.0005, .096), "iron", .5, .003, spin, at)
    # The iron frame of the mouth.
    m.box((.526, 1.050, z - .100), (.540, 1.070, z + .100), "iron", .42, .003)
    for s in (-1, 1):
        m.box((.526, .990, z + s * .092 - .010), (.540, 1.060, z + s * .092 + .010), "iron", .42, .003)
    m.tube([(.520, .940, z), (.470, .955, z), (.420, .990, z)], .009, "iron", .4, 8)


def sack(m, at):
    """A burlap sack of rye with a tied neck."""
    r = random.Random(3)
    sides = 30
    folds = [r.uniform(-1, 1) for _ in range(sides)]
    slump = lambda i, k: (.008 * math.sin(k * 2 * math.pi / sides * 3 + i * .5) + .0035 * folds[k]) * (1.6 if 7 <= i <= 10 else 1) - (.020 * max(0, math.cos(4 * math.pi * k / sides)) if i < 5 else 0)
    x, y, z = at
    m.lathe([(0, 0), (.095, .0), (.126, .022), (.140, .080), (.140, .160), (.132, .240), (.112, .305), (.076, .345), (.040, .368), (.034, .384), (.050, .405), (.072, .432), (.060, .436), (.030, .410), (0, .400)],
            "cloth", .55, sides, at, dent=lambda i, k: slump(i, k) if i > 0 else 0, cut=0, sharp=70)
    m.tube([(x + math.cos(a) * .038, y + .376 + .004 * math.sin(a * 2), z + math.sin(a) * .038) for a in [2 * math.pi * k / 16 for k in range(16)]], .0085, "rope", .6, 8, ring=True)
    m.tube([(x + .02, y + .374, z + .034), (x + .035, y + .345, z + .072), (x + .030, y + .300, z + .112), (x + .040, y + .262, z + .136)], .0065, "rope", .6, 8)


def water(m):
    """The water pipe: up behind the kettle and over its rim. The hand wheel is a part of its own."""
    x, z = -.66, -.40
    m.lathe([(0, 0), (.068, 0), (.068, .013), (.036, .022), (.036, .034), (0, .034)], "iron", .45, 24, (x, 0, z), cut=.003)
    for k in range(4):
        a = math.pi / 4 + k * math.pi / 2
        m.bolt((x + math.cos(a) * .052, .012, z + math.sin(a) * .052), (0, 1, 0), .0070, "iron", .7)
    m.tube([(x, .01, z), (x, 1.36, z), (-.16, 1.36, -.16), (-.16, 1.262, -.16)], .023, "copper", .56, 18, bend=.075)
    for y0, y1, r in ((.44, .50, .032), (1.235, 1.285, .032)):
        m.lathe([(.020, y0), (r, y0), (r, y1), (.020, y1)], "brass", .55, 6, (x, 0, z), cut=.004, sharp=30)
    m.lathe([(.020, 0), (.034, .0), (.036, .010), (.032, .022), (.029, .050), (.020, .054)], "brass", .62, 22, (-.16, 1.256, -.16))
    # The valve: a round body between two nuts, the bonnet to the front.
    m.lathe([(.018, -.062), (.034, -.062), (.034, -.040), (.018, -.040)], "brass", .48, 6, (x, .98, z), cut=.003, sharp=30)
    m.lathe([(.018, .040), (.034, .040), (.034, .062), (.018, .062)], "brass", .48, 6, (x, .98, z), cut=.003, sharp=30)
    m.lathe([(0, -.044), (.030, -.044), (.044, -.022), (.047, 0), (.044, .022), (.030, .044), (0, .044)], "brass", .56, 24, (x, .98, z), cut=0, sharp=50)
    m.lathe([(0, .02), (.032, .02), (.032, .050), (.022, .058), (.018, .070), (.010, .074), (.010, .098), (0, .098)], "brass", .64, 6, (x, .98, z), axes((0, 0, 1)), sharp=30)
    # A clamp holds it at the hearth.
    m.box((x - .012, .545, z - .034), (-.44, .575, z - .022), "iron", .42, .003)
    m.lathe([(.022, -.016), (.031, -.016), (.031, .016), (.022, .016)], "iron", .5, 20, (x, .56, z))


def kettle():
    m = Model("kettle", 1971)
    bricks(m)
    pot(m)
    outlet(m)
    mill(m)
    water(m)
    return m


# ----------------------------------------------------------------------------------------------------------------------
# What moves
# ----------------------------------------------------------------------------------------------------------------------

def cog(teeth, radius, high=.0085):
    ring = []
    for k in range(teeth):
        a = 2 * math.pi * k / teeth
        w = math.pi / teeth
        for t, q in ((-.62, radius - high), (-.30, radius + high), (.30, radius + high), (.62, radius - high)):
            ring.append((math.cos(a + w * t) * q, math.sin(a + w * t) * q))
    return ring


def crank():
    """The big gear with the crank bolted on it; its axle at the origin, the handle .15 to the right."""
    m = Model("crank", 5)
    holes = []
    for k in range(5):
        a0, a1 = 2 * math.pi * (k + .13) / 5, 2 * math.pi * (k + .87) / 5
        arc = [a0 + (a1 - a0) * i / 6 for i in range(7)]
        holes.append([(math.cos(a) * .068, math.sin(a) * .068) for a in arc] + [(math.cos(a) * .036, math.sin(a) * .036) for a in reversed(arc)])
    m.plate(cog(19, GEAR_R), .024, "steel", .42, holes, .0025, at=(0, 0, .010))
    m.lathe([(0, -.02), (.030, -.02), (.030, .032), (.024, .040), (0, .040)], "iron", .5, 24, (0, 0, 0), axes((0, 0, 1)), cut=.003)
    # A forged arm, swung like an S, a weight at its short end.
    arm = [(-.050, -.030, .050), (-.030, -.022, .050), (0, 0, .050), (.045, .026, .052), (.095, .024, .054), (.150, 0, .056)]
    m.tube(arm, [.020, .015, .019, .0135, .0125, .017], "iron", .8, 14, flat=.72)
    m.lump((-.062, -.036, .050), (.032, .032, .017), "iron", .72, detail=3)
    m.lathe([(0, 0), (.017, 0), (.017, .016), (0, .016)], "steel", .55, 6, (0, 0, .058), axes((0, 0, 1)), sharp=30)
    m.lathe([(0, .0), (.021, 0), (.021, .010), (.012, .014), (.012, .020), (0, .020)], "brass", .6, 20, (.150, 0, .062), axes((0, 0, 1)))
    m.lathe([(0, 0), (.0135, 0), (.0185, .012), (.0225, .040), (.0215, .062), (.0165, .082), (.0190, .096), (.0175, .110), (.008, .116), (0, .116)], "oak", .82, 22, (.150, 0, .080), axes((0, 0, 1)), cut=0, sharp=50)
    return m


def pinion():
    m = Model("pinion", 6)
    m.plate(cog(9, PINION_R), .026, "brass", .5, bevel=.0022, at=(0, 0, .010))
    m.lathe([(0, -.02), (.021, -.02), (.021, .030), (.016, .036), (0, .036)], "iron", .5, 6, (0, 0, 0), axes((0, 0, 1)), sharp=30)
    return m


def valve():
    m = Model("valve", 7)
    radius, lobes = .078, 40
    m.tube([(math.cos(a) * (radius + .0022 * math.cos(a * 10)), math.sin(a) * (radius + .0022 * math.cos(a * 10)), .008) for a in [2 * math.pi * k / lobes for k in range(lobes)]], .0115, "red", .62, 12, ring=True)
    for k in range(5):
        a = 2 * math.pi * k / 5 + .3
        m.tube([(math.cos(a) * .012, math.sin(a) * .012, .0), (math.cos(a) * .045, math.sin(a) * .045, .002), (math.cos(a) * radius, math.sin(a) * radius, .008)], [.0095, .0070, .0085], "red", .55, 10)
    m.lathe([(0, -.012), (.020, -.012), (.022, .006), (.016, .012), (0, .012)], "red", .6, 20, (0, 0, 0), axes((0, 0, 1)))
    m.lathe([(0, 0), (.0105, 0), (.0105, .010), (0, .010)], "brass", .7, 6, (0, 0, .011), axes((0, 0, 1)), sharp=30)
    return m


def knob():
    """The gas tap: a lever that hangs down when it is shut."""
    m = Model("knob", 8)
    m.lathe([(0, -.006), (.024, -.006), (.026, .010), (.018, .018), (.018, .040), (.012, .046), (0, .046)], "brass", .62, 24, (0, 0, 0), axes((0, 0, 1)))
    outline = [(-.012, .020), (.012, .020), (.016, .006), (.012, -.030), (.015, -.074), (.010, -.088), (-.010, -.088), (-.015, -.074), (-.012, -.030), (-.016, .006)]
    m.plate(outline, .013, "red", .62, bevel=.0035, at=(0, 0, .034), grain="y")
    m.lathe([(0, 0), (.0095, 0), (.0095, .008), (0, .008)], "steel", .6, 6, (0, 0, .040), axes((0, 0, 1)), sharp=30)
    return m


def needle():
    m = Model("needle", 9)
    m.plate([(-.0050, -.014), (.0050, -.014), (.0040, .010), (.0008, .047), (-.0008, .047), (-.0040, .010)], .0022, "red", .5, bevel=.0004, at=(0, 0, .002), grain="y")
    m.lathe([(0, 0), (.0085, 0), (.0085, .006), (0, .007)], "brass", .7, 18, (0, 0, 0), axes((0, 0, 1)), cut=.001)
    return m


def paddle():
    """The mash paddle, cut from one board: its blade at the origin, holes through it, the shaft upwards."""
    m = Model("paddle", 10)
    half = [(.030, .0), (.062, .010), (.080, .040), (.084, .110), (.080, .180), (.062, .222), (.034, .250), (.020, .275)]
    outline = half + [(-x, y) for x, y in reversed(half)]
    slot = lambda cx, y0, y1, w: [(cx - w, y0 + w), (cx - w * .6, y0 + w * .25), (cx, y0), (cx + w * .6, y0 + w * .25), (cx + w, y0 + w), (cx + w, y1 - w), (cx + w * .6, y1 - w * .25), (cx, y1), (cx - w * .6, y1 - w * .25), (cx - w, y1 - w)]
    holes = [slot(-.046, .050, .180, .0125), slot(0, .036, .200, .0125), slot(.046, .050, .180, .0125)]
    m.plate(outline, .022, "oak", .70, holes, .0055, grain="y")
    m.tube([(0, .245, 0), (0, .300, 0), (0, .55, .002), (0, .80, -.001), (0, 1.00, 0)], [.0165, .0155, .0145, .0155, .0165], "oak", .70, 16)
    # The collar where the blade meets the shaft, wound with cord.
    for i in range(6):
        m.tube([(math.cos(a) * .0175, .285 + i * .0085 + .0008 * math.sin(a), math.sin(a) * .0175) for a in [2 * math.pi * k / 14 for k in range(14)]], .0048, "rope", m.tone(.55), 8, ring=True)
    m.lathe([(0, -.075), (.010, -.075), (.017, -.066), (.0165, -.020), (.019, 0), (.0165, .020), (.017, .066), (.010, .075), (0, .075)], "oak", .78, 18, (0, 1.005, 0), axes((1, 0, 0)), cut=0, sharp=60)
    return m


def heap(m, radius, high, count, kind, size, seed, square=0.0):
    """Kernels on a heap: they lie on a mound, most of it hidden below them."""
    r = random.Random(seed)
    for i in range(count):
        d = math.sqrt((i + .5) / count)
        a = i * 2.39996 + r.uniform(-.3, .3)
        x, z = math.cos(a) * d, math.sin(a) * d
        if square:
            # From a round to the hopper's square.
            most = max(abs(x), abs(z)) / max(math.hypot(x, z), 1e-6)
            x, z = x / (most ** square), z / (most ** square)
        y = high * (1 - d ** 1.7) + r.uniform(-.004, .004)
        long = size * r.uniform(.8, 1.2)
        spin = turn((0, 1, 0), r.uniform(0, 360)) @ turn((0, 0, 1), r.uniform(-35, 35))
        m.lump((x * radius, y, z * radius), (long, long * .44, long * .44), kind, m.tone(.55, .4), spin, detail=1)


def grain():
    """The rye in the hopper: kernels on a mound as wide as the hopper's top; C# lets it sink and shrink."""
    m = Model("grain", 11)
    w = .222
    m.hull([(sx * w, -.030, sz * w) for sx in (-1, 1) for sz in (-1, 1)] + [(sx * w, -.004, sz * w) for sx in (-1, 1) for sz in (-1, 1)] + [(sx * w * .4, .026, sz * w * .4) for sx in (-1, 1) for sz in (-1, 1)], "grain", .3, 0)
    heap(m, w * .985, .034, 820, "grain", .0180, 2, 1.0)
    return m


def grist():
    """The ground rye on the kettle's floor, 1 m across and .25 high; C# scales it."""
    m = Model("grist", 12)
    m.lathe([(0, -.02), (.50, -.02), (.48, .015), (.36, .085), (.20, .180), (.08, .235), (0, .245)], "grist", .5, 40, (0, 0, 0), dent=lambda i, k: m.r.uniform(-.012, .012) if 0 < i < 6 else 0, cut=0, sharp=80)
    r = random.Random(9)
    for i in range(240):
        d, a = math.sqrt(r.random()), r.uniform(0, 2 * math.pi)
        y = .245 * (1 - d) ** 1.15
        m.lump((math.cos(a) * d * .47, y + .002, math.sin(a) * d * .47), (.013, .0055, .010), "grist" if i % 4 else "grain", m.tone(.65, .35), turn((0, 1, 0), r.uniform(0, 360)) @ turn((1, 0, 0), r.uniform(-30, 30)), detail=1)
    return m


def mash(name="mash"):
    """The liquid's surface in the kettle, 1 m across: dark swirls, foam and husks; C# scales and turns it."""
    m = Model(name, 13)
    r = m.r
    m.lathe([(0, -.012), (.5, -.012), (.5, .0), (.40, .0015), (.25, -.001), (.12, -.003), (0, -.004)], "mash", .55, 48, cut=0, sharp=80)
    # Single bubbles stand on the foam, most of them at the wall.
    for i in range(110):
        a = r.uniform(0, 2 * math.pi)
        s = r.uniform(.004, .012)
        d = .490 - s - abs(r.gauss(0, .035)) if i < 80 else r.uniform(.08, .42)
        m.lump((math.cos(a) * d, -.001, math.sin(a) * d), (s, s * .62, s), "foam", m.tone(.6, .3), detail=2)
    for i in range(90):
        d, a = math.sqrt(r.random()) * .44, r.uniform(0, 2 * math.pi)
        m.lump((math.cos(a) * d, .001, math.sin(a) * d), (.012, .003, .0055), "grist", m.tone(.55, .3), turn((0, 1, 0), r.uniform(0, 360)), detail=1)
    return m


def pool(name="water"):
    """Clear water, 1 m across, with a thin ring of bubbles at the wall."""
    m = Model(name, 14)
    m.lathe([(0, -.012), (.5, -.012), (.5, .001), (.47, 0), (0, 0)], "water", .55, 48, cut=0, sharp=80)
    return m
