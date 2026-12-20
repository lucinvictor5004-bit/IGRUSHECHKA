import bpy
import bmesh
import math
import os
from mathutils import Vector, Matrix

OUT_DIR = r"B:\f\freeclodecode\project\ZAO_Posledniy_Ulov\ArtSource\Environment\Batch2_Location"
TEX_DIR = os.path.join(OUT_DIR, "Textures")
RENDER_DIR = os.path.join(OUT_DIR, "Renders")
os.makedirs(RENDER_DIR, exist_ok=True)


def hex_to_rgba(hex_str, alpha=1.0):
    hex_str = hex_str.lstrip('#')
    r = int(hex_str[0:2], 16) / 255.0
    g = int(hex_str[2:4], 16) / 255.0
    b = int(hex_str[4:6], 16) / 255.0
    def s2l(c):
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
    return (s2l(r), s2l(g), s2l(b), alpha)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_mat(
    name, base_hex, dark_hex=None, roughness=0.55, metallic=0.0,
    emission_hex=None, emission_strength=0.0, z_min=-0.5, z_max=1.5,
    noise_scale=5.0, noise_mix=0.16, ao_strength=0.22, alpha=1.0
):
    if name in bpy.data.materials:
        return bpy.data.materials[name]
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    if alpha < 1.0:
        bsdf.inputs["Alpha"].default_value = alpha
    if emission_hex and emission_strength > 0.0:
        bsdf.inputs["Emission Color"].default_value = hex_to_rgba(emission_hex)
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    base_col = hex_to_rgba(base_hex)
    dark_col = hex_to_rgba(dark_hex) if dark_hex else (base_col[0]*0.55, base_col[1]*0.58, min(1.0, base_col[2]*0.68), 1.0)

    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(tc.outputs["Object"], sep.inputs["Vector"])

    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = z_min
    mr.inputs["From Max"].default_value = z_max
    nt.links.new(sep.outputs["Z"], mr.inputs["Value"])

    mix_g = nt.nodes.new("ShaderNodeMix")
    mix_g.data_type = 'RGBA'
    mix_g.inputs["A"].default_value = dark_col
    mix_g.inputs["B"].default_value = base_col
    nt.links.new(mr.outputs["Result"], mix_g.inputs["Factor"])

    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = noise_scale
    noise.inputs["Detail"].default_value = 2.0
    nt.links.new(tc.outputs["Object"], noise.inputs["Vector"])

    mix_b = nt.nodes.new("ShaderNodeMix")
    mix_b.data_type = 'RGBA'
    mix_b.blend_type = 'OVERLAY'
    mix_b.inputs["Factor"].default_value = noise_mix
    nt.links.new(mix_g.outputs["Result"], mix_b.inputs["A"])
    nt.links.new(noise.outputs["Fac"], mix_b.inputs["B"])

    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.samples = 6
    ao.inputs["Distance"].default_value = 0.45
    nt.links.new(mix_b.outputs["Result"], ao.inputs["Color"])

    mix_ao = nt.nodes.new("ShaderNodeMix")
    mix_ao.data_type = 'RGBA'
    mix_ao.blend_type = 'MULTIPLY'
    mix_ao.inputs["Factor"].default_value = ao_strength
    nt.links.new(mix_b.outputs["Result"], mix_ao.inputs["A"])
    nt.links.new(ao.outputs["AO"], mix_ao.inputs["B"])

    nt.links.new(mix_ao.outputs["Result"], bsdf.inputs["Base Color"])
    return mat


