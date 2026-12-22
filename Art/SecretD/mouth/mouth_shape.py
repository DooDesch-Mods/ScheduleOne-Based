# The shape of the rent mouth as plain functions, shared by the model and its textures. Metres; x right, z up, y into the
# wall (the viewer stands at -y, the wall's face is y = 0). Every surface is a function of the pose, so the shape keys and
# the detail maps come from the same formulas.
import numpy as np

SEED = 1994
TAU = 2 * np.pi


# ---------------------------------------------------------------- noise

_rng = np.random.default_rng(SEED)
_perm = np.concatenate([_rng.permutation(256)] * 3).astype(np.int32)
_grad = _rng.normal(size=(256, 3)).astype(np.float32)
_grad /= np.linalg.norm(_grad, axis=1, keepdims=True)


def noise(x, y, z):
    """Gradient noise, about -1..1."""
    x, y, z = np.broadcast_arrays(np.asarray(x, np.float32), np.asarray(y, np.float32), np.asarray(z, np.float32))
    xi, yi, zi = np.floor(x).astype(np.int32), np.floor(y).astype(np.int32), np.floor(z).astype(np.int32)
    xf, yf, zf = x - xi, y - yi, z - zi
    u, v, w = (t * t * t * (t * (t * 6 - 15) + 10) for t in (xf, yf, zf))
    out = 0
    for dx in (0, 1):
        for dy in (0, 1):
            for dz in (0, 1):
                h = _perm[_perm[_perm[(xi + dx) & 255] + ((yi + dy) & 255)] + ((zi + dz) & 255)]
                g = _grad[h]
                d = g[..., 0] * (xf - dx) + g[..., 1] * (yf - dy) + g[..., 2] * (zf - dz)
                out = out + d * (u if dx else 1 - u) * (v if dy else 1 - v) * (w if dz else 1 - w)
    return out * 1.7


def fbm(p, freq, octaves=4, gain=.5, seed=0.0):
    out, amp, total = 0, 1.0, 0
    for i in range(octaves):
        f = freq * 2 ** i
        out = out + amp * noise(p[..., 0] * f + seed, p[..., 1] * f + seed * 1.7 + 9.1 * i, p[..., 2] * f - seed)
        total += amp
        amp *= gain
    return out / total


def ridged(p, freq, octaves=4, seed=0.0):
    out, amp, total = 0, 1.0, 0
    for i in range(octaves):
        f = freq * 2 ** i
        out = out + amp * (1 - np.abs(noise(p[..., 0] * f + seed, p[..., 1] * f + seed + 5.3 * i, p[..., 2] * f - seed)))
        total += amp
        amp *= .5
    return out / total


def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


# ---------------------------------------------------------------- the flesh

# Stations from the wall inwards: half width, half height shut, added height when open, depth, rings up to the next one.
#        a      h0     dh     y      rings
STATIONS = np.array([
    [.740, .545, .000, .004, 5],     # 0 edge in the wall
    [.700, .500, .010, -.045, 9],    # 1 swollen edge
    [.590, .390, .060, -.135, 10],   # 2 cheek
    [.500, .255, .130, -.160, 6],    # 3 fold round the lips
    [.462, .195, .165, -.190, 9],    # 4 lip border
    [.430, .128, .190, -.225, 9],    # 5 crown of the lip
    [.405, .088, .200, -.175, 5],    # 6 wet edge
    [.402, .112, .200, -.105, 5],    # 7 inside of the lip
    [.385, .152, .200, -.070, 7],    # 8 groove above the gum
    [.360, .098, .200, -.085, 5],    # 9 edge of the gum
    [.330, .125, .190, -.020, 7],    # 10 behind the teeth
    [.330, .210, .130, .130, 7],     # 11 palate and floor
    [.230, .180, .060, .330, 6],     # 12 back of the mouth
    [.185, .160, .020, .460, 6],     # 13 ring of the throat
    [.105, .105, .000, .560, 5],     # 14 the lid round the eye
    [.088, .088, .000, .600, 3],     # 15
    [.120, .120, .000, .690, 0],     # 16 behind the eye
], dtype=np.float64)
RINGS = STATIONS[:, 4].astype(int)
CUTS = np.concatenate([[0], np.cumsum(RINGS[:-1])])
RING_COUNT = int(CUTS[-1]) + 1
SPLIT_STATION = 6          # the dry skin ends and the wet inside begins
SPLIT_RING = int(CUTS[SPLIT_STATION])


