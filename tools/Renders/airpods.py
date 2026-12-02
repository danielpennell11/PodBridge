"""
Renders PodBridge's built-in AirPods images with Blender (original models, no Apple artwork).

    (unset OCIO first so Blender uses its own colour config)
    blender -b -P tools/Renders/airpods.py -- --out Assets/Devices [--models 2720,2420] [--shots buds,case,closed,tray] [--samples 256]

Writes <out>/<model>/{buds,case,case-closed,tray}.png on transparent backgrounds.
Units are centimetres (1 Blender unit = 1 cm of the real product).
"""
import argparse
import math
import os
import sys

import bpy
import bmesh
from mathutils import Euler, Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

# ---------------------------------------------------------------------------------------------
# Model parameters. Model IDs are as PodBridge sees them (advertisement byte order).

MODELS = {
    # AirPods (1st and 2nd generation): small round head, long thin stem, no eartip; tall case.
    "0220": dict(
        head_r=0.80, head_scale=(1.0, 0.96, 0.84), bulge=(0.34, -0.02, -0.08), bulge_r=0.50,
        stem_len=2.05, stem_r=0.25, stem_tilt=0, stem_x=0.42, neck_k=1.15, shoulder=(-0.18, 1.55),
        tip=False, vent=(0.07, 0.20), vent_at=(-0.30, 0.05), ear_grille=None, sensor=False,
        classic_details=True, pose=dict(yaw=0, tilt=0, gap=1.0), notch=True,
        buds_2d=True,   # the buds themselves are drawn by tools/ClassicArt (see CLAUDE.md)
        case_w=4.43, case_d=2.13, case_h=5.35, case_r=1.30, edge_r=0.95, lanyard=False, split=0.74,
        case_bud=dict(x=1.0, z=0.62, yaw=0, tilt=0, scale=1.0),
    ),
    # AirPods (3rd generation): Pro-like head without an eartip, short stem; wide, round case.
    "1320": dict(
        head_r=0.92, head_scale=(1.0, 0.92, 0.88), bulge=(0.42, -0.10, -0.16), bulge_r=0.62,
        stem_len=1.30, stem_r=0.26, stem_tilt=4, tip=False, vent=(0.10, 0.22), ear_grille=(0.17, 0.25),
        case_w=5.44, case_d=2.14, case_h=4.64, case_r=1.75, edge_r=0.98, lanyard=False,
        case_bud=dict(yaw=4, tilt=8),
    ),
    # AirPods 4 (with or without noise cancellation): like the 3rd generation with a shorter stem; smaller case, hidden light.
    "1920": dict(
        head_r=0.92, head_scale=(1.0, 0.93, 0.89), bulge=(0.42, -0.10, -0.16), bulge_r=0.62,
        stem_len=1.10, stem_r=0.27, stem_tilt=4, tip=False, vent=(0.10, 0.20), ear_grille=(0.17, 0.25),
        case_w=5.00, case_d=2.12, case_h=4.62, case_r=1.70, edge_r=0.98, lanyard=False, led=False,
        case_bud=dict(yaw=4, tilt=8, x=1.3),
    ),
    # AirPods Max (Lightning and USB-C look the same).
    "0A20": dict(kind="max"),
    # AirPods Pro 2 (USB-C): longer stem, bean-shaped head, case with a lanyard loop.
    "2420": dict(
        head_r=0.92, head_scale=(1.0, 0.90, 0.86), bulge=(0.46, -0.10, -0.20), bulge_r=0.66,
        stem_len=1.45, stem_r=0.27, stem_tilt=5,
        tip_r=0.47, tip_len=0.48,
        case_w=6.06, case_d=2.17, case_h=4.52, case_r=1.45, edge_r=0.98, lanyard=True,
    ),
    # AirPods Pro 3: rounder, slightly larger head and a shorter stem; slimmer case, no loop.
    "2720": dict(
        head_r=0.98, head_scale=(1.0, 0.94, 0.92), bulge=(0.44, -0.08, -0.18), bulge_r=0.68,
        stem_len=1.20, stem_r=0.29, stem_tilt=4,
        tip_r=0.48, tip_len=0.44,
        case_w=6.00, case_d=2.10, case_h=4.40, case_r=1.50, edge_r=0.95, lanyard=False,
    ),
}

# ---------------------------------------------------------------------------------------------
# Scene helpers


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    return scene


def link(obj):
    bpy.context.scene.collection.objects.link(obj)
    return obj


def material(name, color, roughness, metallic=0.0, sss=0.0, coat=0.0, emission=None, strength=0.0, spec=0.5):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1)
    b.inputs["Roughness"].default_value = roughness
    b.inputs["Metallic"].default_value = metallic
    b.inputs["Specular IOR Level"].default_value = spec
    if sss:
        b.inputs["Subsurface Weight"].default_value = sss
        b.inputs["Subsurface Radius"].default_value = (0.08, 0.07, 0.06)
        b.inputs["Subsurface Scale"].default_value = 0.2
    if coat:
        b.inputs["Coat Weight"].default_value = coat
        b.inputs["Coat Roughness"].default_value = 0.05
    if emission:
        b.inputs["Emission Color"].default_value = (*emission, 1)
        b.inputs["Emission Strength"].default_value = strength
    return m


