"""
ZAO POSLEDNIY ULOV — Master Blender-to-Unity Material Baker & FBX Re-Exporter
=============================================================================
Solves AUDIT.md P0-3:
Bakes all procedural Blender shader graphs (Top-Down gradient, brushstrokes,
AO, FaceMask blush/lips/mole, camo, plaid, procedural eyes) into clean sRGB
PNG albedo textures, exports existing Image Textures (Cyrillic signs, badges,
1C monitor, Eldar's box, INKASSO folder) at native resolution, replaces node
trees with clean Unity-compatible Principled BSDF materials, re-exports all
23 FBX models with embedded textures and exact axes/pivots, and writes:
    UnityProject/Assets/_Project/Art/Textures/material_manifest.json

Run via Blender 4.5.9 LTS:
    blender.exe --background --python bake_all_models_for_unity.py
Optional CLI filter (after --):
    blender.exe --background --python bake_all_models_for_unity.py -- Igor Boat_Kazanka
"""

import os
import sys
import re
import json
import math
import time
import bpy
import numpy as np

# ---------------------------------------------------------------------------
# Project Paths & Model Registry
# ---------------------------------------------------------------------------

PROJECT_ROOT = r"B:\f\freeclodecode\project\ZAO_Posledniy_Ulov"
ART_SOURCE = os.path.join(PROJECT_ROOT, "ArtSource")
UNITY_ASSETS = os.path.join(PROJECT_ROOT, "UnityProject", "Assets")
UNITY_ART = os.path.join(UNITY_ASSETS, "_Project", "Art")
UNITY_TEX_DIR = os.path.join(UNITY_ART, "Textures")
MANIFEST_PATH = os.path.join(UNITY_TEX_DIR, "material_manifest.json")

os.makedirs(UNITY_TEX_DIR, exist_ok=True)

# (model_name, blend_rel_to_ArtSource, fbx_rel_to_UnityArt, is_character, hero_res)
MODEL_SPECS = [
    # 6 Friends (Humanoid Rig, -Z forward, Y up)
    ("Igor",   r"Characters\01_Igor\Igor.blend",     r"Characters\01_Igor\Igor.fbx",     True, 1024),
    ("Nekit",  r"Characters\02_Nekit\Nekit.blend",   r"Characters\02_Nekit\Nekit.fbx",   True, 1024),
    ("Naruto", r"Characters\03_Naruto\Naruto.blend", r"Characters\03_Naruto\Naruto.fbx", True, 1024),
    ("UNTR",   r"Characters\04_UNTR\UNTR.blend",     r"Characters\04_UNTR\UNTR.fbx",     True, 1024),
    ("Eldar",  r"Characters\05_Eldar\Eldar.blend",   r"Characters\05_Eldar\Eldar.fbx",   True, 1024),
    ("Sparta", r"Characters\06_Sparta\Sparta.blend", r"Characters\06_Sparta\Sparta.fbx", True, 1024),

    # Batch 1 — Core (Boat, 4 Fish, Eldar's Rooster Box)
    ("Boat_Kazanka",       r"Environment\Batch1_Core\Boat_Kazanka.blend",       r"Boat\Boat_Kazanka.fbx",       False, 1024),
    ("Fish_CatfishLawyer", r"Environment\Batch1_Core\Fish_CatfishLawyer.blend", r"Fish\Fish_CatfishLawyer.fbx", False, 512),
    ("Fish_EelWire",       r"Environment\Batch1_Core\Fish_EelWire.blend",       r"Fish\Fish_EelWire.fbx",       False, 512),
    ("Fish_Fridge",        r"Environment\Batch1_Core\Fish_Fridge.blend",        r"Fish\Fish_Fridge.fbx",        False, 512),
    ("Fish_SquidTax",      r"Environment\Batch1_Core\Fish_SquidTax.blend",      r"Fish\Fish_SquidTax.fbx",      False, 512),
    ("Prop_RoosterBox",    r"Environment\Batch1_Core\Prop_RoosterBox.blend",    r"Props\Prop_RoosterBox.fbx",   False, 512),

    # Batch 2 — Location, Boss, Props, Threats
    ("Base_PierAndBooth",      r"Environment\Batch2_Location\Base_PierAndBooth.blend",      r"Environment\Base_PierAndBooth.fbx",      False, 1024),
    ("Boss_Gendir01",          r"Environment\Batch2_Location\Boss_Gendir01.blend",          r"Threats\Boss_Gendir01.fbx",              False, 1024),
    ("Prop_DockBridge",        r"Environment\Batch2_Location\Prop_DockBridge.blend",        r"Environment\Prop_DockBridge.fbx",        False, 512),
    ("Prop_FishingRod",        r"Environment\Batch2_Location\Prop_FishingRod.blend",        r"Props\Prop_FishingRod.fbx",              False, 512),
    ("Prop_FloodedGarage",     r"Environment\Batch2_Location\Prop_FloodedGarage.blend",     r"Environment\Prop_FloodedGarage.fbx",     False, 512),
    ("Prop_RustyBarge",        r"Environment\Batch2_Location\Prop_RustyBarge.blend",        r"Environment\Prop_RustyBarge.fbx",        False, 512),
    ("Prop_SwampTreeAndReeds", r"Environment\Batch2_Location\Prop_SwampTreeAndReeds.blend", r"Environment\Prop_SwampTreeAndReeds.fbx", False, 512),
    ("Threat_AbyssTentacle",   r"Environment\Batch2_Location\Threat_AbyssTentacle.blend",   r"Threats\Threat_AbyssTentacle.fbx",       False, 512),
    ("Threat_AccountantLeech", r"Environment\Batch2_Location\Threat_AccountantLeech.blend", r"Threats\Threat_AccountantLeech.fbx",     False, 512),
    ("Threat_FishInspector",   r"Environment\Batch2_Location\Threat_FishInspector.blend",   r"Threats\Threat_FishInspector.fbx",       False, 512),
    ("Threat_ReedWhisperer",   r"Environment\Batch2_Location\Threat_ReedWhisperer.blend",   r"Threats\Threat_ReedWhisperer.fbx",       False, 512),
]

