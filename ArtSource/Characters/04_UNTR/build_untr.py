"""
Character #04: UNTR ("Indie Tech / Blind-Cast Specialist" - ZAO POSLEDNIY ULOV)
Builds UNTR.blend, UNTR.fbx (Unity Humanoid, <= 15k tris),
UNTR_Showcase.png (1920x1080 comparison sheet), and UNTR_FaceCloseup.png.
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

PHOTO_PATH = r"C:/Users/igor/.gemini/antigravity/brain/fc59cc1d-6569-4bd1-b1b0-b21127e78400/.user_uploaded/media_1797776093590_02948446.jpg"
OUT_DIR = SCRIPT_DIR
BLEND_PATH = os.path.join(OUT_DIR, "UNTR.blend")
FBX_PATH = os.path.join(OUT_DIR, "UNTR.fbx")
SHOWCASE_PATH = os.path.join(OUT_DIR, "UNTR_Showcase.png")
CLOSEUP_PATH = os.path.join(OUT_DIR, "UNTR_FaceCloseup.png")


# ---------------------------------------------------------------------------
# Procedural Crisp Pixel Textures (QR Tag #04 & Hoodie Chest Print "ULOV 26")
# ---------------------------------------------------------------------------

def create_qr_tag04_texture():
    """White official ZAO inventory tag #04 with crisp QR code (easter egg to photo tag + wall QR!)."""
    w, h = 256, 384
    arr = np.zeros((h, w, 4), dtype=np.float32)

    paper = cc.hex_to_srgb_float('#F2EFE6')
    arr[:, :, 0] = paper[0]
    arr[:, :, 1] = paper[1]
    arr[:, :, 2] = paper[2]
    arr[:, :, 3] = 1.0

    orange = cc.hex_to_srgb_float('#FF6B1A') + (1.0,)
    dark = cc.hex_to_srgb_float('#1C2026') + (1.0,)
    yellow = cc.hex_to_srgb_float('#F2C924') + (1.0,)

    # Top ZAO header strip & tag hole
    arr[h - 68:h, :] = orange
    arr[:14, :] = yellow
    arr[:, :8] = dark
    arr[:, -8:] = dark

    cc.draw_text_rgba(arr, "ZAO #04", x=36, y_top=20, scale=4, color=(0.98, 0.97, 0.94, 1.0))
    cc.draw_text_rgba(arr, "UNTR", x=62, y_top=84, scale=5, color=dark)

    # Crisp stylized QR code block in the middle of the tag!
    qr_x0, qr_y0 = 44, 136  # from top
    cell = 11
    grid_n = 15
    rng = np.random.RandomState(404)
    qr = rng.randint(0, 2, size=(grid_n, grid_n))
    # Add 3 authentic QR finder squares (top-left, top-right, bottom-left)
    for fy, fx in [(0, 0), (0, grid_n - 5), (grid_n - 5, 0)]:
        qr[fy:fy + 5, fx:fx + 5] = 1
        qr[fy + 1:fy + 4, fx + 1:fx + 4] = 0
        qr[fy + 2, fx + 2] = 1

    for r in range(grid_n):
        for c in range(grid_n):
            if qr[r, c] == 1:
                px = qr_x0 + c * cell
                py_top = qr_y0 + r * cell
                py = h - py_top - cell
                arr[py:py + cell, px:px + cell] = dark

    cc.draw_text_rgba(arr, "ID:0004", x=46, y_top=322, scale=4, color=orange)

    img = bpy.data.images.new("UNTR_QRTag04_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


def create_hoodie_print_texture():
    """Vintage white/red chest graphic 'ULOV 26' matching UNTR's navy zip-hoodie."""
    w, h = 512, 160
    arr = np.zeros((h, w, 4), dtype=np.float32)

    navy = cc.hex_to_srgb_float('#2E3A4E')
    arr[:, :, 0] = navy[0]
    arr[:, :, 1] = navy[1]
    arr[:, :, 2] = navy[2]
    arr[:, :, 3] = 1.0

    cream = cc.hex_to_srgb_float('#EDEAE4') + (1.0,)
    red = cc.hex_to_srgb_float('#C4353B') + (1.0,)

    # Red underline accent + bold cream text "ULOV 26"
    arr[24:36, 36:w - 36] = red
    cc.draw_text_rgba(arr, "ULOV 26", x=54, y_top=36, scale=10, color=cream)

    img = bpy.data.images.new("UNTR_HoodiePrint_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


# ---------------------------------------------------------------------------
# UNTR's Signature MASSIVE Fluffy Light-Brown/Ash-Chestnut Mop Hair Covering Eyes!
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


def _add_fluffy_strand(curve_data, human, head_center, pts_rc):
    spline = curve_data.splines.new('NURBS')
    spline.points.add(len(pts_rc) - 1)
    for i, (x, y, z, r, clr) in enumerate(pts_rc):
        p = _project_outside_head(human, head_center, Vector((x, y, z)), clr)
        spline.points[i].co = (p.x, p.y, p.z, 1.0)
        spline.points[i].radius = r
    spline.use_endpoint_u = True
    spline.order_u = min(4, len(pts_rc))
    spline.resolution_u = 4


def build_untr_hair(human, rig, landmarks: dict, hair_mat):
    """
    Build UNTR's iconic HUGE fluffy light-brown tousled hair mop:
    - Massive puffy dome on top & sides (instantly readable 30m silhouette!)
    - Thick layered bangs hanging ALL THE WAY DOWN OVER THE EYES to the nose bridge!
    - Clean nose tip, serious lips, and narrow chin visible underneath — 100% UNTR!
    """
    scalp = landmarks['scalp']
    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    lp = landmarks['lips']['center']
    head_top = landmarks['body']['max'].z
    cy = scalp['center'].y
    head_center = Vector((0.0, cy + 0.015, el.z + 0.032))
    forehead_y = min(el.y, er.y) - 0.024
    eye_z = el.z
    nose_mid_z = (el.z + lp.z) * 0.5 + 0.004

    # 1. Puffy inflated base hair cap (extra thick on top/crown for fluffy mop volume!)
    def cap_pred(c):
        if c.z > eye_z + 0.022 and c.y > forehead_y - 0.015:
            return True
        if c.z > eye_z - 0.048 and c.y > cy - 0.012:
            return True
        return False

    cap = cc.extract_garment_from_human(
        human, rig, "UNTR_HairCap",
        poly_predicate=cap_pred,
        inflate=0.032,  # big fluffy base volume!
        smooth_iters=8,
        smooth_factor=0.55,
        decimate_ratio=0.30,
        material=hair_mat,
    )

    # 2. Plump sculptural oval strand profile
    prof_data = bpy.data.curves.new("UNTRHairProfile", type='CURVE')
    prof_data.dimensions = '2D'
    pspline = prof_data.splines.new('POLY')
    n_seg = 6
    pspline.points.add(n_seg - 1)
    for i in range(n_seg):
        ang = 2.0 * math.pi * i / n_seg
        px = 0.025 * math.cos(ang)
        py = 0.015 * math.sin(ang)
        pspline.points[i].co = (px, py, 0.0, 1.0)
    pspline.use_cyclic_u = True
    prof_obj = bpy.data.objects.new("UNTRHairProfile", prof_data)
    bpy.context.collection.objects.link(prof_obj)

    hair_curve = bpy.data.curves.new("UNTR_HairStrands_Curve", type='CURVE')
    hair_curve.dimensions = '3D'
    hair_curve.bevel_mode = 'OBJECT'
    hair_curve.bevel_object = prof_obj
    hair_curve.use_fill_caps = True

    crown = Vector((0.0, cy + 0.005, head_top + 0.042))

    # 3. THICK LAYERED BANGS COMPLETELY COVERING FOREHEAD & EYES DOWN TO NOSE BRIDGE!
    # Outer layer (9 lush tousled locks hanging right over eyes with organic stagger)
    bang_specs = [
        # (start_x, mid_x, end_x, end_z, wave_dx, r_scale)
        (-0.078, -0.095, -0.088, eye_z - 0.012, -0.010, 1.05),
        (-0.056, -0.068, -0.058, eye_z - 0.018, 0.008, 1.08),
        (-0.036, -0.044, -0.032, nose_mid_z + 0.008, -0.008, 1.12),
        (-0.018, -0.020, -0.010, nose_mid_z + 0.004, 0.008, 1.15),
        (0.002, 0.006, 0.004, nose_mid_z + 0.010, -0.006, 1.12),
        (0.020, 0.026, 0.022, nose_mid_z + 0.002, 0.008, 1.15),
        (0.040, 0.048, 0.042, eye_z - 0.016, -0.008, 1.10),
        (0.060, 0.072, 0.064, eye_z - 0.018, 0.008, 1.08),
        (0.080, 0.096, 0.090, eye_z - 0.010, -0.008, 1.05),
    ]
    for sx, mx, ex, ez, wdx, rs in bang_specs:
        _add_fluffy_strand(hair_curve, human, head_center, [
            (sx * 0.65, cy - 0.005, head_top + 0.028, 1.00 * rs, 0.028),
            (mx, forehead_y - 0.018, eye_z + 0.066, 1.28 * rs, 0.034),
            (ex + wdx, forehead_y - 0.026, eye_z + 0.022, 1.05 * rs, 0.028),
            (ex, forehead_y - 0.018, ez, 0.16 * rs, 0.020),
        ])

    # 4. HUGE FLUFFY TOP & SIDE TOUSLED MOP LOCKS (iconic mushroom/indie cloud volume!)
    for sign in (1.0, -1.0):
        # Upper-side fluffy puff lock
        _add_fluffy_strand(hair_curve, human, head_center, [
            (sign * 0.025, cy - 0.010, head_top + 0.042, 1.15, 0.034),
            (sign * 0.098, cy - 0.024, eye_z + 0.062, 1.48, 0.038),
            (sign * 0.128, cy - 0.012, eye_z + 0.012, 1.40, 0.036),
            (sign * 0.118, cy + 0.002, eye_z - 0.034, 0.50, 0.024),
        ])
        # Mid-side fluffy volume lock covering ears
        _add_fluffy_strand(hair_curve, human, head_center, [
            (sign * 0.030, cy + 0.015, head_top + 0.040, 1.18, 0.034),
            (sign * 0.108, cy + 0.018, eye_z + 0.052, 1.52, 0.038),
            (sign * 0.130, cy + 0.034, eye_z - 0.004, 1.42, 0.036),
            (sign * 0.106, cy + 0.042, eye_z - 0.054, 0.48, 0.022),
        ])
        # Back-side fluffy lock
        _add_fluffy_strand(hair_curve, human, head_center, [
            (sign * 0.026, cy + 0.036, head_top + 0.034, 1.15, 0.032),
            (sign * 0.088, cy + 0.068, eye_z + 0.038, 1.45, 0.036),
            (sign * 0.098, cy + 0.088, eye_z - 0.018, 1.32, 0.032),
            (sign * 0.074, cy + 0.088, eye_z - 0.068, 0.48, 0.020),
        ])

    # 5. Center-back & crown towering fluffy locks
    for bx in (-0.040, 0.0, 0.040):
        _add_fluffy_strand(hair_curve, human, head_center, [
            (bx * 0.5, crown.y, crown.z + 0.008, 1.25, 0.036),
            (bx * 1.1, cy + 0.085, eye_z + 0.042, 1.48, 0.036),
            (bx * 1.1, cy + 0.108, eye_z - 0.018, 1.32, 0.032),
            (bx * 0.85, cy + 0.096, eye_z - 0.072, 0.52, 0.020),
        ])

    # Top crown messy tousled volume waves (smooth rounded mop dome, no separate crest!)
    for sx in (-0.038, 0.0, 0.038):
        _add_fluffy_strand(hair_curve, human, head_center, [
            (sx * 0.7, forehead_y + 0.010, head_top + 0.022, 0.98, 0.028),
            (sx, cy - 0.005, head_top + 0.036, 1.35, 0.032),
            (sx * 1.1, cy + 0.056, head_top + 0.022, 1.30, 0.030),
            (sx * 0.9, cy + 0.100, eye_z + 0.034, 0.72, 0.024),
        ])

    strands_obj = bpy.data.objects.new("UNTR_HairStrands", hair_curve)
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
    hair.name = "UNTR_Hair"

    dec = hair.modifiers.new("HairDecimate", 'DECIMATE')
    dec.ratio = 0.62
    bpy.ops.object.modifier_apply(modifier=dec.name)

    cc.set_smooth_shading(hair)
    cc.bind_to_bone(hair, rig, 'head')
    return hair


# ---------------------------------------------------------------------------
# UNTR's Outfit: Navy Zip-Hoodie + Taupe Tee + Wide Denim Jeans + Burgundy Boots + ZAO Tool Belt & QR Tag!
# ---------------------------------------------------------------------------

def build_untr_outfit(human, rig, landmarks: dict):
    neck_z = landmarks['neck']['center'].z
    pelvis_z = landmarks['pelvis']['center'].z
    sh_l = landmarks['shoulder_l']['center']
    sh_r = landmarks['shoulder_r']['center']
    elb_l = landmarks['elbow_l']['center']
    elb_r = landmarks['elbow_r']['center']
    hand_l = landmarks['hand_l']['center']
    hand_r = landmarks['hand_r']['center']
    ankle_l = landmarks['ankle_l']['center']
    el = landmarks['eye_l']['center']
    cy = landmarks['scalp']['center'].y

    # Materials from CHARACTER_CARDS.md HEX table
    mat_navy = cc.make_stylized_material(
        "UNTR_NavyHoodie_Mat", '#2E3A4E', '#1C2433',
        roughness=0.84, rim_strength=0.20, rim_hex='#9EB4CC',
        z_min=0.75, z_max=1.62, gradient_strength=0.22
    )
    mat_navy_rib = cc.make_stylized_material(
        "UNTR_NavyRib_Mat", '#232D3D', '#141A24', roughness=0.86, rim_strength=0.16
    )
    mat_taupe = cc.make_stylized_material(
        "UNTR_TaupeTee_Mat", '#9E9386', '#70675D', roughness=0.84, rim_strength=0.15
    )
    mat_denim = cc.make_stylized_material(
        "UNTR_RawDenim_Mat", '#354150', '#202833',
        roughness=0.82, rim_strength=0.20, rim_hex='#A0B4C8',
        z_min=0.05, z_max=1.08, gradient_strength=0.24
    )
    mat_boots = cc.make_stylized_material(
        "UNTR_BurgundyBoots_Mat", '#632F32', '#3D1A1C',
        roughness=0.44, metallic=0.05, rim_strength=0.24, rim_hex='#C88A8E',
        z_min=0.0, z_max=0.18, gradient_strength=0.22
    )
    mat_boot_sole = cc.make_stylized_material(
        "UNTR_BootSole_Mat", '#1E2024', '#0F1012', roughness=0.62, rim_strength=0.14
    )
    mat_yellow_stitch = cc.make_stylized_material(
        "UNTR_YellowStitch_Mat", '#D9A738', '#9E751C', roughness=0.52, rim_strength=0.22
    )
    mat_toolbelt = cc.make_stylized_material(
        "ZAO_ToolBeltYellow_Mat", '#F2C924', '#B89312',
        roughness=0.52, rim_strength=0.28, rim_hex='#FFF2B0'
    )
    mat_pouch = cc.make_stylized_material(
        "ZAO_PouchDark_Mat", '#23272E', '#121519', roughness=0.58, rim_strength=0.18
    )
    mat_armband = cc.make_stylized_material(
        "ZAO_ArmbandOrange_Mat", '#FF6B1A', '#C4480B',
        roughness=0.52, rim_strength=0.26, rim_hex='#FFD5B0'
    )
    mat_red_emb = cc.make_stylized_material(
        "UNTR_RedCross_Mat", '#C4353B', '#7A1E22', roughness=0.72, rim_strength=0.18
    )
    mat_silver = cc.make_stylized_material(
        "UNTR_SilverChain_Mat", '#C8D0D8', '#788088', roughness=0.26, metallic=0.88, rim_strength=0.25
    )

    garments = []

    # 1. TAUPE UNDERSHIRT COLLAR (visible inside open V-neck of navy zip-hoodie!)
    def taupe_pred(c):
        return (neck_z - 0.14) <= c.z <= (neck_z + 0.005) and c.y < 0.01 and abs(c.x) < 0.12

    taupe_tee = cc.extract_garment_from_human(
        human, rig, "UNTR_TaupeTee",
        poly_predicate=taupe_pred,
        inflate=0.010,
        smooth_iters=6,
        smooth_factor=0.45,
        decimate_ratio=0.35,
        material=mat_taupe,
    )
    garments.append(taupe_tee)

    # 2. BAGGY OVERSIZED NAVY ZIP-HOODIE (#2E3A4E) with open V-neck collar, folded hood behind neck, print & red sleeve cross!
    arm_dir_l = (hand_l - elb_l).normalized()
    arm_dir_r = (hand_r - elb_r).normalized()
    wrist_l = hand_l - arm_dir_l * 0.082
    wrist_r = hand_r - arm_dir_r * 0.082

    def hoodie_pred(c):
        if c.z < pelvis_z - 0.035 or c.z > neck_z + 0.006:
            return False
        if (c - wrist_l).dot(arm_dir_l) > 0.0 and c.x > 0.16:
            return False
        if (c - wrist_r).dot(arm_dir_r) > 0.0 and c.x < -0.16:
            return False
        # Open V-neck cutout at upper chest so taupe tee peeks through!
        if c.y < -0.015 and c.z > neck_z - 0.115:
            v_half_w = 0.018 + (c.z - (neck_z - 0.115)) * 0.55
            if abs(c.x) < v_half_w:
                return False
        return True

    hoodie = cc.extract_garment_from_human(
        human, rig, "UNTR_NavyZipHoodie",
        poly_predicate=hoodie_pred,
        inflate=0.032,  # baggy oversized hoodie fit!
        smooth_iters=14,
        smooth_factor=0.56,
        decimate_ratio=0.24,
        solidify_thickness=0.006,
        material=mat_navy,
    )
    garments.append(hoodie)

    # Folded hood resting down behind neck/shoulders (classic zip-hoodie silhouette!)
    bpy.ops.mesh.primitive_torus_add(
        major_segments=18, minor_segments=7,
        major_radius=0.105, minor_radius=0.030,
        location=(0.0, landmarks['neck']['center'].y + 0.032, neck_z - 0.032)
    )
    hood_down = bpy.context.active_object
    hood_down.name = "UNTR_FoldedHood"
    hood_down.rotation_euler = (math.radians(24), 0.0, 0.0)
    hood_down.scale = (1.12, 1.05, 0.85)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    hood_down.data.materials.append(mat_navy)
    cc.set_smooth_shading(hood_down)
    cc.bind_to_bone(hood_down, rig, 'spine_03')
    garments.append(hood_down)

    # Ribbed cuffs on both wrists + silver chain bracelet on left wrist (from photo!)
    for side, w_pos, a_dir, bone in [
        ('L', wrist_l, arm_dir_l, 'lowerarm_l'),
        ('R', wrist_r, arm_dir_r, 'lowerarm_r'),
    ]:
        cuff_pos = w_pos - a_dir * 0.012
        bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.044, depth=0.046, location=cuff_pos)
        cuff = bpy.context.active_object
        cuff.name = f"UNTR_HoodieCuff_{side}"
        cuff.rotation_euler = a_dir.to_track_quat('Z', 'Y').to_euler()
        cuff.data.materials.append(mat_navy_rib)
        cc.set_smooth_shading(cuff)
        cc.bind_to_bone(cuff, rig, bone)
        garments.append(cuff)

    # Silver chain bracelet on left wrist (+X)
    brac_pos = wrist_l + arm_dir_l * 0.018
    bpy.ops.mesh.primitive_torus_add(
        major_segments=16, minor_segments=6,
        major_radius=0.038, minor_radius=0.005,
        location=brac_pos
    )
    brac = bpy.context.active_object
    brac.name = "UNTR_SilverBracelet"
    brac.rotation_euler = arm_dir_l.to_track_quat('Z', 'Y').to_euler()
    brac.data.materials.append(mat_silver)
    cc.set_smooth_shading(brac)
    cc.bind_to_bone(brac, rig, 'lowerarm_l')
    garments.append(brac)

    # Front metallic zipper line (flush outside baggy hoodie chest!)
    zip_bot = pelvis_z - 0.025
    zip_top = neck_z - 0.115
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.172, (zip_bot + zip_top) * 0.5))
    zipper = bpy.context.active_object
    zipper.name = "UNTR_Zipper"
    zipper.scale = (0.011, 0.014, max(0.10, zip_top - zip_bot))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    zipper.data.materials.append(mat_silver)
    cc.bind_to_bone(zipper, rig, 'spine_02')
    garments.append(zipper)

    # Chest vintage white/red graphic print panel ("ULOV 26") using Plane+Solidify for upright crisp UV!
    print_img = create_hoodie_print_texture()
    mat_print = cc.make_image_material("UNTR_HoodiePrint_Mat", print_img, roughness=0.82)
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.0, -0.176, pelvis_z + 0.215))
    print_card = bpy.context.active_object
    print_card.name = "UNTR_ChestPrint"
    print_card.rotation_euler = (math.radians(86), 0.0, 0.0)
    print_card.scale = (0.215, 0.068, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    sol_p = print_card.modifiers.new("Solidify", 'SOLIDIFY')
    sol_p.thickness = 0.004
    bpy.ops.object.modifier_apply(modifier=sol_p.name)
    print_card.data.materials.append(mat_print)
    cc.bind_to_bone(print_card, rig, 'spine_02')
    garments.append(print_card)

    # Small red embroidered cross badge on right sleeve (-X) (easter egg from photo!)
    cross_pos = (sh_r + elb_r) * 0.5 + Vector((-0.048, -0.052, 0.0))
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=cross_pos)
    c1 = bpy.context.active_object
    c1.name = "UNTR_RedCrossV"
    c1.scale = (0.012, 0.014, 0.042)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    c1.data.materials.append(mat_red_emb)
    cc.bind_to_bone(c1, rig, 'upperarm_r')
    garments.append(c1)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=cross_pos)
    c2 = bpy.context.active_object
    c2.name = "UNTR_RedCrossH"
    c2.scale = (0.036, 0.014, 0.012)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    c2.data.materials.append(mat_red_emb)
    cc.bind_to_bone(c2, rig, 'upperarm_r')
    garments.append(c2)

    # 3. WIDE STRAIGHT RAW-DENIM JEANS (#354150) — baggy legs down to boots!
    def jeans_pred(c):
        return (ankle_l.z - 0.025) <= c.z <= (pelvis_z + 0.055) and abs(c.x) < 0.28

    jeans = cc.extract_garment_from_human(
        human, rig, "UNTR_WideJeans",
        poly_predicate=jeans_pred,
        inflate=0.028,  # wide baggy raw-denim fit!
        smooth_iters=14,
        smooth_factor=0.58,
        decimate_ratio=0.25,
        solidify_thickness=0.005,
        material=mat_denim,
    )
    # Keep legs straight & wide all the way down to ankles
    for v in jeans.data.vertices:
        if v.co.z < ankle_l.z + 0.35:
            t = max(0.0, (ankle_l.z + 0.35 - v.co.z) / 0.35)
            cx_leg = ankle_l.x if v.co.x > 0 else -ankle_l.x
            v.co.x = cx_leg + (v.co.x - cx_leg) * (1.0 + 0.24 * t)
            v.co.y = ankle_l.y + (v.co.y - ankle_l.y) * (1.0 + 0.20 * t)
    jeans.data.update()
    garments.append(jeans)

    # 4. BURGUNDY DR. MARTENS LEATHER BOOTS (#632F32) + DARK SOLE + YELLOW WELT STITCHING!
    def boots_pred(c):
        return c.z <= (ankle_l.z + 0.050)

    boots = cc.extract_garment_from_human(
        human, rig, "UNTR_BurgundyBoots",
        poly_predicate=boots_pred,
        inflate=0.026,
        smooth_iters=18,
        smooth_factor=0.60,
        decimate_ratio=0.18,
        solidify_thickness=0.004,
        material=mat_boots,
    )
    for v in boots.data.vertices:
        if v.co.z < 0.018:
            v.co.z = 0.0
    boots.data.update()
    garments.append(boots)

    # Dark rubber sole + iconic Dr. Martens yellow welt ring
    def sole_pred(c):
        return c.z <= 0.026

    sole = cc.extract_garment_from_human(
        human, rig, "UNTR_BootSole",
        poly_predicate=sole_pred,
        inflate=0.032,
        smooth_iters=10,
        smooth_factor=0.50,
        decimate_ratio=0.15,
        material=mat_boot_sole,
    )
    for v in sole.data.vertices:
        if v.co.z < 0.012:
            v.co.z = 0.0
    sole.data.update()
    garments.append(sole)

    def stitch_pred(c):
        return 0.022 <= c.z <= 0.034

    stitch = cc.extract_garment_from_human(
        human, rig, "UNTR_YellowBootWelt",
        poly_predicate=stitch_pred,
        inflate=0.034,
        smooth_iters=8,
        smooth_factor=0.50,
        decimate_ratio=0.15,
        material=mat_yellow_stitch,
    )
    garments.append(stitch)

    # 5. BRIGHT YELLOW ZAO TOOL BELT (#F2C924) + POUCH + ORANGE LEFT ARMBAND + QR TAG #04!
    belt_z = pelvis_z - 0.022

    def belt_pred(c):
        return abs(c.z - belt_z) <= 0.024 and abs(c.x) < 0.28

    toolbelt = cc.extract_garment_from_human(
        human, rig, "UNTR_ZAOToolBelt",
        poly_predicate=belt_pred,
        inflate=0.044,  # cleanly wraps over lower hem of zip-hoodie!
        smooth_iters=8,
        smooth_factor=0.48,
        decimate_ratio=0.35,
        solidify_thickness=0.008,
        material=mat_toolbelt,
    )
    garments.append(toolbelt)

    # Tackle/tool pouch on right hip (-X)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-0.185, -0.055, belt_z - 0.035))
    pouch = bpy.context.active_object
    pouch.name = "UNTR_ToolPouch"
    pouch.scale = (0.052, 0.095, 0.105)
    pouch.rotation_euler = (0.0, 0.0, math.radians(-14))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bev = pouch.modifiers.new("Bevel", 'BEVEL')
    bev.width = 0.006
    bev.segments = 1
    bpy.ops.object.modifier_apply(modifier=bev.name)
    pouch.data.materials.append(mat_pouch)
    cc.set_smooth_shading(pouch)
    cc.bind_to_bone(pouch, rig, 'pelvis')
    garments.append(pouch)

    # Orange signal armband on left upper sleeve (+X)
    armband_pos = (sh_l + elb_l) * 0.5
    upper_dir_l = (elb_l - sh_l).normalized()
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.088, depth=0.068, location=armband_pos)
    armband = bpy.context.active_object
    armband.name = "UNTR_Armband_L"
    armband.rotation_euler = upper_dir_l.to_track_quat('Z', 'Y').to_euler()
    armband.data.materials.append(mat_armband)
    cc.set_smooth_shading(armband)
    cc.bind_to_bone(armband, rig, 'upperarm_l')
    garments.append(armband)

    # EASTER EGG: Large white official ZAO Inventory QR-Code Tag #04 (Plane+Solidify for upright crisp QR UV!)
    tag_img = create_qr_tag04_texture()
    mat_tag = cc.make_image_material("UNTR_QRTag04_Mat", tag_img, roughness=0.40)
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.098, -0.168, belt_z - 0.092))
    qr_tag = bpy.context.active_object
    qr_tag.name = "UNTR_QRTag04"
    qr_tag.rotation_euler = (math.radians(94), math.radians(-5), math.radians(14))
    qr_tag.scale = (0.074, 0.114, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    sol_t = qr_tag.modifiers.new("Solidify", 'SOLIDIFY')
    sol_t.thickness = 0.006
    bpy.ops.object.modifier_apply(modifier=sol_t.name)
    qr_tag.data.materials.append(mat_tag)
    cc.bind_to_bone(qr_tag, rig, 'pelvis')
    garments.append(qr_tag)

    # 6. DELETE HIDDEN BODY POLYGONS (torso, arms, legs, feet, AND scalp under huge hair mop!)
    def hide_body_pred(c):
        # Hide upper scalp & back of head completely buried under UNTR_Hair
        if c.z > el.z + 0.050 and c.y > cy - 0.025:
            return True
        if c.z > el.z - 0.025 and c.y > cy + 0.040:
            return True
        # Keep face + neck
        if c.z > neck_z - 0.035:
            return False
        # Keep hands sticking out of hoodie cuffs
        if (c - wrist_l).dot(arm_dir_l) > -0.025 and c.x > 0.16:
            return False
        if (c - wrist_r).dot(arm_dir_r) > -0.025 and c.x < -0.16:
            return False
        return True

    cc.delete_hidden_body_polys(human, hide_body_pred)
    cc.decimate_body_preserving_shapekeys(human, target_ratio=0.32, protect_face_z=neck_z + 0.015)

    return garments


# ---------------------------------------------------------------------------
# Posing for Showcase Render (Relaxed Indie Slouch Stance, Blink=0!)
# ---------------------------------------------------------------------------

def set_untr_pose(rig, human, active: bool):
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='POSE')
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    if active:
        pose_rot = {
            'spine_01': (4, 0, -5),
            'spine_02': (5, 0, -4),
            'head': (4, 0, 10),  # relaxed cool indie tilt looking out from under giant bangs!
            'upperarm_l': (8, 8, -20),
            'lowerarm_l': (0, 0, -28),
            'upperarm_r': (10, -8, 18),
            'lowerarm_r': (0, 0, 20),
            'thigh_l': (-5, 0, 5),
            'calf_l': (5, 0, 0),
            'thigh_r': (4, 0, -5),
            'calf_r': (3, 0, 0),
        }
        for bname, degs in pose_rot.items():
            pb = rig.pose.bones.get(bname)
            if pb:
                pb.rotation_euler = tuple(math.radians(a) for a in degs)

    bpy.ops.object.mode_set(mode='OBJECT')

    # Strictly Blink = 0 on all renders!
    if human.data.shape_keys:
        for kb in human.data.shape_keys.key_blocks:
            if kb.name != 'Basis':
                kb.value = 0.0


