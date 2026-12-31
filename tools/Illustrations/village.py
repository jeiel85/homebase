"""The Homebase village: every picture of the "lit house" design, drawn by code (guide/DESIGN.md).

    blender -b -P village.py -- --scene hero --cam wide --light night --lit 1,1,1 --px 1200 --spp 64 --out hero.png

Scenes: hero (three houses standing on a phone), bell (a session waiting at the door), dome (a house nothing can
reach), empty (a dark house: no PC connected yet). --lit says which houses have their lights on, --light is day or night.
Built and tried with Blender 5.3 (Cycles, CPU). render.py renders the set the website and the apps use.
"""
import argparse
import math
import random
import sys

import bpy
from mathutils import Vector

P = argparse.ArgumentParser()
P.add_argument("--scene", default="hero")
P.add_argument("--cam", default="wide")
P.add_argument("--light", default="night", choices=["day", "night"])
P.add_argument("--lit", default="1,1,1")
P.add_argument("--px", type=int, default=1200)
P.add_argument("--spp", type=int, default=64)
P.add_argument("--alpha", action="store_true", help="only the shadow of the ground, for a picture placed on a page's own colour")
P.add_argument("--out", required=True)
A = P.parse_args(sys.argv[sys.argv.index("--") + 1:])
LIT = [float(x) for x in A.lit.split(",")]
NIGHT = A.light == "night"
rng = random.Random(11)

# ── Colours: the design's own (sRGB hex), turned into the linear values Cycles wants ──


