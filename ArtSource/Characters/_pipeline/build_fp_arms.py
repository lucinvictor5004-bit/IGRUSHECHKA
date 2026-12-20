"""
ZAO POSLEDNIY ULOV — Stylized First-Person Arms Generator (FP_Arms.fbx)
======================================================================
Style: Sea of Thieves x Fortnite (chunky expressive hands, beveled ZAO orange
work cuffs with yellow safety stripe & Velcro tab, matte hand-painted Toon-PBR).

Skeleton (6 bones):
    Root -> Arm_L -> Hand_L
    Root -> Arm_R -> Hand_R -> WeaponSocket_R

Pivot: (0, 0, 0) at Eye/Shoulder camera origin for FirstPersonArmsCamera.
WeaponSocket_R sits at Unity local (0.28, -0.30, 0.56) matching
FirstPersonViewModelController.rodBaseLocalPos!
Triangle budget: <= 3,000 tris.

Outputs:
    - ArtSource/Characters/FP_Arms/FP_Arms.blend
    - ArtSource/Characters/FP_Arms/FP_Arms_Preview.png
    - UnityProject/Assets/_Project/Art/Characters/FP_Arms/FP_Arms.fbx
    - UnityProject/Assets/_Project/Art/Textures/FP_Arms_Albedo.png
    - Updates UnityProject/Assets/_Project/Art/Textures/material_manifest.json
"""

import os
import json
import math
import bpy
import bmesh
import numpy as np
from mathutils import Vector, Matrix

# ---------------------------------------------------------------------------
# Paths
# ---------------------------------------------------------------------------

PROJECT_ROOT = r"B:\f\freeclodecode\project\ZAO_Posledniy_Ulov"
ART_OUT_DIR = os.path.join(PROJECT_ROOT, "ArtSource", "Characters", "FP_Arms")
UNITY_FBX_DIR = os.path.join(PROJECT_ROOT, "UnityProject", "Assets", "_Project", "Art", "Characters", "FP_Arms")
UNITY_TEX_DIR = os.path.join(PROJECT_ROOT, "UnityProject", "Assets", "_Project", "Art", "Textures")

BLEND_PATH = os.path.join(ART_OUT_DIR, "FP_Arms.blend")
PREVIEW_PATH = os.path.join(ART_OUT_DIR, "FP_Arms_Preview.png")
FBX_PATH = os.path.join(UNITY_FBX_DIR, "FP_Arms.fbx")
ALBEDO_PATH = os.path.join(UNITY_TEX_DIR, "FP_Arms_Albedo.png")
MANIFEST_PATH = os.path.join(UNITY_TEX_DIR, "material_manifest.json")

os.makedirs(ART_OUT_DIR, exist_ok=True)
os.makedirs(UNITY_FBX_DIR, exist_ok=True)
os.makedirs(UNITY_TEX_DIR, exist_ok=True)


# ---------------------------------------------------------------------------
# Coordinate & Color Utilities
# ---------------------------------------------------------------------------

def u2b(x: float, y: float, z: float) -> Vector:
    """
    Convert Unity First-Person Camera local space (Right +X, Up +Y, Forward +Z)
    into Blender world space matching FBX export (axis_forward='-Z', axis_up='Y'):
        Blender (-X, -Z, +Y) -> Unity (+X, +Y, +Z)
    """
    return Vector((-x, -z, y))


def hex_to_linear(hex_str: str):
    h = hex_str.lstrip("#")
    r = int(h[0:2], 16) / 255.0
    g = int(h[2:4], 16) / 255.0
    b = int(h[4:6], 16) / 255.0

    def s2l(c):
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4

    return (s2l(r), s2l(g), s2l(b), 1.0)


def srgb_rgb_to_hex(rgb) -> str:
    r = int(round(max(0.0, min(1.0, float(rgb[0]))) * 255.0))
    g = int(round(max(0.0, min(1.0, float(rgb[1]))) * 255.0))
    b = int(round(max(0.0, min(1.0, float(rgb[2]))) * 255.0))
    return f"#{r:02X}{g:02X}{b:02X}"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def set_smooth(obj):
    if obj.type != "MESH":
        return
    n = len(obj.data.polygons)
    if n > 0:
        obj.data.polygons.foreach_set("use_smooth", [True] * n)
        obj.data.update()


# ---------------------------------------------------------------------------
# Procedural Hand-Painted Materials (for Baking to Single 1024 Albedo Atlas)
# ---------------------------------------------------------------------------

