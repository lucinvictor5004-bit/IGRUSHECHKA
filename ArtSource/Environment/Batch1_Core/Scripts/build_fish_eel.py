import bpy
import bmesh
import math
import os
import sys
from mathutils import Vector, Matrix

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import zao_common as zc


def eel_spine(t):
    """Parametric 3D S-curve spine for t in [0, 1] (0=tail plug base, 1=head tip). Length ~1.4m."""
    y = -0.52 + t * 1.18
    x = math.sin(t * 2.2 * math.pi + 0.4) * 0.16 * (0.35 + 0.65 * math.sin(t * math.pi))
    z = math.sin(t * 1.4 * math.pi) * 0.065 + (0.04 if t > 0.8 else 0.0)
    return Vector((x, y, z))


def eel_tangent(t):
    dt = 0.005
    p0 = eel_spine(max(0.0, t - dt))
    p1 = eel_spine(min(1.0, t + dt))
    return (p1 - p0).normalized()


def eel_radius(t):
    """Thick cable body tapering gracefully to tail plug and slightly widening at head."""
    if t < 0.12:
        return 0.052 + 0.015 * (t / 0.12)
    elif t < 0.82:
        return 0.067 + 0.020 * math.sin(((t - 0.12) / 0.70) * math.pi)
    elif t < 0.94:
        return 0.078
    else:
        return 0.078 * (1.0 - 0.65 * ((t - 0.94) / 0.06))


def build_eel_body_and_tape(mat_copper, mat_rubber, mat_tape):
    objs = []
    segs = 14
    steps = 24
    bm = bmesh.new()
    rings = []

    for s in range(steps + 1):
        t = s / steps
        center = eel_spine(t)
        tang = eel_tangent(t)
        up = Vector((0, 0, 1))
        right = tang.cross(up).normalized()
        up_ortho = right.cross(tang).normalized()
        rad = eel_radius(t)
        # Slightly vertically oval at head, round cable elsewhere
        rx = rad * (1.12 if t > 0.82 else 1.0)
        rz = rad * (0.88 if t > 0.85 else 1.05)

        ring = []
        for i in range(segs):
            ang = 2.0 * math.pi * i / segs
            p = center + right * (math.cos(ang) * rx) + up_ortho * (math.sin(ang) * rz)
            ring.append(bm.verts.new(p))
        rings.append((t, ring))

    for s in range(len(rings) - 1):
        t0, r0 = rings[s]
        t1, r1 = rings[s + 1]
        tm = 0.5 * (t0 + t1)
        # Alternate dark copper & worn black rubber insulation segments
        mat_idx = 1 if (0.16 < tm < 0.28 or 0.44 < tm < 0.56) else 0
        for j in range(segs):
            jn = (j + 1) % segs
            f = bm.faces.new((r0[j], r1[j], r1[jn], r0[jn]))
            f.material_index = mat_idx

    # Cap head & tail
    c_tail = bm.verts.new(eel_spine(0.0) - eel_tangent(0.0) * 0.02)
    for j in range(segs):
        bm.faces.new((rings[0][1][j], rings[0][1][(j + 1) % segs], c_tail))

    c_head = bm.verts.new(eel_spine(1.0) + eel_tangent(1.0) * 0.03)
    for j in range(segs):
        bm.faces.new((rings[-1][1][(j + 1) % segs], rings[-1][1][j], c_head))

    mesh = bpy.data.meshes.new("Eel_Body")
    bm.to_mesh(mesh)
    bm.free()
    body = bpy.data.objects.new("Eel_Body", mesh)
    bpy.context.collection.objects.link(body)
    body.data.materials.append(mat_copper)  # 0
    body.data.materials.append(mat_rubber)  # 1
    zc.set_smooth(body)
    objs.append(body)

    # 5 Bright Blue Electrical Tape Wraps (#1A66E6) along the body
    for t_wrap in (0.15, 0.30, 0.48, 0.64, 0.77):
        pos = eel_spine(t_wrap)
        tang = eel_tangent(t_wrap)
        rad = eel_radius(t_wrap)
        bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=rad * 1.14, depth=0.075, location=pos)
        wrap = bpy.context.active_object
        wrap.rotation_euler = tang.to_track_quat('Z', 'Y').to_euler()
        wrap.data.materials.append(mat_tape)
        zc.add_bevel(wrap, width=0.008, segments=1)
        zc.set_smooth(wrap)
        objs.append(wrap)

    return objs


