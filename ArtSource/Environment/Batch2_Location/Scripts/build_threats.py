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


def build_fish_inspector():
    """Threat 1: Phantom Fish Inspector in a ghostly patrol boat with blue-red siren on his cap!"""
    zc.clear_scene()
    mat_ghost = zc.make_mat("M_Ghost_Cyan", "#42D8D8", "#185E6B", roughness=0.25, emission_hex="#39F0D8", emission_strength=1.1, alpha=0.82)
    mat_boat = zc.make_mat("M_Ghost_Boat", "#2B6B78", "#12343D", roughness=0.35, emission_hex="#26A8B8", emission_strength=0.45)
    mat_cap = zc.make_mat("M_Inspector_Cap", "#1F2B3D", "#0E141E", roughness=0.55)
    mat_blue = zc.make_mat("M_Siren_Blue", "#2288FF", "#0E42A8", roughness=0.15, emission_hex="#2288FF", emission_strength=5.0)
    mat_red = zc.make_mat("M_Siren_Red", "#FF2E3A", "#A8141E", roughness=0.15, emission_hex="#FF2E3A", emission_strength=5.0)
    mat_eye = zc.make_mat("M_Ghost_Eyes", "#FFFFFF", "#B8FFF8", roughness=0.1, emission_hex="#FFFFFF", emission_strength=4.5)
    mat_baton = zc.make_mat("M_Baton_Dark", "#23272E", "#101216", roughness=0.45)
    mat_white = zc.make_mat("M_Baton_White", "#EFECE6", "#B8B4AC", roughness=0.4)

    objs = []
    # 1. Ghostly patrol speedboat hull (~2.6m long, pointed bow +Y)
    bm = bmesh.new()
    stations = [
        (-1.25, 0.58, 0.42, 0.00, 0.45),
        (-0.30, 0.65, 0.48, 0.00, 0.48),
        ( 0.65, 0.48, 0.30, 0.04, 0.54),
        ( 1.30, 0.04, 0.02, 0.22, 0.62),
    ]
    rings = []
    for y, wt, wb, zb, zt in stations:
        rings.append([bm.verts.new(p) for p in [Vector((-wt, y, zt)), Vector((-wb, y, zb)), Vector((wb, y, zb)), Vector((wt, y, zt))]])
    for i in range(len(rings) - 1):
        for j in range(3):
            bm.faces.new((rings[i][j], rings[i+1][j], rings[i+1][j+1], rings[i][j+1]))
    bm.faces.new(rings[0])
    bm.faces.new(list(reversed(rings[-1])))
    m = bpy.data.meshes.new("GhostBoat")
    bm.to_mesh(m)
    bm.free()
    boat = bpy.data.objects.new("GhostBoat", m)
    bpy.context.collection.objects.link(boat)
    boat.data.materials.append(mat_boat)
    sol = boat.modifiers.new("Sol", 'SOLIDIFY')
    sol.thickness = 0.05
    zc.set_smooth(boat)
    objs.append(boat)

    # 2. Ghostly Inspector Torso, Coat & Head rising from boat!
    bpy.ops.mesh.primitive_cone_add(vertices=12, radius1=0.42, radius2=0.22, depth=1.15, location=(0.0, -0.15, 0.92))
    cloak = bpy.context.active_object
    cloak.data.materials.append(mat_ghost)
    zc.set_smooth(cloak)
    objs.append(cloak)

    # Broad shoulders
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.15, 1.42))
    sh = bpy.context.active_object
    sh.scale = (0.72, 0.34, 0.24)
    sh.data.materials.append(mat_ghost)
    zc.add_bevel(sh, width=0.07, segments=2)
    zc.set_smooth(sh)
    objs.append(sh)

    # Spectral Head
    bpy.ops.mesh.primitive_uv_sphere_add(segments=14, ring_count=10, radius=0.22, location=(0.0, -0.12, 1.72))
    head = bpy.context.active_object
    head.scale = (0.92, 1.0, 1.12)
    head.data.materials.append(mat_ghost)
    zc.set_smooth(head)
    objs.append(head)

    # Glowing white eyes
    for side in (-1, 1):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=0.036, location=(side * 0.08, 0.07, 1.74))
        eye = bpy.context.active_object
        eye.data.materials.append(mat_eye)
        objs.append(eye)

    # Official Inspector Peaked Cap + BLUE-RED SIREN BEACON ON TOP!
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.25, depth=0.14, location=(0.0, -0.12, 1.94))
    cap = bpy.context.active_object
    cap.data.materials.append(mat_cap)
    zc.add_bevel(cap, width=0.02, segments=1)
    zc.set_smooth(cap)
    objs.append(cap)

    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.29, depth=0.07, location=(0.0, -0.14, 2.02))
    crown = bpy.context.active_object
    crown.data.materials.append(mat_cap)
    zc.add_bevel(crown, width=0.02, segments=1)
    zc.set_smooth(crown)
    objs.append(crown)

    # Visor
    bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.22, depth=0.025, location=(0.0, 0.08, 1.88), rotation=(math.radians(12), 0, 0))
    vis = bpy.context.active_object
    vis.scale = (1.0, 0.72, 1.0)
    vis.data.materials.append(mat_baton)
    objs.append(vis)

    # Dual Blue/Red Police Siren Bar on top of cap!
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.14, 2.11))
    sbar = bpy.context.active_object
    sbar.scale = (0.34, 0.12, 0.06)
    sbar.data.materials.append(mat_baton)
    objs.append(sbar)

    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.075, depth=0.14, location=(-0.10, -0.14, 2.18))
    sb = bpy.context.active_object
    sb.data.materials.append(mat_blue)
    zc.set_smooth(sb)
    objs.append(sb)

    bpy.ops.mesh.primitive_cylinder_add(vertices=12, radius=0.075, depth=0.14, location=(0.10, -0.14, 2.18))
    sr = bpy.context.active_object
    sr.data.materials.append(mat_red)
    zc.set_smooth(sr)
    objs.append(sr)

    # Raised right arm holding striped traffic/inspector baton!
    arm_pts = [(0.32, -0.14, 1.42), (0.54, 0.05, 1.52), (0.58, 0.25, 1.75)]
    objs.append(zc.make_curve_tube("InspectorArm", arm_pts, 0.085, 0.065, mat_ghost, res_u=3, bevel_res=1))

    for k in range(5):
        bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=0.036, depth=0.12, location=(0.58, 0.25, 1.80 + k * 0.12))
        seg = bpy.context.active_object
        seg.data.materials.append(mat_white if k % 2 == 0 else mat_baton)
        zc.set_smooth(seg)
        objs.append(seg)

    main_obj, _ = zc.finalize_and_export("Threat_FishInspector", objs, tri_budget=4000)
    zc.render_preview(main_obj, "08_Threat_FishInspector.png", cam_dir=(1.45, 1.35, 0.72), zoom=1.18)


