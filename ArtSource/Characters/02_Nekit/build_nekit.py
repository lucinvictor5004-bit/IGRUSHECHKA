"""
Character #02: NEKIT ("Heavy / Powerhouse" - ZAO POSLEDNIY ULOV)
Builds Nekit.blend, Nekit.fbx (Unity Humanoid, <= 15k tris),
Nekit_Showcase.png (1920x1080 comparison sheet), and Nekit_FaceCloseup.png.
"""

import os
import sys
import math
import bpy
import bmesh
import numpy as np
from mathutils import Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PIPELINE_DIR = os.path.abspath(os.path.join(SCRIPT_DIR, '..', '_pipeline'))
if PIPELINE_DIR not in sys.path:
    sys.path.insert(0, PIPELINE_DIR)

import char_common as cc

PHOTO_PATH = r"C:/Users/igor/.gemini/antigravity/brain/fc59cc1d-6569-4bd1-b1b0-b21127e78400/.user_uploaded/media_1797776073228_fce3b473.jpg"
OUT_DIR = SCRIPT_DIR
BLEND_PATH = os.path.join(OUT_DIR, "Nekit.blend")
FBX_PATH = os.path.join(OUT_DIR, "Nekit.fbx")
SHOWCASE_PATH = os.path.join(OUT_DIR, "Nekit_Showcase.png")
CLOSEUP_PATH = os.path.join(OUT_DIR, "Nekit_FaceCloseup.png")


# ---------------------------------------------------------------------------
# Badge #02 Texture
# ---------------------------------------------------------------------------