def make_painterly_mat(
    name: str,
    base_hex: str,
    dark_hex: str,
    roughness: float = 0.70,
    noise_scale: float = 14.0,
    noise_mix: float = 0.14,
    ao_strength: float = 0.30,
    warm_hex: str = None,
    warm_mix: float = 0.0,
):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()

    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = 0.0
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    base_col = hex_to_linear(base_hex)
    dark_col = hex_to_linear(dark_hex)

    tc = nt.nodes.new("ShaderNodeTexCoord")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(tc.outputs["Object"], sep.inputs["Vector"])

    # Vertical Top-Down gradient (arms sit in Blender Z roughly -0.52 .. -0.22)
    mr = nt.nodes.new("ShaderNodeMapRange")
    mr.inputs["From Min"].default_value = -0.52
    mr.inputs["From Max"].default_value = -0.22
    mr.inputs["To Min"].default_value = 0.30
    mr.inputs["To Max"].default_value = 1.0
    mr.clamp = True
    nt.links.new(sep.outputs["Z"], mr.inputs["Value"])

    mix_grad = nt.nodes.new("ShaderNodeMix")
    mix_grad.data_type = "RGBA"
    mix_grad.inputs["A"].default_value = dark_col
    mix_grad.inputs["B"].default_value = base_col
    nt.links.new(mr.outputs["Result"], mix_grad.inputs["Factor"])

    # Broad painterly brushstroke variation
    noise = nt.nodes.new("ShaderNodeTexNoise")
    noise.inputs["Scale"].default_value = noise_scale
    noise.inputs["Detail"].default_value = 2.0
    noise.inputs["Roughness"].default_value = 0.45
    nt.links.new(tc.outputs["Object"], noise.inputs["Vector"])

    mix_brush = nt.nodes.new("ShaderNodeMix")
    mix_brush.data_type = "RGBA"
    mix_brush.blend_type = "OVERLAY"
    mix_brush.inputs["Factor"].default_value = noise_mix
    nt.links.new(mix_grad.outputs["Result"], mix_brush.inputs["A"])
    nt.links.new(noise.outputs["Fac"], mix_brush.inputs["B"])

    cur_sock = mix_brush.outputs["Result"]

    # Optional warm tint on forward knuckles/fingertips (Blender -Y is forward)
    if warm_hex and warm_mix > 0.0:
        mr_y = nt.nodes.new("ShaderNodeMapRange")
        mr_y.inputs["From Min"].default_value = -0.44
        mr_y.inputs["From Max"].default_value = -0.60
        mr_y.inputs["To Min"].default_value = 0.0
        mr_y.inputs["To Max"].default_value = warm_mix
        mr_y.clamp = True
        nt.links.new(sep.outputs["Y"], mr_y.inputs["Value"])

        mix_warm = nt.nodes.new("ShaderNodeMix")
        mix_warm.data_type = "RGBA"
        mix_warm.inputs["B"].default_value = hex_to_linear(warm_hex)
        nt.links.new(cur_sock, mix_warm.inputs["A"])
        nt.links.new(mr_y.outputs["Result"], mix_warm.inputs["Factor"])
        cur_sock = mix_warm.outputs["Result"]

    # Tinted Ambient Occlusion (cool/warm shadow, never muddy black)
    ao = nt.nodes.new("ShaderNodeAmbientOcclusion")
    ao.samples = 2
    ao.inputs["Distance"].default_value = 0.065

    ao_map = nt.nodes.new("ShaderNodeMapRange")
    ao_map.inputs["From Min"].default_value = 0.20
    ao_map.inputs["From Max"].default_value = 1.0
    ao_map.inputs["To Min"].default_value = 1.0 - ao_strength
    ao_map.inputs["To Max"].default_value = 1.0
    ao_map.clamp = True
    nt.links.new(ao.outputs["AO"], ao_map.inputs["Value"])

    mix_ao = nt.nodes.new("ShaderNodeMix")
    mix_ao.data_type = "RGBA"
    mix_ao.inputs["A"].default_value = dark_col
    nt.links.new(cur_sock, mix_ao.inputs["B"])
    nt.links.new(ao_map.outputs["Result"], mix_ao.inputs["Factor"])

    nt.links.new(mix_ao.outputs["Result"], bsdf.inputs["Base Color"])
    return mat


# ---------------------------------------------------------------------------
# Sculptural BMesh Loft & Anatomy Builders
# ---------------------------------------------------------------------------

def ortho_frame(forward: Vector, up_hint: Vector = Vector((0.0, 0.0, 1.0))):
    """Return right-handed orthonormal basis (right, up, forward)."""
    fwd = forward.normalized()
    if abs(fwd.dot(up_hint)) > 0.96:
        up_hint = Vector((1.0, 0.0, 0.0))
    right = fwd.cross(up_hint).normalized()
    up = right.cross(fwd).normalized()
    return right, up, fwd


def add_lofted_tube(bm, stations, n_sides=10, cap_start=True, cap_end=True, mat_idx=0, shape_fn=None):
    """
    Create a sculpted lofted tube along stations = [(center_vec, rx, ry, roll_rad), ...].
    Optional shape_fn(angle, station_idx) -> (sx, sy) for stylized flat/beveled cross-sections.
    """
    rings = []
    n_st = len(stations)
    for i, (center, rx, ry, roll) in enumerate(stations):
        if i == 0:
            fwd = stations[1][0] - center
        elif i == n_st - 1:
            fwd = center - stations[i - 1][0]
        else:
            fwd = stations[i + 1][0] - stations[i - 1][0]
        right, up, _ = ortho_frame(fwd)

        cr, sr = math.cos(roll), math.sin(roll)
        r_vec = right * cr + up * sr
        u_vec = -right * sr + up * cr

        ring = []
        for s in range(n_sides):
            ang = 2.0 * math.pi * s / n_sides
            ca, sa = math.cos(ang), math.sin(ang)
            if shape_fn is not None:
                ca, sa = shape_fn(ang, i)
            pt = center + r_vec * (ca * rx) + u_vec * (sa * ry)
            ring.append(bm.verts.new(pt))
        rings.append(ring)

    for i in range(n_st - 1):
        r0, r1 = rings[i], rings[i + 1]
        for s in range(n_sides):
            sn = (s + 1) % n_sides
            f = bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
            f.material_index = mat_idx

    if cap_start:
        c0 = bm.verts.new(stations[0][0])
        r0 = rings[0]
        for s in range(n_sides):
            sn = (s + 1) % n_sides
            f = bm.faces.new((r0[sn], r0[s], c0))
            f.material_index = mat_idx

    if cap_end:
        # Rounded dome tip cap for fingers/knuckles
        last_center, rx, ry, _ = stations[-1]
        fwd = (last_center - stations[-2][0]).normalized()
        tip_pt = last_center + fwd * (min(rx, ry) * 0.55)
        c1 = bm.verts.new(tip_pt)
        r1 = rings[-1]
        for s in range(n_sides):
            sn = (s + 1) % n_sides
            f = bm.faces.new((r1[s], r1[sn], c1))
            f.material_index = mat_idx

    return rings


def squircle_shape(power=0.82):
    """Stylized Sea of Thieves chunky beveled-oval cross section."""
    def fn(ang, idx):
        ca, sa = math.cos(ang), math.sin(ang)
        sx = math.copysign(abs(ca) ** power, ca)
        sy = math.copysign(abs(sa) ** power, sa)
        return sx, sy
    return fn


