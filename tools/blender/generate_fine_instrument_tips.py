"""Finer working ends for the CT splenectomy instruments (#225, user feedback 2026-12-23).

blender -b --factory-startup -P generate_fine_instrument_tips.py -- --out=<ProcedureTools folder>

Original geometry. Handles, rings, box lock, overall length and working-tip position come unchanged from
generate_hero_instrument_assets.py, because the hand grips and the contact checks are registered to them.
Tooth pitch, groove depth and edge radii are display choices, not measurements of a product.
"""
import bmesh
import bpy
import math
import os
import sys

from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import generate_hero_instrument_assets as hero

MM = 0.001
PIVOT = 0.004  # jaw parents sit at z = 4 mm in every ring-handled instrument
CLOSE = math.tan(math.radians(3.3))  # hilar.clamp_close: placed clamps turn each jaw by this much, so the faces meet


def curve(stations, d):
    """Catmull-Rom through (distance, value...) stations, flat at the ends."""
    n = len(stations)
    if d <= stations[0][0]:
        return stations[0][1:]
    if d >= stations[-1][0]:
        return stations[-1][1:]
    i = max(k for k in range(n - 1) if stations[k][0] <= d)
    a, b = stations[i], stations[i + 1]
    p, q = stations[max(i - 1, 0)], stations[min(i + 2, n - 1)]
    h = b[0] - a[0]
    t = (d - a[0]) / h
    out = []
    for k in range(1, len(a)):
        ma = (b[k] - p[k]) / (b[0] - p[0]) * h
        mb = (q[k] - a[k]) / (q[0] - a[0]) * h
        out.append((2 * t**3 - 3 * t**2 + 1) * a[k] + (t**3 - 2 * t**2 + t) * ma + (3 * t**2 - 2 * t**3) * b[k] + (t**3 - t**2) * mb)
    return out


def loft(name, rings, mat, parent, flat_spans=0):
    """Closed skin over equal-sized rings. The first flat_spans strips of each ring are flat shaded behind a sharp edge."""
    n = len(rings[0])
    verts = [p for r in rings for p in r]
    faces, flat = [], []
    for i in range(len(rings) - 1):
        for k in range(n):
            j = (k + 1) % n
            faces.append((i * n + k, i * n + j, (i + 1) * n + j, (i + 1) * n + k))
            flat.append(k < flat_spans)
    for i in (0, len(rings) - 1):
        c = len(verts)
        verts.append(tuple(sum(p[a] for p in rings[i]) / n for a in range(3)))
        for k in range(n):
            faces.append((c, i * n + k, i * n + (k + 1) % n))
            flat.append(False)
    mesh = bpy.data.meshes.new(name + "Mesh")
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    for polygon, is_flat in zip(mesh.polygons, flat):
        polygon.use_smooth = not is_flat
    bm = bmesh.new()
    bm.from_mesh(mesh)
    for edge in bm.edges:
        if len({f.smooth for f in edge.link_faces}) > 1:
            edge.smooth = False
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    if parent:
        obj.parent = parent
    obj.data.materials.append(mat)
    return obj


def tip_scale(d, length, radius):
    """1 along the jaw, then a quarter circle down to a small blunt end."""
    s = (d - (length - radius)) / radius
    return 1.0 if s <= 0 else math.sqrt(max(0.0, 1 - min(s, 0.97) ** 2))


def stations(length, radius, plain, teeth=None):
    """Distances from the pivot: coarse along the plain jaw, two per tooth in the toothed zone, dense on the round end."""
    end = length - radius
    ds = []
    start = teeth[0] if teeth else end
    ds += [start * k / plain for k in range(plain)]
    if teeth:
        count = max(1, round((end - start) / teeth[1]))
        ds += [start + (end - start) * k / (2 * count) for k in range(2 * count)]
    ds += [end + radius * math.sin(math.radians(a)) for a in (0, 22, 42, 60)] + [length]
    return ds


def half_round(sign, face, y, thick, half, lines, tooth, inner=9, outer=9):
    """Half-round jaw section: grooved flat face towards the other jaw, small chamfer, round back."""
    pts = []
    for k in range(inner):
        v = -0.84 + 1.68 * k / (inner - 1)
        pts.append((sign * (face + tooth + (lines if k % 2 else 0.0)), y + half * v))
    for k in range(outer):
        a = math.radians(90 - 180 * k / (outer - 1))
        pts.append((sign * (face + thick * (0.16 + 0.84 * math.cos(a))), y + half * math.sin(a)))
    return pts


def jaw(name, sign, parent, mat, length, radius, face, y, thick, half, lines=None, teeth=None, plain=10, inner=9, first=0.0, z0=0.0):
    rings = []
    # The teeth of the two jaws sit half a pitch apart, so a crest meets a groove when they close.
    ds = stations(length, radius, plain, teeth)
    for i, d in enumerate(ds):
        s = tip_scale(d, length, radius)
        t = d / length
        in_teeth = teeth is not None and teeth[0] <= d < length - radius
        groove = lines[1] * MM * s if lines and lines[0] <= d and not in_teeth and s == 1.0 else 0.0
        tooth = teeth[2] * MM * ((i + (sign > 0)) % 2) if in_teeth else 0.0
        rings.append([(px, py, z0 - first - d) for px, py in half_round(sign, face(first + d), y(t), thick(t) * s, half(t) * s, groove, tooth, inner)])
    return loft(name, rings, mat, parent, inner - 1)


