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


def build_dock_bridge():
    """Modular wooden swamp dock bridge segment (4 x 2 m), pivot at center Z=0."""
    zc.clear_scene()
    mat_wood = zc.make_mat("M_Dock_Wood", "#8C6343", "#4F3623", roughness=0.78)
    mat_wood_dk = zc.make_mat("M_Dock_Dark", "#593E2A", "#2C1E14", roughness=0.84)
    mat_rope = zc.make_mat("M_Rope", "#B89B6A", "#6E5835", roughness=0.88)

    objs = []
    # Side stringers
    for sx in (-0.82, 0.82):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(sx, 0.0, -0.14))
        st = bpy.context.active_object
        st.scale = (0.16, 4.0, 0.18)
        st.data.materials.append(mat_wood_dk)
        objs.append(st)

    # 10 rustic slightly uneven planks across 4m length
    for i in range(10):
        py = -1.80 + i * 0.40
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, py, -0.04 + 0.008 * math.sin(i * 1.9)))
        p = bpy.context.active_object
        p.scale = (2.05, 0.34, 0.085)
        p.rotation_euler = (math.radians(1.1 * math.cos(i)), math.radians(0.8 * math.sin(i)), math.radians(1.2 * math.sin(i * 2.3)))
        p.data.materials.append(mat_wood if i % 3 != 0 else mat_wood_dk)
        zc.add_bevel(p, width=0.015, segments=1)
        objs.append(p)

    # 4 corner piles + rope handrail on left side
    for sx in (-0.98, 0.98):
        for sy in (-1.75, 1.75):
            h_top = 0.95 if sx < 0 else 0.18
            bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.11, depth=1.6 + h_top, location=(sx, sy, h_top - (1.6 + h_top) * 0.5))
            post = bpy.context.active_object
            post.data.materials.append(mat_wood_dk)
            zc.set_smooth(post)
            objs.append(post)

    # Sagging rope handrail along left posts
    rope_pts = [(-0.98, -1.75, 0.82), (-0.98, -0.60, 0.68), (-0.98, 0.60, 0.68), (-0.98, 1.75, 0.82)]
    objs.append(zc.make_curve_tube("Rope_Rail", rope_pts, 0.032, 0.032, mat_rope, res_u=4, bevel_res=1))

    main_obj, _ = zc.finalize_and_export("Prop_DockBridge", objs, tri_budget=4000)
    zc.render_preview(main_obj, "02_Prop_DockBridge.png", cam_dir=(1.45, 1.25, 0.85), zoom=1.15)