def build_reed_whisperer():
    """Threat 2: Tall 3m Reed Whisperer — tangled swamp reed figure with huge horn-ear & glowing eyes!"""
    zc.clear_scene()
    mat_reed = zc.make_mat("M_Whisper_Reed", "#475935", "#1F2918", roughness=0.82, z_min=0.0, z_max=3.0)
    mat_dark = zc.make_mat("M_Whisper_Hollow", "#141A15", "#080B09", roughness=0.92)
    mat_cattail = zc.make_mat("M_Whisper_Cat", "#5C331E", "#2B160C", roughness=0.85)
    mat_horn = zc.make_mat("M_Whisper_Horn", "#7D6A52", "#3D3124", roughness=0.68)
    mat_eye = zc.make_mat("M_Whisper_Eye", "#39F0D8", "#18A896", roughness=0.1, emission_hex="#39F0D8", emission_strength=5.0)

    objs = []
    # Core dark hollow torso silhouette (~3m tall, hunched forward eerily!)
    core_pts = [(0.0, 0.0, 0.0), (0.04, -0.05, 1.1), (-0.06, 0.08, 2.15), (0.0, 0.28, 2.75)]
    objs.append(zc.make_curve_tube("Whisper_Core", core_pts, 0.36, 0.16, mat_dark, res_u=3, bevel_res=1))

    # 12 Tangled reed bundles wrapping and jutting out of the silhouette!
    for i in range(12):
        ang = i * (2 * math.pi / 12)
        r0 = 0.24 + 0.12 * (i % 3)
        h = 2.25 + 0.75 * ((i * 5) % 4) / 3.0
        pts = [
            (math.cos(ang) * r0, math.sin(ang) * r0, 0.0),
            (math.cos(ang + 0.35) * (r0 + 0.14), math.sin(ang + 0.35) * (r0 + 0.14), h * 0.45),
            (math.cos(ang + 0.15) * (r0 * 0.85), math.sin(ang + 0.15) * (r0 * 0.85) + 0.12, h * 0.82),
            (math.cos(ang) * (r0 + 0.18), math.sin(ang) * (r0 + 0.18) + 0.18, h),
        ]
        objs.append(zc.make_curve_tube(f"WReed_{i}", pts, 0.048, 0.018, mat_reed, res_u=3, bevel_res=1))
        if i % 3 == 0:
            bpy.ops.mesh.primitive_cylinder_add(vertices=8, radius=0.055, depth=0.30, location=(pts[-1][0], pts[-1][1], pts[-1][2] - 0.12))
            ct = bpy.context.active_object
            ct.data.materials.append(mat_cattail)
            zc.set_smooth(ct)
            objs.append(ct)

    # Long creepy hanging reed arms
    for side in (-1, 1):
        apts = [(side * 0.34, 0.05, 2.15), (side * 0.62, 0.22, 1.55), (side * 0.55, 0.42, 0.85)]
        objs.append(zc.make_curve_tube(f"WArm_{side}", apts, 0.085, 0.032, mat_reed, res_u=3, bevel_res=1))

    # Glowing eyes deep inside hooded reed face (+Y)
    for side in (-1, 1):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=10, ring_count=8, radius=0.055, location=(side * 0.10, 0.36, 2.55))
        eye = bpy.context.active_object
        eye.data.materials.append(mat_eye)
        objs.append(eye)

    # HUGE HYPER-EXAGGERATED EAR-HORN / MEGAPHONE growing from side of head! (Signature sound-hunter!)
    bpy.ops.mesh.primitive_cone_add(vertices=16, radius1=0.44, radius2=0.09, depth=0.72,
        location=(0.48, 0.28, 2.65),
        rotation=(math.radians(78), 0, math.radians(-52)))
    ear = bpy.context.active_object
    ear.data.materials.append(mat_horn)
    zc.set_smooth(ear)
    objs.append(ear)

    bpy.ops.mesh.primitive_cone_add(vertices=14, radius1=0.36, radius2=0.06, depth=0.58,
        location=(0.54, 0.32, 2.66),
        rotation=(math.radians(78), 0, math.radians(-52)))
    ear_in = bpy.context.active_object
    ear_in.data.materials.append(mat_dark)
    zc.set_smooth(ear_in)
    objs.append(ear_in)

    main_obj, _ = zc.finalize_and_export("Threat_ReedWhisperer", objs, tri_budget=4000)
    zc.render_preview(main_obj, "09_Threat_ReedWhisperer.png", cam_dir=(1.45, 1.45, 0.48), zoom=1.18)


