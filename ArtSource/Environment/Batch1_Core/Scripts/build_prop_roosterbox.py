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


def build_cardboard_box(mat_cardboard, mat_front_tex, mat_dark_inside):
    """Stylized slightly bulging corrugated cardboard box (0.55 x 0.40 x 0.40m), pivot at bottom center Z=0."""
    objs = []
    W, D, H = 0.55, 0.40, 0.39  # X=0.55, Y=0.40, Z=0.39 (+flaps -> 0.41)

    # Main box body with subtle hand-crafted bulge and beveled edges
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.0, H * 0.5))
    box = bpy.context.active_object
    box.name = "RoosterBox_Body"
    box.scale = (W, D, H)
    bpy.ops.object.transform_apply(scale=True)

    # Subdivide once to give subtle organic cardboard bulge (staying well under 1500 tris!)
    bm = bmesh.new()
    bm.from_mesh(box.data)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=1, use_grid_fill=True)
    for v in bm.verts:
        nx = v.co.x / (W * 0.5)
        ny = v.co.y / (D * 0.5)
        nz = (v.co.z - H * 0.5) / (H * 0.5)
        # Gentle outward bulge in middle of walls (roosters pushing from inside!)
        bulge_xy = 1.0 + 0.035 * (1.0 - nz * nz)
        v.co.x *= bulge_xy
        v.co.y *= bulge_xy
        # Slight Sea of Thieves imperfect top rim tilt
        if nz > 0.8:
            v.co.z += 0.004 * math.sin(nx * 2.5 + ny)
    bm.to_mesh(box.data)
    bm.free()

    box.data.materials.append(mat_cardboard)
    zc.add_bevel(box, width=0.012, segments=1)
    zc.set_smooth(box)
    objs.append(box)

    # Crisp textured front (+Y) and back (-Y) panels slightly proud of wall so marker text is 100% undistorted!
    for side in (1, -1):
        bm_p = bmesh.new()
        uv_l = bm_p.loops.layers.uv.new("UVMap")
        pw, ph = W * 0.92, H * 0.92
        y_off = side * (D * 0.5 + 0.009)
        zc_mid = H * 0.5
        if side == 1:
            # Facing +Y (normal +Y): left is +X, right is -X when viewed from +Y
            v0 = bm_p.verts.new(( pw * 0.5, y_off, zc_mid - ph * 0.5))
            v1 = bm_p.verts.new((-pw * 0.5, y_off, zc_mid - ph * 0.5))
            v2 = bm_p.verts.new((-pw * 0.5, y_off, zc_mid + ph * 0.5))
            v3 = bm_p.verts.new(( pw * 0.5, y_off, zc_mid + ph * 0.5))
        else:
            v0 = bm_p.verts.new((-pw * 0.5, y_off, zc_mid - ph * 0.5))
            v1 = bm_p.verts.new(( pw * 0.5, y_off, zc_mid - ph * 0.5))
            v2 = bm_p.verts.new(( pw * 0.5, y_off, zc_mid + ph * 0.5))
            v3 = bm_p.verts.new((-pw * 0.5, y_off, zc_mid + ph * 0.5))
        f = bm_p.faces.new((v0, v1, v2, v3))
        for loop, uv in zip(f.loops, [(0, 0), (1, 0), (1, 1), (0, 1)]):
            loop[uv_l].uv = uv
        mp = bpy.data.meshes.new(f"LabelPanel_{side}")
        bm_p.to_mesh(mp)
        bm_p.free()
        obp = bpy.data.objects.new(f"LabelPanel_{side}", mp)
        bpy.context.collection.objects.link(obp)
        obp.data.materials.append(mat_front_tex)
        objs.append(obp)

    # Ventilation Holes (3 round dark recessed holes + beveled rim on each side wall +X and -X)
    # Plus oval carrying handle cutout!
    for side in (-1, 1):
        wx = side * (W * 0.5 + 0.008)
        # 3 ventilation holes
        for hy, hz in [(-0.10, 0.27), (0.0, 0.29), (0.10, 0.27)]:
            # Cardboard rim ring
            bpy.ops.mesh.primitive_torus_add(
                major_segments=10, minor_segments=5,
                major_radius=0.022, minor_radius=0.005,
                location=(wx, hy, hz),
                rotation=(0, math.radians(90), 0)
            )
            rim = bpy.context.active_object
            rim.data.materials.append(mat_cardboard)
            zc.set_smooth(rim)
            objs.append(rim)

            # Dark interior hole disc
            bpy.ops.mesh.primitive_cylinder_add(
                vertices=10, radius=0.020, depth=0.008,
                location=(wx, hy, hz),
                rotation=(0, math.radians(90), 0)
            )
            hole = bpy.context.active_object
            hole.data.materials.append(mat_dark_inside)
            objs.append(hole)

        # Oval carry handle cutout lower down
        bpy.ops.mesh.primitive_cylinder_add(
            vertices=14, radius=0.042, depth=0.010,
            location=(wx, 0.0, 0.16),
            rotation=(0, math.radians(90), 0)
        )
        handle = bpy.context.active_object
        handle.scale = (1.0, 1.45, 0.52)
        handle.data.materials.append(mat_dark_inside)
        objs.append(handle)

    return objs


