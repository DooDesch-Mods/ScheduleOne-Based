"""The old altar niche in the cellar's wall and the burnt end of a pew from the church that stood over it.

The shrine's origin is the middle of its sill's top edge in the wall's face; it reaches back into the wall (-z) and stands
a little out of it. The player sees +x on the left. The pew's origin is the middle of its seat, its back at +z.
"""
import math

from kit import Model, axes, turn
from mathutils import Vector

INNER, OUTER, SPRING = .44, .60, .46    # the arch: its radii and the height it starts at
BACK = -.30                             # the face of the back wall
SLAB = (.08, .56, .44, .30)             # the slab with the year: middle x and y, width, height
# The candles' rests: x, z, radius, height of the wax. BarnCellarFinds.Candles sets the flames on them.
CANDLES = ((.36, -.16, .033, .19), (.27, -.05, .030, .09), (.17, -.17, .036, .25), (.07, -.06, .032, .06), (-.03, -.15, .030, .15), (.36, .03, .030, .05), (-.05, .03, .033, .11))


def arc(radius, a):
    return (math.cos(a) * radius, SPRING + math.sin(a) * radius)


def shrine():
    m = Model("shrine", 71)
    r = m.r
    back_wall(m)
    # The arch in two rows, the front one a little out of the wall.
    count = 9
    for row, (z0, z1) in enumerate(((-.35, -.115), (-.110, .055))):
        for k in range(count):
            a0, a1 = math.pi * k / count + .010, math.pi * (k + 1) / count - .010
            key = row == 1 and k == count // 2
            inner, outer = INNER - (.020 if key else r.uniform(-.004, .006)), OUTER + (.075 if key else r.uniform(-.012, .012))
            steps = 4
            ring = [arc(inner, a0 + (a1 - a0) * i / steps) for i in range(steps + 1)] + [arc(outer, a1 - (a1 - a0) * i / steps) for i in range(steps + 1)]
            front = z1 + (.030 if key else r.uniform(-.006, .008))
            m.plate(ring, front - z0, "stone", m.tone(.62 if key else .50, .16), bevel=.010, at=(0, 0, (front + z0) / 2), grain="y")
        for side in (-1, 1):
            y = -.004
            for tall in (.150, .165, .148):
                top = min(y + tall, SPRING - .003)
                out = z1 + r.uniform(-.004, .010)
                m.box((side * (INNER + r.uniform(-.004, .004)), y, z0), (side * (OUTER + r.uniform(-.012, .012)), top, out), "stone", m.tone(.46, .16), .010, wob=.0022, grain="x")
                y = top + .006
    m.plate([arc(INNER + .012, math.pi * i / 24) for i in range(25)] + [arc(OUTER - .02, math.pi - math.pi * i / 24) for i in range(25)], .35, "mortar", .35, bevel=.002, at=(0, 0, -.155), grain="y")
    for side in (-1, 1):
        m.box((side * (INNER + .012), -.02, -.33), (side * (OUTER - .02), SPRING + .01, .02), "mortar", .35, .002)
    # The inverted cross on the keystone, of old iron, held by its rivets.
    top, face = SPRING + INNER + .115, .092
    m.box((-.0095, top - .125, face - .012), (.0095, top + .010, face + .008), "iron", .55, .003, wob=.0008)
    m.box((-.036, top - .100, face - .010), (.036, top - .082, face + .006), "iron", .60, .003, wob=.0008)
    for y in (top - .002, top - .112):
        m.rivet((0, y, face + .007), (0, 0, 1), .0055, "iron", .85)
    # The sill: three worn slabs, the middle one hollowed by a hundred knees and elbows.
    for x0, x1, out in ((-.675, -.235, .118), (-.228, .250, .130), (.257, .672, .112)):
        m.box((x0, -.105, -.34), (x1, 0, out), "stone", m.tone(.60, .10), .014, wob=.0025, grain="x", segments=2)
    m.box((-.60, -.09, -.33), (.60, -.012, .09), "mortar", .3, .002)
    slab(m)
    for i, (x, z, radius, height) in enumerate(CANDLES):
        candle(m, x, z, radius, height, i)
    runs(m)
    return m


def back_wall(m):
    r = m.r
    m.box((-.52, -.02, -.36), (.52, SPRING + INNER + .06, BACK - .012), "mortar", .4, .002)
    y, row = .0, 0
    while y < SPRING + INNER:
        tall = r.uniform(.125, .160)
        x = -.47 - (.12 if row % 2 else 0)
        while x < .46:
            wide = r.uniform(.17, .27)
            low, high = max(x, -.47), min(x + wide, .47)
            if high - low > .05:
                m.box((low, y + .003, BACK - .05), (high - .006, min(y + tall, .945), BACK - .004 + r.uniform(-.004, .004)), "stone", m.tone(.38, .18), .008, wob=.002, grain="x")
            x += wide
        y += tall + .005
        row += 1