def lin(hexa, a=1.0):
    c = [int(hexa.lstrip("#")[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return (*[x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c], a)


LAMP = "#FFB21E"
BLUE, TEAL, VIOLET, CLAY = "#1E63C6", "#0E8A78", "#7B4FC4", "#D9572B"

bpy.ops.wm.read_factory_settings(use_empty=True)
S = bpy.context.scene
COL = S.collection
_mats = {}


def mat(name, color, rough=0.75, metal=0.0, emit=0.0, coat=0.0, bump=0.0, emit_color=None):
    if name in _mats:
        return _mats[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = lin(color)
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = metal
    b.inputs["Coat Weight"].default_value = coat
    b.inputs["Coat Roughness"].default_value = 0.08
    if emit:
        b.inputs["Emission Color"].default_value = lin(emit_color or color)
        b.inputs["Emission Strength"].default_value = emit
    if bump:
        n = nt.nodes.new("ShaderNodeTexNoise")
        n.inputs["Scale"].default_value = 38
        n.inputs["Detail"].default_value = 6
        k = nt.nodes.new("ShaderNodeBump")
        k.inputs["Strength"].default_value = bump
        k.inputs["Distance"].default_value = 0.02
        nt.links.new(n.outputs["Fac"], k.inputs["Height"])
        nt.links.new(k.outputs["Normal"], b.inputs["Normal"])
    _mats[name] = m
    return m


def add(mesh_name, verts, faces, m, bevel=0.0, seg=3, parent=None, loc=(0, 0, 0), rot=(0, 0, 0), smooth=True):
    me = bpy.data.meshes.new(mesh_name)
    me.from_pydata(verts, [], faces)
    me.validate()
    o = bpy.data.objects.new(mesh_name, me)
    COL.objects.link(o)
    o.data.materials.append(m)
    o.location, o.rotation_euler, o.parent = loc, rot, parent
    if bevel:
        b = o.modifiers.new("b", "BEVEL")
        b.width, b.segments, b.limit_method = bevel, seg, "ANGLE"
        b.angle_limit = math.radians(35)
        b.harden_normals = False
    if smooth:
        for p in me.polygons:
            p.use_smooth = bool(bevel)
        if bevel:
            w = o.modifiers.new("w", "WEIGHTED_NORMAL")
            w.keep_sharp = True
    return o


def box(size, loc, m, bevel=0.03, parent=None, rot=(0, 0, 0), name="box", seg=3):
    x, y, z = [s / 2 for s in size]
    v = [(-x, -y, -z), (x, -y, -z), (x, y, -z), (-x, y, -z), (-x, -y, z), (x, -y, z), (x, y, z), (-x, y, z)]
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
    return add(name, v, f, m, bevel, seg, parent, loc, rot)


def prism(points, depth, m, bevel=0.03, parent=None, loc=(0, 0, 0), rot=(0, 0, 0), name="prism", seg=3):
    """A flat outline (x, z) pushed along y."""
    n, d = len(points), depth / 2
    v = [(x, -d, z) for x, z in points] + [(x, d, z) for x, z in points]
    f = [tuple(range(n)), tuple(range(2 * n - 1, n - 1, -1))]
    f += [(i, i + n, (i + 1) % n + n, (i + 1) % n) for i in range(n)]
    o = add(name, v, f, m, bevel, seg, parent, loc, rot)
    bpy.context.view_layer.objects.active = o
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(o.data)
    bm.free()
    return o


def rounded(w, h, r, n=14):
    pts = []
    for cx, cy, a0 in ((w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90), (-w / 2 + r, -h / 2 + r, 180), (w / 2 - r, -h / 2 + r, 270)):
        for i in range(n + 1):
            a = math.radians(a0 + 90 * i / n)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def slab(w, h, r, t, z, m, bevel=0.05, parent=None, name="slab", x=0.0, y=0.0):
    """A rounded rectangle lying on the ground, top at z."""
    o = prism([(px, py) for px, py in rounded(w, h, r)], t, m, bevel, parent, name=name, seg=5)
    o.rotation_euler = (math.radians(-90), 0, 0)
    o.location = (x, y, z - t / 2)
    return o


def cyl(r1, r2, h, loc, m, parent=None, n=40, rot=(0, 0, 0), bevel=0.0, name="cyl"):
    v = [(r1 * math.cos(2 * math.pi * i / n), r1 * math.sin(2 * math.pi * i / n), -h / 2) for i in range(n)]
    v += [(r2 * math.cos(2 * math.pi * i / n), r2 * math.sin(2 * math.pi * i / n), h / 2) for i in range(n)]
    f = [tuple(range(n - 1, -1, -1)), tuple(range(n, 2 * n))] + [(i, (i + 1) % n, (i + 1) % n + n, i + n) for i in range(n)]
    o = add(name, v, f, m, bevel, 3, parent, loc, rot)
    for p in o.data.polygons:
        p.use_smooth = len(p.vertices) == 4
    return o


def ball(r, loc, m, parent=None, scale=(1, 1, 1), name="ball"):
    import bmesh
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=4, radius=r)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    COL.objects.link(o)
    o.data.materials.append(m)
    o.location, o.parent, o.scale = loc, parent, scale
    for p in me.polygons:
        p.use_smooth = True
    return o


def empty(loc=(0, 0, 0), rot=0.0, parent=None):
    o = bpy.data.objects.new("e", None)
    COL.objects.link(o)
    o.location, o.rotation_euler, o.parent = loc, (0, 0, rot), parent
    return o


def lamp_light(kind, loc, energy, color=LAMP, size=0.3, parent=None, rot=(0, 0, 0)):
    li = bpy.data.lights.new("l", kind)
    li.energy, li.color = energy, lin(color)[:3]
    if kind == "AREA":
        li.size = size
    elif kind == "SUN":
        li.angle = size
    else:
        li.shadow_soft_size = size
    o = bpy.data.objects.new("l", li)
    COL.objects.link(o)
    o.location, o.rotation_euler, o.parent = loc, rot, parent
    return o


# ── Materials ──
WALL = mat("wall", "#EDE9E0" if not NIGHT else "#E9E6DF", 0.85, bump=0.18)
WALL2 = mat("wall2", "#D5DEDB", 0.85, bump=0.18)
TRIM = mat("trim", "#F7F6F2", 0.6)
DARK = mat("dark", "#15302F", 0.5)
WOOD = mat("wood", "#B27A4B", 0.65, bump=0.12)
STONE = mat("stone", "#C6CFCB", 0.9, bump=0.3)
LEAF = [mat("leaf%d" % i, c, 0.9, bump=0.5) for i, c in enumerate(["#2F7A5F", "#1F6552", "#4E9270", "#17564A"])]
TRUNK = mat("trunk", "#6B4B33", 0.9)
METAL = mat("metal", "#9FB0AE", 0.3, 1.0)
GLASS_OFF = mat("glassoff", "#0E2A33" if NIGHT else "#31545C", 0.08, coat=1.0)


def window_mat(level, tint=LAMP):
    """level 0 is a dark pane; above that the pane glows."""
    if level <= 0:
        return GLASS_OFF
    k = (2.3 if NIGHT else 1.5) * level
    return mat("lit%.2f%s" % (level, tint), "#FFC861", 0.4, emit=k, emit_color=tint)


def roof_mat(color):
    return mat("roof" + color, color, 0.55, coat=0.15)


# ── Parts ──


def window(parent, x, y, z, w, h, level, face=0.0, bars=(1, 1), frame=0.055, tint=LAMP):
    """A window on a wall that looks towards -y turned by [face] round z (0 = front)."""
    e = empty((x, y, z), face, parent)
    prism(rounded(w, h, 0.04, 4), 0.04, window_mat(level, tint), 0.0, e, name="pane")
    f = frame
    for sx in (-1, 1):
        box((f, 0.1, h + f), (sx * w / 2, -0.03, 0), TRIM, 0.012, e)
    for sz in (-1, 1):
        box((w + f + 0.03, 0.12, f + 0.01), (0, -0.03, sz * h / 2), TRIM, 0.012, e)
    for i in range(1, bars[0] + 1):
        box((0.03, 0.06, h), (-w / 2 + w * i / (bars[0] + 1), -0.03, 0), TRIM, 0.006, e)
    for i in range(1, bars[1] + 1):
        box((w, 0.05, 0.028), (0, -0.03, -h / 2 + h * i / (bars[1] + 1)), TRIM, 0.006, e)
    box((w + 0.2, 0.2, 0.05), (0, -0.08, -h / 2 - 0.05), TRIM, 0.015, e)
    return e


def door(parent, x, y, z, color, level=0.0, w=0.62, h=1.12):
    e = empty((x, y, z), 0, parent)
    prism([(-w / 2, 0), (w / 2, 0), (w / 2, h - w / 2)] + [(w / 2 * math.cos(math.radians(a)), h - w / 2 + w / 2 * math.sin(math.radians(a))) for a in range(10, 180, 10)] + [(-w / 2, h - w / 2)],
          0.1, mat("door" + color, color, 0.45, coat=0.4), 0.015, e, name="door")
    ball(0.04, (w * 0.32, -0.08, h * 0.45), METAL, e)
    cyl(0.12, 0.12, 0.04, (0, -0.05, h * 0.72), window_mat(level), e, rot=(math.radians(90), 0, 0))
    box((w + 0.5, 0.5, 0.1), (0, -0.3, -0.02), STONE, 0.03, e)
    return e


def gable_house(w, d, wall_h, roof_h, color, parent, wall=None, eave=0.22, seams=True):
    """Gable ends face -y/+y; the ridge runs along y. Returns the empty everything hangs from."""
    e = parent
    prism([(-w / 2, 0), (w / 2, 0), (w / 2, wall_h), (0, wall_h + roof_h), (-w / 2, wall_h)], d, wall or WALL, 0.02, e, name="body")
    box((w + 0.16, d + 0.16, 0.16), (0, 0, 0.06), STONE, 0.03, e)
    slope = math.atan2(roof_h, w / 2)
    length = math.hypot(w / 2, roof_h) + eave
    t = 0.12
    for s in (-1, 1):
        r = empty((0, 0, wall_h + roof_h + t * 0.35), 0, e)
        r.rotation_euler = (0, s * slope, 0)
        box((length, d + 2 * eave, t), (s * length / 2, 0, 0), roof_mat(color), 0.03, r, name="roof")
        if seams:
            n = max(3, int((d + 2 * eave) / 0.34))
            for i in range(n + 1):
                y = -(d / 2 + eave) + 0.05 + i * (d + 2 * eave - 0.1) / n
                box((length - 0.05, 0.035, 0.05), (s * length / 2, y, t / 2 + 0.018), roof_mat(color), 0.008, r)
    box((0.2, d + 2 * eave + 0.03, 0.09), (0, 0, wall_h + roof_h + t * 0.95), roof_mat(color), 0.035, e)
    return e


def tree(x, y, s, parent=None, kind=0, z=0.0):
    e = empty((x, y, z), rng.random() * 6, parent)
    m = LEAF[rng.randrange(4)]
    if kind == 0:  # fir: stacked cones
        cyl(0.07 * s, 0.05 * s, 0.5 * s, (0, 0, 0.25 * s), TRUNK, e, 14)
        for i, (r, h, zz) in enumerate(((0.62, 0.85, 0.75), (0.5, 0.8, 1.2), (0.35, 0.75, 1.65))):
            cyl(r * s, 0.02, h * s, (0, 0, zz * s), m, e, 26, bevel=0.03 * s)
    else:  # round
        cyl(0.07 * s, 0.05 * s, 0.7 * s, (0, 0, 0.35 * s), TRUNK, e, 14)
        ball(0.52 * s, (0, 0, 1.05 * s), m, e, (1, 1, 1.08))
        ball(0.34 * s, (0.3 * s, 0.1 * s, 0.8 * s), m, e)
    return e


def bush(x, y, s, parent=None, z=0.0):
    m = LEAF[rng.randrange(4)]
    for i in range(3):
        ball(0.26 * s * rng.uniform(0.75, 1.1), (x + (i - 1) * 0.26 * s, y + rng.uniform(-0.08, 0.08), z + 0.14 * s), m, parent)


def street_lamp(x, y, parent, level, z=0.0, h=1.7):
    e = empty((x, y, z), 0, parent)
    cyl(0.1, 0.07, 0.1, (0, 0, 0.05), DARK, e, 20)
    cyl(0.03, 0.03, h, (0, 0, h / 2), DARK, e, 14)
    ball(0.13, (0, 0, h + 0.08), window_mat(level * 1.6), e)
    cyl(0.17, 0.04, 0.08, (0, 0, h + 0.22), DARK, e, 20)
    if NIGHT and level > 0:
        lamp_light("POINT", (0, 0, h + 0.05), 26 * level, size=0.14, parent=e)


def fence(line, parent):
    (ax, ay), (bx, by) = line
    L, a = math.hypot(bx - ax, by - ay), math.atan2(by - ay, bx - ax)
    e = empty((ax, ay, 0), a, parent)
    n = round(L / 0.19)
    for i in range(n + 1):
        prism([(-0.05, 0), (0.05, 0), (0.05, 0.42), (0, 0.5), (-0.05, 0.42)], 0.035, TRIM, 0.006, e, loc=(i * L / n, 0, 0))
    for zz in (0.14, 0.34):
        box((L + 0.08, 0.03, 0.05), (L / 2, 0.03, zz), TRIM, 0.006, e)


def flower(x, y, parent):
    h = rng.uniform(0.1, 0.2)
    cyl(0.01, 0.01, h, (x, y, h / 2), LEAF[0], parent, 6)
    c = rng.choice(["#FFC531", "#F7F6F2", "#E8694B", "#9F7BE0"])
    ball(0.045, (x, y, h + 0.02), mat("fl" + c, c, 0.6), parent, (1, 1, 0.7))


def bench(loc, rot, parent):
    e = empty(loc, rot, parent)
    for i in range(3):
        box((1.0, 0.1, 0.04), (0, -0.12 + i * 0.12, 0.3), WOOD, 0.01, e)
    for i in range(2):
        box((1.0, 0.03, 0.1), (0, 0.2, 0.44 + i * 0.14), WOOD, 0.01, e)
    for sx in (-0.4, 0.4):
        box((0.05, 0.34, 0.3), (sx, 0, 0.15), DARK, 0.01, e)
        box((0.05, 0.04, 0.4), (sx, 0.17, 0.42), DARK, 0.01, e)


def cat(loc, rot, parent):
    """Sits on the living-room roof, watching the lights."""
    e = empty(loc, rot, parent)
    fur = mat("fur", "#26221F", 0.8)
    ball(0.13, (0, 0.03, 0.12), fur, e, (0.85, 1.05, 1.15))
    ball(0.095, (0, -0.07, 0.31), fur, e)
    for sx in (-1, 1):
        cyl(0.04, 0.002, 0.08, (sx * 0.05, -0.07, 0.4), fur, e, 10)
    for i in range(9):
        a = i / 8
        ball(0.028, (0.1 + 0.1 * math.sin(a * 3), 0.13 + a * 0.12, 0.03 + a * 0.2), fur, e)


def mailbox(x, y, parent, rot=0.0, flag=True):
    e = empty((x, y, 0), rot, parent)
    box((0.07, 0.07, 0.62), (0, 0, 0.31), WOOD, 0.01, e)
    prism([(-0.13, 0), (0.13, 0), (0.13, 0.13)] + [(0.13 * math.cos(math.radians(a)), 0.13 + 0.13 * math.sin(math.radians(a))) for a in range(15, 180, 15)] + [(-0.13, 0.13)],
          0.44, mat("mail", CLAY, 0.4, coat=0.5), 0.012, e, loc=(0, 0, 0.6))
    if flag:
        box((0.02, 0.03, 0.26), (0.15, 0.06, 0.86), TRIM, 0.004, e)
        box((0.02, 0.13, 0.1), (0.15, 0.02, 0.95), mat("flag", "#FFC531", 0.5), 0.008, e)


def spill(parent, loc, energy, size=0.8, rot=(math.radians(62), 0, 0)):
    """Light falling out of a window onto the ground in front of it."""
    if NIGHT and energy > 0:
        lamp_light("AREA", loc, energy, size=size, parent=parent, rot=rot)


# ── The three houses (the same three as in the pages' text: 작업실, 거실, 노트북) ──


def studio(loc, rot, lit, parent=None):
    """작업실: the tall one, a wall of windows and an antenna."""
    e = empty(loc, rot, parent)
    gable_house(2.5, 2.7, 3.35, 1.15, BLUE, e)
    y = -1.36
    levels = [[1, .75, 1], [.9, 0, 1], [1, 1, .7]]
    for r in range(3):
        for c in range(3):
            if r == 0 and c == 0:
                continue
            window(e, -0.78 + c * 0.78, y, 0.78 + r * 0.98, 0.5, 0.62, levels[r][c] * lit, bars=(1, 1))
    door(e, -0.76, y - 0.02, 0.14, BLUE, lit)
    window(e, 0, y, 3.72, 0.4, 0.4, lit, bars=(1, 1))
    for r in range(3):
        for c in range(3):
            window(e, 1.26, -0.82 + c * 0.82, 0.78 + r * 0.98, 0.46, 0.62, (0, 1, .8, 1, .7, 0, .9, 1, 1)[r * 3 + c] * lit, face=math.radians(90))
    cyl(0.018, 0.018, 1.5, (0.55, 0.6, 4.75), METAL, e, 10)
    for i, L in enumerate((0.62, 0.48, 0.34)):
        cyl(0.012, 0.012, L, (0.55, 0.6, 5.42 - i * 0.2), METAL, e, 8, rot=(math.radians(90), 0, 0))
    ball(0.045, (0.55, 0.6, 5.53), mat("tip%d" % (lit > 0), "#FF5A3C", 0.4, emit=(9 if NIGHT else 2) if lit > 0 else 0), e)
    spill(e, (0.1, -1.6, 1.3), 34 * lit, 1.6)
    spill(e, (1.55, 0, 1.3), 24 * lit, 1.4, (math.radians(62), 0, math.radians(90)))
    return e


def living(loc, rot, lit, parent=None):
    """거실: wide, with one big living-room window, a porch and a chimney."""
    e = empty(loc, rot, parent)
    gable_house(3.3, 2.5, 1.55, 1.25, TEAL, e)
    y = -1.26
    window(e, 0.62, y, 0.86, 1.45, 0.86, lit, bars=(2, 0))
    door(e, -0.86, y - 0.02, 0.14, "#0B5D52", lit)
    window(e, 0, y, 1.98, 0.56, 0.52, .85 * lit, bars=(1, 1))
    window(e, 1.66, -0.55, 0.9, 0.62, 0.68, lit, face=math.radians(90))
    window(e, 1.66, 0.55, 0.9, 0.62, 0.68, .7 * lit, face=math.radians(90))
    box((0.42, 0.42, 1.15), (0.95, 0.5, 2.55), mat("brick", "#C8674A", 0.9, bump=0.4), 0.02, e)
    box((0.54, 0.54, 0.1), (0.95, 0.5, 3.15), STONE, 0.02, e)
    spill(e, (0.6, -1.5, 1.0), 30 * lit, 1.5)
    spill(e, (1.95, 0, 0.95), 14 * lit, 1.0, (math.radians(62), 0, math.radians(90)))
    return e


def cabin(loc, rot, lit, parent=None):
    """노트북: the small one that goes places, an A-frame on a deck."""
    e = empty(loc, rot, parent)
    box((2.3, 2.5, 0.14), (0, -0.12, 0.1), WOOD, 0.02, e)
    for i in range(9):
        box((0.012, 2.5, 0.15), (-0.92 + i * 0.23, -0.12, 0.102), DARK, 0.0, e)
    w, h, d = 1.9, 2.15, 1.8
    prism([(-w / 2 + .1, 0.17), (w / 2 - .1, 0.17), (0, h)], d, WALL, 0.01, e)
    sl = math.atan2(h + 0.12, w / 2 + 0.05)
    L = math.hypot(h + 0.12, w / 2 + 0.05)
    for s in (-1, 1):
        r = empty((0, 0, h + 0.18), 0, e)
        r.rotation_euler = (0, s * sl, 0)
        box((L, d + 0.42, 0.1), (s * L / 2, 0, 0), roof_mat(VIOLET), 0.025, r)
        for i in range(7):
            box((L - 0.05, 0.03, 0.045), (s * L / 2, -(d + .36) / 2 + i * (d + .36) / 6, 0.062), roof_mat(VIOLET), 0.007, r)
    y = -d / 2 - 0.02
    prism([(-0.52, 0.0), (0.52, 0.0), (0.0, 1.16)], 0.04, window_mat(lit), 0.0, e, loc=(0, y, 0.52), name="pane")
    for a, b in (((-0.55, 0.5), (0.55, 0.5)), ((-0.55, 0.5), (0, 1.74)), ((0.55, 0.5), (0, 1.74)), ((0, 0.5), (0, 1.7)), ((-0.32, 1.02), (0.32, 1.02))):
        dx, dz = b[0] - a[0], b[1] - a[1]
        box((math.hypot(dx, dz) + 0.04, 0.08, 0.05), ((a[0] + b[0]) / 2, y - 0.03, (a[1] + b[1]) / 2), TRIM, 0.01, e, rot=(0, -math.atan2(dz, dx), 0))
    spill(e, (0, -1.25, 0.95), 20 * lit, 0.9)
    return e


# ── Scenes ──


def ground(color, z=0.0):
    m = mat("ground", color, 0.95)
    g = add("ground", [(-200, -200, z), (200, -200, z), (200, 200, z), (-200, 200, z)], [(0, 1, 2, 3)], m, smooth=False)
    g.is_shadow_catcher = A.alpha


def camera(loc, target, lens, fstop=None, shift=(0, 0), size=(1600, 1000)):
    c = bpy.data.cameras.new("cam")
    o = bpy.data.objects.new("cam", c)
    COL.objects.link(o)
    o.location = loc
    o.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    c.lens, c.shift_x, c.shift_y = lens, *shift
    if fstop:
        c.dof.use_dof, c.dof.aperture_fstop = True, fstop
        c.dof.focus_distance = (Vector(target) - Vector(loc)).length
    S.camera = o
    S.render.resolution_x, S.render.resolution_y = A.px, round(A.px * size[1] / size[0])
    S.render.resolution_percentage = 100


def sky(color, strength):
    w = bpy.data.worlds.new("w")
    S.world = w
    w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs[0].default_value, bg.inputs[1].default_value = lin(color), strength


def lights():
    if NIGHT:
        sky("#2F7388", 0.85)
        lamp_light("SUN", (0, 0, 20), 1.5, "#A9D8E8", 0.1, rot=(math.radians(46), 0, math.radians(-118)))
        lamp_light("AREA", (-12, 10, 12), 700, "#6FB9CB", 9, rot=(math.radians(-52), 0, math.radians(50)))
    else:
        sky("#C4E2EA", 0.8)
        lamp_light("SUN", (0, 0, 20), 5.0, "#FFE3B8", 0.03, rot=(math.radians(54), math.radians(4), math.radians(-50)))


def phone_ground():
    """The phone lying on its back; its screen is the ground the village stands on."""
    e = empty((0, 0, 0))
    W, H = 15.2, 8.4
    slab(W + 0.44, H + 0.44, 1.42, 0.7, 0.62, mat("rail", "#6E9A9C" if NIGHT else "#86A19F", 0.3, 1.0), 0.16, e, "rail")
    slab(W + 0.2, H + 0.2, 1.3, 0.1, 0.665, mat("bezel", "#081516", 0.12, coat=1.0), 0.04, e, "bezel")
    screen = mat("screen", "#1E6A5C" if NIGHT else "#6FB98F", 0.85, bump=0.35)
    slab(W - 0.16, H - 0.16, 1.16, 0.1, 0.70, screen, 0.02, e, "screen")
    cyl(0.17, 0.17, 0.03, (W / 2 - 0.62, 0, 0.71), mat("cam", "#050B0C", 0.05, coat=1.0), e)
    slab(0.1, 2.3, 0.049, 0.02, 0.716, mat("pill", "#D8F0E6", 0.6, emit=0.35 if NIGHT else 0.0), 0.0, e, "pill", x=-W / 2 + 0.42)
    for x, L in ((2.2, 1.5), (4.3, 0.8)):
        box((L, 0.12, 0.2), (x, H / 2 + 0.24, 0.32), mat("rail", "#fff"), 0.05, e)
    return e, 0.705


def path(points, z, parent, on):
    """A footpath between houses: the link between devices. It is drawn in light when both ends are on."""
    stone = mat("path%d" % (on > 0), "#F3D9A0" if on > 0 else "#7E9A92", 0.8, emit=(0.55 if NIGHT else 0.05) if on > 0 else 0, emit_color=LAMP)
    for a, b in zip(points, points[1:]):
        dx, dy = b[0] - a[0], b[1] - a[1]
        L = math.hypot(dx, dy)
        n = max(1, round(L / 0.42))
        for i in range(n):
            t = (i + 0.5) / n
            box((0.3, 0.36, 0.05), (a[0] + dx * t, a[1] + dy * t, z + 0.012), stone, 0.02, parent, rot=(0, 0, math.atan2(dy, dx) + rng.uniform(-.1, .1)))


def hero():
    e, z = phone_ground()
    v = empty((0, 0, z), 0, e)
    s, l, c = LIT
    studio((-3.9, 1.0, 0), math.radians(8), s, v)
    living((0.75, 1.35, 0), math.radians(-4), l, v)
    cabin((4.7, 0.75, 0), math.radians(-14), c, v)
    hub = (0.2, -2.1)
    path([(-4.45, -1.0), (-4.0, -2.1), hub], 0, v, s)
    path([(-0.2, -0.65), hub], 0, v, l)
    path([(4.3, -0.75), (3.6, -2.1), hub], 0, v, c)
    path([hub, (0.2, -3.7)], 0, v, max(LIT))
    street_lamp(-1.75, -1.35, v, max(s, l))
    street_lamp(2.55, -1.35, v, max(l, c))
    mailbox(0.95, -2.75, v, math.radians(20))
    fence([(2.55, -0.62), (2.55, 1.0)], v)
    fence([(-1.15, -0.62), (-1.15, 0.6)], v)
    cat((0.75, 0.55, 2.94), math.radians(-60), v)
    bench((-2.75, -2.75, 0), math.radians(6), v)
    for i in range(26):
        fx, fy = rng.choice([(-2.6, -0.95), (1.9, -0.45), (-5.4, -1.7), (5.6, -1.6), (3.3, 0.9)])
        flower(fx + rng.uniform(-.42, .42), fy + rng.uniform(-.28, .28), v)
    for x, y, k, t in ((-6.6, 2.6, 1.25, 0), (-6.3, 0.2, .9, 0), (-1.75, 3.1, 1.3, 0), (-1.25, 2.3, .8, 1), (3.0, 3.0, 1.15, 0), (2.75, 1.9, .7, 1), (6.35, 2.7, 1.2, 0),
                       (6.7, 1.2, .8, 1), (-6.2, -2.5, .95, 1), (6.1, -2.4, .85, 0), (-2.5, 3.35, .9, 0), (3.9, 3.35, .8, 0), (-5.6, 3.3, .8, 1)):
        tree(x, y, k, v, t)
    for x, y, k in ((-2.35, -0.55, .9), (2.55, 0.0, .8), (-5.6, -1.0, .8), (6.1, -0.7, .8), (-3.0, -3.1, .9), (3.1, -3.2, 1), (5.0, -3.0, .7), (-5.1, -3.2, .7)):
        bush(x, y, k, v)
    ground("#12373C" if NIGHT else "#E3EDEB")
    lights()
    if A.cam == "wide":  # beside the headline on a wide page
        e.rotation_euler = (0, 0, math.radians(24))
        camera((3.2, -27, 16.5), (0.05, 0.0, 1.55), 51, 2.2, (0, 0), (1600, 1080))
    elif A.cam == "tall":  # under the headline on a phone: the slab turned so that it fills a narrow page
        e.rotation_euler = (0, 0, math.radians(47))
        camera((0, -30, 19), (0.1, 0.0, 1.25), 69, 2.6, (0, 0), (1200, 1130))
    else:  # card: a link preview or a store picture, the words on the left
        e.rotation_euler = (0, 0, math.radians(24))
        camera((3.2, -27, 16.5), (-0.2, 0.2, 1.55), 45, 2.8, (-0.17, 0.0), (1200, 630))


def robot(loc, rot, parent=None):
    """A coding session as a visitor: a small robot holding the slip it wants signed."""
    e = empty(loc, rot, parent)
    shell = mat("shell", "#F4F2EC", 0.35, coat=0.6)
    clay = mat("clay", CLAY, 0.45, coat=0.3)
    prism(rounded(0.62, 0.62, 0.16, 8), 0.44, shell, 0.07, e, loc=(0, 0, 0.6), seg=5)
    prism(rounded(0.78, 0.56, 0.17, 8), 0.56, shell, 0.08, e, loc=(0, 0, 1.27), seg=5)
    prism(rounded(0.6, 0.36, 0.11, 8), 0.05, mat("face", "#0C2528", 0.1, coat=1.0), 0.015, e, loc=(0, -0.28, 1.28))
    for s in (-1, 1):
        prism(rounded(0.075, 0.15, 0.036, 6), 0.03, mat("eye", "#FFD98A", 0.4, emit=6 if NIGHT else 2.5, emit_color=LAMP), 0.0, e, loc=(s * 0.13, -0.315, 1.29))
        cyl(0.1, 0.1, 0.22, (s * 0.16, 0, 0.2), clay, e, 24, bevel=0.03)
        prism(rounded(0.24, 0.12, 0.05, 6), 0.36, clay, 0.03, e, loc=(s * 0.16, -0.05, 0.08))
        cyl(0.075, 0.075, 0.1, (s * 0.43, 0, 1.28), clay, e, 24, rot=(0, math.radians(90), 0), bevel=0.02)
    cyl(0.018, 0.018, 0.24, (0, 0, 1.66), METAL, e, 10)
    ball(0.06, (0, 0, 1.81), clay, e)
    # One arm up to the bell, the other holding the slip.
    for x, rx, ry in ((0.4, -62, 18), (-0.38, -48, -10)):
        a = empty((x, -0.02, 0.8), 0, e)
        a.rotation_euler = (math.radians(rx), math.radians(ry), 0)
        cyl(0.06, 0.055, 0.46, (0, 0, 0.24 if x > 0 else -0.0), shell, a, 18, bevel=0.02)
        ball(0.085, (0, 0, 0.5 if x > 0 else -0.24), clay, a)
    slip = empty((-0.36, -0.36, 0.72), 0, e)
    slip.rotation_euler = (math.radians(-14), 0, math.radians(8))
    box((0.36, 0.02, 0.46), (0, 0, 0), mat("paper", "#FFFDF6", 0.8), 0.006, slip)
    for i, w in enumerate((0.24, 0.18, 0.21)):
        box((w, 0.01, 0.022), (-0.13 + w / 2, -0.014, 0.12 - i * 0.075), DARK, 0.0, slip)
    box((0.13, 0.012, 0.06), (0.07, -0.014, -0.15), mat("ok", TEAL, 0.5), 0.004, slip)
    return e


def bell():
    """A session at the front door, one hand on the bell: it asks before it goes in."""
    on = LIT[0]
    e = empty()
    # The front of the house, cut close.
    box((9, 0.4, 7), (0, 0.2, 3.2), WALL, 0.02, e)
    for i in range(14):
        box((9, 0.03, 0.02), (0, -0.01, 0.62 + i * 0.44), WALL2, 0.004, e)
    box((9, 0.5, 0.42), (0, 0.12, 0.12), STONE, 0.03, e)
    w, h = 1.35, 2.55
    arch = lambda W, H: [(-W / 2, 0), (W / 2, 0), (W / 2, H - W / 2)] + [(W / 2 * math.cos(math.radians(a)), H - W / 2 + W / 2 * math.sin(math.radians(a))) for a in range(6, 180, 6)] + [(-W / 2, H - W / 2)]
    d = empty((-0.55, -0.05, 0.32), 0, e)
    prism(arch(w + 0.34, h + 0.17), 0.22, TRIM, 0.03, d)
    prism(arch(w, h), 0.14, mat("bdoor", "#0F5B55", 0.4, coat=0.5), 0.02, d, loc=(0, -0.08, 0))
    for zz in (0.35, 1.02):
        for s in (-1, 1):
            prism(rounded(0.46, 0.5, 0.05, 5), 0.05, mat("bdoor2", "#0C4B46", 0.4, coat=0.5), 0.02, d, loc=(s * 0.3, -0.155, zz + 0.1))
    prism([(0.5 * math.cos(math.radians(a)), 0.5 * math.sin(math.radians(a))) for a in range(0, 181, 6)], 0.05, window_mat(on), 0.0, d, loc=(0, -0.16, 1.85))
    for a in (45, 90, 135):
        box((0.5, 0.06, 0.035), (0.25 * math.cos(math.radians(a)), -0.18, 1.85 + 0.25 * math.sin(math.radians(a))), TRIM, 0.006, d, rot=(0, -math.radians(a), 0))
    ball(0.075, (0.5, -0.24, 1.12), mat("brass", "#E0A63A", 0.22, 1.0), d)
    # Bell button beside the door, glowing: someone is waiting.
    prism(rounded(0.24, 0.42, 0.1, 8), 0.07, DARK, 0.015, e, loc=(0.62, -0.05, 1.62))
    cyl(0.07, 0.07, 0.05, (0.62, -0.1, 1.62), mat("bellb", "#FFE2AE", 0.3, emit=16 if NIGHT else 4, emit_color=LAMP), e, 30, rot=(math.radians(90), 0, 0))
    # Porch lamp.
    box((0.16, 0.12, 0.3), (0.95, -0.05, 2.85), DARK, 0.02, e)
    box((0.05, 0.4, 0.05), (0.95, -0.22, 2.98), DARK, 0.01, e)
    cyl(0.14, 0.2, 0.34, (0.95, -0.42, 2.74), window_mat(1.2 * on), e, 6)
    cyl(0.26, 0.05, 0.14, (0.95, -0.42, 2.98), DARK, e, 6)
    if NIGHT:
        lamp_light("POINT", (0.95, -0.55, 2.6), 95 * on, size=0.15, parent=e)
    window(e, -3.0, -0.02, 1.95, 1.4, 1.6, on, bars=(1, 1), frame=0.09)
    spill(e, (-3.0, -0.4, 1.7), 30 * on, 1.4)
    # Steps, mat, pots.
    box((3.0, 1.7, 0.2), (0.0, -0.85, 0.1), STONE, 0.04, e)
    box((3.8, 2.5, 0.12), (0.1, -1.2, 0.02), STONE, 0.04, e)
    box((1.15, 0.62, 0.05), (-0.55, -0.75, 0.22), mat("mat", CLAY, 1.0, bump=0.9), 0.02, e)
    robot((0.42, -1.02, 0.2), math.radians(14), e)
    for x, k in ((-1.75, 1.0), (1.95, .8)):
        cyl(0.2 * k, 0.28 * k, 0.42 * k, (x, -0.55, 0.42 * k * .5 + 0.2), mat("pot", CLAY, 0.8), e, 30, bevel=0.03)
        for j in range(3):
            ball(0.3 * k * (1 - j * .2), (x, -0.55, 0.2 + (0.66 + j * 0.34) * k), LEAF[1], e)
    ground("#12373C" if NIGHT else "#DCE8E6")
    lights()
    camera((3.6, -10.8, 2.5), (0.1, -0.2, 1.62), 62, 2.4, (0, 0), (1440, 1200))


def dome():
    """A house under a glass dome: nothing on the internet can reach it."""
    on = LIT[0]
    base = empty()
    cyl(3.3, 3.3, 0.36, (0, 0, 0.18), mat("wbase", "#6B4630", 0.5, coat=0.4), base, 120, bevel=0.07)
    cyl(3.0, 3.0, 0.1, (0, 0, 0.4), mat("moss", "#1F5B50" if NIGHT else "#7DB898", 0.95, bump=0.6), base, 120)
    e = empty((0.0, 0.25, 0.44), math.radians(-10), base)
    living((0, 0, 0), 0, on, e).scale = (0.88, 0.88, 0.88)
    path([(-0.75, -1.35), (-0.55, -2.2)], 0.0, e, on)
    street_lamp(0.55, -1.75, e, on, h=1.25)
    for x, y, k, t in ((-2.05, 0.5, .85, 0), (2.1, 0.95, .95, 0), (1.95, -0.95, .55, 1), (-1.9, -0.95, .5, 1), (0.2, 1.95, 1.0, 0), (-1.1, 1.75, .8, 0)):
        tree(x, y, k, e, t)
    for x, y, k in ((1.2, -1.3, .6), (-1.5, -1.5, .55)):
        bush(x, y, k, e)
    # The dome: a thin glass shell, a profile turned round z.
    R, H, n = 2.85, 4.9, 96
    prof = [(R, 0.44), (R, H - R)] + [(R * math.cos(math.radians(a)), H - R + R * math.sin(math.radians(a))) for a in range(4, 91, 4)]
    v, f = [], []
    for r, zz in prof[:-1]:
        v += [(r * math.cos(2 * math.pi * i / n), r * math.sin(2 * math.pi * i / n), zz) for i in range(n)]
    top = len(v)
    v.append((0, 0, H))
    k = len(prof) - 1
    for j in range(k - 1):
        f += [(j * n + i, j * n + (i + 1) % n, (j + 1) * n + (i + 1) % n, (j + 1) * n + i) for i in range(n)]
    f += [((k - 1) * n + i, (k - 1) * n + (i + 1) % n, top) for i in range(n)]
    g = bpy.data.materials.new("glass")  # a thin shell: it reflects at the edges and bends nothing
    g.use_nodes = True
    nt = g.node_tree
    nt.nodes.clear()
    out, mix = nt.nodes.new("ShaderNodeOutputMaterial"), nt.nodes.new("ShaderNodeMixShader")
    clear, shine, edge = nt.nodes.new("ShaderNodeBsdfTransparent"), nt.nodes.new("ShaderNodeBsdfGlossy"), nt.nodes.new("ShaderNodeLayerWeight")
    clear.inputs["Color"].default_value = lin("#F1FBFA")
    shine.inputs["Roughness"].default_value = 0.02
    edge.inputs["Blend"].default_value = 0.16 if NIGHT else 0.08
    outer, back = nt.nodes.new("ShaderNodeMath"), nt.nodes.new("ShaderNodeNewGeometry")  # the far side stays clear
    outer.operation = "MULTIPLY"
    flip = nt.nodes.new("ShaderNodeMath")
    flip.operation = "SUBTRACT"
    flip.inputs[0].default_value = 1.0
    nt.links.new(back.outputs["Backfacing"], flip.inputs[1])
    nt.links.new(edge.outputs["Fresnel"], outer.inputs[0])
    nt.links.new(flip.outputs[0], outer.inputs[1])
    nt.links.new(outer.outputs[0], mix.inputs[0])
    nt.links.new(clear.outputs[0], mix.inputs[1])
    nt.links.new(shine.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs[0])
    o = add("dome", v, f, g, smooth=False)
    for p in o.data.polygons:
        p.use_smooth = True
    ball(0.13, (0, 0, H + 0.1), mat("knob", "#E0A63A", 0.22, 1.0))
    ground("#12373C" if NIGHT else "#DCE8E6")
    lights()
    lamp_light("AREA", (7, -5, 8), 260 if NIGHT else 500, "#CDE8EE", 3.2, rot=(math.radians(48), 0, math.radians(54)))
    camera((2.4, -15.5, 6.4), (0, 0, 2.05), 58, 3.2, (0, 0), (1400, 1300))


def lone():
    """empty: one house with its lights off. The app shows it until a PC is connected."""
    e = empty((0, 0, 0), math.radians(-18))
    living((0, 0, 0), 0, LIT[0], e)
    path([(-0.86, -1.6), (-0.86, -2.7)], 0, e, LIT[0])
    mailbox(0.3, -2.3, e, math.radians(12), LIT[0] > 0)
    for x, y, k, t in ((-2.6, 0.5, 1.15, 0), (2.7, 0.9, 1.25, 0), (2.45, -0.9, .6, 1), (-2.35, -1.0, .6, 1)):
        tree(x, y, k, e, t)
    bush(1.5, -1.65, .8, e)
    ground("#12373C" if NIGHT else "#E3EDEB")
    lights()
    camera((1.2, -17, 6.8), (0, 0, 1.35), 62, 4.0, (0, 0), (1200, 860))


{"hero": hero, "bell": bell, "dome": dome, "empty": lone}[A.scene]()

# ── Render ──
S.render.engine = "CYCLES"
S.cycles.device = "CPU"
S.cycles.samples = A.spp
S.cycles.use_adaptive_sampling = True
S.cycles.adaptive_threshold = 0.02
S.cycles.use_denoising = True
S.cycles.denoiser = "OPENIMAGEDENOISE"
S.cycles.max_bounces = 7 if A.scene != "dome" else 14
S.cycles.transparent_max_bounces = 16
S.cycles.sample_clamp_indirect = 6
S.cycles.caustics_refractive = S.cycles.caustics_reflective = False
S.render.film_transparent = A.alpha
S.view_settings.view_transform = "AgX"
S.view_settings.look = "AgX - Punchy" if NIGHT else "AgX - Medium High Contrast"
S.view_settings.exposure = 0.7 if NIGHT else 0.25
S.render.image_settings.file_format = "PNG"
S.render.image_settings.color_mode = "RGBA" if A.alpha else "RGB"
S.render.image_settings.color_depth = "16"
S.render.filepath = A.out
bpy.ops.render.render(write_still=True)
