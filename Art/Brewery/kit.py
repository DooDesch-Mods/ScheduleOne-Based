"""Building blocks of the brewery's models, used by build_brewery.py inside Blender.

Every piece (a board, a brick, a rivet) is a closed mesh of its own with cut edges. It carries two attributes the painted
materials read: "grain", its own coordinates with the grain along x and a random start, and "tone", how light it is.

Positions are the game's: x, y up, z to the player who works at the station, metres. Blender gets them as (x, z, y).
"""
import math
import random

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

UP = (0, 1, 0)
SWAP = Matrix(((1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))


def turn(axis, degrees):
    return Matrix.Rotation(math.radians(degrees), 3, Vector(axis).normalized())


def axes(direction):
    """A frame whose upright axis points along direction."""
    d = Vector(direction).normalized()
    u = d.cross(Vector((0, 0, 1)) if abs(d.z) < .9 else Vector((1, 0, 0))).normalized()
    return Matrix((u, d, u.cross(d))).transposed()


class Model:
    def __init__(self, name, seed=1):
        self.name = name
        self.r = random.Random(seed)
        self.pieces = []
        self.start = None    # where the next pieces' grain starts; None = anywhere

    # ---- the common end of every piece ------------------------------------------------------------------------------

    def _done(self, bm, kind, tone, grain="x", spin=None, at=(0, 0, 0), smooth=True, sharp=42):
        """Moves a finished mesh in the game's space to its place and keeps it."""
        r = self.r
        co = [v.co.copy() for v in bm.verts]
        order = {"x": (0, 1, 2), "y": (1, 2, 0), "z": (2, 0, 1)}[grain]
        start = Vector((r.uniform(0, 9), r.uniform(0, 9), r.uniform(0, 9)))
        if self.start is not None:
            start = Vector(self.start)
        move = Matrix.Translation(Vector(at)) @ (spin.to_4x4() if spin is not None else Matrix.Identity(4))
        bmesh.ops.transform(bm, matrix=SWAP @ move, verts=bm.verts)
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        # A thin bowl can come out of that inside out; its volume tells.
        if bm.calc_volume(signed=True) < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces)
        mesh = bpy.data.meshes.new(self.name + "-piece")
        for f in bm.faces:
            f.smooth = smooth
        bm.to_mesh(mesh)
        bm.free()
        a = mesh.attributes.new("grain", "FLOAT_VECTOR", "POINT")
        a.data.foreach_set("vector", [c for p in co for c in (p[order[0]] + start.x, p[order[1]] + start.y, p[order[2]] + start.z)])
        t = mesh.attributes.new("tone", "FLOAT", "POINT")
        t.data.foreach_set("value", [min(max(tone, 0), 1)] * len(co))
        if smooth and sharp:
            mesh.set_sharp_from_angle(angle=math.radians(sharp))
        ob = bpy.data.objects.new(mesh.name, mesh)
        ob["kind"] = kind
        bpy.context.scene.collection.objects.link(ob)
        self.pieces.append(ob)
        return ob

    def tone(self, middle, spread=.12):
        return middle + self.r.uniform(-spread, spread)

    # ---- pieces -----------------------------------------------------------------------------------------------------

    def box(self, low, high, kind, tone=.5, bevel=.006, spin=None, at=(0, 0, 0), grain=None, wob=0.0, taper=None, segments=1):
        """A block with cut edges. spin turns it about the origin before it moves to at; wob makes it hand-cut; taper
        shrinks the top (x, z)."""
        lo, hi = [min(a, b) for a, b in zip(low, high)], [max(a, b) for a, b in zip(low, high)]
        size = [h - l for l, h in zip(lo, hi)]
        long = max(range(3), key=lambda i: size[i])
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1)
        for v in bm.verts:
            v.co = Vector([(lo[i] + hi[i]) / 2 + v.co[i] * size[i] for i in range(3)])
            if taper and v.co.y > (lo[1] + hi[1]) / 2:
                v.co.x = (lo[0] + hi[0]) / 2 + (v.co.x - (lo[0] + hi[0]) / 2) * taper[0]
                v.co.z = (lo[2] + hi[2]) / 2 + (v.co.z - (lo[2] + hi[2]) / 2) * taper[1]
        if wob:
            if size[long] > .16:
                edges = [e for e in bm.edges if abs((e.verts[0].co - e.verts[1].co)[long]) > size[long] * .9]
                bmesh.ops.subdivide_edges(bm, edges=edges, cuts=min(5, int(size[long] / .09)), use_grid_fill=False)
            for v in bm.verts:
                v.co += Vector([self.r.uniform(-wob, wob) for _ in range(3)])
        bevel = min(bevel, min(size) * .42)
        if bevel > 0:
            keep = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle(0) > .8]
            bmesh.ops.bevel(bm, geom=keep, offset=bevel, segments=segments, profile=.6, affect="EDGES", clamp_overlap=True)
        return self._done(bm, kind, tone, grain or "xyz"[long], spin, at)

    def lathe(self, profile, kind, tone=.5, sides=32, at=(0, 0, 0), axis=None, dent=None, cut=.0025, sharp=42, grain="y"):
        """Turns (radius, height) points round the axis. Corners sharper than 25 degrees are cut."""
        points = []
        n = len(profile)
        for i, (r, y) in enumerate(profile):
            if 0 < i < n - 1 and cut:
                p, a, b = Vector((r, y)), Vector(profile[i - 1]), Vector(profile[i + 1])
                if (a - p).length > 1e-6 and (b - p).length > 1e-6 and (p - a).angle(b - p, 0) > math.radians(25):
                    c = min(cut, (a - p).length * .4, (b - p).length * .4)
                    points += [p + (a - p).normalized() * c, p + (b - p).normalized() * c]
                    continue
            points.append(Vector((r, y)))
        closed = profile[0][0] > 1e-6
        bm = bmesh.new()
        rings = []
        for i, p in enumerate(points):
            if p.x < 1e-6:
                rings.append([bm.verts.new((0, p.y, 0))])
                continue
            ring = []
            for k in range(sides):
                a = 2 * math.pi * k / sides
                r = p.x + (dent(i, k) if dent else 0)
                ring.append(bm.verts.new((math.cos(a) * r, p.y, math.sin(a) * r)))
            rings.append(ring)
        pairs = list(zip(rings, rings[1:])) + ([(rings[-1], rings[0])] if closed else [])
        for low, high in pairs:
            for k in range(sides):
                n_ = (k + 1) % sides
                if len(low) == 1 and len(high) == 1:
                    break
                if len(low) == 1:
                    bm.faces.new((low[0], high[k], high[n_]))
                elif len(high) == 1:
                    bm.faces.new((low[k], high[0], low[n_]))
                else:
                    bm.faces.new((low[k], high[k], high[n_], low[n_]))
        return self._done(bm, kind, tone, grain, axis, at, sharp=sharp)

    def rod(self, a, b, radius, kind, tone=.5, sides=14, cut=.002):
        a, b = Vector(a), Vector(b)
        length = (b - a).length
        return self.lathe([(0, 0), (radius, 0), (radius, length), (0, length)], kind, tone, sides, a, axes(b - a), cut=cut)

    def tube(self, path, radius, kind, tone=.5, sides=12, flat=1.0, bend=0.0, ring=False):
        """A round bar along a path; bend rounds its corners; radius may be a list; flat squeezes it."""
        path = [Vector(p) for p in path]
        if bend:
            full = [path[0]]
            for a, p, b in zip(path, path[1:], path[2:]):
                c = min(bend, (p - a).length * .48, (b - p).length * .48)
                s, e = p + (a - p).normalized() * c, p + (b - p).normalized() * c
                full += [s * (1 - t) ** 2 + p * 2 * t * (1 - t) + e * t * t for t in (0, .17, .34, .5, .66, .83, 1)]
            path = full + [path[-1]]
        radii = radius if isinstance(radius, (list, tuple)) else [radius] * len(path)
        bm = bmesh.new()
        rings, side = [], None
        count = len(path)
        for i, p in enumerate(path):
            ahead = path[(i + 1) % count] - path[i - 1] if ring else path[min(i + 1, count - 1)] - path[max(i - 1, 0)]
            d = ahead.normalized()
            if side is None:
                side = axes(d).col[0].copy()
            side = (side - d * side.dot(d)).normalized()
            other = d.cross(side)
            rings.append([bm.verts.new(p + (side * math.cos(2 * math.pi * k / sides) + other * math.sin(2 * math.pi * k / sides) * flat) * radii[i]) for k in range(sides)])
        for low, high in list(zip(rings, rings[1:])) + ([(rings[-1], rings[0])] if ring else []):
            for k in range(sides):
                n = (k + 1) % sides
                bm.faces.new((low[k], low[n], high[n], high[k]))
        if not ring:
            bm.faces.new(rings[0])
            bm.faces.new(rings[-1])
        # The grain follows the bar: its length is x.
        ob = self._done(bm, kind, tone, "x")
        length = [0]
        for a, b in zip(path, path[1:]):
            length.append(length[-1] + (b - a).length)
        start = self.r.uniform(0, 9)
        ob.data.attributes["grain"].data.foreach_set("vector", [c for i in range(count) for k in range(sides) for c in (start + length[i], math.cos(2 * math.pi * k / sides) * radii[i], math.sin(2 * math.pi * k / sides) * radii[i])])
        return ob

    def plate(self, outline, thick, kind, tone=.5, holes=(), bevel=.003, spin=None, at=(0, 0, 0), grain="x"):
        """A flat piece in x and y, thick along z, with holes and cut edges."""
        curve = bpy.data.curves.new("plate", "CURVE")
        curve.dimensions, curve.fill_mode = "2D", "BOTH"
        for ring in (outline, *holes):
            spline = curve.splines.new("POLY")
            spline.points.add(len(ring) - 1)
            for p, (x, y) in zip(spline.points, ring):
                p.co = (x, y, 0, 1)
            spline.use_cyclic_u = True
        bevel = min(bevel, thick * .45)
        curve.extrude, curve.bevel_depth, curve.bevel_resolution, curve.offset = thick / 2 - bevel, bevel, 0, -bevel
        ob = bpy.data.objects.new("plate", curve)
        bpy.context.scene.collection.objects.link(ob)
        bpy.context.view_layer.update()
        mesh = bpy.data.meshes.new_from_object(ob.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        bpy.data.objects.remove(ob)
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bpy.data.meshes.remove(mesh)
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
        return self._done(bm, kind, tone, grain, spin, at, sharp=40)

    def hull(self, points, kind, tone=.5, bevel=.005, grain="x", spin=None, at=(0, 0, 0)):
        """The convex body round some points, its edges cut."""
        bm = bmesh.new()
        for p in points:
            bm.verts.new(Vector(p))
        bmesh.ops.convex_hull(bm, input=bm.verts)
        bmesh.ops.dissolve_limit(bm, angle_limit=.02, verts=bm.verts, edges=bm.edges)
        if bevel:
            keep = [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle(0) > .4]
            bmesh.ops.bevel(bm, geom=keep, offset=bevel, segments=1, profile=.6, affect="EDGES", clamp_overlap=True)
        return self._done(bm, kind, tone, grain, spin, at)

    def lump(self, at, size, kind, tone=.5, spin=None, rough=.0, detail=2, squash=None):
        """A rounded lump; size per axis, rough moves its surface."""
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=detail, radius=1)
        size = (size, size, size) if isinstance(size, (int, float)) else size
        waves = [(Vector([self.r.uniform(-3, 3) for _ in range(3)]), self.r.uniform(0, 6)) for _ in range(5)]
        for v in bm.verts:
            swell = 1 + rough * sum(math.sin(v.co.dot(w) + p) for w, p in waves) / 2.5
            v.co = Vector([v.co[i] * size[i] * swell for i in range(3)])
            if squash is not None:
                v.co.y = max(v.co.y, squash)
        return self._done(bm, kind, tone, "x", spin, at, sharp=0)

    def rivet(self, at, out, size, kind="iron", tone=.7):
        """A round head; its foot reaches into what it holds."""
        return self.lathe([(0, -size * .3), (size, -size * .3), (size, size * .18), (size * .62, size * .55), (0, size * .68)], kind, tone, 10, at, axes(out), cut=0, sharp=0)

    def bolt(self, at, out, size, kind="iron", tone=.6):
        """A six-sided nut on a washer."""
        a = axes(out) @ turn((0, 1, 0), self.r.uniform(0, 60))
        self.lathe([(0, -size * .2), (size * 1.35, -size * .2), (size * 1.35, size * .16), (0, size * .16)], kind, tone - .12, 14, at, a, cut=size * .06)
        self.lathe([(0, 0), (size, 0), (size, size * .72), (0, size * .72)], kind, tone, 6, at, a, cut=size * .16, sharp=30)
        self.lathe([(0, 0), (size * .5, 0), (size * .5, size * .98), (0, size * .98)], kind, tone + .1, 8, at, a, cut=size * .1)

    def picture(self, corners, box=None):
        """A rectangle that shows a piece of the picture file: corners from the lower left, against the clock as the player
        sees them; box = u0, v0, u1, v1 from the picture's top left. Without a box corners is a list of (corners, their
        places in the picture)."""
        grid = corners if box is None else None
        bm = bmesh.new()
        layer = bm.loops.layers.uv.new("UVMap")
        if grid is None:
            u0, v0, u1, v1 = box
            quads = [([Vector(c) for c in corners], [(u0, v1), (u1, v1), (u1, v0), (u0, v0)])]
        else:
            quads = [([Vector(c) for c in q], uv) for q, uv in grid]
        for q, uv in quads:
            face = bm.faces.new([bm.verts.new((p.x, p.z, p.y)) for p in q])
            for loop, (u, v) in zip(face.loops, uv):
                loop[layer].uv = (u, 1 - v)
        mesh = bpy.data.meshes.new("picture")
        bm.to_mesh(mesh)
        bm.free()
        ob = bpy.data.objects.new("picture", mesh)
        ob["kind"] = "picture"
        bpy.context.scene.collection.objects.link(ob)
        self.pieces.append(ob)
        return ob