def build_flooded_garage():
    """Flooded Soviet corrugated metal garage 'rakushka' with crooked ajar door & rust."""
    zc.clear_scene()
    mat_galv = zc.make_mat("M_Garage_Metal", "#6A7C7E", "#384547", roughness=0.58, metallic=0.48, z_min=0.0, z_max=2.6)
    mat_rust = zc.make_mat("M_Garage_Rust", "#8C462B", "#4A2315", roughness=0.78, metallic=0.35)
    mat_dark = zc.make_mat("M_Garage_Inside", "#1A1E22", "#0C0E10", roughness=0.92)
    mat_orange = zc.make_mat("M_Garage_Stripe", "#FF6B1A", "#A83E0A", roughness=0.55)

    objs = []
    # Main tilted box shell (4.0 x 3.0 x 2.4 m, slightly sunken & tilted!)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.0, 1.15))
    body = bpy.context.active_object
    body.scale = (3.2, 4.2, 2.3)
    body.rotation_euler = (math.radians(2.0), math.radians(-3.5), 0.0)
    body.data.materials.append(mat_galv)
    zc.add_bevel(body, width=0.06, segments=1)
    objs.append(body)

    # Dark interior recessed doorway (+Y)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 2.11, 1.05))
    door_hole = bpy.context.active_object
    door_hole.scale = (2.4, 0.08, 1.95)
    door_hole.rotation_euler = (math.radians(2.0), math.radians(-3.5), 0.0)
    door_hole.data.materials.append(mat_dark)
    objs.append(door_hole)

    # Corrugated vertical ribs on left & right walls
    for side in (-1, 1):
        for i in range(8):
            ry = -1.75 + i * 0.50
            bpy.ops.mesh.primitive_cube_add(size=1.0, location=(side * 1.62, ry, 1.15))
            rib = bpy.context.active_object
            rib.scale = (0.06, 0.14, 2.15)
            rib.rotation_euler = (math.radians(2.0), math.radians(-3.5), 0.0)
            rib.data.materials.append(mat_rust if i % 3 == 0 else mat_galv)
            objs.append(rib)

    # Slanted overhanging gable/shed roof
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.0, 2.42))
    roof = bpy.context.active_object
    roof.scale = (3.55, 4.55, 0.22)
    roof.rotation_euler = (math.radians(4.0), math.radians(-6.5), 0.0)
    roof.data.materials.append(mat_rust)
    zc.add_bevel(roof, width=0.05, segments=1)
    objs.append(roof)

    # Two heavy double doors — left half-open crooked, right ajar!
    # Left door leaf swung open
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-1.42, 2.65, 1.02))
    d_l = bpy.context.active_object
    d_l.scale = (1.18, 0.09, 1.95)
    d_l.rotation_euler = (math.radians(5.0), math.radians(-2.0), math.radians(-58.0))
    d_l.data.materials.append(mat_galv)
    zc.add_bevel(d_l, width=0.02, segments=1)
    objs.append(d_l)

    # Right door leaf slightly ajar + rusty number plate
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.72, 2.24, 1.04))
    d_r = bpy.context.active_object
    d_r.scale = (1.18, 0.09, 1.95)
    d_r.rotation_euler = (math.radians(2.0), math.radians(-4.5), math.radians(16.0))
    d_r.data.materials.append(mat_rust)
    zc.add_bevel(d_r, width=0.02, segments=1)
    objs.append(d_r)

    # Orange stencil stripe across front header
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 2.13, 2.12))
    hdr = bpy.context.active_object
    hdr.scale = (2.8, 0.08, 0.20)
    hdr.rotation_euler = (math.radians(2.0), math.radians(-3.5), 0.0)
    hdr.data.materials.append(mat_orange)
    objs.append(hdr)

    main_obj, _ = zc.finalize_and_export("Prop_FloodedGarage", objs, tri_budget=4000)
    zc.render_preview(main_obj, "03_Prop_FloodedGarage.png", cam_dir=(1.30, 1.55, 0.72), zoom=1.15)


