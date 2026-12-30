import bpy
import math
import os
import sys
from mathutils import Matrix, Vector


ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "Resources", "VetLabHighFidelity", "Prefabs", "Instruments")
UNITY_TO_BLENDER = Matrix.Rotation(math.radians(90.0), 4, "X") @ Matrix.Diagonal((-1.0, 1.0, 1.0, 1.0))


def reset_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for collection in (bpy.data.meshes, bpy.data.curves, bpy.data.materials):
        for datablock in list(collection):
            if datablock.users == 0:
                collection.remove(datablock)


def material(name, color, metallic=0.0, roughness=0.35):
    existing = bpy.data.materials.get(name)
    if existing:
        return existing
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*color, 1.0)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    metallic_input = bsdf.inputs.get("Metallic") or bsdf.inputs.get("Metallic IOR Level")
    if metallic_input:
        metallic_input.default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    return mat


def steel():
    return material("HF_Steel", (0.70, 0.73, 0.74), 0.86, 0.25)


def dark_steel():
    return material("HF_DarkSteel", (0.20, 0.23, 0.24), 0.82, 0.32)


def blade():
    return material("HF_Blade", (0.88, 0.90, 0.90), 0.90, 0.18)


def carbide():
    return material("HF_Carbide", (0.66, 0.44, 0.10), 0.84, 0.25)


def marker(name, location, parent=None, preserve_transform=False):
    if preserve_transform:
        marker_mesh = bpy.data.meshes.new(f"{name}AnchorMesh")
        x, y, z = location
        marker_mesh.from_pydata([
            (x, y, z), (x + 0.00001, y, z), (x, y + 0.00001, z)
        ], [], [(0, 1, 2)])
        marker_mesh.update()
        obj = bpy.data.objects.new(name, marker_mesh)
    else:
        obj = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(obj)
    if not preserve_transform:
        obj.empty_display_type = "PLAIN_AXES"
        obj.empty_display_size = 0.004
    if parent:
        obj.parent = parent
    obj.location = (0.0, 0.0, 0.0) if preserve_transform else location
    return obj


def smooth(obj):
    if obj.type == "MESH":
        for polygon in obj.data.polygons:
            polygon.use_smooth = True


def beveled_box(name, location, size, mat, parent=None, bevel=0.0012, rotation=(0.0, 0.0, 0.0)):
    bpy.ops.mesh.primitive_cube_add(size=1.0)
    obj = bpy.context.object
    obj.name = name
    if parent:
        obj.parent = parent
    obj.location = location
    obj.rotation_euler = rotation
    obj.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.data.materials.append(mat)
    if bevel > 0.0:
        modifier = obj.modifiers.new("EdgeRadius", "BEVEL")
        modifier.width = bevel
        modifier.segments = 3
    return obj


def ellipsoid(name, location, radii, mat, parent=None, segments=36, rings=20):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segments, ring_count=rings, radius=1.0)
    obj = bpy.context.object
    obj.name = name
    if parent:
        obj.parent = parent
    obj.location = location
    obj.scale = radii
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    obj.data.materials.append(mat)
    smooth(obj)
    return obj


def tube_mesh(name, points, radii, mat, parent=None, sides=14, cap=True):
    verts = []
    faces = []
    count = len(points)
    for index, point in enumerate(points):
        tangent = Vector(points[min(index + 1, count - 1)]) - Vector(points[max(index - 1, 0)])
        tangent.normalize()
        reference = Vector((0.0, 1.0, 0.0)) if abs(tangent.y) < 0.92 else Vector((1.0, 0.0, 0.0))
        normal = tangent.cross(reference).normalized()
        binormal = tangent.cross(normal).normalized()
        for side in range(sides):
            angle = math.tau * side / sides
            radial = normal * math.cos(angle) + binormal * math.sin(angle)
            verts.append(tuple(Vector(point) + radial * radii[index]))
    for index in range(count - 1):
        for side in range(sides):
            nxt = (side + 1) % sides
            a = index * sides + side
            b = index * sides + nxt
            c = (index + 1) * sides + side
            d = (index + 1) * sides + nxt
            faces.append((a, b, d, c))
    if cap:
        start_center = len(verts)
        verts.append(tuple(points[0]))
        end_center = len(verts)
        verts.append(tuple(points[-1]))
        for side in range(sides):
            nxt = (side + 1) % sides
            faces.append((start_center, nxt, side))
            a = (count - 1) * sides + side
            b = (count - 1) * sides + nxt
            faces.append((end_center, a, b))
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    if parent:
        obj.parent = parent
    obj.data.materials.append(mat)
    smooth(obj)
    return obj