STUDIO_MESH_EXACT = {
    "studio_pedestal",
    "_studiofloor",
    "_floor",
    "studio_floor",
    "studio_backdrop",
    "backdrop",
}


def is_studio_object(obj) -> bool:
    if obj.type in ("CAMERA", "LIGHT"):
        return True
    if obj.type == "MESH":
        lname = obj.name.lower()
        if lname in STUDIO_MESH_EXACT:
            return True
        if lname.startswith("studio_") or lname.startswith("_studio"):
            return True
    return False


# ---------------------------------------------------------------------------
# Color & Naming Helpers
# ---------------------------------------------------------------------------

def linear_to_srgb_ch(c: float) -> float:
    c = max(0.0, min(1.0, float(c)))
    if c <= 0.0031308:
        return c * 12.92
    return 1.055 * (c ** (1.0 / 2.4)) - 0.055


def srgb_rgb_to_hex(rgb) -> str:
    r = int(round(max(0.0, min(1.0, float(rgb[0]))) * 255.0))
    g = int(round(max(0.0, min(1.0, float(rgb[1]))) * 255.0))
    b = int(round(max(0.0, min(1.0, float(rgb[2]))) * 255.0))
    return f"#{r:02X}{g:02X}{b:02X}"


def linear_rgb_to_hex(rgb) -> str:
    return srgb_rgb_to_hex((
        linear_to_srgb_ch(rgb[0]),
        linear_to_srgb_ch(rgb[1]),
        linear_to_srgb_ch(rgb[2]),
    ))


def sanitize_filename(name: str) -> str:
    return re.sub(r"[^A-Za-z0-9_\-]", "_", name)


def make_tex_filename(model_name: str, mat_name: str) -> str:
    safe_model = sanitize_filename(model_name)
    safe_mat = sanitize_filename(mat_name)
    if safe_mat.lower().startswith(safe_model.lower() + "_"):
        return f"{safe_mat}.png"
    return f"{safe_model}_{safe_mat}.png"


def unity_asset_path(abs_path: str) -> str:
    rel = os.path.relpath(abs_path, os.path.dirname(UNITY_ASSETS))
    return rel.replace("\\", "/")


# ---------------------------------------------------------------------------
# Material Inspection & Parameter Extraction
# ---------------------------------------------------------------------------