def build_rusty_barge():
    """Rusty accounting barge (~6 x 2.6 m) with sunken safe, folders & warm beacon lamp."""
    zc.clear_scene()
    mat_rust = zc.make_mat("M_Barge_Rust", "#8C462B", "#4A2214", roughness=0.78, metallic=0.45)
    mat_steel = zc.make_mat("M_Barge_Steel", "#4B565E", "#262C32", roughness=0.58, metallic=0.62)
    mat_safe = zc.make_mat("M_Safe_Green", "#3D544A", "#21302A", roughness=0.48, metallic=0.55)
    mat_brass = zc.make_mat("M_Brass", "#E0B43E", "#8A6518", roughness=0.25, metallic=0.85)
    mat_yellow = zc.make_mat("M_Folder_Yellow", "#F2C924", "#B38E12", roughness=0.62)
    mat_glow = zc.make_mat("M_Beacon_Glow", "#FFF1D0", "#FFAE42", roughness=0.15, emission_hex="#FFAE42", emission_strength=3.5)

    objs = []
    # Sloped boxy barge hull
    bm = bmesh.new()
    stations = [
        (-2.9, 1.25, 0.95, -0.35, 0.55),
        (-2.1, 1.32, 1.15, -0.45, 0.52),
        ( 0.0, 1.34, 1.18, -0.48, 0.50),
        ( 2.1, 1.30, 1.12, -0.45, 0.54),
        ( 2.9, 1.18, 0.90, -0.25, 0.62),
    ]
    rings = []
    for y, wt, wb, zb, zt in stations:
        pts = [Vector((-wt, y, zt)), Vector((-wb, y, zb)), Vector((wb, y, zb)), Vector((wt, y, zt))]
        rings.append([bm.verts.new(p) for p in pts])
    for i in range(len(rings) - 1):
        for j in range(3):
            bm.faces.new((rings[i][j], rings[i+1][j], rings[i+1][j+1], rings[i][j+1]))
    bm.faces.new(rings[0])
    bm.faces.new(list(reversed(rings[-1])))
    m = bpy.data.meshes.new("BargeHull")
    bm.to_mesh(m)
    bm.free()
    hull = bpy.data.objects.new("BargeHull", m)
    bpy.context.collection.objects.link(hull)
    hull.data.materials.append(mat_rust)
    sol = hull.modifiers.new("Sol", 'SOLIDIFY')
    sol.thickness = 0.09
    zc.add_bevel(hull, width=0.03, segments=1)
    objs.append(hull)

    # Deck cargo hold floor
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.0, -0.10))
    deck = bpy.context.active_object
    deck.scale = (2.15, 4.6, 0.12)
    deck.data.materials.append(mat_steel)
    objs.append(deck)

    # Heavy Soviet Accounting Safe sitting crooked in the barge hold!
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-0.15, -0.35, 0.68))
    safe = bpy.context.active_object
    safe.scale = (1.15, 1.05, 1.45)
    safe.rotation_euler = (math.radians(4.0), math.radians(-6.0), math.radians(18.0))
    safe.data.materials.append(mat_safe)
    zc.add_bevel(safe, width=0.05, segments=2)
    zc.set_smooth(safe)
    objs.append(safe)

    # Safe combination wheel
    bpy.ops.mesh.primitive_torus_add(major_segments=14, minor_segments=6, major_radius=0.18, minor_radius=0.032,
        location=(0.15, 0.18, 0.72), rotation=(math.radians(90), 0, math.radians(18)))
    wheel = bpy.context.active_object
    wheel.data.materials.append(mat_brass)
    zc.set_smooth(wheel)
    objs.append(wheel)

    # Stack of yellow accounting folders next to safe
    for k in range(4):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.68, 0.45, 0.02 + k * 0.09))
        fld = bpy.context.active_object
        fld.scale = (0.45, 0.58, 0.075)
        fld.rotation_euler = (0, 0, math.radians(k * 14 - 12))
        fld.data.materials.append(mat_yellow)
        zc.add_bevel(fld, width=0.008, segments=1)
        objs.append(fld)

    # Beacon Lamp Post on barge bow
    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.055, depth=1.9, location=(0.0, 2.35, 1.35))
    post = bpy.context.active_object
    post.data.materials.append(mat_steel)
    objs.append(post)

    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.22, location=(0.0, 2.35, 2.38))
    lamp = bpy.context.active_object
    lamp.data.materials.append(mat_glow)
    zc.set_smooth(lamp)
    objs.append(lamp)

    main_obj, _ = zc.finalize_and_export("Prop_RustyBarge", objs, tri_budget=4000)
    zc.render_preview(main_obj, "04_Prop_RustyBarge.png", cam_dir=(1.45, 1.30, 0.78), zoom=1.15)