def station_of(ring):
    """Continuous station of a (fractional) ring number."""
    return np.interp(ring, CUTS, np.arange(len(STATIONS)))


def _curve(col, s):
    """Catmull-Rom through a station column."""
    pts = STATIONS[:, col]
    i = np.clip(np.floor(s).astype(int), 0, len(pts) - 2)
    t = s - i
    p0, p1, p2, p3 = pts[np.maximum(i - 1, 0)], pts[i], pts[i + 1], pts[np.minimum(i + 2, len(pts) - 1)]
    m1, m2 = (p2 - p0) * .42, (p3 - p1) * .42
    t2, t3 = t * t, t * t * t
    return (2 * t3 - 3 * t2 + 1) * p1 + (t3 - 2 * t2 + t) * m1 + (-2 * t3 + 3 * t2) * p2 + (t3 - t2) * m2


def bump(x, at, width):
    return np.exp(-((x - at) / width) ** 2)


class Pose:
    def __init__(self, open=0., snarl=0., blink=0., chew=0., gulp=0., tongue=0., pulse=0.):
        self.open, self.snarl, self.blink, self.chew, self.gulp, self.tongue, self.pulse = open, snarl, blink, chew, gulp, tongue, pulse


def flesh_smooth(theta, s, pose):
    """The surface without its noise."""
    a, h0, dh, y = (_curve(c, s) for c in range(4))
    c, n = np.cos(theta), np.sin(theta)
    upper = n >= 0
    lips = smooth(2.2, 4.5, s) * (1 - smooth(11.5, 13, s))
    # Pointed corners at the lips, round everywhere else.
    p = 1 + .55 * lips
    x = a * c
    z = np.sign(n) * np.abs(n) ** p
    h = h0 + dh * pose.open * np.where(upper, .85, 1.12)
    z = z * h
    lipline = bump(s, 5, 1.4)
    # The bow of the upper lip, the heavy sag of the lower one.
    z = z + lipline * np.where(upper, 1, 0) * np.abs(n) * (.020 * bump(np.abs(x), .085, .05) - .022 * bump(x, 0, .045))
    z = z - bump(s, 4.6, 1.5) * np.where(upper, 0, 1) * np.abs(n) * .030 * bump(x, -.06, .2)
    # It hangs crooked: a permanent sneer on the right, a dropped corner on the left.
    around = smooth(1, 4, s) * (1 - smooth(10, 13, s))
    z = z + around * (.030 * x / .4 + np.where(upper, 1, 0) * np.abs(n) * .035 * bump(x, .22, .13))
    # The snarl pulls the upper lip off the teeth, most at one side.
    lipzone = smooth(2, 4.2, s) * (1 - smooth(7.2, 9, s))
    z = z + pose.snarl * lipzone * np.where(upper, 1, -.35) * np.abs(n) * (.055 + .060 * bump(x, .2, .16))
    y = y - pose.snarl * lipzone * np.where(upper, 1, 0) * np.abs(n) * .025
    # The dental arch bends back towards the corners; the corners of the lips lie deeper.
    y = y + smooth(6.2, 9, s) * (1 - smooth(11, 13, s)) * 1.0 * x * x + smooth(3, 5, s) * (1 - smooth(6, 9, s)) * .34 * x * x
    # The bottom edge lies over the wainscot, 3 cm in front of the wallpaper.
    y = y - (1 - smooth(.5, 1.6, s)) * smooth(.36, .44, -z) * .040
    # Chewing: the jaw grinds sideways, a cheek fills.
    jaw = np.where(upper, .15, 1) * np.abs(n) * smooth(1.2, 4, s) * (1 - smooth(11, 13, s))
    x = x + pose.chew * jaw * .050
    y = y - pose.chew * bump(s, 2, .9) * bump(c, -.9, .5) * .060
    # A gulp: the lump that wanders down under the lower lip.
    y = y - pose.gulp * bump(s, 1.9, 1.0) * bump(theta, 1.5 * np.pi, .5) * .085
    # The lid round the eye in the throat closes.
    lid = smooth(13.2, 14.4, s)
    shut = 1 - pose.blink * lid * .93
    x, z = x * np.where(lid > 0, 1 - pose.blink * lid * .15, 1), z * shut
    y = y - pose.blink * lid * .035
    # The pulse: everything swells a little.
    y = y - pose.pulse * bump(s, 2, 1.6) * .022
    return np.stack([x, y, z], axis=-1)