def ends(a, b, power=1.0):
    return lambda t: (a + (b - a) * t ** power) * MM


def ring_base(length, gold=False):
    hero.reset_scene()
    left = hero.marker("JawB", (0.0, 0.0, PIVOT))
    right = hero.marker("JawA", (0.0, 0.0, PIVOT))
    hero.add_half_handle(left, -1.0, length, gold)
    hero.add_half_handle(right, 1.0, length, gold)
    for sign, parent in ((-1.0, left), (1.0, right)):  # closed rings: hero.ring() shows a gap where its ends meet (N130)
        for old in [child for child in parent.children if child.name.startswith("FingerRing")]:
            bpy.data.objects.remove(old)
        finger_ring((sign * 0.0175, 0.0, length * 0.5 - 0.0128), 0.0128, 0.0025, hero.carbide() if gold else hero.steel(), parent)
    return ((-1.0, left), (1.0, right)), length * 0.5 + PIVOT


def finger_ring(center, major, minor, mat, parent, segments=52, sides=12):
    """A closed torus. hero.ring() is a bent tube whose two ends meet at a small angle, and the cloth showed through that gap (N130)."""
    verts, faces = [], []
    for i in range(segments):
        a = math.tau * i / segments
        for k in range(sides):
            b = math.tau * k / sides
            r = major + minor * math.cos(b)
            verts.append((center[0] + math.cos(a) * r, center[1] + minor * math.sin(b), center[2] + math.sin(a) * r))
            i2, k2 = (i + 1) % segments, (k + 1) % sides
            faces.append((i * sides + k, i * sides + k2, i2 * sides + k2, i2 * sides + k))
    mesh = bpy.data.meshes.new("FingerRingMesh")
    mesh.from_pydata(verts, [], faces)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()
    for polygon in mesh.polygons:
        polygon.use_smooth = True
    obj = bpy.data.objects.new("FingerRing", mesh)
    bpy.context.collection.objects.link(obj)
    obj.parent = parent
    obj.data.materials.append(mat)
    return obj


def lock_shoulder(sign, parent, lock_z, zs, xs):
    """The half of the box lock that runs on into its shank: flat with the lock at one end, round like the shank at the other. zs, xs: the course
    of the shank in mm from the lock. Without it two round pipes stood in the end of a box (N919). A part of its own: the ring grip is fitted to the
    bounds of BoxLock and to the sections of HandleShank, so those stay as they are. Sizes are display choices, not measurements of a product."""
    def between(z, table):
        for (z0, *a), (z1, *b) in zip(table, table[1:]):
            if z <= z1:
                k = (z - z0) / (z1 - z0)
                return [p + (q - p) * k for p, q in zip(a, b)]
        return list(table[-1][1:])
    course = list(zip(zs, xs, (2.2, 2.4, 2.7)))
    rings, first, last = [], 4.0, 34.0
    for z in range(int(first), int(last) + 1):
        k = (z - first) / (last - first); k = k * k * (3.0 - 2.0 * k)  # share of the way from the section of the lock to that of the shank
        x, r = between(max(z, zs[0]), course)
        r += 0.26 * min((last - z) / 8.0, 1.0) - 0.16  # a skin over the shank that sinks into it at its end
        a, b = x + r, 4.45
        outer = (a + b + math.sqrt((a - b) ** 2 + 0.8)) / 2 if z > zs[0] - 2 else b  # a round turn from the side of the lock to the shank
        outer = b + (outer - b) * min(max((z - zs[0] + 2) / 3.0, 0.0), 1.0)
        c = min(max((z - 13.0) / 12.0, 0.0), 1.0); c = c * c * (3.0 - 2.0 * c)
        inner = 0.1 + max(x - r - 0.1, 0.0) * c
        sunk = max(1.0 - (z - first) / 6.0, 0.0)  # its beginning lies hidden in the lock
        outer -= 0.5 * sunk
        half, middle, thick = (outer - inner) / 2, (outer + inner) / 2, 3.34 + (r - 3.34) * k - 0.4 * sunk
        p = 0.45 + 0.55 * k
        rings.append([(sign * (middle + half * math.copysign(abs(math.cos(v)) ** p, math.cos(v))) * MM,
                       sign * thick * math.copysign(abs(math.sin(v)) ** p, math.sin(v)) * MM, lock_z - 2 * PIVOT + z * MM)
                      for v in (math.radians(d) for d in range(0, 360, 12))])
    loft("LockShoulder", rings, hero.steel(), parent)


