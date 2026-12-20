"""
Character #06: SPARTA ("Chief Aerodynamics & Ballistics Tester / Scout" - ZAO POSLEDNIY ULOV)
Builds Sparta.blend, Sparta.fbx (Unity Humanoid, <= 15k tris),
Sparta_Showcase.png (1920x1080 comparison sheet), and Sparta_FaceCloseup.png.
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

PHOTO_PATH = r"C:/Users/igor/.gemini/antigravity/brain/fc59cc1d-6569-4bd1-b1b0-b21127e78400/.user_uploaded/media_1797776119306_d3f9390e.jpg"
OUT_DIR = SCRIPT_DIR
BLEND_PATH = os.path.join(OUT_DIR, "Sparta.blend")
FBX_PATH = os.path.join(OUT_DIR, "Sparta.fbx")
SHOWCASE_PATH = os.path.join(OUT_DIR, "Sparta_Showcase.png")
CLOSEUP_PATH = os.path.join(OUT_DIR, "Sparta_FaceCloseup.png")


# ---------------------------------------------------------------------------
# Badge #06 Texture & Procedural Grey Plaid Shorts Shader
# ---------------------------------------------------------------------------

def create_badge06_texture():
    w, h = 256, 320
    arr = np.zeros((h, w, 4), dtype=np.float32)
    paper = cc.hex_to_srgb_float('#EFECE6')
    arr[:, :, :3] = paper
    arr[:, :, 3] = 1.0

    orange = cc.hex_to_srgb_float('#FF6B1A') + (1.0,)
    dark = cc.hex_to_srgb_float('#282C32') + (1.0,)
    arr[h - 76:h, :] = orange
    arr[:12, :] = dark
    arr[:, :10] = orange
    arr[:, -10:] = orange

    cc.draw_text_rgba(arr, "ZAO ULOV", x=28, y_top=22, scale=4, color=(0.98, 0.97, 0.94, 1.0))
    cc.draw_text_rgba(arr, "#06", x=44, y_top=118, scale=9, color=dark)
    cc.draw_text_rgba(arr, "SPARTA", x=38, y_top=220, scale=5, color=orange)

    img = bpy.data.images.new("Sparta_Badge06_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


def make_plaid_shorts_material(name: str):
    """
    Crisp hand-painted style grey/charcoal/light-grey plaid tartan shader for Sparta's shorts
    (uses Object X+Y and Z coordinates for clean vertical & horizontal plaid stripes!).
    """
    mat = cc.make_stylized_material(
        name=name,
        base_hex='#6C7178',
        shadow_hex='#36393E',
        roughness=0.84,
        metallic=0.0,
        rim_strength=0.18,
        rim_hex='#C8D0D8',
        z_min=0.42,
        z_max=1.02,
        gradient_strength=0.22,
        ao_strength=0.30,
    )
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    ao_node = bsdf.inputs['Base Color'].links[0].from_node  # mix_ao

    tc = nt.nodes.new('ShaderNodeTexCoord')
    tc.location = (-1000, 480)
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    sep.location = (-820, 480)
    nt.links.new(tc.outputs['Object'], sep.inputs['Vector'])

    # Horizontal stripes along Z
    w_z = nt.nodes.new('ShaderNodeTexWave')
    w_z.wave_type = 'BANDS'
    w_z.bands_direction = 'Z'
    w_z.wave_profile = 'SAW'
    w_z.location = (-600, 620)
    w_z.inputs['Scale'].default_value = 3.8
    w_z.inputs['Distortion'].default_value = 0.25
    nt.links.new(tc.outputs['Object'], w_z.inputs['Vector'])

    # Vertical stripes along X (and Y for sides via X+Y combination)
    w_x = nt.nodes.new('ShaderNodeTexWave')
    w_x.wave_type = 'BANDS'
    w_x.bands_direction = 'DIAGONAL'
    w_x.wave_profile = 'SIN'
    w_x.location = (-600, 380)
    w_x.inputs['Scale'].default_value = 4.6
    w_x.inputs['Distortion'].default_value = 0.20
    # Feed (X, Y, 0) so vertical stripes wrap cleanly around front AND sides of legs!
    comb_xy = nt.nodes.new('ShaderNodeCombineXYZ')
    comb_xy.location = (-720, 380)
    nt.links.new(sep.outputs['X'], comb_xy.inputs['X'])
    nt.links.new(sep.outputs['Y'], comb_xy.inputs['Y'])
    nt.links.new(comb_xy.outputs['Vector'], w_x.inputs['Vector'])

    # Crisp dark bands + thin bright white/light-grey accent lines
    r_z = nt.nodes.new('ShaderNodeValToRGB')
    r_z.location = (-360, 620)
    r_z.color_ramp.elements[0].position = 0.18
    r_z.color_ramp.elements[0].color = cc.hex_to_linear('#43474D')
    r_z.color_ramp.elements[1].position = 0.55
    r_z.color_ramp.elements[1].color = cc.hex_to_linear('#737880')
    ez2 = r_z.color_ramp.elements.new(0.86)
    ez2.color = cc.hex_to_linear('#C4CAD2')
    nt.links.new(w_z.outputs['Fac'], r_z.inputs['Fac'])

    r_x = nt.nodes.new('ShaderNodeValToRGB')
    r_x.location = (-360, 380)
    r_x.color_ramp.elements[0].position = 0.22
    r_x.color_ramp.elements[0].color = cc.hex_to_linear('#464A50')
    r_x.color_ramp.elements[1].position = 0.58
    r_x.color_ramp.elements[1].color = cc.hex_to_linear('#767B82')
    ex2 = r_x.color_ramp.elements.new(0.88)
    ex2.color = cc.hex_to_linear('#CBD0D8')
    nt.links.new(w_x.outputs['Fac'], r_x.inputs['Fac'])

    # Combine horizontal + vertical plaid bands (50/50 mix = authentic woven tartan!)
    mix_plaid = nt.nodes.new('ShaderNodeMix')
    mix_plaid.data_type = 'RGBA'
    mix_plaid.location = (-100, 480)
    mix_plaid.inputs['Factor'].default_value = 0.50
    nt.links.new(r_z.outputs['Color'], mix_plaid.inputs['A'])
    nt.links.new(r_x.outputs['Color'], mix_plaid.inputs['B'])

    # Plug plaid into ao_node B
    mix_grad_plaid = nt.nodes.new('ShaderNodeMix')
    mix_grad_plaid.data_type = 'RGBA'
    mix_grad_plaid.blend_type = 'MULTIPLY'
    mix_grad_plaid.location = (140, 400)
    mix_grad_plaid.inputs['Factor'].default_value = 0.28
    nt.links.new(mix_plaid.outputs['Result'], mix_grad_plaid.inputs['A'])
    nt.links.new(ao_node.inputs['B'].links[0].from_socket, mix_grad_plaid.inputs['B'])
    nt.links.new(mix_grad_plaid.outputs['Result'], ao_node.inputs['B'])

    return mat


# ---------------------------------------------------------------------------
# Sparta's Iconic Long Straight/Wavy Shoulder-Length Brown Hair (100% Silhouette Hit!)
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


def _add_long_strand(curve_data, human, head_center, pts_rc, project_below_z):
    """Add a smooth long flowing hair ribbon; only project upper skull points so lower tips drape freely onto shoulders!"""
    spline = curve_data.splines.new('NURBS')
    spline.points.add(len(pts_rc) - 1)
    for i, (x, y, z, r, clr) in enumerate(pts_rc):
        v = Vector((x, y, z))
        if z > project_below_z:
            v = _project_outside_head(human, head_center, v, clr)
        spline.points[i].co = (v.x, v.y, v.z, 1.0)
        spline.points[i].radius = r
    spline.use_endpoint_u = True
    spline.order_u = min(4, len(pts_rc))
    spline.resolution_u = 5


def build_sparta_hair(human, rig, landmarks: dict, hair_mat):
    """
    Build Sparta's signature long straight/slightly wavy light-brown hair down to shoulders/collarbones:
    - Center part at top
    - Long framing cheek locks softly draping onto collarbones
    - Full flowing shoulder-length side & back locks with gentle wave at tips!
    """
    scalp = landmarks['scalp']
    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    neck_z = landmarks['neck']['center'].z
    head_top = landmarks['body']['max'].z
    cy = scalp['center'].y
    head_center = Vector((0.0, cy + 0.015, el.z + 0.028))
    forehead_y = min(el.y, er.y) - 0.018
    brow_z = el.z + 0.024
    sh_z = landmarks['shoulder_l']['center'].z + 0.015  # shoulder drape height!

    # 1. Base hair cap on top/back of scalp
    def cap_pred(c):
        hairline_z = brow_z + 0.032 - min(0.022, abs(c.x) * 0.25)
        if c.z > hairline_z and c.y > forehead_y - 0.012:
            return True
        if c.z > el.z - 0.055 and c.y > cy - 0.008:
            return True
        return False

    cap = cc.extract_garment_from_human(
        human, rig, "Sparta_HairCap",
        poly_predicate=cap_pred,
        inflate=0.016,
        smooth_iters=8,
        smooth_factor=0.52,
        decimate_ratio=0.32,
        material=hair_mat,
    )

    # 2. Smooth flat-oval ribbon profile for flowing long locks
    prof_data = bpy.data.curves.new("SpartaHairProfile", type='CURVE')
    prof_data.dimensions = '2D'
    ps = prof_data.splines.new('POLY')
    ps.points.add(5)
    for i in range(6):
        a = 2.0 * math.pi * i / 6
        ps.points[i].co = (0.026 * math.cos(a), 0.012 * math.sin(a), 0.0, 1.0)
    ps.use_cyclic_u = True
    prof_obj = bpy.data.objects.new("SpartaHairProfile", prof_data)
    bpy.context.collection.objects.link(prof_obj)

    hair_curve = bpy.data.curves.new("Sparta_HairStrands_Curve", type='CURVE')
    hair_curve.dimensions = '3D'
    hair_curve.bevel_mode = 'OBJECT'
    hair_curve.bevel_object = prof_obj
    hair_curve.use_fill_caps = True

    proj_z = neck_z + 0.035  # below this Z, strands drape naturally onto shoulders/chest!

    # 3. Long center-parted locks framing cheeks & falling onto collarbones and shoulders!
    for sign in (1.0, -1.0):
        # Soft upper-forehead curtain wisp smoothing the part line
        _add_long_strand(hair_curve, human, head_center, [
            (sign * 0.004, forehead_y + 0.016, brow_z + 0.064, 0.72, 0.015),
            (sign * 0.036, forehead_y - 0.012, brow_z + 0.038, 1.05, 0.018),
            (sign * 0.072, forehead_y - 0.010, el.z - 0.005, 0.95, 0.018),
            (sign * 0.092, forehead_y - 0.004, el.z - 0.068, 0.35, 0.015),
        ], proj_z)

        # Front cheek-framing long lock softly sweeping outward near collarbone
        _add_long_strand(hair_curve, human, head_center, [
            (sign * 0.008, forehead_y + 0.022, head_top + 0.008, 0.85, 0.016),
            (sign * 0.052, forehead_y - 0.010, brow_z + 0.030, 1.18, 0.019),
            (sign * 0.092, forehead_y - 0.006, el.z - 0.032, 1.12, 0.019),
            (sign * 0.104, forehead_y + 0.002, neck_z + 0.005, 0.96, 0.017),
            (sign * 0.112, forehead_y - 0.006, sh_z - 0.012, 0.32, 0.014),
        ], proj_z)

        # Side-front lush flowing lock resting on front shoulder!
        _add_long_strand(hair_curve, human, head_center, [
            (sign * 0.014, cy - 0.012, head_top + 0.016, 0.95, 0.018),
            (sign * 0.086, cy - 0.026, brow_z + 0.028, 1.28, 0.022),
            (sign * 0.114, cy - 0.018, el.z - 0.038, 1.25, 0.022),
            (sign * 0.122, cy - 0.012, neck_z - 0.005, 1.10, 0.020),
            (sign * 0.132, cy - 0.020, sh_z - 0.018, 0.36, 0.016),
        ], proj_z)

        # Mid-side full surfer/rocker lock draping onto outer shoulder
        _add_long_strand(hair_curve, human, head_center, [
            (sign * 0.022, cy + 0.012, head_top + 0.016, 1.05, 0.018),
            (sign * 0.096, cy + 0.010, brow_z + 0.020, 1.35, 0.024),
            (sign * 0.120, cy + 0.018, el.z - 0.044, 1.32, 0.024),
            (sign * 0.132, cy + 0.022, neck_z - 0.010, 1.15, 0.022),
            (sign * 0.145, cy + 0.016, sh_z - 0.025, 0.40, 0.016),
        ], proj_z)

        # Back-side long lock cascading past shoulder blades
        _add_long_strand(hair_curve, human, head_center, [
            (sign * 0.024, cy + 0.036, head_top + 0.014, 1.05, 0.018),
            (sign * 0.084, cy + 0.064, brow_z + 0.012, 1.35, 0.022),
            (sign * 0.098, cy + 0.082, el.z - 0.052, 1.30, 0.022),
            (sign * 0.106, cy + 0.096, neck_z - 0.018, 1.12, 0.020),
            (sign * 0.112, cy + 0.105, sh_z - 0.042, 0.42, 0.016),
        ], proj_z)

    # 4. Center-back long flowing hair curtain down past shoulders!
    for bx in (-0.048, 0.0, 0.048):
        _add_long_strand(hair_curve, human, head_center, [
            (bx * 0.5, cy + 0.016, head_top + 0.016, 1.10, 0.018),
            (bx * 1.1, cy + 0.084, brow_z + 0.012, 1.38, 0.022),
            (bx * 1.15, cy + 0.108, el.z - 0.056, 1.32, 0.022),
            (bx * 1.15, cy + 0.122, neck_z - 0.022, 1.15, 0.020),
            (bx * 1.05, cy + 0.128, sh_z - 0.048, 0.46, 0.016),
        ], proj_z)

    # 5. Soft top crown smooth dome strands
    for sx in (-0.026, 0.026):
        _add_long_strand(hair_curve, human, head_center, [
            (sx * 0.4, forehead_y + 0.022, head_top + 0.005, 0.85, 0.016),
            (sx, cy - 0.005, head_top + 0.020, 1.25, 0.020),
            (sx * 1.1, cy + 0.052, head_top + 0.008, 1.22, 0.018),
            (sx * 0.9, cy + 0.094, brow_z + 0.010, 0.72, 0.016),
        ], proj_z)

    strands_obj = bpy.data.objects.new("Sparta_HairStrands", hair_curve)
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
    hair.name = "Sparta_Hair"

    dec = hair.modifiers.new("HairDecimate", 'DECIMATE')
    dec.ratio = 0.56
    bpy.ops.object.modifier_apply(modifier=dec.name)

    cc.set_smooth_shading(hair)
    cc.bind_to_bone(hair, rig, 'head')
    return hair


# ---------------------------------------------------------------------------
# Sparta's Outfit: Sage-Grey Oversize Tee + Cropped Orange ZAO Tactical Vest + Plaid Shorts + Boots + Hair Tie!
# ---------------------------------------------------------------------------

def build_sparta_outfit(human, rig, landmarks: dict):
    neck_z = landmarks['neck']['center'].z
    pelvis_z = landmarks['pelvis']['center'].z
    sh_l = landmarks['shoulder_l']['center']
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
        "Sparta_SageTee_Mat", '#9DA39E', '#727873',
        roughness=0.84, rim_strength=0.18, rim_hex='#DCE4DC',
        z_min=0.72, z_max=1.58, gradient_strength=0.22
    )
    mat_tag = cc.make_stylized_material(
        "Sparta_TeeTag_Mat", '#46423C', '#282522', roughness=0.76
    )
    mat_plaid = make_plaid_shorts_material("Sparta_PlaidShorts_Mat")
    mat_vest = cc.make_stylized_material(
        "ZAO_CroppedVest_Mat", '#FF6B1A', '#BF470A',
        roughness=0.58, rim_strength=0.28, rim_hex='#FFD5B0',
        z_min=0.95, z_max=1.55, gradient_strength=0.20
    )
    mat_vest_pouch = cc.make_stylized_material(
        "ZAO_VestPouch_Mat", '#E05A12', '#9C3706', roughness=0.64, rim_strength=0.20
    )
    mat_boots = cc.make_stylized_material(
        "ZAO_GraphiteBoots_Mat", '#282C32', '#16181C',
        roughness=0.40, metallic=0.05, rim_strength=0.24,
        z_min=0.0, z_max=0.42, gradient_strength=0.24
    )
    mat_orange_trim = cc.make_stylized_material(
        "ZAO_OrangeTrim_Mat", '#FF6B1A', '#BF470A', roughness=0.44, rim_strength=0.24
    )
    mat_dark_acc = cc.make_stylized_material(
        "Sparta_DarkAcc_Mat", '#23272E', '#121519', roughness=0.55, rim_strength=0.18
    )

    garments = []

    # 1. LOOSE SAGE-GREY OVERSIZE T-SHIRT (#9DA39E) with short sleeves & small dark bottom-right tag!
    arm_dir_l = (hand_l - elb_l).normalized()
    arm_dir_r = (hand_r - elb_r).normalized()
    sleeve_cut_l = (sh_l + elb_l) * 0.5 + (elb_l - sh_l).normalized() * 0.04
    sleeve_cut_r = (landmarks['shoulder_r']['center'] + elb_r) * 0.5 + (elb_r - landmarks['shoulder_r']['center']).normalized() * 0.04

    def tee_pred(c):
        if c.z < pelvis_z - 0.065 or c.z > neck_z + 0.006:
            return False
        if (c - sleeve_cut_l).dot(arm_dir_l) > 0.0 and c.x > 0.15:
            return False
        if (c - sleeve_cut_r).dot(arm_dir_r) > 0.0 and c.x < -0.15:
            return False
        if c.z > neck_z - 0.030 and c.y < -0.025 and abs(c.x) < 0.055:
            return False
        return True

    tee = cc.extract_garment_from_human(
        human, rig, "Sparta_SageTee",
        poly_predicate=tee_pred,
        inflate=0.024,
        smooth_iters=14,
        smooth_factor=0.56,
        decimate_ratio=0.24,
        solidify_thickness=0.005,
        material=mat_tee,
    )
    garments.append(tee)

    # Clean ribbed crew neck collar on sage tee
    bpy.ops.mesh.primitive_torus_add(
        major_segments=18, minor_segments=7,
        major_radius=0.072, minor_radius=0.013,
        location=(0.0, landmarks['neck']['center'].y - 0.008, neck_z - 0.016)
    )
    collar = bpy.context.active_object
    collar.name = "Sparta_TeeCollar"
    collar.rotation_euler = (math.radians(15), 0.0, 0.0)
    collar.scale = (1.02, 1.08, 0.90)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    collar.data.materials.append(mat_tee)
    cc.set_smooth_shading(collar)
    cc.bind_to_bone(collar, rig, 'spine_03')
    garments.append(collar)

    # Small dark square tag at lower-right hem of grey tee (direct reference to Sparta's photo!)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-0.115, -0.140, pelvis_z - 0.032))
    ttag = bpy.context.active_object
    ttag.name = "Sparta_TeeHemTag"
    ttag.scale = (0.028, 0.008, 0.028)
    ttag.rotation_euler = (0.0, 0.0, math.radians(-14))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    ttag.data.materials.append(mat_tag)
    cc.bind_to_bone(ttag, rig, 'pelvis')
    garments.append(ttag)

    # 2. CROPPED OPEN ORANGE FISHING TACTICAL VEST ZAO (#FF6B1A) — leaves grey sleeves & lower tee hem visible!
    vest_max_x = abs(sh_l.x) - 0.010
    vest_bot_z = pelvis_z + 0.085  # cropped high so grey tee + hem tag shine clearly below!

    def vest_pred(c):
        if c.z < vest_bot_z or c.z > neck_z - 0.015:
            return False
        if abs(c.x) > vest_max_x:
            return False
        if c.y < 0.0:
            open_w = 0.062 + max(0.0, (c.z - (pelvis_z + 0.22)) * 0.14)
            if abs(c.x) < open_w:
                return False
        return True

    vest = cc.extract_garment_from_human(
        human, rig, "Sparta_CroppedZAOVest",
        poly_predicate=vest_pred,
        inflate=0.036,  # cleanly over loose sage tee!
        smooth_iters=10,
        smooth_factor=0.52,
        decimate_ratio=0.30,
        solidify_thickness=0.007,
        material=mat_vest,
    )
    garments.append(vest)

    # Fishing lure utility pockets on front panels of cropped vest
    for side, px in [('L', 0.112), ('R', -0.112)]:
        bpy.ops.mesh.primitive_cube_add(size=1.0, location=(px, -0.152, vest_bot_z + 0.055))
        vp = bpy.context.active_object
        vp.name = f"Sparta_VestPocket_{side}"
        vp.scale = (0.068, 0.026, 0.072)
        vp.rotation_euler = (math.radians(-4), 0.0, math.radians(16 if px > 0 else -16))
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        bev = vp.modifiers.new("Bevel", 'BEVEL'); bev.width = 0.004; bev.segments = 1
        bpy.ops.object.modifier_apply(modifier=bev.name)
        vp.data.materials.append(mat_vest_pouch)
        cc.set_smooth_shading(vp)
        cc.bind_to_bone(vp, rig, 'spine_02')
        garments.append(vp)

    # Corporate Badge #06 on left chest of cropped vest (+X) — cleanly flush in front of vest!
    badge_img = create_badge06_texture()
    mat_badge = cc.make_image_material("Sparta_Badge06_Mat", badge_img, roughness=0.32)
    bpy.ops.mesh.primitive_plane_add(size=1.0, location=(0.112, -0.170, vest_bot_z + 0.165))
    badge = bpy.context.active_object
    badge.name = "Sparta_Badge06"
    badge.rotation_euler = (math.radians(86), math.radians(-3), math.radians(16))
    badge.scale = (0.064, 0.084, 1.0)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    sol_b = badge.modifiers.new("Sol", 'SOLIDIFY'); sol_b.thickness = 0.006
    bpy.ops.object.modifier_apply(modifier=sol_b.name)
    badge.data.materials.append(mat_badge)
    cc.bind_to_bone(badge, rig, 'spine_03')
    garments.append(badge)

    # 3. GREY PLAID SHORTS TO KNEE (#6C7178 tartan!) + black drawstring
    shorts_bot_z = knee_l.z + 0.005

    def shorts_pred(c):
        return shorts_bot_z <= c.z <= (pelvis_z + 0.050) and abs(c.x) < 0.28

    shorts = cc.extract_garment_from_human(
        human, rig, "Sparta_PlaidShorts",
        poly_predicate=shorts_pred,
        inflate=0.024,
        smooth_iters=12,
        smooth_factor=0.55,
        decimate_ratio=0.26,
        solidify_thickness=0.005,
        material=mat_plaid,
    )
    garments.append(shorts)

    # 4. HIGH GRAPHITE RUBBER BOOTS ZAO (#282C32) + BRIGHT ORANGE TRIM (#FF6B1A) on bare legs!
    boot_top_z = ankle_l.z + 0.24

    def boots_pred(c):
        return c.z <= (boot_top_z + 0.015)

    boots = cc.extract_garment_from_human(
        human, rig, "Sparta_GraphiteBoots",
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
        human, rig, "Sparta_BootTrim",
        poly_predicate=boot_trim_pred,
        inflate=0.037,
        smooth_iters=18,
        smooth_factor=0.58,
        decimate_ratio=0.14,
        solidify_thickness=0.003,
        material=mat_orange_trim,
    )
    garments.append(boot_trim)

    # 5. EASTER EGG: DARK HAIR TIE ON RIGHT WRIST (-X, lowerarm_r) + WATERPROOF HIP POUCH!
    wrist_r = hand_r - arm_dir_r * 0.072
    bpy.ops.mesh.primitive_torus_add(
        major_segments=16, minor_segments=6,
        major_radius=0.038, minor_radius=0.007,
        location=wrist_r
    )
    htie = bpy.context.active_object
    htie.name = "Sparta_HairTie_R"
    htie.rotation_euler = arm_dir_r.to_track_quat('Z', 'Y').to_euler()
    htie.data.materials.append(mat_dark_acc)
    cc.set_smooth_shading(htie)
    cc.bind_to_bone(htie, rig, 'lowerarm_r')
    garments.append(htie)

    # Small waterproof hip pouch on left hip (+X)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(0.175, -0.045, pelvis_z - 0.065))
    hpouch = bpy.context.active_object
    hpouch.name = "Sparta_HipPouch"
    hpouch.scale = (0.045, 0.095, 0.092)
    hpouch.rotation_euler = (0.0, 0.0, math.radians(12))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bev_h = hpouch.modifiers.new("Bevel", 'BEVEL'); bev_h.width = 0.005; bev_h.segments = 1
    bpy.ops.object.modifier_apply(modifier=bev_h.name)
    hpouch.data.materials.append(mat_dark_acc)
    cc.set_smooth_shading(hpouch)
    cc.bind_to_bone(hpouch, rig, 'pelvis')
    garments.append(hpouch)

    # 6. DELETE HIDDEN BODY POLYGONS (keep head/neck, bare lower arms+hands, bare knees/calves!)
    def hide_body_pred(c):
        if c.z > el.z + 0.062 and c.y > cy - 0.015:
            return True
        if c.z > el.z - 0.025 and c.y > cy + 0.042:
            return True
        if c.z > neck_z - 0.034:
            return False
        # Keep bare arms below short tee sleeves
        if (c - sleeve_cut_l).dot(arm_dir_l) > -0.035 and c.x > 0.15:
            return False
        if (c - sleeve_cut_r).dot(arm_dir_r) > -0.035 and c.x < -0.15:
            return False
        # Keep bare knees/upper calves between plaid shorts and high rubber boots
        if (boot_top_z - 0.035) <= c.z <= (shorts_bot_z + 0.040):
            return False
        return True

    cc.delete_hidden_body_polys(human, hide_body_pred)
    cc.decimate_body_preserving_shapekeys(human, target_ratio=0.30, protect_face_z=neck_z + 0.015)

    return garments


# ---------------------------------------------------------------------------
# Posing for Showcase Render (Light Breezy Scout Stance, Blink=0!)
# ---------------------------------------------------------------------------

def set_sparta_pose(rig, human, active: bool):
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='POSE')
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    if active:
        pose_rot = {
            'spine_01': (2, 0, -6),
            'spine_02': (2, 0, -4),
            'head': (-3, 0, 10),
            'upperarm_l': (6, 8, -18),
            'lowerarm_l': (0, 0, -24),
            'upperarm_r': (10, -8, 16),
            'lowerarm_r': (0, 0, 26),
            'thigh_l': (-5, 0, 5),
            'calf_l': (5, 0, 0),
            'thigh_r': (5, 0, -5),
            'calf_r': (3, 0, 0),
        }
        for bname, degs in pose_rot.items():
            pb = rig.pose.bones.get(bname)
            if pb:
                pb.rotation_euler = tuple(math.radians(a) for a in degs)

    bpy.ops.object.mode_set(mode='OBJECT')

    # Strictly Blink = 0; calm slight half-smile in pose!
    if human.data.shape_keys:
        for kb in human.data.shape_keys.key_blocks:
            if kb.name != 'Basis':
                kb.value = 0.0
        if active and 'Smile' in human.data.shape_keys.key_blocks:
            human.data.shape_keys.key_blocks['Smile'].value = 0.30


# ---------------------------------------------------------------------------
# Main Build Pipeline
# ---------------------------------------------------------------------------

def main():
    cc.clear_scene()

    # 1. Create Sparta base stylized human (slimmest, lightest scout: 1.78m!)
    macro_overrides = {
        'gender': 1.0,
        'age': 0.25,
        'muscle': 0.30,
        'weight': 0.24,
        'proportions': 0.52,
        'height': 0.45,
        'race': {'caucasian': 1.0, 'asian': 0.0, 'african': 0.0},
    }
    targets_dict = {
        'head/head-scale-horiz-decr': 0.22,
        'head/head-fat-decr': 0.40,
        'chin/chin-width-decr': 0.26,
        'nose/nose-scale-horiz-decr': 0.16,
        'nose/nose-hump-decr': 0.20,
        'eyes/l-eye-scale-incr': 0.20,
        'eyes/r-eye-scale-incr': 0.20,
        'mouth/mouth-angles-up': 0.20,
        'torso/measure-shoulder-dist-decr': 0.24,
        'torso/measure-waist-circ-decr': 0.35,
        'hands/l-hand-scale-incr': 0.38,
        'hands/r-hand-scale-incr': 0.38,
        'feet/l-foot-scale-incr': 0.38,
        'feet/r-foot-scale-incr': 0.38,
    }

    human, rig, landmarks = cc.create_stylized_human(
        name="Sparta_Body",
        macro_overrides=macro_overrides,
        targets_dict=targets_dict,
        target_height=1.78,
        head_stylize_scale=1.14,
    )

    # 2. Expressive dark eyes with catchlights
    eyes = cc.create_stylized_eyes(
        "Sparta", rig, landmarks,
        iris_hex='#342216',
        iris_light_hex='#69452B',
    )

    # 3. Warm light-brown / chestnut long flowing hair & neat brows
    mat_hair = cc.make_stylized_material(
        "Sparta_Hair_Mat", '#6F5A48', '#3E3024',
        roughness=0.66, rim_strength=0.26, rim_hex='#DEC8B4',
        z_min=1.25, z_max=1.82, gradient_strength=0.26, ao_strength=0.35
    )
    brows = cc.create_stylized_eyebrows("Sparta_Eyebrows", human, rig, landmarks, mat_hair, thickness=0.0048)
    hair = build_sparta_hair(human, rig, landmarks, mat_hair)

    # 4. Outfit + Cropped Orange ZAO Tactical Vest + Grey Plaid Shorts + Graphite Boots + Hair Tie!
    garments = build_sparta_outfit(human, rig, landmarks)

    # 5. Skin material
    mat_skin = cc.make_skin_material(
        name="Sparta_Skin_Mat",
        skin_hex='#E6C4B3',
        shadow_hex='#C29886',
        blush_hex='#DA887A',
        lip_hex='#BC7268',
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

    # 8. Setup studio lighting & save Sparta.blend (clean rest pose)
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

    cc.render_view(cam, p_front, 540, 960, location=(0.0, -3.72, 0.94), target=(0.0, 0.0, 0.90), lens=58.0)
    cc.render_view(cam, p_34, 540, 960, location=(2.42, -2.82, 0.96), target=(0.0, 0.0, 0.90), lens=58.0)
    cc.render_view(cam, p_prof, 540, 960, location=(3.72, 0.0, 0.94), target=(0.0, 0.0, 0.90), lens=58.0)

    head_z = (landmarks['eye_l']['center'].z + landmarks['lips']['center'].z) * 0.5 + 0.014
    cc.render_view(cam, CLOSEUP_PATH, 1024, 1024, location=(0.08, -0.88, head_z + 0.01), target=(0.0, -0.02, head_z), lens=78.0)

    set_sparta_pose(rig, human, active=True)
    cc.render_view(cam, p_pose, 540, 960, location=(1.42, -3.35, 0.94), target=(0.0, 0.0, 0.90), lens=58.0)
    set_sparta_pose(rig, human, active=False)

    # 10. Compose 1920x1080 Showcase sheet
    cc.compose_showcase_sheet(
        out_path=SHOWCASE_PATH,
        title="ZAO POSLEDNIY ULOV  |  #06 SPARTA",
        subtitle=f"HEIGHT: 1.78M  |  TRIS: {total_tris} / 15000  |  RIG: GAME ENGINE HUMANOID (53 BONES)  |  BLENDSHAPES: 4",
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
