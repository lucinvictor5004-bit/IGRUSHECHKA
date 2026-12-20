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


def build_hull(mat_hull, mat_hull_inner, mat_gunwale, mat_stripe):
    """Build stylized Kazanka-M aluminum hull with realistic chine, raised bow, slight dents, and stern sponsons (buli)."""
    # Longitudinal stations: (y, half_beam_top, half_beam_chine, z_keel, z_chine, z_gunwale)
    stations = [
        (-2.38, 0.86, 0.72, -0.20, -0.10, 0.42),  # transom
        (-1.80, 0.94, 0.80, -0.23, -0.12, 0.43),
        (-1.10, 1.01, 0.86, -0.25, -0.13, 0.44),
        (-0.30, 1.04, 0.88, -0.26, -0.14, 0.45),  # max beam
        ( 0.50, 0.98, 0.80, -0.25, -0.13, 0.47),
        ( 1.20, 0.80, 0.60, -0.22, -0.10, 0.50),
        ( 1.75, 0.50, 0.32, -0.16, -0.05, 0.54),
        ( 2.18, 0.20, 0.10, -0.06,  0.04, 0.58),
        ( 2.40, 0.02, 0.01,  0.14,  0.20, 0.62),  # bow tip
    ]

    bm = bmesh.new()
    rings = []
    # Cross-section profile points (left gunwale -> left chine -> keel -> right chine -> right gunwale)
    for idx, (y, hb_top, hb_ch, z_k, z_c, z_g) in enumerate(stations):
        # Slight hand-crafted asymmetry / hull dent (Sea of Thieves style)
        dent_l = -0.022 if idx in (3, 4) else (0.012 if idx == 2 else 0.0)
        dent_r = -0.028 if idx in (4, 5) else 0.0
        pts = [
            Vector((-hb_top + dent_l, y, z_g)),
            Vector((-hb_top * 0.96 + dent_l * 0.8, y, (z_g + z_c) * 0.52)),
            Vector((-hb_ch + dent_l * 0.4, y, z_c)),
            Vector((-hb_ch * 0.48, y, (z_c + z_k) * 0.54)),
            Vector((0.0, y, z_k)),
            Vector((hb_ch * 0.48, y, (z_c + z_k) * 0.54)),
            Vector((hb_ch + dent_r * 0.4, y, z_c)),
            Vector((hb_top * 0.96 + dent_r * 0.8, y, (z_g + z_c) * 0.52)),
            Vector((hb_top + dent_r, y, z_g)),
        ]
        ring = [bm.verts.new(p) for p in pts]
        rings.append(ring)

    # Skin hull sides & bottom
    for i in range(len(rings) - 1):
        r0, r1 = rings[i], rings[i + 1]
        for j in range(len(r0) - 1):
            f = bm.faces.new((r0[j], r1[j], r1[j + 1], r0[j + 1]))
            # Orange ZAO stripe on upper side band (j==0 and j==7)
            if j in (0, 7) and 1 <= i <= 6:
                f.material_index = 2
            else:
                f.material_index = 0

    # Transom cap (back wall at i=0)
    bm.faces.new(rings[0])

    # Bow tip cap
    bm.faces.new(list(reversed(rings[-1])))

    mesh = bpy.data.meshes.new("Hull_Mesh")
    bm.to_mesh(mesh)
    bm.free()

    hull = bpy.data.objects.new("Boat_Hull", mesh)
    bpy.context.collection.objects.link(hull)
    hull.data.materials.append(mat_hull)       # 0
    hull.data.materials.append(mat_hull_inner) # 1
    hull.data.materials.append(mat_stripe)     # 2

    # Solidify for thick stylized aluminum hull walls
    sol = hull.modifiers.new("Solidify", 'SOLIDIFY')
    sol.thickness = 0.045
    sol.offset = 1.0
    sol.material_offset = 1
    zc.set_smooth(hull)

    # Side sponsons (signature "buli" of Kazanka-M)
    objs = [hull]
    for side in (-1, 1):
        bm_b = bmesh.new()
        b_stations = [
            (-2.34, 0.02, 0.12, 0.28),
            (-2.15, 0.14, 0.10, 0.34),
            (-1.55, 0.15, 0.08, 0.35),
            (-0.95, 0.10, 0.08, 0.33),
            (-0.55, 0.01, 0.14, 0.26),
        ]
        brings = []
        for by, bw, bz0, bz1 in b_stations:
            # Keep buli strictly outside the hull skin so nothing pokes inside cockpit
            bx_base = 0.99 if by > -1.7 else 0.92
            p0 = Vector((side * bx_base, by, bz0))
            p1 = Vector((side * (bx_base + bw), by, (bz0 + bz1) * 0.45))
            p2 = Vector((side * (bx_base + bw * 0.85), by, bz1))
            p3 = Vector((side * (bx_base + 0.01), by, bz1 + 0.02))
            brings.append([bm_b.verts.new(p) for p in (p0, p1, p2, p3)])
        for i in range(len(brings) - 1):
            for j in range(4):
                jn = (j + 1) % 4
                bm_b.faces.new((brings[i][j], brings[i + 1][j], brings[i + 1][jn], brings[i][jn]))
        bm_b.faces.new(brings[0])
        bm_b.faces.new(list(reversed(brings[-1])))
        m_b = bpy.data.meshes.new(f"Buli_{side}")
        bm_b.to_mesh(m_b)
        bm_b.free()
        ob_b = bpy.data.objects.new(f"Buli_{side}", m_b)
        bpy.context.collection.objects.link(ob_b)
        ob_b.data.materials.append(mat_hull)
        zc.add_bevel(ob_b, width=0.015, segments=1)
        zc.set_smooth(ob_b)
        objs.append(ob_b)

    # Gunwale rail (привальный брус) along both upper edges
    for side in (-1, 1):
        curve_data = bpy.data.curves.new(f"Gunwale_{side}", 'CURVE')
        curve_data.dimensions = '3D'
        curve_data.bevel_depth = 0.032
        curve_data.bevel_resolution = 2
        spline = curve_data.splines.new('POLY')
        spline.points.add(len(stations) - 1)
        for i, (y, hb_top, _, _, _, z_g) in enumerate(stations):
            spline.points[i].co = (side * (hb_top + 0.015), y, z_g + 0.01, 1.0)
        g_obj = bpy.data.objects.new(f"Gunwale_{side}", curve_data)
        bpy.context.collection.objects.link(g_obj)
        bpy.context.view_layer.objects.active = g_obj
        bpy.ops.object.select_all(action='DESELECT')
        g_obj.select_set(True)
        bpy.ops.object.convert(target='MESH')
        g_obj.data.materials.append(mat_gunwale)
        zc.set_smooth(g_obj)
        objs.append(g_obj)

    # Closed Bow Deck (носовая палуба)
    bm_d = bmesh.new()
    deck_pts = [
        Vector((-0.80, 1.20, 0.48)),
        Vector((-0.50, 1.75, 0.52)),
        Vector((-0.20, 2.18, 0.56)),
        Vector((0.0, 2.38, 0.59)),
        Vector((0.20, 2.18, 0.56)),
        Vector((0.50, 1.75, 0.52)),
        Vector((0.80, 1.20, 0.48)),
    ]
    d_verts = [bm_d.verts.new(p) for p in deck_pts]
    bm_d.faces.new(d_verts)
    m_d = bpy.data.meshes.new("BowDeck")
    bm_d.to_mesh(m_d)
    bm_d.free()
    deck = bpy.data.objects.new("BowDeck", m_d)
    bpy.context.collection.objects.link(deck)
    deck.data.materials.append(mat_hull)
    sol_d = deck.modifiers.new("Sol", 'SOLIDIFY')
    sol_d.thickness = 0.035
    zc.add_bevel(deck, width=0.01, segments=1)
    objs.append(deck)

    return objs