def ring(name, center, major_radius, minor_radius, mat, parent=None, segments=52, sides=10):
    points = []
    for index in range(segments + 1):
        angle = math.tau * index / segments
        points.append((center[0] + math.cos(angle) * major_radius, center[1],
                       center[2] + math.sin(angle) * major_radius))
    return tube_mesh(name, points, [minor_radius] * len(points), mat, parent, sides, False)


def extruded_profile(name, profile, depth, mat, parent=None, bevel=0.0006):
    count = len(profile)
    verts = [(x, depth * 0.5, z) for x, z in profile] + [(x, -depth * 0.5, z) for x, z in profile]
    faces = [tuple(range(count)), tuple(reversed(range(count, count * 2)))]
    for index in range(count):
        nxt = (index + 1) % count
        faces.append((index, nxt, count + nxt, count + index))
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    if parent:
        obj.parent = parent
    obj.data.materials.append(mat)
    if bevel > 0.0:
        modifier = obj.modifiers.new("EdgeRadius", "BEVEL")
        modifier.width = bevel
        modifier.segments = 2
    return obj


def export_asset(filename):
    os.makedirs(OUT, exist_ok=True)
    objects = list(bpy.context.scene.objects)
    original_matrices = {obj: obj.matrix_world.copy() for obj in objects}
    for obj in objects:
        obj.matrix_world = UNITY_TO_BLENDER @ original_matrices[obj]
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(OUT, filename + ".fbx"),
        use_selection=True,
        object_types={"EMPTY", "MESH"},
        apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
    )


def add_grip_ridges(z_start, z_end, width, y, parent=None, count=12):
    for index in range(count):
        t = index / max(1, count - 1)
        z = z_start * (1.0 - t) + z_end * t
        beveled_box("GripRidge", (0.0, y, z), (width, 0.0008, 0.0011), dark_steel(), parent, 0.00025)


def build_scalpel():
    reset_scene()
    length = 0.155
    rear = length * 0.5
    tip = -length * 0.5
    handle_profile = [
        (-0.0086, rear), (0.0086, rear), (0.0100, 0.048), (0.0105, 0.012),
        (0.0092, -0.034), (0.0060, -0.050), (-0.0060, -0.050),
        (-0.0092, -0.034), (-0.0105, 0.012), (-0.0100, 0.048)
    ]
    extruded_profile("No3ScalpelHandle", handle_profile, 0.0044, steel(), bevel=0.00075)
    beveled_box("No3GripPanel", (0.0, 0.00238, 0.011),
                (0.0162, 0.00034, 0.078), dark_steel(), bevel=0.00055)
    for index in range(11):
        z = 0.044 - index * 0.0066
        angle = math.radians(26.0 if index % 2 == 0 else -26.0)
        beveled_box(f"No3GripMark_{index + 1:02d}", (0.0, 0.00263, z),
                    (0.0128, 0.00016, 0.00046), steel(), bevel=0.00010,
                    rotation=(0.0, angle, 0.0))

    mount_profile = [
        (-0.0060, -0.044), (0.0060, -0.044), (0.0050, -0.055),
        (0.0038, -0.060), (-0.0038, -0.060), (-0.0050, -0.055)
    ]
    extruded_profile("BladeMountShoulder", mount_profile, 0.0028, dark_steel(), bevel=0.00028)
    blade_profile = [
        (-0.0045, -0.047), (0.0044, -0.047), (0.0060, -0.052),
        (0.0068, -0.058), (0.0061, -0.064), (0.0045, -0.069),
        (0.0018, tip), (-0.0028, -0.075), (-0.0067, -0.071),
        (-0.0090, -0.065), (-0.0085, -0.057), (-0.0065, -0.050)
    ]
    extruded_profile("No10Blade", blade_profile, 0.00115, blade(), bevel=0.00018)
    spine = extruded_profile("No10BladeSpine", [
        (-0.0045, -0.047), (-0.0027, -0.047), (-0.0047, -0.070), (-0.0066, -0.070)
    ], 0.00032, dark_steel(), bevel=0.00008)
    spine.location.y = 0.00072
    tube_mesh("No10CuttingEdge", [
        (0.0064, -0.00068, -0.058), (0.0057, -0.00068, -0.064),
        (0.0042, -0.00068, -0.069), (0.0018, -0.00068, tip)
    ], [0.00024, 0.00023, 0.00020, 0.00012], blade(), sides=10, cap=True)
    beveled_box("BladeMountRail", (0.0, 0.00255, -0.045),
                (0.0034, 0.00055, 0.018), dark_steel(), bevel=0.00016)
    # A microscopic triangle preserves the authored transform through Unity's
    # FBX hierarchy optimization; runtime removes it from rendering/collider fit.
    marker("WorkingTip", (0.0018, 0.0, tip), preserve_transform=True)
    export_asset("scalpel")