def add_beveled_box_in_frame(bm, center: Vector, right: Vector, up: Vector, fwd: Vector, hx, hy, hz, mat_idx=0):
    """Add a slightly beveled/chamfered stylized box aligned to local orthonormal frame."""
    # Create an 8-vert box, then bevel slightly via bmesh
    corners = []
    for dx in (-hx, hx):
        for dy in (-hy, hy):
            for dz in (-hz, hz):
                corners.append(bm.verts.new(center + right * dx + up * dy + fwd * dz))
    # Indices: 0(-,-,-), 1(-,-,+), 2(-,+,-), 3(-,+,+), 4(+,-,-), 5(+,-,+), 6(+,+,-), 7(+,+,+)
    face_defs = [
        (0, 1, 3, 2),  # -X
        (4, 6, 7, 5),  # +X
        (0, 4, 5, 1),  # -Y
        (2, 3, 7, 6),  # +Y
        (0, 2, 6, 4),  # -Z
        (1, 5, 7, 3),  # +Z
    ]
    faces = []
    edges_set = set()
    for fd in face_defs:
        f = bm.faces.new([corners[i] for i in fd])
        f.material_index = mat_idx
        faces.append(f)
        for e in f.edges:
            edges_set.add(e)

    res = bmesh.ops.bevel(
        bm,
        geom=list(edges_set),
        offset=min(hx, hy, hz) * 0.35,
        segments=1,
        affect="EDGES",
        clamp_overlap=True,
    )
    for f in res.get("faces", []):
        f.material_index = mat_idx


def add_sculpted_finger(
    bm,
    base_pt: Vector,
    fwd_dir: Vector,
    up_dir: Vector,
    seg_lengths,
    bend_angles_deg,
    base_radius: float,
    mat_skin: int,
    mat_nail: int,
    n_sides: int = 6,
):
    """
    Build a chunky stylized 3-segment articulated finger with subtle knuckle bulges
    and a sculpted dorsal fingernail plate.
    """
    fwd = fwd_dir.normalized()
    up = (up_dir - fwd * up_dir.dot(fwd)).normalized()
    right = fwd.cross(up).normalized()

    cur_pt = base_pt.copy()
    cur_fwd = fwd.copy()
    cur_up = up.copy()

    stations = [(cur_pt.copy(), base_radius * 1.05, base_radius * 0.98, 0.0)]
    radii_mult = [0.96, 1.04, 0.88, 0.94, 0.78, 0.66]

    tip_pt = cur_pt
    tip_fwd = cur_fwd
    tip_up = cur_up

    for idx, (seg_len, bend_deg) in enumerate(zip(seg_lengths, bend_angles_deg)):
        # Bend downward (toward palm = -cur_up) around right axis
        rot = Matrix.Rotation(math.radians(-bend_deg), 3, right)
        cur_fwd = (rot @ cur_fwd).normalized()
        cur_up = (rot @ cur_up).normalized()

        # Mid-phalanx slight taper
        mid_pt = cur_pt + cur_fwd * (seg_len * 0.55)
        r_mid = base_radius * radii_mult[min(idx * 2, len(radii_mult) - 1)]
        stations.append((mid_pt, r_mid * 1.02, r_mid * 0.92, 0.0))

        # Joint / knuckle end
        end_pt = cur_pt + cur_fwd * seg_len
        r_end = base_radius * radii_mult[min(idx * 2 + 1, len(radii_mult) - 1)]
        stations.append((end_pt, r_end * 1.03, r_end * 0.94, 0.0))

        cur_pt = end_pt
        tip_pt = cur_pt
        tip_fwd = cur_fwd
        tip_up = cur_up

    add_lofted_tube(
        bm,
        stations,
        n_sides=n_sides,
        cap_start=True,
        cap_end=True,
        mat_idx=mat_skin,
        shape_fn=squircle_shape(0.86),
    )

    # Stylized dorsal fingernail plate near fingertip
    nail_r = base_radius * 0.56
    nail_center = tip_pt - tip_fwd * (seg_lengths[-1] * 0.32) + tip_up * (base_radius * 0.54)
    add_beveled_box_in_frame(
        bm,
        nail_center,
        right,
        tip_up,
        tip_fwd,
        hx=nail_r * 0.82,
        hy=nail_r * 0.22,
        hz=seg_lengths[-1] * 0.34,
        mat_idx=mat_nail,
    )