def build_interior(mat_wood, mat_metal, mat_rust):
    objs = []
    # Transverse floor ribs (рёбра жёсткости / шпангоуты)
    for ry, rw in [(-1.8, 1.40), (-1.2, 1.56), (-0.6, 1.62), (0.0, 1.60), (0.6, 1.44), (1.1, 1.16)]:
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, ry, -0.17))
        rib = bpy.context.active_object
        rib.scale = (rw, 0.055, 0.06)
        rib.data.materials.append(mat_metal)
        zc.add_bevel(rib, width=0.008, segments=1)
        objs.append(rib)

    # Wooden floorboards (слани)
    for fx in (-0.42, -0.21, 0.0, 0.21, 0.42):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(fx, -0.35, -0.125))
        slat = bpy.context.active_object
        slat.scale = (0.16, 2.85, 0.028)
        slat.data.materials.append(mat_wood)
        zc.add_bevel(slat, width=0.007, segments=1)
        objs.append(slat)

    # 3 Wooden Benches (носовая, средняя, кормовая) — slightly rustic planks
    benches = [
        (0.82, 1.56, 0.28),
        (-0.32, 1.84, 0.25),
        (-1.68, 1.72, 0.26),
    ]
    for bi, (by, bw, bz) in enumerate(benches):
        for pi, dy in enumerate((-0.095, 0.095)):
            bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, by + dy, bz))
            plank = bpy.context.active_object
            plank.scale = (bw, 0.175, 0.042)
            # Subtle Sea of Thieves hand-crafted tilt
            plank.rotation_euler = (math.radians(1.2 if pi == 0 else -0.8), math.radians(0.6 if bi == 1 else -0.5), 0.0)
            plank.data.materials.append(mat_wood)
            zc.add_bevel(plank, width=0.012, segments=2)
            zc.set_smooth(plank)
            objs.append(plank)

    # Mooring cleat on bow
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 2.02, 0.59))
    cleat_b = bpy.context.active_object
    cleat_b.scale = (0.06, 0.12, 0.04)
    cleat_b.data.materials.append(mat_rust)
    zc.add_bevel(cleat_b, width=0.008, segments=1)
    objs.append(cleat_b)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, 2.02, 0.625))
    cleat_t = bpy.context.active_object
    cleat_t.scale = (0.045, 0.24, 0.025)
    cleat_t.data.materials.append(mat_rust)
    zc.add_bevel(cleat_t, width=0.008, segments=1)
    objs.append(cleat_t)

    return objs


