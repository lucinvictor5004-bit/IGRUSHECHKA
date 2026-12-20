import bpy
import bmesh
import math
import os
from mathutils import Vector, Matrix, Euler

OUT_DIR = r"B:\f\freeclodecode\project\ZAO_Posledniy_Ulov\ArtSource\Environment\Batch1_Core"
TEX_DIR = os.path.join(OUT_DIR, "Textures")
RENDER_DIR = os.path.join(OUT_DIR, "Renders")
os.makedirs(RENDER_DIR, exist_ok=True)


def hex_to_rgba(hex_str, alpha=1.0):
    hex_str = hex_str.lstrip('#')
    r = int(hex_str[0:2], 16) / 255.0
    g = int(hex_str[2:4], 16) / 255.0
    b = int(hex_str[4:6], 16) / 255.0
    # sRGB to Linear
    def s2l(c):
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
    return (s2l(r), s2l(g), s2l(b), alpha)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_handpainted_mat(
    name,
    base_hex,
    dark_hex=None,
    roughness=0.55,
    metallic=0.0,
    emission_hex=None,
    emission_strength=0.0,
    z_min=-0.5,
    z_max=0.5,
    noise_scale=6.0,
    noise_mix=0.18,
    ao_strength=0.25,
):
    """Stylized hand-painted Toon-PBR material: Top-Down gradient + broad brushstroke variation + soft AO."""
    if name in bpy.data.materials:
        return bpy.data.materials[name]

    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (600, 0)

    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (300, 0)
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.42

    if emission_hex and emission_strength > 0.0:
        bsdf.inputs["Emission Color"].default_value = hex_to_rgba(emission_hex)
        bsdf.inputs["Emission Strength"].default_value = emission_strength

    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    base_col = hex_to_rgba(base_hex)
    if dark_hex:
        dark_col = hex_to_rgba(dark_hex)
    else:
        # Cool-shifted darker tone (Sea of Thieves / STYLEGUIDE rule)
        dark_col = (base_col[0] * 0.55, base_col[1] * 0.58, min(1.0, base_col[2] * 0.68), 1.0)

    tex_coord = nt.nodes.new("ShaderNodeTexCoord")
    tex_coord.location = (-700, 0)

    sep_xyz = nt.nodes.new("ShaderNodeSeparateXYZ")
    sep_xyz.location = (-500, 150)
    nt.links.new(tex_coord.outputs["Object"], sep_xyz.inputs["Vector"])

    map_z = nt.nodes.new("ShaderNodeMapRange")
    map_z.location = (-320, 150)
    map_z.inputs["From Min"].default_value = z_min
    map_z.inputs["From Max"].default_value = z_max
    map_z.inputs["To Min"].default_value = 0.0
    map_z.inputs["To Max"].default_value = 1.0
    nt.links.new(sep_xyz.outputs["Z"], map_z.inputs["Value"])

    mix_grad = nt.nodes.new("ShaderNodeMix")
    mix_grad.data_type = 'RGBA'
    mix_grad.location = (-120, 150)
    mix_grad.inputs["A"].default_value = dark_col
    mix_grad.inputs["B"].default_value = base_col
    nt.links.new(map_z.outputs["Result"], mix_grad.inputs["Factor"])

    # Broad painterly brushstrokes (low frequency, no high-freq photo noise)
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.location = (-500, -120)
    noise.inputs["Scale"].default_value = noise_scale
    noise.inputs["Detail"].default_value = 2.0
    noise.inputs["Roughness"].default_value = 0.45
    nt.links.new(tex_coord.outputs["Object"], noise.inputs["Vector"])

    mix_brush = nt.nodes.new("ShaderNodeMix")
    mix_brush.data_type = 'RGBA'
    mix_brush.blend_type = 'OVERLAY'
    mix_brush.location = (60, 80)
    mix_brush.inputs["Factor"].default_value = noise_mix
    nt.links.new(mix_grad.outputs["Result"], mix_brush.inputs["A"])
    nt.links.new(noise.outputs["Fac"], mix_brush.inputs["B"])

    # Soft baked-style Ambient Occlusion node
    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.location = (-120, -200)
    ao.samples = 8
    ao.inputs["Distance"].default_value = 0.35
    nt.links.new(mix_brush.outputs["Result"], ao.inputs["Color"])

    mix_ao = nt.nodes.new("ShaderNodeMix")
    mix_ao.data_type = 'RGBA'
    mix_ao.blend_type = 'MULTIPLY'
    mix_ao.location = (150, 0)
    mix_ao.inputs["Factor"].default_value = ao_strength
    nt.links.new(mix_brush.outputs["Result"], mix_ao.inputs["A"])
    nt.links.new(ao.outputs["AO"], mix_ao.inputs["B"])

    nt.links.new(mix_ao.outputs["Result"], bsdf.inputs["Base Color"])
    return mat


