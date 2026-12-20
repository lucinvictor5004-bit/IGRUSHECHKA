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


def build_loft_mantle(mat_purple):
    """Organic squid mantle + head oriented along +Y (head/eyes toward +Y, pointed mantle tip toward -Y)."""
    # (y, rx, rz, z_off)
    stations = [
        ( 0.24, 0.145, 0.135, 0.02),  # head front / tentacle crown
        ( 0.12, 0.175, 0.165, 0.04),  # head / eye bulge
        ( 0.02, 0.140, 0.135, 0.06),  # neck collar
        (-0.08, 0.185, 0.175, 0.09),  # mantle rim
        (-0.26, 0.175, 0.165, 0.12),  # mid mantle
        (-0.46, 0.125, 0.120, 0.15),  # tapering mantle
        (-0.64, 0.050, 0.050, 0.18),  # pointed tip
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
            bm.faces.new((r0[j], r1[j], r1[jn], r0[jn]))

    vf = bm.verts.new((0.0, 0.28, 0.02))
    for j in range(segs):
        bm.faces.new((rings[0][(j + 1) % segs], rings[0][j], vf))

    vb = bm.verts.new((0.0, -0.71, 0.19))
    for j in range(segs):
        bm.faces.new((rings[-1][j], rings[-1][(j + 1) % segs], vb))

    m = bpy.data.meshes.new("Squid_Mantle")
    bm.to_mesh(m)
    bm.free()
    obj = bpy.data.objects.new("Squid_Mantle", m)
    bpy.context.collection.objects.link(obj)
    obj.data.materials.append(mat_purple)
    zc.set_smooth(obj)
    return obj


def make_tentacle(name, pts, rad_start, rad_end, mat):
    # Subdivide spline smoothly via NURBS/BEZIER or dense POLY
    curve = bpy.data.curves.new(name, 'CURVE')
    curve.dimensions = '3D'
    curve.bevel_depth = rad_start
    curve.bevel_resolution = 1
    sp = curve.splines.new('NURBS')
    sp.points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        t = i / max(1, len(pts) - 1)
        sp.points[i].co = (p[0], p[1], p[2], 1.0)
        sp.points[i].radius = 1.0 * (1.0 - t) + (rad_end / rad_start) * t
    sp.use_endpoint_u = True
    sp.resolution_u = 3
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

    mat_purple = zc.make_handpainted_mat("M_Squid_Purple", "#60357A", "#2B143B", roughness=0.30, z_min=-0.20, z_max=0.35)
    mat_fin = zc.make_handpainted_mat("M_Squid_FinMagenta", "#A83279", "#4A1845", roughness=0.32)
    mat_hat = zc.make_handpainted_mat("M_Tax_Hat", "#252B36", "#13161C", roughness=0.68)
    mat_visor = zc.make_handpainted_mat("M_Bookkeeper_Visor", "#2EB886", "#146348", roughness=0.18, metallic=0.1)
    mat_brass = zc.make_handpainted_mat("M_Glasses_Brass", "#E8BC4A", "#8F6818", roughness=0.22, metallic=0.88)
    mat_eye = zc.make_handpainted_mat("M_Squid_Eye", "#F5D23B", "#B88C1A", roughness=0.18)
    mat_pupil = zc.make_handpainted_mat("M_Pupil", "#121018", "#050408", roughness=0.1)
    mat_hi = zc.make_handpainted_mat("M_Eye_Hi", "#FFFFFF", "#EFECE6", roughness=0.05, emission_hex="#FFFFFF", emission_strength=1.0)
    mat_paper = zc.make_handpainted_mat("M_Paper", "#EFECE6", "#C4BFB4", roughness=0.75)
    mat_folder_tex = zc.make_image_mat("M_Folder_Inkasso", os.path.join(zc.TEX_DIR, "Folder_Inkasso.png"), roughness=0.58)
    mat_folder_y = zc.make_handpainted_mat("M_Folder_Yellow", "#F2C924", "#B89014", roughness=0.58)
    mat_wood = zc.make_handpainted_mat("M_Stamp_Wood", "#8C5E3C", "#4F331E", roughness=0.62)
    mat_ink_blue = zc.make_handpainted_mat("M_Stamp_BlueInk", "#1D56C8", "#0E2E73", roughness=0.28)

    objs = []

    # 1. Mantle & Head
    objs.append(build_loft_mantle(mat_purple))

    # Side arrowhead mantle fins
    for side in (-1, 1):
        bm = bmesh.new()
        pts = [
            Vector((side * 0.04, -0.66, 0.19)),
            Vector((side * 0.14, -0.42, 0.15)),
            Vector((side * 0.27, -0.50, 0.17)),
            Vector((side * 0.20, -0.64, 0.20)),
        ]
        bm.faces.new([bm.verts.new(p) for p in pts])
        mf = bpy.data.meshes.new(f"SquidFin_{side}")
        bm.to_mesh(mf)
        bm.free()
        fin = bpy.data.objects.new(f"SquidFin_{side}", mf)
        bpy.context.collection.objects.link(fin)
        fin.data.materials.append(mat_fin)
        sol = fin.modifiers.new("Sol", 'SOLIDIFY')
        sol.thickness = 0.022
        sol.offset = 0.0
        zc.add_bevel(fin, width=0.006, segments=1)
        zc.set_smooth(fin)
        objs.append(fin)

    # 2. Tax Inspector Cap + Green Accountant Visor perched on forehead!
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.145, depth=0.10, location=(0.0, 0.06, 0.22), rotation=(math.radians(-16), 0, 0))
    cap_base = bpy.context.active_object
    cap_base.data.materials.append(mat_hat)
    zc.add_bevel(cap_base, width=0.015, segments=1)
    zc.set_smooth(cap_base)
    objs.append(cap_base)

    # Flared official cap crown
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.175, depth=0.055, location=(0.0, 0.04, 0.28), rotation=(math.radians(-16), 0, 0))
    cap_top = bpy.context.active_object
    cap_top.data.materials.append(mat_hat)
    zc.add_bevel(cap_top, width=0.018, segments=2)
    zc.set_smooth(cap_top)
    objs.append(cap_top)

    # Brass cockade badge on cap
    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.032, depth=0.018, location=(0.0, 0.20, 0.24), rotation=(math.radians(74), 0, 0))
    cockade = bpy.context.active_object
    cockade.data.materials.append(mat_brass)
    zc.set_smooth(cockade)
    objs.append(cockade)

    # Iconic Green Accountant Visor jutting forward over eyes!
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.165, depth=0.018, location=(0.0, 0.21, 0.19), rotation=(math.radians(8), 0, 0))
    visor = bpy.context.active_object
    visor.scale = (1.05, 0.78, 1.0)
    visor.data.materials.append(mat_visor)
    zc.add_bevel(visor, width=0.006, segments=1)
    zc.set_smooth(visor)
    objs.append(visor)

    # 3. Huge Stern Eyes + Round Brass Accountant Glasses!
    for side in (-1, 1):
        ex, ey, ez = side * 0.115, 0.18, 0.075
        bpy.ops.mesh.primitive_uv_sphere_add(segments=14, ring_count=10, radius=0.068, location=(ex, ey, ez))
        eye = bpy.context.active_object
        eye.data.materials.append(mat_eye)
        zc.set_smooth(eye)
        objs.append(eye)

        # Horizontal squid-accountant slit pupil
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(ex + side * 0.025, ey + 0.060, ez))
        pup = bpy.context.active_object
        pup.scale = (0.044, 0.020, 0.022)
        pup.rotation_euler = (0, 0, side * math.radians(-22))
        pup.data.materials.append(mat_pupil)
        zc.add_bevel(pup, width=0.005, segments=1)
        objs.append(pup)

        # Specular highlight
        bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=0.011, location=(ex + side * 0.032, ey + 0.068, ez + 0.022))
        hi = bpy.context.active_object
        hi.data.materials.append(mat_hi)
        objs.append(hi)

        # Round brass glasses frame
        bpy.ops.mesh.primitive_torus_add(
            major_segments=18, minor_segments=8,
            major_radius=0.072, minor_radius=0.011,
            location=(ex + side * 0.015, ey + 0.066, ez),
            rotation=(math.radians(90), 0, side * math.radians(-18))
        )
        frame = bpy.context.active_object
        frame.data.materials.append(mat_brass)
        zc.set_smooth(frame)
        objs.append(frame)

    # Glasses nose bridge
    bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.010, depth=0.11, location=(0.0, 0.255, 0.085), rotation=(0, math.radians(90), 0))
    bridge = bpy.context.active_object
    bridge.data.materials.append(mat_brass)
    objs.append(bridge)

    # 4. 8 Expressive Tentacles (reaching forward & holding Inkasso folder + blue stamp!)
    tent_specs = [
        # Right upper holding edge of yellow INKASSO folder (without piercing text!)
        [(0.11, 0.22, 0.00), (0.18, 0.30, -0.02), (0.20, 0.36, -0.04), (0.17, 0.42, -0.01)],
        # Right lower cradling folder bottom
        [(0.10, 0.22, -0.06), (0.19, 0.35, -0.14), (0.25, 0.45, -0.18), (0.28, 0.50, -0.14)],
        # Left upper holding blue round stamp (-X, +Y)
        [(-0.11, 0.22, 0.00), (-0.22, 0.35, 0.03), (-0.27, 0.48, 0.05), (-0.21, 0.55, 0.03)],
        # Left lower curling dramatically
        [(-0.10, 0.22, -0.06), (-0.20, 0.36, -0.12), (-0.28, 0.48, -0.14), (-0.32, 0.56, -0.06)],
        # 4 Center-lower trailing tentacles
        [( 0.05, 0.22, -0.07), ( 0.09, 0.38, -0.13), ( 0.14, 0.52, -0.16), ( 0.18, 0.62, -0.10)],
        [(-0.05, 0.22, -0.07), (-0.09, 0.38, -0.14), (-0.13, 0.54, -0.15), (-0.17, 0.63, -0.08)],
        [( 0.03, 0.22, -0.09), ( 0.04, 0.36, -0.17), ( 0.02, 0.50, -0.20), (-0.02, 0.58, -0.16)],
        [(-0.03, 0.22, -0.09), (-0.05, 0.35, -0.18), (-0.04, 0.47, -0.22), ( 0.01, 0.54, -0.19)],
    ]
    for idx, pts in enumerate(tent_specs):
        objs.append(make_tentacle(f"Tentacle_{idx}", pts, 0.036, 0.010, mat_purple))

    # 5. Yellow "ИНКАССО" Folder held prominently on the RIGHT (+X, slightly lower so both eyes shine!)
    fx, fy, fz = 0.26, 0.46, -0.06
    frot = (math.radians(8), math.radians(-16), math.radians(38))
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(fx, fy, fz))
    folder = bpy.context.active_object
    folder.name = "Folder_Body"
    folder.scale = (0.038, 0.24, 0.30)
    folder.rotation_euler = frot
    folder.data.materials.append(mat_folder_y)
    zc.add_bevel(folder, width=0.006, segments=1)
    objs.append(folder)

    # White documents sticking out of the folder
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(fx, fy - 0.01, fz + 0.025))
    docs = bpy.context.active_object
    docs.scale = (0.020, 0.21, 0.29)
    docs.rotation_euler = (frot[0] + math.radians(3), frot[1], frot[2])
    docs.data.materials.append(mat_paper)
    objs.append(docs)

    # Textured cover plate on front (+X outward face of folder) with crisp "ИНКАССО"
    bm_c = bmesh.new()
    uv_l = bm_c.loops.layers.uv.new("UVMap")
    w_f, h_f = 0.22, 0.28
    v0 = bm_c.verts.new((0.022, -w_f * 0.5, -h_f * 0.5))
    v1 = bm_c.verts.new((0.022,  w_f * 0.5, -h_f * 0.5))
    v2 = bm_c.verts.new((0.022,  w_f * 0.5,  h_f * 0.5))
    v3 = bm_c.verts.new((0.022, -w_f * 0.5,  h_f * 0.5))
    fc = bm_c.faces.new((v0, v1, v2, v3))
    for loop, uv in zip(fc.loops, [(0, 0), (1, 0), (1, 1), (0, 1)]):
        loop[uv_l].uv = uv
    mc = bpy.data.meshes.new("Folder_Cover")
    bm_c.to_mesh(mc)
    bm_c.free()
    cover = bpy.data.objects.new("Folder_Cover", mc)
    bpy.context.collection.objects.link(cover)
    cover.location = (fx, fy, fz)
    cover.rotation_euler = frot
    cover.data.materials.append(mat_folder_tex)
    objs.append(cover)

    # 6. Round Blue Soviet Ink Stamp held in LEFT tentacle (-X, +Y)!
    sx, sy, sz = -0.22, 0.53, 0.04
    srot = (math.radians(72), math.radians(15), math.radians(-20))
    # Wooden handle knob
    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.042, location=(sx, sy - 0.05, sz + 0.02))
    sknob = bpy.context.active_object
    sknob.data.materials.append(mat_wood)
    zc.set_smooth(sknob)
    objs.append(sknob)

    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.022, depth=0.09, location=(sx, sy, sz), rotation=srot)
    sneck = bpy.context.active_object
    sneck.data.materials.append(mat_wood)
    zc.set_smooth(sneck)
    objs.append(sneck)

    # Round blue stamp base & ink pad
    bpy.ops.mesh.primitive_cylinder_add(vertices=18, radius=0.078, depth=0.032, location=(sx, sy + 0.055, sz - 0.015), rotation=srot)
    sbase = bpy.context.active_object
    sbase.data.materials.append(mat_wood)
    zc.add_bevel(sbase, width=0.008, segments=1)
    zc.set_smooth(sbase)
    objs.append(sbase)

    bpy.ops.mesh.primitive_cylinder_add(vertices=18, radius=0.075, depth=0.018, location=(sx, sy + 0.075, sz - 0.022), rotation=srot)
    spad = bpy.context.active_object
    spad.data.materials.append(mat_ink_blue)
    zc.set_smooth(spad)
    objs.append(spad)

    main_obj, tris = zc.finalize_and_export(
        "Fish_SquidTax", objs, tri_budget=4000,
        auto_uv_skip=["Folder_Cover"]
    )
    zc.render_studio_preview(main_obj, os.path.join(zc.RENDER_DIR, "05_Fish_SquidTax.png"), cam_dir=(1.40, 1.35, 0.72), zoom=1.18)
    print(f"RESULT_TRIS:Fish_SquidTax:{tris}")


if __name__ == "__main__":
    main()