def find_principled_bsdf(mat):
    if not mat or not mat.use_nodes or not mat.node_tree:
        return None
    for n in mat.node_tree.nodes:
        if n.type == "BSDF_PRINCIPLED":
            return n
    return None


def find_existing_image_node(mat, bsdf):
    """Return ShaderNodeTexImage feeding Base Color (directly or in a simple 3-node graph)."""
    if not mat or not mat.use_nodes or not bsdf:
        return None
    bc_inp = bsdf.inputs.get("Base Color")
    if bc_inp and bc_inp.is_linked:
        src = bc_inp.links[0].from_node
        if src.type == "TEX_IMAGE" and src.image is not None:
            return src
    # Fallback: if there is a single TEX_IMAGE node with an image and few nodes
    img_nodes = [n for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image is not None]
    if len(img_nodes) == 1 and len(mat.node_tree.nodes) <= 5:
        return img_nodes[0]
    return None


def extract_material_params(mat, bsdf, existing_img_node):
    """
    Extract true PBR + Emission parameters before replacing the node tree.
    Crucially distinguishes genuine Emission (lamps, screens, beacons, reflective
    strips with ADD node) from char_common's Fresnel Rim fake (MULTIPLY node).
    """
    roughness = 0.72
    metallic = 0.0
    alpha = 1.0
    emission_strength = 0.0
    emission_linear = (0.0, 0.0, 0.0)
    emission_uses_tex = False
    base_color_linear = (0.8, 0.8, 0.8)

    if bsdf:
        roughness = float(bsdf.inputs["Roughness"].default_value)
        metallic = float(bsdf.inputs["Metallic"].default_value)
        if "Alpha" in bsdf.inputs:
            alpha = float(bsdf.inputs["Alpha"].default_value)
        bc_val = bsdf.inputs["Base Color"].default_value
        base_color_linear = (float(bc_val[0]), float(bc_val[1]), float(bc_val[2]))

        em_str_inp = bsdf.inputs.get("Emission Strength")
        em_col_inp = bsdf.inputs.get("Emission Color")

        if em_str_inp:
            if not em_str_inp.is_linked:
                emission_strength = float(em_str_inp.default_value)
            else:
                src_node = em_str_inp.links[0].from_node
                # In char_common.py, real emission uses ADD(rim_mul, emission_strength),
                # whereas pure Fresnel rim uses MULTIPLY(rim_pow, rim_strength).
                if src_node.type == "MATH" and src_node.operation == "ADD":
                    emission_strength = float(src_node.inputs[1].default_value)
                else:
                    emission_strength = 0.0

        if emission_strength > 0.001 and em_col_inp:
            if em_col_inp.is_linked:
                src_col = em_col_inp.links[0].from_node
                if existing_img_node is not None and src_col == existing_img_node:
                    emission_uses_tex = True
                    emission_linear = (1.0, 1.0, 1.0)
                else:
                    ec = em_col_inp.default_value
                    emission_linear = (float(ec[0]), float(ec[1]), float(ec[2]))
            else:
                ec = em_col_inp.default_value
                emission_linear = (float(ec[0]), float(ec[1]), float(ec[2]))
        else:
            emission_strength = 0.0
            emission_linear = (0.0, 0.0, 0.0)

    return {
        "roughness": round(roughness, 4),
        "metallic": round(metallic, 4),
        "alpha": round(alpha, 4),
        "emission_strength": round(emission_strength, 4),
        "emission_linear": emission_linear,
        "emission_hex": linear_rgb_to_hex(emission_linear) if emission_strength > 0.001 else "#000000",
        "emission_uses_tex": emission_uses_tex,
        "base_color_linear": base_color_linear,
    }


def is_procedural_material(mat, bsdf, existing_img_node) -> bool:
    if existing_img_node is not None:
        return False
    if not bsdf:
        return False
    return bsdf.inputs["Base Color"].is_linked


# ---------------------------------------------------------------------------
# Image Utilities (Save Existing / Post-Process Baked / Mean Color)
# ---------------------------------------------------------------------------