REST = Pose(open=.45)


def edge_noise(theta):
    c, n = np.cos(theta), np.sin(theta)
    return .055 * noise(c * 2.3 + 3, n * 2.3, 0) + .035 * noise(c * 6 + 7, n * 6, 2) + .015 * noise(c * 15, n * 15, 5)


# Boils and warts on the skin: angle, station, radius, height.
def _boils():
    r = np.random.default_rng(77)
    out = []
    for _ in range(38):
        out.append((r.uniform(0, TAU), r.uniform(.8, 3.4), r.choice([.010, .014, .020, .030], p=[.4, .3, .2, .1]), 0))
    return out


BOILS = _boils()
_boil_at = np.array([flesh_smooth(np.array(t), np.array(s), REST) for t, s, _, _ in BOILS])
_boil_r = np.array([b[2] for b in BOILS])


def boils(p):
    """0..1 height and 0..1 pus at every point."""
    height = np.zeros(p.shape[:-1])
    pus = np.zeros(p.shape[:-1])
    for at, r in zip(_boil_at, _boil_r):
        d = np.sqrt((p[..., 0] - at[0]) ** 2 + (p[..., 2] - at[2]) ** 2)
        height = np.maximum(height, (1 - smooth(0, r, d)) * r * .75)
        pus = np.maximum(pus, 1 - smooth(r * .25, r * .5, d))
    return height, pus


TEETH_X = {}


def big_relief(theta, s, p):
    """Displacement that belongs in the mesh, in metres outwards."""
    dry = smooth(.3, 1.5, s) * (1 - smooth(5.5, 6.5, s))
    wet = smooth(5.5, 7, s)
    out = dry * .024 * fbm(p, 5, 3, seed=3) + dry * (1 - smooth(3.2, 4.2, s)) * .013 * (ridged(p, 9, 2, seed=8) - .6)
    # Folds that run away from the lips like a drawstring.
    folds = np.abs(noise(np.cos(theta) * 9, np.sin(theta) * 9, 4))
    out = out - bump(s, 3.0, 1.1) * .020 * (1 - smooth(0, .22, folds))
    # Split, swollen lips.
    lip = bump(s, 5, 1.0)
    out = out + lip * .014 * fbm(p, 9, 2, seed=21) - lip * .010 * (1 - smooth(0, .12, np.abs(noise(np.cos(theta) * 14, np.sin(theta) * 14, 9))))
    out = out + wet * .008 * fbm(p, 12, 3, seed=5)
    # Ridges across the palate, rings down the throat.
    out = out + smooth(10.5, 11, s) * (1 - smooth(12, 12.6, s)) * .010 * np.sin(p[..., 1] * 150 + 3 * fbm(p, 8, 2))
    out = out + smooth(12.2, 13, s) * (1 - smooth(13.8, 14.2, s)) * .016 * np.sin(p[..., 1] * 105 + 2 * fbm(p, 6, 2, seed=2))
    # The bulge over every root.
    upper = np.sin(theta) >= 0
    for side, xs in TEETH_X.items():
        mask = upper if side > 0 else ~upper
        for tx, w in xs:
            out = out + mask * bump(s, 8.6, .75) * bump(p[..., 0], tx, w * .33) * .011
    return out + boils(p)[0] * dry