# ----------------------------------------------------------------------------------------------------------------------
# Painted materials
# ----------------------------------------------------------------------------------------------------------------------

def linear(rgb):
    return tuple(((c / 255) / 12.92 if c / 255 <= .04045 else ((c / 255 + .055) / 1.055) ** 2.4) for c in rgb) + (1.0,)


# Per kind: four tones from dark to light, the colour of its worn edges, the colour of its dirt.
PAINT = {
    "oak": ([(58, 33, 18), (100, 60, 32), (143, 91, 50), (181, 127, 77)], (221, 176, 122), (26, 14, 8)),
    "endgrain": ([(74, 44, 25), (122, 78, 45), (164, 112, 68), (198, 148, 98)], (228, 186, 134), (30, 17, 10)),
    "darkoak": ([(33, 20, 13), (56, 34, 21), (80, 51, 32), (108, 73, 47)], (156, 113, 74), (14, 9, 6)),
    "copper": ([(92, 44, 28), (143, 74, 46), (186, 106, 69), (222, 150, 108)], (250, 200, 158), (48, 25, 18)),
    "brass": ([(112, 76, 26), (165, 118, 44), (207, 158, 68), (237, 200, 112)], (255, 232, 160), (56, 38, 16)),
    "iron": ([(28, 28, 31), (47, 47, 51), (70, 69, 73), (98, 95, 95)], (164, 160, 156), (14, 12, 12)),
    "steel": ([(84, 88, 94), (118, 123, 130), (150, 155, 162), (186, 191, 198)], (230, 234, 240), (32, 32, 34)),
    "red": ([(92, 16, 12), (142, 26, 20), (178, 40, 28), (208, 66, 46)], (190, 178, 168), (40, 10, 8)),
    "brick": ([(92, 38, 28), (130, 56, 40), (160, 76, 54), (188, 104, 76)], (214, 144, 112), (32, 17, 14)),
    "stone": ([(84, 80, 75), (112, 107, 100), (140, 135, 126), (170, 164, 153)], (206, 201, 190), (34, 31, 29)),
    "mortar": ([(58, 53, 48), (74, 68, 62), (90, 83, 75), (108, 100, 90)], (120, 112, 100), (24, 21, 19)),
    "cork": ([(104, 70, 42), (138, 98, 62), (166, 124, 82), (194, 154, 110)], (214, 178, 136), (52, 33, 20)),
    "rope": ([(104, 84, 54), (140, 116, 78), (172, 146, 102), (202, 178, 132)], (220, 200, 160), (46, 34, 20)),
    "cloth": ([(110, 88, 60), (142, 116, 82), (170, 143, 105), (196, 170, 130)], (210, 188, 150), (52, 39, 26)),
    "burlap": ([(66, 47, 29), (112, 85, 54), (156, 124, 84), (196, 166, 122)], (214, 190, 150), (34, 24, 15)),
    "ergot": ([(16, 11, 17), (32, 23, 32), (54, 41, 51), (92, 74, 82)], (120, 100, 106), (7, 5, 7)),
    "grain": ([(43, 32, 30), (70, 52, 42), (104, 78, 56), (150, 116, 78)], (178, 142, 98), (18, 12, 10)),
    "grist": ([(74, 56, 44), (110, 86, 64), (150, 122, 92), (188, 160, 124)], (206, 180, 146), (36, 26, 20)),
    "bottle": ([(24, 12, 7), (44, 22, 10), (70, 36, 15), (104, 58, 24)], (150, 92, 46), (10, 6, 4)),
    "china": ([(176, 170, 158), (204, 199, 188), (226, 222, 212), (244, 241, 233)], (252, 250, 244), (92, 82, 70)),
    "rubber": ([(120, 24, 18), (160, 38, 28), (190, 54, 40), (212, 78, 60)], (222, 100, 80), (50, 12, 10)),
    "foam": ([(150, 112, 72), (188, 150, 102), (220, 186, 136), (246, 224, 182)], (255, 242, 212), (84, 54, 30)),
    "mash": ([(20, 10, 7), (38, 20, 12), (60, 33, 18), (88, 52, 28)], (90, 54, 30), (8, 4, 3)),
    "water": ([(22, 48, 52), (44, 84, 88), (86, 134, 136), (168, 210, 206)], (150, 190, 188), (14, 30, 32)),
    "beer": ([(16, 8, 6), (30, 15, 10), (48, 25, 14), (74, 41, 22)], (90, 54, 30), (8, 4, 3)),
    "glass": ([(150, 170, 168), (176, 194, 192), (200, 216, 213), (224, 236, 233)], (244, 250, 248), (92, 108, 106)),
    "slab": ([(92, 84, 72), (124, 114, 98), (152, 141, 122), (182, 170, 149)], (212, 201, 180), (36, 31, 26)),
    "wax": ([(150, 138, 112), (184, 172, 144), (208, 198, 172), (230, 222, 200)], (238, 232, 214), (74, 62, 46)),
    "char": ([(13, 12, 12), (24, 22, 21), (39, 36, 34), (62, 57, 53)], (118, 110, 102), (5, 4, 4)),
    "soot": ([(12, 10, 10), (18, 15, 14), (26, 22, 20), (36, 31, 28)], (44, 38, 34), (6, 5, 5)),
}
# How each kind shines in the game: metallic, roughness. Kinds that share a look share a material there.
SHINE = {"copper": (.55, .30), "brass": (.55, .30), "iron": (.45, .50), "steel": (.55, .34), "bottle": (0, .12), "beer": (0, .14), "mash": (0, .52), "water": (0, .46), "china": (0, .28), "glass": (0, .12), "red": (.20, .42), "wax": (0, .40), "ergot": (0, .46)}
MATTE = (0, .84)