def build_electrocautery_pencil():
    """Monopolar electrocautery pencil (surgery lecture). Same frame as the scalpel: tip at -Z, rear at +Z, length 0.155 m,
    so the CT splenectomy hand reuses the scalpel pencil grip. Original geometry; display only, no electrical model."""
    reset_scene()
    length = 0.155
    rear = length * 0.5
    tip = -length * 0.5
    housing = material("HF_CauteryHousing", (0.86, 0.87, 0.85), 0.0, 0.45)
    cut_button = material("HF_CauteryCut", (0.88, 0.70, 0.10), 0.0, 0.40)
    coag_button = material("HF_CauteryCoag", (0.12, 0.33, 0.72), 0.0, 0.40)
    cable = material("HF_CauteryCable", (0.80, 0.82, 0.80), 0.0, 0.55)
    zs = [rear, 0.060, 0.030, 0.000, -0.030, -0.046, -0.052]
    rs = [0.0048, 0.0058, 0.0062, 0.0062, 0.0058, 0.0040, 0.0030]
    tube_mesh("CauteryHousing", [(0.0, 0.0, z) for z in zs], rs, housing, sides=24, cap=True)
    tube_mesh("CauteryGripBand", [(0.0, 0.0, z) for z in (-0.020, -0.028, -0.040)], [0.0061, 0.0060, 0.0050], dark_steel(), sides=24, cap=False)
    beveled_box("CutButton", (0.0, 0.0062, 0.016), (0.0050, 0.0016, 0.0120), cut_button, bevel=0.0006)
    beveled_box("CoagButton", (0.0, 0.0062, 0.000), (0.0050, 0.0016, 0.0120), coag_button, bevel=0.0006)
    tube_mesh("ElectrodeCollet", [(0.0, 0.0, z) for z in (-0.052, -0.058)], [0.0024, 0.0016], dark_steel(), sides=16, cap=True)
    extruded_profile("BladeElectrode", [
        (-0.0011, -0.057), (0.0011, -0.057), (0.0011, -0.073), (0.0005, tip), (-0.0005, tip), (-0.0011, -0.073)
    ], 0.00045, blade(), bevel=0.00010)
    tube_mesh("CauteryCable", [(0.0, -0.0005, rear), (0.0, -0.0020, rear + 0.020), (0.0, -0.0070, rear + 0.045)],
              [0.0021, 0.0020, 0.0020], cable, sides=12, cap=True)
    marker("WorkingTip", (0.0, 0.0, tip), preserve_transform=True)
    export_asset("electrocautery_pencil")