def save_existing_image_png(src_img, out_path: str):
    """Save any Blender Image datablock (packed, external, or generated) to a clean sRGB PNG."""
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    w, h = src_img.size[0], src_img.size[1]
    if w == 0 or h == 0:
        try:
            src_img.reload()
        except Exception:
            pass
        w, h = src_img.size[0], src_img.size[1]
    if w == 0 or h == 0:
        raise RuntimeError(f"Image '{src_img.name}' has 0x0 size!")

    buf = np.empty(w * h * 4, dtype=np.float32)
    src_img.pixels.foreach_get(buf)
    arr = buf.reshape((h, w, 4))

    # Mean sRGB color for manifest
    mean_rgb = arr[:, :, :3].mean(axis=(0, 1))

    tmp = bpy.data.images.new(name="_tmp_png_save", width=w, height=h, alpha=True, float_buffer=False)
    tmp.colorspace_settings.name = "sRGB"
    tmp.pixels.foreach_set(buf)
    tmp.filepath_raw = out_path
    tmp.file_format = "PNG"
    tmp.save()
    bpy.data.images.remove(tmp)
    return srgb_rgb_to_hex(mean_rgb), (w, h)


def finalize_and_save_baked_image(bake_img, out_path: str):
    """
    Fill any untouched transparent gutter pixels with the material's mean baked
    color (preventing dark mipmap bleeding in Unity), save as clean sRGB PNG,
    and return (baseColorHex, coverage_ratio, mean_brightness).
    """
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    w, h = bake_img.size[0], bake_img.size[1]
    buf = np.empty(w * h * 4, dtype=np.float32)
    bake_img.pixels.foreach_get(buf)
    arr = buf.reshape((h, w, 4))

    valid_mask = arr[:, :, 3] > 0.5
    valid_count = int(valid_mask.sum())
    coverage = valid_count / float(w * h)

    if valid_count > 0:
        valid_rgb = arr[valid_mask, :3]
        mean_rgb = np.median(valid_rgb, axis=0)
        mean_luma = float(valid_rgb.mean())
    else:
        mean_rgb = np.array([0.5, 0.5, 0.5], dtype=np.float32)
        mean_luma = 0.0

    # Fill empty UV gutter with mean baked color & opaque alpha
    if valid_count < w * h:
        arr[~valid_mask, 0] = mean_rgb[0]
        arr[~valid_mask, 1] = mean_rgb[1]
        arr[~valid_mask, 2] = mean_rgb[2]
    arr[:, :, 3] = 1.0

    # Write to a fresh opaque sRGB image and save directly (no AgX view transform!)
    out_img = bpy.data.images.new(name="_baked_png_out", width=w, height=h, alpha=False, float_buffer=False)
    out_img.colorspace_settings.name = "sRGB"
    out_img.pixels.foreach_set(arr.ravel())
    out_img.filepath_raw = out_path
    out_img.file_format = "PNG"
    out_img.save()
    bpy.data.images.remove(out_img)

    return srgb_rgb_to_hex(mean_rgb), coverage, mean_luma


# ---------------------------------------------------------------------------
# UV Preparation (Non-Overlapping Per Procedural Material, Preserving Signs/Body/Eyes)
# ---------------------------------------------------------------------------

def should_preserve_uvs(obj, mat_name: str, is_character: bool) -> bool:
    """Keep UVs untouched for MPFB2 human body skin and stylized UV-sphere eyeballs."""
    if not is_character:
        return False
    lname_obj = obj.name.lower()
    lname_mat = mat_name.lower()
    if "_body" in lname_obj or "skin_mat" in lname_mat:
        return True
    if "_eye_" in lname_obj or "eyemat" in lname_mat:
        return True
    return False