def create_badge02_texture():
    """Generate crisp corporate badge texture: ZAO ULOV / #02 / NEKIT."""
    w, h = 256, 320
    arr = np.zeros((h, w, 4), dtype=np.float32)

    paper = cc.hex_to_srgb_float('#EFECE6')
    arr[:, :, 0] = paper[0]
    arr[:, :, 1] = paper[1]
    arr[:, :, 2] = paper[2]
    arr[:, :, 3] = 1.0

    yellow = cc.hex_to_srgb_float('#F2C924') + (1.0,)
    orange = cc.hex_to_srgb_float('#FF6B1A') + (1.0,)
    dark = cc.hex_to_srgb_float('#23272E') + (1.0,)
    arr[h - 76:h, :] = orange
    arr[:12, :] = dark
    arr[:, :10] = yellow
    arr[:, -10:] = yellow

    cc.draw_text_rgba(arr, "ZAO ULOV", x=28, y_top=22, scale=4, color=(0.98, 0.97, 0.94, 1.0))
    cc.draw_text_rgba(arr, "#02", x=44, y_top=118, scale=9, color=dark)
    cc.draw_text_rgba(arr, "NEKIT", x=48, y_top=220, scale=5, color=orange)

    img = bpy.data.images.new("Nekit_Badge02_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


# ---------------------------------------------------------------------------
# Nekit's Voluminous Wavy Bell-Shaped Dark Hair (0% Skull Clipping)
# ---------------------------------------------------------------------------

def _project_outside_head(human, head_center: Vector, pt: Vector, clearance: float):
    ok, loc, norm, _ = human.closest_point_on_mesh(pt)
    if not ok:
        return pt
    out_dir = loc - head_center
    if out_dir.length < 1e-4:
        out_dir = norm
    out_dir = (out_dir.normalized() * 0.65 + norm.normalized() * 0.35).normalized()
    cur_dist = (pt - head_center).length
    min_dist = (loc - head_center).length + clearance
    if cur_dist < min_dist:
        return loc + out_dir * clearance
    return pt


def _add_wavy_strand(curve_data, human, head_center, pts_rc):
    spline = curve_data.splines.new('NURBS')
    spline.points.add(len(pts_rc) - 1)
    for i, (x, y, z, r, clr) in enumerate(pts_rc):
        p = _project_outside_head(human, head_center, Vector((x, y, z)), clr)
        spline.points[i].co = (p.x, p.y, p.z, 1.0)
        spline.points[i].radius = r
    spline.use_endpoint_u = True
    spline.order_u = min(4, len(pts_rc))
    spline.resolution_u = 4


def build_nekit_hair(human, rig, landmarks: dict, hair_mat):
    """
    Build Nekit's iconic thick dark wavy/shaggy medium-length hair:
    - Bell-shaped voluminous silhouette flaring softly at ears/neck
    - Shaggy messy bangs hanging across the forehead down to brow level
    - Full wavy back locks reaching lower neck
    """
    scalp = landmarks['scalp']
    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    head_top = landmarks['body']['max'].z
    cy = scalp['center'].y
    head_center = Vector((0.0, cy + 0.015, el.z + 0.028))
    forehead_y = min(el.y, er.y) - 0.020
    brow_z = el.z + 0.026

    # 1. Full base skull cap
    def cap_pred(c):
        if c.z > brow_z + 0.024 and c.y > forehead_y - 0.015:
            return True
        if c.z > el.z - 0.065 and c.y > cy - 0.008:
            return True
        return False

    cap = cc.extract_garment_from_human(
        human, rig, "Nekit_HairCap",
        poly_predicate=cap_pred,
        inflate=0.018,
        smooth_iters=8,
        smooth_factor=0.52,
        decimate_ratio=0.32,
        material=hair_mat,
    )

    # 2. Plump oval strand profile (sculptural Sea of Thieves waves)
    prof_data = bpy.data.curves.new("NekitHairProfile", type='CURVE')
    prof_data.dimensions = '2D'
    pspline = prof_data.splines.new('POLY')
    n_seg = 6
    pspline.points.add(n_seg - 1)
    for i in range(n_seg):
        ang = 2.0 * math.pi * i / n_seg
        px = 0.024 * math.cos(ang)
        py = 0.015 * math.sin(ang)
        pspline.points[i].co = (px, py, 0.0, 1.0)
    pspline.use_cyclic_u = True
    prof_obj = bpy.data.objects.new("NekitHairProfile", prof_data)
    bpy.context.collection.objects.link(prof_obj)

    hair_curve = bpy.data.curves.new("Nekit_HairStrands_Curve", type='CURVE')
    hair_curve.dimensions = '3D'
    hair_curve.bevel_mode = 'OBJECT'
    hair_curve.bevel_object = prof_obj
    hair_curve.use_fill_caps = True

    crown = Vector((0.0, cy + 0.008, head_top + 0.022))

    # 3. Messy shaggy bangs across forehead (7 varied wavy locks, organic staggered lengths!)
    bang_specs = [
        # (start_x, mid_x, end_x, end_z_rel_brow, wave_dx, radius_scale)
        (-0.056, -0.068, -0.060, -0.004, -0.010, 0.85),
        (-0.036, -0.044, -0.030, 0.008, 0.010, 0.78),
        (-0.016, -0.022, -0.010, 0.002, -0.008, 0.80),
        (0.002, 0.006, -0.002, 0.014, 0.008, 0.75),
        (0.020, 0.026, 0.034, 0.004, -0.008, 0.80),
        (0.040, 0.050, 0.054, 0.010, 0.009, 0.78),
        (0.058, 0.072, 0.078, -0.008, -0.008, 0.85),
    ]
    for sx, mx, ex, dz_b, wdx, rs in bang_specs:
        _add_wavy_strand(hair_curve, human, head_center, [
            (sx * 0.7, forehead_y + 0.042, head_top + 0.008, 0.82 * rs, 0.017),
            (mx, forehead_y - 0.005, brow_z + 0.044, 0.96 * rs, 0.019),
            (ex + wdx, forehead_y - 0.014, brow_z + 0.022, 0.78 * rs, 0.017),
            (ex, forehead_y - 0.010, brow_z + dz_b, 0.28 * rs, 0.014),
        ])

    # 4. Voluminous wavy side locks (pronounced S-waves for Nekit's shaggy bell silhouette!)
    for sign in (1.0, -1.0):
        # Front-side S-wave lock
        _add_wavy_strand(hair_curve, human, head_center, [
            (sign * 0.030, cy - 0.015, head_top + 0.016, 1.00, 0.019),
            (sign * 0.092, cy - 0.030, brow_z + 0.026, 1.18, 0.023),
            (sign * 0.098, cy - 0.016, el.z - 0.018, 1.24, 0.024),
            (sign * 0.124, cy - 0.006, el.z - 0.064, 1.05, 0.024),
            (sign * 0.106, cy + 0.004, el.z - 0.102, 0.38, 0.018),
        ])
        # Mid-side fluffy bell wave (flares out near jaw/neck like Nekit's photo!)
        _add_wavy_strand(hair_curve, human, head_center, [
            (sign * 0.032, cy + 0.008, head_top + 0.018, 1.05, 0.020),
            (sign * 0.098, cy + 0.006, brow_z + 0.020, 1.26, 0.025),
            (sign * 0.104, cy + 0.018, el.z - 0.026, 1.32, 0.026),
            (sign * 0.134, cy + 0.030, el.z - 0.072, 1.12, 0.026),
            (sign * 0.114, cy + 0.038, el.z - 0.112, 0.42, 0.020),
        ])
        # Rear-side wavy lock
        _add_wavy_strand(hair_curve, human, head_center, [
            (sign * 0.028, cy + 0.032, head_top + 0.016, 1.10, 0.020),
            (sign * 0.084, cy + 0.056, brow_z + 0.012, 1.35, 0.024),
            (sign * 0.096, cy + 0.072, el.z - 0.036, 1.35, 0.026),
            (sign * 0.102, cy + 0.084, el.z - 0.082, 1.08, 0.024),
            (sign * 0.084, cy + 0.082, el.z - 0.116, 0.48, 0.018),
        ])

    # 5. Center-back thick wavy locks down to lower neck
    for bx in (-0.042, 0.0, 0.042):
        _add_wavy_strand(hair_curve, human, head_center, [
            (bx * 0.6, crown.y + 0.016, crown.z, 1.15, 0.020),
            (bx * 1.1, cy + 0.084, brow_z + 0.012, 1.40, 0.024),
            (bx * 1.15, cy + 0.106, el.z - 0.042, 1.35, 0.024),
            (bx * 1.1, cy + 0.114, el.z - 0.088, 1.10, 0.022),
            (bx * 0.9, cy + 0.102, el.z - 0.118, 0.52, 0.018),
        ])

    # 6. Top crown messy volume locks
    for sx in (-0.032, 0.0, 0.032):
        _add_wavy_strand(hair_curve, human, head_center, [
            (sx * 0.6, forehead_y + 0.022, head_top + 0.008, 0.95, 0.020),
            (sx, cy - 0.005, head_top + 0.028, 1.35, 0.024),
            (sx * 1.1, cy + 0.056, head_top + 0.014, 1.30, 0.022),
            (sx * 0.9, cy + 0.098, brow_z + 0.010, 0.78, 0.018),
        ])

    strands_obj = bpy.data.objects.new("Nekit_HairStrands", hair_curve)
    bpy.context.collection.objects.link(strands_obj)

    bpy.ops.object.select_all(action='DESELECT')
    strands_obj.select_set(True)
    bpy.context.view_layer.objects.active = strands_obj
    bpy.ops.object.convert(target='MESH')
    strands_obj.data.materials.append(hair_mat)

    bpy.data.objects.remove(prof_obj, do_unlink=True)
    bpy.data.curves.remove(prof_data, do_unlink=True)

    bpy.ops.object.select_all(action='DESELECT')
    cap.select_set(True)
    strands_obj.select_set(True)
    bpy.context.view_layer.objects.active = strands_obj
    bpy.ops.object.join()
    hair = bpy.context.active_object
    hair.name = "Nekit_Hair"

    dec = hair.modifiers.new("HairDecimate", 'DECIMATE')
    dec.ratio = 0.52
    bpy.ops.object.modifier_apply(modifier=dec.name)

    cc.set_smooth_shading(hair)
    cc.bind_to_bone(hair, rig, 'head')
    return hair


# ---------------------------------------------------------------------------
# Nekit's Outfit: Oversize Black Tee + Shorts + Yellow Boots + H-Harness + Pink Squeaky Toy!
# ---------------------------------------------------------------------------

def build_nekit_outfit(human, rig, landmarks: dict):
    neck_z = landmarks['neck']['center'].z
    pelvis_z = landmarks['pelvis']['center'].z
    sh_l = landmarks['shoulder_l']['center']
    sh_r = landmarks['shoulder_r']['center']
    elb_l = landmarks['elbow_l']['center']
    elb_r = landmarks['elbow_r']['center']
    hand_l = landmarks['hand_l']['center']
    hand_r = landmarks['hand_r']['center']
    knee_l = landmarks['knee_l']['center']
    ankle_l = landmarks['ankle_l']['center']
    el = landmarks['eye_l']['center']
    cy = landmarks['scalp']['center'].y

    # Materials from CHARACTER_CARDS.md HEX table
    mat_tee = cc.make_stylized_material(
        "Nekit_OversizeTee_Mat", '#22252A', '#131518',
        roughness=0.86, rim_strength=0.22, rim_hex='#9EB0C4',
        z_min=0.72, z_max=1.60, gradient_strength=0.22
    )
    mat_shorts = cc.make_stylized_material(
        "Nekit_Shorts_Mat", '#2F3742', '#1C2129',
        roughness=0.84, rim_strength=0.18, rim_hex='#A4B8CC',
        z_min=0.45, z_max=1.05, gradient_strength=0.22
    )
    mat_boots = cc.make_stylized_material(
        "Nekit_YellowBoots_Mat", '#F2C924', '#B89312',
        roughness=0.38, metallic=0.05, rim_strength=0.28, rim_hex='#FFF2B0',
        z_min=0.0, z_max=0.42, gradient_strength=0.26
    )
    mat_boot_sole = cc.make_stylized_material(
        "Nekit_BootSole_Mat", '#1E2126', '#0E1013',
        roughness=0.60, rim_strength=0.15
    )
    mat_harness = cc.make_stylized_material(
        "ZAO_HarnessYellow_Mat", '#F2C924', '#B89312',
        roughness=0.52, rim_strength=0.30, rim_hex='#FFF2B0'
    )
    mat_reflect = cc.make_stylized_material(
        "ZAO_Reflective_Mat", '#E2E9EE', '#9EAAB5',
        roughness=0.28, metallic=0.35, rim_strength=0.35, emission_strength=0.18
    )
    mat_armband = cc.make_stylized_material(
        "ZAO_ArmbandOrange_Mat", '#FF6B1A', '#C4480B',
        roughness=0.55, rim_strength=0.26, rim_hex='#FFD5B0'
    )
    mat_pink_toy = cc.make_stylized_material(
        "Nekit_PinkToy_Mat", '#FF4D8D', '#B8295C',
        roughness=0.36, rim_strength=0.30, rim_hex='#FFB8D4'
    )
    mat_cord = cc.make_stylized_material(
        "Nekit_FishingCord_Mat", '#6E7357', '#444835',
        roughness=0.78, rim_strength=0.15
    )

    garments = []

    # 1. OVERSIZE BLACK T-SHIRT (boxy wide torso + wide sleeves down to elbows!)
    arm_dir_l = (hand_l - elb_l).normalized()
    arm_dir_r = (hand_r - elb_r).normalized()
    sleeve_cut_l = elb_l + arm_dir_l * 0.015
    sleeve_cut_r = elb_r + arm_dir_r * 0.015

    def tee_pred(c):
        if c.z < pelvis_z - 0.075 or c.z > neck_z + 0.008:
            return False
        # Wide sleeves stop cleanly at elbows (forearms bare!)
        if (c - sleeve_cut_l).dot(arm_dir_l) > 0.0 and c.x > 0.16:
            return False
        if (c - sleeve_cut_r).dot(arm_dir_r) > 0.0 and c.x < -0.16:
            return False
        # Round crew neck cutout
        if c.z > neck_z - 0.030 and c.y < -0.025 and abs(c.x) < 0.058:
            return False
        return True

    tee = cc.extract_garment_from_human(
        human, rig, "Nekit_OversizeTee",
        poly_predicate=tee_pred,
        inflate=0.030,
        smooth_iters=14,
        smooth_factor=0.58,
        decimate_ratio=0.22,
        solidify_thickness=0.005,
        material=mat_tee,
    )
    # Give oversize tee a slightly boxy flared drop at hem & sleeves
    for v in tee.data.vertices:
        if v.co.z < pelvis_z + 0.12 and abs(v.co.x) < 0.28:
            t = max(0.0, (pelvis_z + 0.12 - v.co.z) / 0.20)
            v.co.x *= (1.0 + 0.14 * t)
            v.co.y *= (1.0 + 0.10 * t)
    tee.data.update()
    garments.append(tee)

    # Ribbed crew neck collar
    bpy.ops.mesh.primitive_torus_add(
        major_segments=18, minor_segments=7,
        major_radius=0.078, minor_radius=0.013,
        location=(0.0, landmarks['neck']['center'].y - 0.008, neck_z - 0.015)
    )
    collar = bpy.context.active_object
    collar.name = "Nekit_TeeCollar"
    collar.rotation_euler = (math.radians(15), 0.0, 0.0)
    collar.scale = (1.04, 1.08, 0.90)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    collar.data.materials.append(mat_tee)
    cc.set_smooth_shading(collar)
    cc.bind_to_bone(collar, rig, 'spine_03')
    garments.append(collar)

    # 2. LOOSE DARK ANTHRACITE SHORTS (down to knee, leaving lower knees & upper calves bare!)
    shorts_bot_z = knee_l.z + 0.005

    def shorts_pred(c):
        return shorts_bot_z <= c.z <= (pelvis_z + 0.055) and abs(c.x) < 0.30

    shorts = cc.extract_garment_from_human(
        human, rig, "Nekit_Shorts",
        poly_predicate=shorts_pred,
        inflate=0.025,
        smooth_iters=12,
        smooth_factor=0.55,
        decimate_ratio=0.25,
        solidify_thickness=0.005,
        material=mat_shorts,
    )
    garments.append(shorts)

    # 3. MASSIVE BRIGHT YELLOW RUBBER BOOTS ZAO (#F2C924) + THICK BLACK SOLE (on bare legs!)
    boot_top_z = ankle_l.z + 0.24

    def boots_pred(c):
        return c.z <= (boot_top_z + 0.012)

    boots = cc.extract_garment_from_human(
        human, rig, "Nekit_YellowBoots",
        poly_predicate=boots_pred,
        inflate=0.032,
        smooth_iters=12,
        smooth_factor=0.56,
        decimate_ratio=0.20,
        solidify_thickness=0.006,
        material=mat_boots,
    )
    for v in boots.data.vertices:
        if v.co.z < 0.022:
            v.co.z = 0.0
    boots.data.update()
    garments.append(boots)

    # Thick black rubber sole & dark top cuff edge on yellow boots
    def boot_sole_pred(c):
        sole_band = c.z <= 0.036
        top_edge = (boot_top_z - 0.010) <= c.z <= (boot_top_z + 0.014)
        return sole_band or top_edge

    boot_sole = cc.extract_garment_from_human(
        human, rig, "Nekit_BootSole",
        poly_predicate=boot_sole_pred,
        inflate=0.039,
        smooth_iters=6,
        smooth_factor=0.45,
        decimate_ratio=0.14,
        solidify_thickness=0.004,
        material=mat_boot_sole,
    )
    for v in boot_sole.data.vertices:
        if v.co.z < 0.012:
            v.co.z = 0.0
    boot_sole.data.update()
    garments.append(boot_sole)

    # 4. SIGNAL YELLOW H-HARNESS ZAO (#F2C924) over oversize tee + Reflective strips + Badge #02
    belt_z = pelvis_z + 0.010
    chest_strap_z = pelvis_z + 0.245

    def harness_pred(c):
        if abs(c.x) > abs(sh_l.x) - 0.025:
            return False
        if c.z < belt_z - 0.026 or c.z > neck_z - 0.010:
            return False
        # Waist belt band
        if abs(c.z - belt_z) <= 0.024:
            return True
        # Chest horizontal H-bar (front & back)
        if abs(c.z - chest_strap_z) <= 0.020 and abs(c.x) <= 0.145:
            return True
        # Two vertical shoulder straps (left +X, right -X)
        if 0.088 <= abs(c.x) <= 0.148 and c.z >= belt_z:
            return True
        return False

    harness = cc.extract_garment_from_human(
        human, rig, "Nekit_ZAOHarness",
        poly_predicate=harness_pred,
        inflate=0.048,
        smooth_iters=12,
        smooth_factor=0.52,
        decimate_ratio=0.28,
        solidify_thickness=0.007,
        material=mat_harness,
    )
    garments.append(harness)

    # Thin reflective stripes along center of H-harness straps
    def harness_ref_pred(c):
        if not harness_pred(c):
            return False
        if abs(c.z - belt_z) <= 0.009:
            return True
        if 0.108 <= abs(c.x) <= 0.128 and c.z >= belt_z:
            return True
        return False

    harness_ref = cc.extract_garment_from_human(
        human, rig, "Nekit_HarnessReflect",
        poly_predicate=harness_ref_pred,
        inflate=0.056,
        smooth_iters=10,
        smooth_factor=0.50,
        decimate_ratio=0.35,
        solidify_thickness=0.002,
        material=mat_reflect,
    )
    garments.append(harness_ref)

    # Corporate Badge #02 on left chest harness strap (+X)
    badge_img = create_badge02_texture()
    mat_badge = cc.make_image_material("Nekit_Badge02_Mat", badge_img, roughness=0.32)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.125, -0.195, chest_strap_z + 0.005))
    badge = bpy.context.active_object
    badge.name = "Nekit_Badge02"
    badge.scale = (0.068, 0.009, 0.090)
    badge.rotation_euler = (math.radians(-6), math.radians(4), math.radians(14))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    badge.data.materials.append(mat_badge)
    cc.bind_to_bone(badge, rig, 'spine_03')
    garments.append(badge)

    # 5. ORANGE SIGNAL ARMBAND-PASS ON LEFT FOREARM (lowerarm_l)
    armband_pos = elb_l + arm_dir_l * 0.075
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.056, depth=0.065, location=armband_pos)
    armband = bpy.context.active_object
    armband.name = "Nekit_Armband_L"
    armband.rotation_euler = arm_dir_l.to_track_quat('Z', 'Y').to_euler()
    armband.data.materials.append(mat_armband)
    cc.set_smooth_shading(armband)
    cc.bind_to_bone(armband, rig, 'lowerarm_l')
    garments.append(armband)

    # 6. EASTER EGG: NEON-PINK RUBBER SQUEAKY LURE TOY (#FF4D8D) + FISHING CORD COIL ON WAIST!
    toy_loc = Vector((-0.235, -0.085, belt_z - 0.085))
    # Stylized squeaky toy body (elongated cute rubber fish/chicken squeaker)
    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.036, location=toy_loc)
    toy_body = bpy.context.active_object
    toy_body.name = "Nekit_PinkSqueakyToy"
    toy_body.scale = (0.75, 0.72, 1.85)
    toy_body.rotation_euler = (math.radians(12), math.radians(-16), math.radians(-20))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    toy_body.data.materials.append(mat_pink_toy)
    cc.set_smooth_shading(toy_body)
    cc.bind_to_bone(toy_body, rig, 'pelvis')
    garments.append(toy_body)

    # Yellow squeaky beak/tail accent on pink toy (matches yellow accent on floor toy in photo!)
    bpy.ops.mesh.primitive_cone_add(
        vertices=8, radius1=0.018, radius2=0.004, depth=0.038,
        location=(toy_loc.x - 0.015, toy_loc.y - 0.012, toy_loc.z - 0.062)
    )
    toy_tail = bpy.context.active_object
    toy_tail.name = "Nekit_PinkToyAccent"
    toy_tail.rotation_euler = (math.radians(165), math.radians(-15), 0.0)
    toy_tail.data.materials.append(mat_harness)
    cc.set_smooth_shading(toy_tail)
    cc.bind_to_bone(toy_tail, rig, 'pelvis')
    garments.append(toy_tail)

    # Fishing cord coil hanging next to pink toy on right hip
    bpy.ops.mesh.primitive_torus_add(
        major_segments=14, minor_segments=6,
        major_radius=0.045, minor_radius=0.012,
        location=(0.235, -0.055, belt_z - 0.075)
    )
    cord = bpy.context.active_object
    cord.name = "Nekit_CordCoil"
    cord.rotation_euler = (math.radians(82), math.radians(18), math.radians(72))
    cord.data.materials.append(mat_cord)
    cc.set_smooth_shading(cord)
    cc.bind_to_bone(cord, rig, 'pelvis')
    garments.append(cord)

    # 7. DELETE HIDDEN BODY POLYGONS (keep head/neck, bare forearms+hands, bare knees/upper calves!)
    def hide_body_pred(c):
        # Hide scalp covered by hair cap
        if c.z > el.z + 0.062 and c.y > cy - 0.015:
            return True
        if c.z > el.z - 0.025 and c.y > cy + 0.045:
            return True
        # Keep head + neck
        if c.z > neck_z - 0.034:
            return False
        # Keep bare forearms + hands (below elbow sleeves)
        if (c - sleeve_cut_l).dot(arm_dir_l) > -0.040 and c.x > 0.16:
            return False
        if (c - sleeve_cut_r).dot(arm_dir_r) > -0.040 and c.x < -0.16:
            return False
        # Keep bare legs between shorts bottom and yellow boots top!
        if (boot_top_z - 0.035) <= c.z <= (shorts_bot_z + 0.040):
            return False
        # Everything else (torso, upper arms, thighs under shorts, feet inside boots) is hidden!
        return True

    cc.delete_hidden_body_polys(human, hide_body_pred)
    cc.decimate_body_preserving_shapekeys(human, target_ratio=0.30, protect_face_z=neck_z + 0.015)

    return garments