def build_single_arm(bm, side: str, mats: dict):
    """
    Build one complete stylized arm (sleeve + orange ZAO cuff + yellow stripe +
    Velcro tab + brass rivet + sculpted palm + 5 articulated fingers).
    side: 'R' (grip pose at Unity +X) or 'L' (relaxed support pose at Unity -X).
    Returns dict of key world points in Blender space for exact bone placement.
    """
    is_right = (side == "R")
    sx = 1.0 if is_right else -1.0

    # --- Key landmarks in Unity First-Person Camera Space (Right, Up, Forward) ---
    if is_right:
        # Right hand grips fishing rod handle at Unity (0.28, -0.30, 0.56)
        u_elbow = (0.37, -0.47, 0.08)
        u_mid = (0.33, -0.40, 0.27)
        u_cuff_back = (0.305, -0.355, 0.365)
        u_wrist = (0.292, -0.330, 0.440)
        u_palm_mid = (0.285, -0.312, 0.505)
        u_knuckles = (0.280, -0.298, 0.555)
        u_socket = (0.280, -0.300, 0.560)
        palm_roll_deg = -42.0  # Palm turned inward toward grip
    else:
        # Left hand in relaxed cupped support / carrying pose
        u_elbow = (-0.37, -0.48, 0.06)
        u_mid = (-0.33, -0.41, 0.24)
        u_cuff_back = (-0.305, -0.365, 0.335)
        u_wrist = (-0.288, -0.338, 0.410)
        u_palm_mid = (-0.270, -0.320, 0.475)
        u_knuckles = (-0.252, -0.306, 0.525)
        u_socket = None
        palm_roll_deg = 54.0  # Palm cupped slightly upward-inward for support/carry

    p_elbow = u2b(*u_elbow)
    p_mid = u2b(*u_mid)
    p_cuff_back = u2b(*u_cuff_back)
    p_wrist = u2b(*u_wrist)
    p_palm_mid = u2b(*u_palm_mid)
    p_knuckles = u2b(*u_knuckles)

    # 1. Rugged ZAO Work Jacket Sleeve (sculpted cloth fold stations)
    sleeve_stations = [
        (p_elbow,                                        0.062, 0.058, 0.0),
        (p_elbow.lerp(p_mid, 0.45),                      0.059, 0.055, 0.06 * sx),
        (p_mid,                                          0.056, 0.052, -0.05 * sx),
        (p_mid.lerp(p_cuff_back, 0.52),                  0.057, 0.053, 0.08 * sx),  # cloth gather fold
        (p_mid.lerp(p_cuff_back, 0.82),                  0.051, 0.048, 0.0),
        (p_cuff_back + (p_wrist - p_cuff_back) * 0.12,   0.047, 0.044, 0.0),
    ]
    add_lofted_tube(
        bm,
        sleeve_stations,
        n_sides=10,
        cap_start=True,
        cap_end=False,
        mat_idx=mats["sleeve"],
        shape_fn=squircle_shape(0.84),
    )

    # 2. ZAO Signal Orange Reinforced Work Cuff (chunky beveled industrial cuff)
    cuff_dir = (p_wrist - p_cuff_back).normalized()
    cuff_len = (p_wrist - p_cuff_back).length
    cuff_stations = [
        (p_cuff_back - cuff_dir * 0.004,                 0.049, 0.046, 0.0),
        (p_cuff_back + cuff_dir * (cuff_len * 0.12),     0.055, 0.051, 0.0),  # crisp beveled lip
        (p_cuff_back + cuff_dir * (cuff_len * 0.84),     0.052, 0.048, 0.0),
        (p_wrist + cuff_dir * 0.004,                     0.048, 0.044, 0.0),  # front bevel
        (p_wrist - cuff_dir * 0.006,                     0.036, 0.033, 0.0),  # recessed inner rim
    ]
    add_lofted_tube(
        bm,
        cuff_stations,
        n_sides=10,
        cap_start=False,
        cap_end=False,
        mat_idx=mats["cuff_orange"],
        shape_fn=squircle_shape(0.80),
    )

    # 3. Construction Yellow Reflective Safety Stripe around Cuff
    stripe_stations = [
        (p_cuff_back + cuff_dir * (cuff_len * 0.36),     0.0545, 0.0505, 0.0),
        (p_cuff_back + cuff_dir * (cuff_len * 0.42),     0.0565, 0.0525, 0.0),
        (p_cuff_back + cuff_dir * (cuff_len * 0.62),     0.0555, 0.0515, 0.0),
        (p_cuff_back + cuff_dir * (cuff_len * 0.68),     0.0535, 0.0495, 0.0),
    ]
    add_lofted_tube(
        bm,
        stripe_stations,
        n_sides=10,
        cap_start=False,
        cap_end=False,
        mat_idx=mats["stripe_yellow"],
        shape_fn=squircle_shape(0.80),
    )

    # 4. Dark Graphite Velcro Cuff Strap & Brass Rivet on Outer Wrist
    c_right, c_up, c_fwd = ortho_frame(cuff_dir)
    # Outer side of arm: for Right arm (-X in Blender -> -c_right? let's compute via Unity offset!)
    outer_vec = (u2b(sx * 0.1, 0.0, 0.0) - u2b(0.0, 0.0, 0.0)).normalized()
    outer_proj = (outer_vec - c_fwd * outer_vec.dot(c_fwd)).normalized()
    strap_up = outer_proj.cross(c_fwd).normalized()
    if strap_up.z < 0:
        strap_up = -strap_up

    strap_center = p_cuff_back + cuff_dir * (cuff_len * 0.56) + outer_proj * 0.053
    add_beveled_box_in_frame(
        bm, strap_center, outer_proj, strap_up, c_fwd,
        hx=0.007, hy=0.022, hz=0.015, mat_idx=mats["strap_dark"]
    )
    rivet_center = strap_center + outer_proj * 0.0075 + strap_up * 0.008
    add_beveled_box_in_frame(
        bm, rivet_center, outer_proj, strap_up, c_fwd,
        hx=0.0035, hy=0.005, hz=0.005, mat_idx=mats["brass"]
    )

    # 5. Sculpted Wrist & Chunky Stylized Palm
    hand_fwd = (p_knuckles - p_wrist).normalized()
    h_right_raw, h_up_raw, h_fwd = ortho_frame(hand_fwd)
    roll_rad = math.radians(palm_roll_deg)
    cr, sr = math.cos(roll_rad), math.sin(roll_rad)
    # Local hand frame:
    # h_side points from thumb side -> pinky side? Let's define explicitly:
    # h_width points toward OUTER (pinky) edge, h_dorsal points out the BACK of the hand!
    h_side_base = outer_vec - h_fwd * outer_vec.dot(h_fwd)
    h_side_base.normalize()
    h_dorsal_base = Vector((0.0, 0.0, 1.0))
    h_dorsal_base = (h_dorsal_base - h_fwd * h_dorsal_base.dot(h_fwd)).normalized()
    # Re-orthogonalize
    h_side_base = (h_side_base - h_dorsal_base * h_side_base.dot(h_dorsal_base)).normalized()

    # Roll around h_fwd
    rot_roll = Matrix.Rotation(roll_rad, 3, h_fwd)
    h_outer = (rot_roll @ h_side_base).normalized()   # toward pinky edge
    h_dorsal = (rot_roll @ h_dorsal_base).normalized() # out back of hand
    h_inner = -h_outer                                 # toward thumb edge
    h_palmar = -h_dorsal                               # out palm interior

    # Palm lofted stations (wrist neck -> heel of palm -> broad metacarpals -> knuckle arch)
    # Build custom palm rings directly in (h_outer, h_dorsal, h_fwd) so shape is 100% anatomical
    palm_stations_spec = [
        # (t_along_hand, half_width, half_thick, offset_dorsal, offset_outer)
        (-0.014, 0.032, 0.025,  0.000,  0.000),  # inside cuff wrist
        ( 0.006, 0.035, 0.024,  0.001,  0.000),  # wrist bone
        ( 0.036, 0.044, 0.023, -0.002, -0.002),  # mid-palm (meaty heel)
        ( 0.072, 0.049, 0.020,  0.002,  0.001),  # broad knuckle ridge
        ( 0.095, 0.046, 0.017,  0.000,  0.001),  # finger web base
    ]
    n_p = 10
    palm_rings = []
    for t_dist, hw, ht, od, oo in palm_stations_spec:
        c = p_wrist + h_fwd * t_dist + h_dorsal * od + h_outer * oo
        ring = []
        for s in range(n_p):
            ang = 2.0 * math.pi * s / n_p
            ca, sa = math.cos(ang), math.sin(ang)
            # Chunky squircle palm with flatter back and plumper palm pad
            sx_s = math.copysign(abs(ca) ** 0.78, ca)
            sy_s = math.copysign(abs(sa) ** 0.80, sa)
            # Slightly arch dorsal knuckles
            arch = 0.003 * (1.0 - sx_s * sx_s) if sy_s > 0 else 0.0
            pt = c + h_outer * (sx_s * hw) + h_dorsal * (sy_s * ht + arch)
            ring.append(bm.verts.new(pt))
        palm_rings.append(ring)

    for i in range(len(palm_rings) - 1):
        r0, r1 = palm_rings[i], palm_rings[i + 1]
        for s in range(n_p):
            sn = (s + 1) % n_p
            f = bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
            f.material_index = mats["skin"]

    # Cap wrist & knuckle end cleanly
    c_start = bm.verts.new(p_wrist - h_fwd * 0.016)
    for s in range(n_p):
        sn = (s + 1) % n_p
        f = bm.faces.new((palm_rings[0][sn], palm_rings[0][s], c_start))
        f.material_index = mats["skin"]

    c_end = bm.verts.new(p_wrist + h_fwd * 0.102)
    for s in range(n_p):
        sn = (s + 1) % n_p
        f = bm.faces.new((palm_rings[-1][s], palm_rings[-1][sn], c_end))
        f.material_index = mats["skin"]

    # Sculpted Thenar (Thumb Muscle Pad) blended onto inner-palmar base
    thenar_stations = [
        (p_wrist + h_fwd * 0.018 + h_inner * 0.022 + h_palmar * 0.010, 0.018, 0.016, 0.0),
        (p_wrist + h_fwd * 0.044 + h_inner * 0.036 + h_palmar * 0.016, 0.022, 0.019, 0.0),
        (p_wrist + h_fwd * 0.068 + h_inner * 0.048 + h_palmar * 0.014, 0.017, 0.015, 0.0),
    ]
    add_lofted_tube(bm, thenar_stations, n_sides=8, cap_start=True, cap_end=True, mat_idx=mats["skin"])

    # 6. Five Articulated Stylized Fingers
    if is_right:
        # RIGHT HAND: Firm ergonomic cylindrical grip around rod handle!
        finger_specs = [
            # (lateral_offset_outer, fwd_offset, seg_lengths, bend_angles_deg, radius, splay_deg)
            (-0.033, 0.094, (0.036, 0.026, 0.022), (48.0, 56.0, 38.0), 0.0112, -5.0),  # Index
            (-0.010, 0.098, (0.040, 0.028, 0.023), (54.0, 60.0, 40.0), 0.0116, -1.0),  # Middle
            ( 0.013, 0.095, (0.037, 0.026, 0.021), (58.0, 62.0, 42.0), 0.0108,  3.0),  # Ring
            ( 0.034, 0.088, (0.030, 0.022, 0.018), (62.0, 64.0, 42.0), 0.0095,  7.0),  # Pinky
        ]
        # Thumb opposes firmly across the top-inner side of the grip
        thumb_base = p_wrist + h_fwd * 0.056 + h_inner * 0.042 + h_palmar * 0.012
        thumb_fwd = (h_fwd * 0.72 + h_inner * 0.36 + h_palmar * 0.38).normalized()
        thumb_up = (h_dorsal * 0.65 + h_inner * 0.75).normalized()
        add_sculpted_finger(
            bm, thumb_base, thumb_fwd, thumb_up,
            seg_lengths=(0.034, 0.028),
            bend_angles_deg=(24.0, 34.0),
            base_radius=0.0135,
            mat_skin=mats["skin"],
            mat_nail=mats["nail"],
            n_sides=6,
        )
    else:
        # LEFT HAND: Natural relaxed cupped support / carry pose
        finger_specs = [
            (-0.033, 0.094, (0.036, 0.026, 0.022), (26.0, 34.0, 24.0), 0.0112, -6.0),  # Index
            (-0.010, 0.098, (0.040, 0.028, 0.023), (32.0, 40.0, 28.0), 0.0116, -1.5),  # Middle
            ( 0.013, 0.095, (0.037, 0.026, 0.021), (38.0, 44.0, 30.0), 0.0108,  3.5),  # Ring
            ( 0.034, 0.088, (0.030, 0.022, 0.018), (44.0, 48.0, 32.0), 0.0095,  8.0),  # Pinky
        ]
        thumb_base = p_wrist + h_fwd * 0.054 + h_inner * 0.042 + h_palmar * 0.010
        thumb_fwd = (h_fwd * 0.68 + h_inner * 0.56 + h_palmar * 0.28).normalized()
        thumb_up = (h_dorsal * 0.68 + h_inner * 0.65).normalized()
        add_sculpted_finger(
            bm, thumb_base, thumb_fwd, thumb_up,
            seg_lengths=(0.034, 0.028),
            bend_angles_deg=(18.0, 24.0),
            base_radius=0.0135,
            mat_skin=mats["skin"],
            mat_nail=mats["nail"],
            n_sides=6,
        )

    for lat_off, fwd_off, seg_lens, bends, rad, splay_deg in finger_specs:
        f_base = p_wrist + h_fwd * fwd_off + h_outer * lat_off + h_dorsal * 0.002
        splay_rot = Matrix.Rotation(math.radians(splay_deg), 3, h_dorsal)
        f_fwd = (splay_rot @ h_fwd).normalized()
        add_sculpted_finger(
            bm, f_base, f_fwd, h_dorsal,
            seg_lengths=seg_lens,
            bend_angles_deg=bends,
            base_radius=rad,
            mat_skin=mats["skin"],
            mat_nail=mats["nail"],
            n_sides=6,
        )

    return {
        "elbow": p_elbow,
        "wrist": p_wrist,
        "knuckles": p_knuckles,
        "palm_mid": p_palm_mid,
        "socket": u2b(*u_socket) if u_socket else None,
        "hand_fwd": h_fwd,
        "hand_dorsal": h_dorsal,
    }