def build_accountant_leech():
    """Threat 3: Fat grey-green Accountant Leech in half-moon glasses with wooden abacus!"""
    zc.clear_scene()
    mat_skin = zc.make_mat("M_Leech_Skin", "#5E7059", "#2C3629", roughness=0.28)
    mat_ring = zc.make_mat("M_Leech_Stripe", "#42523F", "#1E261D", roughness=0.32)
    mat_sucker = zc.make_mat("M_Leech_Sucker", "#A84A5E", "#592230", roughness=0.35)
    mat_brass = zc.make_mat("M_Glasses_Brass", "#E8BC4A", "#8F6818", roughness=0.22, metallic=0.88)
    mat_wood = zc.make_mat("M_Abacus_Wood", "#8C5E3C", "#4A2E1A", roughness=0.65)
    mat_bead1 = zc.make_mat("M_Bead_Red", "#D42632", "#7D141C", roughness=0.35)
    mat_bead2 = zc.make_mat("M_Bead_Cream", "#EFECE6", "#B0A898", roughness=0.35)
    mat_eye = zc.make_mat("M_Leech_Eye", "#121418", "#050608", roughness=0.1)

    objs = []
    # Plump arched segmented leech body (~0.75m, arched up in front!)
    segs = [
        (-0.34, 0.08, 0.06),
        (-0.22, 0.13, 0.11),
        (-0.08, 0.16, 0.15),
        ( 0.06, 0.15, 0.18),
        ( 0.18, 0.13, 0.24),
        ( 0.27, 0.11, 0.30),
        ( 0.34, 0.09, 0.32),
    ]
    for i, (y, r, z) in enumerate(segs):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=14, ring_count=10, radius=r, location=(0.0, y, z))
        s = bpy.context.active_object
        s.scale = (1.12, 1.18, 0.92)
        s.data.materials.append(mat_skin if i % 2 == 0 else mat_ring)
        zc.set_smooth(s)
        objs.append(s)

    # Sucker mouth on front
    bpy.ops.mesh.primitive_torus_add(major_segments=14, minor_segments=6, major_radius=0.062, minor_radius=0.022,
        location=(0.0, 0.41, 0.30), rotation=(math.radians(82), 0, 0))
    suck = bpy.context.active_object
    suck.data.materials.append(mat_sucker)
    zc.set_smooth(suck)
    objs.append(suck)

    # Tiny beady eyes + Half-moon brass accountant glasses!
    for side in (-1, 1):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=0.018, location=(side * 0.048, 0.36, 0.37))
        eye = bpy.context.active_object
        eye.data.materials.append(mat_eye)
        objs.append(eye)

        bpy.ops.mesh.primitive_torus_add(major_segments=14, minor_segments=6, major_radius=0.036, minor_radius=0.006,
            location=(side * 0.048, 0.39, 0.365), rotation=(math.radians(85), 0, side * math.radians(-12)))
        gl = bpy.context.active_object
        gl.scale = (1.15, 0.72, 1.0)
        gl.data.materials.append(mat_brass)
        zc.set_smooth(gl)
        objs.append(gl)

    # Wooden Accountant Abacus (счёты) right in front of leech!
    ax, ay, az = 0.16, 0.32, 0.14
    arot = (math.radians(-22), math.radians(-18), math.radians(32))
    # Frame bars
    for dx in (-0.11, 0.11):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(ax + dx * 0.85, ay + dx * 0.5, az))
        fb = bpy.context.active_object
        fb.scale = (0.022, 0.024, 0.24)
        fb.rotation_euler = arot
        fb.data.materials.append(mat_wood)
        objs.append(fb)
    for dz in (-0.11, 0.11):
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(ax, ay, az + dz))
        hb = bpy.context.active_object
        hb.scale = (0.24, 0.024, 0.022)
        hb.rotation_euler = arot
        hb.data.materials.append(mat_wood)
        objs.append(hb)

    # 3 rows of abacus beads!
    for r_i, bz in enumerate((-0.055, 0.0, 0.055)):
        bpy.ops.mesh.primitive_cylinder_add(vertices=6, radius=0.004, depth=0.21, location=(ax, ay, az + bz), rotation=(arot[0], arot[1] + math.radians(90), arot[2]))
        rod = bpy.context.active_object
        rod.data.materials.append(mat_brass)
        objs.append(rod)
        for b_i in range(4):
            off = -0.065 + b_i * 0.036 + (0.02 if b_i > 1 else 0.0)
            bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=0.017, location=(ax + off * 0.82, ay + off * 0.50, az + bz))
            bead = bpy.context.active_object
            bead.scale = (0.75, 1.0, 1.0)
            bead.data.materials.append(mat_bead1 if (r_i + b_i) % 2 == 0 else mat_bead2)
            zc.set_smooth(bead)
            objs.append(bead)

    main_obj, _ = zc.finalize_and_export("Threat_AccountantLeech", objs, tri_budget=4000)
    zc.render_preview(main_obj, "10_Threat_AccountantLeech.png", cam_dir=(1.45, 1.35, 0.72), zoom=1.18)