def build_oars_and_oarlocks(mat_wood, mat_wood_light, mat_metal, mat_rubber):
    objs = []
    # Oarlocks (уключины) at midship
    for side in (-1, 1):
        ox = side * 1.03
        oy = 0.05
        oz = 0.48
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.022, depth=0.09, location=(ox, oy, oz))
        stem = bpy.context.active_object
        stem.data.materials.append(mat_metal)
        objs.append(stem)

        bpy.ops.mesh.primitive_torus_add(
            major_segments=14, minor_segments=8,
            major_radius=0.045, minor_radius=0.014,
            location=(ox, oy, oz + 0.065),
            rotation=(math.radians(90), 0.0, 0.0)
        )
        ring = bpy.context.active_object
        ring.data.materials.append(mat_metal)
        zc.set_smooth(ring)
        objs.append(ring)

        # Wooden Oar resting along the gunwale
        oar_x = side * 0.90
        oar_y = -0.25
        oar_z = 0.44
        tilt_z = side * math.radians(-10)
        tilt_x = math.radians(4)

        # Shaft
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.024, depth=2.15, location=(oar_x, oar_y, oar_z))
        shaft = bpy.context.active_object
        shaft.rotation_euler = (math.radians(90) + tilt_x, 0.0, tilt_z)
        shaft.data.materials.append(mat_wood_light)
        zc.set_smooth(shaft)
        objs.append(shaft)

        # Rubber grip handle (towards bow/inward)
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.028, depth=0.22, location=(oar_x - side * 0.16, oar_y + 0.92, oar_z - 0.06))
        grip = bpy.context.active_object
        grip.rotation_euler = (math.radians(90) + tilt_x, 0.0, tilt_z)
        grip.data.materials.append(mat_rubber)
        zc.set_smooth(grip)
        objs.append(grip)

        # Blade (towards stern)
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(oar_x + side * 0.19, oar_y - 1.15, oar_z + 0.07))
        blade = bpy.context.active_object
        blade.scale = (0.145, 0.56, 0.022)
        blade.rotation_euler = (tilt_x, math.radians(15 * side), tilt_z)
        blade.data.materials.append(mat_wood)
        zc.add_bevel(blade, width=0.009, segments=2)
        zc.set_smooth(blade)
        objs.append(blade)

    return objs