def build_head_gills_sparks(mat_glow, mat_pupil, mat_copper, mat_white):
    objs = []
    # Glowing eyes near head (t=0.91)
    h_pos = eel_spine(0.91)
    tang = eel_tangent(0.91)
    right = tang.cross(Vector((0, 0, 1))).normalized()
    up = right.cross(tang).normalized()

    for side in (-1, 1):
        epos = h_pos + right * (side * 0.068) + up * 0.036
        bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.028, location=epos)
        eye = bpy.context.active_object
        eye.data.materials.append(mat_glow)
        zc.set_smooth(eye)
        objs.append(eye)

        bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=0.013, location=epos + right * (side * 0.018) + tang * 0.012)
        pup = bpy.context.active_object
        pup.data.materials.append(mat_pupil)
        objs.append(pup)

    # Lower jaw slightly open with tiny sharp teeth
    j_pos = eel_spine(0.95) - up * 0.038 + tang * 0.01
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=j_pos)
    jaw = bpy.context.active_object
    jaw.scale = (0.095, 0.11, 0.025)
    jaw.rotation_euler = tang.to_track_quat('Y', 'Z').to_euler()
    jaw.data.materials.append(mat_copper)
    zc.add_bevel(jaw, width=0.008, segments=1)
    objs.append(jaw)

    # Neon-blue glowing gill fins behind head (t = 0.80, 0.83, 0.86)
    for g_idx, tg in enumerate((0.80, 0.835, 0.87)):
        g_pos = eel_spine(tg)
        gt = eel_tangent(tg)
        gr = gt.cross(Vector((0, 0, 1))).normalized()
        gu = gr.cross(gt).normalized()
        for side in (-1, 1):
            loc = g_pos + gr * (side * 0.082) + gu * 0.005
            bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc)
            gill = bpy.context.active_object
            gill.scale = (0.032, 0.018, 0.095 - g_idx * 0.012)
            rot = gt.to_track_quat('Y', 'Z').to_euler()
            rot.z += side * math.radians(-26)
            gill.rotation_euler = rot
            gill.data.materials.append(mat_glow)
            zc.add_bevel(gill, width=0.005, segments=1)
            objs.append(gill)

    # Dorsal electric fin crest along spine
    bm_f = bmesh.new()
    top_verts = []
    bot_verts = []
    for k in range(14):
        tk = 0.14 + (k / 13.0) * 0.68
        p = eel_spine(tk)
        r = eel_radius(tk)
        h = 0.065 + 0.035 * math.sin((k / 13.0) * math.pi)
        bot_verts.append(bm_f.verts.new(p + Vector((0, 0, r * 0.7))))
        top_verts.append(bm_f.verts.new(p + Vector((0, 0, r * 0.7 + h))))
    for k in range(13):
        bm_f.faces.new((bot_verts[k], bot_verts[k + 1], top_verts[k + 1], top_verts[k]))
    m_f = bpy.data.meshes.new("Dorsal_Crest")
    bm_f.to_mesh(m_f)
    bm_f.free()
    crest = bpy.data.objects.new("Dorsal_Crest", m_f)
    bpy.context.collection.objects.link(crest)
    crest.data.materials.append(mat_glow)
    sol = crest.modifiers.new("Sol", 'SOLIDIFY')
    sol.thickness = 0.014
    sol.offset = 0.0
    objs.append(crest)

    # Stylized 3D zigzag electric sparks around gills and tail!
    def make_spark(name, pts, rad):
        c = bpy.data.curves.new(name, 'CURVE')
        c.dimensions = '3D'
        c.bevel_depth = rad
        c.bevel_resolution = 1
        sp = c.splines.new('POLY')
        sp.points.add(len(pts) - 1)
        for i, p in enumerate(pts):
            sp.points[i].co = (p.x, p.y, p.z, 1.0)
        ob = bpy.data.objects.new(name, c)
        bpy.context.collection.objects.link(ob)
        bpy.ops.object.select_all(action='DESELECT')
        ob.select_set(True)
        bpy.context.view_layer.objects.active = ob
        bpy.ops.object.convert(target='MESH')
        ob.data.materials.append(mat_glow)
        return ob

    gp = eel_spine(0.84)
    objs.append(make_spark("Spark_L", [
        gp + Vector((-0.09, 0.02, 0.02)),
        gp + Vector((-0.17, 0.05, 0.09)),
        gp + Vector((-0.14, -0.02, 0.14)),
        gp + Vector((-0.22, 0.01, 0.20)),
    ], 0.008))
    objs.append(make_spark("Spark_R", [
        gp + Vector((0.09, 0.00, 0.01)),
        gp + Vector((0.18, -0.04, 0.08)),
        gp + Vector((0.15, 0.03, 0.13)),
        gp + Vector((0.23, -0.01, 0.18)),
    ], 0.008))

    return objs