def ensure_non_overlapping_uvs_for_material(objs_with_slots, mat_name: str, is_character: bool):
    """
    Pack/Smart-UV-Project ONLY the faces belonging to a procedural material across
    all mesh objects using it so every polygon gets a unique non-overlapping region
    in [0, 1] UV space, without touching Image-Texture sign/badge faces or Body/Eye UVs.
    """
    # Check if we should preserve existing UVs (Body skin / Eyeballs)
    if all(should_preserve_uvs(obj, mat_name, is_character) for obj, _ in objs_with_slots):
        for obj, _ in objs_with_slots:
            if not obj.data.uv_layers:
                obj.data.uv_layers.new(name="UVMap")
        return

    # Ensure every object has a UVMap layer
    for obj, _ in objs_with_slots:
        if not obj.data.uv_layers:
            obj.data.uv_layers.new(name="UVMap")
        obj.data.uv_layers.active_index = 0

    # Multi-object Edit Mode -> select ONLY faces assigned to this material slot
    bpy.ops.object.mode_set(mode="OBJECT") if bpy.context.mode != "OBJECT" else None
    bpy.ops.object.select_all(action="DESELECT")
    for obj, _ in objs_with_slots:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objs_with_slots[0][0]

    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_mode(type="FACE")
    bpy.ops.mesh.select_all(action="DESELECT")
    bpy.ops.object.mode_set(mode="OBJECT")

    total_sel = 0
    for obj, slot_indices in objs_with_slots:
        slot_set = set(slot_indices)
        for p in obj.data.polygons:
            if p.material_index in slot_set:
                p.select = True
                total_sel += 1
            else:
                p.select = False

    if total_sel == 0:
        return

    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.uv.smart_project(
        angle_limit=math.radians(66.0),
        island_margin=0.025,
        area_weight=0.0,
        correct_aspect=True,
        scale_to_bounds=True,
    )
    bpy.ops.object.mode_set(mode="OBJECT")


# ---------------------------------------------------------------------------
# Clean Unity-Compatible Material Builder
# ---------------------------------------------------------------------------

def rebuild_unity_material(mat, tex_abs_path, params):
    """Replace Blender procedural node tree with clean Unity-compatible Principled BSDF."""
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (520, 0)

    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (180, 0)
    bsdf.inputs["Roughness"].default_value = params["roughness"]
    bsdf.inputs["Metallic"].default_value = params["metallic"]
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.35 if params["metallic"] < 0.2 else 0.55
    if "Alpha" in bsdf.inputs and params["alpha"] < 0.99:
        bsdf.inputs["Alpha"].default_value = params["alpha"]

    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    tex_node = None
    if tex_abs_path and os.path.exists(tex_abs_path):
        tex_node = nt.nodes.new("ShaderNodeTexImage")
        tex_node.location = (-220, 0)
        img = bpy.data.images.load(tex_abs_path, check_existing=False)
        img.colorspace_settings.name = "sRGB"
        tex_node.image = img
        nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
    else:
        # Plain solid-color fallback (ensure stylized matte roughness 0.65-0.85 if untouched)
        bc = params["base_color_linear"]
        bsdf.inputs["Base Color"].default_value = (bc[0], bc[1], bc[2], 1.0)
        if params["metallic"] < 0.1 and params["roughness"] < 0.65:
            bsdf.inputs["Roughness"].default_value = 0.72
            params["roughness"] = 0.72

    if params["emission_strength"] > 0.001:
        bsdf.inputs["Emission Strength"].default_value = params["emission_strength"]
        if params["emission_uses_tex"] and tex_node is not None:
            nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Emission Color"])
        else:
            ec = params["emission_linear"]
            bsdf.inputs["Emission Color"].default_value = (ec[0], ec[1], ec[2], 1.0)
    else:
        bsdf.inputs["Emission Strength"].default_value = 0.0
        bsdf.inputs["Emission Color"].default_value = (0.0, 0.0, 0.0, 1.0)


# ---------------------------------------------------------------------------
# Process a Single .blend File
# ---------------------------------------------------------------------------

def configure_cycles_for_fast_diffuse_bake():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_adaptive_sampling = False
    scene.cycles.use_denoising = False
    scene.cycles.max_bounces = 2
    scene.cycles.diffuse_bounces = 1
    scene.cycles.glossy_bounces = 0
    scene.cycles.transmission_bounces = 0
    scene.cycles.transparent_max_bounces = 2

    scene.render.bake.use_pass_direct = False
    scene.render.bake.use_pass_indirect = False
    scene.render.bake.use_pass_color = True
    scene.render.bake.use_selected_to_active = False
    scene.render.bake.use_clear = False
    scene.render.bake.margin = 12
    scene.render.bake.margin_type = "EXTEND"
    scene.render.bake.target = "IMAGE_TEXTURES"


