import bpy
import bmesh
import math
import os
import sys
from mathutils import Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import zao_common as zc


def build_fridge_body(mat_teal, mat_rubber, mat_chrome, mat_glow, mat_rust):
    objs = []
    # Main rounded Soviet fridge body (horizontal swimming fish orientation: +Y forward, length ~1.05m + tail ~0.45m = 1.5m)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.14, 0.0))
    body = bpy.context.active_object
    body.name = "Fridge_Body"
    body.scale = (0.58, 0.96, 0.56)
    bpy.ops.object.transform_apply(scale=True)

    # Subdivide slightly and puff out middle for vintage bulbous Biryusa-98 silhouette
    bm = bmesh.new()
    bm.from_mesh(body.data)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=2, use_grid_fill=True)
    for v in bm.verts:
        nx = v.co.x / 0.29
        ny = (v.co.y - 0.14) / 0.48
        nz = v.co.z / 0.28
        # Slight barrel bulge + taper toward rear (-Y)
        bulge = 1.0 + 0.10 * (1.0 - ny * ny)
        taper = 0.86 if ny < 0 else 1.02
        v.co.x *= bulge * (0.90 + 0.14 * max(0, ny)) * taper
        v.co.z *= bulge * (0.92 + 0.10 * max(0, ny)) * taper
        # Slightly round top/front edge
        if ny > 0.7 and nz > 0.5:
            v.co.y -= 0.03
    bm.to_mesh(body.data)
    bm.free()
    body.data.materials.append(mat_teal)
    zc.add_bevel(body, width=0.055, segments=2)
    zc.set_smooth(body)
    objs.append(body)

    # Rounded rubber door gasket seams hugging the fridge body cleanly
    for dy, sx, sz in [(0.34, 0.585, 0.565), (-0.05, 0.565, 0.545)]:
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, dy, 0.01))
        seam = bpy.context.active_object
        seam.scale = (sx, 0.022, sz)
        seam.data.materials.append(mat_rubber)
        zc.add_bevel(seam, width=0.055, segments=2)
        zc.set_smooth(seam)
        objs.append(seam)

    # Recessed dark frosty mouth slit with subtle chrome lip at front (+Y)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.618, -0.08))
    mouth_rim = bpy.context.active_object
    mouth_rim.scale = (0.36, 0.030, 0.072)
    mouth_rim.data.materials.append(mat_chrome)
    zc.add_bevel(mouth_rim, width=0.010, segments=1)
    objs.append(mouth_rim)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.625, -0.08))
    mouth = bpy.context.active_object
    mouth.scale = (0.31, 0.028, 0.042)
    mouth.data.materials.append(mat_rubber)
    objs.append(mouth)

    # Chrome vintage Biryusa door handle on upper front-right & badge plate
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.14, 0.24, 0.315))
    h_base = bpy.context.active_object
    h_base.scale = (0.11, 0.28, 0.035)
    h_base.data.materials.append(mat_chrome)
    zc.add_bevel(h_base, width=0.012, segments=2)
    zc.set_smooth(h_base)
    objs.append(h_base)

    # Handle arch grip
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.14, 0.24, 0.375))
    h_bar = bpy.context.active_object
    h_bar.scale = (0.045, 0.24, 0.032)
    h_bar.data.materials.append(mat_chrome)
    zc.add_bevel(h_bar, width=0.012, segments=2)
    zc.set_smooth(h_bar)
    objs.append(h_bar)

    for py in (0.14, 0.34):
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.018, depth=0.06, location=(0.14, py, 0.345))
        post = bpy.context.active_object
        post.data.materials.append(mat_chrome)
        zc.set_smooth(post)
        objs.append(post)

    # Chrome "Biryusa" nameplate on forehead
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.615, 0.12))
    plate = bpy.context.active_object
    plate.scale = (0.28, 0.025, 0.055)
    plate.data.materials.append(mat_chrome)
    zc.add_bevel(plate, width=0.008, segments=1)
    objs.append(plate)

    # Rust belly skid / compressor lump underneath
    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.11, depth=0.22, location=(0.0, -0.18, -0.26), rotation=(0, math.radians(90), 0))
    comp = bpy.context.active_object
    comp.data.materials.append(mat_rust)
    zc.set_smooth(comp)
    objs.append(comp)

    return objs


