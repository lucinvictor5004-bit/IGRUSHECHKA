"""
Character #01: IGOR ("Senior Shift Lead" - ZAO POSLEDNIY ULOV)
Builds Igor.blend, Igor.fbx (Unity Humanoid, <= 15k tris),
Igor_Showcase.png (1920x1080 comparison sheet), and Igor_FaceCloseup.png.
"""

import os
import sys
import math
import bpy
import bmesh
import numpy as np
from mathutils import Vector, Euler

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
PIPELINE_DIR = os.path.abspath(os.path.join(SCRIPT_DIR, '..', '_pipeline'))
if PIPELINE_DIR not in sys.path:
    sys.path.insert(0, PIPELINE_DIR)

import char_common as cc

PHOTO_PATH = r"C:/Users/igor/.gemini/antigravity/brain/fc59cc1d-6569-4bd1-b1b0-b21127e78400/.user_uploaded/media_1797776063283_923b3594.jpg"
OUT_DIR = SCRIPT_DIR
BLEND_PATH = os.path.join(OUT_DIR, "Igor.blend")
FBX_PATH = os.path.join(OUT_DIR, "Igor.fbx")
SHOWCASE_PATH = os.path.join(OUT_DIR, "Igor_Showcase.png")
CLOSEUP_PATH = os.path.join(OUT_DIR, "Igor_FaceCloseup.png")


# ---------------------------------------------------------------------------
# Procedural Crisp Pixel Textures (Physical Depth Map & Badge #01)
# ---------------------------------------------------------------------------