def make_image_mat(name, image_path, roughness=0.65, metallic=0.0):
    if name in bpy.data.materials:
        return bpy.data.materials[name]
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (400, 0)
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (120, 0)
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.location = (-220, 0)
    img = bpy.data.images.load(image_path, check_existing=True)
    tex.image = img
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    return mat


def set_smooth(obj, angle_deg=35.0):
    if obj.type != 'MESH':
        return
    mesh = obj.data
    mesh.polygons.foreach_set("use_smooth", [True] * len(mesh.polygons))
    mesh.update()


def add_bevel(obj, width=0.015, segments=2):
    mod = obj.modifiers.new(name="Bevel", type='BEVEL')
    mod.width = width
    mod.segments = segments
    mod.limit_method = 'ANGLE'
    mod.angle_limit = math.radians(30.0)
    mod.use_clamp_overlap = True
    return mod


def apply_all_modifiers(obj):
    if obj.type != 'MESH':
        return
    bpy.context.view_layer.objects.active = obj
    for mod in list(obj.modifiers):
        try:
            bpy.ops.object.modifier_apply(modifier=mod.name)
        except Exception as e:
            print(f"[WARN] Could not apply modifier {mod.name} on {obj.name}: {e}")


def auto_uv(obj):
    if obj.type != 'MESH':
        return
    if not obj.data.uv_layers:
        obj.data.uv_layers.new(name="UVMap")
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.02)
    bpy.ops.object.mode_set(mode='OBJECT')


def count_tris(objs):
    depsgraph = bpy.context.evaluated_depsgraph_get()
    total = 0
    for obj in objs:
        if obj.type != 'MESH':
            continue
        eval_obj = obj.evaluated_get(depsgraph)
        mesh = eval_obj.to_mesh()
        mesh.calc_loop_triangles()
        total += len(mesh.loop_triangles)
        eval_obj.to_mesh_clear()
    return total


def finalize_and_export(asset_name, objs, tri_budget, auto_uv_skip=None):
    """Apply modifiers, join or parent cleanly, pack textures, save .blend and export Unity FBX."""
    auto_uv_skip = set(auto_uv_skip or [])
    mesh_objs = [o for o in objs if o.type == 'MESH']

    for o in mesh_objs:
        bpy.ops.object.select_all(action='DESELECT')
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
        apply_all_modifiers(o)
        if o.name not in auto_uv_skip and not o.data.uv_layers:
            auto_uv(o)
        # Apply rot/scale while keeping pivot at world origin
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # Join all parts into one clean mesh with multi-material slots (best for Unity single-asset FBX)
    bpy.ops.object.select_all(action='DESELECT')
    for o in mesh_objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = mesh_objs[0]
    if len(mesh_objs) > 1:
        bpy.ops.object.join()
    main_obj = bpy.context.view_layer.objects.active
    main_obj.name = asset_name
    main_obj.data.name = asset_name + "_Mesh"

    # Recalc normals outside
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode='OBJECT')

    tris = count_tris([main_obj])
    print(f"[{asset_name}] Triangle count: {tris} / budget {tri_budget}")
    if tris > tri_budget:
        print(f"[WARNING] {asset_name} exceeds budget ({tris} > {tri_budget})!")

    # Pack all external images into .blend
    try:
        bpy.ops.file.pack_all()
    except Exception:
        pass

    blend_path = os.path.join(OUT_DIR, f"{asset_name}.blend")
    fbx_path = os.path.join(OUT_DIR, f"{asset_name}.fbx")

    bpy.ops.wm.save_as_mainfile(filepath=blend_path)

    # Export FBX for Unity (1 unit = 1m, Y-up, +Z forward from Blender +Y forward)
    bpy.ops.object.select_all(action='DESELECT')
    main_obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=fbx_path,
        use_selection=True,
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_ALL',
        axis_forward='Y',
        axis_up='Z',
        bake_space_transform=True,
        object_types={'MESH'},
        mesh_smooth_type='FACE',
        path_mode='COPY',
        embed_textures=True,
    )
    print(f"[{asset_name}] Saved {blend_path} and {fbx_path}")
    return main_obj, tris