def build_goofy_eyes(mat_sclera, mat_pupil, mat_highlight, mat_chrome):
    """Goofy bulging asymmetrical fish eyes perched above the upper door."""
    objs = []
    eye_specs = [
        (-0.17, 0.51, 0.305, 0.095, Vector((-0.01, 0.09, 0.02))),  # Left eye slightly larger, goofy upward look
        ( 0.16, 0.51, 0.295, 0.082, Vector(( 0.04, 0.08, -0.01))), # Right eye slightly smaller, goofy outward look
    ]
    for ex, ey, ez, rad, pupil_off in eye_specs:
        # Chrome eyelid rim
        bpy.ops.mesh.primitive_uv_sphere_add(segments=14, ring_count=10, radius=rad * 1.12, location=(ex, ey - 0.015, ez - 0.01))
        rim = bpy.context.active_object
        rim.scale = (1.0, 0.85, 0.92)
        rim.data.materials.append(mat_chrome)
        zc.set_smooth(rim)
        objs.append(rim)

        # Bulging eyeball
        bpy.ops.mesh.primitive_uv_sphere_add(segments=16, ring_count=12, radius=rad, location=(ex, ey, ez))
        ball = bpy.context.active_object
        ball.data.materials.append(mat_sclera)
        zc.set_smooth(ball)
        objs.append(ball)

        # Pupil
        p_pos = Vector((ex, ey, ez)) + pupil_off.normalized() * (rad * 0.88)
        bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=rad * 0.42, location=p_pos)
        pupil = bpy.context.active_object
        pupil.data.materials.append(mat_pupil)
        zc.set_smooth(pupil)
        objs.append(pupil)

        # Hand-painted specular highlight dot
        h_pos = p_pos + Vector((0.015, 0.02, 0.022))
        bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=rad * 0.16, location=h_pos)
        hi = bpy.context.active_object
        hi.data.materials.append(mat_highlight)
        zc.set_smooth(hi)
        objs.append(hi)

    return objs


def build_gills_and_fins(mat_alu, mat_chrome, mat_glow, mat_rust):
    objs = []
    # Ventilation gill slats on both sides (4 angled louvers + glowing cyan backing)
    for side in (-1, 1):
        # Glowing frost recess
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(side * 0.305, 0.24, 0.02))
        g_back = bpy.context.active_object
        g_back.scale = (0.025, 0.24, 0.22)
        g_back.data.materials.append(mat_glow)
        objs.append(g_back)

        for i in range(4):
            gy = 0.33 - i * 0.062
            bpy.ops.mesh.primitive_cube_add(size=1.0, location=(side * 0.325, gy, 0.02))
            slat = bpy.context.active_object
            slat.scale = (0.032, 0.022, 0.24)
            slat.rotation_euler = (0.0, 0.0, side * math.radians(-22))
            slat.data.materials.append(mat_alu)
            zc.add_bevel(slat, width=0.004, segments=1)
            objs.append(slat)

        # Aluminum side pectoral fins (swept back, riveted)
        bm = bmesh.new()
        pts = [
            Vector((0.0, 0.14, 0.03)),
            Vector((0.0, -0.14, -0.02)),
            Vector((side * 0.38, -0.32, -0.12)),
            Vector((side * 0.44, -0.12, -0.06)),
            Vector((side * 0.28, 0.08, 0.02)),
        ]
        vs = [bm.verts.new(p) for p in pts]
        bm.faces.new(vs)
        m = bpy.data.meshes.new(f"PecFin_{side}")
        bm.to_mesh(m)
        bm.free()
        fin = bpy.data.objects.new(f"PecFin_{side}", m)
        bpy.context.collection.objects.link(fin)
        fin.location = (side * 0.30, 0.04, -0.08)
        fin.data.materials.append(mat_alu)
        sol = fin.modifiers.new("Sol", 'SOLIDIFY')
        sol.thickness = 0.026
        zc.add_bevel(fin, width=0.008, segments=1)
        zc.set_smooth(fin)
        objs.append(fin)

    # Dorsal Radiator Fin on top
    for i in range(5):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.05 - i * 0.075, 0.36 - i * 0.015))
        dfin = bpy.context.active_object
        dfin.scale = (0.028, 0.042, 0.18 - i * 0.018)
        dfin.rotation_euler = (math.radians(-22), 0.0, 0.0)
        dfin.data.materials.append(mat_alu)
        zc.add_bevel(dfin, width=0.005, segments=1)
        objs.append(dfin)

    # Massive Radiator Tail Fin at rear (-Y from -0.34 to -0.82 -> total length ~1.5m!)
    # Peduncle base
    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.12, depth=0.22, location=(0.0, -0.40, 0.0), rotation=(math.radians(90), 0, 0))
    ped = bpy.context.active_object
    ped.scale = (0.75, 1.0, 1.25)
    ped.data.materials.append(mat_rust)
    zc.set_smooth(ped)
    objs.append(ped)

    # Fan-shaped radiator cooling fins (7 blades radiating from tail hub)
    for i in range(7):
        t = (i - 3) / 3.0  # -1 to +1
        ang = t * math.radians(42)
        length = 0.42 + 0.08 * abs(t)
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.46 - math.cos(ang) * length * 0.5, math.sin(ang) * length * 0.55))
        blade = bpy.context.active_object
        blade.scale = (0.026, length, 0.062)
        blade.rotation_euler = (-ang, 0.0, 0.0)
        blade.data.materials.append(mat_alu if i % 2 == 0 else mat_chrome)
        zc.add_bevel(blade, width=0.006, segments=1)
        objs.append(blade)

    # Serpentine copper/rust radiator pipes weaving across the tail
    for pz in (-0.18, -0.06, 0.06, 0.18):
        bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.016, depth=0.34, location=(0.0, -0.60, pz), rotation=(math.radians(90), 0, 0))
        pipe = bpy.context.active_object
        pipe.data.materials.append(mat_rust)
        zc.set_smooth(pipe)
        objs.append(pipe)

    return objs