class Nodes:
    """Short words for a material's nodes."""

    def __init__(self, tree):
        self.t = tree

    def new(self, kind, **values):
        n = self.t.nodes.new(kind)
        for key, value in values.items():
            setattr(n, key, value)
        return n

    def link(self, value, socket):
        if isinstance(value, (int, float)):
            socket.default_value = value if socket.type == "VALUE" else (value,) * len(socket.default_value)
        elif isinstance(value, (tuple, list)):
            socket.default_value = value
        else:
            self.t.links.new(value, socket)

    def math(self, op, a, b=0.0, c=None, clamp=False):
        n = self.new("ShaderNodeMath", operation=op, use_clamp=clamp)
        self.link(a, n.inputs[0])
        self.link(b, n.inputs[1])
        if c is not None:
            self.link(c, n.inputs[2])
        return n.outputs[0]

    def vec(self, op, a, b=(0, 0, 0)):
        n = self.new("ShaderNodeVectorMath", operation=op)
        self.link(a, n.inputs[0])
        self.link(b, n.inputs[1])
        return n.outputs["Value" if op in ("DOT_PRODUCT", "LENGTH", "DISTANCE") else "Vector"]

    def mix(self, share, a, b, way="MIX"):
        n = self.new("ShaderNodeMix", data_type="RGBA", blend_type=way, clamp_factor=True)
        self.link(share, n.inputs[0])
        self.link(a, n.inputs[6])
        self.link(b, n.inputs[7])
        return n.outputs[2]

    def noise(self, where, scale, detail=4.0, rough=.55, twist=0.0):
        n = self.new("ShaderNodeTexNoise")
        self.link(where, n.inputs["Vector"])
        n.inputs["Scale"].default_value, n.inputs["Detail"].default_value, n.inputs["Roughness"].default_value, n.inputs["Distortion"].default_value = scale, detail, rough, twist
        return n.outputs[0]

    def cells(self, where, scale, feature="F1", metric=None):
        n = self.new("ShaderNodeTexVoronoi", feature=feature)
        self.link(where, n.inputs["Vector"])
        n.inputs["Scale"].default_value = scale
        return n

    def step(self, value, low, high):
        """0 below low, 1 above high, soft between; low may lie above high."""
        n = self.new("ShaderNodeMapRange", interpolation_type="SMOOTHSTEP")
        self.link(value, n.inputs[0])
        turned = low > high
        n.inputs[1].default_value, n.inputs[2].default_value = (high, low) if turned else (low, high)
        n.inputs[3].default_value, n.inputs[4].default_value = (1, 0) if turned else (0, 1)
        return n.outputs[0]

    def ramp(self, value, colours):
        n = self.new("ShaderNodeValToRGB")
        stops = n.color_ramp.elements
        while len(stops) < len(colours):
            stops.new(.5)
        for i, (stop, colour) in enumerate(zip(stops, colours)):
            stop.position, stop.color = i / (len(colours) - 1), linear(colour)
        self.link(value, n.inputs[0])
        return n.outputs[0]


