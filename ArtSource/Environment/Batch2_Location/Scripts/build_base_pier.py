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


def build_pier_and_booth():
    zc.clear_scene()

    mat_wood = zc.make_mat("M_Pier_Wood", "#876042", "#4A3220", roughness=0.78, z_min=-1.5, z_max=0.5, noise_scale=6.0)
    mat_wood_dk = zc.make_mat("M_Pier_WoodDark", "#5C402B", "#2E1F15", roughness=0.84, z_min=-2.2, z_max=0.2)
    mat_metal_booth = zc.make_mat("M_Booth_Teal", "#4E6D6E", "#2C3E40", roughness=0.58, metallic=0.35, z_min=0.0, z_max=3.2)
    mat_rust = zc.make_mat("M_Rust_Steel", "#8C462B", "#4A2315", roughness=0.76, metallic=0.42)
    mat_graphite = zc.make_mat("M_Graphite", "#2B3038", "#16191E", roughness=0.62, metallic=0.35)
    mat_orange = zc.make_mat("M_ZAO_Orange", "#FF6B1A", "#B3420D", roughness=0.45, metallic=0.10)
    mat_yellow = zc.make_mat("M_ZAO_Yellow", "#F2C924", "#A88412", roughness=0.45)
    mat_red = zc.make_mat("M_Lever_Red", "#E82E3A", "#8F1820", roughness=0.35)
    mat_warm_glow = zc.make_mat("M_Warm_Lamp", "#FFF1D0", "#FFAE42", roughness=0.15, emission_hex="#FFAE42", emission_strength=3.5)
    mat_win_glow = zc.make_mat("M_Booth_Window", "#FFD27D", "#CC8833", roughness=0.20, emission_hex="#FFAE42", emission_strength=1.8)

    mat_gate_sign = zc.make_img_mat("M_Gate_Sign", "Gate_Sign_ZAO.png", roughness=0.55)
    mat_booth_sign = zc.make_img_mat("M_Booth_Sign", "Booth_Sign.png", roughness=0.52)
    mat_scale_disp = zc.make_img_mat("M_Scale_Display", "Scale_Display.png", roughness=0.25, emission_strength=1.4)
    mat_hazard = zc.make_img_mat("M_Hazard_Stripes", "Hazard_Stripes.png", roughness=0.60)

    objs = []
    uv_skip = []

    # 1. WOODEN PIER DECK (~14 x 10 m, Z=0 top surface) + Piles + Boat Ramp
    # Main structural beams underneath
    for bx in (-6.2, -3.1, 0.0, 3.1, 6.2):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx, 0.0, -0.22))
        b = bpy.context.active_object
        b.scale = (0.28, 9.8, 0.26)
        b.data.materials.append(mat_wood_dk)
        objs.append(b)

    # Stylized uneven pier planks (22 planks across Y from -4.8 to +4.8)
    for i in range(22):
        py = -4.75 + i * 0.452
        dz = 0.012 * math.sin(i * 1.7)
        tilt = math.radians(0.6 * math.cos(i * 2.1))
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, py, -0.055 + dz))
        plank = bpy.context.active_object
        plank.scale = (14.0, 0.40, 0.11)
        plank.rotation_euler = (tilt, 0.0, 0.0)
        plank.data.materials.append(mat_wood if i % 3 != 0 else mat_wood_dk)
        zc.add_bevel(plank, width=0.018, segments=1)
        objs.append(plank)

    # 16 Heavy wooden support piles going into the swamp water
    for px in (-6.5, -2.2, 2.2, 6.5):
        for py in (-4.4, -1.5, 1.5, 4.4):
            h_above = 0.72 if abs(px) > 6.0 or py > 4.0 else 0.02
            total_h = 2.2 + h_above
            bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.21, depth=total_h, location=(px, py, h_above - total_h * 0.5))
            pile = bpy.context.active_object
            pile.data.materials.append(mat_wood_dk)
            zc.set_smooth(pile)
            objs.append(pile)

    # Boat boarding gangway / ramp jutting forward (+Y from 4.9 to 7.6)
    for i in range(6):
        ry = 5.15 + i * 0.44
        rz = -0.06 - i * 0.045
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, ry, rz))
        rp = bpy.context.active_object
        rp.scale = (2.8, 0.38, 0.10)
        rp.data.materials.append(mat_wood)
        zc.add_bevel(rp, width=0.015, segments=1)
        objs.append(rp)

    for rx in (-1.3, 1.3):
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.16, depth=2.6, location=(rx, 7.5, -0.7))
        rpile = bpy.context.active_object
        rpile.data.materials.append(mat_wood_dk)
        zc.set_smooth(rpile)
        objs.append(rpile)

    # Yellow-black hazard stripe curb along front pier edge (+Y = 4.92)
    for hx in (-4.4, 4.4):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(hx, 4.92, 0.06))
        curb = bpy.context.active_object
        curb.scale = (5.0, 0.24, 0.14)
        curb.data.materials.append(mat_yellow)
        zc.add_bevel(curb, width=0.015, segments=1)
        objs.append(curb)

        hq = zc.make_sign_quad(f"Hazard_{hx}", 4.9, 0.13, (hx, 5.045, 0.06), (0, 0, 0), mat_hazard)
        objs.append(hq)
        uv_skip.append(hq.name)

    # 2. DISPATCHER BOOTH "БУДКА-1" (X=-3.8, Y=-1.0, slightly tilted for Sea of Thieves charm!)
    bx, by = -3.8, -1.0
    tilt_y = math.radians(-1.6)
    # Main steel cabin
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx, by, 1.45))
    cabin = bpy.context.active_object
    cabin.scale = (3.4, 2.8, 2.9)
    cabin.rotation_euler = (0.0, tilt_y, math.radians(4.0))
    cabin.data.materials.append(mat_metal_booth)
    zc.add_bevel(cabin, width=0.05, segments=1)
    objs.append(cabin)

    # Slanted corrugated rusty roof overhanging front
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx, by + 0.25, 3.05))
    roof = bpy.context.active_object
    roof.scale = (3.95, 3.65, 0.18)
    roof.rotation_euler = (math.radians(-8.0), tilt_y, math.radians(4.0))
    roof.data.materials.append(mat_rust)
    zc.add_bevel(roof, width=0.03, segments=1)
    objs.append(roof)

    # Service window (glowing warm inside) + counter ledge on front (+Y)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx + 0.05, by + 1.41, 1.55))
    win_frame = bpy.context.active_object
    win_frame.scale = (1.75, 0.12, 1.15)
    win_frame.rotation_euler = (0, tilt_y, math.radians(4.0))
    win_frame.data.materials.append(mat_graphite)
    zc.add_bevel(win_frame, width=0.02, segments=1)
    objs.append(win_frame)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx + 0.05, by + 1.44, 1.55))
    win_glass = bpy.context.active_object
    win_glass.scale = (1.52, 0.08, 0.92)
    win_glass.rotation_euler = (0, tilt_y, math.radians(4.0))
    win_glass.data.materials.append(mat_win_glow)
    objs.append(win_glass)

    # Wooden counter shelf under window
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx + 0.07, by + 1.62, 0.96))
    ledge = bpy.context.active_object
    ledge.scale = (1.95, 0.42, 0.09)
    ledge.rotation_euler = (0, tilt_y, math.radians(4.0))
    ledge.data.materials.append(mat_wood)
    zc.add_bevel(ledge, width=0.015, segments=1)
    objs.append(ledge)

    # Booth Sign "БУДКА-1 / МАГАЗИН ЗАО-СНАБ" above awning
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(bx + 0.10, by + 1.52, 2.58))
    bs_back = bpy.context.active_object
    bs_back.scale = (3.1, 0.10, 0.72)
    bs_back.rotation_euler = (0, tilt_y, math.radians(4.0))
    bs_back.data.materials.append(mat_graphite)
    objs.append(bs_back)

    bs_q = zc.make_sign_quad("Booth_Sign_Q", 3.0, 0.66, (bx + 0.11, by + 1.58, 2.58), (0, tilt_y, math.radians(4.0)), mat_booth_sign)
    objs.append(bs_q)
    uv_skip.append(bs_q.name)

    # RED SHIFT-START LEVER BOX on right side of booth (+X wall)
    lx, ly, lz = bx + 1.76, by + 0.55, 1.35
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(lx, ly, lz))
    lbox = bpy.context.active_object
    lbox.scale = (0.18, 0.44, 0.62)
    lbox.data.materials.append(mat_yellow)
    zc.add_bevel(lbox, width=0.02, segments=1)
    objs.append(lbox)

    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.032, depth=0.45, location=(lx + 0.18, ly, lz + 0.12), rotation=(0, math.radians(52), 0))
    larm = bpy.context.active_object
    larm.data.materials.append(mat_graphite)
    objs.append(larm)

    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.085, location=(lx + 0.34, ly, lz + 0.25))
    lknob = bpy.context.active_object
    lknob.data.materials.append(mat_red)
    zc.set_smooth(lknob)
    objs.append(lknob)

    # 3. INDUSTRIAL QUOTA SCALE BUNKER (X=+3.6, Y=+0.6)
    sx, sy = 3.6, 0.6
    # Heavy steel weighing platform
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(sx, sy, 0.12))
    plat = bpy.context.active_object
    plat.scale = (2.8, 2.5, 0.24)
    plat.data.materials.append(mat_graphite)
    zc.add_bevel(plat, width=0.04, segments=1)
    objs.append(plat)

    # Orange ZAO perimeter bumper frame
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(sx, sy, 0.08))
    pframe = bpy.context.active_object
    pframe.scale = (3.02, 2.72, 0.16)
    pframe.data.materials.append(mat_orange)
    zc.add_bevel(pframe, width=0.03, segments=1)
    objs.append(pframe)

    # Scale Hopper / Display Tower behind platform
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(sx, sy - 1.55, 1.35))
    tower = bpy.context.active_object
    tower.scale = (2.2, 0.85, 2.6)
    tower.data.materials.append(mat_orange)
    zc.add_bevel(tower, width=0.06, segments=1)
    objs.append(tower)

    # Big CRT Quota Display Hood & Screen
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(sx, sy - 1.05, 1.95))
    hood = bpy.context.active_object
    hood.scale = (1.95, 0.35, 1.05)
    hood.data.materials.append(mat_graphite)
    zc.add_bevel(hood, width=0.03, segments=1)
    objs.append(hood)

    sd_q = zc.make_sign_quad("Scale_Disp_Q", 1.75, 0.86, (sx, sy - 0.865, 1.95), (0, 0, 0), mat_scale_disp)
    objs.append(sd_q)
    uv_skip.append(sd_q.name)

    # 4. GATE ARCH WITH SIGN "ЗАО «ПОСЛЕДНИЙ УЛОВ»" (rear of pier Y=-4.3)
    gy = -4.3
    for gx in (-3.6, 3.6):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(gx, gy, 2.4))
        col = bpy.context.active_object
        col.scale = (0.42, 0.42, 4.8)
        col.data.materials.append(mat_rust)
        zc.add_bevel(col, width=0.03, segments=1)
        objs.append(col)

    # Overhead truss beam
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, gy, 4.65))
    beam = bpy.context.active_object
    beam.scale = (7.8, 0.45, 0.36)
    beam.data.materials.append(mat_graphite)
    zc.add_bevel(beam, width=0.03, segments=1)
    objs.append(beam)

    # Huge Gate Sign Board
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, gy + 0.22, 4.65))
    gs_b = bpy.context.active_object
    gs_b.scale = (6.4, 0.16, 1.45)
    gs_b.data.materials.append(mat_graphite)
    zc.add_bevel(gs_b, width=0.03, segments=1)
    objs.append(gs_b)

    gs_q = zc.make_sign_quad("Gate_Sign_Q", 6.2, 1.32, (0.0, gy + 0.31, 4.65), (0, 0, 0), mat_gate_sign)
    objs.append(gs_q)
    uv_skip.append(gs_q.name)

    # Welded-shut chainlink/bar gate doors below arch
    for gx in (-1.7, 1.7):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(gx, gy, 1.45))
        gframe = bpy.context.active_object
        gframe.scale = (3.1, 0.12, 2.7)
        gframe.data.materials.append(mat_rust)
        objs.append(gframe)

    # 5. LAMP POST WITH SOVIET MEGAPHONE HORN (X=+5.7, Y=+3.7)
    px, py = 5.7, 3.7
    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.11, depth=5.2, location=(px, py, 2.6))
    pole = bpy.context.active_object
    pole.data.materials.append(mat_graphite)
    zc.set_smooth(pole)
    objs.append(pole)

    # Lamp arm + warm glowing lantern
    bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.045, depth=1.1, location=(px - 0.45, py, 4.95), rotation=(0, math.radians(72), 0))
    larm2 = bpy.context.active_object
    larm2.data.materials.append(mat_graphite)
    objs.append(larm2)

    bpy.ops.mesh.primitive_cone_add(vertices=12, radius1=0.34, radius2=0.10, depth=0.22, location=(px - 0.95, py, 4.92))
    shade = bpy.context.active_object
    shade.data.materials.append(mat_orange)
    zc.set_smooth(shade)
    objs.append(shade)

    bpy.ops.mesh.primitive_uv_sphere_add(segments=10, ring_count=8, radius=0.16, location=(px - 0.95, py, 4.76))
    bulb = bpy.context.active_object
    bulb.data.materials.append(mat_warm_glow)
    zc.set_smooth(bulb)
    objs.append(bulb)

    # Soviet Megaphone Horn (рупор громкоговорителя Зинаиды!)
    bpy.ops.mesh.primitive_cone_add(vertices=14, radius1=0.30, radius2=0.07, depth=0.58,
        location=(px - 0.28, py + 0.18, 4.15),
        rotation=(math.radians(75), 0, math.radians(38)))
    horn = bpy.context.active_object
    horn.data.materials.append(mat_metal_booth)
    zc.set_smooth(horn)
    objs.append(horn)

    main_obj, tris = zc.finalize_and_export("Base_PierAndBooth", objs, tri_budget=12000, uv_skip=uv_skip)
    zc.render_preview(main_obj, "01_Base_PierAndBooth.png", cam_dir=(1.15, 1.55, 0.85), zoom=1.12)


if __name__ == "__main__":
    build_pier_and_booth()