def create_depth_map_texture():
    """Generate a hand-painted style 'Physical Depth Map' texture (easter egg to wall map behind Igor)."""
    w, h = 256, 256
    arr = np.zeros((h, w, 4), dtype=np.float32)

    ocean = cc.hex_to_srgb_float('#7EC0D8')
    arr[:, :, 0] = ocean[0]
    arr[:, :, 1] = ocean[1]
    arr[:, :, 2] = ocean[2]
    arr[:, :, 3] = 1.0

    paper = cc.hex_to_srgb_float('#EFE7D4')
    arr[:12, :, :3] = paper
    arr[-12:, :, :3] = paper
    arr[:, :10, :3] = paper
    arr[:, -10:, :3] = paper

    land1 = cc.hex_to_srgb_float('#DEB66F')
    land2 = cc.hex_to_srgb_float('#8CAE6E')
    yy, xx = np.mgrid[0:h, 0:w]
    m1 = ((xx - 170) / 72.0) ** 2 + ((yy - 145) / 58.0) ** 2 < 1.0
    m2 = ((xx - 195) / 48.0) ** 2 + ((yy - 178) / 42.0) ** 2 < 1.0
    m3 = ((xx - 72) / 44.0) ** 2 + ((yy - 155) / 50.0) ** 2 < 1.0
    arr[m1 | m3, :3] = land1
    arr[m2, :3] = land2

    # Dark whale silhouette in upper-left ocean (direct reference to photo!)
    whale = cc.hex_to_srgb_float('#1F2D3A')
    wm = ((xx - 85) / 24.0) ** 2 + ((yy - 205) / 12.0) ** 2 < 1.0
    wt = ((xx - 110) / 11.0) ** 2 + ((yy - 212) / 7.0) ** 2 < 1.0
    arr[wm | wt, :3] = whale

    # Red marker 'X' marks ("TUT KLYUET")
    red = cc.hex_to_srgb_float('#E02E26')
    for cx, cy in [(125, 115), (165, 195), (68, 98)]:
        for d in range(-14, 15):
            for t in (-2, -1, 0, 1, 2):
                if 0 <= cy + d < h and 0 <= cx + d + t < w:
                    arr[cy + d, cx + d + t, :3] = red
                if 0 <= cy + d < h and 0 <= cx - d + t < w:
                    arr[cy + d, cx - d + t, :3] = red

    for fx in (85, 170):
        arr[:, fx - 1:fx + 2, :3] *= 0.84

    img = bpy.data.images.new("Igor_DepthMap_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


def create_badge_texture():
    """Generate a crisp corporate badge texture: ZAO / #01."""
    w, h = 256, 320
    arr = np.zeros((h, w, 4), dtype=np.float32)

    paper = cc.hex_to_srgb_float('#EFECE6')
    arr[:, :, 0] = paper[0]
    arr[:, :, 1] = paper[1]
    arr[:, :, 2] = paper[2]
    arr[:, :, 3] = 1.0

    orange = cc.hex_to_srgb_float('#FF6B1A') + (1.0,)
    dark = cc.hex_to_srgb_float('#23272E') + (1.0,)
    arr[h - 76:h, :] = orange
    arr[:12, :] = dark
    arr[:, :10] = orange
    arr[:, -10:] = orange

    cc.draw_text_rgba(arr, "ZAO ULOV", x=28, y_top=22, scale=4, color=(0.98, 0.97, 0.94, 1.0))
    cc.draw_text_rgba(arr, "#01", x=44, y_top=118, scale=9, color=dark)
    cc.draw_text_rgba(arr, "IGOR", x=62, y_top=220, scale=5, color=orange)

    img = bpy.data.images.new("Igor_Badge01_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


# ---------------------------------------------------------------------------
# Igor's Stylized Sculpted Hair (Surface-Conformant Curtain Bangs, 0% Clipping!)
# ---------------------------------------------------------------------------

def _project_outside_head(human, head_center: Vector, pt: Vector, clearance: float):
    """
    Guarantee a hair control point lies strictly OUTSIDE the skull mesh by
    projecting onto the nearest skull surface and pushing outward by `clearance`.
    """
    ok, loc, norm, _ = human.closest_point_on_mesh(pt)
    if not ok:
        return pt
    out_dir = (loc - head_center)
    if out_dir.length < 1e-4:
        out_dir = norm
    out_dir = (out_dir.normalized() * 0.65 + norm.normalized() * 0.35).normalized()
    # If pt is already further out than loc + clearance, keep it; otherwise push outside
    cur_dist = (pt - head_center).length
    min_dist = (loc - head_center).length + clearance
    if cur_dist < min_dist:
        return loc + out_dir * clearance
    return pt


def _add_hair_strand(curve_data, human, head_center, points_with_radius_clearance):
    """Add a smooth sculpted NURBS strand guaranteed to float cleanly outside the skull."""
    spline = curve_data.splines.new('NURBS')
    spline.points.add(len(points_with_radius_clearance) - 1)
    for i, (x, y, z, r, clr) in enumerate(points_with_radius_clearance):
        p = _project_outside_head(human, head_center, Vector((x, y, z)), clr)
        spline.points[i].co = (p.x, p.y, p.z, 1.0)
        spline.points[i].radius = r
    spline.use_endpoint_u = True
    spline.order_u = min(4, len(points_with_radius_clearance))
    spline.resolution_u = 4


def build_igor_hair(human, rig, landmarks: dict, hair_mat):
    """
    Build Igor's signature dark-chestnut curtain hairstyle:
    - Snug inflated hair cap covering upper scalp & back of head
    - Lush sculpted curtain bangs framing forehead down to just above brows
      with clean center part (matching Igor's photo!)
    - Neat sideburns covering upper ears, rounded straight locks to mid-neck in back
    """
    scalp = landmarks['scalp']
    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    head_top = landmarks['body']['max'].z
    cy = scalp['center'].y
    head_center = Vector((0.0, cy + 0.015, el.z + 0.030))
    forehead_y = min(el.y, er.y) - 0.018
    brow_z = el.z + 0.025

    # 1. Base hair cap extracted from upper/back scalp (soft natural hairline, no high bald triangle)
    def cap_pred(c):
        hairline_z = brow_z + 0.032 - min(0.022, abs(c.x) * 0.28)
        if c.z > hairline_z and c.y > forehead_y - 0.012:
            return True
        if c.z > el.z - 0.055 and c.y > cy - 0.005:
            return True
        return False

    cap = cc.extract_garment_from_human(
        human, rig, "Igor_HairCap",
        poly_predicate=cap_pred,
        inflate=0.016,
        smooth_iters=8,
        smooth_factor=0.52,
        decimate_ratio=0.35,
        material=hair_mat,
    )

    # 2. Elliptical profile curve for soft sculptural strands (6-sided oval)
    prof_data = bpy.data.curves.new("HairStrandProfile", type='CURVE')
    prof_data.dimensions = '2D'
    pspline = prof_data.splines.new('POLY')
    n_seg = 6
    pspline.points.add(n_seg - 1)
    for i in range(n_seg):
        ang = 2.0 * math.pi * i / n_seg
        px = 0.024 * math.cos(ang)
        py = 0.013 * math.sin(ang)
        pspline.points[i].co = (px, py, 0.0, 1.0)
    pspline.use_cyclic_u = True
    prof_obj = bpy.data.objects.new("HairStrandProfile", prof_data)
    bpy.context.collection.objects.link(prof_obj)

    hair_curve = bpy.data.curves.new("Igor_HairStrands_Curve", type='CURVE')
    hair_curve.dimensions = '3D'
    hair_curve.bevel_mode = 'OBJECT'
    hair_curve.bevel_object = prof_obj
    hair_curve.use_fill_caps = True

    crown = Vector((0.0, cy + 0.010, head_top + 0.018))
    part_x = 0.005

    # 3. Sculpted curtain bangs & framing locks (natural soft curtain part matching Igor's photo!)
    for sign in (1.0, -1.0):
        # Inner curtain lock: starts lower near forehead center, drapes softly above brow
        _add_hair_strand(hair_curve, human, head_center, [
            (part_x + sign * 0.003, forehead_y + 0.010, brow_z + 0.055, 0.72, 0.015),
            (sign * 0.026, forehead_y - 0.010, brow_z + 0.036, 1.05, 0.016),
            (sign * 0.052, forehead_y - 0.010, brow_z + 0.014, 0.92, 0.015),
            (sign * 0.068, forehead_y + 0.008, brow_z - 0.008, 0.34, 0.012),
        ])
        # Secondary curtain lock (neat compact framing over temples)
        _add_hair_strand(hair_curve, human, head_center, [
            (part_x + sign * 0.008, forehead_y + 0.028, head_top + 0.006, 0.88, 0.016),
            (sign * 0.042, forehead_y - 0.004, brow_z + 0.042, 1.15, 0.018),
            (sign * 0.072, forehead_y + 0.016, brow_z + 0.008, 0.98, 0.016),
            (sign * 0.080, forehead_y + 0.042, el.z - 0.018, 0.36, 0.013),
        ])
        # Temple / sideburn lock cleanly framing upper ear
        _add_hair_strand(hair_curve, human, head_center, [
            (sign * 0.018, cy - 0.005, head_top + 0.012, 0.95, 0.016),
            (sign * 0.074, cy - 0.022, brow_z + 0.030, 1.15, 0.018),
            (sign * 0.088, cy - 0.008, el.z - 0.002, 0.90, 0.016),
            (sign * 0.084, cy + 0.004, el.z - 0.036, 0.35, 0.013),
        ])
        # Over-ear volume lock
        _add_hair_strand(hair_curve, human, head_center, [
            (sign * 0.024, cy + 0.018, head_top + 0.012, 0.98, 0.016),
            (sign * 0.080, cy + 0.018, brow_z + 0.020, 1.20, 0.018),
            (sign * 0.084, cy + 0.038, el.z - 0.024, 0.95, 0.016),
            (sign * 0.070, cy + 0.056, el.z - 0.066, 0.40, 0.013),
        ])
        # Back-side lock reaching mid-neck
        _add_hair_strand(hair_curve, human, head_center, [
            (sign * 0.022, cy + 0.034, head_top + 0.010, 0.98, 0.016),
            (sign * 0.068, cy + 0.066, brow_z + 0.010, 1.22, 0.018),
            (sign * 0.066, cy + 0.086, el.z - 0.034, 0.98, 0.016),
            (sign * 0.050, cy + 0.086, el.z - 0.082, 0.42, 0.013),
        ])

    # Center-back locks (3 lush locks to mid-neck)
    for bx in (-0.032, 0.0, 0.032):
        _add_hair_strand(hair_curve, human, head_center, [
            (bx * 0.5, crown.y + 0.014, crown.z, 1.10, 0.018),
            (bx * 1.1, cy + 0.082, brow_z + 0.014, 1.35, 0.020),
            (bx * 1.05, cy + 0.102, el.z - 0.034, 1.15, 0.018),
            (bx * 0.85, cy + 0.092, el.z - 0.088, 0.55, 0.014),
        ])

    # Top crown dome locks (smooth rounded silhouette, zero flatness)
    for sx in (-0.026, 0.026):
        _add_hair_strand(hair_curve, human, head_center, [
            (sx * 0.45, forehead_y + 0.025, head_top + 0.005, 0.90, 0.018),
            (sx, cy - 0.005, head_top + 0.022, 1.30, 0.022),
            (sx * 1.1, cy + 0.052, head_top + 0.010, 1.25, 0.020),
            (sx * 0.9, cy + 0.092, brow_z + 0.012, 0.72, 0.016),
        ])

    strands_obj = bpy.data.objects.new("Igor_HairStrands", hair_curve)
    bpy.context.collection.objects.link(strands_obj)

    bpy.ops.object.select_all(action='DESELECT')
    strands_obj.select_set(True)
    bpy.context.view_layer.objects.active = strands_obj
    bpy.ops.object.convert(target='MESH')
    strands_obj.data.materials.append(hair_mat)

    bpy.data.objects.remove(prof_obj, do_unlink=True)
    bpy.data.curves.remove(prof_data, do_unlink=True)

    # Join cap + strands into single clean Igor_Hair mesh
    bpy.ops.object.select_all(action='DESELECT')
    cap.select_set(True)
    strands_obj.select_set(True)
    bpy.context.view_layer.objects.active = strands_obj
    bpy.ops.object.join()
    hair = bpy.context.active_object
    hair.name = "Igor_Hair"

    # Light decimate to keep hair crisp & low-poly (~1500-1800 tris)
    dec = hair.modifiers.new("HairDecimate", 'DECIMATE')
    dec.ratio = 0.62
    bpy.ops.object.modifier_apply(modifier=dec.name)

    cc.set_smooth_shading(hair)
    cc.bind_to_bone(hair, rig, 'head')
    return hair


# ---------------------------------------------------------------------------
# Igor's Outfit + ZAO Workwear + Physical Depth Map Easter Egg
# ---------------------------------------------------------------------------

def build_igor_outfit(human, rig, landmarks: dict):
    """Build terracotta sweatshirt, grey camo pants, open ZAO vest, belt+badge #01, rubber boots, depth map."""
    neck_z = landmarks['neck']['center'].z
    pelvis_z = landmarks['pelvis']['center'].z
    sh_l = landmarks['shoulder_l']['center']
    hand_l = landmarks['hand_l']['center']
    hand_r = landmarks['hand_r']['center']
    elb_l = landmarks['elbow_l']['center']
    elb_r = landmarks['elbow_r']['center']
    ankle_l = landmarks['ankle_l']['center']
    el = landmarks['eye_l']['center']
    cy = landmarks['scalp']['center'].y

    mat_sweatshirt = cc.make_stylized_material(
        "Igor_Sweatshirt_Mat", '#6E3224', '#471D14',
        roughness=0.84, rim_strength=0.18, z_min=0.75, z_max=1.60, gradient_strength=0.22
    )
    mat_sweat_rib = cc.make_stylized_material(
        "Igor_SweatRib_Mat", '#5A261A', '#38150D',
        roughness=0.86, rim_strength=0.15, z_min=0.75, z_max=1.60
    )
    mat_camo = cc.make_camo_material(
        "Igor_CamoPants_Mat", '#7A7C7E', '#525457', '#A3A09C', '#393B3E'
    )
    mat_vest = cc.make_stylized_material(
        "ZAO_Vest_Mat", '#FF6B1A', '#C4480B',
        roughness=0.60, rim_strength=0.28, rim_hex='#FFD5B0', z_min=0.80, z_max=1.55, gradient_strength=0.20
    )
    mat_reflect = cc.make_stylized_material(
        "ZAO_Reflective_Mat", '#E2E9EE', '#9EAAB5',
        roughness=0.28, metallic=0.35, rim_strength=0.35, emission_strength=0.18
    )
    mat_boots = cc.make_stylized_material(
        "ZAO_Boots_Mat", '#2E3532', '#1B201E',
        roughness=0.42, metallic=0.05, rim_strength=0.24, z_min=0.0, z_max=0.45, gradient_strength=0.25
    )
    mat_boot_trim = cc.make_stylized_material(
        "ZAO_BootTrim_Mat", '#FF6B1A', '#C4480B',
        roughness=0.45, rim_strength=0.22
    )
    mat_belt = cc.make_stylized_material(
        "ZAO_Belt_Mat", '#23272E', '#121519',
        roughness=0.52, metallic=0.10, rim_strength=0.18
    )
    mat_buckle = cc.make_stylized_material(
        "ZAO_Buckle_Mat", '#9AA3AD', '#58606A',
        roughness=0.32, metallic=0.78, rim_strength=0.22
    )

    garments = []

    # 1. TERRACOTTA SWEATSHIRT (torso + long sleeves cleanly ending at wrists)
    arm_dir_l = (hand_l - elb_l).normalized()
    arm_dir_r = (hand_r - elb_r).normalized()
    wrist_l = hand_l - arm_dir_l * 0.082
    wrist_r = hand_r - arm_dir_r * 0.082

    def sweat_pred(c):
        if c.z < pelvis_z - 0.035 or c.z > neck_z + 0.006:
            return False
        # Cut off cleanly at wrists so hands are completely free!
        if (c - wrist_l).dot(arm_dir_l) > 0.0 and c.x > 0.15:
            return False
        if (c - wrist_r).dot(arm_dir_r) > 0.0 and c.x < -0.15:
            return False
        # Clean round collar cutout
        if c.z > neck_z - 0.032 and c.y < -0.025 and abs(c.x) < 0.055:
            return False
        return True

    sweatshirt = cc.extract_garment_from_human(
        human, rig, "Igor_Sweatshirt",
        poly_predicate=sweat_pred,
        inflate=0.014,
        smooth_iters=10,
        smooth_factor=0.52,
        decimate_ratio=0.26,
        solidify_thickness=0.004,
        material=mat_sweatshirt,
    )
    garments.append(sweatshirt)

    # Sweatshirt ribbed collar
    bpy.ops.mesh.primitive_torus_add(
        major_segments=20, minor_segments=7,
        major_radius=0.072, minor_radius=0.013,
        location=(0.0, landmarks['neck']['center'].y - 0.008, neck_z - 0.016)
    )
    collar = bpy.context.active_object
    collar.name = "Igor_SweatCollar"
    collar.rotation_euler = (math.radians(16), 0.0, 0.0)
    collar.scale = (1.02, 1.08, 0.90)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    collar.data.materials.append(mat_sweat_rib)
    cc.set_smooth_shading(collar)
    cc.bind_to_bone(collar, rig, 'spine_03')
    garments.append(collar)

    # Sweatshirt ribbed cuffs positioned strictly at wrists (no hand overlap!)
    for side, w_pos, a_dir, bone in [
        ('L', wrist_l, arm_dir_l, 'lowerarm_l'),
        ('R', wrist_r, arm_dir_r, 'lowerarm_r'),
    ]:
        cuff_pos = w_pos - a_dir * 0.010
        bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.043, depth=0.046, location=cuff_pos)
        cuff = bpy.context.active_object
        cuff.name = f"Igor_SweatCuff_{side}"
        cuff.rotation_euler = a_dir.to_track_quat('Z', 'Y').to_euler()
        cuff.data.materials.append(mat_sweat_rib)
        cc.set_smooth_shading(cuff)
        cc.bind_to_bone(cuff, rig, bone)
        garments.append(cuff)

    # 2. GREY CAMO PANTS (waist down to mid-calf, tucked into boots)
    boot_top_z = ankle_l.z + 0.25

    def pants_pred(c):
        return (boot_top_z - 0.045) <= c.z <= (pelvis_z + 0.075) and abs(c.x) < 0.26

    pants = cc.extract_garment_from_human(
        human, rig, "Igor_CamoPants",
        poly_predicate=pants_pred,
        inflate=0.017,
        smooth_iters=12,
        smooth_factor=0.55,
        decimate_ratio=0.32,
        material=mat_camo,
    )
    garments.append(pants)

    # 3. HIGH OLIVE-GRAPHITE RUBBER BOOTS + CONFORMAL ORANGE TRIM (#FF6B1A)
    def boots_pred(c):
        return c.z <= (boot_top_z + 0.015)

    boots = cc.extract_garment_from_human(
        human, rig, "Igor_Boots",
        poly_predicate=boots_pred,
        inflate=0.025,
        smooth_iters=10,
        smooth_factor=0.55,
        decimate_ratio=0.22,
        solidify_thickness=0.005,
        material=mat_boots,
    )
    for v in boots.data.vertices:
        if v.co.z < 0.018:
            v.co.z = 0.0
    boots.data.update()
    garments.append(boots)

    # Conformal orange top cuff band & sole welt extracted directly from boot zone (0% floating!)
    def boot_trim_pred(c):
        top_band = (boot_top_z - 0.016) <= c.z <= (boot_top_z + 0.016)
        sole_band = 0.004 <= c.z <= 0.026
        return top_band or sole_band

    boot_trim = cc.extract_garment_from_human(
        human, rig, "Igor_BootTrim",
        poly_predicate=boot_trim_pred,
        inflate=0.032,
        smooth_iters=6,
        smooth_factor=0.45,
        decimate_ratio=0.14,
        solidify_thickness=0.003,
        material=mat_boot_trim,
    )
    garments.append(boot_trim)

    # 4. OPEN ORANGE SIGNAL VEST ZAO (#FF6B1A) — ends cleanly above belt!
    vest_max_x = abs(sh_l.x) - 0.015
    belt_z = pelvis_z + 0.005

    def vest_pred(c):
        if c.z < belt_z + 0.028 or c.z > neck_z - 0.015:
            return False
        if abs(c.x) > vest_max_x:
            return False
        if c.y < 0.0:
            open_half_w = 0.068 + max(0.0, (c.z - (pelvis_z + 0.20)) * 0.14)
            if abs(c.x) < open_half_w:
                return False
        return True

    vest = cc.extract_garment_from_human(
        human, rig, "Igor_ZAOVest",
        poly_predicate=vest_pred,
        inflate=0.026,
        smooth_iters=8,
        smooth_factor=0.50,
        decimate_ratio=0.30,
        solidify_thickness=0.007,
        material=mat_vest,
    )
    garments.append(vest)

    # Two horizontal reflective stripes on vest
    stripe1_z = belt_z + 0.072
    stripe2_z = belt_z + 0.155
    stripe_h = 0.020

    def stripe_pred(c):
        if not vest_pred(c):
            return False
        return abs(c.z - stripe1_z) <= stripe_h or abs(c.z - stripe2_z) <= stripe_h

    stripes = cc.extract_garment_from_human(
        human, rig, "Igor_VestStripes",
        poly_predicate=stripe_pred,
        inflate=0.035,
        smooth_iters=4,
        smooth_factor=0.40,
        decimate_ratio=0.40,
        solidify_thickness=0.002,
        material=mat_reflect,
    )
    garments.append(stripes)

    # Chest pocket on left panel (+X) + Easter Egg "Physical Depth Map" sticking out clearly!
    chest_z = pelvis_z + 0.285
    pocket_x = 0.118
    pocket_y = -0.154
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(pocket_x, pocket_y, chest_z))
    pocket = bpy.context.active_object
    pocket.name = "Igor_VestPocket"
    pocket.scale = (0.078, 0.024, 0.086)
    pocket.rotation_euler = (math.radians(-6), math.radians(4), math.radians(16))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bev = pocket.modifiers.new("Bevel", 'BEVEL')
    bev.width = 0.004
    bev.segments = 1
    bpy.ops.object.modifier_apply(modifier=bev.name)
    pocket.data.materials.append(mat_vest)
    cc.set_smooth_shading(pocket)
    cc.bind_to_bone(pocket, rig, 'spine_03')
    garments.append(pocket)

    map_img = create_depth_map_texture()
    mat_map = cc.make_image_material("Igor_DepthMap_Mat", map_img, roughness=0.76)
    bpy.ops.mesh.primitive_cube_add(
        size=1.0,
        location=(pocket_x + 0.005, pocket_y - 0.004, chest_z + 0.068)
    )
    dmap = bpy.context.active_object
    dmap.name = "Igor_DepthMap"
    dmap.scale = (0.068, 0.009, 0.088)
    dmap.rotation_euler = (math.radians(-10), math.radians(-14), math.radians(18))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    dmap.data.materials.append(mat_map)
    cc.bind_to_bone(dmap, rig, 'spine_03')
    garments.append(dmap)

    # 5. GRAPHITE BELT + BUCKLE + CORPORATE BADGE #01 (cleanly visible below vest!)
    def belt_pred(c):
        return abs(c.z - belt_z) <= 0.022 and abs(c.x) < 0.24

    belt = cc.extract_garment_from_human(
        human, rig, "Igor_Belt",
        poly_predicate=belt_pred,
        inflate=0.025,
        smooth_iters=4,
        smooth_factor=0.45,
        decimate_ratio=0.40,
        solidify_thickness=0.008,
        material=mat_belt,
    )
    garments.append(belt)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.148, belt_z))
    buckle = bpy.context.active_object
    buckle.name = "Igor_BeltBuckle"
    buckle.scale = (0.060, 0.020, 0.048)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bev_b = buckle.modifiers.new("Bevel", 'BEVEL')
    bev_b.width = 0.004
    bev_b.segments = 1
    bpy.ops.object.modifier_apply(modifier=bev_b.name)
    buckle.data.materials.append(mat_buckle)
    cc.set_smooth_shading(buckle)
    cc.bind_to_bone(buckle, rig, 'pelvis')
    garments.append(buckle)

    # Corporate Badge #01 hanging cleanly from belt on right hip (-X)
    badge_img = create_badge_texture()
    mat_badge = cc.make_image_material("Igor_Badge01_Mat", badge_img, roughness=0.32)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-0.152, -0.118, belt_z - 0.072))
    badge = bpy.context.active_object
    badge.name = "Igor_Badge01"
    badge.scale = (0.066, 0.008, 0.088)
    badge.rotation_euler = (math.radians(6), math.radians(4), math.radians(-28))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    badge.data.materials.append(mat_badge)
    cc.bind_to_bone(badge, rig, 'pelvis')
    garments.append(badge)

    # 6. DELETE HIDDEN BODY POLYGONS (torso, arms, legs, feet + scalp hidden under hair!)
    def hide_body_pred(c):
        # Hide back/top of skull completely covered by Igor_HairCap
        if c.z > el.z + 0.065 and c.y > cy - 0.015:
            return True
        if c.z > el.z - 0.020 and c.y > cy + 0.045:
            return True
        # Keep head + neck above collar
        if c.z > neck_z - 0.036:
            return False
        # Keep hands + wrist overlap
        if (c - wrist_l).dot(arm_dir_l) > -0.028 and c.x > 0.15:
            return False
        if (c - wrist_r).dot(arm_dir_r) > -0.028 and c.x < -0.15:
            return False
        return True

    cc.delete_hidden_body_polys(human, hide_body_pred)

    # Decimate remaining body (mainly dense MPFB2 hands & neck) while preserving face detail & all 4 Shape Keys!
    cc.decimate_body_preserving_shapekeys(human, target_ratio=0.30, protect_face_z=neck_z + 0.015)

    return garments