def build_adson():
    reset_scene()
    length = 0.121
    rear = length * 0.5
    tip = -length * 0.5
    jaw_a = marker("JawB", (-0.0082, 0.0, rear - 0.006))
    jaw_b = marker("JawA", (0.0082, 0.0, rear - 0.006))
    for sign, jaw in ((-1.0, jaw_a), (1.0, jaw_b)):
        points = [
            (0.0, 0.0, 0.0),
            (sign * 0.0020, 0.0004, -0.030),
            (sign * 0.0058, 0.0003, -0.078),
            (sign * 0.0068, 0.0, tip - (rear - 0.006)),
        ]
        tube_mesh("AdsonSpringArm", points, [0.0048, 0.0044, 0.0026, 0.0014], steel(), jaw, 12)
        for ridge in range(11):
            z = -0.022 - ridge * 0.0032
            beveled_box("ThumbSerration", (sign * 0.0010, 0.0041, z), (0.0065, 0.00055, 0.0010),
                        dark_steel(), jaw, 0.00015)
        for tooth in range(7):
            x = sign * (0.0010 + tooth * 0.00023)
            beveled_box("AdsonBrownTooth", (x, 0.0006, tip - (rear - 0.006)),
                        (0.00018, 0.0011, 0.0018), dark_steel(), jaw, 0.00008)
    bridge_points = [(-0.0082, 0.0, rear - 0.006), (-0.004, 0.0, rear), (0.004, 0.0, rear), (0.0082, 0.0, rear - 0.006)]
    tube_mesh("AdsonSpringBridge", bridge_points, [0.0046] * len(bridge_points), steel(), sides=12)
    marker("WorkingTip", (0.0, 0.0, tip))
    export_asset("tissue_forceps")


def add_half_handle(parent, sign, length, gold_ring=False):
    rear = length * 0.5
    ring_radius = 0.0128
    ring_center = (sign * 0.0175, 0.0, rear - ring_radius)
    ring("FingerRing", ring_center, ring_radius, 0.0025, carbide() if gold_ring else steel(), parent)
    points = [
        (sign * 0.0175, 0.0, rear - ring_radius * 1.9),
        (sign * 0.014, 0.0, 0.036),
        (sign * 0.006, 0.0, 0.006),
    ]
    tube_mesh("HandleShank", points, [0.0031, 0.0028, 0.0023], steel(), parent, 12)