def main():
    zc.clear_scene()

    mat_teal = zc.make_handpainted_mat("M_Fridge_Teal", "#A6D8CF", "#5E8B87", roughness=0.38, metallic=0.12, z_min=-0.30, z_max=0.35)
    mat_rubber = zc.make_handpainted_mat("M_Fridge_Gasket", "#2B313A", "#171A20", roughness=0.72)
    mat_chrome = zc.make_handpainted_mat("M_Fridge_Chrome", "#DCE6EA", "#7D8C96", roughness=0.18, metallic=0.88)
    mat_alu = zc.make_handpainted_mat("M_Fridge_Alu", "#B8C4CC", "#67737D", roughness=0.34, metallic=0.75)
    mat_rust = zc.make_handpainted_mat("M_Fridge_Rust", "#8C462B", "#4F2617", roughness=0.75, metallic=0.35)
    mat_glow = zc.make_handpainted_mat("M_Fridge_FrostGlow", "#70FFF0", "#39F0D8", roughness=0.2, emission_hex="#39F0D8", emission_strength=2.8)
    mat_sclera = zc.make_handpainted_mat("M_Eye_Sclera", "#F5F0D8", "#C4BC9E", roughness=0.22)
    mat_pupil = zc.make_handpainted_mat("M_Eye_Pupil", "#14161C", "#08090C", roughness=0.12)
    mat_hi = zc.make_handpainted_mat("M_Eye_Highlight", "#FFFFFF", "#EFECE6", roughness=0.05, emission_hex="#FFFFFF", emission_strength=1.2)

    objs = []
    objs += build_fridge_body(mat_teal, mat_rubber, mat_chrome, mat_glow, mat_rust)
    objs += build_goofy_eyes(mat_sclera, mat_pupil, mat_hi, mat_chrome)
    objs += build_gills_and_fins(mat_alu, mat_chrome, mat_glow, mat_rust)

    main_obj, tris = zc.finalize_and_export("Fish_Fridge", objs, tri_budget=4500)
    zc.render_studio_preview(main_obj, os.path.join(zc.RENDER_DIR, "02_Fish_Fridge.png"), cam_dir=(1.45, 1.30, 0.72), zoom=1.18)
    print(f"RESULT_TRIS:Fish_Fridge:{tris}")


if __name__ == "__main__":
    main()