def make_img_mat(name, image_file, roughness=0.55, emission_strength=0.0):
    if name in bpy.data.materials:
        return bpy.data.materials[name]
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = roughness
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    tex = nt.nodes.new("ShaderNodeTexImage")
    img_path = os.path.join(TEX_DIR, image_file)
    tex.image = bpy.data.images.load(img_path, check_existing=True)
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    if emission_strength > 0.0:
        nt.links.new(tex.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def set_smooth(obj):
    if obj.type != 'MESH':
        return
    obj.data.polygons.foreach_set("use_smooth", [True] * len(obj.data.polygons))
    obj.data.update()


def add_bevel(obj, width=0.015, segments=1):
    mod = obj.modifiers.new("Bevel", 'BEVEL')
    mod.width = width
    mod.segments = segments
    mod.limit_method = 'ANGLE'
    mod.angle_limit = math.radians(30.0)
    mod.use_clamp_overlap = True
    return mod


def make_sign_quad(name, width, height, loc, rot_euler, mat):
    """Create a cleanly UV-mapped quad facing +Y in local space."""
    bm = bmesh.new()
    uv_l = bm.loops.layers.uv.new("UVMap")
    v0 = bm.verts.new(( width * 0.5, 0.0, -height * 0.5))
    v1 = bm.verts.new((-width * 0.5, 0.0, -height * 0.5))
    v2 = bm.verts.new((-width * 0.5, 0.0,  height * 0.5))
    v3 = bm.verts.new(( width * 0.5, 0.0,  height * 0.5))
    f = bm.faces.new((v0, v1, v2, v3))
    for loop, uv in zip(f.loops, [(0, 0), (1, 0), (1, 1), (0, 1)]):
        loop[uv_l].uv = uv
    m = bpy.data.meshes.new(name + "_Mesh")
    bm.to_mesh(m)
    bm.free()
    obj = bpy.data.objects.new(name, m)
    bpy.context.collection.objects.link(obj)
    obj.location = loc
    obj.rotation_euler = rot_euler
    obj.data.materials.append(mat)
    return obj


def make_curve_tube(name, pts, rad_start, rad_end, mat, res_u=3, bevel_res=1):
    curve = bpy.data.curves.new(name, 'CURVE')
    curve.dimensions = '3D'
    curve.bevel_depth = rad_start
    curve.bevel_resolution = bevel_res
    sp = curve.splines.new('NURBS')
    sp.points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        t = i / max(1, len(pts) - 1)
        sp.points[i].co = (p[0], p[1], p[2], 1.0)
        sp.points[i].radius = 1.0 * (1.0 - t) + (rad_end / rad_start) * t
    sp.use_endpoint_u = True
    sp.resolution_u = res_u
    obj = bpy.data.objects.new(name, curve)
    bpy.context.collection.objects.link(obj)
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.convert(target='MESH')
    obj.data.materials.append(mat)
    set_smooth(obj)
    return obj


def finalize_and_export(asset_name, objs, tri_budget, uv_skip=None):
    uv_skip = set(uv_skip or [])
    mesh_objs = [o for o in objs if o.type == 'MESH']
    for o in mesh_objs:
        bpy.ops.object.select_all(action='DESELECT')
        o.select_set(True)
        bpy.context.view_layer.objects.active = o
        for mod in list(o.modifiers):
            try:
                bpy.ops.object.modifier_apply(modifier=mod.name)
            except Exception:
                pass
        if o.name not in uv_skip and not o.data.uv_layers:
            o.data.uv_layers.new(name="UVMap")
            bpy.ops.object.mode_set(mode='EDIT')
            bpy.ops.mesh.select_all(action='SELECT')
            bpy.ops.uv.smart_project(angle_limit=math.radians(66.0), island_margin=0.02)
            bpy.ops.object.mode_set(mode='OBJECT')
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    bpy.ops.object.select_all(action='DESELECT')
    for o in mesh_objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = mesh_objs[0]
    if len(mesh_objs) > 1:
        bpy.ops.object.join()
    main_obj = bpy.context.view_layer.objects.active
    main_obj.name = asset_name
    main_obj.data.name = asset_name + "_Mesh"

    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode='OBJECT')

    # Count tris
    depsgraph = bpy.context.evaluated_depsgraph_get()
    ev = main_obj.evaluated_get(depsgraph)
    em = ev.to_mesh()
    em.calc_loop_triangles()
    tris = len(em.loop_triangles)
    ev.to_mesh_clear()

    print(f"[{asset_name}] Triangle count: {tris} / budget {tri_budget}")
    if tris > tri_budget:
        print(f"[WARNING] {asset_name} exceeds budget ({tris} > {tri_budget})!")

    try:
        bpy.ops.file.pack_all()
    except Exception:
        pass

    blend_path = os.path.join(OUT_DIR, f"{asset_name}.blend")
    fbx_path = os.path.join(OUT_DIR, f"{asset_name}.fbx")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)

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
    print(f"RESULT_TRIS:{asset_name}:{tris}")
    return main_obj, tris


