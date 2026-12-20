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


def build_loft_body(name, stations, mat_top, mat_belly=None, segs=16):
    """Create smooth organic fish body from elliptical stations: (y, rx, rz, z_off)."""
    bm = bmesh.new()
    rings = []
    for y, rx, rz, z_off in stations:
        ring = []
        for i in range(segs):
            ang = 2.0 * math.pi * i / segs
            x = math.cos(ang) * rx
            z = math.sin(ang) * rz + z_off
            ring.append(bm.verts.new((x, y, z)))
        rings.append(ring)

    for r_i in range(len(rings) - 1):
        r0, r1 = rings[r_i], rings[r_i + 1]
        for j in range(segs):
            jn = (j + 1) % segs
            f = bm.faces.new((r0[j], r1[j], r1[jn], r0[jn]))
            # Lower belly faces get belly material if provided
            ang = 2.0 * math.pi * ((j + 0.5) / segs)
            if mat_belly and math.sin(ang) < -0.25:
                f.material_index = 1
            else:
                f.material_index = 0

    # Cap front & back cleanly
    v_front = bm.verts.new((0.0, stations[0][0] + 0.03, stations[0][3]))
    for j in range(segs):
        jn = (j + 1) % segs
        bm.faces.new((rings[0][jn], rings[0][j], v_front))

    v_back = bm.verts.new((0.0, stations[-1][0] - 0.02, stations[-1][3]))
    for j in range(segs):
        jn = (j + 1) % segs
        bm.faces.new((rings[-1][j], rings[-1][jn], v_back))

    mesh = bpy.data.meshes.new(name + "_Mesh")
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat_top)
    if mat_belly:
        obj.data.materials.append(mat_belly)
    zc.set_smooth(obj)
    return obj


def make_whisker(name, pts, rad_start, rad_end, mat):
    curve = bpy.data.curves.new(name, 'CURVE')
    curve.dimensions = '3D'
    curve.bevel_depth = rad_start
    curve.bevel_resolution = 1
    spline = curve.splines.new('NURBS')
    spline.points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        t = i / max(1, len(pts) - 1)
        spline.points[i].co = (p[0], p[1], p[2], 1.0)
        spline.points[i].radius = 1.0 * (1.0 - t) + (rad_end / rad_start) * t
    spline.use_endpoint_u = True
    spline.resolution_u = 4
    obj = bpy.data.objects.new(name, curve)
    bpy.context.collection.objects.link(obj)
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.convert(target='MESH')
    obj.data.materials.append(mat)
    zc.set_smooth(obj)
    return obj