# ---------------------------------------------------------------------------
# Main Build Pipeline
# ---------------------------------------------------------------------------

def main():
    cc.clear_scene()

    # 1. Create UNTR base stylized human (tall, slim, narrow angular face, defined straight nose!)
    macro_overrides = {
        'gender': 1.0,
        'age': 0.25,
        'muscle': 0.36,
        'weight': 0.28,
        'proportions': 0.58,
        'height': 0.74,
        'race': {'caucasian': 1.0, 'asian': 0.0, 'african': 0.0},
    }
    targets_dict = {
        'head/head-scale-horiz-decr': 0.25,
        'head/head-fat-decr': 0.40,
        'chin/chin-triangle': 0.35,
        'chin/chin-width-decr': 0.25,
        'nose/nose-scale-vert-incr': 0.16,
        'nose/nose-scale-horiz-decr': 0.16,
        'nose/nose-hump-decr': 0.18,
        'mouth/mouth-scale-horiz-decr': 0.14,
        'mouth/mouth-lowerlip-height-incr': 0.18,
        'torso/measure-shoulder-dist-decr': 0.15,
        'torso/measure-waist-circ-decr': 0.32,
        'hands/l-hand-scale-incr': 0.40,
        'hands/r-hand-scale-incr': 0.40,
        'feet/l-foot-scale-incr': 0.38,
        'feet/r-foot-scale-incr': 0.38,
    }

    human, rig, landmarks = cc.create_stylized_human(
        name="UNTR_Body",
        macro_overrides=macro_overrides,
        targets_dict=targets_dict,
        target_height=1.85,
        head_stylize_scale=1.13,
    )

    # 2. Eyes (present & properly rigged beneath the iconic bangs!)
    eyes = cc.create_stylized_eyes(
        "UNTR", rig, landmarks,
        iris_hex='#3D2B1F',
        iris_light_hex='#75553C',
    )

    # 3. Warm light-brown / ash-chestnut hair material + brows + MASSIVE fluffy mop hair!
    mat_hair = cc.make_stylized_material(
        "UNTR_Hair_Mat", '#7D634C', '#4D3828',
        roughness=0.68, rim_strength=0.26, rim_hex='#DEC8B0',
        z_min=1.50, z_max=1.92, gradient_strength=0.28, ao_strength=0.36
    )
    brows = cc.create_stylized_eyebrows("UNTR_Eyebrows", human, rig, landmarks, mat_hair, thickness=0.0048)
    hair = build_untr_hair(human, rig, landmarks, mat_hair)

    # 4. Outfit + ZAO Yellow Tool Belt + Orange Armband + QR Tag #04 + Burgundy Boots!
    garments = build_untr_outfit(human, rig, landmarks)

    # 5. Skin material (warm blush on nose/cheeks, compact defined lips)
    mat_skin = cc.make_skin_material(
        name="UNTR_Skin_Mat",
        skin_hex='#E8C3AE',
        shadow_hex='#C49780',
        blush_hex='#DC887A',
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

    # 8. Setup studio lighting & save UNTR.blend (clean rest pose)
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

    cc.render_view(cam, p_front, 540, 960, location=(0.0, -3.90, 0.98), target=(0.0, 0.0, 0.94), lens=58.0)
    cc.render_view(cam, p_34, 540, 960, location=(2.55, -2.95, 1.00), target=(0.0, 0.0, 0.94), lens=58.0)
    cc.render_view(cam, p_prof, 540, 960, location=(3.90, 0.0, 0.98), target=(0.0, 0.0, 0.94), lens=58.0)

    head_z = (landmarks['eye_l']['center'].z + landmarks['lips']['center'].z) * 0.5 + 0.028
    cc.render_view(cam, CLOSEUP_PATH, 1024, 1024, location=(0.08, -0.88, head_z + 0.01), target=(0.0, -0.02, head_z), lens=78.0)

    set_untr_pose(rig, human, active=True)
    cc.render_view(cam, p_pose, 540, 960, location=(1.45, -3.50, 0.98), target=(0.0, 0.0, 0.94), lens=58.0)
    set_untr_pose(rig, human, active=False)

    # 10. Compose 1920x1080 Showcase sheet
    cc.compose_showcase_sheet(
        out_path=SHOWCASE_PATH,
        title="ZAO POSLEDNIY ULOV  |  #04 UNTR",
        subtitle=f"HEIGHT: 1.85M  |  TRIS: {total_tris} / 15000  |  RIG: GAME ENGINE HUMANOID (53 BONES)  |  BLENDSHAPES: 4",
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