def build_swamp_tree_and_reeds():
    """Stylized gnarly swamp deadwood tree/snag + stylized clump of cattail reeds."""
    zc.clear_scene()
    mat_bark = zc.make_mat("M_Swamp_Bark", "#5E4B3B", "#2C231C", roughness=0.88, z_min=0.0, z_max=3.8)
    mat_moss = zc.make_mat("M_Swamp_Moss", "#4E6B48", "#273B26", roughness=0.82, z_min=0.0, z_max=4.0)
    mat_reed = zc.make_mat("M_Reed_Green", "#657A42", "#2D3B1E", roughness=0.72)
    mat_cattail = zc.make_mat("M_Cattail_Brown", "#542E1B", "#2B160C", roughness=0.85)

    objs = []
    # Main gnarly curved trunk
    trunk_pts = [(0.0, 0.0, 0.0), (0.18, 0.12, 1.1), (-0.25, 0.20, 2.3), (-0.55, 0.10, 3.3), (-0.30, -0.05, 4.0)]
    objs.append(zc.make_curve_tube("Trunk", trunk_pts, 0.34, 0.09, mat_bark, res_u=4, bevel_res=2))

    # 3 twisted branches
    b1 = [(-0.12, 0.18, 1.9), (0.45, 0.35, 2.5), (0.95, 0.42, 2.85)]
    b2 = [(-0.35, 0.16, 2.7), (-0.95, -0.15, 3.15), (-1.35, -0.30, 3.35)]
    b3 = [(-0.42, 0.12, 3.1), (0.05, -0.45, 3.65), (0.35, -0.75, 3.9)]
    for i, bp in enumerate((b1, b2, b3)):
        objs.append(zc.make_curve_tube(f"Branch_{i}", bp, 0.14, 0.035, mat_bark, res_u=3, bevel_res=1))

    # Stylized sculptural moss/foliage canopy puffs (Dredge/Fortnite planar style!)
    for cx, cy, cz, rad in [(-0.35, 0.0, 4.15, 0.72), (0.95, 0.42, 2.95, 0.56), (-1.30, -0.25, 3.45, 0.52), (0.35, -0.70, 3.95, 0.48)]:
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=rad, location=(cx, cy, cz))
        can = bpy.context.active_object
        can.scale = (1.25, 1.15, 0.68)
        can.data.materials.append(mat_moss)
        objs.append(can)

    # Clump of 9 stylized cattail reeds around the roots!
    for i in range(9):
        ang = i * (2 * math.pi / 9) + 0.3
        dist = 0.65 + 0.35 * (i % 3)
        rx = math.cos(ang) * dist
        ry = math.sin(ang) * dist
        h = 1.35 + 0.45 * ((i * 7) % 3) / 2.0
        lean_x = math.cos(ang) * 0.25
        lean_y = math.sin(ang) * 0.25
        pts = [(rx, ry, 0.0), (rx + lean_x * 0.4, ry + lean_y * 0.4, h * 0.55), (rx + lean_x, ry + lean_y, h)]
        objs.append(zc.make_curve_tube(f"Reed_{i}", pts, 0.026, 0.012, mat_reed, res_u=2, bevel_res=1))
        if i % 2 == 0:
            bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.042, depth=0.24, location=(rx + lean_x * 0.85, ry + lean_y * 0.85, h * 0.85))
            ct = bpy.context.active_object
            ct.data.materials.append(mat_cattail)
            zc.set_smooth(ct)
            objs.append(ct)

    main_obj, _ = zc.finalize_and_export("Prop_SwampTreeAndReeds", objs, tri_budget=4000)
    zc.render_preview(main_obj, "05_Prop_SwampTreeAndReeds.png", cam_dir=(1.45, 1.35, 0.65), zoom=1.18)


