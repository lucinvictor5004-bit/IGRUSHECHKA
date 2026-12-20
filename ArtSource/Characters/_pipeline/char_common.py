"""
Shared Blender 4.5 LTS + MPFB2 character pipeline for ZAO POSLEDNIY ULOV.
Style: Sea of Thieves x Fortnite (clean silhouettes, 1:5.8-1:6 proportions,
hand-painted / Toon-PBR hybrid, <= 15,000 tris, Unity Humanoid rig).
"""

import os
import math
import bpy
import bmesh
import numpy as np
from mathutils import Vector, Matrix, Euler
from mathutils.kdtree import KDTree


# ---------------------------------------------------------------------------
# Color & Scene Utilities
# ---------------------------------------------------------------------------

def hex_to_linear(hex_str: str):
    """Convert '#RRGGBB' sRGB hex string to Blender linear RGBA tuple."""
    h = hex_str.lstrip('#')
    r = int(h[0:2], 16) / 255.0
    g = int(h[2:4], 16) / 255.0
    b = int(h[4:6], 16) / 255.0

    def s2l(c):
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4

    return (s2l(r), s2l(g), s2l(b), 1.0)


def hex_to_srgb_float(hex_str: str):
    h = hex_str.lstrip('#')
    return (
        int(h[0:2], 16) / 255.0,
        int(h[2:4], 16) / 255.0,
        int(h[4:6], 16) / 255.0,
    )


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def enable_mpfb():
    bpy.ops.preferences.addon_enable(module='bl_ext.user_default.mpfb')
    from bl_ext.user_default.mpfb.services.humanservice import HumanService
    from bl_ext.user_default.mpfb.services.rigservice import RigService
    from bl_ext.user_default.mpfb.services.targetservice import TargetService
    from bl_ext.user_default.mpfb.services.locationservice import LocationService
    return HumanService, RigService, TargetService, LocationService


def set_smooth_shading(obj):
    if obj.type != 'MESH':
        return
    mesh = obj.data
    n = len(mesh.polygons)
    if n > 0:
        mesh.polygons.foreach_set('use_smooth', [True] * n)
        mesh.update()