def build_flaps_tape_feather(mat_cardboard, mat_tape, mat_feather, mat_feather_tip):
    objs = []
    W, D, H = 0.55, 0.40, 0.39

    # 2 Top Flaps (slightly ajar / overlapping asymmetrically!)
    # Front flap (+Y)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.105, H + 0.014))
    f1 = bpy.context.active_object
    f1.scale = (W * 0.99, D * 0.49, 0.014)
    f1.rotation_euler = (math.radians(-4.5), math.radians(0.8), 0.0)
    f1.data.materials.append(mat_cardboard)
    zc.add_bevel(f1, width=0.004, segments=1)
    objs.append(f1)

    # Rear flap (-Y) slightly lifted as if a rooster poked it!
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.105, H + 0.024))
    f2 = bpy.context.active_object
    f2.scale = (W * 0.99, D * 0.49, 0.014)
    f2.rotation_euler = (math.radians(8.5), math.radians(-1.2), 0.0)
    f2.data.materials.append(mat_cardboard)
    zc.add_bevel(f2, width=0.004, segments=1)
    objs.append(f2)

    # Packing Tape Strip across top seam & wrapping down both side walls (thin sleek tape!)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.0, H + 0.027))
    t_top = bpy.context.active_object
    t_top.scale = (W + 0.022, 0.075, 0.003)
    t_top.rotation_euler = (math.radians(2.0), 0.0, math.radians(1.5))
    t_top.data.materials.append(mat_tape)
    objs.append(t_top)

    # Tape side tails going down +X and -X
    for side in (-1, 1):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(side * (W * 0.5 + 0.009), 0.0, H - 0.055))
        t_side = bpy.context.active_object
        t_side.scale = (0.003, 0.075, 0.155)
        t_side.rotation_euler = (math.radians(2.0 * side), 0.0, 0.0)
        t_side.data.materials.append(mat_tape)
        objs.append(t_side)

    # Cross tape on front-right corner (messy homemade taping!)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.16, 0.0, H + 0.030))
    t_cross = bpy.context.active_object
    t_cross.scale = (0.060, D * 0.72, 0.003)
    t_cross.rotation_euler = (math.radians(3.0), 0.0, math.radians(-8.0))
    t_cross.data.materials.append(mat_tape)
    objs.append(t_cross)

    # Cheeky Rooster Feather poking out from under the slightly lifted top flap!
    bm_f = bmesh.new()
    f_pts = [
        Vector((0.0, 0.0, 0.0)),
        Vector((0.022, 0.035, 0.02)),
        Vector((0.030, 0.095, 0.055)),
        Vector((0.012, 0.135, 0.072)),
        Vector((-0.012, 0.105, 0.052)),
        Vector((-0.018, 0.045, 0.022)),
    ]
    bm_f.faces.new([bm_f.verts.new(p) for p in f_pts])
    mf = bpy.data.meshes.new("Rooster_Feather")
    bm_f.to_mesh(mf)
    bm_f.free()
    feather = bpy.data.objects.new("Rooster_Feather", mf)
    bpy.context.collection.objects.link(feather)
    feather.location = (-0.12, -0.02, H + 0.015)
    feather.rotation_euler = (math.radians(15), math.radians(-18), math.radians(32))
    feather.data.materials.append(mat_feather)
    sol = feather.modifiers.new("Sol", 'SOLIDIFY')
    sol.thickness = 0.007
    zc.set_smooth(feather)
    objs.append(feather)

    return objs


def main():
    zc.clear_scene()

    mat_card = zc.make_handpainted_mat("M_Cardboard", "#B58B5B", "#735332", roughness=0.82, z_min=0.0, z_max=0.42, noise_scale=12.0)
    mat_front = zc.make_image_mat("M_RoosterBox_Label", os.path.join(zc.TEX_DIR, "RoosterBox_Front.png"), roughness=0.78)
    mat_dark = zc.make_handpainted_mat("M_Box_InteriorDark", "#1C1612", "#0D0A08", roughness=0.95)
    mat_tape = zc.make_handpainted_mat("M_PackingTape", "#D9B36C", "#9E7838", roughness=0.25)
    mat_feather = zc.make_handpainted_mat("M_Rooster_Feather", "#FF6B1A", "#A8320A", roughness=0.48)
    mat_ftip = zc.make_handpainted_mat("M_Rooster_FeatherTip", "#23272E", "#121418", roughness=0.48)

    objs = []
    objs += build_cardboard_box(mat_card, mat_front, mat_dark)
    objs += build_flaps_tape_feather(mat_card, mat_tape, mat_feather, mat_ftip)

    main_obj, tris = zc.finalize_and_export(
        "Prop_RoosterBox", objs, tri_budget=1500,
        auto_uv_skip=["LabelPanel_1", "LabelPanel_-1"]
    )
    # Camera facing +Y/+X 3/4 so the marker text AND side ventilation holes are both crystal clear!
    zc.render_studio_preview(main_obj, os.path.join(zc.RENDER_DIR, "06_Prop_RoosterBox.png"), cam_dir=(0.95, 1.55, 0.72), zoom=1.18)
    print(f"RESULT_TRIS:Prop_RoosterBox:{tris}")


if __name__ == "__main__":
    main()