# ---------------------------------------------------------------------------
# Posing for Showcase Render (Reset before FBX/Blend Save!)
# ---------------------------------------------------------------------------

def set_igor_pose(rig, human, active: bool):
    """Confident shift-lead stance for showcase render, or clean neutral rest pose."""
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='POSE')
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    if active:
        pose_rot = {
            'spine_01': (4, 0, -6),
            'spine_02': (3, 0, -4),
            'head': (-3, 0, 12),
            'upperarm_l': (6, 4, -22),
            'lowerarm_l': (0, 0, -24),
            'upperarm_r': (8, -6, 20),
            'lowerarm_r': (0, 0, 26),
            'thigh_l': (-5, 0, 5),
            'calf_l': (6, 0, 0),
            'thigh_r': (5, 0, -5),
            'calf_r': (3, 0, 0),
        }
        for bname, degs in pose_rot.items():
            pb = rig.pose.bones.get(bname)
            if pb:
                pb.rotation_euler = tuple(math.radians(a) for a in degs)

    bpy.ops.object.mode_set(mode='OBJECT')

    if human.data.shape_keys:
        for kb in human.data.shape_keys.key_blocks:
            if kb.name != 'Basis':
                kb.value = 0.0
        if active and 'Smile' in human.data.shape_keys.key_blocks:
            human.data.shape_keys.key_blocks['Smile'].value = 0.35