def count_tris(objs):
    """Return total triangle count across a list of mesh objects (evaluated)."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    total = 0
    breakdown = {}
    for obj in objs:
        if obj is None or obj.type != 'MESH':
            continue
        eval_obj = obj.evaluated_get(depsgraph)
        mesh = eval_obj.to_mesh()
        tris = sum(max(0, len(p.vertices) - 2) for p in mesh.polygons)
        eval_obj.to_mesh_clear()
        total += tris
        breakdown[obj.name] = tris
    return total, breakdown


# ---------------------------------------------------------------------------
# MPFB2 Stylized Human Creation
# ---------------------------------------------------------------------------

def _vg_world_bounds(obj, vg_name):
    vg = obj.vertex_groups.get(vg_name)
    if not vg:
        return None
    idx = vg.index
    pts = []
    mw = obj.matrix_world
    for v in obj.data.vertices:
        for g in v.groups:
            if g.group == idx and g.weight > 0.5:
                pts.append(mw @ v.co)
                break
    if not pts:
        return None
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    vmin = Vector((min(xs), min(ys), min(zs)))
    vmax = Vector((max(xs), max(ys), max(zs)))
    center = (vmin + vmax) * 0.5
    size = vmax - vmin
    return {'min': vmin, 'max': vmax, 'center': center, 'size': size, 'count': len(pts)}


def _apply_targets(human, targets_dict, TargetService, LocationService):
    data_dir = LocationService.get_mpfb_data()
    targets_root = os.path.join(data_dir, 'targets')
    for rel_path, weight in targets_dict.items():
        if abs(weight) < 1e-4:
            continue
        full_path = os.path.join(targets_root, rel_path)
        if not full_path.endswith('.target.gz') and not full_path.endswith('.target'):
            if os.path.exists(full_path + '.target.gz'):
                full_path += '.target.gz'
            elif os.path.exists(full_path + '.target'):
                full_path += '.target'
        if not os.path.exists(full_path):
            print(f"[WARN] Target not found: {full_path}")
            continue
        TargetService.load_target(human, full_path, weight=float(weight))


def _bake_all_shapekeys(obj):
    """Bake current shape key mix into the base mesh and remove all shape keys."""
    if not obj.data.shape_keys or len(obj.data.shape_keys.key_blocks) == 0:
        return
    # Evaluate mixed positions directly from shape keys
    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = obj.evaluated_get(depsgraph)
    eval_mesh = eval_obj.to_mesh()
    coords = [v.co.copy() for v in eval_mesh.vertices]
    eval_obj.to_mesh_clear()

    obj.shape_key_clear()
    for v, co in zip(obj.data.vertices, coords):
        v.co = co
    obj.data.update()


def _create_expression_shapekeys(human, TargetService, LocationService):
    """Create Blink, Mouth_Open, Smile, Panic shape keys from MPFB2 expression units."""
    data_dir = LocationService.get_mpfb_data()
    expr_root = os.path.join(data_dir, 'targets', 'expression', 'units', 'caucasian')

    # Ensure Basis exists
    if not human.data.shape_keys:
        human.shape_key_add(name='Basis', from_mix=False)

    expressions = {
        'Blink': [
            ('eye-left-closure.target.gz', 1.0),
            ('eye-right-closure.target.gz', 1.0),
        ],
        'Mouth_Open': [
            ('mouth-open.target.gz', 0.85),
        ],
        'Smile': [
            ('mouth-corner-puller.target.gz', 0.75),
            ('mouth-upward-retraction.target.gz', 0.35),
        ],
        'Panic': [
            ('eye-left-opened-up.target.gz', 0.9),
            ('eye-right-opened-up.target.gz', 0.9),
            ('eyebrows-left-inner-up.target.gz', 0.85),
            ('eyebrows-right-inner-up.target.gz', 0.85),
            ('mouth-open.target.gz', 0.75),
            ('mouth-depression.target.gz', 0.45),
        ],
    }

    created = []
    for expr_name, unit_list in expressions.items():
        # Zero all existing keys
        for kb in human.data.shape_keys.key_blocks:
            if kb.name != 'Basis':
                kb.value = 0.0

        temp_keys = []
        for fname, weight in unit_list:
            fpath = os.path.join(expr_root, fname)
            if not os.path.exists(fpath):
                print(f"[WARN] Expression unit not found: {fpath}")
                continue
            sk = TargetService.load_target(human, fpath, weight=weight)
            if sk:
                sk.value = weight
                temp_keys.append(sk)

        if temp_keys:
            new_sk = human.shape_key_add(name=expr_name, from_mix=True)
            new_sk.value = 0.0
            created.append(expr_name)
            # Remove temp keys
            for sk in temp_keys:
                human.shape_key_remove(sk)

    # Ensure all zero
    for kb in human.data.shape_keys.key_blocks:
        if kb.name != 'Basis':
            kb.value = 0.0

    return created


def create_stylized_human(
    name: str,
    macro_overrides: dict,
    targets_dict: dict,
    target_height: float = 1.80,
    head_stylize_scale: float = 1.13,
):
    """
    Create a stylized MPFB2 human with game_engine rig, facial blendshapes,
    exact height in meters, feet at Z=0, and anatomical landmarks dictionary.
    Returns (human_obj, rig_obj, landmarks).
    """
    HumanService, RigService, TargetService, LocationService = enable_mpfb()

    macro = TargetService.get_default_macro_info_dict()
    for k, v in macro_overrides.items():
        macro[k] = v

    human = HumanService.create_human(
        mask_helpers=False,
        detailed_helpers=True,
        extra_vertex_groups=True,
        feet_on_ground=True,
        scale=0.1,
        macro_detail_dict=macro,
    )
    human.name = name

    # Apply character-specific morph targets
    _apply_targets(human, targets_dict, TargetService, LocationService)

    # Bake macro + morph targets into base geometry
    _bake_all_shapekeys(human)

    # Subtle stylized head enlargement (Sea of Thieves x Fortnite 1:5.8-1:6)
    # smoothly blended above neck base so neck-head transition stays clean
    neck_info = _vg_world_bounds(human, 'joint-neck')
    head_info = _vg_world_bounds(human, 'joint-head')
    if neck_info and head_info and abs(head_stylize_scale - 1.0) > 1e-4:
        pivot = neck_info['center'].copy()
        z_start = pivot.z - 0.04
        z_full = pivot.z + 0.07
        sx = head_stylize_scale
        sy = head_stylize_scale * 0.98
        sz = head_stylize_scale * 1.01
        for v in human.data.vertices:
            if v.co.z > z_start:
                t = min(1.0, max(0.0, (v.co.z - z_start) / (z_full - z_start)))
                # Smoothstep
                t = t * t * (3.0 - 2.0 * t)
                d = v.co - pivot
                v.co.x = pivot.x + d.x * (1.0 + (sx - 1.0) * t)
                v.co.y = pivot.y + d.y * (1.0 + (sy - 1.0) * t)
                v.co.z = pivot.z + d.z * (1.0 + (sz - 1.0) * t)
        human.data.update()

    # Scale whole mesh to exact target_height (measuring only 'body' vertices)
    body_bounds = _vg_world_bounds(human, 'body')
    if body_bounds:
        cur_h = body_bounds['size'].z
        if cur_h > 0.1:
            scale_factor = target_height / cur_h
            z_min = body_bounds['min'].z
            for v in human.data.vertices:
                v.co.x *= scale_factor
                v.co.y *= scale_factor
                v.co.z = (v.co.z - z_min) * scale_factor
            human.data.update()

    # Add facial expression shape keys BEFORE rigging / removing helpers
    expr_names = _create_expression_shapekeys(human, TargetService, LocationService)

    # Add game_engine Humanoid rig (fits bones to modified JointCubes!)
    rig = HumanService.add_builtin_rig(human, 'game_engine', import_weights=True)
    rig.name = f"{name}_Rig"

    # Extract anatomical landmarks before deleting helpers
    landmarks = {'expressions': expr_names}
    for key, vg_name in [
        ('body', 'body'),
        ('eye_l', 'helper-l-eye'),
        ('eye_r', 'helper-r-eye'),
        ('lips', 'lips'),
        ('scalp', 'scalp'),
        ('ears', 'ears'),
        ('neck', 'joint-neck'),
        ('head', 'joint-head'),
        ('pelvis', 'joint-pelvis'),
        ('shoulder_l', 'joint-l-shoulder'),
        ('shoulder_r', 'joint-r-shoulder'),
        ('elbow_l', 'joint-l-elbow'),
        ('elbow_r', 'joint-r-elbow'),
        ('hand_l', 'joint-l-hand'),
        ('hand_r', 'joint-r-hand'),
        ('knee_l', 'joint-l-knee'),
        ('knee_r', 'joint-r-knee'),
        ('ankle_l', 'joint-l-ankle'),
        ('ankle_r', 'joint-r-ankle'),
    ]:
        info = _vg_world_bounds(human, vg_name)
        if info:
            landmarks[key] = info

    # Remove HelperGeometry and JointCubes from the human mesh
    _delete_vertex_groups_verts(human, ['HelperGeometry', 'JointCubes'])

    # Remove any mask modifiers left by MPFB
    for mod in list(human.modifiers):
        if mod.type == 'MASK':
            human.modifiers.remove(mod)

    set_smooth_shading(human)
    return human, rig, landmarks


def _delete_vertex_groups_verts(obj, vg_names):
    """Delete vertices belonging to any of the listed vertex groups (preserving shape keys)."""
    vg_indices = set()
    for vn in vg_names:
        vg = obj.vertex_groups.get(vn)
        if vg:
            vg_indices.add(vg.index)
    if not vg_indices:
        return

    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode='EDIT')
    bm = bmesh.from_edit_mesh(obj.data)
    dvert_lay = bm.verts.layers.deform.verify()
    to_del = []
    for v in bm.verts:
        dvert = v[dvert_lay]
        if any(idx in dvert and dvert[idx] > 0.5 for idx in vg_indices):
            to_del.append(v)
    if to_del:
        bmesh.ops.delete(bm, geom=to_del, context='VERTS')
    bmesh.update_edit_mesh(obj.data)
    bpy.ops.object.mode_set(mode='OBJECT')


# ---------------------------------------------------------------------------
# Stylized Hand-Painted / Toon-PBR Materials
# ---------------------------------------------------------------------------

def make_stylized_material(
    name: str,
    base_hex: str,
    shadow_hex: str,
    roughness: float = 0.72,
    metallic: float = 0.0,
    rim_strength: float = 0.22,
    rim_hex: str = '#DCE8F5',
    z_min: float = 0.0,
    z_max: float = 1.80,
    gradient_strength: float = 0.22,
    ao_strength: float = 0.30,
    emission_strength: float = 0.0,
):
    """Create a hand-painted Toon-PBR hybrid material with Top-Down gradient, AO, and Fresnel Rim."""
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new('ShaderNodeOutputMaterial')
    out.location = (900, 0)

    bsdf = nt.nodes.new('ShaderNodeBsdfPrincipled')
    bsdf.location = (550, 0)
    bsdf.inputs['Roughness'].default_value = roughness
    bsdf.inputs['Metallic'].default_value = metallic
    if 'Specular IOR Level' in bsdf.inputs:
        bsdf.inputs['Specular IOR Level'].default_value = 0.28 if metallic < 0.2 else 0.55

    base_col = hex_to_linear(base_hex)
    shad_col = hex_to_linear(shadow_hex)
    rim_col = hex_to_linear(rim_hex)

    # Top-Down Gradient using Object Z
    tex_coord = nt.nodes.new('ShaderNodeTexCoord')
    tex_coord.location = (-700, 100)
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    sep.location = (-500, 100)
    nt.links.new(tex_coord.outputs['Object'], sep.inputs['Vector'])

    map_z = nt.nodes.new('ShaderNodeMapRange')
    map_z.location = (-300, 100)
    map_z.inputs['From Min'].default_value = z_min
    map_z.inputs['From Max'].default_value = z_max
    map_z.inputs['To Min'].default_value = 0.0
    map_z.inputs['To Max'].default_value = 1.0
    map_z.clamp = True
    nt.links.new(sep.outputs['Z'], map_z.inputs['Value'])

    # Subtle hand-painted brushstroke breakup (very broad, low-frequency, 0% photo noise)
    noise = nt.nodes.new('ShaderNodeTexNoise')
    noise.location = (-500, -180)
    noise.inputs['Scale'].default_value = 6.5
    noise.inputs['Detail'].default_value = 2.0
    noise.inputs['Roughness'].default_value = 0.45
    nt.links.new(tex_coord.outputs['Object'], noise.inputs['Vector'])

    # Mix shadow -> base by Top-Down gradient
    mix_grad = nt.nodes.new('ShaderNodeMix')
    mix_grad.data_type = 'RGBA'
    mix_grad.location = (-60, 150)
    mix_grad.inputs['A'].default_value = shad_col
    mix_grad.inputs['B'].default_value = base_col

    # Remap gradient factor so bottom is (1 - gradient_strength) towards shadow
    math_grad = nt.nodes.new('ShaderNodeMapRange')
    math_grad.location = (-180, 30)
    math_grad.inputs['From Min'].default_value = 0.0
    math_grad.inputs['From Max'].default_value = 1.0
    math_grad.inputs['To Min'].default_value = 1.0 - gradient_strength
    math_grad.inputs['To Max'].default_value = 1.0
    nt.links.new(map_z.outputs['Result'], math_grad.inputs['Value'])
    nt.links.new(math_grad.outputs['Result'], mix_grad.inputs['Factor'])

    # Subtle brushstroke variation
    mix_brush = nt.nodes.new('ShaderNodeMix')
    mix_brush.data_type = 'RGBA'
    mix_brush.location = (120, 150)
    mix_brush.inputs['Factor'].default_value = 0.08
    nt.links.new(mix_grad.outputs['Result'], mix_brush.inputs['A'])
    mix_brush.inputs['B'].default_value = shad_col
    # Modulate factor slightly with noise
    math_n = nt.nodes.new('ShaderNodeMath')
    math_n.operation = 'MULTIPLY'
    math_n.location = (-60, -120)
    math_n.inputs[1].default_value = 0.14
    nt.links.new(noise.outputs['Fac'], math_n.inputs[0])
    nt.links.new(math_n.outputs['Value'], mix_brush.inputs['Factor'])

    # Ambient Occlusion baked into Albedo (warm/cool tinted shadow, never pure black)
    ao = nt.nodes.new('ShaderNodeAmbientOcclusion')
    ao.location = (100, -160)
    ao.samples = 8
    ao.inputs['Distance'].default_value = 0.14

    ao_ramp = nt.nodes.new('ShaderNodeMapRange')
    ao_ramp.location = (260, -160)
    ao_ramp.inputs['From Min'].default_value = 0.25
    ao_ramp.inputs['From Max'].default_value = 1.0
    ao_ramp.inputs['To Min'].default_value = 1.0 - ao_strength
    ao_ramp.inputs['To Max'].default_value = 1.0
    ao_ramp.clamp = True
    nt.links.new(ao.outputs['AO'], ao_ramp.inputs['Value'])

    mix_ao = nt.nodes.new('ShaderNodeMix')
    mix_ao.data_type = 'RGBA'
    mix_ao.location = (340, 120)
    mix_ao.inputs['A'].default_value = shad_col
    nt.links.new(mix_brush.outputs['Result'], mix_ao.inputs['B'])
    nt.links.new(ao_ramp.outputs['Result'], mix_ao.inputs['Factor'])

    nt.links.new(mix_ao.outputs['Result'], bsdf.inputs['Base Color'])

    # Subtle Fresnel Rim via Emission (clean silhouette separation like Fortnite/SoT)
    if rim_strength > 0.0 or emission_strength > 0.0:
        lw = nt.nodes.new('ShaderNodeLayerWeight')
        lw.location = (100, -360)
        lw.inputs['Blend'].default_value = 0.22

        rim_pow = nt.nodes.new('ShaderNodeMath')
        rim_pow.operation = 'POWER'
        rim_pow.location = (260, -360)
        rim_pow.inputs[1].default_value = 3.2
        nt.links.new(lw.outputs['Facing'], rim_pow.inputs[0])

        rim_mul = nt.nodes.new('ShaderNodeMath')
        rim_mul.operation = 'MULTIPLY'
        rim_mul.location = (400, -360)
        rim_mul.inputs[1].default_value = rim_strength
        nt.links.new(rim_pow.outputs['Value'], rim_mul.inputs[0])

        if emission_strength > 0.0:
            rim_add = nt.nodes.new('ShaderNodeMath')
            rim_add.operation = 'ADD'
            rim_add.location = (480, -360)
            rim_add.inputs[1].default_value = emission_strength
            nt.links.new(rim_mul.outputs['Value'], rim_add.inputs[0])
            nt.links.new(rim_add.outputs['Value'], bsdf.inputs['Emission Strength'])
            bsdf.inputs['Emission Color'].default_value = base_col
        else:
            nt.links.new(rim_mul.outputs['Value'], bsdf.inputs['Emission Strength'])
            bsdf.inputs['Emission Color'].default_value = rim_col

    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])
    return mat


def make_skin_material(
    name: str,
    skin_hex: str,
    shadow_hex: str,
    blush_hex: str,
    lip_hex: str,
    human,
    landmarks: dict,
    mole_offset=None,
):
    """
    Stylized skin material using baked Vertex Color attributes on the human mesh
    for exact lip tinting, warm cheek/nose blush, and beauty mark (mole).
    """
    # Bake exact facial mask color attribute onto mesh vertices
    mesh = human.data
    if "FaceMask" in mesh.color_attributes:
        mesh.color_attributes.remove(mesh.color_attributes["FaceMask"])
    col_attr = mesh.color_attributes.new(name="FaceMask", type='FLOAT_COLOR', domain='POINT')

    vg_lips = human.vertex_groups.get('lips')
    lips_idx = vg_lips.index if vg_lips else -1

    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    lp = landmarks['lips']['center']
    nose_tip = Vector((0.0, landmarks['lips']['min'].y - 0.018, (el.z + lp.z) * 0.5 + 0.002))
    cheek_l = Vector((el.x + 0.016, el.y - 0.006, (el.z + lp.z) * 0.5 + 0.006))
    cheek_r = Vector((er.x - 0.016, er.y - 0.006, (er.z + lp.z) * 0.5 + 0.006))

    # Find exact surface point on skin for mole so it sits right on the mesh
    mole_surface_pt = None
    if mole_offset is not None:
        raw_mole = Vector((
            mole_offset[0],
            landmarks['lips']['min'].y - 0.015 + mole_offset[1],
            landmarks['lips']['max'].z + mole_offset[2],
        ))
        ok, loc, norm, fidx = human.closest_point_on_mesh(raw_mole)
        if ok:
            mole_surface_pt = loc

    for i, v in enumerate(mesh.vertices):
        co = v.co
        # R = lip mask (exact from MPFB2 'lips' vertex group!)
        lip_w = 0.0
        if lips_idx >= 0:
            for g in v.groups:
                if g.group == lips_idx:
                    lip_w = g.weight
                    break

        # G = warm blush on cheeks & nose tip
        blush_w = 0.0
        for center, rad, str_w in [
            (nose_tip, 0.030, 0.35),
            (cheek_l, 0.048, 0.34),
            (cheek_r, 0.048, 0.34),
        ]:
            d = (co - center).length
            if d < rad:
                t = 1.0 - (d / rad)
                t = t * t * (3.0 - 2.0 * t)
                blush_w = max(blush_w, t * str_w)

        # B = mole mask (sharp small dot right on skin surface)
        mole_w = 0.0
        if mole_surface_pt is not None:
            dm = (co - mole_surface_pt).length
            if dm < 0.0042:
                mole_w = 1.0 - (dm / 0.0042) ** 2

        col_attr.data[i].color = (lip_w, blush_w, mole_w, 1.0)

    mat = make_stylized_material(
        name=name,
        base_hex=skin_hex,
        shadow_hex=shadow_hex,
        roughness=0.58,
        metallic=0.0,
        rim_strength=0.16,
        rim_hex='#FFE6D2',
        z_min=0.0,
        z_max=1.80,
        gradient_strength=0.14,
        ao_strength=0.22,
    )
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
    if 'Subsurface Weight' in bsdf.inputs:
        bsdf.inputs['Subsurface Weight'].default_value = 0.16
    if 'Subsurface Scale' in bsdf.inputs:
        bsdf.inputs['Subsurface Scale'].default_value = 0.009

    base_link = bsdf.inputs['Base Color'].links[0]
    prev_socket = base_link.from_socket
    nt.links.remove(base_link)

    attr_node = nt.nodes.new('ShaderNodeAttribute')
    attr_node.attribute_name = "FaceMask"
    attr_node.location = (-220, 480)

    sep = nt.nodes.new('ShaderNodeSeparateColor')
    sep.location = (-40, 480)
    nt.links.new(attr_node.outputs['Color'], sep.inputs['Color'])

    # 1. Mix warm cheek/nose blush (Green channel)
    mix_blush = nt.nodes.new('ShaderNodeMix')
    mix_blush.data_type = 'RGBA'
    mix_blush.location = (180, 520)
    mix_blush.inputs['B'].default_value = hex_to_linear(blush_hex)
    nt.links.new(prev_socket, mix_blush.inputs['A'])
    nt.links.new(sep.outputs['Green'], mix_blush.inputs['Factor'])

    # 2. Mix lips tint (Red channel * 0.62)
    lip_mul = nt.nodes.new('ShaderNodeMath')
    lip_mul.operation = 'MULTIPLY'
    lip_mul.location = (180, 340)
    lip_mul.inputs[1].default_value = 0.62
    nt.links.new(sep.outputs['Red'], lip_mul.inputs[0])

    mix_lips = nt.nodes.new('ShaderNodeMix')
    mix_lips.data_type = 'RGBA'
    mix_lips.location = (360, 480)
    mix_lips.inputs['B'].default_value = hex_to_linear(lip_hex)
    nt.links.new(mix_blush.outputs['Result'], mix_lips.inputs['A'])
    nt.links.new(lip_mul.outputs['Value'], mix_lips.inputs['Factor'])

    # 3. Mix beauty mark / mole (Blue channel)
    mix_mole = nt.nodes.new('ShaderNodeMix')
    mix_mole.data_type = 'RGBA'
    mix_mole.location = (520, 480)
    mix_mole.inputs['B'].default_value = hex_to_linear('#382016')
    nt.links.new(mix_lips.outputs['Result'], mix_mole.inputs['A'])
    nt.links.new(sep.outputs['Blue'], mix_mole.inputs['Factor'])

    nt.links.new(mix_mole.outputs['Result'], bsdf.inputs['Base Color'])
    return mat


def make_camo_material(
    name: str,
    col1_hex: str = '#7A7C7E',
    col2_hex: str = '#525457',
    col3_hex: str = '#A3A09C',
    shadow_hex: str = '#393B3E',
):
    """Stylized hand-painted grey tie-dye / camo fabric material (large clean shapes, no photo noise)."""
    mat = make_stylized_material(
        name=name,
        base_hex=col1_hex,
        shadow_hex=shadow_hex,
        roughness=0.84,
        metallic=0.0,
        rim_strength=0.16,
        z_min=0.0,
        z_max=1.10,
        gradient_strength=0.25,
        ao_strength=0.32,
    )
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')

    # Replace base color input to mix_grad with procedural stylized camo
    tex_coord = nt.nodes.new('ShaderNodeTexCoord')
    tex_coord.location = (-900, 400)

    n1 = nt.nodes.new('ShaderNodeTexNoise')
    n1.location = (-680, 480)
    n1.inputs['Scale'].default_value = 9.5
    n1.inputs['Detail'].default_value = 3.0
    n1.inputs['Roughness'].default_value = 0.52
    n1.inputs['Distortion'].default_value = 0.85
    nt.links.new(tex_coord.outputs['Object'], n1.inputs['Vector'])

    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.location = (-440, 480)
    elts = ramp.color_ramp.elements
    elts[0].position = 0.36
    elts[0].color = hex_to_linear(col2_hex)
    elts[1].position = 0.56
    elts[1].color = hex_to_linear(col1_hex)
    e2 = ramp.color_ramp.elements.new(0.72)
    e2.color = hex_to_linear(col3_hex)
    nt.links.new(n1.outputs['Fac'], ramp.inputs['Fac'])

    # Blend camo into AO + gradient
    base_link = bsdf.inputs['Base Color'].links[0]
    ao_node = base_link.from_node  # mix_ao
    # Connect camo to mix_ao B (multiply with gradient lightly)
    mix_camo_grad = nt.nodes.new('ShaderNodeMix')
    mix_camo_grad.data_type = 'RGBA'
    mix_camo_grad.blend_type = 'MULTIPLY'
    mix_camo_grad.location = (180, 380)
    mix_camo_grad.inputs['Factor'].default_value = 0.35
    nt.links.new(ramp.outputs['Color'], mix_camo_grad.inputs['A'])
    nt.links.new(ao_node.inputs['B'].links[0].from_socket, mix_camo_grad.inputs['B'])
    nt.links.new(mix_camo_grad.outputs['Result'], ao_node.inputs['B'])
    return mat


def make_eye_material(name: str, iris_hex: str = '#3B2316', iris_light_hex: str = '#6E4226'):
    """Stylized eye shader with clean dark-brown iris, pupil, limbal ring, and hand-painted highlights."""
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new('ShaderNodeOutputMaterial')
    out.location = (900, 0)
    bsdf = nt.nodes.new('ShaderNodeBsdfPrincipled')
    bsdf.location = (620, 0)
    bsdf.inputs['Roughness'].default_value = 0.15
    if 'Coat Weight' in bsdf.inputs:
        bsdf.inputs['Coat Weight'].default_value = 0.65
        bsdf.inputs['Coat Roughness'].default_value = 0.08
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])

    # Generated coordinates deform WITH Armature so iris/pupil stay locked when head rotates!
    # Map Generated [0..1] -> [-1..1] unit sphere coordinates (front is -Y)
    tc = nt.nodes.new('ShaderNodeTexCoord')
    tc.location = (-950, 0)
    vsub = nt.nodes.new('ShaderNodeVectorMath')
    vsub.operation = 'SUBTRACT'
    vsub.location = (-780, 0)
    vsub.inputs[1].default_value = (0.5, 0.5, 0.5)
    nt.links.new(tc.outputs['Generated'], vsub.inputs[0])

    vscale = nt.nodes.new('ShaderNodeVectorMath')
    vscale.operation = 'SCALE'
    vscale.location = (-620, 0)
    vscale.inputs['Scale'].default_value = 2.0
    nt.links.new(vsub.outputs['Vector'], vscale.inputs[0])

    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    sep.location = (-460, 0)
    nt.links.new(vscale.outputs['Vector'], sep.inputs['Vector'])

    # Radial distance in XZ plane (front of eye is -Y)
    comb = nt.nodes.new('ShaderNodeCombineXYZ')
    comb.location = (-360, 80)
    nt.links.new(sep.outputs['X'], comb.inputs['X'])
    nt.links.new(sep.outputs['Z'], comb.inputs['Z'])

    vlen = nt.nodes.new('ShaderNodeVectorMath')
    vlen.operation = 'LENGTH'
    vlen.location = (-180, 80)
    nt.links.new(comb.outputs['Vector'], vlen.inputs[0])

    # Iris / Pupil / Sclera ramp (normalized to local sphere radius=1.0)
    # Pupil: 0..0.24, Iris: 0.24..0.52, Limbal ring: 0.52..0.58, Sclera: >0.58
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    ramp.location = (20, 120)
    cr = ramp.color_ramp
    cr.elements[0].position = 0.21
    cr.elements[0].color = (0.015, 0.010, 0.010, 1.0)  # pupil
    cr.elements[1].position = 0.25
    cr.elements[1].color = hex_to_linear(iris_hex)
    e_light = cr.elements.new(0.41)
    e_light.color = hex_to_linear(iris_light_hex)
    e_limb = cr.elements.new(0.51)
    e_limb.color = (0.03, 0.018, 0.012, 1.0)  # dark limbal ring
    e_scl = cr.elements.new(0.57)
    e_scl.color = hex_to_linear('#F3ECE4')  # warm sclera
    nt.links.new(vlen.outputs['Value'], ramp.inputs['Fac'])

    # Hand-painted specular catchlight dot (top-right of iris in local XZ)
    hl_dist = nt.nodes.new('ShaderNodeVectorMath')
    hl_dist.operation = 'DISTANCE'
    hl_dist.location = (-180, -180)
    hl_dist.inputs[1].default_value = (0.18, 0.0, 0.20)
    nt.links.new(comb.outputs['Vector'], hl_dist.inputs[0])

    hl_mask = nt.nodes.new('ShaderNodeMapRange')
    hl_mask.location = (20, -180)
    hl_mask.inputs['From Min'].default_value = 0.07
    hl_mask.inputs['From Max'].default_value = 0.13
    hl_mask.inputs['To Min'].default_value = 1.0
    hl_mask.inputs['To Max'].default_value = 0.0
    hl_mask.clamp = True
    nt.links.new(hl_dist.outputs['Value'], hl_mask.inputs['Value'])

    # Only on front hemisphere (Y < 0)
    front_mask = nt.nodes.new('ShaderNodeMath')
    front_mask.operation = 'LESS_THAN'
    front_mask.location = (-180, -340)
    front_mask.inputs[1].default_value = 0.0
    nt.links.new(sep.outputs['Y'], front_mask.inputs[0])

    hl_final = nt.nodes.new('ShaderNodeMath')
    hl_final.operation = 'MULTIPLY'
    hl_final.location = (200, -200)
    nt.links.new(hl_mask.outputs['Result'], hl_final.inputs[0])
    nt.links.new(front_mask.outputs['Value'], hl_final.inputs[1])

    mix_hl = nt.nodes.new('ShaderNodeMix')
    mix_hl.data_type = 'RGBA'
    mix_hl.location = (380, 60)
    mix_hl.inputs['B'].default_value = (1.0, 0.99, 0.96, 1.0)
    nt.links.new(ramp.outputs['Color'], mix_hl.inputs['A'])
    nt.links.new(hl_final.outputs['Value'], mix_hl.inputs['Factor'])

    nt.links.new(mix_hl.outputs['Result'], bsdf.inputs['Base Color'])
    # Subtle emission on catchlight so eyes always sparkle even in dim twilight
    bsdf.inputs['Emission Color'].default_value = (1.0, 0.98, 0.95, 1.0)
    nt.links.new(hl_final.outputs['Value'], bsdf.inputs['Emission Strength'])
    return mat


def make_image_material(name: str, img_datablock, roughness: float = 0.65, metallic: float = 0.0):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new('ShaderNodeOutputMaterial')
    out.location = (500, 0)
    bsdf = nt.nodes.new('ShaderNodeBsdfPrincipled')
    bsdf.location = (200, 0)
    bsdf.inputs['Roughness'].default_value = roughness
    bsdf.inputs['Metallic'].default_value = metallic

    tex = nt.nodes.new('ShaderNodeTexImage')
    tex.location = (-150, 0)
    tex.image = img_datablock

    nt.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])
    nt.links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])
    return mat


# ---------------------------------------------------------------------------
# Eyes & Eyebrows Geometry
# ---------------------------------------------------------------------------

def bind_to_bone(obj, rig, bone_name: str):
    """Bind an object rigidly to a single bone of the rig."""
    obj.parent = rig
    obj.vertex_groups.clear()
    vg = obj.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(obj.data.vertices))), 1.0, 'REPLACE')
    mod = obj.modifiers.new(name='Armature', type='ARMATURE')
    mod.object = rig


def create_stylized_eyes(name_prefix: str, rig, landmarks: dict, iris_hex='#3B2316', iris_light_hex='#6E4226'):
    """Create left and right stylized eyeballs positioned precisely in MPFB2 eye sockets."""
    mat = make_eye_material(f"{name_prefix}_EyeMat", iris_hex=iris_hex, iris_light_hex=iris_light_hex)
    eyes = []
    for side, key in [('L', 'eye_l'), ('R', 'eye_r')]:
        if key not in landmarks:
            continue
        info = landmarks[key]
        center = info['center']
        radius = max(info['size'].x, info['size'].z) * 0.52

        bpy.ops.mesh.primitive_uv_sphere_add(segments=16, ring_count=12, radius=1.0, location=(0, 0, 0))
        eye = bpy.context.active_object
        eye.name = f"{name_prefix}_Eye_{side}"
        # Keep local unit sphere so shader Object coords work at radius=1.0!
        # Apply scale only via object scale or keep scale uniform:
        # Actually, for Unity FBX we want Scale=(1,1,1), so let's bake radius into vertices
        # AND adjust shader scale? Even cleaner: scale UV sphere to radius and use shader Mapping!
        # Let's scale vertices to radius and scale Object coords by 1/radius in eye shader.
        eye.scale = (radius, radius, radius)
        eye.location = center
        set_smooth_shading(eye)
        eye.data.materials.append(mat)
        bind_to_bone(eye, rig, 'head')
        eyes.append(eye)

    # Bake scale into vertices (Generated coords automatically normalize to [0..1] regardless of radius!)
    for eye in eyes:
        bpy.context.view_layer.objects.active = eye
        eye.select_set(True)
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        eye.select_set(False)

    return eyes


def create_stylized_eyebrows(name: str, human, rig, landmarks: dict, hair_mat, thickness=0.0055):
    """Create crisp sculpted 3D eyebrow geometry floating cleanly on the brow ridge surface."""
    el = landmarks['eye_l']['center']
    er = landmarks['eye_r']['center']
    eye_r = landmarks['eye_l']['size'].x * 0.5

    bm = bmesh.new()
    for sign in (1.0, -1.0):
        cx = el.x if sign > 0 else er.x
        cy = el.y if sign > 0 else er.y
        cz = el.z if sign > 0 else er.z

        # 6 stations from inner brow to outer tail, projected onto exact forehead surface
        stations = [
            # (dx_from_eye, dz_above_eye, half_height)
            (-0.78 * eye_r, 0.94 * eye_r, 0.0048),
            (-0.35 * eye_r, 1.00 * eye_r, 0.0054),
            (0.10 * eye_r, 1.04 * eye_r, 0.0052),
            (0.55 * eye_r, 1.03 * eye_r, 0.0046),
            (0.98 * eye_r, 0.96 * eye_r, 0.0034),
            (1.32 * eye_r, 0.86 * eye_r, 0.0016),
        ]
        rings = []
        for dx, dz, hh in stations:
            probe = Vector((cx + sign * dx, cy - 0.040, cz + dz))
            ok, loc, norm, _ = human.closest_point_on_mesh(probe)
            if ok:
                # Sit slightly outside skin along outward normal + slight forward push
                surf = loc + norm.normalized() * 0.0032
                fwd = norm.normalized()
            else:
                surf = Vector((cx + sign * dx, cy - 0.018, cz + dz))
                fwd = Vector((0.0, -1.0, 0.0))

            ring = [
                bm.verts.new(surf + fwd * (thickness * 0.75)),
                bm.verts.new(surf + Vector((0, 0, hh))),
                bm.verts.new(surf - fwd * (thickness * 0.45)),
                bm.verts.new(surf - Vector((0, 0, hh))),
            ]
            rings.append(ring)

        for i in range(len(rings) - 1):
            r0, r1 = rings[i], rings[i + 1]
            for j in range(4):
                jn = (j + 1) % 4
                if sign > 0:
                    bm.faces.new((r0[j], r0[jn], r1[jn], r1[j]))
                else:
                    bm.faces.new((r0[jn], r0[j], r1[j], r1[jn]))
        bm.faces.new(rings[0][::-1] if sign > 0 else rings[0])
        bm.faces.new(rings[-1] if sign > 0 else rings[-1][::-1])

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    brows = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(brows)
    brows.data.materials.append(hair_mat)

    set_smooth_shading(brows)
    bind_to_bone(brows, rig, 'head')
    return brows


# ---------------------------------------------------------------------------
# Conformal Garment Extraction & Body Optimization
# ---------------------------------------------------------------------------

def extract_garment_from_human(
    human,
    rig,
    name: str,
    poly_predicate,
    inflate: float = 0.010,
    smooth_iters: int = 8,
    smooth_factor: float = 0.5,
    decimate_ratio: float = 0.55,
    solidify_thickness: float = 0.0,
    material=None,
):
    """
    Duplicate a region of the base human mesh matching poly_predicate(center_vec),
    inflate cleanly along normals, smooth into crisp stylized clothing,
    decimate to stay within game poly budget, and preserve exact rig weights!
    """
    bpy.ops.object.select_all(action='DESELECT')
    human.select_set(True)
    bpy.context.view_layer.objects.active = human
    bpy.ops.object.duplicate()
    garment = bpy.context.active_object
    garment.name = name

    # Clear shape keys on garment (clothing doesn't need facial expressions)
    if garment.data.shape_keys:
        garment.shape_key_clear()

    # Keep only matching polygons
    bpy.ops.object.mode_set(mode='EDIT')
    bm = bmesh.from_edit_mesh(garment.data)
    bm.faces.ensure_lookup_table()
    to_del = [f for f in bm.faces if not poly_predicate(f.calc_center_median())]
    if to_del:
        bmesh.ops.delete(bm, geom=to_del, context='FACES')
    # Delete loose verts/edges
    loose_v = [v for v in bm.verts if not v.link_faces]
    if loose_v:
        bmesh.ops.delete(bm, geom=loose_v, context='VERTS')
    bmesh.update_edit_mesh(garment.data)
    bpy.ops.object.mode_set(mode='OBJECT')

    # Temporarily disable Armature modifier while sculpting garment
    arm_mod = next((m for m in garment.modifiers if m.type == 'ARMATURE'), None)
    if arm_mod:
        arm_mod.show_viewport = False

    # Inflate along normals
    if abs(inflate) > 1e-5:
        disp = garment.modifiers.new(name='Inflate', type='DISPLACE')
        disp.direction = 'NORMAL'
        disp.mid_level = 0.0
        disp.strength = inflate
        bpy.ops.object.modifier_apply(modifier=disp.name)

    # Smooth for stylized clean silhouette (removes anatomical muscle noise)
    if smooth_iters > 0:
        sm = garment.modifiers.new(name='Smooth', type='SMOOTH')
        sm.factor = smooth_factor
        sm.iterations = smooth_iters
        bpy.ops.object.modifier_apply(modifier=sm.name)

    # Optional decimate for poly budget
    if 0.05 < decimate_ratio < 0.99:
        dec = garment.modifiers.new(name='Decimate', type='DECIMATE')
        dec.ratio = decimate_ratio
        bpy.ops.object.modifier_apply(modifier=dec.name)

    # Optional solidify for crisp cuffs/vest edges
    if solidify_thickness > 1e-5:
        sol = garment.modifiers.new(name='Solidify', type='SOLIDIFY')
        sol.thickness = solidify_thickness
        sol.offset = 1.0
        bpy.ops.object.modifier_apply(modifier=sol.name)

    # Re-enable Armature modifier
    if arm_mod:
        arm_mod.show_viewport = True
    else:
        arm_mod = garment.modifiers.new(name='Armature', type='ARMATURE')
        arm_mod.object = rig
    garment.parent = rig

    if material is not None:
        garment.data.materials.clear()
        garment.data.materials.append(material)

    set_smooth_shading(garment)
    return garment


def delete_hidden_body_polys(human, hide_predicate):
    """
    Delete polygons of the base human mesh hidden beneath clothing.
    Guarantees 0% skin-through-cloth clipping and cuts triangle count dramatically!
    """
    bpy.context.view_layer.objects.active = human
    bpy.ops.object.mode_set(mode='EDIT')
    bm = bmesh.from_edit_mesh(human.data)
    bm.faces.ensure_lookup_table()
    to_del = [f for f in bm.faces if hide_predicate(f.calc_center_median())]
    if to_del:
        bmesh.ops.delete(bm, geom=to_del, context='FACES')
    loose_v = [v for v in bm.verts if not v.link_faces]
    if loose_v:
        bmesh.ops.delete(bm, geom=loose_v, context='VERTS')
    bmesh.update_edit_mesh(human.data)
    bpy.ops.object.mode_set(mode='OBJECT')


def decimate_body_preserving_shapekeys(human, target_ratio: float = 0.48, protect_face_z: float = None):
    """
    Decimate the visible body mesh (primarily hands/neck/back of head) while preserving
    all facial Shape Keys via KDTree delta transfer and preserving all rig vertex groups!
    """
    mesh = human.data
    has_sk = mesh.shape_keys is not None and len(mesh.shape_keys.key_blocks) > 1
    orig_basis = [v.co.copy() for v in mesh.vertices]
    sk_deltas = {}
    if has_sk:
        for kb in mesh.shape_keys.key_blocks:
            if kb.name == 'Basis':
                continue
            sk_deltas[kb.name] = [kb.data[i].co - orig_basis[i] for i in range(len(orig_basis))]

    # Build KDTree on original basis vertices
    kd = KDTree(len(orig_basis))
    for i, co in enumerate(orig_basis):
        kd.insert(co, i)
    kd.balance()

    # Clear shape keys so Decimate modifier can be applied cleanly
    if has_sk:
        human.shape_key_clear()

    # Temporarily disable Armature modifier before applying Decimate
    arm_mod = next((m for m in human.modifiers if m.type == 'ARMATURE'), None)
    if arm_mod:
        arm_mod.show_viewport = False

    # Optionally protect front face area with lower decimation via vertex group
    vg_dec = None
    if protect_face_z is not None:
        vg_dec = human.vertex_groups.new(name="_DecimateWeight")
        for v in mesh.vertices:
            # Front face stays high-detail (weight 0.25), hands & neck decimate cleanly (weight 1.0)
            if v.co.z > protect_face_z and v.co.y < 0.0:
                w = 0.30
            else:
                w = 1.0
            vg_dec.add([v.index], w, 'REPLACE')

    bpy.context.view_layer.objects.active = human
    dec = human.modifiers.new(name="BodyBudgetDecimate", type='DECIMATE')
    dec.ratio = target_ratio
    if vg_dec is not None:
        dec.vertex_group = vg_dec.name
        dec.vertex_group_factor = 1.0
    bpy.ops.object.modifier_apply(modifier=dec.name)

    vg_tmp = human.vertex_groups.get("_DecimateWeight")
    if vg_tmp is not None:
        human.vertex_groups.remove(vg_tmp)

    if arm_mod:
        arm_mod.show_viewport = True

    # Restore all facial Shape Keys via KDTree nearest-vertex delta transfer
    if has_sk:
        human.shape_key_add(name='Basis', from_mix=False)
        for sk_name, deltas in sk_deltas.items():
            kb = human.shape_key_add(name=sk_name, from_mix=False)
            kb.value = 0.0
            for i, v in enumerate(human.data.vertices):
                _, orig_idx, _ = kd.find(v.co)
                kb.data[i].co = v.co + deltas[orig_idx]

    set_smooth_shading(human)


# ---------------------------------------------------------------------------
# Studio Lighting, Camera, Rendering & Showcase Sheet Composition
# ---------------------------------------------------------------------------

def setup_studio_scene(use_cycles: bool = False):
    """Configure clean 3-point studio lighting and EEVEE Next (or Cycles) renderer."""
    scene = bpy.context.scene
    if use_cycles:
        scene.render.engine = 'CYCLES'
        scene.cycles.device = 'CPU'
        scene.cycles.samples = 48
        scene.cycles.use_denoising = True
    else:
        scene.render.engine = 'BLENDER_EEVEE_NEXT'
        scene.eevee.taa_render_samples = 32
        if hasattr(scene.eevee, 'use_gtao'):
            scene.eevee.use_gtao = True

    scene.view_settings.view_transform = 'AgX'
    scene.view_settings.look = 'AgX - Punchy'
    scene.view_settings.exposure = 0.05
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'

    # Clean studio world background (soft neutral slate blue-grey)
    world = bpy.data.worlds.new("StudioWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs['Color'].default_value = hex_to_linear('#262E38')
        bg.inputs['Strength'].default_value = 0.75

    # Studio pedestal / subtle ground disc
    bpy.ops.mesh.primitive_cylinder_add(vertices=48, radius=0.68, depth=0.04, location=(0, 0, -0.02))
    pedestal = bpy.context.active_object
    pedestal.name = "Studio_Pedestal"
    ped_mat = make_stylized_material(
        "Studio_Pedestal_Mat", '#2C343E', '#1B2026', roughness=0.78, rim_strength=0.05, z_min=-0.05, z_max=0.05
    )
    pedestal.data.materials.append(ped_mat)
    set_smooth_shading(pedestal)

    # 3-point studio lighting (Warm Key, Cool Fill, Crisp Rim)
    lights = []
    light_specs = [
        ("Key_Light", 'AREA', (2.2, -2.6, 2.8), (58, 0, 38), 260.0, 2.2, '#FFF1D6'),
        ("Fill_Light", 'AREA', (-2.6, -1.8, 1.8), (72, 0, -52), 110.0, 3.0, '#A8C8E8'),
        ("Rim_Light", 'AREA', (-0.6, 2.4, 2.5), (120, 0, -168), 210.0, 1.8, '#FFD8A8'),
    ]
    for lname, ltype, loc, rot_deg, energy, size, color_hex in light_specs:
        ldata = bpy.data.lights.new(name=lname, type=ltype)
        ldata.energy = energy
        ldata.color = hex_to_linear(color_hex)[:3]
        if ltype == 'AREA':
            ldata.size = size
        lobj = bpy.data.objects.new(name=lname, object_data=ldata)
        bpy.context.collection.objects.link(lobj)
        lobj.location = loc
        lobj.rotation_euler = tuple(math.radians(a) for a in rot_deg)
        lights.append(lobj)

    # Camera
    cam_data = bpy.data.cameras.new(name="Studio_Cam")
    cam_data.lens = 55.0
    cam_obj = bpy.data.objects.new(name="Studio_Cam", object_data=cam_data)
    bpy.context.collection.objects.link(cam_obj)
    scene.camera = cam_obj
    return cam_obj, [pedestal] + lights + [cam_obj]


def aim_camera(cam_obj, location, target, lens=55.0):
    cam_obj.data.lens = lens
    cam_obj.location = Vector(location)
    direction = Vector(target) - cam_obj.location
    rot_quat = direction.to_track_quat('-Z', 'Y')
    cam_obj.rotation_euler = rot_quat.to_euler()


def render_view(cam_obj, out_path: str, width: int, height: int, location, target, lens=55.0):
    scene = bpy.context.scene
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.filepath = out_path
    aim_camera(cam_obj, location, target, lens=lens)
    bpy.ops.render.render(write_still=True)


# ---------------------------------------------------------------------------
# Pure-NumPy + Blender Image API Showcase Sheet Composer (Zero PIL Dependency)
# ---------------------------------------------------------------------------

_FONT_5X7 = {
    'A': ["01110", "10001", "10001", "11111", "10001", "10001", "10001"],
    'B': ["11110", "10001", "10001", "11110", "10001", "10001", "11110"],
    'C': ["01110", "10001", "10000", "10000", "10000", "10001", "01110"],
    'D': ["11100", "10010", "10001", "10001", "10001", "10010", "11100"],
    'E': ["11111", "10000", "10000", "11110", "10000", "10000", "11111"],
    'F': ["11111", "10000", "10000", "11110", "10000", "10000", "10000"],
    'G': ["01110", "10001", "10000", "10111", "10001", "10001", "01110"],
    'H': ["10001", "10001", "10001", "11111", "10001", "10001", "10001"],
    'I': ["01110", "00100", "00100", "00100", "00100", "00100", "01110"],
    'J': ["00111", "00010", "00010", "00010", "10010", "10010", "01100"],
    'K': ["10001", "10010", "10100", "11000", "10100", "10010", "10001"],
    'L': ["10000", "10000", "10000", "10000", "10000", "10000", "11111"],
    'M': ["10001", "11011", "10101", "10101", "10001", "10001", "10001"],
    'N': ["10001", "11001", "10101", "10011", "10001", "10001", "10001"],
    'O': ["01110", "10001", "10001", "10001", "10001", "10001", "01110"],
    'P': ["11110", "10001", "10001", "11110", "10000", "10000", "10000"],
    'Q': ["01110", "10001", "10001", "10001", "10101", "10010", "01101"],
    'R': ["11110", "10001", "10001", "11110", "10100", "10010", "10001"],
    'S': ["01111", "10000", "10000", "01110", "00001", "00001", "11110"],
    'T': ["11111", "00100", "00100", "00100", "00100", "00100", "00100"],
    'U': ["10001", "10001", "10001", "10001", "10001", "10001", "01110"],
    'V': ["10001", "10001", "10001", "10001", "10001", "01010", "00100"],
    'W': ["10001", "10001", "10001", "10101", "10101", "11011", "10001"],
    'X': ["10001", "10001", "01010", "00100", "01010", "10001", "10001"],
    'Y': ["10001", "10001", "01010", "00100", "00100", "00100", "00100"],
    'Z': ["11111", "00001", "00010", "00100", "01000", "10000", "11111"],
    '0': ["01110", "10011", "10101", "10101", "11001", "10001", "01110"],
    '1': ["00100", "01100", "00100", "00100", "00100", "00100", "01110"],
    '2': ["01110", "10001", "00001", "00110", "01000", "10000", "11111"],
    '3': ["11110", "00001", "00001", "01110", "00001", "00001", "11110"],
    '4': ["00010", "00110", "01010", "10010", "11111", "00010", "00010"],
    '5': ["11111", "10000", "11110", "00001", "00001", "10001", "01110"],
    '6': ["01110", "10000", "11110", "10001", "10001", "10001", "01110"],
    '7': ["11111", "00001", "00010", "00100", "01000", "01000", "01000"],
    '8': ["01110", "10001", "10001", "01110", "10001", "10001", "01110"],
    '9': ["01110", "10001", "10001", "01111", "00001", "00001", "01110"],
    '#': ["01010", "11111", "01010", "01010", "11111", "01010", "00000"],
    '/': ["00001", "00010", "00010", "00100", "01000", "01000", "10000"],
    '-': ["00000", "00000", "00000", "11111", "00000", "00000", "00000"],
    '.': ["00000", "00000", "00000", "00000", "00000", "01100", "01100"],
    ':': ["00000", "01100", "01100", "00000", "01100", "01100", "00000"],
    '|': ["00100", "00100", "00100", "00100", "00100", "00100", "00100"],
    ' ': ["00000", "00000", "00000", "00000", "00000", "00000", "00000"],
}


def draw_text_rgba(canvas: np.ndarray, text: str, x: int, y_top: int, scale: int = 3, color=(0.94, 0.92, 0.90, 1.0)):
    """Draw crisp pixel text onto an RGBA float32 canvas (origin bottom-left, y_top is from top)."""
    h, w, _ = canvas.shape
    cx = x
    for ch in text.upper():
        glyph = _FONT_5X7.get(ch, _FONT_5X7[' '])
        for row_idx, row in enumerate(glyph):
            for col_idx, bit in enumerate(row):
                if bit == '1':
                    px0 = cx + col_idx * scale
                    py_top = y_top + row_idx * scale
                    py0 = h - py_top - scale
                    if 0 <= py0 and py0 + scale <= h and 0 <= px0 and px0 + scale <= w:
                        canvas[py0:py0 + scale, px0:px0 + scale] = color
        cx += 6 * scale


def _load_image_rgba(path: str, target_w: int, target_h: int):
    """Load an image via Blender Image API and center-crop/fit to (target_w, target_h) RGBA float32."""
    img = bpy.data.images.load(path, check_existing=False)
    iw, ih = img.size[0], img.size[1]
    buf = np.empty(iw * ih * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    arr = buf.reshape((ih, iw, 4))
    bpy.data.images.remove(img)

    # Fit inside target box preserving aspect ratio (letterbox/crop nicely)
    scale = min(target_w / iw, target_h / ih)
    nw = max(1, int(round(iw * scale)))
    nh = max(1, int(round(ih * scale)))

    # Bilinear-ish nearest resize via numpy index grid
    ys = np.linspace(0, ih - 1, nh).astype(np.int32)
    xs = np.linspace(0, iw - 1, nw).astype(np.int32)
    resized = arr[np.ix_(ys, xs)]

    out = np.zeros((target_h, target_w, 4), dtype=np.float32)
    bg = hex_to_srgb_float('#1E242B')
    out[:, :, 0] = bg[0]
    out[:, :, 1] = bg[1]
    out[:, :, 2] = bg[2]
    out[:, :, 3] = 1.0

    ox = (target_w - nw) // 2
    oy = (target_h - nh) // 2
    out[oy:oy + nh, ox:ox + nw] = resized
    return out


def compose_showcase_sheet(
    out_path: str,
    title: str,
    subtitle: str,
    panels: list,  # list of (label, image_path)
    width: int = 1920,
    height: int = 1080,
):
    """Compose a 1920x1080 showcase PNG with header, 5 panels, borders, and labels."""
    canvas = np.zeros((height, width, 4), dtype=np.float32)
    bg = hex_to_srgb_float('#1A2026')
    canvas[:, :, 0] = bg[0]
    canvas[:, :, 1] = bg[1]
    canvas[:, :, 2] = bg[2]
    canvas[:, :, 3] = 1.0

    # Orange top accent bar (ZAO corporate #FF6B1A)
    orange = hex_to_srgb_float('#FF6B1A') + (1.0,)
    canvas[height - 8:height, :] = orange

    # Header text
    draw_text_rgba(canvas, title, x=36, y_top=26, scale=4, color=(0.94, 0.93, 0.90, 1.0))
    draw_text_rgba(canvas, subtitle, x=36, y_top=66, scale=2, color=orange)

    # Panel layout
    n = len(panels)
    margin_x = 24
    gap = 16
    top_area = 104
    bottom_area = 52
    panel_h = height - top_area - bottom_area
    panel_w = (width - 2 * margin_x - gap * (n - 1)) // n

    border_col = hex_to_srgb_float('#39434F') + (1.0,)
    for i, (label, img_path) in enumerate(panels):
        px = margin_x + i * (panel_w + gap)
        py = bottom_area
        if os.path.exists(img_path):
            p_arr = _load_image_rgba(img_path, panel_w, panel_h)
            canvas[py:py + panel_h, px:px + panel_w] = p_arr
        # 2px border
        canvas[py:py + 2, px:px + panel_w] = border_col
        canvas[py + panel_h - 2:py + panel_h, px:px + panel_w] = border_col
        canvas[py:py + panel_h, px:px + 2] = border_col
        canvas[py:py + panel_h, px + panel_w - 2:px + panel_w] = border_col

        # Label below panel
        draw_text_rgba(canvas, label, x=px + 8, y_top=height - bottom_area + 16, scale=2, color=(0.90, 0.89, 0.86, 1.0))

    # Save via Blender Image API
    out_img = bpy.data.images.new("ShowcaseOut", width=width, height=height, alpha=True)
    out_img.pixels.foreach_set(canvas.ravel())
    out_img.filepath_raw = out_path
    out_img.file_format = 'PNG'
    out_img.save()
    bpy.data.images.remove(out_img)


# ---------------------------------------------------------------------------
# Unity Humanoid FBX Export
# ---------------------------------------------------------------------------

def export_unity_fbx(filepath: str, rig, meshes: list):
    """Export rig + character meshes to Unity Humanoid-ready FBX (1 unit = 1m, Y-up, Z-forward)."""
    bpy.ops.object.select_all(action='DESELECT')
    rig.select_set(True)
    for m in meshes:
        if m is not None:
            m.select_set(True)
    bpy.context.view_layer.objects.active = rig

    os.makedirs(os.path.dirname(filepath), exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=filepath,
        use_selection=True,
        object_types={'ARMATURE', 'MESH'},
        apply_scale_options='FBX_SCALE_ALL',
        global_scale=1.0,
        axis_forward='-Z',
        axis_up='Y',
        use_mesh_modifiers=True,
        mesh_smooth_type='FACE',
        add_leaf_bones=False,
        bake_anim=False,
        path_mode='COPY',
        embed_textures=True,
    )
