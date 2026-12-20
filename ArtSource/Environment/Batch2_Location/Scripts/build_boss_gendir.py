import bpy
import bmesh
import math
import os
import sys
from mathutils import Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import zao_b2 as zc


def build_boss_body(mat_skin, mat_belly):
    # ~4.5m monstrous catfish body along +Y (from -2.3 to +2.1)
    stations = [
        ( 2.00, 0.52, 0.28, -0.05),  # giant snout
        ( 1.65, 0.85, 0.44,  0.00),  # wide jaw
        ( 1.15, 0.98, 0.58,  0.04),  # massive skull
        ( 0.45, 1.08, 0.76,  0.06),  # huge humpback (safe fuses here)
        (-0.30, 0.96, 0.72,  0.04),  # mid torso
        (-1.05, 0.65, 0.52,  0.02),  # tapering
        (-1.68, 0.36, 0.34,  0.02),  # tail stalk
        (-2.15, 0.18, 0.22,  0.03),  # peduncle
    ]
    segs = 16
    bm = bmesh.new()
    rings = []
    for y, rx, rz, z_off in stations:
        ring = []
        for i in range(segs):
            ang = 2.0 * math.pi * i / segs
            ring.append(bm.verts.new((math.cos(ang) * rx, y, math.sin(ang) * rz + z_off)))
        rings.append(ring)

    for r_i in range(len(rings) - 1):
        r0, r1 = rings[r_i], rings[r_i + 1]
        for j in range(segs):
            jn = (j + 1) % segs
            f = bm.faces.new((r0[j], r1[j], r1[jn], r0[jn]))
            ang = 2.0 * math.pi * ((j + 0.5) / segs)
            f.material_index = 1 if math.sin(ang) < -0.35 else 0

    vf = bm.verts.new((0.0, 2.15, -0.06))
    for j in range(segs):
        bm.faces.new((rings[0][(j + 1) % segs], rings[0][j], vf))
    vb = bm.verts.new((0.0, -2.22, 0.03))
    for j in range(segs):
        bm.faces.new((rings[-1][j], rings[-1][(j + 1) % segs], vb))

    m = bpy.data.meshes.new("Gendir_Body")
    bm.to_mesh(m)
    bm.free()
    obj = bpy.data.objects.new("Gendir_Body", m)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat_skin)
    obj.data.materials.append(mat_belly)
    zc.set_smooth(obj)
    return obj