# ---------------------------------------------------------------------------
# Main Build Pipeline
# ---------------------------------------------------------------------------

def main():
    cc.clear_scene()

    # 1. Create Igor base stylized human via MPFB2
    macro_overrides = {
        'gender': 1.0,
        'age': 0.28,
        'muscle': 0.48,
        'weight': 0.36,
        'proportions': 0.55,
        'height': 0.55,
        'race': {'caucasian': 1.0, 'asian': 0.0, 'african': 0.0},
    }
    targets_dict = {
        'head/head-oval': 0.55,
        'head/head-scale-vert-incr': 0.14,
        'head/head-fat-decr': 0.26,
        'chin/chin-width-decr': 0.18,
        'chin/chin-height-incr': 0.10,
        'eyes/l-eye-scale-incr': 0.22,
        'eyes/r-eye-scale-incr': 0.22,
        'nose/nose-scale-horiz-decr': 0.14,
        'nose/nose-point-width-decr': 0.10,
        'nose/nose-hump-decr': 0.22,
        'mouth/mouth-cupidsbow-incr': 0.35,
        'mouth/mouth-scale-horiz-decr': 0.08,
        'torso/measure-shoulder-dist-incr': 0.28,
        'torso/measure-waist-circ-decr': 0.25,
        'hands/l-hand-scale-incr': 0.40,
        'hands/r-hand-scale-incr': 0.40,
        'feet/l-foot-scale-incr': 0.35,
        'feet/r-foot-scale-incr': 0.35,
    }

    human, rig, landmarks = cc.create_stylized_human(
        name="Igor_Body",
        macro_overrides=macro_overrides,
        targets_dict=targets_dict,
        target_height=1.80,
        head_stylize_scale=1.14,
    )

    # 2. Stylized dark-brown eyes with hand-painted catchlights
    eyes = cc.create_stylized_eyes(
        "Igor", rig, landmarks,
        iris_hex='#382115',
        iris_light_hex='#6E4226',
    )

    # 3. Hair material & sculpted 3D eyebrows + surface-conformant curtain hair
    mat_hair = cc.make_stylized_material(
        "Igor_Hair_Mat", '#4A352A', '#2B1D17',
        roughness=0.66, rim_strength=0.24, rim_hex='#C8B6A8',
        z_min=1.45, z_max=1.82, gradient_strength=0.25, ao_strength=0.35
    )
    brows = cc.create_stylized_eyebrows("Igor_Eyebrows", human, rig, landmarks, mat_hair)
    hair = build_igor_hair(human, rig, landmarks, mat_hair)

    # 4. Outfit + ZAO Workwear + Easter Egg Depth Map + Hidden Body Optimization & Decimation
    garments = build_igor_outfit(human, rig, landmarks)

    # 5. Bake FaceMask Vertex Color & Skin Material AFTER body optimization so vertex indices match 100%!
    mat_skin = cc.make_skin_material(
        name="Igor_Skin_Mat",
        skin_hex='#E8C1AE',
        shadow_hex='#C48F7B',
        blush_hex='#DC8478',
        lip_hex='#BD6F68',
        human=human,
        landmarks=landmarks,
        mole_offset=(-0.014, 0.0, 0.011),
    )
    human.data.materials.clear()
    human.data.materials.append(mat_skin)

    all_char_meshes = [human, brows, hair] + eyes + garments

    # 6. Verify poly budget <= 15,000 tris! (Target: 12,000 - 13,800 tris)
    total_tris, breakdown = cc.count_tris(all_char_meshes)
    print(f"[INFO] Total tris: {total_tris}")
    for k, v in sorted(breakdown.items(), key=lambda x: -x[1]):
        print(f"       {k}: {v} tris")

    if total_tris > 14200:
        garment_tris = sum(breakdown.get(g.name, 0) for g in garments)
        target_garment_tris = max(2500, 13400 - (total_tris - garment_tris))
        excess_ratio = max(0.35, min(0.90, target_garment_tris / max(1, garment_tris)))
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

    # 7. Export Unity Humanoid FBX (in clean Rest Pose, Scale 1.0)
    cc.export_unity_fbx(FBX_PATH, rig, all_char_meshes)
    print(f"[INFO] Exported FBX: {FBX_PATH}")

    # 8. Setup studio lighting & cameras, save Igor.blend (clean rest pose)
    cam, studio_objs = cc.setup_studio_scene(use_cycles=False)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print(f"[INFO] Saved Blend: {BLEND_PATH}")

    # 9. Render Showcase views + Face Closeup (well-framed full height with margin!)
    tmp_dir = os.path.join(OUT_DIR, "_tmp_renders")
    os.makedirs(tmp_dir, exist_ok=True)
    p_front = os.path.join(tmp_dir, "front.png")
    p_34 = os.path.join(tmp_dir, "three_quarter.png")
    p_prof = os.path.join(tmp_dir, "profile.png")
    p_pose = os.path.join(tmp_dir, "pose.png")

    cc.render_view(cam, p_front, 540, 960, location=(0.0, -3.75, 0.96), target=(0.0, 0.0, 0.92), lens=58.0)
    cc.render_view(cam, p_34, 540, 960, location=(2.45, -2.85, 0.98), target=(0.0, 0.0, 0.92), lens=58.0)
    cc.render_view(cam, p_prof, 540, 960, location=(3.75, 0.0, 0.96), target=(0.0, 0.0, 0.92), lens=58.0)

    # Face closeup (1024x1024)
    head_z = (landmarks['eye_l']['center'].z + landmarks['lips']['center'].z) * 0.5 + 0.020
    cc.render_view(cam, CLOSEUP_PATH, 1024, 1024, location=(0.08, -0.82, head_z + 0.02), target=(0.0, -0.02, head_z), lens=80.0)

    # Action Pose render (angled slightly toward Key Light so face is warmly lit!)
    set_igor_pose(rig, human, active=True)
    cc.render_view(cam, p_pose, 540, 960, location=(1.45, -3.35, 0.98), target=(0.0, 0.0, 0.92), lens=58.0)
    set_igor_pose(rig, human, active=False)

    # 10. Compose 1920x1080 Showcase comparison sheet
    cc.compose_showcase_sheet(
        out_path=SHOWCASE_PATH,
        title="ZAO POSLEDNIY ULOV  |  #01 IGOR",
        subtitle=f"HEIGHT: 1.80M  |  TRIS: {total_tris} / 15000  |  RIG: GAME ENGINE HUMANOID (53 BONES)  |  BLENDSHAPES: 4",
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