def build_ring_instrument(filename, length, kind):
    reset_scene()
    left = marker("JawB", (0.0, 0.0, 0.004))
    right = marker("JawA", (0.0, 0.0, 0.004))
    gold = kind == "needle_driver"
    add_half_handle(left, -1.0, length, gold)
    add_half_handle(right, 1.0, length, gold)
    tip_z = -length * 0.5
    jaw_length = abs(tip_z - 0.004)

    if kind == "mayo_scissors":
        for sign, parent in ((-1.0, left), (1.0, right)):
            center = sign * 0.0026
            half_width = 0.0021
            profile = [
                (center - half_width, 0.002), (center + half_width, 0.002),
                (center + half_width * 0.82, tip_z + 0.010), (center, tip_z),
                (center - half_width * 0.78, tip_z + 0.005),
            ]
            extruded_profile("StraightMayoBlade", profile, 0.0022, blade(), parent, 0.00035)
            ellipsoid("BluntBladeTip", (center, 0.0, tip_z + 0.001), (0.0024, 0.0013, 0.0032), blade(), parent, 24, 12)
            edge_points = [(center - sign * half_width * 0.68, 0.0013, -0.012),
                           (center - sign * half_width * 0.68, 0.0013, tip_z + 0.006)]
            tube_mesh("MayoCuttingEdge", edge_points, [0.00018, 0.00012], dark_steel(), parent, 6, False)
    elif kind == "vessel_sealer":
        # Open bipolar vessel sealer (original geometry): broad insulated jaws with steel seal electrodes.
        insulation = material("HF_SealerInsulation", (0.10, 0.22, 0.42), 0.0, 0.40)
        for sign, parent in ((-1.0, left), (1.0, right)):
            center = sign * 0.0030
            profile = [
                (center - 0.0028, 0.000), (center + 0.0028, 0.000),
                (center + 0.0024, tip_z + 0.008), (center + 0.0012, tip_z),
                (center - 0.0012, tip_z), (center - 0.0024, tip_z + 0.008),
            ]
            extruded_profile("SealerJaw", profile, 0.0034, insulation, parent, 0.0006)
            extruded_profile("SealerElectrode", [
                (center - 0.0010, -0.006), (center + 0.0010, -0.006),
                (center + 0.0008, tip_z + 0.006), (center - 0.0008, tip_z + 0.006),
            ], 0.0036, steel(), parent, 0.0002)
        beveled_box("SealerHousing", (0.0, 0.0, 0.026), (0.0120, 0.0060, 0.030), insulation, bevel=0.0015)
        tube_mesh("SealerCable", [(0.0, -0.0030, 0.040), (0.0, -0.0080, 0.060), (0.0, -0.0150, 0.085)],
                  [0.0022, 0.0021, 0.0021], material("HF_CauteryCable", (0.80, 0.82, 0.80), 0.0, 0.55), sides=12, cap=True)
    else:
        for sign, parent in ((-1.0, left), (1.0, right)):
            curve = kind == "hemostat"
            points = []
            for index in range(28):
                t = index / 27.0
                x = sign * (0.0042 + (0.0020 if curve else 0.0005) * t * t)
                y = (0.0028 if curve else 0.0010) * math.sin(t * math.pi * 0.72)
                z = 0.0 * (1.0 - t) + (tip_z - 0.004) * t
                points.append((x, y, z))
            start_radius = 0.0040 if kind == "needle_driver" else 0.0035
            end_radius = 0.0024 if kind == "needle_driver" else 0.0018
            radii = [start_radius * (1.0 - i / 27.0) + end_radius * (i / 27.0) for i in range(28)]
            tube_mesh("CarmaltJaw" if curve else "MayoHegarJaw", points, radii, steel(), parent, 14)
            if kind == "hemostat":
                for groove in (-1, 0, 1):
                    groove_points = []
                    for index in range(16):
                        t = 0.18 + index / 15.0 * 0.68
                        groove_points.append((sign * (0.0043 + groove * 0.00065 + 0.0020 * t * t),
                                              0.0030, (tip_z - 0.004) * t))
                    tube_mesh("LongitudinalSerration", groove_points, [0.00018] * len(groove_points), dark_steel(), parent, 6, False)
                for serration in range(5):
                    t = 0.82 + serration * 0.034
                    beveled_box("CrossSerratedTip", (sign * 0.0061, 0.0027, (tip_z - 0.004) * t),
                                (0.0030, 0.00045, 0.00038), dark_steel(), parent, 0.00008)
            else:
                for serration in range(9):
                    t = 0.48 + serration * 0.052
                    beveled_box("CrossSerration", (sign * 0.0045, 0.0030, (tip_z - 0.004) * t),
                                (0.0030, 0.00045, 0.00034), carbide(), parent, 0.00008)
                groove_points = [(sign * 0.0045, 0.0032, (tip_z - 0.004) * t) for t in (0.48, 0.72, 0.95)]
                tube_mesh("CentralJawGroove", groove_points, [0.00020] * len(groove_points), dark_steel(), parent, 6, False)

    ellipsoid("BoxLock", (0.0, 0.0, 0.004), (0.0080, 0.0032, 0.0080), steel(), segments=32, rings=16)
    ellipsoid("BoxLockScrew", (0.0, 0.0034, 0.004), (0.0043, 0.0012, 0.0043), dark_steel(), segments=24, rings=12)
    marker("WorkingTip", (0.0, 0.0, tip_z))
    export_asset(filename)


def main():
    requested = "all"
    script_args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for argument in script_args:
        if argument.startswith("--asset="):
            requested = argument.split("=", 1)[1].strip().lower()
    for argument in script_args:
        if argument.startswith("--out="):
            global OUT
            OUT = os.path.abspath(argument.split("=", 1)[1])
    if requested == "vessel_sealer":
        build_ring_instrument("vessel_sealer", 0.159, "vessel_sealer")
        print("VetLab vessel sealer asset generated.")
        return
    if requested == "electrocautery_pencil":
        build_electrocautery_pencil()
        print("VetLab electrocautery pencil asset generated.")
        return
    if requested == "scalpel":
        build_scalpel()
        print("VetLab high-fidelity scalpel asset generated.")
        return
    if requested != "all":
        raise ValueError(f"Unsupported instrument asset selection: {requested}")
    build_scalpel()
    build_adson()
    build_ring_instrument("hemostat", 0.159, "hemostat")
    build_ring_instrument("mayo_scissors", 0.171, "mayo_scissors")
    build_ring_instrument("needle_driver", 0.140, "needle_driver")
    print("VetLab high-fidelity instrument assets generated.")


if __name__ == "__main__":
    main()