def build_outboard_motor(mat_motor, mat_metal, mat_rubber, mat_rust):
    """Vintage Soviet outboard motor 'Veterok' mounted on transom."""
    objs = []
    # Clamp bracket on transom
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -2.38, 0.36))
    clamp = bpy.context.active_object
    clamp.scale = (0.18, 0.14, 0.18)
    clamp.data.materials.append(mat_metal)
    zc.add_bevel(clamp, width=0.012, segments=1)
    objs.append(clamp)

    # Drive shaft / leg (дейдвуд)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -2.54, 0.05))
    leg = bpy.context.active_object
    leg.scale = (0.09, 0.16, 0.68)
    leg.data.materials.append(mat_metal)
    zc.add_bevel(leg, width=0.02, segments=2)
    zc.set_smooth(leg)
    objs.append(leg)

    # Anti-cavitation plate
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -2.58, -0.22))
    plate = bpy.context.active_object
    plate.scale = (0.24, 0.24, 0.022)
    plate.data.materials.append(mat_rust)
    zc.add_bevel(plate, width=0.006, segments=1)
    objs.append(plate)

    # Gearcase torpedo
    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.055, depth=0.26, location=(0.0, -2.60, -0.32), rotation=(math.radians(90), 0, 0))
    torp = bpy.context.active_object
    torp.data.materials.append(mat_metal)
    zc.set_smooth(torp)
    objs.append(torp)

    # 3-Blade Propeller
    for i in range(3):
        ang = i * (2 * math.pi / 3)
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(math.cos(ang) * 0.09, -2.74, -0.32 + math.sin(ang) * 0.09))
        pblade = bpy.context.active_object
        pblade.scale = (0.12, 0.02, 0.055)
        pblade.rotation_euler = (math.radians(28), ang, 0.0)
        pblade.data.materials.append(mat_rust)
        zc.add_bevel(pblade, width=0.006, segments=1)
        objs.append(pblade)

    # Rounded Soviet Motor Cowling (капот мотора)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -2.56, 0.56))
    cowl = bpy.context.active_object
    cowl.scale = (0.34, 0.46, 0.34)
    cowl.data.materials.append(mat_motor)
    zc.add_bevel(cowl, width=0.085, segments=3)
    zc.set_smooth(cowl)
    objs.append(cowl)

    # Top recoil starter cap
    bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.11, depth=0.06, location=(0.0, -2.54, 0.74))
    cap = bpy.context.active_object
    cap.data.materials.append(mat_rubber)
    zc.add_bevel(cap, width=0.012, segments=2)
    zc.set_smooth(cap)
    objs.append(cap)

    # Tiller handle (румпель)
    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.02, depth=0.46, location=(-0.15, -2.24, 0.48), rotation=(math.radians(78), 0, math.radians(-18)))
    tiller = bpy.context.active_object
    tiller.data.materials.append(mat_metal)
    zc.set_smooth(tiller)
    objs.append(tiller)

    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.028, depth=0.18, location=(-0.22, -2.02, 0.52), rotation=(math.radians(78), 0, math.radians(-18)))
    tgrip = bpy.context.active_object
    tgrip.data.materials.append(mat_rubber)
    zc.set_smooth(tgrip)
    objs.append(tgrip)

    return objs