def locking_handles(length, lock_z=PIVOT, gold=False):
    """Finger rings as in the older file; shanks that run into a long flat box lock at lock_z, and the two ratchet arms between them.

    Pattern: the hemostat and Mayo-Hegar needle holder drawings in the surgery lecture's instrument lecture (24:36, 15:50). Sizes are display choices, not measurements of a product.
    """
    hero.reset_scene()
    radius = 12.8 * MM
    ring_z = length * 0.5 - radius
    foot, top = lock_z + 4.0 * MM, ring_z - 11.5 * MM  # ends of the shanks, seen from the jaw parents
    def along(t):
        return foot + (top - foot) * t
    # Thicker than the jaws right to its end: where it tapered below them they came through it as points (N434).
    lock = [(-7.5, 4.4, 3.2), (-7.0, 4.6, 3.4), (4.0, 4.6, 3.4), (10.0, 4.55, 3.36), (12.5, 4.4, 3.2), (14.3, 4.0, 2.85), (15.5, 3.45, 2.4), (16.2, 2.8, 1.9), (16.5, 2.0, 1.3)]  # round towards the shanks: a flat end flashed white
    sides = []
    for sign, name in ((-1.0, "JawB"), (1.0, "JawA")):
        parent = hero.marker(name, (0.0, 0.0, PIVOT))
        sides.append((sign, parent))
        finger_ring((sign * 0.0175, 0.0, ring_z), radius, 0.0025, hero.carbide() if gold else hero.steel(), parent)
        course = ((17.5, 1.0), (17.35, 0.975), (17.0, 0.945), (16.5, 0.91), (13.4, 0.678), (6.4, 0.254), (2.2, 0.0))
        hero.tube_mesh("HandleShank", [(sign * x * MM, 0.0, along(t)) for x, t in course],
                       [0.0017, 0.0025, 0.0029, 0.0030, 0.0027, 0.0024, 0.0022], hero.steel(), parent, 16)
        lock_shoulder(sign, parent, lock_z, [(along(t) - lock_z + 2 * PIVOT) / MM for _, t in course[:3:-1]], [x for x, _ in course[:3:-1]])
        # The arms pass each other in the flat plane of the instrument; their teeth face each other.
        rings = []
        reach, teeth, pitch = 19.3, 4, 1.7
        profile = [(0.0, 0.0)]
        for k in range(teeth):
            start = reach - (teeth - k) * pitch
            profile += [(start, 0.0), (start + 0.25, 0.75), (start + pitch - 0.05, 0.0)]
        profile.append((reach, 0.55))
        for d, cut in profile:
            t = d / reach
            half = 2.3 - 0.8 * t
            face, back = 0.15 + cut, 2.5
            z = along(0.784) / MM + 1.2 * t
            x = 15.2 - d
            # Only a narrow strip with the teeth is flat. Flat backs and faces threw the lamp back as white plates (N131).
            slope = min(face + 0.7, 1.1)
            arc = [math.radians(a) for a in range(0, 181, 20)]
            rings.append([(sign * x * MM, sign * y * MM, (z + w) * MM) for y, w in
                          [(slope, -half), (face, -0.15 * half), (face, 0.15 * half), (slope, half)] + [(0.9 + (back - 0.9) * math.sin(a), half * math.cos(a)) for a in arc]])
        loft("RatchetArm", rings, hero.steel(), parent, 3)
    # Rounded flat section, one piece; two slanting grooves show where the inner arm passes through the outer one.
    outline = [math.radians(a) for a in range(0, 360, 12)]
    def corner(v, p):
        return math.copysign(abs(v) ** p, v)
    loft("BoxLock", [[(half * corner(math.cos(a), 0.45) * MM, thick * corner(math.sin(a), 0.45) * MM, lock_z - PIVOT + z * MM) for a in outline]
                     for z, half, thick in lock], hero.steel(), None)
    def section(z):
        """Half width and half thickness of the lock at z along it."""
        for (z0, half0, thick0), (z1, half1, thick1) in zip(lock, lock[1:]):
            if z0 <= z <= z1:
                k = (z - z0) / (z1 - z0)
                return half0 + (half1 - half0) * k, thick0 + (thick1 - thick0) * k
        raise ValueError("seam outside the lock")
    # Each seam runs right round the lock over the same corners as its skin and stands 0.08 mm out of it. A short line in the middle of
    # the face read as a scratch (N655); a straight rod floated over the rounded edges (N434), and off the corners the facets broke it into dots.
    for z in (-3.5, 10.5):
        loop = []
        for a in outline:
            x = 4.6 * corner(math.cos(a), 0.45)
            half, thick = section(z + 1.5 * x / 3.6)
            loop.append((half * corner(math.cos(a), 0.45), thick * corner(math.sin(a), 0.45), z + 1.5 * x / 3.6))
        line = []
        for (x0, y0, _), (x, y, w), (x1, y1, _) in zip(loop[-1:] + loop, loop, loop[1:] + loop[:1]):
            n = math.hypot(x1 - x0, y1 - y0)
            line.append(((x - 0.12 * (y1 - y0) / n) * MM, (y + 0.12 * (x1 - x0) / n) * MM, lock_z - PIVOT + w * MM))
        hero.tube_mesh("BoxLockSeam", line + line[:1], [0.0002] * (len(line) + 1), hero.dark_steel(), None, 6)
    for y in (3.32, -3.32):
        hero.ellipsoid("BoxLockScrew", (0.0, y * MM, lock_z), (0.0016, 0.0003, 0.0016), hero.dark_steel(), segments=20, rings=8)
    return sides, length * 0.5 + lock_z


def ring_finish(filename, length, lock=True):
    if lock:
        hero.ellipsoid("BoxLock", (0.0, 0.0, PIVOT), (0.0080, 0.0032, 0.0080), hero.steel(), segments=32, rings=16)
        hero.ellipsoid("BoxLockScrew", (0.0, 0.0034, PIVOT), (0.0043, 0.0012, 0.0043), hero.dark_steel(), segments=24, rings=12)
    bpy.context.view_layer.update()  # the export reads world matrices: without this the jaws lose the 4 mm of their parents
    hero.marker("WorkingTip", (0.0, 0.0, -length * 0.5))
    hero.export_asset(filename)