def render_preview(obj, png_name, cam_dir=(1.45, 1.30, 0.78), zoom=1.16, res=(480, 320)):
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.device = 'CPU'
    scene.cycles.samples = 22
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 4
    scene.render.resolution_x = res[0]
    scene.render.resolution_y = res[1]
    scene.render.resolution_percentage = 100
    scene.view_settings.view_transform = 'AgX'
    try:
        scene.view_settings.look = 'AgX - Medium High Contrast'
    except Exception:
        pass

    world = bpy.data.worlds.new("StudioWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs["Color"].default_value = hex_to_rgba("#304356")
    bg.inputs["Strength"].default_value = 0.85

    bbox = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    min_v = Vector((min(v.x for v in bbox), min(v.y for v in bbox), min(v.z for v in bbox)))
    max_v = Vector((max(v.x for v in bbox), max(v.y for v in bbox), max(v.z for v in bbox)))
    center = (min_v + max_v) * 0.5
    radius = max((max_v - min_v).length * 0.5, 0.25)

    bpy.ops.mesh.primitive_plane_add(size=radius * 55.0, location=(center.x, center.y, min_v.z - 0.005))
    floor = bpy.context.active_object
    floor.data.materials.append(make_mat("_Floor", "#3C5164", "#283746", roughness=0.88, ao_strength=0.10))

    def add_light(name, loc, energy, color_hex, size_val):
        ld = bpy.data.lights.new(name=name, type='AREA')
        ld.energy = energy
        ld.color = hex_to_rgba(color_hex)[:3]
        ld.size = size_val
        lo = bpy.data.objects.new(name, ld)
        scene.collection.objects.link(lo)
        lo.location = loc
        lo.rotation_euler = (center - loc).to_track_quat('-Z', 'Y').to_euler()

    d = Vector(cam_dir).normalized()
    cam_pos = center + d * (radius * 2.38 * zoom)

    add_light("_Key", center + Vector((d.x*0.9 - d.y*0.8, d.y*0.9 + d.x*0.8, 1.35)).normalized() * (radius * 4.0), 235.0 * (radius**2), "#FFF1D0", radius * 2.4)
    add_light("_Fill", center + Vector((-d.x*0.5 + d.y*1.1, -d.y*0.5 - d.x*1.1, 0.6)).normalized() * (radius * 4.2), 95.0 * (radius**2), "#8BB8DC", radius * 3.2)
    add_light("_Rim", center + Vector((-d.x*1.1, -d.y*1.1, 1.0)).normalized() * (radius * 3.8), 160.0 * (radius**2), "#C8ECF8", radius * 1.8)

    cd = bpy.data.cameras.new("_Cam")
    cd.lens = 50.0
    co = bpy.data.objects.new("_Cam", cd)
    scene.collection.objects.link(co)
    co.location = cam_pos
    co.rotation_euler = (center - cam_pos).to_track_quat('-Z', 'Y').to_euler()
    scene.camera = co

    out_png = os.path.join(RENDER_DIR, png_name)
    scene.render.filepath = out_png
    bpy.ops.render.render(write_still=True)
    print(f"[Render] Saved {out_png}")