# ---------------------------------------------------------------------------
# Posing for Showcase Render (Boss Powerhouse Stance, EYES WIDE OPEN!)
# ---------------------------------------------------------------------------

def set_nekit_pose(rig, human, active: bool):
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='POSE')
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    if active:
        # Confident wide powerhouse stance, slightly raised "boss" chin, arms slightly away from torso!
        pose_rot = {
            'spine_01': (-2, 0, -4),
            'spine_02': (-2, 0, -3),
            'head': (-8, 0, 8),  # signature slightly raised chin from photo!
            'upperarm_l': (6, 10, -14),
            'lowerarm_l': (0, 0, -18),
            'upperarm_r': (8, -10, 14),
            'lowerarm_r': (0, 0, 18),
            'thigh_l': (-4, 0, 6),
            'calf_l': (4, 0, 0),
            'thigh_r': (4, 0, -6),
            'calf_r': (3, 0, 0),
        }
        for bname, degs in pose_rot.items():
            pb = rig.pose.bones.get(bname)
            if pb:
                pb.rotation_euler = tuple(math.radians(a) for a in degs)

    bpy.ops.object.mode_set(mode='OBJECT')

    # Guarantee Blink = 0.0 on ALL renders (calm stoic expression!)
    if human.data.shape_keys:
        for kb in human.data.shape_keys.key_blocks:
            if kb.name != 'Basis':
                kb.value = 0.0