def build_bow_searchlight(mat_metal, mat_orange, mat_glow):
    objs = []
    # Post
    bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.025, depth=0.34, location=(0.0, 1.56, 0.66))
    post = bpy.context.active_object
    post.data.materials.append(mat_metal)
    zc.set_smooth(post)
    objs.append(post)

    # Base flange
    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.07, depth=0.03, location=(0.0, 1.56, 0.51))
    flange = bpy.context.active_object
    flange.data.materials.append(mat_metal)
    objs.append(flange)

    # Searchlight drum housing
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.115, depth=0.20, location=(0.0, 1.60, 0.86), rotation=(math.radians(82), 0, 0))
    drum = bpy.context.active_object
    drum.data.materials.append(mat_orange)
    zc.add_bevel(drum, width=0.015, segments=2)
    zc.set_smooth(drum)
    objs.append(drum)

    # Warm glowing lens (#FFAE42)
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.095, depth=0.03, location=(0.0, 1.70, 0.875), rotation=(math.radians(82), 0, 0))
    lens = bpy.context.active_object
    lens.data.materials.append(mat_glow)
    zc.set_smooth(lens)
    objs.append(lens)

    return objs


def build_zao_details(mat_tape, mat_sign, mat_orange, mat_white):
    objs = []
    # Blue electrical tape X-patch on right hull side (signature ZAO repair!)
    for rot_x, dy, dz in [(math.radians(24), 0.0, 0.0), (math.radians(-28), 0.03, 0.01), (math.radians(4), -0.02, -0.04)]:
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(1.015, 0.35 + dy, 0.22 + dz))
        strip = bpy.context.active_object
        strip.scale = (0.014, 0.42, 0.068)
        strip.rotation_euler = (rot_x, math.radians(-14), math.radians(-6))
        strip.data.materials.append(mat_tape)
        zc.add_bevel(strip, width=0.004, segments=1)
        objs.append(strip)

    # ZAO Side Signboards with crisp Cyrillic texture proud of hull exterior
    for side in (-1, 1):
        bm = bmesh.new()
        uv_layer = bm.loops.layers.uv.new("UVMap")
        w, h = 0.96, 0.20
        x_pos = side * 1.075
        y_center = -0.35
        z_center = 0.30
        if side == 1:
            v0 = bm.verts.new((x_pos - 0.015, y_center + w * 0.5, z_center - h * 0.5))
            v1 = bm.verts.new((x_pos - 0.015, y_center - w * 0.5, z_center - h * 0.5))
            v2 = bm.verts.new((x_pos + 0.015, y_center - w * 0.5, z_center + h * 0.5))
            v3 = bm.verts.new((x_pos + 0.015, y_center + w * 0.5, z_center + h * 0.5))
        else:
            v0 = bm.verts.new((x_pos + 0.015, y_center - w * 0.5, z_center - h * 0.5))
            v1 = bm.verts.new((x_pos + 0.015, y_center + w * 0.5, z_center - h * 0.5))
            v2 = bm.verts.new((x_pos - 0.015, y_center + w * 0.5, z_center + h * 0.5))
            v3 = bm.verts.new((x_pos - 0.015, y_center - w * 0.5, z_center + h * 0.5))
        f = bm.faces.new((v0, v1, v2, v3))
        uvs = [(0, 0), (1, 0), (1, 1), (0, 1)]
        for loop, uv in zip(f.loops, uvs):
            loop[uv_layer].uv = uv
        m = bpy.data.meshes.new(f"Sign_{side}")
        bm.to_mesh(m)
        bm.free()
        ob = bpy.data.objects.new(f"ZAO_Sign_{side}", m)
        bpy.context.collection.objects.link(ob)
        ob.data.materials.append(mat_sign)
        objs.append(ob)

    # Life preserver ring strapped to port side
    bpy.ops.mesh.primitive_torus_add(
        major_segments=18, minor_segments=10,
        major_radius=0.22, minor_radius=0.062,
        location=(-0.99, 0.65, 0.25),
        rotation=(0.0, math.radians(78), math.radians(-12))
    )
    ring = bpy.context.active_object
    ring.data.materials.append(mat_orange)
    zc.set_smooth(ring)
    objs.append(ring)

    return objs