# ---------------------------------------------------------------------------
# 6-Bone Skeleton & Smooth Skinning
# ---------------------------------------------------------------------------

def create_fp_arms_rig(mesh_obj, left_info: dict, right_info: dict):
    """
    Create the 6-bone FP Arms skeleton:
        Root -> Arm_L -> Hand_L
        Root -> Arm_R -> Hand_R -> WeaponSocket_R
    Pivot sits at (0, 0, 0) (camera/eye origin).
    """
    arm_data = bpy.data.armatures.new("FP_Arms_Armature")
    rig = bpy.data.objects.new("FP_Arms_Rig", arm_data)
    bpy.context.collection.objects.link(rig)
    rig.location = (0.0, 0.0, 0.0)

    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode="EDIT")

    eb = arm_data.edit_bones

    # 1. Root at eye/camera origin (0, 0, 0)
    b_root = eb.new("Root")
    b_root.head = Vector((0.0, 0.0, 0.0))
    b_root.tail = Vector((0.0, -0.10, 0.0))  # pointing forward (-Y in Blender -> +Z Unity)

    # 2. Left Arm & Hand
    b_arm_l = eb.new("Arm_L")
    b_arm_l.head = left_info["elbow"]
    b_arm_l.tail = left_info["wrist"]
    b_arm_l.parent = b_root

    b_hand_l = eb.new("Hand_L")
    b_hand_l.head = left_info["wrist"]
    b_hand_l.tail = left_info["knuckles"]
    b_hand_l.parent = b_arm_l
    b_hand_l.use_connect = True

    # 3. Right Arm, Hand & WeaponSocket_R
    b_arm_r = eb.new("Arm_R")
    b_arm_r.head = right_info["elbow"]
    b_arm_r.tail = right_info["wrist"]
    b_arm_r.parent = b_root

    b_hand_r = eb.new("Hand_R")
    b_hand_r.head = right_info["wrist"]
    b_hand_r.tail = right_info["knuckles"]
    b_hand_r.parent = b_arm_r
    b_hand_r.use_connect = True

    # 4. WeaponSocket_R positioned right inside right palm grip (Unity 0.28, -0.30, 0.56)
    b_sock_r = eb.new("WeaponSocket_R")
    b_sock_r.head = right_info["socket"]
    b_sock_r.tail = right_info["socket"] + Vector((0.0, -0.12, 0.03)).normalized() * 0.10
    b_sock_r.parent = b_hand_r
    b_sock_r.use_connect = False

    bpy.ops.object.mode_set(mode="OBJECT")

    # Smooth vertex weights: Arm_L/Hand_L on +X side (Blender +X = Unity Left), Arm_R/Hand_R on -X side
    vg_arm_l = mesh_obj.vertex_groups.new(name="Arm_L")
    vg_hand_l = mesh_obj.vertex_groups.new(name="Hand_L")
    vg_arm_r = mesh_obj.vertex_groups.new(name="Arm_R")
    vg_hand_r = mesh_obj.vertex_groups.new(name="Hand_R")

    for v in mesh_obj.data.vertices:
        co = v.co
        if co.x >= 0.0:
            # Left arm (+X in Blender)
            wrist_pos = left_info["wrist"]
            arm_dir = (left_info["knuckles"] - left_info["wrist"]).normalized()
            proj = (co - wrist_pos).dot(arm_dir)
            # Smooth transition across wrist (-0.025 .. +0.025m)
            t = max(0.0, min(1.0, (proj + 0.025) / 0.050))
            t = t * t * (3.0 - 2.0 * t)
            if 1.0 - t > 1e-4:
                vg_arm_l.add([v.index], 1.0 - t, "REPLACE")
            if t > 1e-4:
                vg_hand_l.add([v.index], t, "REPLACE")
        else:
            # Right arm (-X in Blender)
            wrist_pos = right_info["wrist"]
            arm_dir = (right_info["knuckles"] - right_info["wrist"]).normalized()
            proj = (co - wrist_pos).dot(arm_dir)
            t = max(0.0, min(1.0, (proj + 0.025) / 0.050))
            t = t * t * (3.0 - 2.0 * t)
            if 1.0 - t > 1e-4:
                vg_arm_r.add([v.index], 1.0 - t, "REPLACE")
            if t > 1e-4:
                vg_hand_r.add([v.index], t, "REPLACE")

    mesh_obj.parent = rig
    mod = mesh_obj.modifiers.new(name="Armature", type="ARMATURE")
    mod.object = rig
    return rig