def normals(p):
    """Unit normals of a (theta, ring) grid; towards the viewer and into the mouth."""
    dt = np.roll(p, -1, 0) - np.roll(p, 1, 0)
    ds = np.gradient(p, axis=1)
    n = np.cross(dt, ds)
    return n / np.maximum(np.linalg.norm(n, axis=-1, keepdims=True), 1e-9)


def flesh(theta_count, rings, pose):
    """Grid (theta, ring, 3)."""
    theta = np.arange(theta_count) * TAU / theta_count
    t, r = np.meshgrid(theta, rings, indexing="ij")
    s = station_of(r)
    rest = flesh_smooth(t, s, REST)
    relief = big_relief(t, s, rest)
    p = flesh_smooth(t, s, pose)
    e = edge_noise(t) * (1 - smooth(.3, 2, s))
    p[..., 0] += np.cos(t) * e
    p[..., 2] += np.sin(t) * e
    return p + normals(p) * relief[..., None]


# ---------------------------------------------------------------- teeth

def gum_point(x, side, pose, s=9.0):
    """The point of the gum's edge at x in the upper (side 1) or lower (-1) jaw."""
    grid = np.linspace(.02, np.pi - .02, 600) * side
    # Picked in the rest pose, so it stays the same spot of the gum when the jaw moves sideways.
    i = int(np.argmin(np.abs(flesh_smooth(grid, np.full(grid.shape, s), REST)[:, 0] - x)))
    return flesh_smooth(grid[i:i + 1], np.array([s]), pose)[0]


class Tooth:
    def __init__(self, x, side, width, depth, length, kind, yaw, roll, pitch, variant, back=0., gold=False):
        self.x, self.side, self.width, self.depth, self.length, self.kind = x, side, width, depth, length, kind
        self.yaw, self.roll, self.pitch, self.variant, self.back, self.gold = yaw, roll, pitch, variant, back, gold


def make_teeth():
    r = np.random.default_rng(1337)
    teeth = []
    for side in (1, -1):
        widths = [.074, .062, .054, .052, .058, .054] if side > 0 else [.050, .052, .050, .052, .060, .056]
        xs = []
        for direction in (-1, 1):
            x = 0.0
            for i, w in enumerate(widths):
                w = w * r.uniform(.86, 1.1)
                x += w * .5
                cx = direction * x
                x += w * .5 + (.004 if r.random() < .8 else .014)
                if abs(cx) > .325:
                    continue
                xs.append((cx, w))
                kind = "fang" if i == 2 else ("molar" if i > 3 else "cutter")
                length = {"cutter": .125, "fang": .160, "molar": .100}[kind] * r.uniform(.82, 1.12)
                if side < 0 and i == 1 and direction > 0:
                    continue  # one is missing
                if side > 0 and i == 3 and direction < 0:
                    length *= .45  # one is broken off
                    kind = "stump"
                teeth.append(Tooth(cx, side, w, w * (.62 if kind != "molar" else .95), length, kind,
                                   r.normal(0, 13), r.normal(0, 7), r.normal(4, 8), int(r.integers(0, 16)),
                                   gold=side > 0 and i == 2 and direction > 0))
        TEETH_X[side] = xs
        # A second row grows behind the first.
        for i in range(11):
            cx = -.27 + i * .054 + r.normal(0, .008)
            teeth.append(Tooth(cx, side, r.uniform(.026, .042), r.uniform(.020, .030), r.uniform(.05, .10), "fang" if r.random() < .6 else "cutter",
                               r.normal(0, 25), r.normal(0, 16), r.normal(-14, 10), int(r.integers(0, 16)), back=r.uniform(.055, .080)))
    return teeth