def build_power_plug_380v(mat_bakelite, mat_brass, mat_glow):
    """Soviet heavy-duty 3-pin 380V power plug at the tail tip (t=0)."""
    objs = []
    p0 = eel_spine(0.0)
    tang = eel_tangent(0.0)
    quat = (-tang).to_track_quat('Z', 'Y')  # points backward along tail
    rot_e = quat.to_euler()
    rot_m = quat.to_matrix().to_4x4()

    def local_pt(lx, ly, lz):
        return p0 + (rot_m @ Vector((lx, ly, lz)))

    # Rubber strain-relief boot
    bpy.ops.mesh.primitive_cone_add(vertices=12, radius1=0.058, radius2=0.075, depth=0.09, location=local_pt(0, 0, 0.04))
    boot = bpy.context.active_object
    boot.rotation_euler = rot_e
    boot.data.materials.append(mat_bakelite)
    zc.set_smooth(boot)
    objs.append(boot)

    # Heavy hexagonal/octagonal Bakelite plug body
    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.095, depth=0.13, location=local_pt(0, 0, 0.13))
    plug = bpy.context.active_object
    plug.rotation_euler = rot_e
    plug.data.materials.append(mat_bakelite)
    zc.add_bevel(plug, width=0.012, segments=1)
    objs.append(plug)

    # Flange ring
    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.112, depth=0.025, location=local_pt(0, 0, 0.195))
    flange = bpy.context.active_object
    flange.rotation_euler = rot_e
    flange.data.materials.append(mat_bakelite)
    zc.add_bevel(flange, width=0.006, segments=1)
    objs.append(flange)

    # 3 Thick Soviet 380V Brass Prongs (arranged in triangle!)
    pin_coords = [(0.0, 0.048), (-0.044, -0.032), (0.044, -0.032)]
    pin_tips = []
    for px, py in pin_coords:
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.016, depth=0.125, location=local_pt(px, py, 0.265))
        pin = bpy.context.active_object
        pin.rotation_euler = rot_e
        pin.data.materials.append(mat_brass)
        zc.add_bevel(pin, width=0.004, segments=1)
        zc.set_smooth(pin)
        objs.append(pin)
        pin_tips.append(local_pt(px, py, 0.31))

    # Electric arc jumping between two prongs!
    c = bpy.data.curves.new("PlugArc", 'CURVE')
    c.dimensions = '3D'
    c.bevel_depth = 0.007
    c.bevel_resolution = 1
    sp = c.splines.new('POLY')
    arc_pts = [
        pin_tips[0],
        (pin_tips[0] + pin_tips[1]) * 0.5 + local_pt(0, 0, 0.03) - p0,
        pin_tips[1],
        (pin_tips[1] + pin_tips[2]) * 0.5 + local_pt(0, 0, 0.025) - p0,
        pin_tips[2],
    ]
    sp.points.add(len(arc_pts) - 1)
    for i, ap in enumerate(arc_pts):
        sp.points[i].co = (ap.x, ap.y, ap.z, 1.0)
    arc = bpy.data.objects.new("PlugArc", c)
    bpy.context.collection.objects.link(arc)
    bpy.ops.object.select_all(action='DESELECT')
    arc.select_set(True)
    bpy.context.view_layer.objects.active = arc
    bpy.ops.object.convert(target='MESH')
    arc.data.materials.append(mat_glow)
    objs.append(arc)

    return objs


def main():
    zc.clear_scene()

    mat_copper = zc.make_handpainted_mat("M_Eel_Copper", "#7D4226", "#3D1E10", roughness=0.32, metallic=0.72)
    mat_rubber = zc.make_handpainted_mat("M_Eel_Rubber", "#2A2F38", "#15181E", roughness=0.58, metallic=0.10)
    mat_tape = zc.make_handpainted_mat("M_Eel_BlueTape", "#1A66E6", "#0D3A8C", roughness=0.28)
    mat_bakelite = zc.make_handpainted_mat("M_Plug_Bakelite", "#22252C", "#111317", roughness=0.38, metallic=0.05)
    mat_brass = zc.make_handpainted_mat("M_Plug_Brass", "#E0B246", "#8A6218", roughness=0.24, metallic=0.88)
    mat_glow = zc.make_handpainted_mat("M_Electric_Cyan", "#66FFF2", "#39F0D8", roughness=0.15, emission_hex="#39F0D8", emission_strength=4.2)
    mat_pupil = zc.make_handpainted_mat("M_Pupil", "#101218", "#050608", roughness=0.1)
    mat_white = zc.make_handpainted_mat("M_Teeth", "#EFECE6", "#B8B4AC", roughness=0.3)

    objs = []
    objs += build_eel_body_and_tape(mat_copper, mat_rubber, mat_tape)
    objs += build_head_gills_sparks(mat_glow, mat_pupil, mat_copper, mat_white)
    objs += build_power_plug_380v(mat_bakelite, mat_brass, mat_glow)

    main_obj, tris = zc.finalize_and_export("Fish_EelWire", objs, tri_budget=3000)
    zc.render_studio_preview(main_obj, os.path.join(zc.RENDER_DIR, "04_Fish_EelWire.png"), cam_dir=(1.80, 0.35, 0.78), zoom=1.18)
    print(f"RESULT_TRIS:Fish_EelWire:{tris}")


if __name__ == "__main__":
    main()