# ---------------------------------------------------------------------------
# Bake Unified 1024x1024 Albedo Texture & Swap to Single Clean Unity Material
# ---------------------------------------------------------------------------

def bake_unified_albedo(mesh_obj, out_png: str, res: int = 1024) -> str:
    # Smart UV Project cleanly across entire mesh
    if not mesh_obj.data.uv_layers:
        mesh_obj.data.uv_layers.new(name="UVMap")
    bpy.ops.object.select_all(action="DESELECT")
    mesh_obj.select_set(True)
    bpy.context.view_layer.objects.active = mesh_obj
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(
        angle_limit=math.radians(66.0),
        island_margin=0.025,
        correct_aspect=True,
        scale_to_bounds=True,
    )
    bpy.ops.object.mode_set(mode="OBJECT")

    # Configure fast Cycles Diffuse Color bake
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 4
    scene.cycles.use_adaptive_sampling = False
    scene.cycles.use_denoising = False
    scene.cycles.max_bounces = 2
    scene.render.bake.use_pass_direct = False
    scene.render.bake.use_pass_indirect = False
    scene.render.bake.use_pass_color = True
    scene.render.bake.use_clear = False
    scene.render.bake.margin = 12
    scene.render.bake.margin_type = "EXTEND"

    bake_img = bpy.data.images.new("_fp_arms_bake", width=res, height=res, alpha=True, float_buffer=False)
    bake_img.colorspace_settings.name = "sRGB"
    bake_img.pixels.foreach_set(np.zeros(res * res * 4, dtype=np.float32))

    # Point EVERY material slot's active TEX_IMAGE node to the same unified atlas image
    for slot in mesh_obj.material_slots:
        mat = slot.material
        if not mat or not mat.use_nodes:
            continue
        nt = mat.node_tree
        bn = nt.nodes.new("ShaderNodeTexImage")
        bn.image = bake_img
        for n in nt.nodes:
            n.select = False
        bn.select = True
        nt.nodes.active = bn

    bpy.ops.object.select_all(action="DESELECT")
    mesh_obj.select_set(True)
    bpy.context.view_layer.objects.active = mesh_obj
    bpy.ops.object.bake(type="DIFFUSE")

    # Fill transparent gutter with median albedo so mipmaps never bleed black
    buf = np.empty(res * res * 4, dtype=np.float32)
    bake_img.pixels.foreach_get(buf)
    arr = buf.reshape((res, res, 4))
    valid = arr[:, :, 3] > 0.5
    mean_rgb = np.median(arr[valid, :3], axis=0) if valid.any() else np.array([0.65, 0.50, 0.42], dtype=np.float32)
    arr[~valid, 0] = mean_rgb[0]
    arr[~valid, 1] = mean_rgb[1]
    arr[~valid, 2] = mean_rgb[2]
    arr[:, :, 3] = 1.0

    out_img = bpy.data.images.new("_fp_arms_out", width=res, height=res, alpha=False, float_buffer=False)
    out_img.colorspace_settings.name = "sRGB"
    out_img.pixels.foreach_set(arr.ravel())
    out_img.filepath_raw = out_png
    out_img.file_format = "PNG"
    out_img.save()
    bpy.data.images.remove(out_img)
    bpy.data.images.remove(bake_img)

    # Replace all material slots with ONE clean Unity-compatible Principled BSDF material
    unity_mat = bpy.data.materials.new(name="FP_Arms_Mat")
    unity_mat.use_nodes = True
    nt = unity_mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    out.location = (480, 0)
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.location = (180, 0)
    bsdf.inputs["Roughness"].default_value = 0.68
    bsdf.inputs["Metallic"].default_value = 0.0
    if "Specular IOR Level" in bsdf.inputs:
        bsdf.inputs["Specular IOR Level"].default_value = 0.34
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.location = (-200, 0)
    loaded = bpy.data.images.load(out_png, check_existing=False)
    loaded.colorspace_settings.name = "sRGB"
    tex.image = loaded
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

    mesh_obj.data.materials.clear()
    mesh_obj.data.materials.append(unity_mat)
    for p in mesh_obj.data.polygons:
        p.material_index = 0

    return srgb_rgb_to_hex(mean_rgb)