TEETH = make_teeth()


def rot(axis, deg):
    a = np.radians(deg)
    c, s = np.cos(a), np.sin(a)
    if axis == "x":
        return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])
    if axis == "y":
        return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])


def tooth_local(tooth, around=22, along=16):
    """Local shape: +z towards the biting edge, z = 0 at the gum, -y outwards. Returns points (around, along, 3) and uv."""
    u = np.arange(around) * TAU / around
    t = np.linspace(-.35, 1, along)
    uu, tt = np.meshgrid(u, t, indexing="ij")
    seed = tooth.x * 91 + tooth.side * 7 + tooth.back * 50
    up = np.clip(tt, 0, 1)
    neck = .80 + .20 * smooth(-.05, .30, tt)
    if tooth.kind == "fang":
        w = neck * np.where(tt > .25, (1 - ((up - .25) / .75) ** 1.7 * .97), 1)
        d = w * 1.0
    elif tooth.kind == "molar":
        w = neck * (1 - .30 * smooth(.86, 1.0, tt))
        d = w
    elif tooth.kind == "stump":
        w = neck * (1 - .12 * smooth(.8, 1, tt))
        d = w
    else:
        w = neck * (1 + .06 * up - .14 * smooth(.90, 1.0, tt))
        d = neck * (1 - .74 * up ** 1.3)
    c, n = np.cos(uu), np.sin(uu)
    square = .62 if tooth.kind != "fang" else .85
    x = np.sign(c) * np.abs(c) ** square * w * tooth.width / 2
    y = np.sign(n) * np.abs(n) ** square * d * tooth.depth / 2
    z = tt * tooth.length
    # Lingual bend, chipped edges, eaten flanks.
    y = y + .16 * tooth.length * up ** 2
    chip = noise(uu * 1.3 + seed, seed, 0) * .5 + noise(np.cos(uu) * 3 + seed, np.sin(uu) * 3, 7) * .5
    z = z - smooth(.80, 1.0, tt) * tooth.length * (.05 + (.30 if tooth.kind == "stump" else .10) * np.clip(chip, 0, 1))
    dent = noise(x * 42 + seed, y * 42, z * 26 + seed)
    k = 1 + .10 * dent
    x, y = x * k, y * k
    # The cap closes at the last ring.
    p = np.stack([x, y, z], -1)
    p[:, -1, :2] = p[:, -1, :2] * .30 + p[:, -1, :2].mean(0) * .70
    uv = np.stack([uu / TAU, (tt + .35) / 1.35], -1)
    return p, uv


def tooth_place(tooth, local, pose):
    at = gum_point(tooth.x, tooth.side, pose)
    slope = np.degrees(np.arctan(2 * tooth.x * 1.0))
    m = rot("z", slope + tooth.yaw) @ rot("y", tooth.roll)
    if tooth.side > 0:
        m = m @ rot("x", tooth.pitch) @ rot("y", 180)
    else:
        m = m @ rot("x", -tooth.pitch)
    return local @ m.T + at + np.array([0, tooth.back + .012, tooth.side * .012])


# Needles down the throat: ring station, count, length.
NEEDLES = [(11.6, 17, .070), (12.5, 13, .062), (13.2, 11, .050)]


def make_needles():
    r = np.random.default_rng(5)
    out = []
    for s, count, length in NEEDLES:
        for i in range(count):
            out.append((s + r.normal(0, .12), (i + r.uniform(-.25, .25)) * TAU / count, length * r.uniform(.6, 1.25), r.uniform(-.25, .25), int(r.integers(0, 16))))
    return out


