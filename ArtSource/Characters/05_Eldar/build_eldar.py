"""
Character #05: ELDAR ("Freelance Commercial Director / Hustler" - ZAO POSLEDNIY ULOV)
Builds Eldar.blend, Eldar.fbx (Unity Humanoid, <= 15k tris),
Eldar_Showcase.png (1920x1080 comparison sheet), and Eldar_FaceCloseup.png.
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

PHOTO_PATH = r"C:/Users/igor/.gemini/antigravity/brain/fc59cc1d-6569-4bd1-b1b0-b21127e78400/.user_uploaded/media_1797776109737_39cbbc7b.jpg"
OUT_DIR = SCRIPT_DIR
BLEND_PATH = os.path.join(OUT_DIR, "Eldar.blend")
FBX_PATH = os.path.join(OUT_DIR, "Eldar.fbx")
SHOWCASE_PATH = os.path.join(OUT_DIR, "Eldar_Showcase.png")
CLOSEUP_PATH = os.path.join(OUT_DIR, "Eldar_FaceCloseup.png")


# ---------------------------------------------------------------------------
# Cyrillic 5x7 Pixel Font for Authentic "ПЕТУХИ НА ПЛЕМЯ" Box Text!
# ---------------------------------------------------------------------------

_CYR_5X7 = {
    'А': ["01110", "10001", "10001", "11111", "10001", "10001", "10001"],
    'Б': ["11111", "10000", "10000", "11110", "10001", "10001", "11110"],
    'В': ["11110", "10001", "10001", "11110", "10001", "10001", "11110"],
    'Е': ["11111", "10000", "10000", "11110", "10000", "10000", "11111"],
    'И': ["10001", "10011", "10101", "10101", "11001", "10001", "10001"],
    'Л': ["00111", "01001", "01001", "01001", "01001", "01001", "10001"],
    'М': ["10001", "11011", "10101", "10101", "10001", "10001", "10001"],
    'Н': ["10001", "10001", "10001", "11111", "10001", "10001", "10001"],
    'П': ["11111", "10001", "10001", "10001", "10001", "10001", "10001"],
    'Р': ["11110", "10001", "10001", "11110", "10000", "10000", "10000"],
    'С': ["01110", "10001", "10000", "10000", "10000", "10001", "01110"],
    'Т': ["11111", "00100", "00100", "00100", "00100", "00100", "00100"],
    'У': ["10001", "10001", "10001", "01111", "00001", "00010", "01100"],
    'Х': ["10001", "10001", "01010", "00100", "01010", "10001", "10001"],
    'Ц': ["10010", "10010", "10010", "10010", "10010", "11111", "00001"],
    'Я': ["01111", "10001", "10001", "01111", "00101", "01001", "10001"],
    '=': ["00000", "00000", "11111", "00000", "11111", "00000", "00000"],
    ',': ["00000", "00000", "00000", "00000", "00110", "00100", "01000"],
    '.': ["00000", "00000", "00000", "00000", "00000", "01100", "01100"],
    ' ': ["00000", "00000", "00000", "00000", "00000", "00000", "00000"],
}


def draw_cyr_text(canvas: np.ndarray, text: str, x: int, y_top: int, scale: int = 4, color=(0.08, 0.08, 0.08, 1.0)):
    h, w, _ = canvas.shape
    cx = x
    for ch in text.upper():
        glyph = _CYR_5X7.get(ch, cc._FONT_5X7.get(ch, _CYR_5X7[' ']))
        for row_idx, row in enumerate(glyph):
            for col_idx, bit in enumerate(row):
                if bit == '1':
                    px0 = cx + col_idx * scale
                    py_top = y_top + row_idx * scale
                    py0 = h - py_top - scale
                    if 0 <= py0 and py0 + scale <= h and 0 <= px0 and px0 + scale <= w:
                        canvas[py0:py0 + scale, px0:px0 + scale] = color
        cx += 6 * scale


# ---------------------------------------------------------------------------
# Procedural Crisp Textures (Roosters Box, Smiley-12 Pin, Badge #05, Bomber Patches)
# ---------------------------------------------------------------------------

def create_roosters_box_texture():
    """Cardboard backpack box texture with authentic marker text: ПЕТУХИ НА ПЛЕМЯ / 5,5 МЕСЯЦЕВ / ЦЕНА = 1000 РУБ."""
    w, h = 512, 384
    arr = np.zeros((h, w, 4), dtype=np.float32)

    kraft = cc.hex_to_srgb_float('#A68662')
    arr[:, :, 0] = kraft[0]
    arr[:, :, 1] = kraft[1]
    arr[:, :, 2] = kraft[2]
    arr[:, :, 3] = 1.0

    # Subtle horizontal corrugated cardboard fold seam & yellow ZAO waterproof tape strips!
    seam = cc.hex_to_srgb_float('#755B40')
    tape = cc.hex_to_srgb_float('#F2C924')
    arr[h // 2 - 3:h // 2 + 3, :, :3] = seam
    # Yellow ZAO tape around top and bottom edges
    arr[:22, :, :3] = tape
    arr[h - 22:, :, :3] = tape
    arr[:, :16, :3] = tape
    arr[:, w - 16:, :3] = tape

    ink = (0.08, 0.08, 0.08, 1.0)
    draw_cyr_text(arr, "ПЕТУХИ НА ПЛЕМЯ", x=34, y_top=46, scale=5, color=ink)
    draw_cyr_text(arr, "5,5 МЕСЯЦЕВ", x=106, y_top=116, scale=5, color=ink)
    draw_cyr_text(arr, "ЦЕНА = 1000 РУБ.", x=30, y_top=224, scale=5, color=ink)

    img = bpy.data.images.new("Eldar_RoostersBox_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


def create_badge05_texture():
    w, h = 256, 320
    arr = np.zeros((h, w, 4), dtype=np.float32)
    paper = cc.hex_to_srgb_float('#EFECE6')
    arr[:, :, :3] = paper
    arr[:, :, 3] = 1.0

    orange = cc.hex_to_srgb_float('#FF6B1A') + (1.0,)
    dark = cc.hex_to_srgb_float('#1E2126') + (1.0,)
    arr[h - 76:h, :] = orange
    arr[:12, :] = dark
    arr[:, :10] = orange
    arr[:, -10:] = orange

    cc.draw_text_rgba(arr, "ZAO ULOV", x=28, y_top=22, scale=4, color=(0.98, 0.97, 0.94, 1.0))
    cc.draw_text_rgba(arr, "#05", x=44, y_top=118, scale=9, color=dark)
    cc.draw_text_rgba(arr, "ELDAR", x=48, y_top=220, scale=5, color=orange)

    img = bpy.data.images.new("Eldar_Badge05_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


def create_smiley12_texture():
    """Yellow smiley badge with '12' (direct easter egg to giant yellow '12' smiley behind Eldar!)."""
    w, h = 128, 128
    arr = np.zeros((h, w, 4), dtype=np.float32)
    yel = cc.hex_to_srgb_float('#E8DC38')
    arr[:, :, :3] = yel
    arr[:, :, 3] = 1.0
    dark = (0.10, 0.10, 0.12, 1.0)
    cc.draw_text_rgba(arr, "12", x=34, y_top=24, scale=5, color=dark)
    # Smile arc below '12'
    yy, xx = np.mgrid[0:h, 0:w]
    dist = np.sqrt((xx - 64) ** 2 + (yy - 56) ** 2)
    arc = (dist > 26) & (dist < 34) & (yy < 48)
    arr[arc] = dark

    img = bpy.data.images.new("Eldar_Smiley12_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


def create_striped_patch_texture():
    """Red/white/blue striped rectangular bomber patch matching Eldar's right chest."""
    w, h = 128, 96
    arr = np.zeros((h, w, 4), dtype=np.float32)
    red = cc.hex_to_srgb_float('#C43B33')
    wht = cc.hex_to_srgb_float('#EDEAE4')
    blu = cc.hex_to_srgb_float('#233860')
    arr[:, :, 3] = 1.0
    for r in range(h):
        arr[r, :, :3] = red if (r // 16) % 2 == 0 else wht
    arr[h // 2:, :w // 2, :3] = blu
    # White border
    arr[:6, :, :3] = wht
    arr[-6:, :, :3] = wht
    arr[:, :6, :3] = wht
    arr[:, -6:, :3] = wht

    img = bpy.data.images.new("Eldar_PatchR_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


# ---------------------------------------------------------------------------
# Eldar's Messy Dark-Chestnut Curly Hair (Dynamic Hook-Curls Around Temples & Forehead)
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


def _add_curly_strand(curve_data, human, head_center, pts_rc):
    spline = curve_data.splines.new('NURBS')
    spline.points.add(len(pts_rc) - 1)
    for i, (x, y, z, r, clr) in enumerate(pts_rc):
        p = _project_outside_head(human, head_center, Vector((x, y, z)), clr)
        spline.points[i].co = (p.x, p.y, p.z, 1.0)
        spline.points[i].radius = r
    spline.use_endpoint_u = True
    spline.order_u = min(4, len(pts_rc))
    spline.resolution_u = 5


def build_eldar_hair(human, rig, landmarks: dict, hair_mat):
    """
    Build Eldar's signature tousled dark-chestnut curls:
    - Snug wavy base cap on top/back
    - Dynamic curly bangs across upper forehead (leaving eyes & confident smirk fully visible!)
    - Signature flicked-out hook curls flaring out behind ears & temples (just like his photo!)
    """
    scalp = landmarks['scalp']
    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    head_top = landmarks['body']['max'].z
    cy = scalp['center'].y
    head_center = Vector((0.0, cy + 0.015, el.z + 0.028))
    forehead_y = min(el.y, er.y) - 0.018
    brow_z = el.z + 0.026

    # 1. Base hair cap
    def cap_pred(c):
        if c.z > brow_z + 0.028 and c.y > forehead_y - 0.012:
            return True
        if c.z > el.z - 0.055 and c.y > cy - 0.008:
            return True
        return False

    cap = cc.extract_garment_from_human(
        human, rig, "Eldar_HairCap",
        poly_predicate=cap_pred,
        inflate=0.016,
        smooth_iters=8,
        smooth_factor=0.52,
        decimate_ratio=0.34,
        material=hair_mat,
    )

    # 2. Sculptural oval curl profile
    prof_data = bpy.data.curves.new("EldarCurlProfile", type='CURVE')
    prof_data.dimensions = '2D'
    ps = prof_data.splines.new('POLY')
    ps.points.add(5)
    for i in range(6):
        a = 2.0 * math.pi * i / 6
        ps.points[i].co = (0.019 * math.cos(a), 0.013 * math.sin(a), 0.0, 1.0)
    ps.use_cyclic_u = True
    prof_obj = bpy.data.objects.new("EldarCurlProfile", prof_data)
    bpy.context.collection.objects.link(prof_obj)

    hair_curve = bpy.data.curves.new("Eldar_HairStrands_Curve", type='CURVE')
    hair_curve.dimensions = '3D'
    hair_curve.bevel_mode = 'OBJECT'
    hair_curve.bevel_object = prof_obj
    hair_curve.use_fill_caps = True

    # 3. Tousled curly forehead bangs (lively wavy S-curls curving playfully left/right!)
    curl_bangs = [
        (-0.060, -0.082, -0.068, 0.004, -0.016),
        (-0.036, -0.052, -0.022, 0.014, 0.018),
        (-0.012, -0.024, 0.004, 0.018, -0.016),
        (0.014, 0.026, 0.008, 0.012, 0.018),
        (0.038, 0.056, 0.038, 0.014, -0.016),
        (0.062, 0.084, 0.072, 0.004, 0.016),
    ]
    for sx, mx, ex, dz_b, wdx in curl_bangs:
        _add_curly_strand(hair_curve, human, head_center, [
            (sx * 0.7, forehead_y + 0.036, head_top + 0.010, 0.80, 0.018),
            (mx, forehead_y - 0.010, brow_z + 0.048, 1.02, 0.020),
            (ex + wdx, forehead_y - 0.018, brow_z + 0.026, 0.86, 0.018),
            (ex, forehead_y - 0.008, brow_z + dz_b, 0.20, 0.014),
        ])

    # 4. SIGNATURE FLICKED-OUT SIDE HOOK-CURLS BEHIND EARS (matching Eldar's photo!)
    for sign in (1.0, -1.0):
        # Upper temple curl flicking outward
        _add_curly_strand(hair_curve, human, head_center, [
            (sign * 0.028, cy - 0.012, head_top + 0.016, 0.95, 0.018),
            (sign * 0.088, cy - 0.020, brow_z + 0.030, 1.18, 0.022),
            (sign * 0.104, cy - 0.008, el.z - 0.008, 1.05, 0.022),
            (sign * 0.126, cy - 0.002, el.z - 0.018, 0.32, 0.020),  # cute outward curl flick!
        ])
        # Mid-ear lower curl hooking outward near jaw/neck
        _add_curly_strand(hair_curve, human, head_center, [
            (sign * 0.030, cy + 0.014, head_top + 0.016, 1.00, 0.018),
            (sign * 0.094, cy + 0.016, brow_z + 0.018, 1.22, 0.022),
            (sign * 0.102, cy + 0.028, el.z - 0.032, 1.12, 0.022),
            (sign * 0.130, cy + 0.030, el.z - 0.048, 0.35, 0.022),  # iconic flicked curl!
        ])
        # Lower back-neck curl
        _add_curly_strand(hair_curve, human, head_center, [
            (sign * 0.026, cy + 0.036, head_top + 0.014, 1.00, 0.018),
            (sign * 0.080, cy + 0.064, brow_z + 0.010, 1.22, 0.020),
            (sign * 0.084, cy + 0.080, el.z - 0.042, 1.08, 0.020),
            (sign * 0.104, cy + 0.082, el.z - 0.072, 0.35, 0.018),
        ])

    # 5. Back & messy curly crown
    for bx in (-0.036, 0.0, 0.036):
        _add_curly_strand(hair_curve, human, head_center, [
            (bx * 0.5, cy + 0.014, head_top + 0.018, 1.05, 0.018),
            (bx * 1.1, cy + 0.082, brow_z + 0.012, 1.25, 0.020),
            (bx * 1.05, cy + 0.100, el.z - 0.036, 1.10, 0.020),
            (bx * 0.90, cy + 0.092, el.z - 0.082, 0.40, 0.016),
        ])

    for sx in (-0.032, 0.0, 0.032):
        _add_curly_strand(hair_curve, human, head_center, [
            (sx * 0.6, forehead_y + 0.016, head_top + 0.014, 0.92, 0.018),
            (sx, cy - 0.005, head_top + 0.028, 1.25, 0.022),
            (sx * 1.1, cy + 0.052, head_top + 0.014, 1.20, 0.020),
            (sx * 0.9, cy + 0.092, brow_z + 0.010, 0.65, 0.016),
        ])

    strands_obj = bpy.data.objects.new("Eldar_HairStrands", hair_curve)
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
    hair.name = "Eldar_Hair"

    dec = hair.modifiers.new("HairDecimate", 'DECIMATE')
    dec.ratio = 0.56
    bpy.ops.object.modifier_apply(modifier=dec.name)

    cc.set_smooth_shading(hair)
    cc.bind_to_bone(hair, rig, 'head')
    return hair


# ---------------------------------------------------------------------------
# Eldar's Outfit: Black MA-1 Bomber + Patches + Smiley "12" + Orange Belt #05 + Boots + ROOSTERS BOX BACKPACK!
# ---------------------------------------------------------------------------

def build_eldar_outfit(human, rig, landmarks: dict):
    neck_z = landmarks['neck']['center'].z
    pelvis_z = landmarks['pelvis']['center'].z
    sh_l = landmarks['shoulder_l']['center']
    elb_l = landmarks['elbow_l']['center']
    elb_r = landmarks['elbow_r']['center']
    hand_l = landmarks['hand_l']['center']
    hand_r = landmarks['hand_r']['center']
    ankle_l = landmarks['ankle_l']['center']
    el = landmarks['eye_l']['center']
    cy = landmarks['scalp']['center'].y

    # Materials from CHARACTER_CARDS.md HEX table
    mat_tee = cc.make_stylized_material(
        "Eldar_CompTee_Mat", '#191B1F', '#0C0E11', roughness=0.78, rim_strength=0.16
    )
    mat_bomber = cc.make_stylized_material(
        "Eldar_MA1Bomber_Mat", '#1E2126', '#0F1114',
        roughness=0.50, metallic=0.06, rim_strength=0.26, rim_hex='#7C8A9E',  # nylon bomber sheen!
        z_min=0.75, z_max=1.60, gradient_strength=0.20
    )
    mat_pants = cc.make_stylized_material(
        "Eldar_BlackPants_Mat", '#1C1E22', '#0D0E11',
        roughness=0.84, rim_strength=0.18, rim_hex='#8A96A6',
        z_min=0.05, z_max=1.08, gradient_strength=0.22
    )
    mat_boots = cc.make_stylized_material(
        "Eldar_Boots_Mat", '#1E2126', '#0F1114',
        roughness=0.40, metallic=0.05, rim_strength=0.22
    )
    mat_yellow_trim = cc.make_stylized_material(
        "ZAO_YellowTrim_Mat", '#F2C924', '#B89312', roughness=0.44, rim_strength=0.26
    )
    mat_orange = cc.make_stylized_material(
        "ZAO_Orange_Mat", '#FF6B1A', '#C4480B', roughness=0.50, rim_strength=0.28, rim_hex='#FFD5B0'
    )
    mat_green = cc.make_stylized_material(
        "Eldar_GreenPatch_Mat", '#2E8555', '#1A5233', roughness=0.68, rim_strength=0.18
    )
    mat_white = cc.make_stylized_material(
        "Eldar_WhiteLogo_Mat", '#EDEAE4', '#B8B4AC', roughness=0.60, rim_strength=0.18
    )
    mat_buckle = cc.make_stylized_material(
        "ZAO_Buckle_Mat", '#9AA3AD', '#58606A', roughness=0.30, metallic=0.82
    )
    mat_kraft = cc.make_stylized_material(
        "Eldar_KraftCardboard_Mat", '#9E7F5E', '#6E563E', roughness=0.84, rim_strength=0.18
    )
    mat_feather = cc.make_stylized_material(
        "Eldar_RoosterFeather_Mat", '#E85C1C', '#A63308', roughness=0.55, rim_strength=0.30
    )

    garments = []

    # 1. BLACK COMPRESSION T-SHIRT (visible in open center of bomber!) + tiny white chest logo
    def tee_pred(c):
        return (pelvis_z - 0.03) <= c.z <= (neck_z + 0.004) and abs(c.x) < 0.22

    comp_tee = cc.extract_garment_from_human(
        human, rig, "Eldar_CompTee",
        poly_predicate=tee_pred,
        inflate=0.009,
        smooth_iters=12,
        smooth_factor=0.55,
        decimate_ratio=0.30,
        material=mat_tee,
    )
    garments.append(comp_tee)

    # Small white logo on center chest of black compression tee (from photo!)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.140, pelvis_z + 0.265))
    wlogo = bpy.context.active_object
    wlogo.name = "Eldar_TeeLogo"
    wlogo.scale = (0.038, 0.008, 0.014)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    wlogo.data.materials.append(mat_white)
    cc.bind_to_bone(wlogo, rig, 'spine_03')
    garments.append(wlogo)

    # 2. OPEN BLACK MA-1 FLIGHT BOMBER (#1E2126) with athletic V-shoulders, sleeves & cuffs!
    arm_dir_l = (hand_l - elb_l).normalized()
    arm_dir_r = (hand_r - elb_r).normalized()
    wrist_l = hand_l - arm_dir_l * 0.082
    wrist_r = hand_r - arm_dir_r * 0.082

    def bomber_pred(c):
        if c.z < pelvis_z - 0.015 or c.z > neck_z + 0.006:
            return False
        if (c - wrist_l).dot(arm_dir_l) > 0.0 and c.x > 0.16:
            return False
        if (c - wrist_r).dot(arm_dir_r) > 0.0 and c.x < -0.16:
            return False
        # Open front zip gap showing compression tee!
        if c.y < 0.0:
            open_w = 0.068 + max(0.0, (c.z - (pelvis_z + 0.18)) * 0.10)
            if abs(c.x) < open_w:
                return False
        return True

    bomber = cc.extract_garment_from_human(
        human, rig, "Eldar_MA1Bomber",
        poly_predicate=bomber_pred,
        inflate=0.026,
        smooth_iters=12,
        smooth_factor=0.54,
        decimate_ratio=0.25,
        solidify_thickness=0.007,
        material=mat_bomber,
    )
    garments.append(bomber)

    # Bomber wrist cuffs
    for side, w_pos, a_dir, bone in [
        ('L', wrist_l, arm_dir_l, 'lowerarm_l'),
        ('R', wrist_r, arm_dir_r, 'lowerarm_r'),
    ]:
        cuff_pos = w_pos - a_dir * 0.012
        bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.044, depth=0.046, location=cuff_pos)
        cuff = bpy.context.active_object
        cuff.name = f"Eldar_BomberCuff_{side}"
        cuff.rotation_euler = a_dir.to_track_quat('Z', 'Y').to_euler()
        cuff.data.materials.append(mat_bomber)
        cc.set_smooth_shading(cuff)
        cc.bind_to_bone(cuff, rig, bone)
        garments.append(cuff)

    # BOMBER PATCHES (matching photo + ZAO chevron + Smiley '12' pin!)
    # Right chest (-X): striped patch + green bar below it
    patch_r_img = create_striped_patch_texture()
    mat_patch_r = cc.make_image_material("Eldar_PatchR_Mat", patch_r_img, roughness=0.70)
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(-0.125, -0.158, pelvis_z + 0.295))
    pr = bpy.context.active_object
    pr.name = "Eldar_PatchRight"
    pr.rotation_euler = (math.radians(86), 0.0, math.radians(-16))
    pr.scale = (0.056, 0.042, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    sol_pr = pr.modifiers.new("Sol", 'SOLIDIFY'); sol_pr.thickness = 0.004
    bpy.ops.object.modifier_apply(modifier=sol_pr.name)
    pr.data.materials.append(mat_patch_r)
    cc.bind_to_bone(pr, rig, 'spine_03')
    garments.append(pr)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-0.125, -0.158, pelvis_z + 0.258))
    pg = bpy.context.active_object
    pg.name = "Eldar_GreenBar"
    pg.scale = (0.056, 0.008, 0.016)
    pg.rotation_euler = (math.radians(-4), 0.0, math.radians(-16))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    pg.data.materials.append(mat_green)
    cc.bind_to_bone(pg, rig, 'spine_03')
    garments.append(pg)

    # Left chest (+X): round black-white emblem + ORANGE ZAO CHEVRON below it!
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.026, depth=0.006, location=(0.125, -0.158, pelvis_z + 0.305))
    pl = bpy.context.active_object
    pl.name = "Eldar_PatchLeft"
    pl.rotation_euler = (math.radians(86), 0.0, math.radians(16))
    pl.data.materials.append(mat_white)
    cc.set_smooth_shading(pl)
    cc.bind_to_bone(pl, rig, 'spine_03')
    garments.append(pl)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.125, -0.158, pelvis_z + 0.252))
    pzao = bpy.context.active_object
    pzao.name = "Eldar_ZAOChevron"
    pzao.scale = (0.062, 0.009, 0.026)
    pzao.rotation_euler = (math.radians(-4), 0.0, math.radians(16))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    pzao.data.materials.append(mat_orange)
    cc.bind_to_bone(pzao, rig, 'spine_03')
    garments.append(pzao)

    # Yellow Smiley "12" Pin on bomber collar (+X upper chest!)
    sm12_img = create_smiley12_texture()
    mat_sm12 = cc.make_image_material("Eldar_Smiley12_Mat", sm12_img, roughness=0.30)
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.022, depth=0.008, location=(0.095, -0.145, neck_z - 0.055))
    sm_pin = bpy.context.active_object
    sm_pin.name = "Eldar_Smiley12Pin"
    sm_pin.rotation_euler = (math.radians(82), 0.0, math.radians(12))
    sm_pin.data.materials.append(mat_sm12)
    cc.set_smooth_shading(sm_pin)
    cc.bind_to_bone(sm_pin, rig, 'spine_03')
    garments.append(sm_pin)

    # 3. BLACK LOOSE STRAIGHT PANTS (#1C1E22) tucked into high rubber boots!
    boot_top_z = ankle_l.z + 0.24

    def pants_pred(c):
        return (boot_top_z - 0.045) <= c.z <= (pelvis_z + 0.065) and abs(c.x) < 0.28

    pants = cc.extract_garment_from_human(
        human, rig, "Eldar_BlackPants",
        poly_predicate=pants_pred,
        inflate=0.020,
        smooth_iters=12,
        smooth_factor=0.55,
        decimate_ratio=0.28,
        material=mat_pants,
    )
    garments.append(pants)

    # 4. HIGH DARK RUBBER BOOTS ZAO + YELLOW WELT & TOP TRIM (#F2C924)!
    def boots_pred(c):
        return c.z <= (boot_top_z + 0.015)

    boots = cc.extract_garment_from_human(
        human, rig, "Eldar_Boots",
        poly_predicate=boots_pred,
        inflate=0.030,
        smooth_iters=20,
        smooth_factor=0.60,
        decimate_ratio=0.20,
        solidify_thickness=0.005,
        material=mat_boots,
    )
    for v in boots.data.vertices:
        if v.co.z < 0.018:
            v.co.z = 0.0
    boots.data.update()
    garments.append(boots)

    def boot_trim_pred(c):
        return (boot_top_z - 0.015) <= c.z <= (boot_top_z + 0.016) or (0.004 <= c.z <= 0.026)

    boot_trim = cc.extract_garment_from_human(
        human, rig, "Eldar_BootTrim",
        poly_predicate=boot_trim_pred,
        inflate=0.037,
        smooth_iters=18,
        smooth_factor=0.58,
        decimate_ratio=0.14,
        solidify_thickness=0.003,
        material=mat_yellow_trim,
    )
    garments.append(boot_trim)

    # 5. ORANGE SIGNAL TACTICAL BELT ZAO (#FF6B1A) + BUCKLE + BADGE #05!
    belt_z = pelvis_z + 0.005

    def belt_pred(c):
        return abs(c.z - belt_z) <= 0.022 and abs(c.x) < 0.26

    belt = cc.extract_garment_from_human(
        human, rig, "Eldar_ZAOBelt",
        poly_predicate=belt_pred,
        inflate=0.030,
        smooth_iters=6,
        smooth_factor=0.45,
        decimate_ratio=0.35,
        solidify_thickness=0.008,
        material=mat_orange,
    )
    garments.append(belt)

    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.0, -0.152, belt_z))
    buckle = bpy.context.active_object
    buckle.name = "Eldar_BeltBuckle"
    buckle.scale = (0.058, 0.020, 0.048)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    buckle.data.materials.append(mat_buckle)
    cc.bind_to_bone(buckle, rig, 'pelvis')
    garments.append(buckle)

    # Corporate Badge #05 hanging cleanly on right hip (-X) with upright Plane+Solidify UV!
    badge_img = create_badge05_texture()
    mat_badge = cc.make_image_material("Eldar_Badge05_Mat", badge_img, roughness=0.32)
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(-0.145, -0.135, belt_z - 0.072))
    badge = bpy.context.active_object
    badge.name = "Eldar_Badge05"
    badge.rotation_euler = (math.radians(92), math.radians(4), math.radians(-24))
    badge.scale = (0.066, 0.088, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    sol_b = badge.modifiers.new("Sol", 'SOLIDIFY'); sol_b.thickness = 0.006
    bpy.ops.object.modifier_apply(modifier=sol_b.name)
    badge.data.materials.append(mat_badge)
    cc.bind_to_bone(badge, rig, 'pelvis')
    garments.append(badge)

    # 6. LEGENDARY EASTER EGG: CARDBOARD BACKPACK BOX "ПЕТУХИ НА ПЛЕМЯ / 5,5 МЕСЯЦЕВ / ЦЕНА = 1000 РУБ."!
    box_center = Vector((0.0, 0.245, pelvis_z + 0.265))
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=box_center)
    rbox = bpy.context.active_object
    rbox.name = "Eldar_RoostersBox"
    rbox.scale = (0.31, 0.21, 0.24)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bev = rbox.modifiers.new("Bevel", 'BEVEL')
    bev.width = 0.008
    bev.segments = 1
    bpy.ops.object.modifier_apply(modifier=bev.name)
    rbox.data.materials.append(mat_kraft)
    cc.set_smooth_shading(rbox)
    cc.bind_to_bone(rbox, rig, 'spine_02')
    garments.append(rbox)

    # Crisp readable upright Cyrillic text panel on the BACK (+Y) and RIGHT SIDE (+X) of the box!
    box_img = create_roosters_box_texture()
    mat_box_txt = cc.make_image_material("Eldar_RoostersBoxTxt_Mat", box_img, roughness=0.82)

    # Back panel facing +Y
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.0, box_center.y + 0.108, box_center.z))
    bpanel = bpy.context.active_object
    bpanel.name = "Eldar_RoostersLabelBack"
    bpanel.rotation_euler = (math.radians(90), 0.0, math.radians(180))
    bpanel.scale = (0.295, 0.225, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bpanel.data.materials.append(mat_box_txt)
    cc.bind_to_bone(bpanel, rig, 'spine_02')
    garments.append(bpanel)

    # Side panel facing +X (so it's ALSO readable in Profile view!)
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(box_center.x + 0.158, box_center.y, box_center.z))
    spanel = bpy.context.active_object
    spanel.name = "Eldar_RoostersLabelSide"
    spanel.rotation_euler = (math.radians(90), 0.0, math.radians(90))
    spanel.scale = (0.195, 0.225, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    spanel.data.materials.append(mat_box_txt)
    cc.bind_to_bone(spanel, rig, 'spine_02')
    garments.append(spanel)

    # Yellow ZAO backpack straps looping over shoulders to hold the Roosters Box!
    for sign, sname in [(1.0, 'L'), (-1.0, 'R')]:
        bpy.ops.mesh.primitive_torus_add(
            major_segments=16, minor_segments=6,
            major_radius=0.145, minor_radius=0.015,
            location=(sign * 0.145, 0.045, pelvis_z + 0.295)
        )
        strap = bpy.context.active_object
        strap.name = f"Eldar_BoxStrap_{sname}"
        strap.rotation_euler = (0.0, math.radians(90), 0.0)
        strap.scale = (1.35, 1.10, 0.65)
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        strap.data.materials.append(mat_yellow_trim)
        cc.set_smooth_shading(strap)
        cc.bind_to_bone(strap, rig, 'spine_02')
        garments.append(strap)

    # Cute bright orange rooster feather poking out of the top of the box!
    bpy.ops.mesh.primitive_cone_add(
        vertices=8, radius1=0.022, radius2=0.003, depth=0.11,
        location=(0.055, box_center.y + 0.015, box_center.z + 0.155)
    )
    feather = bpy.context.active_object
    feather.name = "Eldar_RoosterFeather"
    feather.scale = (0.38, 1.0, 1.0)
    feather.rotation_euler = (math.radians(-18), math.radians(24), math.radians(15))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    feather.data.materials.append(mat_feather)
    cc.set_smooth_shading(feather)
    cc.bind_to_bone(feather, rig, 'spine_02')
    garments.append(feather)

    # 7. DELETE HIDDEN BODY POLYGONS (keep face/neck + hands!)
    def hide_body_pred(c):
        if c.z > el.z + 0.060 and c.y > cy - 0.015:
            return True
        if c.z > el.z - 0.025 and c.y > cy + 0.042:
            return True
        if c.z > neck_z - 0.036:
            return False
        if (c - wrist_l).dot(arm_dir_l) > -0.025 and c.x > 0.16:
            return False
        if (c - wrist_r).dot(arm_dir_r) > -0.025 and c.x < -0.16:
            return False
        return True

    cc.delete_hidden_body_polys(human, hide_body_pred)
    cc.decimate_body_preserving_shapekeys(human, target_ratio=0.30, protect_face_z=neck_z + 0.015)

    return garments


# ---------------------------------------------------------------------------
# Posing for Showcase Render (Confident Hustler Smirk & Proud Posture, Blink=0!)
# ---------------------------------------------------------------------------

def set_eldar_pose(rig, human, active: bool):
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='POSE')
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    if active:
        pose_rot = {
            'spine_01': (-2, 0, -6),
            'spine_02': (-2, 0, -4),
            'head': (-6, 0, 12),  # proud lifted chin + confident business look!
            'upperarm_l': (6, 8, -18),
            'lowerarm_l': (0, 0, -26),
            'upperarm_r': (8, -8, 18),
            'lowerarm_r': (0, 0, 24),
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

    # Strictly Blink = 0; add confident hustler smirk in pose!
    if human.data.shape_keys:
        for kb in human.data.shape_keys.key_blocks:
            if kb.name != 'Basis':
                kb.value = 0.0
        if active and 'Smile' in human.data.shape_keys.key_blocks:
            human.data.shape_keys.key_blocks['Smile'].value = 0.48


# ---------------------------------------------------------------------------
# Main Build Pipeline
# ---------------------------------------------------------------------------

def main():
    cc.clear_scene()

    # 1. Create Eldar base stylized human (athletic V-torso, 1.84m, expressive nose & slight smirk!)
    macro_overrides = {
        'gender': 1.0,
        'age': 0.28,
        'muscle': 0.58,
        'weight': 0.34,
        'proportions': 0.58,
        'height': 0.72,
        'race': {'caucasian': 1.0, 'asian': 0.0, 'african': 0.0},
    }
    targets_dict = {
        'head/head-oval': 0.45,
        'head/head-fat-decr': 0.35,
        'chin/chin-height-incr': 0.14,
        'nose/nose-scale-depth-incr': 0.24,  # characteristic expressive nose!
        'nose/nose-scale-vert-incr': 0.14,
        'eyes/l-eye-scale-incr': 0.18,
        'eyes/r-eye-scale-incr': 0.18,
        'mouth/mouth-angles-up': 0.32,  # subtle baseline hustler half-smile!
        'torso/measure-shoulder-dist-incr': 0.44,  # athletic V-torso!
        'torso/measure-waist-circ-decr': 0.30,
        'hands/l-hand-scale-incr': 0.40,
        'hands/r-hand-scale-incr': 0.40,
        'feet/l-foot-scale-incr': 0.40,
        'feet/r-foot-scale-incr': 0.40,
    }

    human, rig, landmarks = cc.create_stylized_human(
        name="Eldar_Body",
        macro_overrides=macro_overrides,
        targets_dict=targets_dict,
        target_height=1.84,
        head_stylize_scale=1.13,
    )

    # 2. Expressive dark-brown eyes with lively catchlights
    eyes = cc.create_stylized_eyes(
        "Eldar", rig, landmarks,
        iris_hex='#341F13',
        iris_light_hex='#6B4225',
    )

    # 3. Dark-chestnut curly hair & thick expressive brows
    mat_hair = cc.make_stylized_material(
        "Eldar_Hair_Mat", '#3B2E26', '#1F1713',
        roughness=0.66, rim_strength=0.25, rim_hex='#C8B8A8',
        z_min=1.45, z_max=1.88, gradient_strength=0.25, ao_strength=0.35
    )
    brows = cc.create_stylized_eyebrows("Eldar_Eyebrows", human, rig, landmarks, mat_hair, thickness=0.0062)
    hair = build_eldar_hair(human, rig, landmarks, mat_hair)

    # 4. Outfit + MA-1 Bomber + Patches + Smiley '12' + Belt #05 + Boots + ROOSTERS BOX BACKPACK!
    garments = build_eldar_outfit(human, rig, landmarks)

    # 5. Skin material
    mat_skin = cc.make_skin_material(
        name="Eldar_Skin_Mat",
        skin_hex='#DEC0AE',
        shadow_hex='#B8937E',
        blush_hex='#D48476',
        lip_hex='#BA7066',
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

    # 8. Setup studio lighting & save Eldar.blend (clean rest pose)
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

    cc.render_view(cam, p_front, 540, 960, location=(0.0, -3.85, 0.98), target=(0.0, 0.0, 0.94), lens=58.0)
    cc.render_view(cam, p_34, 540, 960, location=(2.50, -2.90, 1.00), target=(0.0, 0.0, 0.94), lens=58.0)
    # Slightly back-3/4 profile so BOTH Eldar's profile AND the iconic "ПЕТУХИ НА ПЛЕМЯ" box are super readable!
    cc.render_view(cam, p_prof, 540, 960, location=(3.20, 2.15, 1.02), target=(0.0, 0.05, 0.94), lens=58.0)

    head_z = (landmarks['eye_l']['center'].z + landmarks['lips']['center'].z) * 0.5 + 0.018
    cc.render_view(cam, CLOSEUP_PATH, 1024, 1024, location=(0.08, -0.84, head_z + 0.01), target=(0.0, -0.02, head_z), lens=80.0)

    set_eldar_pose(rig, human, active=True)
    cc.render_view(cam, p_pose, 540, 960, location=(1.45, -3.45, 0.96), target=(0.0, 0.0, 0.94), lens=58.0)
    set_eldar_pose(rig, human, active=False)

    # 10. Compose 1920x1080 Showcase sheet
    cc.compose_showcase_sheet(
        out_path=SHOWCASE_PATH,
        title="ZAO POSLEDNIY ULOV  |  #05 ELDAR",
        subtitle=f"HEIGHT: 1.84M  |  TRIS: {total_tris} / 15000  |  RIG: GAME ENGINE HUMANOID (53 BONES)  |  BLENDSHAPES: 4",
        panels=[
            ("REFERENCE PHOTO", PHOTO_PATH),
            ("FRONT", p_front),
            ("3/4 VIEW", p_34),
            ("BACK 3/4", p_prof),
            ("POSE", p_pose),
        ],
    )
    print(f"[INFO] Saved Showcase: {SHOWCASE_PATH}")
    print(f"[INFO] Saved Closeup:  {CLOSEUP_PATH}")
    print(f"[SUMMARY] TRIS={total_tris}, BONES={len(rig.data.bones)}, BLENDSHAPES={landmarks['expressions']}")


if __name__ == '__main__':
    main()