# ---------------------------------------------------------------------------
# Main Build Pipeline
# ---------------------------------------------------------------------------

def main():
    cc.clear_scene()

    # 1. Create Nekit base stylized human via MPFB2 (widest, stockiest powerhouse in the crew!)
    macro_overrides = {
        'gender': 1.0,
        'age': 0.28,
        'muscle': 0.72,
        'weight': 0.74,
        'proportions': 0.50,
        'height': 0.62,
        'race': {'caucasian': 1.0, 'asian': 0.0, 'african': 0.0},
    }
    targets_dict = {
        'head/head-round': 0.52,
        'head/head-fat-incr': 0.28,
        'chin/chin-width-incr': 0.30,
        'nose/nose-scale-vert-decr': 0.14,
        'nose/nose-point-width-incr': 0.14,
        'eyes/l-eye-scale-incr': 0.16,
        'eyes/r-eye-scale-incr': 0.16,
        'mouth/mouth-lowerlip-height-incr': 0.24,
        'mouth/mouth-upperlip-height-incr': 0.18,
        'torso/measure-shoulder-dist-incr': 0.65,
        'torso/measure-frontchest-dist-incr': 0.45,
        'torso/measure-waist-circ-incr': 0.35,
        'hands/l-hand-scale-incr': 0.45,
        'hands/r-hand-scale-incr': 0.45,
        'feet/l-foot-scale-incr': 0.45,
        'feet/r-foot-scale-incr': 0.45,
    }

    human, rig, landmarks = cc.create_stylized_human(
        name="Nekit_Body",
        macro_overrides=macro_overrides,
        targets_dict=targets_dict,
        target_height=1.82,
        head_stylize_scale=1.13,
    )

    # 2. Stylized dark eyes with catchlights
    eyes = cc.create_stylized_eyes(
        "Nekit", rig, landmarks,
        iris_hex='#24150E',
        iris_light_hex='#4D2D1B',
    )

    # 3. Deep dark-chestnut / almost-black hair & thick dense eyebrows
    mat_hair = cc.make_stylized_material(
        "Nekit_Hair_Mat", '#241E1C', '#120F0E',
        roughness=0.66, rim_strength=0.26, rim_hex='#A8B8C8',
        z_min=1.45, z_max=1.86, gradient_strength=0.25, ao_strength=0.35
    )
    brows = cc.create_stylized_eyebrows("Nekit_Eyebrows", human, rig, landmarks, mat_hair, thickness=0.0068)
    hair = build_nekit_hair(human, rig, landmarks, mat_hair)

    # 4. Outfit + ZAO H-Harness + Yellow Boots + Pink Squeaky Toy Easter Egg
    garments = build_nekit_outfit(human, rig, landmarks)

    # 5. Skin material with warm blush & defined lips
    mat_skin = cc.make_skin_material(
        name="Nekit_Skin_Mat",
        skin_hex='#E5C5B5',
        shadow_hex='#C29B8A',
        blush_hex='#D88A7E',
        lip_hex='#BD726A',
        human=human,
        landmarks=landmarks,
        mole_offset=None,
    )
    human.data.materials.clear()
    human.data.materials.append(mat_skin)

    all_char_meshes = [human, brows, hair] + eyes + garments

    # 6. Verify poly budget <= 15,000 tris!
    total_tris, breakdown = cc.count_tris(all_char_meshes)
    print(f"[INFO] Total tris: {total_tris}")
    for k, v in sorted(breakdown.items(), key=lambda x: -x[1]):
        print(f"       {k}: {v} tris")

    if total_tris > 14200:
        garment_tris = sum(breakdown.get(g.name, 0) for g in garments)
        target_garment_tris = max(2500, 13400 - (total_tris - garment_tris))
        excess_ratio = max(0.32, min(0.90, target_garment_tris / max(1, garment_tris)))
        for g in garments:
            if len(g.data.polygons) > 150:
                bpy.context.view_layer.objects.active = g
                arm_m = next((m for m in g.modifiers if m.type == 'ARMATURE'), None)
                if arm_m:
                    arm_m.show_viewport = False
                dec = g.modifiers.new("BudgetClamp", 'DECIMATE')
                dec.ratio = excess_ratio
                bpy.ops.object.modifier_apply(modifier=dec.name)
                if arm_m:
                    arm_m.show_viewport = True
        total_tris, breakdown = cc.count_tris(all_char_meshes)
        print(f"[INFO] Clamped total tris: {total_tris}")

    # 7. Export Unity Humanoid FBX (Rest Pose, Scale 1.0)
    cc.export_unity_fbx(FBX_PATH, rig, all_char_meshes)
    print(f"[INFO] Exported FBX: {FBX_PATH}")

    # 8. Setup studio lighting & save Nekit.blend (clean rest pose)
    cam, studio_objs = cc.setup_studio_scene(use_cycles=False)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print(f"[INFO] Saved Blend: {BLEND_PATH}")

    # 9. Render Showcase views + Face Closeup
    tmp_dir = os.path.join(OUT_DIR, "_tmp_renders")
    os.makedirs(tmp_dir, exist_ok=True)
    p_front = os.path.join(tmp_dir, "front.png")
    p_34 = os.path.join(tmp_dir, "three_quarter.png")
    p_prof = os.path.join(tmp_dir, "profile.png")
    p_pose = os.path.join(tmp_dir, "pose.png")

    cc.render_view(cam, p_front, 540, 960, location=(0.0, -3.80, 0.96), target=(0.0, 0.0, 0.92), lens=58.0)
    cc.render_view(cam, p_34, 540, 960, location=(2.45, -2.90, 0.98), target=(0.0, 0.0, 0.92), lens=58.0)
    cc.render_view(cam, p_prof, 540, 960, location=(3.80, 0.0, 0.96), target=(0.0, 0.0, 0.92), lens=58.0)

    head_z = (landmarks['eye_l']['center'].z + landmarks['lips']['center'].z) * 0.5 + 0.018
    cc.render_view(cam, CLOSEUP_PATH, 1024, 1024, location=(0.08, -0.84, head_z + 0.01), target=(0.0, -0.02, head_z), lens=80.0)

    set_nekit_pose(rig, human, active=True)
    cc.render_view(cam, p_pose, 540, 960, location=(1.45, -3.40, 0.94), target=(0.0, 0.0, 0.92), lens=58.0)
    set_nekit_pose(rig, human, active=False)

    # 10. Compose 1920x1080 Showcase sheet
    cc.compose_showcase_sheet(
        out_path=SHOWCASE_PATH,
        title="ZAO POSLEDNIY ULOV  |  #02 NEKIT",
        subtitle=f"HEIGHT: 1.82M  |  TRIS: {total_tris} / 15000  |  RIG: GAME ENGINE HUMANOID (53 BONES)  |  BLENDSHAPES: 4",
        panels=[
            ("REFERENCE PHOTO", PHOTO_PATH),
            ("FRONT", p_front),
            ("3/4 VIEW", p_34),
            ("PROFILE", p_prof),
            ("POSE", p_pose),
        ],
    )
    print(f"[INFO] Saved Showcase: {SHOWCASE_PATH}")
    print(f"[INFO] Saved Closeup:  {CLOSEUP_PATH}")
    print(f"[SUMMARY] TRIS={total_tris}, BONES={len(rig.data.bones)}, BLENDSHAPES={landmarks['expressions']}")


if __name__ == '__main__':
    main()