def build_fishing_rod():
    """Stylized Soviet spinning rod 'Dedovskiy Kompozit' (~2.1m), pivot at handle grip (0,0,0), pointing +Y."""
    zc.clear_scene()
    mat_cork = zc.make_mat("M_Rod_Cork", "#B88B5A", "#6E4D2C", roughness=0.82)
    mat_blank = zc.make_mat("M_Rod_Fiberglass", "#3E5248", "#1F2B26", roughness=0.35, metallic=0.15)
    mat_orange = zc.make_mat("M_Rod_TipOrange", "#FF6B1A", "#B8430D", roughness=0.32)
    mat_metal = zc.make_mat("M_Reel_Metal", "#9AA8B2", "#47525C", roughness=0.28, metallic=0.85)
    mat_red = zc.make_mat("M_Float_Red", "#E82E3A", "#8F1820", roughness=0.25)
    mat_white = zc.make_mat("M_Float_White", "#EFECE6", "#B8B4AC", roughness=0.30)

    objs = []
    # Cork grip handle (Y from -0.22 to +0.26)
    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.024, depth=0.48, location=(0.0, 0.02, 0.0), rotation=(math.radians(90), 0, 0))
    grip = bpy.context.active_object
    grip.data.materials.append(mat_cork)
    zc.add_bevel(grip, width=0.006, segments=1)
    zc.set_smooth(grip)
    objs.append(grip)

    # Reel seat metal bands
    for ry in (-0.04, 0.14):
        bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.028, depth=0.035, location=(0.0, ry, 0.0), rotation=(math.radians(90), 0, 0))
        band = bpy.context.active_object
        band.data.materials.append(mat_metal)
        zc.set_smooth(band)
        objs.append(band)

    # Slightly gracefully arched fiberglass rod shaft (+Y from 0.24 to 2.05)
    rod_pts = [(0.0, 0.24, 0.0), (0.0, 0.85, 0.01), (0.0, 1.45, -0.02), (0.0, 1.82, -0.08)]
    objs.append(zc.make_curve_tube("Rod_Blank", rod_pts, 0.016, 0.007, mat_blank, res_u=4, bevel_res=1))

    # Bright signal-orange tip section (1.80 to 2.12)
    tip_pts = [(0.0, 1.80, -0.08), (0.0, 1.98, -0.14), (0.0, 2.12, -0.22)]
    objs.append(zc.make_curve_tube("Rod_Tip", tip_pts, 0.007, 0.004, mat_orange, res_u=3, bevel_res=1))

    # 5 Line Guide Rings underneath the rod
    for gy, gz, gr in [(0.60, 0.005, 0.026), (1.00, 0.00, 0.022), (1.38, -0.02, 0.018), (1.72, -0.065, 0.015), (2.08, -0.20, 0.012)]:
        bpy.ops.mesh.primitive_torus_add(major_segments=12, minor_segments=6, major_radius=gr, minor_radius=0.004,
            location=(0.0, gy, gz - gr - 0.01), rotation=(math.radians(90), 0, 0))
        ring = bpy.context.active_object
        ring.data.materials.append(mat_metal)
        zc.set_smooth(ring)
        objs.append(ring)

    # Chunky stylized spinning reel underneath handle
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 0.06, -0.055))
    r_stem = bpy.context.active_object
    r_stem.scale = (0.024, 0.055, 0.09)
    r_stem.data.materials.append(mat_metal)
    objs.append(r_stem)

    bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.052, depth=0.075, location=(0.0, 0.06, -0.12), rotation=(math.radians(90), 0, 0))
    spool = bpy.context.active_object
    spool.data.materials.append(mat_orange)
    zc.add_bevel(spool, width=0.008, segments=1)
    zc.set_smooth(spool)
    objs.append(spool)

    # Reel crank handle
    bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.008, depth=0.075, location=(0.045, 0.06, -0.12), rotation=(0, math.radians(90), 0))
    crank = bpy.context.active_object
    crank.data.materials.append(mat_metal)
    objs.append(crank)

    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.016, depth=0.045, location=(0.085, 0.06, -0.155))
    cknob = bpy.context.active_object
    cknob.data.materials.append(mat_cork)
    zc.set_smooth(cknob)
    objs.append(cknob)

    # Classic Red-White Bobber dangling from tip!
    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.036, location=(0.0, 2.12, -0.44))
    bob_top = bpy.context.active_object
    bob_top.scale = (0.85, 0.85, 1.35)
    bob_top.data.materials.append(mat_red)
    zc.set_smooth(bob_top)
    objs.append(bob_top)

    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.034, location=(0.0, 2.12, -0.47))
    bob_bot = bpy.context.active_object
    bob_bot.scale = (0.82, 0.82, 1.15)
    bob_bot.data.materials.append(mat_white)
    zc.set_smooth(bob_bot)
    objs.append(bob_bot)

    main_obj, _ = zc.finalize_and_export("Prop_FishingRod", objs, tri_budget=4000)
    zc.render_preview(main_obj, "06_Prop_FishingRod.png", cam_dir=(1.65, 0.65, 0.45), zoom=1.18)


if __name__ == "__main__":
    build_dock_bridge()
    build_flooded_garage()
    build_rusty_barge()
    build_swamp_tree_and_reeds()
    build_fishing_rod()