def main():
    zc.clear_scene()

    mat_hull = zc.make_handpainted_mat("M_Kazanka_Hull", "#52717E", "#334752", roughness=0.52, metallic=0.35, z_min=-0.26, z_max=0.60)
    mat_hull_in = zc.make_handpainted_mat("M_Kazanka_HullInner", "#647C82", "#3B4B52", roughness=0.60, metallic=0.25, z_min=-0.25, z_max=0.50)
    mat_gunwale = zc.make_handpainted_mat("M_Kazanka_Gunwale", "#2E353E", "#1C2026", roughness=0.68, metallic=0.15)
    mat_stripe = zc.make_handpainted_mat("M_ZAO_Orange", "#FF6B1A", "#B8430D", roughness=0.45, metallic=0.05)
    mat_wood = zc.make_handpainted_mat("M_Kazanka_Wood", "#8C6343", "#543A26", roughness=0.72, noise_scale=9.0)
    mat_wood_l = zc.make_handpainted_mat("M_Kazanka_WoodLight", "#A87E58", "#6B4E34", roughness=0.68, noise_scale=10.0)
    mat_metal = zc.make_handpainted_mat("M_Kazanka_Metal", "#47505A", "#23272E", roughness=0.45, metallic=0.72)
    mat_rust = zc.make_handpainted_mat("M_Kazanka_Rust", "#8C462B", "#4F2617", roughness=0.78, metallic=0.30)
    mat_motor = zc.make_handpainted_mat("M_Motor_Veterok", "#3E6B6B", "#253D3E", roughness=0.48, metallic=0.45)
    mat_rubber = zc.make_handpainted_mat("M_Rubber_Dark", "#23272E", "#14171C", roughness=0.65)
    mat_tape = zc.make_handpainted_mat("M_Blue_Tape", "#1D63DC", "#113E8C", roughness=0.32)
    mat_glow = zc.make_handpainted_mat("M_Searchlight_Glow", "#FFF1D0", "#FFAE42", roughness=0.15, emission_hex="#FFAE42", emission_strength=3.5)
    mat_white = zc.make_handpainted_mat("M_White_Paint", "#EFECE6", "#B8B4AC", roughness=0.60)
    mat_sign = zc.make_image_mat("M_ZAO_Sign", os.path.join(zc.TEX_DIR, "Boat_ZAO_Sign.png"), roughness=0.55)

    objs = []
    objs += build_hull(mat_hull, mat_hull_in, mat_gunwale, mat_stripe)
    objs += build_interior(mat_wood, mat_metal, mat_rust)
    objs += build_oars_and_oarlocks(mat_wood, mat_wood_l, mat_metal, mat_rubber)
    objs += build_outboard_motor(mat_motor, mat_metal, mat_rubber, mat_rust)
    objs += build_bow_searchlight(mat_metal, mat_stripe, mat_glow)
    objs += build_zao_details(mat_tape, mat_sign, mat_stripe, mat_white)

    main_obj, tris = zc.finalize_and_export(
        "Boat_Kazanka", objs, tri_budget=10000,
        auto_uv_skip=["ZAO_Sign_-1", "ZAO_Sign_1"]
    )
    zc.render_studio_preview(main_obj, os.path.join(zc.RENDER_DIR, "01_Boat_Kazanka.png"), cam_dir=(1.55, 1.25, 0.82), zoom=1.15)
    print(f"RESULT_TRIS:Boat_Kazanka:{tris}")


if __name__ == "__main__":
    main()