def render_studio_preview(obj, out_png, cam_dir=(1.45, 1.35, 0.85), zoom=1.18, res=(640, 480)):
    """Render a clean stylized 3/4 studio preview using Cycles CPU + OIDN (fast, crisp, reliable)."""
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.device = 'CPU'
    scene.cycles.samples = 28
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 4
    scene.render.resolution_x = res[0]
    scene.render.resolution_y = res[1]
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = False
    scene.view_settings.view_transform = 'AgX'
    try:
        scene.view_settings.look = 'AgX - Medium High Contrast'
    except Exception:
        pass

    # Stylized studio backdrop world (Dredge/Fortnite cool slate blue)
    world = bpy.data.worlds.new("StudioWorld")
    scene.world = world
    world.use_nodes = True
    wnt = world.node_tree
    bg = wnt.nodes.get("Background")
    bg.inputs["Color"].default_value = hex_to_rgba("#34495E")
    bg.inputs["Strength"].default_value = 0.90

    # Compute bounding box
    bbox = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    min_v = Vector((min(v.x for v in bbox), min(v.y for v in bbox), min(v.z for v in bbox)))
    max_v = Vector((max(v.x for v in bbox), max(v.y for v in bbox), max(v.z for v in bbox)))
    center = (min_v + max_v) * 0.5
    size = max_v - min_v
    radius = max(size.length * 0.5, 0.25)

    # Seamless huge studio floor (no visible dark horizon cutoff!)
    bpy.ops.mesh.primitive_plane_add(size=radius * 50.0, location=(center.x, center.y, min_v.z - 0.005))
    floor = bpy.context.active_object
    floor.name = "_StudioFloor"
    fmat = make_handpainted_mat("_StudioFloorMat", "#3E5366", "#2B3B4A", roughness=0.88, ao_strength=0.10)
    floor.data.materials.append(fmat)

    # 3-Point Stylized Lighting (Warm Key, Cool Fill, Crisp Rim per STYLEGUIDE)
    def add_light(name, ltype, loc, rot_target, energy, color_hex, size_val=1.0):
        ldata = bpy.data.lights.new(name=name, type=ltype)
        ldata.energy = energy
        ldata.color = hex_to_rgba(color_hex)[:3]
        if ltype == 'AREA':
            ldata.size = size_val
        lobj = bpy.data.objects.new(name, ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        direction = rot_target - loc
        lobj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
        return lobj

    d = Vector(cam_dir).normalized()
    dist = radius * 2.40 * zoom
    cam_pos = center + d * dist

    # Key light (warm day #FFF1D0)
    key_pos = center + Vector((d.x * 0.9 - d.y * 0.8, d.y * 0.9 + d.x * 0.8, 1.35)).normalized() * (radius * 4.0)
    add_light("_KeyLight", 'AREA', key_pos, center, energy=240.0 * (radius ** 2), color_hex="#FFF1D0", size_val=radius * 2.4)

    # Fill light (cool sky #6B92B0)
    fill_pos = center + Vector((-d.x * 0.5 + d.y * 1.1, -d.y * 0.5 - d.x * 1.1, 0.6)).normalized() * (radius * 4.2)
    add_light("_FillLight", 'AREA', fill_pos, center, energy=95.0 * (radius ** 2), color_hex="#8BB8DC", size_val=radius * 3.2)

    # Rim light (crisp cool-cyan/amber backlight to pop silhouette)
    rim_pos = center + Vector((-d.x * 1.1, -d.y * 1.1, 1.0)).normalized() * (radius * 3.8)
    add_light("_RimLight", 'AREA', rim_pos, center, energy=165.0 * (radius ** 2), color_hex="#C8ECF8", size_val=radius * 1.8)

    # Camera
    cam_data = bpy.data.cameras.new("_StudioCam")
    cam_data.lens = 50.0
    cam_obj = bpy.data.objects.new("_StudioCam", cam_data)
    scene.collection.objects.link(cam_obj)
    cam_obj.location = cam_pos
    cam_obj.rotation_euler = (center - cam_pos).to_track_quat('-Z', 'Y').to_euler()
    scene.camera = cam_obj

    scene.render.filepath = out_png
    bpy.ops.render.render(write_still=True)
    print(f"[Render] Saved {out_png}")