def needle(n, pose, around=9, along=7):
    s, theta, length, lean, _ = n
    e = .02
    p = flesh_smooth(np.array(theta), np.array(s), pose)
    pt = flesh_smooth(np.array(theta + e), np.array(s), pose) - p
    ps = flesh_smooth(np.array(theta), np.array(s + e), pose) - p
    normal = np.cross(pt, ps)
    normal /= np.linalg.norm(normal)
    side = pt / np.linalg.norm(pt)
    # Points into the opening and leans out towards the viewer.
    axis = normal * .9 + side * lean + np.array([0, -.45, 0])
    axis /= np.linalg.norm(axis)
    a = np.cross(axis, [0, 1, .1])
    a /= np.linalg.norm(a)
    b = np.cross(axis, a)
    u = np.arange(around) * TAU / around
    t = np.linspace(-.25, 1, along)
    uu, tt = np.meshgrid(u, t, indexing="ij")
    rad = length * .19 * (1 - np.clip(tt, 0, 1) ** 1.3 * .96)
    pts = p + axis * (tt * length)[..., None] + a * (np.cos(uu) * rad)[..., None] + b * (np.sin(uu) * rad)[..., None]
    return pts, np.stack([uu / TAU, (tt + .25) / 1.25], -1)


# ---------------------------------------------------------------- tongue

def tongue(pose, around=36, along=46):
    """A thick tongue from the throat; pose.tongue lets it hang out over the lower lip (only sensible while open)."""
    t = np.linspace(0, 1, along)
    floor = -.085 - .165 * pose.open
    rest = np.array([[0, .42, -.10], [0, .28, floor * .85], [0, .14, floor * .72], [.012, .04, floor * .62], [.02, -.005, floor * .55]])
    out = np.array([[0, .42, -.10], [0, .22, floor * .62], [.01, -.06, floor * .52], [.03, -.255, floor * .92], [.075, -.275, floor * 1.0 - .235]])
    k = rest * (1 - pose.tongue) + out * pose.tongue
    # Smooth curve through the five points.
    f = t * 4
    i = np.clip(np.floor(f).astype(int), 0, 3)
    q = (f - i)[:, None]
    p0, p1, p2, p3 = k[np.maximum(i - 1, 0)], k[i], k[i + 1], k[np.minimum(i + 2, 4)]
    m1, m2 = (p2 - p0) / 2, (p3 - p1) / 2
    path = (2 * q ** 3 - 3 * q ** 2 + 1) * p1 + (q ** 3 - 2 * q ** 2 + q) * m1 + (-2 * q ** 3 + 3 * q ** 2) * p2 + (q ** 3 - q ** 2) * m2
    tangent = np.gradient(path, axis=0)
    tangent /= np.linalg.norm(tangent, axis=1, keepdims=True)
    side = np.cross(tangent, np.array([0, 0, 1.]))
    side = side + np.array([1e-4, 0, 0])
    side[:] = np.where(np.abs(side[:, :1]) > 1e-3, side, np.array([-1., 0, 0]))
    side /= np.linalg.norm(side, axis=1, keepdims=True)
    side *= -np.sign(side[:, :1])
    up = np.cross(tangent, side)
    up *= np.sign((up * np.array([0, -.4, 1.])).sum(1, keepdims=True))
    width = (.115 + .030 * np.sin(np.clip(t * 1.1, 0, 1) * np.pi)) * np.sqrt(np.clip(1 - ((t - .72) / .285).clip(0) ** 2.4, .0008, 1))
    thick = .046 * np.sqrt(np.clip(1 - ((t - .70) / .305).clip(0) ** 2.2, .004, 1)) * (1 - .25 * t)
    u = np.arange(around) * TAU / around
    uu, tt = np.meshgrid(u, t, indexing="ij")
    c, n = np.cos(uu), np.sin(uu)
    top = np.sign(n) * np.abs(n) ** .8
    groove = (n > 0) * bump(c, 0, .13) * .30 * smooth(0, .3, tt) * (1 - smooth(.90, 1, tt))
    lump = .10 * noise(c * 2.2, tt * 11, n * 2) + .05 * noise(c * 5, tt * 26, n * 5 + 3)
    # Teeth marks along both flanks.
    scallop = 1 + .055 * np.sin(tt * 62) * bump(np.abs(c), 1, .35) * smooth(.35, .55, tt)
    pts = path[None] + side[None] * (c * width[None] * scallop)[..., None] + up[None] * ((top * (1 - groove) + lump * np.abs(n)) * thick[None])[..., None]
    return pts, np.stack([uu / TAU, tt], -1)


