"""
Character #03: NARUTO ("Night Stalker / Catcher" - ZAO POSLEDNIY ULOV)
Builds Naruto.blend, Naruto.fbx (Unity Humanoid, <= 15k tris),
Naruto_Showcase.png (1920x1080 comparison sheet), and Naruto_FaceCloseup.png.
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

PHOTO_PATH = r"C:/Users/igor/.gemini/antigravity/brain/fc59cc1d-6569-4bd1-b1b0-b21127e78400/.user_uploaded/media_1797776086201_a620d6f1.jpg"
OUT_DIR = SCRIPT_DIR
BLEND_PATH = os.path.join(OUT_DIR, "Naruto.blend")
FBX_PATH = os.path.join(OUT_DIR, "Naruto.fbx")
SHOWCASE_PATH = os.path.join(OUT_DIR, "Naruto_Showcase.png")
CLOSEUP_PATH = os.path.join(OUT_DIR, "Naruto_FaceCloseup.png")


# ---------------------------------------------------------------------------
# Badge #03 Texture
# ---------------------------------------------------------------------------

def create_badge03_texture():
    w, h = 256, 320
    arr = np.zeros((h, w, 4), dtype=np.float32)

    paper = cc.hex_to_srgb_float('#EFECE6')
    arr[:, :, 0] = paper[0]
    arr[:, :, 1] = paper[1]
    arr[:, :, 2] = paper[2]
    arr[:, :, 3] = 1.0

    orange = cc.hex_to_srgb_float('#FF6B1A') + (1.0,)
    yellow = cc.hex_to_srgb_float('#F2C924') + (1.0,)
    dark = cc.hex_to_srgb_float('#1F1B1A') + (1.0,)
    arr[h - 76:h, :] = orange
    arr[:12, :] = dark
    arr[:, :10] = yellow
    arr[:, -10:] = yellow

    cc.draw_text_rgba(arr, "ZAO ULOV", x=28, y_top=22, scale=4, color=(0.98, 0.97, 0.94, 1.0))
    cc.draw_text_rgba(arr, "#03", x=44, y_top=118, scale=9, color=dark)
    cc.draw_text_rgba(arr, "NARUTO", x=36, y_top=220, scale=5, color=orange)

    img = bpy.data.images.new("Naruto_Badge03_Tex", width=w, height=h, alpha=True)
    img.pixels.foreach_set(arr.ravel())
    img.pack()
    return img


# ---------------------------------------------------------------------------
# Plush / Fur Stylized Material & Hood-Shadow Skin Shader
# ---------------------------------------------------------------------------

def make_plush_fur_material(name: str):
    """Deep black plush/fur stylized material (rich dark charcoal, subtle warm velvet rim)."""
    mat = cc.make_stylized_material(
        name=name,
        base_hex='#151212',
        shadow_hex='#080707',
        roughness=0.86,
        metallic=0.0,
        rim_strength=0.18,
        rim_hex='#4D3E35',
        z_min=0.75,
        z_max=1.92,
        gradient_strength=0.20,
        ao_strength=0.40,
    )
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    if 'Sheen Weight' in bsdf.inputs:
        bsdf.inputs['Sheen Weight'].default_value = 0.22
        bsdf.inputs['Sheen Roughness'].default_value = 0.65
    return mat


def add_hood_shadow_to_skin(skin_mat, landmarks: dict):
    """
    Bake artistic dramatic hood shadow across upper forehead & brow area
    (Darkest Dungeon / Sea of Thieves vibe), keeping eyes readable!
    """
    nt = skin_mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    base_link = bsdf.inputs['Base Color'].links[0]
    prev_sock = base_link.from_socket
    nt.links.remove(base_link)

    el = landmarks['eye_l']['center']
    lp = landmarks['lips']['center']
    z_low = lp.z + 0.012
    z_high = el.z + 0.055

    tc = nt.nodes.new('ShaderNodeTexCoord')
    tc.location = (180, 740)
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    sep.location = (340, 740)
    nt.links.new(tc.outputs['Object'], sep.inputs['Vector'])

    mr = nt.nodes.new('ShaderNodeMapRange')
    mr.location = (500, 740)
    mr.inputs['From Min'].default_value = z_low
    mr.inputs['From Max'].default_value = z_high
    mr.inputs['To Min'].default_value = 0.0
    mr.inputs['To Max'].default_value = 0.52  # artistic hood shadow, eyes still readable!
    mr.clamp = True
    mr.interpolation_type = 'SMOOTHSTEP'
    nt.links.new(sep.outputs['Z'], mr.inputs['Value'])

    mix_sh = nt.nodes.new('ShaderNodeMix')
    mix_sh.data_type = 'RGBA'
    mix_sh.location = (680, 620)
    mix_sh.inputs['B'].default_value = cc.hex_to_linear('#261C22')
    nt.links.new(prev_sock, mix_sh.inputs['A'])
    nt.links.new(mr.outputs['Result'], mix_sh.inputs['Factor'])

    nt.links.new(mix_sh.outputs['Result'], bsdf.inputs['Base Color'])


# ---------------------------------------------------------------------------
# Huge Iconic Plush Black Hood + Few Peeking Dark Bangs
# ---------------------------------------------------------------------------

def build_naruto_hood_and_hair(human, rig, landmarks: dict, mat_fur, mat_hair):
    """
    Build Naruto's iconic oversized deep plush black hood with sculptural fur trim
    framing the face and overhanging the forehead slightly, plus 3 subtle dark hair wisps inside.
    """
    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    lp = landmarks['lips']['center']
    neck_c = landmarks['neck']['center']
    head_top = landmarks['body']['max'].z
    cy = landmarks['scalp']['center'].y
    face_y = min(el.y, er.y)

    # 1. Oversized deep hood shell built cleanly around head (UV sphere sculpted into deep hooded cowl)
    hood_center = Vector((0.0, cy + 0.008, el.z + 0.025))
    bpy.ops.mesh.primitive_uv_sphere_add(segments=24, ring_count=16, radius=1.0, location=(0, 0, 0))
    hood = bpy.context.active_object
    hood.name = "Naruto_PlushHood"

    bm = bmesh.new()
    bm.from_mesh(hood.data)

    # Transform unit sphere into authentic deep hooded parka/zip-hoodie silhouette (arch-shaped, open down to neck!)
    rx, ry, rz = 0.145, 0.178, 0.172
    for v in bm.verts:
        nx, ny, nz = v.co.x, v.co.y, v.co.z
        # Slightly pointed cozy hood crown at top, softly draping down to collar at bottom
        top_taper = 1.0 - 0.14 * max(0.0, nz - 0.4)
        px = hood_center.x + nx * rx * top_taper
        py = hood_center.y + ny * ry
        pz = hood_center.z + nz * rz
        # Overhang front brow edge slightly forward (-Y) like Naruto's real hoodie!
        if ny < -0.25 and nz > 0.10:
            py -= 0.032 * min(1.0, (nz - 0.10) * 1.6)
            pz -= 0.010 * min(1.0, (-ny - 0.25) * 1.3)
        # Extend lower sides & back down into jacket collar cleanly
        if nz < -0.45:
            t = (-0.45 - nz) / 0.55
            pz -= 0.068 * t
            px *= (1.0 + 0.10 * t)
        v.co = Vector((px, py, pz))

    # Cut open arch/U-shaped front opening all the way down to neck (NO astronaut chin ring!)
    to_del = []
    for f in bm.faces:
        c = f.calc_center_median()
        if c.y < face_y + 0.025:
            # Upper arch curve around forehead; straight open vertical sides down to collar!
            if c.z >= el.z + 0.015:
                dx = c.x / 0.096
                dz = (c.z - (el.z + 0.015)) / 0.068
                if dx * dx + dz * dz < 1.0:
                    to_del.append(f)
            else:
                # Below eyes: smoothly narrow V-cut toward collar at neck
                t_down = min(1.0, max(0.0, (el.z + 0.015 - c.z) / 0.18))
                half_w = 0.096 * (1.0 - 0.35 * t_down)
                if abs(c.x) < half_w:
                    to_del.append(f)
    if to_del:
        bmesh.ops.delete(bm, geom=to_del, context='FACES')

    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context='VERTS')

    bm.to_mesh(hood.data)
    bm.free()

    # Thick plush Solidify for chunky sculpted fur hood wall (no separate torus needed!)
    sol = hood.modifiers.new("PlushSolidify", 'SOLIDIFY')
    sol.thickness = 0.034
    sol.offset = 0.40
    bpy.context.view_layer.objects.active = hood
    bpy.ops.object.modifier_apply(modifier=sol.name)

    # Subtle organic plush fur puffiness
    tex = bpy.data.textures.new("PlushCloudTex", type='CLOUDS')
    tex.noise_scale = 0.09
    tex.noise_depth = 1
    disp = hood.modifiers.new("PlushPuff", 'DISPLACE')
    disp.texture = tex
    disp.strength = 0.010
    disp.mid_level = 0.5
    bpy.ops.object.modifier_apply(modifier=disp.name)

    sm = hood.modifiers.new("PlushSmooth", 'SMOOTH')
    sm.factor = 0.55
    sm.iterations = 5
    bpy.ops.object.modifier_apply(modifier=sm.name)

    hood.data.materials.append(mat_fur)
    cc.set_smooth_shading(hood)
    cc.bind_to_bone(hood, rig, 'head')

    # 2. Subtle dark hair fringe tucked inside upper hood shadow (soft & natural, not spiky!)
    prof_data = bpy.data.curves.new("NarutoHairProf", type='CURVE')
    prof_data.dimensions = '2D'
    ps = prof_data.splines.new('POLY')
    ps.points.add(5)
    for i in range(6):
        a = 2.0 * math.pi * i / 6
        ps.points[i].co = (0.022 * math.cos(a), 0.009 * math.sin(a), 0.0, 1.0)
    ps.use_cyclic_u = True
    prof_obj = bpy.data.objects.new("NarutoHairProf", prof_data)
    bpy.context.collection.objects.link(prof_obj)

    hc = bpy.data.curves.new("Naruto_PeekingHair_Curve", type='CURVE')
    hc.dimensions = '3D'
    hc.bevel_mode = 'OBJECT'
    hc.bevel_object = prof_obj
    hc.use_fill_caps = True

    brow_z = el.z + 0.024
    for sx, ex, dz in [(-0.040, -0.052, 0.018), (-0.014, -0.022, 0.022), (0.016, 0.026, 0.020), (0.042, 0.054, 0.016)]:
        sp = hc.splines.new('NURBS')
        sp.points.add(2)
        pts = [
            (sx, face_y + 0.012, brow_z + 0.062, 1.0),
            ((sx + ex) * 0.5, face_y - 0.008, brow_z + 0.036, 1.05),
            (ex, face_y - 0.010, brow_z + dz, 0.30),
        ]
        for idx, (x, y, z, r) in enumerate(pts):
            ok, loc, norm, _ = human.closest_point_on_mesh(Vector((x, y, z)))
            p = loc + norm.normalized() * 0.009 if ok else Vector((x, y, z))
            sp.points[idx].co = (p.x, p.y, p.z, 1.0)
            sp.points[idx].radius = r
        sp.use_endpoint_u = True
        sp.order_u = 3
        sp.resolution_u = 4

    hair_obj = bpy.data.objects.new("Naruto_PeekingHair", hc)
    bpy.context.collection.objects.link(hair_obj)
    bpy.ops.object.select_all(action='DESELECT')
    hair_obj.select_set(True)
    bpy.context.view_layer.objects.active = hair_obj
    bpy.ops.object.convert(target='MESH')
    hair_obj.data.materials.append(mat_hair)
    bpy.data.objects.remove(prof_obj, do_unlink=True)
    bpy.data.curves.remove(prof_data, do_unlink=True)
    cc.set_smooth_shading(hair_obj)
    cc.bind_to_bone(hair_obj, rig, 'head')

    return [hood, hair_obj]


# ---------------------------------------------------------------------------
# Naruto's Outfit: Plush Black Zip-Hoodie + Espresso Pants + Yellow Galoshes + ZAO Harness & Lantern!
# ---------------------------------------------------------------------------

def build_naruto_outfit(human, rig, landmarks: dict, mat_fur):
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

    mat_rib = cc.make_stylized_material(
        "Naruto_HoodieRib_Mat", '#181616', '#0B0A0A', roughness=0.84, rim_strength=0.16
    )
    mat_zipper = cc.make_stylized_material(
        "Naruto_Zipper_Mat", '#B8C0C8', '#687078', roughness=0.28, metallic=0.85, rim_strength=0.25
    )
    mat_pants = cc.make_stylized_material(
        "Naruto_EspressoPants_Mat", '#302622', '#1A1412',
        roughness=0.82, rim_strength=0.20, rim_hex='#9E9088',
        z_min=0.05, z_max=1.08, gradient_strength=0.22
    )
    mat_sneaker = cc.make_stylized_material(
        "Naruto_Sneaker_Mat", '#221F1F', '#100E0E', roughness=0.62, rim_strength=0.18
    )
    mat_galoshes = cc.make_stylized_material(
        "ZAO_YellowGaloshes_Mat", '#F2C924', '#B89312',
        roughness=0.38, metallic=0.05, rim_strength=0.28, rim_hex='#FFF2B0',
        z_min=0.0, z_max=0.18, gradient_strength=0.22
    )
    mat_harness = cc.make_stylized_material(
        "ZAO_OrangeHarness_Mat", '#FF6B1A', '#C4480B',
        roughness=0.52, rim_strength=0.30, rim_hex='#FFD5B0'
    )
    mat_armband = cc.make_stylized_material(
        "ZAO_ArmbandYellow_Mat", '#F2C924', '#B89312',
        roughness=0.50, rim_strength=0.28, rim_hex='#FFF2B0'
    )
    mat_lantern_body = cc.make_stylized_material(
        "Naruto_LanternBody_Mat", '#23272E', '#121519', roughness=0.45, metallic=0.45
    )
    mat_lantern_glow = cc.make_stylized_material(
        "Naruto_LanternGlow_Mat", '#FFA245', '#E07010',
        roughness=0.20, emission_strength=2.2
    )

    garments = []

    # 1. VOLUMINOUS PLUSH BLACK FUR ZIP-HOODIE (inverted-triangle bulky upper silhouette!)
    arm_dir_l = (hand_l - elb_l).normalized()
    arm_dir_r = (hand_r - elb_r).normalized()
    wrist_l = hand_l - arm_dir_l * 0.082
    wrist_r = hand_r - arm_dir_r * 0.082

    def hoodie_pred(c):
        if c.z < pelvis_z - 0.025 or c.z > neck_z + 0.006:
            return False
        if (c - wrist_l).dot(arm_dir_l) > 0.0 and c.x > 0.16:
            return False
        if (c - wrist_r).dot(arm_dir_r) > 0.0 and c.x < -0.16:
            return False
        if c.z > neck_z - 0.028 and c.y < -0.025 and abs(c.x) < 0.052:
            return False
        return True

    hoodie = cc.extract_garment_from_human(
        human, rig, "Naruto_PlushHoodie",
        poly_predicate=hoodie_pred,
        inflate=0.042,  # thick puffy plush jacket volume!
        smooth_iters=14,
        smooth_factor=0.58,
        decimate_ratio=0.24,
        solidify_thickness=0.006,
        material=mat_fur,
    )
    garments.append(hoodie)

    # Bottom ribbed hem band of zip-hoodie (cinches slightly at waist for signature bomber/hoodie silhouette!)
    hem_z = pelvis_z - 0.010

    def hem_pred(c):
        return abs(c.z - hem_z) <= 0.028 and abs(c.x) < 0.25

    hem = cc.extract_garment_from_human(
        human, rig, "Naruto_HoodieHem",
        poly_predicate=hem_pred,
        inflate=0.032,
        smooth_iters=6,
        smooth_factor=0.45,
        decimate_ratio=0.35,
        solidify_thickness=0.006,
        material=mat_rib,
    )
    garments.append(hem)

    # Ribbed cuffs on both wrists
    for side, w_pos, a_dir, bone in [
        ('L', wrist_l, arm_dir_l, 'lowerarm_l'),
        ('R', wrist_r, arm_dir_r, 'lowerarm_r'),
    ]:
        cuff_pos = w_pos - a_dir * 0.012
        bpy.ops.mesh.primitive_cylinder_add(vertices=14, radius=0.048, depth=0.048, location=cuff_pos)
        cuff = bpy.context.active_object
        cuff.name = f"Naruto_HoodieCuff_{side}"
        cuff.rotation_euler = a_dir.to_track_quat('Z', 'Y').to_euler()
        cuff.data.materials.append(mat_rib)
        cc.set_smooth_shading(cuff)
        cc.bind_to_bone(cuff, rig, bone)
        garments.append(cuff)

    # Front metallic zipper line down center of chest
    bpy.ops.mesh.primitive_cube_add(
        size=1.0,
        location=(0.0, -0.172, (hem_z + neck_z - 0.04) * 0.5)
    )
    zipper = bpy.context.active_object
    zipper.name = "Naruto_Zipper"
    zipper.scale = (0.011, 0.012, (neck_z - 0.05) - hem_z)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    zipper.data.materials.append(mat_zipper)
    cc.bind_to_bone(zipper, rig, 'spine_02')
    garments.append(zipper)

    # 2. LONG DARK ESPRESSO STRAIGHT / SLIGHTLY FLARED PANTS (#302622)
    def pants_pred(c):
        return (ankle_l.z - 0.025) <= c.z <= (pelvis_z + 0.045) and abs(c.x) < 0.28

    pants = cc.extract_garment_from_human(
        human, rig, "Naruto_EspressoPants",
        poly_predicate=pants_pred,
        inflate=0.016,
        smooth_iters=12,
        smooth_factor=0.55,
        decimate_ratio=0.26,
        solidify_thickness=0.004,
        material=mat_pants,
    )
    # Subtle ankle flare (straight/slight bootcut like Naruto's photo!)
    for v in pants.data.vertices:
        if v.co.z < ankle_l.z + 0.24:
            t = max(0.0, (ankle_l.z + 0.24 - v.co.z) / 0.24)
            cx_leg = ankle_l.x if v.co.x > 0 else -ankle_l.x
            v.co.x = cx_leg + (v.co.x - cx_leg) * (1.0 + 0.22 * t)
            v.co.y = ankle_l.y + (v.co.y - ankle_l.y) * (1.0 + 0.18 * t)
    pants.data.update()
    garments.append(pants)

    # 3. CHUNKY DARK SNEAKERS + DETACHABLE YELLOW RUBBER GALOSHES ZAO (#F2C924) OVER THEM!
    galosh_top_z = ankle_l.z + 0.028

    def sneaker_pred(c):
        return c.z <= (ankle_l.z + 0.055)

    sneakers = cc.extract_garment_from_human(
        human, rig, "Naruto_Sneakers",
        poly_predicate=sneaker_pred,
        inflate=0.022,
        smooth_iters=8,
        smooth_factor=0.52,
        decimate_ratio=0.20,
        material=mat_sneaker,
    )
    for v in sneakers.data.vertices:
        if v.co.z < 0.018:
            v.co.z = 0.0
    sneakers.data.update()
    garments.append(sneakers)

    # Yellow waterproof rubber galoshes/overshoes covering lower sneakers up to ankle!
    def galosh_pred(c):
        return c.z <= galosh_top_z

    galoshes = cc.extract_garment_from_human(
        human, rig, "Naruto_ZAOGaloshes",
        poly_predicate=galosh_pred,
        inflate=0.038,
        smooth_iters=22,  # super smooth chunky rubber galoshes, zero toe bumps!
        smooth_factor=0.62,
        decimate_ratio=0.18,
        solidify_thickness=0.005,
        material=mat_galoshes,
    )
    for v in galoshes.data.vertices:
        if v.co.z < 0.022:
            v.co.z = 0.0
    galoshes.data.update()
    garments.append(galoshes)

    # 4. DIAGONAL SIGNAL ORANGE CROSSBODY HARNESS ZAO (#FF6B1A) + WAIST STRAP
    def diag_strap_pred(c):
        if c.z < hem_z - 0.015 or c.z > neck_z - 0.015:
            return False
        if abs(c.x) > abs(sh_l.x) - 0.010:
            return False
        # Waist belt band
        if abs(c.z - (hem_z + 0.025)) <= 0.022:
            return True
        # Diagonal sash from left shoulder (+X, top) down to right hip (-X, bottom)
        t = (c.z - hem_z) / max(0.01, (neck_z - 0.02 - hem_z))
        target_x = -0.15 + 0.28 * t
        return abs(c.x - target_x) <= 0.034

    harness = cc.extract_garment_from_human(
        human, rig, "Naruto_ZAOHarness",
        poly_predicate=diag_strap_pred,
        inflate=0.056,  # cleanly over bulky plush hoodie!
        smooth_iters=10,
        smooth_factor=0.52,
        decimate_ratio=0.30,
        solidify_thickness=0.007,
        material=mat_harness,
    )
    garments.append(harness)

    # 5. BRIGHT YELLOW-ORANGE ARMBAND-PASS ON RIGHT SLEEVE (breaks black silhouette in the dark!)
    armband_pos = (sh_r + elb_r) * 0.5
    upper_dir_r = (elb_r - sh_r).normalized()
    bpy.ops.mesh.primitive_cylinder_add(vertices=16, radius=0.095, depth=0.072, location=armband_pos)
    armband = bpy.context.active_object
    armband.name = "Naruto_Armband_R"
    armband.rotation_euler = upper_dir_r.to_track_quat('Z', 'Y').to_euler()
    armband.data.materials.append(mat_armband)
    cc.set_smooth_shading(armband)
    cc.bind_to_bone(armband, rig, 'upperarm_r')
    garments.append(armband)

    # 6. EASTER EGG: WARM AMBER CHEST FLASHLIGHT (#FFA245) ON HARNESS STRAP + BADGE #03!
    lantern_pos = Vector((0.068, -0.205, pelvis_z + 0.305))
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=lantern_pos)
    lbody = bpy.context.active_object
    lbody.name = "Naruto_ChestLantern"
    lbody.scale = (0.048, 0.042, 0.068)
    lbody.rotation_euler = (math.radians(-6), math.radians(-8), math.radians(10))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bev = lbody.modifiers.new("Bevel", 'BEVEL')
    bev.width = 0.005
    bev.segments = 1
    bpy.ops.object.modifier_apply(modifier=bev.name)
    lbody.data.materials.append(mat_lantern_body)
    cc.set_smooth_shading(lbody)
    cc.bind_to_bone(lbody, rig, 'spine_03')
    garments.append(lbody)

    # Glowing amber lens on front of chest flashlight
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=14, radius=0.019, depth=0.014,
        location=(lantern_pos.x, lantern_pos.y - 0.022, lantern_pos.z + 0.008)
    )
    lens = bpy.context.active_object
    lens.name = "Naruto_LanternLens"
    lens.rotation_euler = (math.radians(84), 0.0, math.radians(10))
    lens.data.materials.append(mat_lantern_glow)
    cc.set_smooth_shading(lens)
    cc.bind_to_bone(lens, rig, 'spine_03')
    garments.append(lens)

    # Corporate Badge #03 hanging on front chest near zipper
    badge_img = create_badge03_texture()
    mat_badge = cc.make_image_material("Naruto_Badge03_Mat", badge_img, roughness=0.32)
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(-0.065, -0.200, pelvis_z + 0.145))
    badge = bpy.context.active_object
    badge.name = "Naruto_Badge03"
    badge.scale = (0.066, 0.008, 0.088)
    badge.rotation_euler = (math.radians(-4), math.radians(5), math.radians(-10))
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    badge.data.materials.append(mat_badge)
    cc.bind_to_bone(badge, rig, 'spine_02')
    garments.append(badge)

    # 7. DELETE HIDDEN BODY POLYGONS (everything under hood, hoodie, pants, shoes!)
    def hide_body_pred(c):
        # Hide back/top of skull completely hidden inside plush hood!
        if c.z > el.z + 0.052 and c.y > cy - 0.025:
            return True
        if c.y > cy + 0.020 and c.z > neck_z - 0.020:
            return True
        # Keep front face + neck
        if c.z > neck_z - 0.032:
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
# Posing for Showcase Render (Relaxed Stoic Night-Stalker Pose, Blink=0!)
# ---------------------------------------------------------------------------

def set_naruto_pose(rig, human, active: bool):
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='POSE')
    for pb in rig.pose.bones:
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = (0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)

    if active:
        pose_rot = {
            'spine_01': (3, 0, -6),
            'spine_02': (2, 0, -4),
            'head': (2, 0, 12),
            'upperarm_l': (8, 8, -18),
            'lowerarm_l': (0, 0, -24),
            'upperarm_r': (10, -8, 18),
            'lowerarm_r': (0, 0, 22),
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

    # 1. Create Naruto base stylized human (tallest & leanest stalker: 1.86m, long legs!)
    macro_overrides = {
        'gender': 1.0,
        'age': 0.28,
        'muscle': 0.44,
        'weight': 0.30,
        'proportions': 0.62,
        'height': 0.78,
        'race': {'caucasian': 1.0, 'asian': 0.0, 'african': 0.0},
    }
    targets_dict = {
        'head/head-oval': 0.45,
        'head/head-fat-decr': 0.42,
        'chin/chin-width-decr': 0.26,
        'chin/chin-height-incr': 0.12,
        'nose/nose-scale-horiz-decr': 0.18,
        'nose/nose-hump-decr': 0.20,
        'eyes/l-eye-scale-incr': 0.16,
        'eyes/r-eye-scale-incr': 0.16,
        'torso/measure-waist-circ-decr': 0.32,
        'hands/l-hand-scale-incr': 0.38,
        'hands/r-hand-scale-incr': 0.38,
        'feet/l-foot-scale-incr': 0.42,
        'feet/r-foot-scale-incr': 0.42,
    }

    human, rig, landmarks = cc.create_stylized_human(
        name="Naruto_Body",
        macro_overrides=macro_overrides,
        targets_dict=targets_dict,
        target_height=1.86,
        head_stylize_scale=1.12,
    )

    # 2. Stylized dark eyes (subtle catchlights gleam cleanly under hood shadow!)
    eyes = cc.create_stylized_eyes(
        "Naruto", rig, landmarks,
        iris_hex='#2C1C14',
        iris_light_hex='#5E3B26',
    )

    # 3. Materials & Huge Plush Hood + Eyebrows + Peeking Hair
    mat_fur = make_plush_fur_material("Naruto_PlushFur_Mat")
    mat_hair = cc.make_stylized_material(
        "Naruto_Hair_Mat", '#201A18', '#100D0C', roughness=0.70, rim_strength=0.18
    )
    brows = cc.create_stylized_eyebrows("Naruto_Eyebrows", human, rig, landmarks, mat_hair, thickness=0.0052)
    hood_parts = build_naruto_hood_and_hair(human, rig, landmarks, mat_fur, mat_hair)

    # 4. Outfit + ZAO Harness + Amber Chest Lantern + Yellow Galoshes + Hidden Body Optimization
    garments = build_naruto_outfit(human, rig, landmarks, mat_fur)

    # 5. Warm skin material with artistic hood shadow gradient over upper forehead/brow!
    mat_skin = cc.make_skin_material(
        name="Naruto_Skin_Mat",
        skin_hex='#E0B494',
        shadow_hex='#9E6E58',
        blush_hex='#CE7C68',
        lip_hex='#B86D60',
        human=human,
        landmarks=landmarks,
        mole_offset=None,
    )
    add_hood_shadow_to_skin(mat_skin, landmarks)
    human.data.materials.clear()
    human.data.materials.append(mat_skin)

    all_char_meshes = [human, brows] + eyes + hood_parts + garments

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

    # 8. Setup studio scene (add subtle warm amber point light near chest lantern for atmospheric showcase!)
    cam, studio_objs = cc.setup_studio_scene(use_cycles=False)
    # Subtle warm amber point light near chest lantern (keeps black plush hoodie richly dark!)
    l_data = bpy.data.lights.new(name="Lantern_WarmGlow", type='POINT')
    l_data.energy = 3.5
    l_data.color = cc.hex_to_linear('#FFA245')[:3]
    l_data.shadow_soft_size = 0.08
    l_obj = bpy.data.objects.new(name="Lantern_WarmGlow", object_data=l_data)
    bpy.context.collection.objects.link(l_obj)
    l_obj.location = (0.07, -0.30, landmarks['pelvis']['center'].z + 0.31)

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

    head_z = (landmarks['eye_l']['center'].z + landmarks['lips']['center'].z) * 0.5 + 0.020
    cc.render_view(cam, CLOSEUP_PATH, 1024, 1024, location=(0.08, -0.88, head_z + 0.01), target=(0.0, -0.02, head_z), lens=78.0)

    set_naruto_pose(rig, human, active=True)
    cc.render_view(cam, p_pose, 540, 960, location=(1.45, -3.50, 0.98), target=(0.0, 0.0, 0.94), lens=58.0)
    set_naruto_pose(rig, human, active=False)

    # 10. Compose 1920x1080 Showcase sheet
    cc.compose_showcase_sheet(
        out_path=SHOWCASE_PATH,
        title="ZAO POSLEDNIY ULOV  |  #03 NARUTO",
        subtitle=f"HEIGHT: 1.86M  |  TRIS: {total_tris} / 15000  |  RIG: GAME ENGINE HUMANOID (53 BONES)  |  BLENDSHAPES: 4",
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