def slab(m):
    """The slab with the year lies flat on the back wall; four iron clamps hold it."""
    x, y, w, h = SLAB
    ring = [(-w / 2, -h / 2 + .02), (-w / 2 + .03, -h / 2), (w / 2 - .055, -h / 2 + .004), (w / 2, -h / 2 + .045), (w / 2 - .004, h / 2 - .012), (w / 2 - .02, h / 2), (-w / 2 + .09, h / 2 - .003), (-w / 2 + .055, h / 2 - .030), (-w / 2 + .003, h / 2 - .040)]
    m.plate(ring, .040, "slab", .60, bevel=.006, at=(x, y, BACK + .010), grain="x")
    front = BACK + .031
    for sx in (-1, 1):
        for q in (-.075, .070):
            at = Vector((x + sx * (w / 2 + .004), y + q, front))
            m.box((-.030, -.011, -.028), (.030, .011, .004), "iron", m.tone(.5), .003, spin=turn((0, 0, 1), m.r.uniform(-7, 7)), at=at, wob=.0008, grain="x")
            m.rivet(at + Vector((sx * -.017, 0, .003)), (0, 0, 1), .0065, "iron", .85)
            m.rivet(at + Vector((sx * .018, 0, .003)), (0, 0, 1), .0065, "iron", .85)


def candle(m, x, z, radius, height, index):
    r = m.r
    waves = [r.uniform(0, 6) for _ in range(3)]
    dent = lambda i, k: radius * (.055 * math.sin(k * .9 + waves[0] + i * .5) + .04 * math.sin(k * 1.9 + waves[1]))
    sides = 22
    # The rim stands higher than the pool round the wick.
    body = [(0, -.002), (radius * 1.10, -.002), (radius * 1.04, height * .3), (radius, height * .7), (radius * .98, height - .004), (radius * .86, height), (radius * .70, height - .010), (radius * .30, height - .014), (0, height - .014)]
    m.lathe(body, "wax", m.tone(.62, .12), sides, (x, 0, z), None, dent, cut=.002, sharp=60)
    m.tube([(x, height - .020, z), (x + .001, height + .002, z), (x + .004, height + .012, z + .001)], .0022, "soot", .4, 6)
    # Wax that ran down: thick drops at the end of thin runs.
    for _ in range(5 if height > .08 else 3):
        a = r.uniform(0, 2 * math.pi)
        out = Vector((math.cos(a), 0, math.sin(a)))
        long = height * r.uniform(.35, .95)
        foot = Vector((x, 0, z)) + out * radius
        path = [foot + Vector((0, height - .004, 0)) - out * .004, foot + Vector((0, height - long * .35, 0)), foot + Vector((0, height - long * .85, 0)) + out * .001, foot + Vector((0, height - long, 0)) - out * .001]
        m.tube(path, [.0040, .0048, .0068, .0030], "wax", m.tone(.70, .10), 7)
    # The pool it stands in.
    m.lump((x, 0, z), (radius * r.uniform(1.7, 2.1), .009, radius * r.uniform(1.5, 1.9)), "wax", m.tone(.5, .1), rough=.16, detail=3, squash=-.2)
    a = r.uniform(0, 6)
    m.lump((x + math.cos(a) * radius * 1.4, 0, z + math.sin(a) * radius * 1.2), (radius * 1.1, .006, radius * .9), "wax", m.tone(.5, .1), rough=.18, detail=3, squash=-.2)


def runs(m):
    """Wax ran over the sill's edge and hangs from it."""
    r = m.r
    for x, edge in ((.335, .114), (.372, .114), (.405, .114), (-.030, .132), (-.066, .132), (.010, .132)):
        long = r.uniform(.045, .150)
        z = edge + .001
        path = [(x + r.uniform(-.01, .01), .004, .02), (x, .005, edge - .022), (x, .000, z - .002), (x, -.020, z + .003), (x + r.uniform(-.003, .003), -long * .7, z + .003), (x, -long, z + .001)]
        m.tube(path, [.010, .011, .0085, .0068, .0080, .0030], "wax", m.tone(.62, .1), 8)
    m.lump((.37, .001, .075), (.060, .008, .045), "wax", .5, rough=.2, detail=3, squash=-.2)
    m.lump((-.03, .001, .090), (.062, .008, .042), "wax", .5, rough=.2, detail=3, squash=-.2)


# ----------------------------------------------------------------------------------------------------------------------

HALF = .75