# ---------------------------------------------------------------- drool

def make_drool():
    """(x, dx, radius, sag, y, hangs): threads between the tooth rows, and drops that hang from the lower lip, spread so none overlap."""
    r = np.random.default_rng(9)
    threads = [(x + r.uniform(-.02, .02), r.uniform(-.045, .045), r.uniform(.0014, .0030), r.uniform(.02, .07), r.uniform(-.03, .02), False)
               for x in (-.24, -.15, -.05, .04, .12, .17, .25)]
    drops = [(x, 0, w, sag, 0, True) for x, w, sag in ((-.19, .0034, .015), (-.075, .0052, .075), (.055, .0028, .030), (.105, .0046, .045), (.23, .0030, .008))]
    return threads + drops


def drool(d, pose, around=9, along=21):
    x, dx, radius, sag, y, hang = d
    if hang:
        lip = flesh_smooth(np.array(-np.arccos(np.clip(x / .43, -1, 1))), np.array(5.0), pose)
        top, low = lip + np.array([0, .016, .020]), lip + np.array([.004, -.016, -.07 - sag * 2.4])
    else:
        top = gum_point(x, 1, pose) + np.array([0, y - .02, -.045])
        low = gum_point(x + dx, -1, pose) + np.array([0, y - .03, .035])
    t = np.linspace(0, 1, along)
    path = top + (low - top) * t[:, None]
    # A thread sags forward and sideways in the middle.
    path[:, 0] += np.sin(t * np.pi) * sag * (.35 if dx > 0 else -.35) * (0 if hang else 1)
    path[:, 1] -= np.sin(t * np.pi) * sag * (.12 if hang else .5)
    if hang:
        fat = radius * (.34 + 1.1 * (1 - smooth(0, .34, t)) + 1.5 * bump(t, .93, .07) + .5 * bump(t, .55, .05))
        fat[-1] = radius * .1
    else:
        fat = radius * (.26 + 1.9 * np.abs(2 * t - 1) ** 5 + .7 * bump(t, .62, .06))
    u = np.arange(around) * TAU / around
    uu, tt = np.meshgrid(u, t, indexing="ij")
    f = fat[None]
    pts = path[None] + np.stack([np.cos(uu) * f, np.sin(uu) * f, np.zeros_like(uu)], -1)
    return pts, np.stack([uu / TAU, tt], -1)


# ---------------------------------------------------------------- veins and torn wallpaper on the wall

def edge_point(theta):
    p = flesh_smooth(np.array(theta), np.array(.3), REST)
    e = float(edge_noise(np.array(theta)))
    return np.array([p[0] + np.cos(theta) * e, 0, p[2] + np.sin(theta) * e])


def wall_y(z):
    """The wainscot stands 3 cm in front of the wallpaper below z = -.45."""
    return -.030 * smooth(.42, .46, -z)


def make_veins():
    r = np.random.default_rng(41)
    out = []

    def grow(at, heading, radius, length, depth):
        steps = max(6, int(length / .018))
        pts, rad = [at.copy()], [radius]
        for i in range(steps):
            heading += r.normal(0, .20)
            at = at + np.array([np.cos(heading), 0, np.sin(heading)]) * length / steps
            pts.append(at.copy())
            rad.append(radius * (1 - (i + 1) / steps) ** .75 + .0008)
            if depth < 2 and 2 < i < steps - 3 and r.random() < .17:
                grow(at.copy(), heading + r.choice([-1, 1]) * r.uniform(.4, 1.0), rad[-1] * .7, length * (1 - i / steps) * r.uniform(.5, .9), depth + 1)
        out.append((np.array(pts), np.array(rad)))

    for i in range(17):
        theta = (i + r.uniform(-.35, .35)) * TAU / 17
        start = edge_point(theta)
        inside = start * .93
        side = abs(np.cos(theta))
        grow(inside, theta + r.normal(0, .25), r.uniform(.011, .024), r.uniform(.22, .30 + .12 * side), 0)
    return out