def build_abyss_tentacle():
    """Threat 4: Massive 6m Deep-Emerald Abyss Tentacle with suckers & bioluminescent spots!"""
    zc.clear_scene()
    mat_skin = zc.make_mat("M_Tentacle_Emerald", "#1F5950", "#0C2422", roughness=0.26, z_min=0.0, z_max=6.0)
    mat_sucker = zc.make_mat("M_Tentacle_Sucker", "#B83878", "#5E1A3D", roughness=0.30)
    mat_glow = zc.make_mat("M_Tentacle_BioGlow", "#39F0D8", "#18A896", roughness=0.15, emission_hex="#39F0D8", emission_strength=4.2)

    objs = []
    # 6m towering menacing curved tentacle (pivot at base Z=0)
    pts = [
        ( 0.00,  0.00, 0.00),
        ( 0.15, -0.25, 1.15),
        (-0.20, -0.45, 2.45),
        (-0.35,  0.05, 3.80),
        ( 0.10,  0.75, 4.95),
        ( 0.45,  1.25, 5.65),
        ( 0.30,  1.55, 5.20),  # hooked menacing tip!
    ]
    objs.append(zc.make_curve_tube("Abyss_Tentacle_Main", pts, 0.46, 0.06, mat_skin, res_u=5, bevel_res=2))

    # Double row of chunky suckers along inner curve (+Y facing) + bioluminescent spots along back (-Y)!
    for k in range(1, 11):
        t = k / 11.0
        # Interpolate along pts
        idx = min(len(pts) - 2, int(t * (len(pts) - 1)))
        lt = (t * (len(pts) - 1)) - idx
        p = Vector(pts[idx]).lerp(Vector(pts[idx + 1]), lt)
        r = 0.44 * (1.0 - t) + 0.08 * t

        # 2 Suckers on front face
        for side in (-1, 1):
            sp = p + Vector((side * r * 0.45, r * 0.72, -0.05))
            bpy.ops.mesh.primitive_cylinder_add(vertices=10, radius=r * 0.36, depth=r * 0.28, location=sp, rotation=(math.radians(78), 0, side * math.radians(-18)))
            suck = bpy.context.active_object
            suck.data.materials.append(mat_sucker)
            zc.set_smooth(suck)
            objs.append(suck)

        # Bioluminescent cyan nodule on back/side
        if k % 2 == 1:
            gp = p + Vector((r * 0.85, -r * 0.35, 0.05))
            bpy.ops.mesh.primitive_uv_sphere_add(segments=8, ring_count=6, radius=r * 0.24, location=gp)
            spot = bpy.context.active_object
            spot.data.materials.append(mat_glow)
            zc.set_smooth(spot)
            objs.append(spot)

    main_obj, _ = zc.finalize_and_export("Threat_AbyssTentacle", objs, tri_budget=4000)
    zc.render_preview(main_obj, "11_Threat_AbyssTentacle.png", cam_dir=(1.65, 1.15, 0.42), zoom=1.18)


if __name__ == "__main__":
    build_fish_inspector()
    build_reed_whisperer()
    build_accountant_leech()
    build_abyss_tentacle()