def pick_bake_resolution(model_name: str, mat_name: str, poly_count: int, is_character: bool, hero_res: int) -> int:
    if hero_res <= 512:
        return 512
    lname = mat_name.lower()
    # Keep 1024 for hero large surfaces & patterned garments; 512 for eyes & small trim/hardware
    if "eyemat" in lname or "eye_" in lname or "pupil" in lname:
        return 512
    if poly_count <= 220:
        return 512
    return 1024


def process_model(spec, manifest: dict):
    model_name, blend_rel, fbx_rel, is_character, hero_res = spec
    blend_path = os.path.join(ART_SOURCE, blend_rel)
    fbx_path = os.path.join(UNITY_ART, fbx_rel)
    unity_fbx_key = unity_asset_path(fbx_path)

    t0 = time.time()
    print(f"\n{'='*72}", flush=True)
    print(f"[BAKE] {model_name} <- {blend_rel}", flush=True)
    print(f"{'='*72}", flush=True)

    bpy.ops.wm.open_mainfile(filepath=blend_path)
    configure_cycles_for_fast_diffuse_bake()

    # 1. Remove studio objects (pedestals, floors, lights, cameras) so they never pollute AO or FBX
    studio_objs = [o for o in list(bpy.data.objects) if is_studio_object(o)]
    for so in studio_objs:
        bpy.data.objects.remove(so, do_unlink=True)

    # Collect visible model meshes and armatures
    mesh_objs = [
        o for o in bpy.data.objects
        if o.type == "MESH" and not o.hide_viewport and len(o.data.polygons) > 0
    ]
    arm_objs = [o for o in bpy.data.objects if o.type == "ARMATURE" and not o.hide_viewport]

    if not mesh_objs:
        raise RuntimeError(f"No mesh objects found in {blend_path}!")

    # Map every active material -> list of (obj, [slot_indices]) and total polygon count
    mat_usage = {}
    mat_polys = {}
    for obj in mesh_objs:
        slot_to_mat = {}
        for idx, slot in enumerate(obj.material_slots):
            if slot.material is None:
                continue
            m = slot.material
            slot_to_mat.setdefault(m, []).append(idx)
        for m, slots in slot_to_mat.items():
            mat_usage.setdefault(m, []).append((obj, slots))
            slot_set = set(slots)
            cnt = sum(1 for p in obj.data.polygons if p.material_index in slot_set)
            mat_polys[m] = mat_polys.get(m, 0) + cnt

    # 2. Classify materials & extract original parameters
    mat_info = {}
    bake_targets = {}       # mat -> (bake_img, bake_node, tex_abs_path)
    dummy_nodes = []        # (mat, dummy_node) to clean up
    saved_bsdf_states = []  # temporarily zeroed Metallic/SSS/Transmission/Coat/Alpha for pure Diffuse bake

    dummy_img = bpy.data.images.new("_bake_dummy_8x8", width=8, height=8, alpha=True)

    for mat, usage_list in mat_usage.items():
        bsdf = find_principled_bsdf(mat)
        existing_img_node = find_existing_image_node(mat, bsdf)
        params = extract_material_params(mat, bsdf, existing_img_node)
        procedural = is_procedural_material(mat, bsdf, existing_img_node)

        tex_fname = make_tex_filename(model_name, mat.name)
        tex_abs_path = os.path.join(UNITY_TEX_DIR, tex_fname)

        mat_info[mat] = {
            "params": params,
            "existing_img_node": existing_img_node,
            "procedural": procedural,
            "tex_abs_path": tex_abs_path,
            "tex_saved": False,
        }

        if existing_img_node is not None:
            # Save native-resolution Image Texture directly (signs, badges, 1C monitor, Eldar's box, etc.)
            mean_hex, (iw, ih) = save_existing_image_png(existing_img_node.image, tex_abs_path)
            mat_info[mat]["base_color_hex"] = mean_hex
            mat_info[mat]["tex_saved"] = True
            print(f"  [IMG ] {mat.name:28s} -> {tex_fname} ({iw}x{ih}, avg={mean_hex})")

            # Put an unlinked dummy TEX_IMAGE as active node so Cycles NEVER overwrites the sign image!
            nt = mat.node_tree
            dn = nt.nodes.new("ShaderNodeTexImage")
            dn.image = dummy_img
            for n in nt.nodes:
                n.select = False
            dn.select = True
            nt.nodes.active = dn
            dummy_nodes.append((mat, dn))

        elif procedural:
            # Ensure clean non-overlapping UVs for this procedural material
            ensure_non_overlapping_uvs_for_material(usage_list, mat.name, is_character)

            res = pick_bake_resolution(model_name, mat.name, mat_polys.get(mat, 0), is_character, hero_res)
            bake_img = bpy.data.images.new(
                name=f"_bake_{mat.name}", width=res, height=res, alpha=True, float_buffer=False
            )
            bake_img.colorspace_settings.name = "sRGB"
            # Initialize transparent (0,0,0,0) so we can detect baked texels and fill gutters cleanly
            zeros = np.zeros(res * res * 4, dtype=np.float32)
            bake_img.pixels.foreach_set(zeros)

            nt = mat.node_tree
            bn = nt.nodes.new("ShaderNodeTexImage")
            bn.name = "_BakeTarget"
            bn.image = bake_img
            bn.location = (-600, -500)
            for n in nt.nodes:
                n.select = False
            bn.select = True
            nt.nodes.active = bn

            bake_targets[mat] = (bake_img, bn, tex_abs_path, res)

            # Speed up Ambient Occlusion shader nodes during CPU bake (4 Cycles samples x 2 AO = 8 rays/px)
            for node in nt.nodes:
                if node.type == "AMBIENT_OCCLUSION":
                    node.samples = 2

            # Temporarily zero out Metallic / SSS / Transmission / Coat / Alpha so Cycles DIFFUSE Color
            # outputs 100% pure unattenuated Base Color (prevents black metallic bakes!)
            if bsdf:
                saved = {}
                for sock_name, zero_val in (
                    ("Metallic", 0.0),
                    ("Subsurface Weight", 0.0),
                    ("Transmission Weight", 0.0),
                    ("Coat Weight", 0.0),
                    ("Alpha", 1.0),
                ):
                    if sock_name in bsdf.inputs and not bsdf.inputs[sock_name].is_linked:
                        saved[sock_name] = bsdf.inputs[sock_name].default_value
                        bsdf.inputs[sock_name].default_value = zero_val
                saved_bsdf_states.append((bsdf, saved))
        else:
            # Simple solid color material (no Base Color links)
            mat_info[mat]["base_color_hex"] = linear_rgb_to_hex(params["base_color_linear"])
            mat_info[mat]["tex_abs_path"] = None
            mat_info[mat]["tex_saved"] = False
            if mat.use_nodes and mat.node_tree:
                nt = mat.node_tree
                dn = nt.nodes.new("ShaderNodeTexImage")
                dn.image = dummy_img
                nt.nodes.active = dn
                dummy_nodes.append((mat, dn))
            print(f"  [FLAT] {mat.name:28s} -> color={mat_info[mat]['base_color_hex']}")

    # 3. Bake all procedural materials in ONE fast Cycles pass!
    if bake_targets:
        # Determine objects to bake:
        # For character eyeball pairs sharing EyeMat with identical local Generated coords,
        # bake ONLY the first eyeball so Eye_R doesn't double-write Eye_L's UV island.
        objs_to_bake = []
        seen_eye_mats = set()
        for obj in mesh_objs:
            obj_mats = [s.material for s in obj.material_slots if s.material]
            has_baked_mat = any(m in bake_targets for m in obj_mats)
            if not has_baked_mat:
                continue
            if is_character and "_eye_" in obj.name.lower():
                eye_key = tuple(m.name for m in obj_mats)
                if eye_key in seen_eye_mats:
                    continue
                seen_eye_mats.add(eye_key)
            objs_to_bake.append(obj)

        bpy.ops.object.select_all(action="DESELECT")
        for obj in objs_to_bake:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = objs_to_bake[0]

        bpy.ops.object.bake(type="DIFFUSE")

        # Save all baked PNGs and compute true baseColorHex + verify non-empty
        for mat, (bake_img, bn, tex_abs_path, res) in bake_targets.items():
            mean_hex, cov, luma = finalize_and_save_baked_image(bake_img, tex_abs_path)
            mat_info[mat]["base_color_hex"] = mean_hex
            mat_info[mat]["tex_saved"] = True
            em_tag = f" EM={mat_info[mat]['params']['emission_hex']}*{mat_info[mat]['params']['emission_strength']:.1f}" if mat_info[mat]['params']['emission_strength'] > 0 else ""
            print(f"  [BAKE] {mat.name:28s} -> {os.path.basename(tex_abs_path)} ({res}px, cov={cov*100:4.1f}%, avg={mean_hex}{em_tag})")
            bpy.data.images.remove(bake_img)

    # Clean up dummy image
    bpy.data.images.remove(dummy_img)

    # 4. Replace every material's node tree with clean Unity-compatible Principled BSDF
    model_manifest = {}
    for mat, info in mat_info.items():
        params = info["params"]
        tex_abs = info["tex_abs_path"] if info["tex_saved"] else None
        rebuild_unity_material(mat, tex_abs, params)

        model_manifest[mat.name] = {
            "textureFile": unity_asset_path(tex_abs) if tex_abs else "",
            "baseColorHex": info["base_color_hex"],
            "roughness": params["roughness"],
            "metallic": params["metallic"],
            "emissionHex": params["emission_hex"],
            "emissionStrength": params["emission_strength"],
            "emissionUsesTexture": params["emission_uses_tex"],
        }

    manifest[unity_fbx_key] = model_manifest

    # 5. Re-export clean FBX into UnityProject\Assets\_Project\Art\...
    os.makedirs(os.path.dirname(fbx_path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in mesh_objs:
        obj.select_set(True)
    for arm in arm_objs:
        arm.select_set(True)
    bpy.context.view_layer.objects.active = arm_objs[0] if arm_objs else mesh_objs[0]

    if is_character and arm_objs:
        bpy.ops.export_scene.fbx(
            filepath=fbx_path,
            use_selection=True,
            object_types={"ARMATURE", "MESH"},
            apply_scale_options="FBX_SCALE_ALL",
            global_scale=1.0,
            axis_forward="-Z",
            axis_up="Y",
            use_mesh_modifiers=True,
            mesh_smooth_type="FACE",
            add_leaf_bones=False,
            bake_anim=False,
            path_mode="COPY",
            embed_textures=True,
        )
    else:
        bpy.ops.export_scene.fbx(
            filepath=fbx_path,
            use_selection=True,
            global_scale=1.0,
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_ALL",
            axis_forward="Y",
            axis_up="Z",
            bake_space_transform=True,
            object_types={"MESH"},
            mesh_smooth_type="FACE",
            path_mode="COPY",
            embed_textures=True,
        )

    dt = time.time() - t0
    print(f"  [DONE] Exported {unity_fbx_key} ({len(model_manifest)} mats) in {dt:.1f}s", flush=True)


# ---------------------------------------------------------------------------
# Entry Point
# ---------------------------------------------------------------------------

def main():
    # Parse optional filter arguments after '--'
    filters = []
    if "--" in sys.argv:
        filters = [a.lower() for a in sys.argv[sys.argv.index("--") + 1:] if a.strip()]

    # Load existing manifest if running partial filter, otherwise start fresh
    manifest = {}
    if filters and os.path.exists(MANIFEST_PATH):
        try:
            with open(MANIFEST_PATH, "r", encoding="utf-8") as f:
                manifest = json.load(f)
        except Exception:
            manifest = {}

    specs = MODEL_SPECS
    if filters:
        specs = [s for s in MODEL_SPECS if any(flt in s[0].lower() for flt in filters)]

    total_t0 = time.time()
    print(f"[ZAO Baker] Processing {len(specs)} / {len(MODEL_SPECS)} models...")

    for spec in specs:
        process_model(spec, manifest)

    # Save JSON manifest
    with open(MANIFEST_PATH, "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2, ensure_ascii=False)

    total_dt = time.time() - total_t0
    print(f"\n{'='*72}")
    print(f"[ZAO Baker] ALL DONE! {len(specs)} models processed in {total_dt:.1f}s.")
    print(f"[ZAO Baker] Manifest written to: {MANIFEST_PATH}")
    print(f"{'='*72}")


if __name__ == "__main__":
    main()