# ---------------------------------------------------------------------------
# Dual-Angle Studio + First-Person POV Preview Renderer
# ---------------------------------------------------------------------------

def render_fp_preview(mesh_obj, out_png: str):
    """Render a crisp 2-panel presentation PNG: Left = In-Game 1st-Person POV, Right = 3/4 Hero View."""
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 28
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 4
    scene.view_settings.view_transform = "AgX"
    try:
        scene.view_settings.look = "AgX - Medium High Contrast"
    except Exception:
        pass

    world = bpy.data.worlds.new("FPStudioWorld")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    bg.inputs["Color"].default_value = hex_to_linear("#263544")
    bg.inputs["Strength"].default_value = 0.95

    center = u2b(0.0, -0.34, 0.42)

    def add_area_light(name, loc, target, energy, color_hex, size):
        ld = bpy.data.lights.new(name, type="AREA")
        ld.energy = energy
        ld.color = hex_to_linear(color_hex)[:3]
        ld.size = size
        lo = bpy.data.objects.new(name, ld)
        scene.collection.objects.link(lo)
        lo.location = loc
        lo.rotation_euler = (target - loc).to_track_quat("-Z", "Y").to_euler()
        return lo

    lights = [
        add_area_light("_FPKey",  u2b(0.55, 0.55, 0.35),  center, 45.0, "#FFF1D0", 1.1),
        add_area_light("_FPFill", u2b(-0.75, 0.15, 0.65), center, 22.0, "#8BB8DC", 1.4),
        add_area_light("_FPRim",  u2b(0.0, 0.40, 1.15),   center, 38.0, "#C8ECF8", 0.9),
    ]

    cam_d = bpy.data.cameras.new("_FPCam")
    cam_o = bpy.data.objects.new("_FPCam", cam_d)
    scene.collection.objects.link(cam_o)
    scene.camera = cam_o

    pw, ph = 640, 480
    scene.render.resolution_x = pw
    scene.render.resolution_y = ph
    scene.render.resolution_percentage = 100

    # Panel 1: Exact In-Game First-Person POV (camera at (0,0,0), FOV 76 deg, looking slightly down-forward)
    p1_path = os.path.join(ART_OUT_DIR, "_tmp_fp_pov.png")
    cam_d.lens_unit = "FOV"
    cam_d.angle = math.radians(76.0)
    cam_o.location = u2b(0.0, 0.0, 0.0)
    cam_o.rotation_euler = (u2b(0.0, -0.22, 1.0) - cam_o.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = p1_path
    bpy.ops.render.render(write_still=True)

    # Panel 2: 3/4 Hero Showcase View (showing both arms, orange ZAO cuffs, grip & support poses)
    p2_path = os.path.join(ART_OUT_DIR, "_tmp_fp_34.png")
    cam_d.lens_unit = "MILLIMETERS"
    cam_d.lens = 42.0
    cam_o.location = u2b(0.56, 0.28, 1.24)
    cam_o.rotation_euler = (u2b(0.02, -0.35, 0.34) - cam_o.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = p2_path
    bpy.ops.render.render(write_still=True)

    # Stitch side-by-side into 1280x480 FP_Arms_Preview.png
    img1 = bpy.data.images.load(p1_path, check_existing=False)
    img2 = bpy.data.images.load(p2_path, check_existing=False)
    b1 = np.empty(pw * ph * 4, dtype=np.float32)
    b2 = np.empty(pw * ph * 4, dtype=np.float32)
    img1.pixels.foreach_get(b1)
    img2.pixels.foreach_get(b2)
    a1 = b1.reshape((ph, pw, 4))
    a2 = b2.reshape((ph, pw, 4))

    gap = 6
    canvas = np.zeros((ph, pw * 2 + gap, 4), dtype=np.float32)
    canvas[:, :, :3] = (0.12, 0.15, 0.18)
    canvas[:, :, 3] = 1.0
    canvas[:, :pw] = a1
    canvas[:, pw + gap:] = a2
    # Orange ZAO accent stripe along top
    canvas[ph - 6:, :] = (1.0, 0.42, 0.10, 1.0)

    out_img = bpy.data.images.new("_fp_preview_stitch", width=pw * 2 + gap, height=ph, alpha=True)
    out_img.pixels.foreach_set(canvas.ravel())
    out_img.filepath_raw = out_png
    out_img.file_format = "PNG"
    out_img.save()

    bpy.data.images.remove(img1)
    bpy.data.images.remove(img2)
    bpy.data.images.remove(out_img)
    for p in (p1_path, p2_path):
        if os.path.exists(p):
            os.remove(p)

    # Remove temp studio lights/cam so saved scene stays clean
    for obj in lights + [cam_o]:
        bpy.data.objects.remove(obj, do_unlink=True)


# ---------------------------------------------------------------------------
# Main Pipeline
# ---------------------------------------------------------------------------

def main():
    clear_scene()

    # 1. Create procedural materials for baking
    mat_list = [
        ("skin",          make_painterly_mat("_Skin",   "#D99E7E", "#965A46", roughness=0.64, noise_scale=18.0, noise_mix=0.12, ao_strength=0.34, warm_hex="#C96B58", warm_mix=0.28)),
        ("nail",          make_painterly_mat("_Nail",   "#EAC4B0", "#B58470", roughness=0.45, noise_scale=24.0, noise_mix=0.06, ao_strength=0.20)),
        ("sleeve",        make_painterly_mat("_Sleeve", "#34414B", "#1D242B", roughness=0.84, noise_scale=12.0, noise_mix=0.16, ao_strength=0.35)),
        ("cuff_orange",   make_painterly_mat("_Orange", "#FF6B1A", "#A63708", roughness=0.58, noise_scale=14.0, noise_mix=0.14, ao_strength=0.32)),
        ("stripe_yellow", make_painterly_mat("_Yellow", "#F2C924", "#A8840E", roughness=0.48, noise_scale=16.0, noise_mix=0.10, ao_strength=0.22)),
        ("strap_dark",    make_painterly_mat("_Strap",  "#23272E", "#121519", roughness=0.72, noise_scale=18.0, noise_mix=0.10, ao_strength=0.25)),
        ("brass",         make_painterly_mat("_Brass",  "#C89C44", "#74541C", roughness=0.35, noise_scale=20.0, noise_mix=0.10, ao_strength=0.20)),
    ]
    mat_idx = {k: i for i, (k, _) in enumerate(mat_list)}

    # 2. Build sculpted Left & Right arms in one clean BMesh
    bm = bmesh.new()
    left_info = build_single_arm(bm, "L", mat_idx)
    right_info = build_single_arm(bm, "R", mat_idx)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)

    mesh_data = bpy.data.meshes.new("FP_Arms_Mesh")
    bm.to_mesh(mesh_data)
    bm.free()

    arms_obj = bpy.data.objects.new("FP_Arms", mesh_data)
    bpy.context.collection.objects.link(arms_obj)
    for _, mat in mat_list:
        arms_obj.data.materials.append(mat)
    set_smooth(arms_obj)

    # Check triangle budget (must be <= 3,000 tris)
    mesh_data.calc_loop_triangles()
    tri_count = len(mesh_data.loop_triangles)
    print(f"[FP_Arms] Triangle count: {tri_count} / 3000", flush=True)
    if tri_count > 3000:
        raise RuntimeError(f"FP_Arms exceeds triangle budget: {tri_count} > 3000!")

    # 3. Bake unified 1024x1024 hand-painted Albedo PNG & swap to 1 clean Unity material
    avg_hex = bake_unified_albedo(arms_obj, ALBEDO_PATH, res=1024)
    print(f"[FP_Arms] Baked albedo: {ALBEDO_PATH} (median={avg_hex})", flush=True)

    # Remove unused temp procedural materials
    for mat in list(bpy.data.materials):
        if mat.users == 0:
            bpy.data.materials.remove(mat)

    # 4. Create 6-bone rig & smooth skin weights
    rig_obj = create_fp_arms_rig(arms_obj, left_info, right_info)
    print(f"[FP_Arms] Rig bones: {[b.name for b in rig_obj.data.bones]}", flush=True)

    # 5. Save .blend
    try:
        bpy.ops.file.pack_all()
    except Exception:
        pass
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print(f"[FP_Arms] Saved {BLEND_PATH}", flush=True)

    # 6. Export clean Unity FBX (1 unit = 1m, Y-up, Z-forward, 6 bones, embedded texture)
    bpy.ops.object.select_all(action="DESELECT")
    rig_obj.select_set(True)
    arms_obj.select_set(True)
    bpy.context.view_layer.objects.active = rig_obj
    bpy.ops.export_scene.fbx(
        filepath=FBX_PATH,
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
    print(f"[FP_Arms] Exported {FBX_PATH}", flush=True)

    # 7. Render 2-panel presentation preview (1st-Person POV + 3/4 Hero View)
    render_fp_preview(arms_obj, PREVIEW_PATH)
    print(f"[FP_Arms] Rendered preview {PREVIEW_PATH}", flush=True)

    # 8. Record FP_Arms entry into material_manifest.json (atomic merge)
    manifest = {}
    if os.path.exists(MANIFEST_PATH):
        try:
            with open(MANIFEST_PATH, "r", encoding="utf-8") as f:
                manifest = json.load(f)
        except Exception:
            manifest = {}

    manifest["Assets/_Project/Art/Characters/FP_Arms/FP_Arms.fbx"] = {
        "FP_Arms_Mat": {
            "textureFile": "Assets/_Project/Art/Textures/FP_Arms_Albedo.png",
            "baseColorHex": avg_hex,
            "roughness": 0.68,
            "metallic": 0.0,
            "emissionHex": "#000000",
            "emissionStrength": 0.0,
            "emissionUsesTexture": False,
        }
    }
    with open(MANIFEST_PATH, "w", encoding="utf-8") as f:
        json.dump(manifest, f, indent=2, ensure_ascii=False)
    print(f"[FP_Arms] Updated {MANIFEST_PATH}", flush=True)


if __name__ == "__main__":
    main()