def main():
    zc.clear_scene()

    mat_skin = zc.make_handpainted_mat("M_Catfish_Skin", "#526349", "#2D382B", roughness=0.32, z_min=-0.22, z_max=0.22)
    mat_belly = zc.make_handpainted_mat("M_Catfish_Belly", "#C4BE99", "#7F7D63", roughness=0.35, z_min=-0.22, z_max=0.10)
    mat_suit = zc.make_handpainted_mat("M_Suit_Navy", "#243554", "#121B2E", roughness=0.72, z_min=-0.25, z_max=0.25)
    mat_lapel = zc.make_handpainted_mat("M_Suit_Lapel", "#1B2842", "#0E1526", roughness=0.68)
    mat_shirt = zc.make_handpainted_mat("M_Shirt_White", "#EFECE6", "#B8B4AC", roughness=0.65)
    mat_tie = zc.make_handpainted_mat("M_Tie_Red", "#D42632", "#7D141C", roughness=0.45)
    mat_leather = zc.make_handpainted_mat("M_Briefcase_Leather", "#6E3A1E", "#3B1D0E", roughness=0.42)
    mat_brass = zc.make_handpainted_mat("M_Brass", "#E0B43E", "#8A6518", roughness=0.25, metallic=0.85)
    mat_badge_org = zc.make_handpainted_mat("M_Badge_Orange", "#FF6B1A", "#B8430D", roughness=0.4)
    mat_eye_w = zc.make_handpainted_mat("M_Eye_Yellow", "#F2E088", "#A8964B", roughness=0.2)
    mat_pupil = zc.make_handpainted_mat("M_Pupil", "#12141A", "#06070A", roughness=0.1)
    mat_hi = zc.make_handpainted_mat("M_Eye_Hi", "#FFFFFF", "#EFECE6", roughness=0.05, emission_hex="#FFFFFF", emission_strength=1.0)

    objs = []

    # 1. Fat swamp catfish body (~1.3m total with tail fin)
    body_stations = [
        ( 0.56, 0.14, 0.075, -0.02),  # broad flat snout
        ( 0.48, 0.22, 0.115, -0.01),  # wide cheeks
        ( 0.34, 0.25, 0.155,  0.00),  # head/collar
        ( 0.16, 0.26, 0.195,  0.00),  # fat chest
        (-0.02, 0.25, 0.205,  0.00),  # round belly
        (-0.20, 0.19, 0.165,  0.00),  # waist/jacket hem
        (-0.36, 0.12, 0.115,  0.01),  # tail stalk
        (-0.50, 0.06, 0.075,  0.01),  # narrow peduncle
    ]
    body = build_loft_body("Catfish_Body", body_stations, mat_skin, mat_belly, segs=16)
    objs.append(body)

    # 2. Dark Blue Business Suit Jacket (tight shell over torso from y=-0.22 to y=+0.32)
    suit_stations = [
        ( 0.31, 0.262, 0.168, 0.005),  # collar
        ( 0.16, 0.282, 0.212, 0.005),  # broad padded shoulders
        (-0.02, 0.274, 0.222, 0.004),  # fat buttoned belly
        (-0.22, 0.218, 0.184, 0.002),  # jacket hem
    ]
    suit = build_loft_body("Suit_Jacket", suit_stations, mat_suit, None, segs=16)
    objs.append(suit)

    # Jacket collar roll around neck
    bpy.ops.mesh.primitive_torus_add(
        major_segments=16, minor_segments=8,
        major_radius=0.22, minor_radius=0.032,
        location=(0.0, 0.31, 0.01),
        rotation=(math.radians(90), 0, 0)
    )
    collar = bpy.context.active_object
    collar.scale = (1.18, 0.78, 1.0)
    collar.data.materials.append(mat_lapel)
    zc.set_smooth(collar)
    objs.append(collar)

    # White shirt V-plastron seated snugly on chest/back
    bpy.ops.mesh.primitive_cone_add(vertices=4, radius1=0.105, radius2=0.01, depth=0.24,
        location=(0.0, 0.19, 0.185),
        rotation=(math.radians(80), 0, math.radians(45)))
    shirt = bpy.context.active_object
    shirt.scale = (1.15, 0.25, 1.0)
    shirt.data.materials.append(mat_shirt)
    objs.append(shirt)

    # Lapels (left & right V-strips hugging suit contour)
    for side in (-1, 1):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(side * 0.088, 0.19, 0.188))
        lap = bpy.context.active_object
        lap.scale = (0.058, 0.24, 0.020)
        lap.rotation_euler = (math.radians(-14), side * math.radians(24), side * math.radians(18))
        lap.data.materials.append(mat_lapel)
        zc.add_bevel(lap, width=0.006, segments=1)
        objs.append(lap)

    # Red Tie seated flush along suit spine
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.285, 0.182))
    knot = bpy.context.active_object
    knot.scale = (0.052, 0.048, 0.032)
    knot.rotation_euler = (math.radians(-16), 0, math.radians(45))
    knot.data.materials.append(mat_tie)
    zc.add_bevel(knot, width=0.007, segments=1)
    objs.append(knot)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.14, 0.214))
    tie = bpy.context.active_object
    tie.scale = (0.056, 0.25, 0.016)
    tie.rotation_euler = (math.radians(-10), 0, 0)
    tie.data.materials.append(mat_tie)
    zc.add_bevel(tie, width=0.006, segments=1)
    objs.append(tie)

    # Jacket buttons (brass)
    for by in (-0.01, -0.09):
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.017, depth=0.014, location=(0.0, by, 0.224))
        btn = bpy.context.active_object
        btn.data.materials.append(mat_brass)
        objs.append(btn)

    # Chest Badge on RIGHT lapel (+X so clearly visible in 3/4 view!)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.165, 0.16, 0.172))
    badge = bpy.context.active_object
    badge.scale = (0.088, 0.066, 0.014)
    badge.rotation_euler = (math.radians(-8), math.radians(40), 0)
    badge.data.materials.append(mat_shirt)
    zc.add_bevel(badge, width=0.004, segments=1)
    objs.append(badge)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.170, 0.186, 0.175))
    b_top = bpy.context.active_object
    b_top.scale = (0.085, 0.022, 0.016)
    b_top.rotation_euler = (math.radians(-8), math.radians(40), 0)
    b_top.data.materials.append(mat_badge_org)
    objs.append(b_top)

    # 3. Catfish Face: Wide mouth, angry lawyer brows, small beady eyes, 6 thick whiskers
    # Lower lip / mouth rim
    bpy.ops.mesh.primitive_torus_add(
        major_segments=14, minor_segments=8,
        major_radius=0.125, minor_radius=0.024,
        location=(0.0, 0.54, -0.045),
        rotation=(math.radians(8), 0, 0)
    )
    lip = bpy.context.active_object
    lip.scale = (1.15, 0.55, 0.65)
    lip.data.materials.append(mat_belly)
    zc.set_smooth(lip)
    objs.append(lip)

    # Eyes + stern furrowed eyebrows
    for side in (-1, 1):
        ex, ey, ez = side * 0.145, 0.45, 0.075
        bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.036, location=(ex, ey, ez))
        eye = bpy.context.active_object
        eye.data.materials.append(mat_eye_w)
        zc.set_smooth(eye)
        objs.append(eye)

        bpy.ops.mesh.primitive_uv_sphere_add(segments=10, ring_count=8, radius=0.018, location=(ex + side * 0.015, ey + 0.025, ez + 0.005))
        pup = bpy.context.active_object
        pup.data.materials.append(mat_pupil)
        zc.set_smooth(pup)
        objs.append(pup)

        bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=0.008, location=(ex + side * 0.022, ey + 0.034, ez + 0.014))
        hi = bpy.context.active_object
        hi.data.materials.append(mat_hi)
        objs.append(hi)

        # Stern brow ridge
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(ex * 0.92, ey + 0.01, ez + 0.038))
        brow = bpy.context.active_object
        brow.scale = (0.085, 0.045, 0.022)
        brow.rotation_euler = (math.radians(12), side * math.radians(-22), side * math.radians(15))
        brow.data.materials.append(mat_skin)
        zc.add_bevel(brow, width=0.008, segments=1)
        objs.append(brow)

    # 6 Thick Catfish Whiskers (2 long upper, 4 lower)
    for side in (-1, 1):
        # Long upper barbel
        pts_u = [
            (side * 0.16, 0.52, -0.01),
            (side * 0.30, 0.48, -0.03),
            (side * 0.42, 0.34, -0.07),
            (side * 0.44, 0.14, -0.11),
            (side * 0.36, -0.04, -0.14),
        ]
        objs.append(make_whisker(f"Whisker_U_{side}", pts_u, 0.022, 0.005, mat_skin))

        # Lower chin barbels (2 per side)
        pts_l1 = [
            (side * 0.10, 0.54, -0.06),
            (side * 0.20, 0.52, -0.11),
            (side * 0.25, 0.42, -0.16),
        ]
        objs.append(make_whisker(f"Whisker_L1_{side}", pts_l1, 0.015, 0.004, mat_belly))

        pts_l2 = [
            (side * 0.05, 0.55, -0.07),
            (side * 0.11, 0.55, -0.13),
            (side * 0.13, 0.48, -0.18),
        ]
        objs.append(make_whisker(f"Whisker_L2_{side}", pts_l2, 0.013, 0.004, mat_belly))

    # 4. Pectoral Fins (with suit cuffs!) & Leather Briefcase tucked under RIGHT fin
    for side in (-1, 1):
        # Suit sleeve cuff
        bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.058, depth=0.09,
            location=(side * 0.26, 0.16, -0.04),
            rotation=(0, math.radians(90), side * math.radians(-20)))
        cuff = bpy.context.active_object
        cuff.data.materials.append(mat_suit)
        zc.set_smooth(cuff)
        objs.append(cuff)

        # Pectoral fin
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(side * 0.34, 0.08, -0.07))
        pfin = bpy.context.active_object
        pfin.scale = (0.19, 0.16, 0.026)
        pfin.rotation_euler = (math.radians(15), side * math.radians(32 if side == 1 else -25), side * math.radians(-28))
        pfin.data.materials.append(mat_skin)
        zc.add_bevel(pfin, width=0.012, segments=2)
        zc.set_smooth(pfin)
        objs.append(pfin)

    # Small Leather Briefcase tucked tightly against right side (+X) under the right fin!
    bx, by, bz = 0.34, 0.01, -0.10
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx, by, bz))
    case = bpy.context.active_object
    case.scale = (0.095, 0.28, 0.20)
    case.rotation_euler = (math.radians(6), math.radians(-16), math.radians(-12))
    case.data.materials.append(mat_leather)
    zc.add_bevel(case, width=0.018, segments=2)
    zc.set_smooth(case)
    objs.append(case)

    # Briefcase handle & 2 brass clasps
    bpy.ops.mesh.primitive_torus_add(
        major_segments=12, minor_segments=6,
        major_radius=0.048, minor_radius=0.011,
        location=(bx + 0.02, by, bz + 0.105),
        rotation=(0, math.radians(74), math.radians(-12))
    )
    bhandle = bpy.context.active_object
    bhandle.data.materials.append(mat_leather)
    zc.set_smooth(bhandle)
    objs.append(bhandle)

    for cy in (-0.07, 0.07):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx + 0.046, by + cy, bz + 0.04))
        clasp = bpy.context.active_object
        clasp.scale = (0.018, 0.028, 0.036)
        clasp.rotation_euler = (math.radians(6), math.radians(-16), math.radians(-12))
        clasp.data.materials.append(mat_brass)
        objs.append(clasp)

    # 5. Swept Tail Fin & Dorsal Fin
    bm_t = bmesh.new()
    t_pts = [
        Vector((0.0, -0.46,  0.07)),
        Vector((0.0, -0.74,  0.22)),
        Vector((0.0, -0.66,  0.02)),
        Vector((0.0, -0.72, -0.19)),
        Vector((0.0, -0.46, -0.06)),
    ]
    bm_t.faces.new([bm_t.verts.new(p) for p in t_pts])
    m_t = bpy.data.meshes.new("Catfish_Tail")
    bm_t.to_mesh(m_t)
    bm_t.free()
    tail = bpy.data.objects.new("Catfish_Tail", m_t)
    bpy.context.collection.objects.link(tail)
    tail.data.materials.append(mat_skin)
    sol_t = tail.modifiers.new("Sol", 'SOLIDIFY')
    sol_t.thickness = 0.026
    sol_t.offset = 0.0
    zc.add_bevel(tail, width=0.008, segments=1)
    zc.set_smooth(tail)
    objs.append(tail)

    main_obj, tris = zc.finalize_and_export("Fish_CatfishLawyer", objs, tri_budget=4000)
    zc.render_studio_preview(main_obj, os.path.join(zc.RENDER_DIR, "03_Fish_CatfishLawyer.png"), cam_dir=(1.45, 1.25, 0.78), zoom=1.18)
    print(f"RESULT_TRIS:Fish_CatfishLawyer:{tris}")


if __name__ == "__main__":
    main()