def main():
    zc.clear_scene()

    mat_skin = zc.make_mat("M_Boss_Skin", "#314238", "#151D19", roughness=0.38, z_min=-0.8, z_max=0.9)
    mat_belly = zc.make_mat("M_Boss_Belly", "#7D7A60", "#3D3C2E", roughness=0.45)
    mat_safe = zc.make_mat("M_Boss_Safe", "#364A42", "#1B2622", roughness=0.52, metallic=0.65)
    mat_rust = zc.make_mat("M_Boss_Rust", "#8C462B", "#4A2214", roughness=0.76, metallic=0.40)
    mat_brass = zc.make_mat("M_Boss_Brass", "#E8BC4A", "#8A6216", roughness=0.25, metallic=0.88)
    mat_pc = zc.make_mat("M_Boss_1C_Case", "#C7BD9E", "#7D755C", roughness=0.60)
    mat_fridge = zc.make_mat("M_Boss_Fridge", "#94CCC2", "#4F7570", roughness=0.38, metallic=0.15)
    mat_eye = zc.make_mat("M_Boss_EyeGlow", "#FFE042", "#FF9E1A", roughness=0.15, emission_hex="#FFD224", emission_strength=4.5)
    mat_cyan = zc.make_mat("M_Boss_CyanGlow", "#66FFF0", "#39F0D8", roughness=0.18, emission_hex="#39F0D8", emission_strength=3.0)
    mat_teeth = zc.make_mat("M_Boss_Teeth", "#EFECE6", "#ABA698", roughness=0.35)
    mat_wood = zc.make_mat("M_Boss_StampWood", "#8C5E3C", "#4A2E1A", roughness=0.62)
    mat_ink = zc.make_mat("M_Boss_BlueInk", "#1D56C8", "#0E2E73", roughness=0.28)
    mat_1c_scr = zc.make_img_mat("M_Boss_1C_Screen", "Boss_1C_Monitor.png", roughness=0.22, emission_strength=1.8)

    objs = []
    uv_skip = []

    # 1. Monstrous 4.5m Catfish Body
    objs.append(build_boss_body(mat_skin, mat_belly))

    # Huge Tail Fin
    bm_t = bmesh.new()
    t_pts = [Vector((0, -2.05, 0.25)), Vector((0, -2.85, 0.92)), Vector((0, -2.55, 0.05)), Vector((0, -2.80, -0.78)), Vector((0, -2.05, -0.22))]
    bm_t.faces.new([bm_t.verts.new(p) for p in t_pts])
    mt = bpy.data.meshes.new("Boss_Tail")
    bm_t.to_mesh(mt)
    bm_t.free()
    tail = bpy.data.objects.new("Boss_Tail", mt)
    bpy.context.collection.objects.link(tail)
    tail.data.materials.append(mat_skin)
    sol = tail.modifiers.new("Sol", 'SOLIDIFY')
    sol.thickness = 0.09
    sol.offset = 0.0
    zc.add_bevel(tail, width=0.025, segments=1)
    zc.set_smooth(tail)
    objs.append(tail)

    # Pectoral Fins
    for side in (-1, 1):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(side * 1.15, 0.85, -0.25))
        pf = bpy.context.active_object
        pf.scale = (0.72, 0.55, 0.08)
        pf.rotation_euler = (math.radians(15), side * math.radians(24), side * math.radians(-30))
        pf.data.materials.append(mat_skin)
        zc.add_bevel(pf, width=0.03, segments=1)
        zc.set_smooth(pf)
        objs.append(pf)

    # 2. Glowing Furious Yellow Eyes + Armored Brow Ridges + Sharp Teeth!
    for side in (-1, 1):
        ex, ey, ez = side * 0.52, 1.55, 0.32
        bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.145, location=(ex, ey, ez))
        eye = bpy.context.active_object
        eye.data.materials.append(mat_eye)
        zc.set_smooth(eye)
        objs.append(eye)

        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(ex * 0.94, ey + 0.02, ez + 0.14))
        brow = bpy.context.active_object
        brow.scale = (0.34, 0.22, 0.09)
        brow.rotation_euler = (math.radians(18), side * math.radians(-26), side * math.radians(18))
        brow.data.materials.append(mat_skin)
        zc.add_bevel(brow, width=0.025, segments=1)
        objs.append(brow)

    # Fangs along upper jaw
    for i in range(7):
        ang = -0.65 + (i / 6.0) * 1.30
        tx = math.sin(ang) * 0.55
        ty = 1.65 + math.cos(ang) * 0.42
        bpy.ops.mesh.primitive_cone_add(vertices=6, radius1=0.042, radius2=0.005, depth=0.18, location=(tx, ty, -0.18), rotation=(math.radians(180), 0, 0))
        fang = bpy.context.active_object
        fang.data.materials.append(mat_teeth)
        objs.append(fang)

    # 3. FUSED ACCOUNTING SAFE ON BACK (huge steel safe + brass vault wheel!)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.18, 0.92))
    safe = bpy.context.active_object
    safe.scale = (1.35, 1.30, 1.15)
    safe.rotation_euler = (math.radians(-6), math.radians(5), math.radians(-8))
    safe.data.materials.append(mat_safe)
    zc.add_bevel(safe, width=0.06, segments=2)
    zc.set_smooth(safe)
    objs.append(safe)

    # Brass vault wheel on right/front face of safe
    bpy.ops.mesh.primitive_torus_add(major_segments=16, minor_segments=6, major_radius=0.28, minor_radius=0.045,
        location=(0.68, 0.25, 0.98), rotation=(0, math.radians(90), math.radians(-8)))
    wheel = bpy.context.active_object
    wheel.data.materials.append(mat_brass)
    zc.set_smooth(wheel)
    objs.append(wheel)

    # Cross spokes on wheel
    for ang in (0, 60, 120):
        bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.026, depth=0.52,
            location=(0.68, 0.25, 0.98), rotation=(math.radians(ang), 0, math.radians(-8)))
        spoke = bpy.context.active_object
        spoke.data.materials.append(mat_brass)
        objs.append(spoke)

    # 4. OLD BEIGE 1C SERVER TOWER + CRT MONITOR fused into right shoulder (+X)!
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.88, -0.45, 0.35))
    pc = bpy.context.active_object
    pc.scale = (0.48, 0.82, 0.85)
    pc.rotation_euler = (math.radians(10), math.radians(22), math.radians(-12))
    pc.data.materials.append(mat_pc)
    zc.add_bevel(pc, width=0.03, segments=1)
    objs.append(pc)

    # CRT Monitor perched atop safe/shoulder facing +X/+Y (visible in 3/4!)
    mx, my, mz = 0.58, 0.72, 1.25
    mrot = (math.radians(-8), math.radians(8), math.radians(-38))
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(mx, my, mz))
    mon = bpy.context.active_object
    mon.scale = (0.68, 0.56, 0.58)
    mon.rotation_euler = mrot
    mon.data.materials.append(mat_pc)
    zc.add_bevel(mon, width=0.045, segments=1)
    objs.append(mon)

    scr = zc.make_sign_quad("Boss_1C_Screen", 0.54, 0.42, (mx + 0.18, my + 0.24, mz + 0.02), mrot, mat_1c_scr)
    objs.append(scr)
    uv_skip.append(scr.name)

    # 5. FREEZER CHEST "BIRYUSA" fused into left flank (-X) with frosty glow vents!
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-0.92, -0.25, 0.30))
    frz = bpy.context.active_object
    frz.scale = (0.68, 1.35, 0.72)
    frz.rotation_euler = (math.radians(-6), math.radians(-18), math.radians(8))
    frz.data.materials.append(mat_fridge)
    zc.add_bevel(frz, width=0.07, segments=2)
    zc.set_smooth(frz)
    objs.append(frz)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-1.24, -0.25, 0.34))
    fglow = bpy.context.active_object
    fglow.scale = (0.06, 0.95, 0.14)
    fglow.rotation_euler = (math.radians(-6), math.radians(-18), math.radians(8))
    fglow.data.materials.append(mat_cyan)
    objs.append(fglow)

    # 6. GIANT WHISKERS + HUGE ROUND HERALDIC ZAO STAMP fused to right whisker tip!
    w_r = [(0.55, 1.85, -0.04), (1.15, 1.72, -0.08), (1.58, 1.25, -0.10), (1.42, 0.65, -0.02)]
    w_l = [(-0.55, 1.85, -0.04), (-1.18, 1.70, -0.10), (-1.62, 1.15, -0.16), (-1.45, 0.45, -0.22)]
    w_r2 = [(0.35, 1.95, -0.16), (0.78, 1.92, -0.32), (0.95, 1.55, -0.45)]
    w_l2 = [(-0.35, 1.95, -0.16), (-0.78, 1.92, -0.32), (-0.95, 1.55, -0.45)]
    for i, wp in enumerate((w_r, w_l, w_r2, w_l2)):
        objs.append(zc.make_curve_tube(f"BossWhisker_{i}", wp, 0.085 if i < 2 else 0.055, 0.025, mat_skin, res_u=3, bevel_res=1))

    # Giant Round Official Stamp on right whisker tip!
    sx, sy, sz = 1.44, 0.62, 0.02
    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.14, location=(sx, sy, sz + 0.22))
    sknob = bpy.context.active_object
    sknob.data.materials.append(mat_wood)
    zc.set_smooth(sknob)
    objs.append(sknob)

    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.28, depth=0.14, location=(sx, sy, sz - 0.02))
    sbase = bpy.context.active_object
    sbase.data.materials.append(mat_wood)
    zc.add_bevel(sbase, width=0.02, segments=1)
    zc.set_smooth(sbase)
    objs.append(sbase)

    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.27, depth=0.06, location=(sx, sy, sz - 0.11))
    sink = bpy.context.active_object
    sink.data.materials.append(mat_ink)
    zc.set_smooth(sink)
    objs.append(sink)

    main_obj, _ = zc.finalize_and_export("Boss_Gendir01", objs, tri_budget=8000, uv_skip=uv_skip)
    zc.render_preview(main_obj, "07_Boss_Gendir01.png", cam_dir=(1.45, 1.25, 0.78), zoom=1.18)


if __name__ == "__main__":
    main()