def vein(v, pose, around=8):
    pts, rad = v
    tangent = np.gradient(pts, axis=0)
    tangent /= np.maximum(np.linalg.norm(tangent, axis=1, keepdims=True), 1e-9)
    side = np.stack([-tangent[:, 2], np.zeros(len(pts)), tangent[:, 0]], -1)
    u = np.linspace(0, np.pi, around)
    uu = u[:, None]
    f = rad * (1 + .55 * pose.pulse)
    lump = 1 + .22 * noise(pts[:, 0] * 45, 0, pts[:, 2] * 45)
    p = pts[None] + side[None] * (np.cos(uu) * f * lump)[..., None]
    p[..., 1] = wall_y(pts[:, 2])[None] - np.sin(uu) * f * lump * .85 + .001
    length = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))])
    return p, np.stack(np.broadcast_arrays(uu / np.pi * .25, length[None] * 3), -1)


def make_strips():
    r = np.random.default_rng(12)
    out = []
    for i in range(23):
        theta = (i + r.uniform(-.3, .3)) * TAU / 23
        if np.sin(theta) < -.78:
            continue  # there is wood, not wallpaper
        out.append((theta, r.uniform(.05, .13), r.uniform(.12, .30), r.uniform(1.3, 4.2), r.uniform(-.35, .35), r.uniform(0, 99)))
    return out


def strip(s, across=9, along=15):
    """A torn strip that peels off the wall and curls back. Returns points, the flat wallpaper position (x, z) and its edge."""
    theta, width, length, curl, skew, seed = s
    base = edge_point(theta) * 1.10
    d = np.array([np.cos(theta + skew), 0, np.sin(theta + skew)])
    w = np.array([-d[2], 0, d[0]])
    a = np.linspace(-1, 1, across)
    t = np.linspace(0, 1, along)
    aa, tt = np.meshgrid(a, t, indexing="ij")
    taper = 1 - .70 * tt ** 1.6 + .22 * noise(aa * 1.1 + seed, tt * 5, 0) * tt
    reach = length * (1 + .30 * noise(aa * 2.4 + seed, 3, 1))
    phi = curl * tt
    radius = reach / curl
    flat = base - d * (reach * tt)[..., None] + w * (aa * width * taper)[..., None]
    p = base - d * (radius * np.sin(phi))[..., None] + w * (aa * width * taper)[..., None]
    p[..., 1] = -.0025 - radius * (1 - np.cos(phi)) - .010 * tt * noise(aa * 2 + seed, tt * 4, 5)
    return p, flat


def make_bills():
    """Rent of earlier guests, stuck between the teeth: x, jaw, roll, seed."""
    return [(-.155, 1, 24, 1.), (.118, -1, -31, 2.), (.262, 1, -12, 3.)]


def bill(b, pose, across=8, along=14):
    x, side, roll, seed = b
    at = gum_point(x, side, pose) + np.array([0, -.020, -side * .060])
    a, t = np.linspace(-.5, .5, across), np.linspace(0, 1, along)
    aa, tt = np.meshgrid(a, t, indexing="ij")
    crumple = .010 * noise(aa * 3 + seed, tt * 5, 0) + .005 * noise(aa * 8 + seed, tt * 12, 3)
    # Sticks out between two teeth and folds down over the lip.
    p = np.stack([aa * .060 * (1 - .25 * bump(tt, 0, .2)), -tt * .085 + crumple * 1.6, crumple * 2 - .055 * tt ** 2.2], -1)
    return p @ rot("y", roll).T + at, np.stack([aa + .5, tt], -1)


EYE_AT = np.array([0., .690, 0.])
EYE_RADIUS = .108