def hemostat():
    # Curved Carmalt pattern: lengthwise grooves, cross teeth at the end. The bow comes back to the working tip.
    sides, jaw_length = locking_handles(0.159)
    def out_of_lock(t):  # the bow starts outside the lock, else the jaws broke through its face; from a third of the length on it is the full bow
        k = min(max((t - 0.13) / 0.2, 0.0), 1.0)
        return k * k * (3.0 - 2.0 * k)
    for sign, parent in sides:
        jaw("CarmaltJaw", sign, parent, hero.steel(), jaw_length, 1.7 * MM,
            face=lambda d: 0.1 * MM + d * CLOSE, y=lambda t: 2.8 * MM * math.sin(math.pi * t) * out_of_lock(t),
            thick=ends(4.2, 1.7), half=ends(3.2, 1.5),
            lines=(0.012, 0.28), teeth=(jaw_length - 0.0140, 0.70 * MM, 0.20))
    ring_finish("hemostat", 0.159, lock=False)


def needle_driver():
    # Mayo-Hegar pattern: short stout jaws closed on the needle (needle.diameter 0.8 mm), cross teeth with a centre groove, the lock near them.
    lock_z = -30.0 * MM
    sides, jaw_length = locking_handles(0.140, lock_z, True)
    for sign, parent in sides:
        jaw("MayoHegarJaw", sign, parent, hero.steel(), jaw_length, 1.6 * MM,
            face=lambda d: 0.35 * MM, y=lambda t: 0.0,
            thick=lambda t: min(4.6 - 2.5 * t, 4.15) * MM, half=ends(3.2, 1.7),  # no wider than the lock at its root (N434)
            teeth=(jaw_length - 0.0200, 0.70 * MM, 0.20), inner=5, z0=lock_z - PIVOT)
    ring_finish("needle_driver", 0.140, lock=False)


def flat_joint(sides, mat, length, front):
    """The two halves of a scissor joint: each shank widens, passes the other half flat and runs on into its blade.

    Pattern: the Mayo scissor drawing in the surgery lecture's instrument lecture (v07, 9:48-12:21). Sizes are display choices, not measurements of a product.
    Finger rings, shanks and the bounds of BoxLock stay as they were, because the ring grip is fitted to them: this skin lies 0.15 mm over the shank up to its ring.
    """
    top = length * 500 - 12.8 * 1.9  # end of the shank in hero.add_half_handle, mm
    # along the instrument from the pivot; middle across, half width, inner face, thickness (mm)
    def shank(z, over=0.15):
        """Middle and radius of the shank tube of hero.add_half_handle at z, plus the thickness of this skin."""
        (x0, a, r0), (x1, b, r1) = ((6.0, 6.0, 2.3), (14.0, 36.0, 2.8)) if z < 36.0 else ((14.0, 36.0, 2.8), (17.5, top, 3.1))
        k = (z - a) / (b - a)
        r = r0 + (r1 - r0) * k + over
        return (z, x0 + (x1 - x0) * k, r, -r, 2 * r)
    half = front + [(0.0, 0.8, 4.6, 0.05, 2.95), (3.0, 2.0, 4.5, 0.05, 2.95), (5.4, 5.75, 3.0, -2.45, 5.1)] + [shank(z) for z in (8.0, 12.0, 18.0, 24.0, 30.0, 34.0, 38.0, 44.0, 50.0)] + [shank(top - 1.0), shank(top, -0.1)]
    outline = [math.radians(a) for a in range(0, 360, 12)]
    def corner(v, p):
        return math.copysign(abs(v) ** p, v)
    z0 = front[0][0]
    zs = [z0 + (20.0 - z0) * k / 48 for k in range(49)] + [20.0 + (top - 20.0) * k / 24 for k in range(1, 25)]
    for sign, parent in sides:
        rings = []
        for z in zs:
            x, w, inner, thick = curve(half, z)
            p = 0.5 + 0.5 * min(max((z - 4.0) / 10.0, 0.0), 1.0)  # flat at the joint, round where it meets the shank
            rings.append([(sign * (x + w * corner(math.cos(a), p)) * MM, sign * (inner + thick * 0.5 * (1 + corner(math.sin(a), p))) * MM, z * MM) for a in outline])
        loft("JointHalf", rings, mat, parent)


def flat_screw(mat):
    """A low screw head on one face, its riveted end on the other. Two specks keep the bounds of the old round joint for the ring grip."""
    parts = []
    for y in (1.0, -1.0):
        rings = [[(r * math.cos(a) * MM, y * h * MM, PIVOT + r * math.sin(a) * MM) for a in (math.tau * k / 32 for k in range(32))]
                 for r, h in ((2.5, 2.6), (2.5, 3.02), (2.3, 3.2), (0.8, 3.24))]
        parts.append(loft("BoxLock", rings, mat, None))
    specks = bpy.data.meshes.new("SpeckMesh")
    specks.from_pydata([(c * (8.0 * MM - i * (a == 0) * 1e-5), c * (3.2 * MM - i * (a == 1) * 1e-5), PIVOT + c * 8.0 * MM) for c in (-1, 1) for i, a in ((0, 0), (1, 0), (1, 1))], [], [(0, 1, 2), (3, 4, 5)])
    parts.append(bpy.data.objects.new("Speck", specks))
    bpy.context.collection.objects.link(parts[-1])
    parts[-1].data.materials.append(mat)
    bpy.ops.object.select_all(action="DESELECT")
    for part in parts:
        part.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    parts[0].name = "BoxLock"
    hero.beveled_box("BoxLockSeam", (0.0, 3.2 * MM, PIVOT), (4.3 * MM, 0.16 * MM, 0.6 * MM), hero.dark_steel(), bevel=0.00003, rotation=(0.0, 0.5, 0.0))