def torn(m, low, high, end, reach, tone, kind="char"):
    """A board along x whose right end broke: it ends in splinters of uneven length. end: where the whole wood stops."""
    r = m.r
    (x0, y0, z0), (_, y1, z1) = low, high
    m.box((x0, y0, z0), (end, y1, z1), kind, tone, .004, wob=.0012, grain="x")
    # Splinters across the board's wider side, each a wedge that starts inside the whole wood.
    flat = (y1 - y0) < (z1 - z0)
    wide = (z1 - z0) if flat else (y1 - y0)
    thick = (y1 - y0) if flat else (z1 - z0)
    count = max(3, int(wide / .016))
    for k in range(count):
        a, b = wide * k / count - .001, wide * (k + 1) / count + .001
        tip = end + reach * (.25 + .75 * abs(math.sin(k * 1.7 + tone * 9))) * r.uniform(.5, 1.0)
        mid = (a + b) / 2 + r.uniform(-.004, .004)
        t0, t1 = thick * r.uniform(.04, .30), thick * r.uniform(.70, .96)
        tt = thick * r.uniform(.3, .7)
        points = []
        for x, u, v in ((end - .03, a, .02 * thick), (end - .03, b, .02 * thick), (end - .03, a, .98 * thick), (end - .03, b, .98 * thick),
                        (end + (tip - end) * .45, a + (mid - a) * .35, t0), (end + (tip - end) * .45, b + (mid - b) * .35, t0), (end + (tip - end) * .45, a + (mid - a) * .4, t1), (end + (tip - end) * .45, b + (mid - b) * .4, t1),
                        (tip, mid - .0012, tt), (tip, mid + .0012, tt)):
            points.append((x, y0 + v, z0 + u) if flat else (x, y0 + u, z0 + v))
        m.hull(points, kind, min(1, tone + r.uniform(0, .35)), .0008)


def pew():
    m = Model("pew", 72)
    r = m.r
    # The seat's three boards and the back's four; every one broke somewhere else.
    for i, (z0, z1) in enumerate(((-.205, -.072), (-.068, .062), (.066, .200))):
        torn(m, (-HALF + .015, -.020, z0), (0, .018, z1), (.60, .47, .56)[i], (.13, .20, .12)[i], m.tone(.42, .14))
    for i, y in enumerate((.095, .200, .305, .410)):
        torn(m, (-HALF + .015, y, .172), (0, y + .100, .198), (.40, .52, .30, .43)[i], (.16, .13, .20, .12)[i], m.tone(.42, .14))
    torn(m, (-HALF - .012, .505, .150), (0, .560, .228), .38, .15, .50)
    torn(m, (-HALF + .015, -.098, -.188), (0, -.021, -.160), .42, .17, .45)
    # The end panel: foot, waist, shoulder with a rounded top, and a cap over it; a cross is cut into it.
    x0, x1 = -HALF - .022, -HALF + .018
    m.box((x0 - .012, -.440, -.232), (x1 + .010, -.360, .252), "char", .50, .006, wob=.0015, grain="z")
    side = [(-.200, -.370), (.232, -.370), (.236, .16), (.236, .500), (.060, .505), (-.020, .485), (-.062, .420), (-.066, .230), (-.100, .175), (-.190, .160), (-.205, .100)]
    # A plate lies in x and y; turned about the upright axis its x becomes -z.
    m.plate([(-z, y) for z, y in reversed(side)], x1 - x0, "char", .46, bevel=.006, spin=turn((0, 1, 0), 90), at=((x0 + x1) / 2, 0, 0), grain="y")
    m.tube([(x0 / 2 + x1 / 2, .175, -.215), (x0 / 2 + x1 / 2, .192, -.110), (x0 / 2 + x1 / 2, .240, -.080), (x0 / 2 + x1 / 2, .430, -.078), (x0 / 2 + x1 / 2, .503, -.020), (x0 / 2 + x1 / 2, .520, .070), (x0 / 2 + x1 / 2, .522, .250)], .030, "char", .56, 8, flat=.55, bend=.05)
    for low, high in (((x0 - .006, .235, .085), (x0 + .004, .415, .105)), ((x0 - .006, .275, .050), (x0 + .004, .295, .140))):
        m.box(low, high, "char", .85, .002)
    # The leg that still holds the broken end.
    m.box((.300, -.432, -.170), (.342, -.022, .190), "char", .46, .005, wob=.0015, grain="y", taper=(1, .92))
    m.box((.292, -.440, -.195), (.350, -.395, .210), "char", .5, .005, wob=.0015, grain="z")
    # Two boards fell off.
    for at, spin, long in (((.62, -.415, -.10), turn((0, 1, 0), 24) @ turn((0, 0, 1), 4), .30), ((.58, -.405, .12), turn((0, 1, 0), -38) @ turn((1, 0, 0), 14), .22)):
        m.box((-long / 2, -.010, -.045), (long / 2, .010, .045), "char", .45, .004, spin=spin, at=at, wob=.002, grain="x")
    return m