def painted(kind, image):
    """The material a kind of surface is baked with: its colour as light, its relief in the normal."""
    m = bpy.data.materials.new("paint " + kind)
    m.use_nodes = True
    m.node_tree.nodes.clear()
    n = Nodes(m.node_tree)
    tones, worn, dirt = PAINT[kind]
    grain = n.new("ShaderNodeAttribute", attribute_name="grain").outputs["Vector"]
    tone = n.new("ShaderNodeAttribute", attribute_name="tone").outputs["Fac"]
    geometry = n.new("ShaderNodeNewGeometry")
    place = n.new("ShaderNodeTexCoord").outputs["Object"]
    stretch = lambda x, y, z: n.vec("MULTIPLY", grain, (x, y, z))
    # What every surface shares: rounded edges, their wear, the dirt in the joints.
    round_ = n.new("ShaderNodeBevel", samples=12)
    round_.inputs["Radius"].default_value = {"brick": .007, "stone": .008, "oak": .0045, "darkoak": .0045}.get(kind, .0022)
    bent = n.vec("DOT_PRODUCT", round_.outputs[0], geometry.outputs["Normal"])
    edge = n.step(bent, .995, .88)
    shade = n.new("ShaderNodeAmbientOcclusion", samples=16)
    shade.inputs["Distance"].default_value = .05
    near = shade.outputs["AO"]
    wide = n.new("ShaderNodeAmbientOcclusion", samples=16)
    wide.inputs["Distance"].default_value = .22
    far = wide.outputs["AO"]
    patchy = n.noise(place, 34, 3)
    relief, depth, value, extra = 0.0, .002, tone, None

    if kind in ("oak", "darkoak"):
        waves = n.noise(stretch(2.2, 16, 16), 1.0, 3, .5, 1.6)
        fibres = n.noise(stretch(7, 230, 230), 1.0, 4, .62)
        rings = n.math("PINGPONG", n.math("MULTIPLY", waves, 9.0), 1.0)
        cracks = n.step(n.noise(stretch(2.6, 95, 95), 1.0, 2, .4, .4), .345, .27)
        body = n.math("ADD", n.math("MULTIPLY", rings, .34), n.math("MULTIPLY", fibres, .46))
        value = n.math("ADD", n.math("MULTIPLY", tone, .72), n.math("SUBTRACT", body, .30))
        relief = n.math("SUBTRACT", n.math("ADD", n.math("MULTIPLY", fibres, .55), n.math("MULTIPLY", rings, .30)), n.math("MULTIPLY", cracks, 1.3))
        depth, extra = .0016, ("dark", n.math("MULTIPLY", cracks, .82))
    elif kind == "endgrain":
        # Sawn across: the year rings around the tree's heart, short pores, a few cracks that run outwards.
        parts = n.new("ShaderNodeSeparateXYZ")
        n.link(grain, parts.inputs[0])
        flat = n.new("ShaderNodeCombineXYZ")
        n.link(parts.outputs[1], flat.inputs[0])
        n.link(parts.outputs[2], flat.inputs[1])
        flat = flat.outputs[0]
        away = n.math("ADD", n.vec("LENGTH", flat), n.math("MULTIPLY", n.math("SUBTRACT", n.noise(flat, 16, 3), .5), .010))
        rings = n.math("POWER", n.math("PINGPONG", n.math("MULTIPLY", away, 165), 1.0), 1.6)
        around = n.math("ARCTAN2", parts.outputs[1], parts.outputs[2])
        rays = n.new("ShaderNodeCombineXYZ")
        n.link(n.math("MULTIPLY", around, 9), rays.inputs[0])
        n.link(n.math("MULTIPLY", away, 9), rays.inputs[1])
        cracks = n.math("MULTIPLY", n.step(n.noise(rays.outputs[0], 1.0, 2, .4), .35, .29), n.step(away, .010, .022))
        pores = n.noise(flat, 420, 2)
        bruise = n.noise(flat, 34, 4, .6)
        value = n.math("ADD", n.math("MULTIPLY", tone, .75), n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", rings, .45), .42), n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", pores, .5), .35), n.math("MULTIPLY", n.math("SUBTRACT", bruise, .5), .35))))
        relief = n.math("SUBTRACT", n.math("ADD", n.math("MULTIPLY", rings, .35), n.math("MULTIPLY", bruise, .7)), n.math("MULTIPLY", cracks, 1.4))
        depth, extra = .0014, ("dark", n.math("MULTIPLY", cracks, .85))
    elif kind in ("copper", "brass", "steel"):
        if kind == "copper":
            hit = n.cells(place, 30, "SMOOTH_F1").outputs["Distance"]
            relief = n.math("MULTIPLY", hit, 1.0)
            depth = .0048
            value = n.math("ADD", n.math("MULTIPLY", tone, .8), n.math("SUBTRACT", n.math("MULTIPLY", hit, .55), .12))
        else:
            relief, depth = n.noise(place, 60, 2), .0007
        cloud = n.noise(place, 7.5, 5, .62)
        value = n.math("ADD", value, n.math("MULTIPLY", n.math("SUBTRACT", cloud, .5), .75))
        extra = ("dark", n.math("MULTIPLY", n.step(n.noise(place, 13, 6, .68), .56, .74), .5))
    elif kind in ("iron", "red"):
        blot = n.noise(place, 26, 6, .66)
        value = n.math("ADD", tone, n.math("MULTIPLY", n.math("SUBTRACT", n.noise(place, 9, 4), .5), .7))
        relief, depth = n.math("ADD", n.math("MULTIPLY", blot, .8), n.math("MULTIPLY", n.noise(place, 150, 3), .35)), .0016
        extra = ("rust", n.math("MULTIPLY", n.step(blot, .57, .70), .75 if kind == "iron" else .35))
    elif kind == "char":
        # Burnt wood breaks into scales along its grain; ash lies on their backs.
        scales = n.cells(n.vec("ADD", stretch(17, 44, 44), n.vec("MULTIPLY", n.new("ShaderNodeTexNoise").outputs["Color"], (.5, .5, .5))), 1.0, "DISTANCE_TO_EDGE").outputs["Distance"]
        cut = n.step(scales, .10, .015)
        ash = n.noise(place, 30, 5, .7)
        value = n.math("ADD", n.math("MULTIPLY", tone, .7), n.math("SUBTRACT", n.math("ADD", n.math("MULTIPLY", scales, .5), n.math("MULTIPLY", ash, .55)), .30))
        relief, depth, extra = n.math("SUBTRACT", n.step(scales, 0, .28), n.math("MULTIPLY", cut, .5)), .0032, ("dark", n.math("MULTIPLY", cut, .85))
    elif kind in ("brick", "stone", "mortar", "slab"):
        pits = n.noise(place, 95, 5, .7)
        lumps = n.noise(place, 22, 4, .6)
        value = n.math("ADD", n.math("MULTIPLY", tone, .8), n.math("SUBTRACT", n.math("ADD", n.math("MULTIPLY", pits, .45), n.math("MULTIPLY", lumps, .5)), .36))
        relief, depth = n.math("ADD", n.math("MULTIPLY", pits, .6), lumps), .0050 if kind != "mortar" else .007
        extra = ("dark", n.math("MULTIPLY", n.step(pits, .40, .30), .7))
    elif kind == "rope":
        strand = n.new("ShaderNodeSeparateXYZ")
        n.link(grain, strand.inputs[0])
        around = n.math("ARCTAN2", strand.outputs[1], strand.outputs[2])
        twist = n.math("PINGPONG", n.math("ADD", n.math("MULTIPLY", strand.outputs[0], 70), n.math("MULTIPLY", around, 1 / math.pi * 1.5)), 1.0)
        value, relief, depth = n.math("ADD", n.math("MULTIPLY", tone, .5), n.math("MULTIPLY", twist, .6)), twist, .005
    elif kind == "cloth":
        parts = n.new("ShaderNodeSeparateXYZ")
        n.link(place, parts.inputs[0])
        around = n.math("ARCTAN2", n.math("SUBTRACT", parts.outputs[0], .72), n.math("ADD", parts.outputs[1], .06))
        woven = n.math("MULTIPLY", n.math("SINE", n.math("MULTIPLY", around, 95)), n.math("SINE", n.math("MULTIPLY", parts.outputs[2], 900)))
        value = n.math("ADD", tone, n.math("ADD", n.math("MULTIPLY", woven, .16), n.math("MULTIPLY", n.math("SUBTRACT", n.noise(place, 12, 4), .5), .6)))
        relief, depth = woven, .0016
    elif kind == "burlap":
        # Coarse threads over and under each other, some thicker and some paler, dark holes between them.
        pitch = .0027
        wander = n.new("ShaderNodeSeparateXYZ")
        n.link(n.vec("SUBTRACT", n.new("ShaderNodeTexNoise").outputs["Color"], (.5, .5, .5)), wander.inputs[0])
        parts = n.new("ShaderNodeSeparateXYZ")
        n.link(grain, parts.inputs[0])
        across = n.math("ADD", n.math("DIVIDE", parts.outputs[0], pitch), n.math("MULTIPLY", n.math("SUBTRACT", n.noise(stretch(28, 60, 0), 1.0, 2), .5), 1.1))
        along = n.math("ADD", n.math("DIVIDE", parts.outputs[1], pitch), n.math("MULTIPLY", n.math("SUBTRACT", n.noise(stretch(60, 28, 5), 1.0, 2), .5), 1.1))
        def thread(own, other, sign):
            number = n.math("FLOOR", own)
            body = n.math("POWER", n.math("ABSOLUTE", n.math("SINE", n.math("MULTIPLY", own, math.pi))), .6)
            over = n.math("SINE", n.math("MULTIPLY", n.math("ADD", other, number), math.pi))
            return n.math("MULTIPLY", body, n.math("ADD", .56, n.math("MULTIPLY", over, .44 * sign))), n.new("ShaderNodeTexWhiteNoise", noise_dimensions="1D"), number
        warp, pick_a, number_a = thread(across, along, 1)
        weft, pick_b, number_b = thread(along, across, -1)
        n.link(number_a, pick_a.inputs["W"])
        n.link(n.math("ADD", number_b, 500.5), pick_b.inputs["W"])
        top = n.math("MAXIMUM", warp, weft)
        which = n.math("GREATER_THAN", warp, weft)
        own_tone = n.math("ADD", n.math("MULTIPLY", which, pick_a.outputs["Value"]), n.math("MULTIPLY", n.math("SUBTRACT", 1.0, which), pick_b.outputs["Value"]))
        fuzz = n.noise(place, 900, 2)
        stain = n.math("SUBTRACT", n.noise(place, 11, 5, .6), .5)
        value = n.math("ADD", n.math("ADD", n.math("MULTIPLY", tone, .8), n.math("MULTIPLY", n.math("SUBTRACT", own_tone, .5), .30)), n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", top, .62), .55), n.math("ADD", n.math("MULTIPLY", stain, .75), n.math("MULTIPLY", n.math("SUBTRACT", fuzz, .5), .25))))
        relief, depth = n.math("ADD", top, n.math("MULTIPLY", fuzz, .18)), .0011
        extra = ("dark", n.math("MULTIPLY", n.step(top, .46, .20), .80))
    elif kind == "ergot":
        # Between the loose grains lies more of the same: long cells, dark gaps.
        cell = n.cells(n.vec("MULTIPLY", place, (150, 260, 200)), 1.0)
        value = n.math("ADD", n.math("MULTIPLY", tone, .7), n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", .55, cell.outputs["Distance"]), .55), n.math("MULTIPLY", n.math("SUBTRACT", n.noise(place, 60, 3), .5), .4)))
        relief, depth = n.math("MULTIPLY", cell.outputs["Distance"], -1.0), .0022
        extra = ("dark", n.math("MULTIPLY", n.step(cell.outputs["Distance"], .62, .92), .7))
    elif kind in ("grain", "grist"):
        streak = n.noise(stretch(60, 420, 420), 1.0, 3)
        value = n.math("ADD", tone, n.math("MULTIPLY", n.math("SUBTRACT", streak, .5), .8))
        relief, depth = streak, .0010
    elif kind in ("foam", "beer"):
        bubbles = n.cells(place, 58).outputs["Distance"]
        value = n.math("ADD", n.math("MULTIPLY", tone, .8), n.math("SUBTRACT", n.math("MULTIPLY", n.noise(place, 16, 4), .7), n.math("MULTIPLY", bubbles, .4)))
        relief, depth = n.math("MULTIPLY", bubbles, -1.0), .0045 if kind == "foam" else .0004
    elif kind == "mash":
        # Foam in arms that wind to the middle, torn by the stirring, thick at the wall.
        flat = n.vec("MULTIPLY", place, (1, 1, 0))
        parts = n.new("ShaderNodeSeparateXYZ")
        n.link(flat, parts.inputs[0])
        away = n.vec("LENGTH", flat)
        around = n.math("ARCTAN2", parts.outputs[1], parts.outputs[0])
        torn = n.math("SUBTRACT", n.noise(flat, 7, 5, .62, 1.2), .5)
        arm = n.math("SINE", n.math("ADD", n.math("ADD", n.math("MULTIPLY", around, 3.0), n.math("MULTIPLY", away, 26)), n.math("MULTIPLY", torn, 6.5)))
        thick = n.math("ADD", n.math("ADD", n.math("MULTIPLY", arm, .42), n.math("MULTIPLY", torn, 1.5)), n.math("MULTIPLY", n.step(away, .36, .49), 1.3))
        share = n.step(thick, .30, .52)
        cell = n.cells(flat, 62).outputs["Distance"]
        small = n.cells(flat, 170).outputs["Distance"]
        bubbles = n.math("ADD", n.math("MULTIPLY", cell, .75), n.math("MULTIPLY", small, .35))
        foam = n.ramp(n.math("SUBTRACT", n.math("ADD", .92, n.math("MULTIPLY", thick, .10)), n.math("MULTIPLY", bubbles, .95)), [(120, 82, 48), (172, 130, 82), (212, 174, 122), (240, 214, 168)])
        value = n.math("ADD", n.math("MULTIPLY", n.noise(flat, 14, 4, .6, 2.0), .9), -.12)
        relief, depth, extra = n.math("MULTIPLY", share, n.math("SUBTRACT", 1.0, bubbles)), .006, ("foam", share)
    elif kind == "water":
        # Clear water over copper: light nets on the bottom, small bubbles where the wall is.
        flat = n.vec("MULTIPLY", place, (1, 1, 0))
        away = n.vec("LENGTH", flat)
        bend = n.new("ShaderNodeTexNoise")
        bend.inputs["Scale"].default_value = 6
        n.link(flat, bend.inputs["Vector"])
        warped = n.vec("ADD", flat, n.vec("MULTIPLY", bend.outputs["Color"], (.16, .16, 0)))
        net = n.math("ADD", n.step(n.cells(warped, 7, "DISTANCE_TO_EDGE").outputs["Distance"], .085, .0), n.math("MULTIPLY", n.step(n.cells(warped, 13, "DISTANCE_TO_EDGE").outputs["Distance"], .07, .0), .55))
        value = n.math("ADD", n.math("ADD", n.math("MULTIPLY", net, .42), n.math("MULTIPLY", n.noise(flat, 5, 3), .45)), n.math("MULTIPLY", n.step(away, .30, .50), -.18))
        cell = n.cells(flat, 95).outputs["Distance"]
        foam = n.ramp(n.math("SUBTRACT", 1.0, cell), [(120, 158, 160), (176, 208, 206), (226, 240, 236), (250, 254, 250)])
        ring = n.step(n.math("ADD", away, n.math("MULTIPLY", n.math("SUBTRACT", n.noise(flat, 9, 4), .5), .10)), .462, .490)
        relief, depth, extra = n.noise(flat, 9, 3), .004, ("foam", ring)
    elif kind == "cork":
        pits = n.noise(place, 130, 4, .7)
        value = n.math("ADD", tone, n.math("MULTIPLY", n.math("SUBTRACT", pits, .5), 1.1))
        relief, depth = pits, .0024
    else:
        value = n.math("ADD", tone, n.math("MULTIPLY", n.math("SUBTRACT", n.noise(place, 18, 4), .5), .35))
        relief, depth = n.noise(place, 50, 2), .0003

    colour = n.ramp(value, tones)
    if extra:
        how, share = extra
    if extra and how == "foam":
        colour = n.mix(share, colour, foam)
    elif extra:
        colour = n.mix(share, colour, linear(dirt) if how == "dark" else linear((112, 52, 24)))
    if BRAND is not None and kind == "oak":
        # The brand is burnt into the barrel's front: the picture's upper right quarter, .33 m wide, only on what faces the player.
        parts = n.new("ShaderNodeSeparateXYZ")
        n.link(place, parts.inputs[0])
        across = n.math("ADD", n.math("MULTIPLY", n.math("DIVIDE", parts.outputs[0], .33), -.5), .75)
        up = n.math("ADD", n.math("MULTIPLY", n.math("DIVIDE", n.math("SUBTRACT", parts.outputs[2], .815), .33), .5), .75)
        where = n.new("ShaderNodeCombineXYZ")
        n.link(across, where.inputs[0])
        n.link(up, where.inputs[1])
        mark = n.new("ShaderNodeTexImage", image=BRAND, extension="CLIP")
        n.link(where.outputs[0], mark.inputs["Vector"])
        front = n.new("ShaderNodeSeparateXYZ")
        n.link(geometry.outputs["Normal"], front.inputs[0])
        inside = n.math("MULTIPLY", n.step(across, .501, .503), n.step(up, .501, .503))
        burnt = n.math("MULTIPLY", n.math("MULTIPLY", mark.outputs["Alpha"], n.step(front.outputs[1], .3, .5)), n.math("MULTIPLY", inside, n.step(parts.outputs[1], .30, .32)))
        colour = n.mix(n.math("MULTIPLY", burnt, n.math("ADD", .62, n.math("MULTIPLY", n.noise(place, 40, 4), .5))), colour, linear((26, 13, 8)))
        relief = n.math("SUBTRACT", relief, n.math("MULTIPLY", burnt, 1.2))
    if CARVE is not None and kind in ("slab", "stone"):
        parts = n.new("ShaderNodeSeparateXYZ")
        n.link(place, parts.inputs[0])
        if kind == "slab":
            # The year is cut into the slab's face; the player sees +x on the left.
            image_, (cx, cy, wide, tall) = CARVE
            across = n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", parts.outputs[0], cx), -1 / wide), .5)
            up = n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", parts.outputs[2], cy), 1 / tall), .5)
            where = n.new("ShaderNodeCombineXYZ")
            n.link(across, where.inputs[0])
            n.link(up, where.inputs[1])
            mark = n.new("ShaderNodeTexImage", image=image_, extension="CLIP")
            n.link(where.outputs[0], mark.inputs["Vector"])
            front = n.new("ShaderNodeSeparateXYZ")
            n.link(geometry.outputs["Normal"], front.inputs[0])
            cut_ = n.math("MULTIPLY", mark.outputs["Alpha"], n.step(front.outputs[1], .5, .8))
            colour = n.mix(n.math("MULTIPLY", cut_, .88), colour, linear((30, 22, 17)))
            relief = n.math("SUBTRACT", relief, n.math("MULTIPLY", cut_, 1.6))
        # Fifty years of candle smoke: black under the arch, thinner downwards and to the front.
        smoke = n.math("ADD", parts.outputs[2], n.math("MULTIPLY", n.math("SUBTRACT", n.noise(place, 6, 5), .5), .36))
        smoke = n.math("MULTIPLY", n.step(smoke, .50, 1.0), n.step(parts.outputs[1], .09, -.08))
        colour = n.mix(n.math("MULTIPLY", smoke, .86), colour, linear((17, 14, 12)))
    if STENCIL is not None and kind == "burlap":
        # Old ink on the threads' backs: worn where the cloth is worn, none in the holes.
        image_, (cx, cy, wide, tall) = STENCIL
        parts = n.new("ShaderNodeSeparateXYZ")
        n.link(grain, parts.inputs[0])
        where = n.new("ShaderNodeCombineXYZ")
        n.link(n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", parts.outputs[0], cx), 1 / wide), .5), where.inputs[0])
        n.link(n.math("ADD", n.math("MULTIPLY", n.math("SUBTRACT", parts.outputs[1], cy), 1 / tall), .5), where.inputs[1])
        mark = n.new("ShaderNodeTexImage", image=image_, extension="CLIP")
        n.link(where.outputs[0], mark.inputs["Vector"])
        ink = n.math("MULTIPLY", mark.outputs["Alpha"], n.math("ADD", .52, n.math("MULTIPLY", n.step(n.noise(place, 38, 5, .7), .34, .54), .40)))
        colour = n.mix(ink, colour, linear((34, 24, 26)))
    # Dirt gathers in the joints, light rubs the edges bright.
    outside = n.step(near, .42, .80)
    wear = {"mash": 0, "water": 0, "bottle": .25, "china": .3, "glass": .3, "beer": 0, "foam": .1, "grain": .35, "grist": .3, "mortar": 0, "cloth": .25, "burlap": .12, "ergot": .2, "copper": .85, "brass": .9, "iron": .8, "steel": .8, "red": .8, "soot": .1, "wax": .15, "char": .7}.get(kind, .62)
    rubbed = n.math("MULTIPLY", n.math("MULTIPLY", edge, outside), n.math("MULTIPLY", n.step(patchy, .30, .62), wear), clamp=True)
    colour = n.mix(rubbed, colour, linear(worn))
    grime = {"mash": 0, "water": 0, "beer": .2, "foam": .35, "bottle": .3, "glass": .3, "china": .45, "wax": .28, "burlap": .62}.get(kind, .92)
    colour = n.mix(n.math("MULTIPLY", n.step(near, .74, .16), grime), colour, linear(dirt))
    # A soft shadow of the larger shapes, so the model reads in flat light too.
    colour = n.mix(1.0, colour, n.ramp(far, [(142, 132, 128), (204, 199, 196), (255, 255, 255)]), "MULTIPLY")
    # Soot of the fire: at the hearth's mouth, over it and under the kettle.
    if kind in ("brick", "stone", "copper", "mortar"):
        fire = n.vec("DISTANCE", n.vec("MULTIPLY", place, (1.0, .55, .8)), (0, .22, .27))
        soot = n.step(n.math("ADD", fire, n.math("MULTIPLY", n.math("SUBTRACT", n.noise(place, 9, 5), .5), .34)), .34, .10)
        inside = n.new("ShaderNodeSeparateXYZ")
        n.link(place, inside.inputs[0])
        if kind == "copper":
            soot = n.step(n.math("ADD", inside.outputs[2], n.math("MULTIPLY", n.math("SUBTRACT", n.noise(place, 11, 5), .5), .16)), .60, .47)
        colour = n.mix(n.math("MULTIPLY", soot, HEARTH), colour, linear((20, 15, 13)))

    # The game's picture is graded towards strong colours; what looks right there is paler here.
    pale = {"oak": .60, "endgrain": .60, "darkoak": .62, "brick": .74, "copper": .80, "brass": .76, "cork": .7, "rope": .7, "cloth": .72, "burlap": .74, "grist": .75, "foam": .8, "mash": .8, "wax": .62, "slab": .8}.get(kind)
    if pale:
        weaker = n.new("ShaderNodeHueSaturation")
        weaker.inputs["Saturation"].default_value = pale
        n.link(colour, weaker.inputs["Color"])
        colour = weaker.outputs[0]

    light = n.new("ShaderNodeEmission")
    n.link(colour, light.inputs[0])
    bump = n.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 1.0
    bump.inputs["Distance"].default_value = depth
    n.link(relief, bump.inputs["Height"])
    n.link(round_.outputs[0], bump.inputs["Normal"])
    skin = n.new("ShaderNodeBsdfDiffuse")
    n.link(bump.outputs[0], skin.inputs["Normal"])
    out = n.new("ShaderNodeOutputMaterial")
    n.link(light.outputs[0], out.inputs["Surface"])
    target = n.new("ShaderNodeTexImage", image=image)
    m.node_tree.nodes.active = target
    m["light"], m["skin"], m["out"], m["target"] = light.name, skin.name, out.name, target.name
    return m


# Soot only on the kettle's own atlas; the others have no fire.
HEARTH = 1.0
# The picture whose upper right quarter is burnt into the oak; only for the barrel.
BRAND = None
# The picture cut into the shrine's slab and where the slab is (middle x, y, width, height); only for the shrine.
CARVE = None
# The print on the sack and where it is in the cloth's woven coordinates (middle around, along, width, height).
STENCIL = None