def mayo_scissors():
    # Two blades that pass each other on the shear plane y = 0, slightly open, with blunt rounded ends.
    sides, length = ring_base(0.171)
    # Section from the back (u = 1) over the slightly hollow shear face to the cutting edge (u = 0), up the ground bevel, then over the
    # rounded outer face to the back again. The first three strips are flat facets, so the edge and the hollow catch the light.
    outline = [(1.0, 0.0), (0.32, 0.12), (0.0, 0.0), (0.17, 0.46), (0.28, 0.72), (0.42, 0.91), (0.58, 1.0), (0.74, 0.95), (0.88, 0.72), (0.97, 0.36)]
    for sign, parent in sides:
        rings = []
        for d in stations(length, 3.0 * MM, 12):
            t, s = d / length, tip_scale(d, length, 3.0 * MM)
            width, back, edge = (8.2 - 4.4 * t) * MM, (2.6 - 1.1 * t) * MM, (-3.0 + 4.0 * t) * MM
            rings.append([(sign * (edge + width * (0.35 + (u - 0.35) * s)), sign * (0.05 * MM + back * v * (0.35 + 0.65 * s)), -d) for u, v in outline])
        loft("StraightMayoBlade", rings, hero.blade(), parent, 3)
    flat_joint(sides, hero.steel(), 0.171, [(-8.6, 1.3, 4.15, 0.12, 2.5), (-8.0, 1.3, 4.3, 0.05, 2.8)])
    flat_screw(hero.steel())
    ring_finish("mayo_scissors", 0.171, lock=False)


def vessel_sealer():
    # Forceps for open surgery: a pale two-part shell over steel shanks, dark insulated jaws with a steel plate on each inner face, one button.
    # Own shape, no maker's product.
    sides, length = ring_base(0.159)
    dark = hero.material("HF_SealerInsulation", (0.030, 0.042, 0.055), 0.0, 0.40)
    shell = hero.material("HF_SealerShell", (0.30, 0.32, 0.33), 0.0, 0.40)
    button = hero.material("HF_SealerButton", (0.05, 0.16, 0.30), 0.0, 0.40)
    for sign, parent in sides:
        jaw("SealerJaw", sign, parent, dark, length, 2.4 * MM, face=lambda d: 1.0 * MM, y=lambda t: 0.0,
            thick=ends(4.8, 2.7), half=ends(2.4, 1.9), inner=3)
        jaw("SealerElectrode", sign, parent, hero.steel(), length - 0.0112, 1.4 * MM, face=lambda d: 0.3 * MM, y=lambda t: 0.0,
            thick=ends(1.6, 1.6), half=ends(1.7, 1.4), inner=3, first=0.0100)
        for child in parent.children:
            if child.name.startswith(("FingerRing", "HandleShank")):
                child.data.materials.clear()
                child.data.materials.append(shell)
    flat_joint(sides, shell, 0.159, [(-9.0, 0.8, 3.9, 0.1, 2.2), (-8.2, 0.8, 4.4, 0.05, 2.8)])
    flat_screw(hero.steel())
    # Housing between the shanks: narrow at the joint, full in the middle, round at the cable.
    outline = [math.radians(a) for a in range(0, 360, 10)]
    def corner(v):
        return math.copysign(abs(v) ** 0.55, v)
    body = [(6.0, 3.0, 2.2), (9.0, 4.0, 2.9), (15.0, 5.4, 3.5), (24.0, 6.6, 3.8), (34.0, 6.4, 3.7), (41.0, 5.2, 3.4), (44.5, 3.6, 2.9), (45.5, 2.6, 2.3)]
    def section(z, grow=0.0):
        w, h = curve(body, z)
        return [((w + grow) * corner(math.cos(a)) * MM, (h + grow) * corner(math.sin(a)) * MM, z * MM) for a in outline]
    loft("SealerHousing", [section(6.0 + 39.5 * k / 48) for k in range(49)], shell, None)
    # The two parts of the shell meet in a fine gap round the housing.
    for sign in (-1.0, 1.0):
        line = [(sign * (curve(body, z)[0] - 0.06) * MM, 0.0, z * MM) for z in (9.0 + 35.0 * k / 30 for k in range(31))]
        hero.tube_mesh("BoxLockSeam", line, [0.00016] * len(line), hero.dark_steel(), None, 6)
    # Oval button in a dark rim; three ribs behind it for the thumb.
    def oval(name, z, a, b, low, high, mat):
        rings = [[(b * f * math.cos(t) * MM, y * MM, (z + a * f * math.sin(t)) * MM) for t in outline] for f, y in ((1.0, low), (1.0, high - 0.25), (0.9, high), (0.45, high + 0.05))]
        loft(name, rings, mat, None)
    oval("SealerButtonRim", 20.0, 6.0, 3.6, 3.0, 3.95, dark)
    oval("SealerButton", 20.0, 5.0, 2.7, 3.0, 4.5, button)
    for z in (30.0, 32.2, 34.4):
        hero.tube_mesh("SealerRib", [(x * MM, (3.72 - 0.012 * x * x) * MM, z * MM) for x in (-3.6 + 0.6 * k for k in range(13))], [0.00035] * 13, dark, None, 8)
    hero.tube_mesh("SealerCableBoot", [(0.0, -0.0004, 0.0445), (0.0, -0.0012, 0.0490), (0.0, -0.0030, 0.0545)], [0.0030, 0.0027, 0.0023], dark, sides=16, cap=True)
    hero.tube_mesh("SealerCable", [(0.0, -0.0030, 0.050), (0.0, -0.0080, 0.062), (0.0, -0.0150, 0.085)],
                   [0.0021, 0.0021, 0.0021], hero.material("HF_CauteryCable", (0.80, 0.82, 0.80), 0.0, 0.55), sides=12, cap=True)
    ring_finish("vessel_sealer", 0.159, lock=False)