def grille_material():
    """Perforated dark metal mesh: Voronoi cells give the holes, with a little bump."""
    m = bpy.data.materials.new("Grille")
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    tc = nt.nodes.new("ShaderNodeTexCoord")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Scale"].default_value = (48, 48, 48)
    vor = nt.nodes.new("ShaderNodeTexVoronoi")
    vor.feature = "F1"
    vor.inputs["Randomness"].default_value = 0.0
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].position = 0.30
    ramp.color_ramp.elements[0].color = (0.004, 0.004, 0.005, 1)
    ramp.color_ramp.elements[1].position = 0.45
    ramp.color_ramp.elements[1].color = (0.022, 0.022, 0.025, 1)
    bump = nt.nodes.new("ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.6
    bump.inputs["Distance"].default_value = 0.002
    nt.links.new(tc.outputs["Object"], mp.inputs["Vector"])
    nt.links.new(mp.outputs["Vector"], vor.inputs["Vector"])
    nt.links.new(vor.outputs["Distance"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], b.inputs["Base Color"])
    nt.links.new(vor.outputs["Distance"], bump.inputs["Height"])
    nt.links.new(bump.outputs["Normal"], b.inputs["Normal"])
    b.inputs["Metallic"].default_value = 0.35
    b.inputs["Roughness"].default_value = 0.5
    return m


def materials():
    plastic = material("Plastic", (0.88, 0.88, 0.885), 0.09, sss=0.02, coat=1.0, spec=0.5)
    silicone = material("Silicone", (0.83, 0.83, 0.83), 0.42, sss=0.45, spec=0.35)
    sb = silicone.node_tree.nodes["Principled BSDF"]
    sb.inputs["Sheen Weight"].default_value = 0.4
    sb.inputs["Sheen Roughness"].default_value = 0.4
    return dict(
        plastic=plastic,
        grille=grille_material(),
        plastic_matte=material("PlasticMatte", (0.70, 0.70, 0.71), 0.35, sss=0.03),
        silicone=silicone,
        mesh=material("Mesh", (0.012, 0.012, 0.014), 0.85, spec=0.08),
        chrome=material("Chrome", (0.90, 0.90, 0.92), 0.07, metallic=1.0),
        led=material("Led", (0.1, 0.9, 0.2), 0.3, emission=(0.15, 1.0, 0.3), strength=4.0),
        dark=material("Dark", (0.02, 0.02, 0.024), 0.45, spec=0.3),
    )


# ---------------------------------------------------------------------------------------------
# Illustrated styles: flat toon fills (EEVEE "Shader to RGB" + a constant ramp) with Freestyle outlines.

STYLES = {
    # white fills, one cool shadow tone, slate outlines
    "flat": dict(fill=(0.97, 0.97, 0.98), shade=(0.80, 0.84, 0.90), deep=(0.66, 0.71, 0.80), line=(0.16, 0.19, 0.25),
                 dark=(0.20, 0.22, 0.28), metal=(0.80, 0.83, 0.88), led=(0.25, 0.85, 0.40), width=2.2, shadow=0.16),
    # PodBridge blue duotone, matching the app icon
    "duotone": dict(fill=(0.93, 0.96, 1.0), shade=(0.66, 0.80, 0.99), deep=(0.45, 0.65, 0.97), line=(0.02, 0.36, 0.86),
                    dark=(0.05, 0.30, 0.75), metal=(0.75, 0.86, 1.0), led=(0.25, 0.85, 0.40), width=2.2, shadow=0.0),
    # outline drawing: white with fine dark lines and almost no shading
    "glyph": dict(fill=(1.0, 1.0, 1.0), shade=(1.0, 1.0, 1.0), deep=(1.0, 1.0, 1.0), line=(0.05, 0.42, 0.95),
                  dark=(0.05, 0.42, 0.95), metal=(1.0, 1.0, 1.0), led=(1.0, 1.0, 1.0), width=4.0, shadow=0.0),
    "line": dict(fill=(1.0, 1.0, 1.0), shade=(0.93, 0.94, 0.96), deep=(0.93, 0.94, 0.96), line=(0.10, 0.11, 0.14),
                 dark=(0.40, 0.42, 0.48), metal=(0.93, 0.94, 0.96), led=(0.25, 0.85, 0.40), width=1.6, shadow=0.0),
}


def toon(name, fill, shade, deep):
    """Three flat tones picked by how much light the surface gets."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    for n in list(nt.nodes):
        if n.type != "OUTPUT_MATERIAL":
            nt.nodes.remove(n)
    out = nt.nodes["Material Output"]
    dif = nt.nodes.new("ShaderNodeBsdfDiffuse")
    s2r = nt.nodes.new("ShaderNodeShaderToRGB")
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.interpolation = "CONSTANT"
    el = ramp.color_ramp.elements
    el[0].position, el[0].color = 0.0, (*deep, 1)
    el[1].position, el[1].color = 0.18, (*shade, 1)
    e3 = el.new(0.42)
    e3.color = (*fill, 1)
    em = nt.nodes.new("ShaderNodeEmission")
    nt.links.new(dif.outputs["BSDF"], s2r.inputs["Shader"])
    nt.links.new(s2r.outputs["Color"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
    return m


def flat(name, color):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    for n in list(nt.nodes):
        if n.type != "OUTPUT_MATERIAL":
            nt.nodes.remove(n)
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = (*color, 1)
    nt.links.new(em.outputs["Emission"], nt.nodes["Material Output"].inputs["Surface"])
    return m


def style_materials(st):
    body = toon("Body", st["fill"], st["shade"], st["deep"])
    inner = toon("Inner", st["shade"], st["deep"], st["deep"])
    dark = flat("Dark", st["dark"])
    metal = flat("Metal", st["metal"])
    return dict(plastic=body, plastic_matte=inner, silicone=body, grille=dark, mesh=dark, dark=dark,
                chrome=metal, led=flat("Led", st["led"]), stylised=True)


def setup_style(scene, res, st):
    for engine in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
        try:
            scene.render.engine = engine
            break
        except TypeError:
            pass
    scene.render.film_transparent = True
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.view_transform = "Standard"   # flat colours must come out exactly as set
    scene.eevee.taa_render_samples = 64
    sun = bpy.data.lights.new("Sun", "SUN")
    sun.energy = 3.0
    sun.angle = math.radians(8)
    o = link(bpy.data.objects.new("Sun", sun))
    o.rotation_euler = (Vector((0, 0, 0)) - Vector((-5, -7, 9))).to_track_quat("-Z", "Y").to_euler()
    world = bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.6
    # outlines
    scene.render.use_freestyle = True
    scene.render.line_thickness_mode = "ABSOLUTE"
    scene.render.line_thickness = max(1.3, st["width"] * res[0] / 800)   # small images still need a visible line
    fs = scene.view_layers[0].freestyle_settings
    fs.crease_angle = math.radians(120)
    ls = fs.linesets[0] if fs.linesets else fs.linesets.new("Lines")
    ls.select_silhouette = True
    ls.select_border = True
    ls.select_crease = True
    ls.select_external_contour = True
    if ls.linestyle is None:
        ls.linestyle = bpy.data.linestyles.new("Outline")
    ls.linestyle.color = st["line"]
    ls.linestyle.thickness = 1.0


def mesh_from(obj, name):
    """Freezes an object (metaball, modifiers) into a plain mesh object."""
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(obj.evaluated_get(dg))
    new = bpy.data.objects.new(name, me)
    new.matrix_world = obj.matrix_world.copy()
    link(new)
    bpy.data.objects.remove(obj)
    return new


def smooth(obj):
    for p in obj.data.polygons:
        p.use_smooth = True


def add_mod(obj, kind, **kw):
    m = obj.modifiers.new(kind.lower(), kind)
    for k, v in kw.items():
        setattr(m, k, v)
    return m


def apply_all(obj):
    bpy.context.view_layer.objects.active = obj
    for m in list(obj.modifiers):
        bpy.ops.object.modifier_apply(modifier=m.name)


def boolean(obj, cutter, op):
    add_mod(obj, "BOOLEAN", object=cutter, operation=op, solver="EXACT")
    apply_all(obj)


def bvh(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.transform(obj.matrix_world)
    tree = BVHTree.FromBMesh(bm)
    bm.free()
    return tree


def on_surface(tree, origin, direction):
    """Raycasts onto a surface; returns (point, normal)."""
    hit = tree.ray_cast(Vector(origin), Vector(direction).normalized())
    if hit[0] is None:
        raise RuntimeError(f"ray from {origin} missed")
    return hit[0], hit[1]


def decal(name, mat, point, normal, size, depth=0.05, sink=0.03, spin=0.0):
    """A flattened ellipsoid pressed into a surface, aligned to its normal: grilles, sensors, LEDs."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=48, v_segments=24, radius=1.0)
    bm.to_mesh(me)
    bm.free()
    obj = link(bpy.data.objects.new(name, me))
    rot = Vector(normal).to_track_quat("Z", "Y")
    obj.matrix_world = (Matrix.Translation(Vector(point) - Vector(normal) * sink)
                        @ rot.to_matrix().to_4x4()
                        @ Matrix.Rotation(math.radians(spin), 4, "Z")
                        @ Matrix.Diagonal((size[0], size[1], depth, 1)))
    obj.data.materials.append(mat)
    smooth(obj)
    return obj


# ---------------------------------------------------------------------------------------------
# Earbud


def build_bud(name, p, mats, mirror=False):
    """One earbud in its own frame: head at the origin, stem down (-Z), eartip toward +X (−X if mirrored)."""
    s = -1.0 if mirror else 1.0
    mb = bpy.data.metaballs.new(name + "Meta")
    mb.resolution = 0.022
    mb.render_resolution = 0.022
    mb.threshold = 0.6
    head = mb.elements.new(type="ELLIPSOID")
    head.co = (0, 0, 0)
    head.radius = p["head_r"]
    head.size_x, head.size_y, head.size_z = p["head_scale"]
    bulge = mb.elements.new(type="BALL")
    bulge.co = (s * p["bulge"][0], p["bulge"][1], p["bulge"][2])
    bulge.radius = p["bulge_r"]
    # stem: a rounded box, leaning a little toward the face
    stem = mb.elements.new(type="CUBE")
    half = p["stem_len"] / 2
    sx_off = p.get("stem_x", 0.14)
    stem.co = (-s * sx_off, 0.12, -0.62 - half)
    stem.radius = p["stem_r"]
    stem.size_x, stem.size_y, stem.size_z = 0.06, 0.025, half
    stem.rotation = Euler((math.radians(-p["stem_tilt"]), 0, 0)).to_quaternion()
    neck = mb.elements.new(type="ELLIPSOID")
    neck.co = (-s * sx_off, 0.11, -0.66)
    neck.radius = p["stem_r"] * p.get("neck_k", 1.55)
    neck.size_x, neck.size_y, neck.size_z = 1.0, 0.9, 2.0

    if p.get("shoulder"):
        # the stem rises and curves into the head (classic AirPods) instead of meeting its underside
        sz, sk = p["shoulder"]
        sh = mb.elements.new(type="BALL")
        sh.co = (-s * sx_off, 0.06, sz)
        sh.radius = p["stem_r"] * sk

    meta = link(bpy.data.objects.new(name + "MetaObj", mb))
    body = mesh_from(meta, name)
    body.data.materials.append(mats["plastic"])
    add_mod(body, "SMOOTH", iterations=20, factor=0.6)            # metaball surfaces are slightly lumpy
    add_mod(body, "CORRECTIVE_SMOOTH", iterations=6, factor=0.5)
    apply_all(body)
    smooth(body)
    tree = bvh(body)
    parts = [body]

    # Eartip (Pro): a soft silicone dome on the ear side, angled forward and down.
    # Without one (AirPods 1-4) the speaker grille sits right on the head there.
    d = Vector((s * 1.0, -1.10, -0.25)).normalized()
    base_pt, base_n = on_surface(tree, Vector((s * 0.2, -0.05, -0.12)) + d * 3, -d)
    if p.get("tip", True):
        tip = build_eartip(name + "Tip", p, mats)
        tip.matrix_world = Matrix.Translation(base_pt - d * 0.20) @ d.to_track_quat("Z", "Y").to_matrix().to_4x4()
        parts.append(tip)
    elif p.get("ear_grille"):
        d2 = Vector((s * 1.0, -1.7, -0.15)).normalized()
        sp, sn = on_surface(tree, Vector((s * 0.2, -0.05, -0.1)) + d2 * 3, -d2)
        parts.append(decal(name + "Speaker", mats["grille"], sp, sn, p["ear_grille"], sink=0.035, spin=s * 20))

    # Black mesh vent on top of the head, and the skin-detect sensor on the outer face.
    vent = p.get("vent", (0.16, 0.34))
    if vent:
        vx, vy = p.get("vent_at", (-0.06, -0.38))
        pt, n = on_surface(tree, (s * vx, vy, 3.0), (0, 0, -1))
        parts.append(decal(name + "Vent", mats["grille"], pt, n, vent, sink=0.04, depth=0.045, spin=0 if "vent_at" in p else s * 32))
    if p.get("sensor", True):
        pt, n = on_surface(tree, (s * 0.15, 3, 0.05), (0, -1, 0))
        parts.append(decal(name + "Sensor", mats["dark"], pt, n, (0.14, 0.22), sink=0.03))

    if p.get("classic_details"):
        pt, n = on_surface(tree, (s * 0.38, -3, -0.02), (0, 1, 0))
        parts.append(decal(name + "Dot", mats["dark"], pt, n, (0.075, 0.075), sink=0.03, depth=0.04))
        pt, n = on_surface(tree, (-s * (p["stem_x"] - 0.12), -3, -0.78), (0, 1, 0))
        parts.append(decal(name + "Pin", mats["dark"], pt, n, (0.025, 0.025), sink=0.02, depth=0.03))

    # Chrome tip on the stem with the mic slot.
    bottom = Vector((-s * sx_off, 0.10, -0.55 - p["stem_len"]))
    pt2, n2 = on_surface(tree, bottom + Vector((0, -1.0, 0.25)), (0, 1, 0))
    if not mats.get("stylised"):
        pt, n = on_surface(tree, bottom + Vector((0, 0, -2)), (0, 0, 1))
        parts.append(decal(name + "Cap", mats["chrome"], pt, n, (0.2, 0.13), sink=0.04, depth=0.05))
        parts.append(decal(name + "Mic", mats["chrome"], pt2, n2, (0.17, 0.075), sink=0.025, depth=0.04))
    if not p.get("classic_details"):
        parts.append(decal(name + "MicSlot", mats["grille"], pt2, n2, (0.12, 0.042), sink=0.03, depth=0.04))
    elif mats.get("stylised"):
        # the steel end cap, drawn as a fine seam line just above the foot of the stem
        pt3, n3 = on_surface(tree, bottom + Vector((0, -1.0, 0.28)), (0, 1, 0))
        parts.append(decal(name + "Seam", mats["dark"], pt3, n3, (0.17, 0.012), sink=0.02, depth=0.03))

    root = link(bpy.data.objects.new(name + "Root", None))
    for o in parts:
        o.parent = root
    return root, parts


def build_eartip(name, p, mats):
    """Silicone tip along +Z from its base: a soft mushroom dome (revolved profile) with the nozzle opening on top."""
    r, L = p["tip_r"], p["tip_len"]
    # (radius, height) from the base out round the flange and up over the dome to the nozzle lip
    profile = [(r * 0.62, 0.0), (r * 0.86, 0.02), (r * 0.99, L * 0.18), (r * 1.03, L * 0.40), (r * 0.98, L * 0.62),
               (r * 0.84, L * 0.82), (r * 0.62, L * 0.95), (r * 0.40, L * 1.0), (r * 0.30, L * 0.97), (r * 0.26, L * 0.88)]
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    verts = [bm.verts.new((x, 0, z)) for x, z in profile]
    edges = [bm.edges.new((verts[i], verts[i + 1])) for i in range(len(verts) - 1)]
    bmesh.ops.spin(bm, geom=verts + edges, cent=(0, 0, 0), axis=(0, 0, 1), angle=math.tau, steps=64, use_merge=True)
    bm.to_mesh(me)
    bm.free()
    tip = link(bpy.data.objects.new(name, me))
    tip.data.materials.append(mats["silicone"])
    add_mod(tip, "SUBSURF", levels=2, render_levels=2)
    apply_all(tip)
    smooth(tip)
    # dark mesh filter visible down the nozzle
    nozzle = decal(name + "Nozzle", mats["grille"], (0, 0, L * 0.86), (0, 0, 1), (r * 0.34, r * 0.34), depth=0.04, sink=0.0)
    nozzle.parent = tip
    return tip


# ---------------------------------------------------------------------------------------------
# Case


def rounded_box(name, w, d, h, corner, edge):
    """Case shell: front-view corners rounded by `corner`, front/back edges rounded by `edge`."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Diagonal((w, d, h, 1)))
    # 1) the four edges running front-to-back (Y) give the rounded-rectangle outline
    ys = [e for e in bm.edges if abs((e.verts[0].co - e.verts[1].co).normalized().y) > 0.99]
    bmesh.ops.bevel(bm, geom=ys, offset=corner, segments=16, profile=0.5, affect="EDGES")
    # 2) then round every edge around the front and back faces
    bm.edges.ensure_lookup_table()
    rim = [e for e in bm.edges if abs(e.verts[0].co.y) > d / 2 - 1e-4 and abs(e.verts[1].co.y) > d / 2 - 1e-4
           and abs(e.verts[0].co.y - e.verts[1].co.y) < 1e-4
           and all(len(f.verts) for f in e.link_faces)
           and any(abs(f.normal.y) < 0.99 for f in e.link_faces)]
    bmesh.ops.bevel(bm, geom=rim, offset=edge, segments=12, profile=0.5, affect="EDGES")
    bm.to_mesh(me)
    bm.free()
    obj = link(bpy.data.objects.new(name, me))
    obj.location.z = h / 2
    smooth(obj)
    return obj


def clean_normals(obj):
    """Large flat faces next to tight bevels shade with streaks; weighting normals by face area fixes it."""
    smooth(obj)
    add_mod(obj, "WEIGHTED_NORMAL", mode="FACE_AREA", weight=50, keep_sharp=True)


def slab(name, zmin, zmax, w=20, d=20):
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0, matrix=Matrix.Translation((0, 0, (zmin + zmax) / 2)) @ Matrix.Diagonal((w, d, zmax - zmin, 1)))
    bm.to_mesh(me)
    bm.free()
    return link(bpy.data.objects.new(name, me))


def half_case(name, p, below, split, cap=False, wall=0.11):
    """Cuts the rounded case at `split` (a clean bisect, no booleans). The cut edge gets real wall
    thickness so the seam reads as a fine dark line and an open lid shows its rim. `cap` closes the
    cut with a flat deck (the base's top when open)."""
    box = rounded_box(name, p["case_w"], p["case_d"], p["case_h"], p["case_r"], p["edge_r"])
    bm = bmesh.new()
    bm.from_mesh(box.data)
    bm.transform(Matrix.Translation(box.location))   # matrix_world isn't updated yet
    geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
    bmesh.ops.bisect_plane(bm, geom=geom, plane_co=(0, 0, split), plane_no=(0, 0, 1),
                           clear_outer=below, clear_inner=not below)
    if cap:
        boundary = [e for e in bm.edges if e.is_boundary]
        bmesh.ops.holes_fill(bm, edges=boundary, sides=0)
    bm.to_mesh(box.data)
    bm.free()
    box.matrix_world = Matrix.Identity(4)
    smooth(box)
    if cap:
        for poly in box.data.polygons:
            if abs(poly.normal.z) > 0.999 and abs(poly.center.z - split) < 1e-3:
                poly.use_smooth = False
    else:
        add_mod(box, "SOLIDIFY", thickness=wall, offset=-1, use_even_offset=True, use_rim=True)
        apply_all(box)
    return box


def build_case(p, mats, open_angle=0.0, buds=None):
    w, d, h = p["case_w"], p["case_d"], p["case_h"]
    split = h * p.get("split", 0.71)
    gap = 0.015

    base = half_case("Base", p, True, split - gap, cap=bool(open_angle))
    lid = half_case("Lid", p, False, split + gap)
    base.data.materials.append(mats["plastic"])
    lid.data.materials.append(mats["plastic"])
    parts = [base]

    if open_angle:
        # inside of the lid a touch greyer, like the real moulding in shadow
        lid.data.materials.append(mats["plastic_matte"])
        for poly in lid.data.polygons:
            if poly.normal.z < -0.2 or (abs(poly.center.x) < w / 2 - 0.15 and abs(poly.center.y) < d / 2 - 0.15):
                poly.material_index = 1
        if buds:
            for b in buds:
                pocket = b["body"].copy()
                pocket.data = b["body"].data.copy()
                link(pocket)
                pocket.matrix_world = b["body"].matrix_world @ Matrix.Diagonal((1.07, 1.07, 1.07, 1))
                bpy.context.view_layer.update()
                boolean(base, pocket, "DIFFERENCE")
                bpy.data.objects.remove(pocket)

        hinge_y, hinge_z = d / 2 - 0.06, split
        lid.matrix_world = (Matrix.Translation((0, hinge_y, hinge_z)) @ Matrix.Rotation(math.radians(-open_angle), 4, "X")
                            @ Matrix.Translation((0, -hinge_y, -hinge_z)))
        # the steel hinge between the halves
        me = bpy.data.meshes.new("Hinge")
        bm = bmesh.new()
        bmesh.ops.create_cone(bm, cap_ends=True, segments=32, radius1=0.15, radius2=0.15, depth=1.0,
                              matrix=Matrix.Translation((0, hinge_y - 0.2, hinge_z + 0.04)) @ Matrix.Rotation(math.pi / 2, 4, "Y"))
        bm.to_mesh(me)
        bm.free()
        hinge = link(bpy.data.objects.new("Hinge", me))
        hinge.data.materials.append(mats["chrome"])
        smooth(hinge)
        parts.append(hinge)
    parts.append(lid)
    clean_normals(base)
    clean_normals(lid)

    # status light on the front
    tree = bvh(base)
    pt, n = on_surface(tree, (0, -5, split * 0.62), (0, 1, 0))
    if p.get("led", True):
        parts.append(decal("Led", mats["led"], pt, n, (0.075, 0.075), depth=0.02, sink=0.012))
    if p.get("notch"):
        pt, n = on_surface(tree, (0, -5, split - 0.16), (0, 1, 0))
        parts.append(decal("Notch", mats["plastic"], pt, n, (0.62, 0.075), depth=0.06, sink=0.035))
    if p["lanyard"]:
        pt, n = on_surface(tree, (5, 0, split * 0.75), (-1, 0, 0))
        parts.append(decal("Loop", mats["chrome"], pt, n, (0.06, 0.32), depth=0.03, sink=0.02))
    return parts


# ---------------------------------------------------------------------------------------------
# Lighting, camera, render


def setup_render(scene, res, samples):
    scene.render.engine = "CYCLES"
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for kind in ("OPTIX", "CUDA"):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            if any(dv.type == kind for dv in prefs.devices):
                for dv in prefs.devices:
                    dv.use = dv.type == kind
                scene.cycles.device = "GPU"
                break
        except Exception:
            pass
    scene.cycles.samples = samples
    scene.cycles.use_denoising = True
    scene.render.film_transparent = True
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    # Prefer a neutral product-shot transform; run without a custom OCIO config to get Blender's own.
    options = [i.identifier for i in scene.view_settings.bl_rna.properties["view_transform"].enum_items]
    for vt in ("Khronos PBR Neutral", "Standard", "Un-tone-mapped"):
        if vt in options:
            scene.view_settings.view_transform = vt
            break
    scene.view_settings.exposure = 0.25

    # Blender's own studio environment for natural reflections, rotated so its softboxes sit front-left.
    world = bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    nt = world.node_tree
    bg = nt.nodes["Background"]
    env = nt.nodes.new("ShaderNodeTexEnvironment")
    env.image = bpy.data.images.load(os.path.join(bpy.utils.system_resource("DATAFILES"), "studiolights", "world", "studio.exr"))
    tc = nt.nodes.new("ShaderNodeTexCoord")
    mp = nt.nodes.new("ShaderNodeMapping")
    mp.inputs["Rotation"].default_value = (0, 0, math.radians(35))
    nt.links.new(tc.outputs["Generated"], mp.inputs["Vector"])
    nt.links.new(mp.outputs["Vector"], env.inputs["Vector"])
    mix = nt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    mix.inputs["Factor"].default_value = 0.55
    mix.inputs["B"].default_value = (0.92, 0.93, 0.95, 1)
    nt.links.new(env.outputs["Color"], mix.inputs["A"])
    nt.links.new(mix.outputs["Result"], bg.inputs["Color"])
    bg.inputs["Strength"].default_value = 0.75

    def strip(name, loc, size, power):
        """An emissive panel that lights the subject and draws long, crisp highlights, but isn't seen by the camera."""
        me = bpy.data.meshes.new(name)
        bm = bmesh.new()
        bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=0.5)
        bm.to_mesh(me)
        bm.free()
        o = link(bpy.data.objects.new(name, me))
        o.location = loc
        o.scale = (size[0], size[1], 1)
        o.rotation_euler = (Vector((0, 0, 1.5)) - Vector(loc)).to_track_quat("Z", "Y").to_euler()
        m = bpy.data.materials.new(name + "Mat")
        m.use_nodes = True
        n = m.node_tree.nodes
        n.remove(n["Principled BSDF"])
        em = n.new("ShaderNodeEmission")
        em.inputs["Strength"].default_value = power
        m.node_tree.links.new(em.outputs["Emission"], n["Material Output"].inputs["Surface"])
        o.data.materials.append(m)
        o.visible_camera = False
        o.visible_shadow = False
        return o

    strip("StripLeft", (-14, -6, 4), (2.2, 16), 9)
    strip("StripRight", (14, -6, 4), (2.2, 16), 7)
    strip("Overhead", (0, -3, 20), (16, 6), 5)
    strip("Front", (0, -20, 1), (12, 3), 2.5)

    key = bpy.data.lights.new("Key", "AREA")
    key.energy = 2600
    key.size = 9
    k = link(bpy.data.objects.new("Key", key))
    k.location = (-6, -8, 18)
    k.rotation_euler = (Vector((0, 0, 1.5)) - k.location).to_track_quat("-Z", "Y").to_euler()


def shadow_catcher(z=0.0):
    """Floor that only keeps the soft contact shadow (transparent everywhere else)."""
    me = bpy.data.meshes.new("Floor")
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=30)
    bm.to_mesh(me)
    bm.free()
    floor = link(bpy.data.objects.new("Floor", me))
    floor.location.z = z
    floor.is_shadow_catcher = True
    return floor