def tissue_forceps():
    # Brown-Adson pattern: two thin flat arms joined at the rear, broad where the fingers press, closing to fine toothed ends.
    # Tip and rear end stay where they were, because the hand is placed from those two points.
    hero.reset_scene()
    length = 0.121
    root = length * 0.5 - 0.006
    back = 0.0101  # the arms start this far behind their parent, at the rear end of the older model
    reach = root + length * 0.5 + back
    #        distance  centre x  half x  half y  (mm, x in the instrument frame)
    # Widest where the finger pads press: 72 mm from the rear, 8.8 mm from the shaft (logged by -surgeryGripShot).
    shape = [(0.0, 0.8, 0.8, 2.2), (0.004, 0.9, 0.9, 3.0), (0.020, 2.5, 0.95, 3.7), (0.045, 6.1, 0.95, 4.4), (0.062, 7.6, 0.95, 4.5),
             (0.072, 7.75, 0.95, 4.4), (0.084, 6.9, 0.95, 3.5), (0.098, 4.3, 0.90, 2.0), (0.111, 2.2, 0.85, 1.3), (reach, 1.25, 0.80, 1.05)]
    teeth, ridges, sides, end = reach - 0.0062, (0.056, 0.084, 0.0014), 16, 1.0 * MM
    ds = [ridges[0] * k / 14 for k in range(14)]
    count = round((ridges[1] - ridges[0]) / ridges[2])
    ds += [ridges[0] + (ridges[1] - ridges[0]) * k / (2 * count) for k in range(2 * count)]
    ds += [ridges[1] + (teeth - ridges[1]) * k / 10 for k in range(10)]
    ds += stations(reach, end, 1, (teeth, 0.70 * MM))[1:]
    for sign, name in ((-1.0, "JawB"), (1.0, "JawA")):
        parent = hero.marker(name, (sign * 0.0082, 0.0, root))
        rings = []
        for i, d in enumerate(ds):
            cx, rx, ry = curve(shape, d)
            s = tip_scale(d, reach, end)
            on_ridge = ridges[0] < d < ridges[1] and i % 2
            # The two rows of teeth interlock: the raised sections alternate between the arms.
            on_tooth = teeth <= d < reach - end and (i + (sign > 0)) % 2
            ring = []
            for k in range(sides):
                a = math.tau * (k + 0.5) / sides
                u, v = (math.copysign(abs(f(a)) ** 0.6, f(a)) for f in (math.cos, math.sin))  # flat faces, round edges
                lift = 0.25 if on_ridge and u > 0.6 else -0.22 if on_tooth and u < -0.6 else 0.0
                ring.append((sign * (cx - 8.2 + rx * u * (s if u > 0 else 1.0) + lift) * MM, ry * v * s * MM, back - d))
            rings.append(ring)
        loft("AdsonSpringArm", rings, hero.steel(), parent)
    bpy.context.view_layer.update()  # the export reads world matrices; without this the arms land on the origin
    hero.marker("WorkingTip", (0.0, 0.0, -length * 0.5))
    hero.export_asset("tissue_forceps")


def scalpel():
    """No. 3 handle with a grooved grip near the front, a stepped shoulder and a neck that carries the slotted No. 10 blade (N575).

    Pattern: the scalpel drawings in the surgery lecture's instrument lecture (6:00-9:36); reference only, nothing traced. Sizes are display choices.
    Overall length, the flat faces the fingers rest on, part names and the WorkingTip marker stay: the runtime looks the parts up by name.
    """
    hero.reset_scene()
    rear, tip, front = 0.0775, -0.0775, -0.046
    grip = (-0.033, -0.009)
    shape = [(front, 2.3), (-0.0435, 3.4), (-0.0405, 4.9), (-0.0365, 5.4), (0.0, 5.8), (0.050, 6.4), (rear, 6.4)]
    def section(half, thick, z, power=0.4, sides=28):
        ring = []
        for k in range(sides):
            a = math.tau * (k + 0.5) / sides
            u, v = (math.copysign(abs(f(a)) ** power, f(a)) for f in (math.cos, math.sin))
            ring.append((half * u * MM, thick * v * MM, z))
        return ring
    zs = [front + 0.0095 * k / 12 for k in range(12)] + [-0.0365, grip[0] - 0.0009, grip[0] - 0.0004, grip[0], grip[1], grip[1] + 0.0004, grip[1] + 0.0009]
    zs += [grip[1] + (rear - 0.0055 - grip[1]) * k / 12 for k in range(1, 12)] + stations(rear, 5.5 * MM, 1)[1:]
    rings = []
    for z in sorted(zs):
        thick = 1.85 if grip[0] <= z <= grip[1] else 2.2 - 0.9 * max(0.0, (-0.0405 - z) / 0.0055)
        rings.append(section(curve(shape, z)[0] * tip_scale(z, rear, 5.5 * MM), thick * tip_scale(z, rear, 1.2 * MM), z))
    loft("No3ScalpelHandle", rings, hero.steel(), None)
    # Cross grooves on both faces: round ridges level with the handle, so the fingers rest where they did.
    rings, pitch, steps = [], 1.6 * MM, 6
    count = round((grip[1] - grip[0]) / pitch) * steps
    for k in range(count + 1):
        z = grip[0] + (grip[1] - grip[0]) * k / count
        rings.append(section(curve(shape, z)[0] - 0.25, 1.86 + 0.36 * math.sqrt(abs(math.sin(math.pi * k / steps))), z, 0.3))
    loft("No3GripPanel", rings, hero.dark_steel(), None)
    for index in range(11):  # never drawn; the runtime check counts them
        hero.beveled_box(f"No3GripMark_{index + 1:02d}", (0.0, 0.0019, 0.044 - index * 0.0066), (0.0080, 0.00016, 0.00046), hero.steel(), bevel=0.00010)
    hero.extruded_profile("BladeMountShoulder", [(-0.0009, -0.044), (0.0015, -0.044), (0.0015, -0.0585), (0.0011, -0.0600), (-0.0005, -0.0600), (-0.0009, -0.0585)],
                          0.0015, hero.dark_steel(), bevel=0.0003)
    #        z  belly x (mm); the back runs straight to the point
    belly = [(0.0460, -2.7), (0.0530, -2.8), (0.0555, -3.9), (0.0600, -4.7), (0.0660, -4.7), (0.0710, -3.4), (0.0748, -1.0), (-tip, 1.75)]
    first, rings = 0.0460, []
    for k in range(37):
        z = first + (-tip - first) * math.sin(math.pi / 2 * k / 36)
        back = 3.4 + (1.8 - 3.4) * (z - first) / (-tip - first)
        edge = min(curve(belly, z)[0], back - 0.02)
        ground = edge + min(1.2, 0.5 * (back - edge)) * min(1.0, max(0.05, (z - 0.0530) / 0.0025))
        t = 0.3 * min(1.0, (back - edge) / 2.0)
        rings.append([(x * MM, y * MM, -z) for x, y in ((back, t), (ground, t), (edge, 0.0), (ground, -t), (back, -t))])
    cutting = loft("No10Blade", rings, hero.blade(), None, flat_spans=5)
    slot = hero.beveled_box("Slot", (0.0003, 0.0, -0.0556), (0.0030, 0.004, 0.0150), hero.blade(), bevel=0.0011)
    hole = cutting.modifiers.new("Slot", "BOOLEAN")
    hole.object, hole.operation, hole.solver = slot, "DIFFERENCE", "EXACT"
    bpy.context.view_layer.update()
    cutting.data = bpy.data.meshes.new_from_object(cutting.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    cutting.modifiers.clear()
    bpy.data.objects.remove(slot)
    hero.marker("WorkingTip", (0.0018, 0.0, tip), preserve_transform=True)
    hero.export_asset("scalpel")


def electrocautery_pencil():
    """Pencil with a moulded shell in two halves, ribbed rubber where the fingers hold it, two dished buttons in one dark rim and a round-ended flat electrode.

    The button for cutting (yellow) lies nearer the tip, as on real pencils. Own shape, no maker's product; no electrical model.
    Length, handle radius, the cable and the WorkingTip marker stay: the hand grip and the drawn cable are registered to them.
    """
    hero.reset_scene()
    rear, tip = 0.0775, -0.0775
    shell = hero.material("HF_CauteryHousing", (0.60, 0.62, 0.61), 0.0, 0.45)
    rubber = hero.material("HF_CauteryRubber", (0.035, 0.040, 0.046), 0.0, 0.40)
    cut = hero.material("HF_CauteryCut", (0.60, 0.40, 0.03), 0.0, 0.40)
    coag = hero.material("HF_CauteryCoag", (0.03, 0.11, 0.32), 0.0, 0.40)
    around = [math.tau * k / 36 for k in range(36)]
    #       z (mm) radius
    body = [(-54.0, 2.2), (-52.0, 2.9), (-46.0, 3.9), (-40.0, 5.0), (-30.0, 5.8), (0.0, 6.2), (30.0, 6.2), (60.0, 5.8), (77.5, 4.8)]
    def section(z, grow=0.0):
        r = curve(body, z)[0] + grow
        return [(r * math.cos(a) * MM, r * math.sin(a) * MM, z * MM) for a in around]
    zs = [-54.0 + 131.0 * k / 60 for k in range(61)]
    loft("CauteryHousing", [section(-54.0, -0.7)] + [section(z) for z in zs] + [section(77.4, -0.25), section(77.5, -0.8)], shell, None)
    for sign in (-1.0, 1.0):
        for first, last in ((-52.0, -40.5), (-17.5, 77.0)):
            line = [(sign * (curve(body, z)[0] - 0.05) * MM, 0.0, z * MM) for z in (first + (last - first) * k / 30 for k in range(31))]
            hero.tube_mesh("BoxLockSeam", line, [0.00015] * len(line), hero.dark_steel(), None, 6)
    # Round ribs that end level with the old smooth band, so the fingers rest where they did.
    ribs, steps = 10, 8
    rings = [section(-40.0, -0.4)]
    for k in range(ribs * steps + 1):
        rings.append(section(-39.8 + 21.6 * k / (ribs * steps), 0.05 + 0.40 * math.sqrt(abs(math.sin(math.pi * k / steps)))))
    loft("CauteryGrip", rings + [section(-18.0, -0.4)], rubber, None)
    def oval(name, z, a, b, profile, mat):
        loft(name, [[(b * f * math.cos(t) * MM, y * MM, (z + (a - b + b * f) * math.sin(t)) * MM) for t in around] for f, y in profile], mat, None)
    oval("CauteryButtonRim", 8.0, 14.6, 3.5, ((1.0, 4.6), (1.0, 6.05), (0.9, 6.35), (0.5, 6.35)), rubber)
    for name, z, mat in (("CutButton", 1.6, cut), ("CoagButton", 14.4, coag)):
        oval(name, z, 5.4, 2.6, ((1.0, 5.0), (1.0, 6.75), (0.93, 7.0), (0.82, 7.05), (0.5, 6.85), (0.15, 6.78)), mat)
    # The insulated foot of the electrode, then a flat blade with a round end.
    hero.tube_mesh("CauterySleeve", [(0.0, 0.0, z * MM) for z in (-53.0, -54.6, -55.0, -61.5, -62.0)], [0.0021, 0.0021, 0.0015, 0.0013, 0.0010], rubber, sides=20, cap=True)
    half, end = 1.2 * MM, tip + 1.2 * MM
    profile = [(-0.8 * MM, -0.0610), (0.8 * MM, -0.0610), (half, -0.0640)]
    profile += [(half * math.cos(a), end - half * math.sin(a)) for a in (math.pi * k / 12 for k in range(13))] + [(-half, -0.0640)]
    hero.extruded_profile("BladeElectrode", profile, 0.0005, hero.blade(), bevel=0.00012)
    boot = [(77.0, 3.4), (79.0, 3.4)] + [(79.0 + 1.1 * k, 3.2 - 0.11 * k - (0.28 if k % 2 else 0.0)) for k in range(1, 10)] + [(90.0, 2.15)]
    hero.tube_mesh("CauteryBoot", [(0.0, -0.0005 * (z - 77.0) / 13.0, z * MM) for z, _ in boot], [r * MM for _, r in boot], rubber, sides=20, cap=True)
    hero.tube_mesh("CauteryCable", [(0.0, -0.0005, rear), (0.0, -0.0020, rear + 0.020), (0.0, -0.0070, rear + 0.045)],
                   [0.0021, 0.0020, 0.0020], hero.material("HF_CauteryCable", (0.80, 0.82, 0.80), 0.0, 0.55), sides=12, cap=True)
    hero.marker("WorkingTip", (0.0, 0.0, tip), preserve_transform=True)
    hero.export_asset("electrocautery_pencil")


def towel_clamp(folder):
    # The Backhaus clamp has no generator here: its file is reopened and only the last five sections of each tine are drawn to a point.
    path = os.path.join(folder, "towel_clamp.fbx")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    sides, taper = 12, (0.90, 0.74, 0.54, 0.31, 0.05)
    for obj in [o for o in bpy.data.objects if o.name.startswith("TowelClampTine")]:
        verts = obj.data.vertices
        if len(verts) % sides:
            raise ValueError("Unexpected tine sections")
        first = len(verts) - sides * len(taper)
        for k, scale in enumerate(taper):
            section = [verts[first + k * sides + i] for i in range(sides)]
            centre = sum((v.co for v in section), Vector()) / sides
            if (section[0].co - centre).length < 0.0001:
                return  # already pointed
            for v in section:
                v.co = centre + (v.co - centre) * scale
        obj.data.update()
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={"EMPTY", "MESH"}, apply_scale_options="FBX_SCALE_UNITS",
                             axis_forward="-Z", axis_up="Y", use_mesh_modifiers=True, mesh_smooth_type="FACE", add_leaf_bones=False, bake_anim=False)


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = [a.split("=", 1)[1] for a in args if a.startswith("--out=")]
    if not out:
        raise ValueError("--out=<folder> is required")
    hero.OUT = os.path.abspath(out[0])
    only = [a.split("=", 1)[1] for a in args if a.startswith("--only=")]
    for build in (hemostat, needle_driver, mayo_scissors, vessel_sealer, tissue_forceps, scalpel, electrocautery_pencil):
        if not only or build.__name__ in only:
            build()
    if not only or "towel_clamp" in only:
        towel_clamp(hero.OUT)


if __name__ == "__main__":
    main()