def camera(scene, target, distance, elevation, azimuth=0.0, lens=110, ortho=None):
    cd = bpy.data.cameras.new("Cam")
    cd.lens = lens
    cd.clip_end = 1000
    if ortho:
        cd.type = "ORTHO"
        cd.ortho_scale = ortho
    cam = link(bpy.data.objects.new("Cam", cd))
    el, az = math.radians(elevation), math.radians(azimuth)
    offset = Vector((math.sin(az) * math.cos(el), -math.cos(az) * math.cos(el), math.sin(el))) * distance
    cam.location = Vector(target) + offset
    cam.rotation_euler = (Vector(target) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam
    return cam


def frame(scene, objs, margin=1.08):
    """Fits an orthographic camera to the objects' projected bounds."""
    cam = scene.camera
    inv = cam.matrix_world.inverted()
    pts = []
    for o in objs:
        if o.type != "MESH" or o.name.startswith("Floor"):
            continue
        for v in o.data.vertices:
            pts.append(inv @ (o.matrix_world @ v.co))
    xs, ys = [p.x for p in pts], [p.y for p in pts]
    cx, cy = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2
    wv, hv = max(xs) - min(xs), max(ys) - min(ys)
    cam.location = cam.matrix_world @ Vector((cx, cy, 0))
    aspect = scene.render.resolution_x / scene.render.resolution_y
    # Blender's ortho_scale spans the longer side of the image
    cam.data.ortho_scale = (max(wv, hv * aspect) if aspect >= 1 else max(wv / aspect, hv)) * margin


def render(scene, path, contact_shadow=False, shadow_strength=0.28):
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    if contact_shadow:
        add_contact_shadow(path, shadow_strength)
    print("wrote", path)


def add_contact_shadow(path, strength=0.28):
    """Soft elliptical shadow just under the object's base, composited behind it (keeps the PNG transparent)."""
    img = bpy.data.images.load(path)
    w, h = img.size
    px = list(img.pixels)
    alpha = [px[i * 4 + 3] for i in range(w * h)]          # Blender images are stored bottom row first
    rows = [y for y in range(h) if any(alpha[y * w + x] > 0.5 for x in range(0, w, 2))]
    cols = [x for x in range(w) if any(alpha[y * w + x] > 0.5 for y in range(rows[0], rows[0] + max(4, h // 6)))]
    base_y, x0, x1 = rows[0], cols[0], cols[-1]
    cx, rx, ry = (x0 + x1) / 2, (x1 - x0) / 2 * 0.98, max(3, h * 0.022)
    out = px[:]
    for y in range(max(0, int(base_y - ry * 2.5)), min(h, int(base_y + ry * 2.5))):
        for x in range(max(0, int(cx - rx * 1.2)), min(w, int(cx + rx * 1.2))):
            d = ((x - cx) / rx) ** 2 + ((y - base_y) / ry) ** 2
            sa = strength * math.exp(-d * 1.6)
            if sa < 0.004:
                continue
            i = (y * w + x) * 4
            a = out[i + 3]
            # shadow sits behind: new = obj over shadow
            na = a + sa * (1 - a)
            for c in range(3):
                out[i + c] = (out[i + c] * a + 0.0 * sa * (1 - a)) / na if na > 0 else 0
            out[i + 3] = na
    img.pixels = out
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()


# ---------------------------------------------------------------------------------------------
# Shots


def arc_points(radius, cz, half_width, z_end, steps=64):
    """Points of an arch in the XZ plane through (±half_width, z_end) with its centre at height cz."""
    a0 = math.asin((z_end - cz) / radius)
    return [(radius * math.cos(a), cz + radius * math.sin(a))
            for a in (a0 + (math.pi - 2 * a0) * i / steps for i in range(steps + 1))]


def tube(name, pts, radius, mat):
    cu = bpy.data.curves.new(name, "CURVE")
    cu.dimensions = "3D"
    cu.bevel_depth = radius
    cu.bevel_resolution = 6
    sp = cu.splines.new("POLY")
    sp.points.add(len(pts) - 1)
    for pnt, co in zip(sp.points, pts):
        pnt.co = (*co, 1)
    obj = link(bpy.data.objects.new(name, cu))
    obj = mesh_from(obj, name)
    obj.data.materials.append(mat)
    smooth(obj)
    return obj


def build_max(mats):
    """AirPods Max: slim rounded-rectangle ear cups with their cushions, telescoping steel arms, and a headband
    made of two steel rails with the mesh canopy slung between them."""
    parts = []
    cup_x, cup_h, cup_t = 7.3, 7.0, 2.0
    for sx in (-1, 1):
        cup = rounded_box(f"Cup{sx}", 5.6, cup_t, cup_h, 2.3, 0.75)
        cup.location = (sx * cup_x, 0, 0)          # mesh is centred on its origin
        cup.rotation_euler = (0, 0, math.radians(90))
        cup.data.materials.append(mats["plastic"])
        clean_normals(cup)
        # the cushion sits flush against the inner face, a little smaller than the cup
        cushion_t = 1.6
        cushion = rounded_box(f"Cushion{sx}", 5.0, cushion_t, cup_h - 0.6, 2.05, 0.7)
        cushion.location = (sx * (cup_x - cup_t / 2 - cushion_t / 2 + 0.05), 0, 0)
        cushion.rotation_euler = (0, 0, math.radians(90))
        cushion.data.materials.append(mats["plastic_matte"])
        clean_normals(cushion)
        parts += [cup, cushion,
                  tube(f"Arm{sx}", [(sx * cup_x, 0, cup_h / 2 - 0.3), (sx * cup_x, 0, cup_h / 2 + 2.0)], 0.18, mats["chrome"])]
    # Digital Crown and noise-control button on top of the right cup
    parts.append(tube("Crown", [(cup_x + 0.35, -1.3, cup_h / 2 - 0.2), (cup_x + 0.35, -1.3, cup_h / 2 + 0.3)], 0.38, mats["chrome"]))
    parts.append(tube("Button", [(cup_x + 0.35, 1.1, cup_h / 2 - 0.2), (cup_x + 0.35, 1.1, cup_h / 2 + 0.1)], 0.26, mats["chrome"]))

    top_z = cup_h / 2 + 2.0
    apex = 15.2 - cup_h / 2
    cz = (cup_x ** 2 + top_z ** 2 - apex ** 2) / (2 * (top_z - apex))
    radius = apex - cz
    arch = arc_points(radius, cz, cup_x, top_z, steps=96)
    for y in (-1.9, 1.9):
        parts.append(tube(f"Rail{y}", [(x, y, z) for x, z in arch], 0.15, mats["chrome"]))
    for sx in (-1, 1):
        parts.append(tube(f"Yoke{sx}", [(sx * cup_x, -1.9, top_z), (sx * cup_x, 1.9, top_z)], 0.17, mats["chrome"]))

    # canopy: follows the rails, sagging a little toward the middle, ends tucked into the yokes
    me = bpy.data.meshes.new("Canopy")
    bm = bmesh.new()
    n = len(arch)
    rows = []
    for y in (-1.75, 1.75):
        row = []
        for i, (x, z) in enumerate(arch):
            t = i / (n - 1)
            sag = 0.55 * math.sin(math.pi * t)            # deepest at the top of the arch
            r = math.hypot(x, z - cz)
            k = (r - sag) / r
            row.append(bm.verts.new((x * k, y, cz + (z - cz) * k)))
        rows.append(row)
    for i in range(n - 1):
        bm.faces.new((rows[0][i], rows[0][i + 1], rows[1][i + 1], rows[1][i]))
    bm.to_mesh(me)
    bm.free()
    canopy = link(bpy.data.objects.new("Canopy", me))
    add_mod(canopy, "SOLIDIFY", thickness=0.1)
    apply_all(canopy)
    canopy.data.materials.append(mats["plastic_matte"])
    smooth(canopy)
    parts.append(canopy)
    return parts


def shot_max(scene, mats, azimuth, elevation, margin):
    parts = build_max(mats)
    bpy.context.view_layer.update()
    camera(scene, (0, 0, 4), 80, elevation, azimuth=azimuth, ortho=24)
    bpy.context.view_layer.update()
    frame(scene, parts, margin)


def shot_buds(p, mats, scene, tray=False):
    roots = []
    allparts = []
    pose = dict(yaw=26, tilt=7, gap=0.74) | p.get("pose", {})
    gapx = pose["gap"]
    for i, (x, mirror) in enumerate(((-gapx, True), (gapx, False))):
        root, parts = build_bud(f"Bud{i}", p, mats, mirror=mirror)
        # ear side out, each bud turned toward the camera, stems leaning in slightly
        yaw = -pose["yaw"] if mirror else pose["yaw"]
        tilt = pose["tilt"] if mirror else -pose["tilt"]
        root.matrix_world = (Matrix.Translation((x, 0, 0)) @ Matrix.Rotation(math.radians(yaw), 4, "Z")
                             @ Matrix.Rotation(math.radians(tilt), 4, "Y"))
        roots.append(root)
        allparts += parts
    bpy.context.view_layer.update()
    camera(scene, (0, 0, -0.6), 40, 24 if not tray else 14, ortho=6)
    bpy.context.view_layer.update()
    frame(scene, allparts, 1.06 if tray else 1.12)
    return allparts


def shot_icon(p, mats, scene):
    """Hero pair for the app icon (tools/IconGen): close together, leaning in, seen a little from above."""
    q = dict(p)
    q["pose"] = dict(yaw=34, tilt=12, gap=0.60)
    parts = shot_buds(q, mats, scene)
    frame(scene, parts, ICON_MARGIN)


def shot_case_out(p, mats, scene):
    """Open case: left bud in its pocket, right bud lifted up and out, like Apple's product shots."""
    w, h = p["case_w"], p["case_h"]
    split = h * p.get("split", 0.71)
    cb = dict(x=1.4, z=0.55, yaw=22, tilt=10, scale=1.2) | p.get("case_bud", {})
    buds, allparts, roots = [], [], []
    for i, (x, mirror) in enumerate(((-cb["x"], False), (cb["x"], True))):
        root, parts = build_bud(f"OutBud{i}", p, mats, mirror=mirror)
        k = cb["scale"]
        root.matrix_world = (Matrix.Translation((x, -0.05, split + cb["z"]))
                             @ Matrix.Rotation(math.radians(-cb["yaw"] if mirror else cb["yaw"]), 4, "Z")
                             @ Matrix.Rotation(math.radians(cb["tilt"] if mirror else -cb["tilt"]), 4, "Y")
                             @ Matrix.Diagonal((k, k, k, 1)))
        bpy.context.view_layer.update()
        buds.append(dict(body=parts[0]))
        allparts += parts
        roots.append(root)
    allparts += build_case(p, mats, open_angle=102, buds=buds)
    # lift the right bud up out of its pocket, turned a little toward the camera
    r = roots[1]
    r.matrix_world = Matrix.Translation((0.05, -0.75, 1.35)) @ r.matrix_world @ Matrix.Rotation(math.radians(-14), 4, "Z")
    bpy.context.view_layer.update()
    camera(scene, (0, 0, h / 2 + 0.6), 40, 22, ortho=9)
    bpy.context.view_layer.update()
    frame(scene, allparts, ICON_MARGIN)
    return allparts


ICON_MARGIN = 1.04


def glassify(scene, top=(0.42, 0.78, 1.0), bottom=(0.05, 0.30, 0.92)):
    """Liquid Glass look: frosted glass AirPods in front of a bright gradient backdrop that fills the frame."""
    glass = bpy.data.materials.new("Glass")
    glass.use_nodes = True
    b = glass.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (0.97, 0.98, 1.0, 1)
    b.inputs["Transmission Weight"].default_value = 0.75     # frosted, milky glass rather than clear
    b.inputs["Roughness"].default_value = 0.32
    b.inputs["Subsurface Weight"].default_value = 0.25
    b.inputs["IOR"].default_value = 1.45
    b.inputs["Coat Weight"].default_value = 1.0
    b.inputs["Coat Roughness"].default_value = 0.02
    frost = bpy.data.materials.new("Frost")
    frost.use_nodes = True
    f = frost.node_tree.nodes["Principled BSDF"]
    f.inputs["Base Color"].default_value = (0.92, 0.95, 1.0, 1)
    f.inputs["Transmission Weight"].default_value = 0.85
    f.inputs["Roughness"].default_value = 0.45
    for o in scene.objects:
        if o.type != "MESH" or o.name.startswith(("Strip", "Overhead", "Front", "Floor")):
            continue
        names = [m.name for m in o.data.materials]
        for i, n in enumerate(names):
            if n.startswith(("Plastic", "Silicone")):
                o.data.materials[i] = glass if n.startswith("Plastic") else frost
    # backdrop: a big plane behind everything, facing the camera, with a vertical gradient
    cam = scene.camera
    fwd = cam.matrix_world.to_quaternion() @ Vector((0, 0, -1))
    me = bpy.data.meshes.new("Backdrop")
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=1.0)
    bm.to_mesh(me)
    bm.free()
    bd = link(bpy.data.objects.new("Backdrop", me))
    bd.matrix_world = Matrix.Translation(cam.location + fwd * 60) @ cam.matrix_world.to_quaternion().to_matrix().to_4x4() @ Matrix.Diagonal((cam.data.ortho_scale, cam.data.ortho_scale, 1, 1))
    m = bpy.data.materials.new("BackdropMat")
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.remove(nt.nodes["Principled BSDF"])
    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    ramp = nt.nodes.new("ShaderNodeValToRGB")
    ramp.color_ramp.elements[0].color = (*bottom, 1)
    ramp.color_ramp.elements[1].color = (*top, 1)
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Strength"].default_value = 1.0
    nt.links.new(tc.outputs["UV"], sep.inputs["Vector"])
    nt.links.new(sep.outputs["Y"], ramp.inputs["Fac"])
    nt.links.new(ramp.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs["Emission"], nt.nodes["Material Output"].inputs["Surface"])
    bd.data.materials.append(m)
    scene.render.film_transparent = False
    scene.view_settings.view_transform = "Standard"     # keep the backdrop colours saturated
    scene.view_settings.exposure = 0.0
    scene.cycles.transmission_bounces = 16
    scene.cycles.max_bounces = 24


def shot_closed(p, mats, scene):
    parts = build_case(p, mats)
    bpy.context.view_layer.update()
    camera(scene, (0, 0, p["case_h"] / 2), 40, 6, azimuth=0, ortho=8)
    bpy.context.view_layer.update()
    frame(scene, parts, 1.25)


def shot_open(p, mats, scene):
    w, h = p["case_w"], p["case_h"]
    split = h * p.get("split", 0.71)
    cb = dict(x=1.4, z=0.55, yaw=22, tilt=10, scale=1.2) | p.get("case_bud", {})
    buds = []
    allparts = []
    for i, (x, mirror) in enumerate(((-cb["x"], False), (cb["x"], True))):
        if p.get("buds_2d"):
            break                      # drawn in 2D and placed on top afterwards
        root, parts = build_bud(f"CaseBud{i}", p, mats, mirror=mirror)
        # stems down into the case, heads tilted so the ear side points inward and forward
        k = cb["scale"]
        root.matrix_world = (Matrix.Translation((x, -0.05, split + cb["z"]))
                             @ Matrix.Rotation(math.radians(-cb["yaw"] if mirror else cb["yaw"]), 4, "Z")
                             @ Matrix.Rotation(math.radians(cb["tilt"] if mirror else -cb["tilt"]), 4, "Y")
                             @ Matrix.Diagonal((k, k, k, 1)))
        bpy.context.view_layer.update()
        buds.append(dict(body=parts[0]))
        allparts += parts
    allparts += build_case(p, mats, open_angle=102, buds=buds)
    bpy.context.view_layer.update()
    camera(scene, (0, 0, h / 2), 40, 24, ortho=8)
    bpy.context.view_layer.update()
    frame(scene, allparts, 1.1)
    if p.get("buds_2d"):
        # where the case's sides and front top edge land in the image, for placing the drawn buds
        from bpy_extras.object_utils import world_to_camera_view
        bpy.context.view_layer.update()
        rx, ry = scene.render.resolution_x, scene.render.resolution_y
        def px(co):
            v = world_to_camera_view(scene, scene.camera, Vector(co))
            return v.x * rx, (1 - v.y) * ry
        d = p["case_d"]
        scene["case_anchor"] = dict(left=px((-w / 2, 0, h * 0.45))[0], right=px((w / 2, 0, h * 0.45))[0],
                                    top=px((0, -d / 2, split))[1])


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="Assets/Devices")
    ap.add_argument("--models", default=",".join(MODELS))
    ap.add_argument("--shots", default="buds,case,closed,tray")
    ap.add_argument("--samples", type=int, default=256)
    ap.add_argument("--style", default="photo", help="photo, " + ", ".join(STYLES))
    ap.add_argument("--glass", action="store_true", help="frosted-glass AirPods on a gradient backdrop (with --style photo)")
    ap.add_argument("--icon-margin", type=float, default=1.04, help="room around the subject in icon shots")
    args = ap.parse_args(argv)
    global ICON_MARGIN
    ICON_MARGIN = args.icon_margin
    st = STYLES.get(args.style)

    def setup(scene, res):
        if st:
            setup_style(scene, res, st)
        else:
            setup_render(scene, res, args.samples)

    for model in args.models.split(","):
        p = MODELS[model]
        os.makedirs(os.path.join(args.out, model), exist_ok=True)
        for shot in args.shots.split(","):
            scene = reset_scene()
            mats = style_materials(st) if st else materials()
            shadow = False
            if p.get("kind") == "max":
                # front view for "connected" and the tray; three-quarter views for the other two
                res = {"tray": (230, 256), "buds": (720, 800)}.get(shot, (760, 800))
                setup(scene, res)
                view = {"buds": (0, 4), "tray": (0, 4), "case": (32, 12), "closed": (-32, 12)}[shot]
                shot_max(scene, mats, view[0], view[1], 1.08)
                name = {"buds": "buds.png", "tray": "tray.png", "case": "case.png", "closed": "case-closed.png"}[shot]
            elif shot == "icon":
                setup(scene, (1024, 1024))
                shot_icon(p, mats, scene)
                name = "icon-buds.png"
            elif shot == "icon-case":
                setup(scene, (1024, 1024))
                shot_case_out(p, mats, scene)
                name = "icon-case.png"
            elif shot == "buds":
                setup(scene, (800, 660))
                shot_buds(p, mats, scene)
                name = "buds.png"
            elif shot == "tray":
                setup(scene, (256, 230))
                shot_buds(p, mats, scene, tray=True)
                name = "tray.png"
            elif shot == "closed":
                setup(scene, (800, 800))
                shot_closed(p, mats, scene)
                name = "case-closed.png"
                shadow = True
            else:
                setup(scene, (900, 900))
                shot_open(p, mats, scene)
                name = "case.png"
                shadow = True
            if st:
                shadow = shadow and st["shadow"] > 0
            if args.glass:
                glassify(scene)
            if p.get("buds_2d") and shot in ("buds", "tray"):
                continue                       # drawn by tools/ClassicArt
            out = os.path.abspath(os.path.join(args.out, model, name))
            if "case_anchor" in scene:
                out = out.replace("case.png", "case-nobuds.png")
                import json
                with open(out.replace(".png", ".json"), "w") as f:
                    json.dump(dict(scene["case_anchor"]), f)
            render(scene, out, contact_shadow=shadow, shadow_strength=st["shadow"] if st else 0.28)


main()
