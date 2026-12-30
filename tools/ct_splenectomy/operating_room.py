"""Furnishing of the operating room of the CT splenectomy app (user request 2026-12-27: a realistic room after several photographs of real ones).

Own parametric models. What stands in the room and how it looks follows these photographs, looked at only, none copied into the repository; no maker's name or mark:
  commons.wikimedia.org/wiki/File:Naval_Station_Guantanamo_Bay_Opens_New_Veterinary_Treatment_Facility_(8421526).jpg (public domain): lamp head, glove boxes, red sockets, mat
  commons.wikimedia.org/wiki/File:Dog_in_operating_room.jpg (CC BY-SA 4.0): tiled wall, electrosurgical unit beside the table, drip line on the foreleg
  commons.wikimedia.org/wiki/File:USMC-12453.jpg (public domain): wall clock, drip stand
  commons.wikimedia.org/wiki/File:Operationssaal_2017.jpg (CC0): tiles, two lamps on one ceiling mount, drawer cart with bins, suture rack, clock over the door side
  commons.wikimedia.org/wiki/File:Moderner_Operationssaal_2017.jpg (CC BY-SA 4.0): coved vinyl floor, rail stretcher, device carts
  commons.wikimedia.org/wiki/File:Operationssaal_sterilAir.jpg (CC BY-SA 3.0): ceiling air field between light strips
  commons.wikimedia.org/wiki/File:Operating_theatre.jpg (CC BY-SA 3.0): draped instrument table, bucket on wheels
  commons.wikimedia.org/wiki/File:Operating_table_system_with_a_stationary_unit.JPG: column of the table in telescoping sleeves of brushed steel, pedal, screws
  commons.wikimedia.org/wiki/File:Hopital_Laquintini-5016.jpg (CC BY-SA 4.0): spacing of the equipment round one table
What stands against the far wall is one group, every other item its own: the app hides a group that comes between the camera and the patient.
Display only: sizes are judged by eye. The preserved records of the room stay as they are.

blender -b --factory-startup -P tools/ct_splenectomy/operating_room.py [-- preview.png]
Writes records "Room ..." into Surgery/EnvironmentAssets/Resources/ExistingScene; running it again replaces them.
Blender frame: x = Unity x, y = Unity z (towards the head end), z = height over the floor. The surgeon stands at -x, the start page looks towards +x.
"""
import bmesh, math, os, random, sys
from mathutils import Matrix, Vector
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import room_parts
from room_parts import *

FIRST = 60
FLOOR = -0.7791                                     # Unity height of the floor of the preserved room
WEST, EAST, SOUTH, NORTH, TOP = -2.5, 2.5, -2.4326, 2.5674, 2.80   # inner faces of the room; the surgeon's side is west
def disc(material, r, z0, z1, matrix, segments=28): lathe(material, [(0, z0), (r, z0), (r, z1), (0, z1)], matrix, segments)


MATERIALS = {  # linear colour, roughness, metallic, opacity
    "steel": ((0.60, 0.615, 0.625), 0.30, 0.9), "white": ((0.27, 0.283, 0.283), 0.40, 0), "dark": ((0.022, 0.024, 0.027), 0.45, 0), "grey": ((0.22, 0.24, 0.26), 0.5, 0),
    "basin": ((0.10, 0.30, 0.33), 0.34, 0.9), "instrument": ((0.24, 0.25, 0.26), 0.36, 0.9), "brushed": ((0.55, 0.57, 0.58), 0.46, 0.85), "satin": ((0.50, 0.52, 0.53), 0.42, 0.45), "tubing": ((0.40, 0.44, 0.43), 0.26, 0), "trim": ((0.12, 0.24, 0.25), 0.55, 0), "shade": ((0.008, 0.010, 0.010), 1.0, 1, 0.062), "film": ((0.16, 0.18, 0.19), 0.14, 0, 0.12), "saline film": ((0.16, 0.18, 0.19), 0.14, 0, 0.12), "front": ((0.60, 0.66, 0.65), 0.55, 0), "leaf": ((0.60, 0.66, 0.65), 0.55, 0), "pane": ((0.20, 0.25, 0.26), 0.16, 0), "seam": ((0.16, 0.175, 0.175), 0.8, 0),
    "teal": ((0.015, 0.20, 0.21), 0.40, 0), "cloth": ((0.030, 0.17, 0.20), 0.92, 0), "linen": ((0.050, 0.200, 0.130), 0.9, 0), "paper": ((0.62, 0.64, 0.62), 0.8, 0), "card": ((0.38, 0.38, 0.36), 0.85, 0),
    "orange": ((0.62, 0.20, 0.025), 0.5, 0), "red": ((0.45, 0.02, 0.02), 0.4, 0), "blue": ((0.03, 0.16, 0.45), 0.5, 0), "display": ((4.0, 4.3, 4.3), 0.9, 0), "knob": ((0.13, 0.14, 0.15), 0.9, 0), "socket": ((0.27, 0.283, 0.283), 0.9, 0), "fluid": ((0.17, 0.016, 0.012), 0.25, 0),
    # Only the weak ambient light reaches a face that looks down, so the ceiling and what shines in it carry the light in their colour.
    "bright": ((25, 23.5, 20), 0.9, 0), "lit": ((12.5, 11.8, 10.4), 0.9, 0), "glow": ((15.5, 14.7, 13.0), 0.9, 0), "gleam": ((19.5, 18.4, 16.0), 0.9, 0), "nitrile": ((0.045, 0.16, 0.40), 0.95, 0), "ceiling": ((6.0, 6.2, 6.1), 0.9, 0), "gridline": ((2.6, 2.75, 2.8), 0.9, 0), "grout": ((0.40, 0.47, 0.46), 0.9, 0), "mat": ((0.012, 0.013, 0.014), 0.97, 0), "cove": ((0.078, 0.094, 0.097), 0.75, 0), "dial": ((0.84, 0.85, 0.82), 0.8, 0), "carton": ((0.78, 0.79, 0.76), 0.8, 0), "key": ((0.065, 0.070, 0.076), 0.6, 0), "screen": ((0.006, 0.007, 0.009), 0.25, 0), "wire": ((0.25, 0.265, 0.27), 0.75, 0), "cotton": ((0.31, 0.315, 0.305), 0.95, 0), "wall": ((0.62, 0.70, 0.68), 0.8, 0), "glass": ((0.085, 0.095, 0.10), 0.08, 0, 0.32)}
random.seed(11)
FACE = Matrix.Rotation(math.radians(90), 4, "X")   # printed text on a front face (towards -y of the item)


def stand(name, x, y, front=-90, z=0):
    """Starts an item at (x, y); its own front is -y and is turned by front degrees: -90 looks to the surgeon's side."""
    group[0] = name + "|"; place[0] = Matrix.Translation((x, y, z)) @ Matrix.Rotation(math.radians(front), 4, "Z")


soot = []  # dark floors of the slots, made last: the files of the other parts keep their numbers


def vented(material, centre, size, bevel, vents):
    """Box with slots let into its faces, one closed surface. vents: (normal, a, b, slots, width, from, to): slots at these places along a, reaching along b, all from the centre of the box. Slats set on the cover stood out like fins, with dots on their edges (N951). In the sides they are shallow: the sills caught the lamps and were white bars. The bottom is as dark as the room has it: with the dark of the housing it was a grey print (N997)."""
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1); bm.transform(Matrix.Diagonal((*size, 1)))
    bmesh.ops.bevel(bm, geom=bm.edges[:], offset=bevel, segments=7, profile=0.5, affect="EDGES")
    for n, a, b, slots, w, b0, b1 in vents:
        n, a, b = Vector(n), Vector(a), Vector(b); deep = .004 if n.z else .0015; f = max((f for f in bm.faces if f.normal.dot(n) > .999), key=lambda f: f.calc_area()); top = f.verts[0].co.dot(n)
        ring = {(v.co.dot(a) > 0, v.co.dot(b) > 0): v for v in f.verts}; assert len(f.verts) == 4 == len(ring); bm.faces.remove(f)
        cuts = [t for s in slots for t in (s - w / 2, s + w / 2)]; near, far = ([bm.verts.new(n * top + a * t + b * u) for t in cuts] for u in (b0, b1))
        bm.faces.new([ring[0, 0], ring[1, 0], *reversed(near)]); bm.faces.new([ring[1, 1], ring[0, 1], *far]); bm.faces.new((ring[0, 0], near[0], far[0], ring[0, 1])); bm.faces.new((ring[1, 0], ring[1, 1], far[-1], near[-1]))
        for k in range(1, len(cuts) - 1, 2): bm.faces.new((near[k], near[k + 1], far[k + 1], far[k]))
        for k in range(0, len(cuts), 2):
            up = (near[k], near[k + 1], far[k + 1], far[k]); low = [bm.verts.new(v.co - n * deep) for v in up]; bm.faces.new(low)
            for i in range(4): j = (i + 1) % 4; bm.faces.new((up[i], up[j], low[j], low[i]))
            size_ = [abs(n[i]) * .0004 + abs(a[i]) * (w - .0004) + abs(b[i]) * (b1 - b0 - .0004) for i in range(3)]; soot.append((place[0].copy(), Vector(centre) + n * (top - deep + .0003) + a * slots[k // 2] + b * ((b0 + b1) / 2), size_))
    assert all(len(e.link_faces) == 2 for e in bm.edges); bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); put(material, bm, Matrix.Translation(centre))


def plate(material, centre, w, h):
    """Printed or lit field on a front face: one flat face without sides, which would be thinner than a pixel and break into dots."""
    bm = bmesh.new(); bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=.5); bm.transform(Matrix.Diagonal((w, h, 1, 1))); print_flat(material, bm, Matrix.Translation(centre) @ FACE)


def spot(material, x, z, r, y):
    """Printed round field on a front face."""
    bm = bmesh.new(); bmesh.ops.create_circle(bm, cap_ends=True, segments=32, radius=r); print_flat(material, bm, Matrix.Translation((x, y, z)) @ FACE)


def joint(material, x, y, z, w, d, r, h=.0030):
    """Dark line round a housing with rounded corners, where its cover meets its base; stands .4 mm proud."""
    bm = bmesh.new(); at = [(sx * (w / 2 - r) + (r + .0004) * math.cos(a), sy * (d / 2 - r) + (r + .0004) * math.sin(a)) for sx, sy, q in ((1, 1, 0), (-1, 1, 1), (-1, -1, 2), (1, -1, 3)) for a in ((q + k / 6) * math.pi / 2 for k in range(7))]
    low, high = ([bm.verts.new((p, q, e * h / 2)) for p, q in at] for e in (-1, 1)); n = len(at)
    for k in range(n): bm.faces.new((low[k], low[(k + 1) % n], high[(k + 1) % n], high[k]))
    print_flat(material, bm, Matrix.Translation((x, y, z)))


def shade(outlines, floor=0, of="floor|"):
    """Contact shade on the floor (N888, N894): the same faint dark patch seven times, each wider (three showed as steps); below what the shadow of the lamps can draw. By eye.
    Black metal in name: the 4 % that anything else throws back made up for all it darkened."""
    keep, group[0] = group[0], of
    for k, faces in enumerate(outlines):
        bm = bmesh.new(); z = Vector((0, 0, floor + .0011 + .0001 * k)); [bm.faces.new([bm.verts.new(Vector((q[0], q[1], 0)) + z) for q in f]) for f in faces]; print_flat("shade", bm, Matrix())  # the front is given: worked out, it looked down and nothing was drawn
    group[0] = keep


def under(path, r):
    """The shade below that part of a hose that lies on the floor."""
    path = [q for q in path if q[2] < .013][::6]; side = []; last = len(path) - 1; thin = [min(1, (k + .1) / 4, (last - k + .1) / 4) for k in range(last + 1)]  # runs out where the hose rises
    for k in range(len(path)): d = path[min(k + 1, len(path) - 1)] - path[max(k - 1, 0)]; side.append(Vector((-d.y, d.x, 0)).normalized())
    shade([[(path[k] - side[k] * w * thin[k], path[k + 1] - side[k + 1] * w * thin[k + 1], path[k + 1] + side[k + 1] * w * thin[k + 1], path[k] + side[k] * w * thin[k]) for k in range(last)] for w in (r * m for m in (1.1, 1.35, 1.65, 2.0, 2.45, 3.0, 3.7))])


def caster(x, y, r=.032, angle=0):
    d = Vector((math.cos(angle), math.sin(angle), 0)); a = Vector((-d.y, d.x, 0)); c = Vector((x, y, r)) + d * .012
    shade([[[c + d * (r * .55 * m * math.cos(t)) + a * ((.010 + .006 * m) * math.sin(t)) for t in (2 * math.pi * i / 20 for i in range(20))]] for m in (.8, 1, 1.25, 1.5, 1.8, 2.15, 2.6)])
    # A round tyre on a grey hub, held on both sides by a fork that comes down from a round plate under the pin (N456).
    turn = aim(c - a * .011, c + a * .011)[0]; w = .022; k = .0045; tyre = [(r * .62, 0), (r - k, 0)] + [(r - k + k * math.sin(math.pi * i / 6), k - k * math.cos(math.pi * i / 6)) for i in (1, 3)]; tyre += [(q, w - h) for q, h in tyre[::-1]]
    lathe("dark", tyre, turn, 28); lathe("grey", [(0, .001), (r * .30, .001), (r * .36, .004), (r * .62, .004)], turn, 18); lathe("grey", [(r * .62, w - .004), (r * .36, w - .004), (r * .30, w - .001), (0, w - .001)], turn, 18)
    # The plate slopes like a cone: flat, its rim threw the lamps back as a white ring round every post (N493); steel or grey, the lamp still burned it white (N792).
    top = r * 2 + .006; crown = Vector((x, y, top)); lathe("dark", [(0, 0), (.0155, 0), (.0155, .0012), (.0095, .005), (0, .005)], Matrix.Translation(crown), 24); rod("dark", crown, (x, y, top + .018), .008, .001, 10)
    for s in (-1, 1):
        axle = c + a * (s * .0145); high = crown + a * (s * .0115);  # the fork closes under the plate: its upper corners stood out as loose white chips (N617)
        along = high - axle; across = a.cross(along).normalized(); bm = bmesh.new(); face = []
        for i in range(5): t = math.pi + math.pi * i / 4; face.append(axle + across * (.0075 * math.cos(t)) + along.normalized() * (.0075 * math.sin(t)))
        face += [high + across * .0085, high - across * .0085]; low = [bm.verts.new(p - a * .0011) for p in face]; up = [bm.verts.new(p + a * .0011) for p in face]; bm.faces.new(low); bm.faces.new(up[::-1])
        for i in range(len(face)): j = (i + 1) % len(face); bm.faces.new((low[i], low[j], up[j], up[i]))
        put("steel", bm); rod("steel", axle + a * (s * .0008), axle + a * (s * .0036), .0052, .001, 6)


def star(material, r, legs, z=.085):
    lathe(material, [(0, z - .010), (.026, z - .010), (.033, z - .004), (.034, z + .014), (.031, z + .023), (.022, z + .029), (0, z + .032)], Matrix(), 40)  # hub from which the legs come (N618)
    for k in range(legs): a = 2 * math.pi * k / legs + .3; d = Vector((math.cos(a), math.sin(a), 0)); rod(material, Vector((0, 0, z + .012)), d * r + Vector((0, 0, z - .008)), .012, .003, 12); plug, l = aim(d * (r - .004) + Vector((0, 0, z - .0077)), d * (r + .014) + Vector((0, 0, z - .009))); lathe("dark", [(.0130, 0)] + [(.0130 * math.cos(math.radians(t)) ** .8, l - .0085 + .0085 * math.sin(math.radians(t))) for t in (0, 28, 54, 76)] + [(0, l)], plug, 20); caster(d.x * r, d.y * r, .030, a)  # a round plug closes the tube: its bare end shone like an open pipe (N627)


def bottle(material, x, y, z, r, h, cap="carton", nozzle=False):
    shoulder = [(r * (.36 + .64 * math.cos(t)), h * (.70 + .18 * math.sin(t))) for t in (math.pi / 2 * k / 9 for k in range(10))]  # round, in small steps: three long rings of faces shaded like pleats (N564)
    lathe(material, [(0, 0), (r * .95, 0), (r, r * .1), (r, h * .40), *shoulder, (r * .36, h * .93), (0, h * .93)], Matrix.Translation((x, y, z)), 60)
    rod(cap, (x, y, z + h * .92), (x, y, z + h), r * .42, .002, 14)
    lathe("paper", [(r * 1.006, h * .22), (r * 1.006, h * .598)], Matrix.Translation((x, y, z)), 60)  # no upper face on a full bottle: less than a pixel wide, it broke into white dots (N376)
    if material == "glass": lathe("glass", [(0, .003), (r * .93, .003), (r * .95, .006), (r * .95, h * .664), (r * .91, h * .659), (0, h * .658)], Matrix.Translation((x, y, z)), 60)  # what is in it (N457)
    lathe("blue" if material != "red" else "red", [(r * 1.014, h * .49), (r * 1.014, h * .602)], Matrix.Translation((x, y, z)), 60)  # all round: beside a field on the front only, the label showed as a white chip
    # A coloured field and two lines, without words or a brand (N340). The lines are pale and at least two pixels high from the middle of the room.
    for m, a, b, half in (("seam", .415, .465, 40), ("grey", .362, .380, 54), ("grey", .327, .345, 50), ("grey", .292, .310, 54), ("grey", .257, .275, 28)): printed(m, r * 1.014, h * a, h * b, half, Matrix.Translation((x, y, z)))
    if material == "glass":  # light passes through it, so the app draws no contact shade under it: it hung over the counter (N910). A thick foot, and a shade as under the wheels.
        lathe("glass", [(r * .80, .0025), (r * .97, .0030), (r * .985, .0085), (r * .80, .0095)], Matrix.Translation((x, y, z)), 60)
        shade([[[(x + r * m * math.cos(t), y + r * m * math.sin(t)) for t in (2 * math.pi * i / 40 for i in range(40))]] for m in (.97, 1.0, 1.03, 1.06, 1.09, 1.125, 1.165)], z - .0008, group[0])  # with the furniture it lies on: a part this high in the floor would hide the floor with it
    if nozzle: rod(cap, (x, y, z + h), (x, y, z + h + .03), r * .14, .001, 16); rod(cap, (x + .006, y, z + h + .032), (x - .035, y, z + h + .030), r * .18, .002, 16)


# Walls: joints of 20 cm tiles, a wall at the tail end (the preserved room had none), coved foot of the vinyl floor.
def tiles(name, a, b, inward, low=0, behind=(0, 0)):
    """Joints on the wall from a to b (floor points); inward: direction into the room; low: height at which they begin, for the field over a door, which has no cove; behind: how far the level joints go on past a and b, behind a door frame, which stands 1 cm off the wall: seen at a slant they ended before it (N922)."""
    group[0] = name + "|"; place[0] = Matrix(); a, b, n = Vector((*a, 0)), Vector((*b, 0)), Vector((*inward, 0)); along = (b - a).normalized(); length = (b - a).length; spin = Matrix((along, n, Vector((0, 0, 1)))).transposed().to_4x4()
    bm = bmesh.new()
    def strip(p, q, w):  # flat strip on the wall between two points given as (along, height)
        d = Vector((q[0] - p[0], q[1] - p[1])); side = Vector((-d.y, d.x)).normalized() * w / 2; c = [bm.verts.new(a + along * u + n * .0012 + Vector((0, 0, v))) for u, v in ((p[0] - side.x, p[1] - side.y), (q[0] - side.x, q[1] - side.y), (q[0] + side.x, q[1] + side.y), (p[0] + side.x, p[1] + side.y))]
        f = bm.faces.new(c); f.normal_update()
        if f.normal.dot(n) < 0: f.normal_flip()
    for k in range(1, int(length / .2) + 1):
        if k * .2 < length: strip((k * .2, max(low, .09)), (k * .2, TOP), .005)
    for k in range(1, 14):
        if .08 + k * .2 > low: strip((-behind[0], .08 + k * .2), (length + behind[1], .08 + k * .2), .005)
    print_flat("grout", bm, Matrix())
    if low: return
    bm = bmesh.new(); rows = []
    for k in range(9): t = math.pi / 2 * k / 8; rows.append([bm.verts.new(p + n * (.09 * (1 - math.sin(t)) + .0015) + Vector((0, 0, .09 * (1 - math.cos(t)) + .001))) for p in (a, b)])
    for r0, r1 in zip(rows, rows[1:]):
        f = bm.faces.new((r0[0], r0[1], r1[1], r1[0])); f.normal_update()
        if f.normal.dot(n) < 0: f.normal_flip()
    print_flat("cove", bm, Matrix())


tiles("joints left wall", (EAST, SOUTH), (EAST, NORTH), (-1, 0)); tiles("joints right wall", (WEST, SOUTH), (WEST, NORTH), (1, 0))
tiles("joints back wall", (-.68, NORTH), (EAST, NORTH), (0, -1), 0, (.04, 0)); tiles("joints back wall", (WEST, NORTH), (-1.83, NORTH), (0, -1), 0, (0, .05)); tiles("joints back wall", (-1.83, NORTH), (-.68, NORTH), (0, -1), 2.2041);  # beside and over the door the wall was bare (N761)
tiles("joints tail wall", (WEST, SOUTH), (EAST, SOUTH), (0, 1))
group[0] = "tail|"; place[0] = Matrix(); bm = bmesh.new(); n = 26
grid = [[bm.verts.new((WEST + (EAST - WEST) * i / n, SOUTH, TOP * j / 14)) for i in range(n + 1)] for j in range(15)]
for j in range(14):
    for i in range(n):
        f = bm.faces.new((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i])); f.normal_update()
        if f.normal.y < 0: f.normal_flip()
print_flat("wall", bm, Matrix())
# Ceiling, seen from below only: air field over the table between two strips of light, four more panels.
group[0] = "above|"
def down(material, x, y, w, l, z=TOP):
    bm = bmesh.new(); f = bm.faces.new([bm.verts.new((x + sx * w / 2, y + sy * l / 2, z)) for sx, sy in ((-1, -1), (-1, 1), (1, 1), (1, -1))]); f.normal_update()
    if f.normal.z > 0: f.normal_flip()
    print_flat(material, bm, Matrix())
down("ceiling", (WEST + EAST) / 2, (SOUTH + NORTH) / 2, EAST - WEST, NORTH - SOUTH)
for x in (-1.0, 1.0): down("bright", x, .1, .16, 2.4, TOP - .0015)
for x in (-1.75, 1.75):
    for y in (-1.5, 1.5): down("bright", x, y, .55, 1.15, TOP - .0015)
for x, y, w, l in [(x, .1, .16, 2.4) for x in (-1.0, 1.0)] + [(x, y, .55, 1.15) for x in (-1.75, 1.75) for y in (-1.5, 1.5)]:   # frame and louvres: a bare white field looked like a hole to the sky
    for s in (-1, 1): down("gridline", x + s * (w / 2 + .012), y, .034, l + .058, TOP - .003); down("gridline", x, y + s * (l / 2 + .012), w + .058, .034, TOP - .003)
    n_ = round(l / .115); [down("gridline", x, y - l / 2 + l * (i + 1) / n_, w, .009, TOP - .0025) for i in range(n_ - 1)]
    if w > .3: [down("gridline", x + s * w / 6, y, .009, l, TOP - .0025) for s in (-1, 1)]
for s in (-1, 1): down("gridline", s * .812, .1, .034, 2.458, TOP - .003); down("gridline", 0, .1 + s * 1.212, 1.658, .034, TOP - .003)   # frame of the air field: its bars ended in the open ceiling (N950)
for i in range(9): down("gridline", -.72 + .18 * i, .1, .012, 2.4, TOP - .0015)
for i in range(7): down("gridline", 0, -1.1 + .4 * i, 1.6, .012, TOP - .0015)

# Two operating lamps on one ceiling mount: round heads with clusters of lenses, a handle in the middle, jointed arms.
def lamp(name, mount, elbow, head, aim_point, r):
    group[0] = name + "|"; place[0] = Matrix(); mount, elbow, head, target = Vector(mount), Vector(elbow), Vector(head), Vector(aim_point); up = Vector((0, 0, 1)); n = (target - head).normalized()
    rod("white", mount + up * (TOP - mount.z), mount, .040, .004, 24); rod("white", mount - up * .05, mount + up * .05, .060, .008, 24)
    rod("white", mount, elbow, .034, .006, 20); rod("white", elbow - up * .06, elbow + up * .05, .046, .008, 24)
    knee = elbow - up * .045; back = head - n * .10; rim = back + up * .16; rod("white", knee, rim, .026, .006, 18); rod("white", rim - up * .03, rim + up * .04, .032, .006, 20); hose("white", [rim, rim * .55 + back * .45 + up * .01, back], .017)
    m = Matrix.Translation(head) @ n.to_track_quat("Z", "Y").to_matrix().to_4x4()
    lathe("white", [(0, -.085), (r * .30, -.083), (r * .70, -.062), (r * .95, -.030), (r, -.010), (r * .985, .004), (r * .95, .008), (r * .93, .002)], m, 56); lathe("blue", [(r * .996, -.018), (r * 1.004, -.014), (r * 1.004, -.004), (r * .990, .002)], m, 56); disc("lit", r * .935, -.004, .001, m, 56); lathe("grey", [(r * .935, .0005), (r * .935, .003), (r * .885, .003), (r * .885, .0005)], m, 56); lathe("grey", [(r * .30, .0005), (r * .30, .003), (0, .003)], m, 40)   # the whole face glows round the lenses
    for k in range(5):
        a = 2 * math.pi * k / 5; c = Vector((r * .60 * math.cos(a), r * .60 * math.sin(a), 0))
        for g, (wide, m_) in enumerate(((.335, "glow"), (.285, "gleam"))): bm = bmesh.new(); bm.faces.new([bm.verts.new((r * wide * math.cos(t), r * wide * math.sin(t), 0)) for t in (2 * math.pi * i / 40 for i in range(40))]); print_flat(m_, bm, m @ Matrix.Translation(c + Vector((0, 0, .0014 + .0012 * g))))  # the light spreads round a lit cluster (N367); without a side wall, which caught the light as a ring of white dots
        for q in range(7):
            o = Vector((0, 0, 0)) if q == 0 else Vector((r * .165 * math.cos(q * math.pi / 3 + a), r * .165 * math.sin(q * math.pi / 3 + a), 0)); t = m @ Matrix.Translation(c + o)
            lathe("steel", [(r * .078, .001), (r * .078, .006), (r * .066, .006), (r * .060, .003)], t, 14); disc("bright", r * .062, .002, .004, t, 14)
    lathe("dark", [(.030, .001), (.030, .014), (.018, .020), (.016, .085), (.012, .092), (0, .093)], m, 20)
FIELD = (0, .07, .82)
group[0] = "above|"; disc("white", .15, TOP - .035, TOP, Matrix.Translation((.42, .20, 0)), 48)
lamp("lamp one", (.42, .20, 2.52), (.62, .92, 2.50), (.30, .62, 2.02), FIELD, .27); lamp("lamp two", (.42, .20, 2.62), (.88, -.62, 2.60), (.46, -.42, 2.10), FIELD, .22)

# Drip stand on the far side of the head end: fluid bag, drip chamber, line over the edge of the table and under the patient's shoulder.
stand("drip", .66, .55); star("steel", .26, 5); rod("steel", (0, 0, .09), (0, 0, 1.95), .011); rod("steel", (0, 0, .95), (0, 0, 1.02), .017)
for s in (-1, 1): hose("steel", [(0, 0, 1.94), (s * .05, 0, 1.955), (s * .10, 0, 1.94), (s * .115, 0, 1.955), (s * .112, 0, 1.975)], .0035)
W, H = .066, .24
def film(v, t, slack):  # place on the bag at the height v (0 to 1) and the angle t round it; slack: creases of the soft film (N446)
    w = W * (1 - .10 * (2 * v - 1) ** 6 - .35 * (1 - math.sqrt(1 - (max(0, .12 - v) / .12) ** 2))); d = .024 * math.sin(math.pi * min(1, .10 + v * .86)) ** .6 * (1 - .55 * v)
    x = w * math.copysign(abs(math.cos(t)) ** .55, math.cos(t)); y = d * math.copysign(abs(math.sin(t)) ** .9, math.sin(t)); z = H * v
    free = 1 if y > 0 else max(0, min(1, (abs(x) - .040) / .014, 1), min(1, (v - .84) / .06)) if v < .97 else 0  # smooth under the print of the front
    fold = .0022 * math.sin(150 * abs(x) + 60 * z + 2.5 * math.sin(48 * z)) + .0018 * math.sin(95 * z + 2.2 * math.sin(70 * x) + (2 if y > 0 else 0))
    return x, y + slack * free * fold * abs(math.sin(t)), z
def tube(material, rows, base):
    bm = bmesh.new(); rows = [[bm.verts.new(p) for p in row] for row in rows]; n = len(rows[0])
    for a, b in zip(rows, rows[1:]):
        for k in range(n): bm.faces.new((a[k], a[(k + 1) % n], b[(k + 1) % n], b[k]))
    bm.faces.new(rows[0][::-1]); bm.faces.new(rows[-1]); put(material, bm, Matrix.Translation((.112, 0, base)))
LOW = [0, .003, .010, .021, .036, .055]  # close rows where the lower corners are round: cut straight, the bag looked like a folded card (N648)
# What is still in the bag: a body of its own, which the app lowers while the anaesthetist gives fluid (N388).
tube("saline film", [[(x * .95, y * .90, z) for x, y, z in (film(v, 2 * math.pi * k / 28, 0) for k in range(28))] for v in LOW + [j / 12 for j in range(1, 11)]], 1.701)
tube("film", [[film(v, 2 * math.pi * k / 56, 1) for k in range(56)] for v in LOW + [j / 36 for j in range(3, 37)]], 1.70)
seam = bmesh.new()  # the welded edge: a flat strip down both sides, with the eye it hangs from
for s_ in (-1, 1):
    side = [(film(v, 0, 0)[0] * s_, H * v) for v in LOW + [j / 24 for j in range(2, 25)]]
    for (x0, z0), (x1, z1) in zip(side, side[1:]): seam.faces.new([seam.verts.new(p) for p in ((x0 - s_ * .001, 0, z0), (x0 + s_ * .006, 0, z0), (x1 + s_ * .006, 0, z1), (x1 - s_ * .001, 0, z1))])
put("film", seam, Matrix.Translation((.112, 0, 1.70)))
def on_bag(z):  # the print lies on the film: flat bars in one plane stood more than 1 cm off its upper end
    v = (z - 1.70) / H; return -.024 * math.sin(math.pi * min(1, .10 + v * .86)) ** .6 * (1 - .55 * v) - .0004
for z, word, size in ((1.893, "NaCl 0.9 %", .0140), (1.8775, "1000 mL", .0100)): text("blue", word, size, Matrix.Translation((.112, on_bag(z), z)) @ FACE, fine=6)  # with two steps to a curve the figures had corners from close up (N927)
for k in range(1, 9):  # what is still in the bag, in 100 mL: the level the app draws falls evenly along the body
    z = 1.701 + .020 * k; wide = .014 if k % 2 == 0 else .008; box("blue", (.150 - wide / 2, on_bag(z) + .0012, z), (wide, .0008, .0011), 0)
    if k % 2 == 0: text("blue", str(100 * k), .0090, Matrix.Translation((.122, on_bag(z), z)) @ FACE, fine=6)
lathe("tubing", [(0, 1.672), (.0088, 1.672), (.0093, 1.6728), (.0093, 1.6752), (.0088, 1.676), (.0064, 1.6766), (.0060, 1.678), (.0058, 1.690), (.0052, 1.691), (.0046, 1.6918), (.0045, 1.702), (0, 1.702)], Matrix.Translation((.112, 0, 0)), 32);  # collar on the chamber, grip and spike: one rod with ten sides burned out as a white stick (N938)
rod("glass", (.112, 0, 1.672), (.112, 0, 1.605), .0095, .002, 16); lathe("glass", [(0, 1.612), (.0084, 1.612), (.0084, 1.6345), (.0076, 1.6335), (0, 1.6333)], Matrix.Translation((.112, 0, 0)), 24); lathe("glass", [(0, 1.6665), (.0016, 1.6672), (.0021, 1.6688), (.0014, 1.6708), (0, 1.6725)], Matrix.Translation((.112, 0, 0)), 14);  # half full, with a drop about to fall (N453)
rod("white", (.112, 0, 1.612), (.112, 0, 1.600), .0075, .001, 28)
place[0] = Matrix(); hose("tubing", [(.66, .438, 1.60), (.660, .434, 1.50), (.662, .418, 1.36), (.660, .424, 1.18)], .0022, n=10); box("paper", (.660, .424, 1.18), (.012, .022, .052), .004); rod("blue", (.648, .424, 1.188), (.664, .424, 1.188), .0095, .0015, 20)  # from the roller clamp on: AnaesthesiaStation.Fall; it hangs slack, as tubing that was coiled in its pack does (N286)

# Device trolley: electrosurgical unit on top, suction unit with two jars below.
stand("trolley", 1.54, -.44, -80)   # its lower shelf lies behind the menu in the closure view: matt grey, nothing white on it
for x in (-.24, .24):
    for y in (-.19, .19): rod("steel", (x, y, .09), (x, y, .93 if y < 0 else .905), .0125); caster(x, y, .038, .6 * x + y)
for z in (.16, .50, .86):  # pressed trays with a turned-up edge: they were bare boards (N601)
    bm = bmesh.new(); bm.faces.new([bm.verts.new((sx * .244 + .0148 * math.cos(math.radians(q0 + 15 * k)), sy * .194 + .0148 * math.sin(math.radians(q0 + 15 * k)), z + .008)) for sx, sy, q0 in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)) for k in range(7)]); low = bmesh.ops.extrude_face_region(bm, geom=bm.faces[:])["geom"]
    for v in low:
        if isinstance(v, bmesh.types.BMVert): v.co.z -= .016
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); put("grey", bm, Matrix())
    # The edge is one piece with round corners: four bars met in points like folded paper (N839).
    bm = bmesh.new(); rows = []
    for grow, up in ((-.0012, -.008), (0, -.0068), (0, .0166), (-.0008, .018), (-.0042, .018), (-.005, .0166), (-.005, .006)):
        r = .016 + grow; rows.append([bm.verts.new((sx * .244 + r * math.cos(math.radians(q0 + 15 * k)), sy * .194 + r * math.sin(math.radians(q0 + 15 * k)), z + up)) for sx, sy, q0 in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)) for k in range(7)])
    for lower, upper in zip(rows, rows[1:]):
        for k in range(28): q = (k + 1) % 28; bm.faces.new((lower[k], lower[q], upper[q], upper[k]))
    put("grey", bm, Matrix())
# The rear posts and their crossbar are one bent tube (N523).
hose("steel", [(s * (.215 + .025 * math.cos(math.radians(q))), .19, .905 + .025 * math.sin(math.radians(q))) for s, turn in ((-1, range(0, 91, 15)), (1, range(90, -1, -15))) for q in turn][:7] + [(s * x, .19, .93) for s, xs in ((-1, (.208, .198, .180, .150, .100)), (1, (0, .100, .150, .180, .198, .208))) for x in xs] + [(.215 + .025 * math.cos(math.radians(q)), .19, .905 + .025 * math.sin(math.radians(q))) for q in range(90, -1, -15)], .0125, n=24)  # points grow apart slowly, or the curve swings back at the bend
for x in (-.24, .24): lathe("dark", [(.0128, 0), (.0140, .0006), (.0140, .009), (.0125, .0125), (.008, .0148), (0, .0155)], Matrix.Translation((x, -.19, .921)), 32)  # end caps: the cut tubes ended in white discs (N505)
joint("dark", 0, .01, .8935, .40, .34, .010); joint("seam", 0, .03, .548, .40, .30, .016)  # cover on base (N603)
vented("grey", (0, .01, .950), (.40, .34, .150), .010, [((0, 0, 1), (1, 0, 0), (0, 1, 0), [-.098 + .014 * k for k in range(15)], .0070, .085, .145)] + [((s, 0, 0), (0, 0, 1), (0, 1, 0), [-.045 + .013 * k for k in range(7)], .0065, .015, .115) for s in (-1, 1)]); box("dark", (0, -.162, .950), (.385, .008, .135), .003)
# Ventilation slots and cover screws: with bare sides and top it read as an empty box (N533).
for s in (-1, 1):
    for y in (-.115, .150): rod("steel", (s * .199, y, .950), (s * .2020, y, .950), .0052, .0012, 20)
# A dark window under a coloured strip per output (a coloured frame round it looked like a toy, N504), lit dashes as on a unit that waits: no power is shown, since a number could be read as a setting (N314).
for k, m in enumerate(("blue", "orange")):
    x = -.115 + .115 * k; plate(m, (x, -.1663, 1.0045), .092, .0075); plate("knob", (x, -.1663, .983), .092, .031); plate("dark", (x, -.1666, .983), .087, .026)
    for s in (-1, 1): plate("display", (x + .020 * s, -.1669, .983), .020, .0052)
for k in range(3): rod("knob", (.085 + .040 * k, -.165, .985), (.085 + .040 * k, -.183, .985), .0135, .005, 28); plate("dial", (.085 + .040 * k, -.1833, .9895), .0016, .0070)  # with a pointer line; plain and well rounded: ribs and sharp rims broke into white dots (N315)
for k in range(5):   # sockets with a dark hole, two of them taken by plugs, and the switch in the middle: five equal discs did not tell which is which (N524)
    x = -.150 + .072 * k; face = aim((x, -.1655, .912), (x, -.180, .912))[0]
    if k == 2: box("knob", (x, -.1675, .912), (.026, .006, .018), .002); plate("display", (x, -.1707, .9165), .006, .0016); continue
    lathe("socket", [(.0128, 0), (.0128, .0045), (.0116, .0060), (.0088, .0060), (.0080, .0050), (.0078, .0012)], face, 32); lathe("dark", [(.0079, .0014), (0, .0014)], face, 32)
    if k % 2: lathe("knob", [(.0070, .001), (.0070, .0100), (.0060, .0120), (.0042, .0135), (0, .0135)], face, 28)
# Leads of the electrosurgical unit (N302): the black one ends in the handpiece, which waits in its holster on the post; the blue one runs over the floor and
# goes up under the table top to the return plate (over the edge it stuck through the drape), round the foot of the stand that comes with the removed spleen (22 cm about (.67, -.15)): it ran through it (N908). Before, both came out of the unit and went back into it.
hose("dark", [(-.078, -.176, .912), (-.081, -.225, .902), (-.112, -.246, .845), (-.178, -.252, .812), (-.236, -.246, .855), (-.262, -.232, .970), (-.262, -.214, 1.035), (-.262, -.208, 1.00)], .0032)
rod("grey", (-.262, -.208, .835), (-.262, -.208, .945), .015, .003, 28); rod("orange", (-.262, -.208, .930), (-.262, -.208, 1.005), .0065, .002, 14)
out = place[0] @ Vector((.066, -.176, .912)); place[0], keep = Matrix(), place[0]
under(hose("blue", [out, out + Vector((-.045, 0, -.006)), out + Vector((-.075, .004, -.19)), out + Vector((-.070, .012, -.62)), (1.24, -.420, .055), (1.13, -.425, .010), (1.00, -.445, .006), (.86, -.467, .006), (.72, -.478, .006), (.55, -.455, .006), (.44, -.39, .012), (.385, -.32, .10), (.355, -.26, .30), (.335, -.23, .46), (.297, -.222, .555), (.2885, -.22, .605), (.2885, -.22, .640), (.284, -.22, .652), (.278, -.22, .652)], .0030), .0030); rod("grey", (.2745, -.22, .652), (.2845, -.22, .652), .0065, .002, 16)  # up between the rail and the table, into a socket: it ran through the rail and ended in the air
place[0] = keep
rod("steel", (-.24, .190, .270), (.24, .190, .270), .0055, .001, 20)
box("white", (0, .03, .610), (.40, .30, .190), .016); plate("grey", (0, -.1206, .640), .36, .090); G = Matrix.Translation((-.11, -.134, .642)) @ FACE
lathe("dark", [(.032, -.0136), (.032, .006), (.029, .006)], G, 28); disc("paper", .029, -.002, .002, G); box("dark", G @ Vector((.008, .006, .0032)), (.024, .0020, .001), 0, FACE @ Matrix.Rotation(.7, 4, "Z")); rod("red", (.02, -.120, .642), (.02, -.134, .642), .011, .001, 14)  # its raised plate had a ragged side: the contact shade is coarser than 5 mm (N893)
for x in (-.11, .10):
    if x > 0: group[0] = "trolley fluid|"; lathe("fluid", [(0, .180), (.0728, .180), (.0728, .220), (0, .220)], Matrix.Translation((x, -.02, 0)), 64); group[0] = "trolley|"  # raised by RoomLife (N316)
    lathe("glass", [(0, .170), (.068, .170), (.073, .176), (.076, .336), (0, .338)], Matrix.Translation((x, -.02, 0)), 64); lathe("red" if x > 0 else "blue", [(0, .362), (.050, .3612), (.066, .3600), (.0735, .3575), (.0768, .3530), (.0775, .3480), (.0775, .3360), (.0768, .3342), (.072, .334)], Matrix.Translation((x, -.02, 0)), 60); lathe("steel", [(.0797 + .0045 * math.cos(math.pi * k / 4), .270 + .0045 * math.sin(math.pi * k / 4)) for k in range(8, -1, -1)], Matrix.Translation((x, -.02, 0)), 40); disc("grey", .0690, .180, .182, Matrix.Translation((x, -.02, 0)))
    # The clear wall showed only against its own print, and the lid hung over the steel ring (N887): a thick lip carries the lid. By eye.
    lathe("glass", [(.0755, .312), (.0772, .314), (.0772, .334)], Matrix.Translation((x, -.02, 0)), 64)
    # The ring is bent from round rod: a flat band stood in one shade all round, like a strip of grey paper (N861).
    # The ring that holds the jar is welded to a bar between the rear posts: it hung in the air (N612).
    for s in (-1, 1): rod("steel", (x + s * .058, .031, .270), (x + s * .058, .190, .270), .0035, .001, 16)
    for ml in range(250, 2001, 250):  # scale by the jar's own size: the fluid is 72.8 mm wide from its middle and stands on z = .180; what the steel ring covers is left out (N838)
        z = .180 + ml * 1e-6 / (math.pi * .0728 ** 2); wall_ = .0734 + .003 * (z - .176) / .16
        if .258 < z < .280: continue
        printed("seam", wall_, z, z + .0016, 14 if ml % 500 == 0 else 7, Matrix.Translation((x, -.02, 0)))
        if ml % 500 == 0: text("seam", str(ml), .0105, Matrix.Translation((x, -.02 - wall_ - .0002, z + .0008)) @ FACE, wall_ + .0002, .033)
    for k in range(30): a = 2 * math.pi * k / 30; box("red" if x > 0 else "blue", (0, 0, 0), (.0030, .0046, .0115), .0008, Matrix.Translation((x, -.02, .3420)) @ Matrix.Rotation(a, 4, "Z") @ Matrix.Translation((.0778, 0, 0)))  # round rim with grips: the lids were bare discs (N580)
    for q in (-.026, .016): lathe("grey", [(.0135, .3585), (.0135, .3635), (.0100, .3655), (.0100, .3760), (.0088, .3780), (0, .3780)], Matrix.Translation((x + q, -.02, 0)), 28)  # ports: the hoses stuck in the bare lids (N546)
hose("tubing", [(.074, -.02, .370), (.074, -.022, .394), (.055, -.045, .418), (.010, -.070, .428), (-.050, -.060, .422), (-.088, -.032, .404), (-.094, -.02, .370)], .0065, bend=.07); hose("tubing", [(-.136, -.02, .370), (-.137, -.022, .392), (-.150, -.055, .418), (-.160, -.140, .405), (-.172, -.240, .320), (-.120, -.285, .215), (.03, -.285, .17), (.16, -.275, .24), (.205, -.255, .42), (.165, -.20, .552), (.150, -.124, .560)], .0065, bend=.07); rod("steel", (.150, -.116, .560), (.150, -.142, .560), .009, .001, 16)  # to the port of the pump (N303); out between the posts: it ran through one

# Instrument table under a sterile cloth, with bowls, wrapped sets and a tray. A square cloth hangs straight along the sides and falls into deep cone-shaped
# folds at the corners, where its tips reach lowest; its hem is folded over twice and sewn.
stand("set table", 1.30, -1.38, -90); L, D, Z = .60, .30, .90; N = 420; folds = random.Random(5); waves = [(k, folds.uniform(0, 6.28), folds.uniform(.35, 1) * (9 / k) ** .7) for k in (3, 5, 8, 11, 14, 19, 26, 34)]
def cloth(k, s, thick=0):
    """Point k round the cloth, s metres down from the table edge measured along the cloth."""
    q = 2 * (L + D) * 2 * k / N; sides = ((-L, -D, 1, 0, 2 * L), (L, -D, 0, 1, 2 * D), (L, D, -1, 0, 2 * L), (-L, D, 0, -1, 2 * D)); i = 0
    while q > sides[i][4]: q -= sides[i][4]; i += 1
    x0, y0, dx, dy, l = sides[i]; near = min(q, l - q); corner = math.exp(-(near / .075) ** 2); r = .05; out = (dy, -dx); t = 2 * math.pi * k / N
    # Folds of one width all round looked cut with a pastry wheel: they crowd together in some places and leave the cloth nearly flat in others, and the hem hangs lower here than there (N767).
    lean = t + .16 * math.sin(2 * t + 1.1) + .07 * math.sin(5 * t + 4.0); few = .42 + .58 * max(corner, .5 + .5 * math.sin(3 * t + .4) * math.sin(4 * t + 2.2)) ** 2
    wave = few * sum(a * math.sin(n * lean + p) for n, p, a in waves[:-1]) / 2.6; hang = .014 * math.sin(2 * t + 2.0) + .007 * math.sin(7 * t + .6); grown = min(1, max(0, s - .05) / .45); drop = .52 + .13 * corner + .012 * wave + hang
    s = s * drop / .55; t_ = min(s / .012, math.pi / 2); push = .012 * math.sin(t_) + grown * (.030 + .034 * wave * (1 - .5 * corner) + .085 * corner) + thick
    x, y = x0 + dx * q, y0 + dy * q; cx, cy = max(-L + r, min(L - r, x)), max(-D + r, min(D - r, y)); d = Vector((x - cx, y - cy)); d = d.normalized() if d.length > 1e-6 else Vector(out)
    return (cx + d.x * (r + push), cy + d.y * (r + push), Z - .012 * (1 - math.cos(t_)) - max(0, s - .012 * math.pi / 2))  # a quarter round over the edge: with three flat steps the turn at the corners was over 40 degrees, and the light on the top ended there as if cut with a knife (N806)
def skirt(material, levels, close=False):
    bm = bmesh.new(); rows = [[bm.verts.new(cloth(k, s, thick)) for k in range(N)] for s, thick in levels]
    for a, b in zip(rows, rows[1:]):
        for k in range(N): bm.faces.new((a[k], b[k], b[(k + 1) % N], a[(k + 1) % N]))
    if close:
        bm.faces.new(rows[0][::-1])
        # A cloth out of its pack keeps the creases of its folding; without them the top looked like a painted board (N995). They only go down: what lies on the table stands just above.
        dip = lambda d: .0013 * math.exp(-(d / .0040) ** 2); creases = [(0, q) for q in (-.215, .205)] + [(1, .012)]
        for i, q in creases:
            for t in (-.0100, -.0050, -.0025, 0, .0025, .0050, .0100):
                top = [f for f in bm.faces if all(v.co.z > Z - 1e-5 for v in f.verts)]; at, n = Vector((0, 0, Z)), Vector((0, 0, 0)); at[i], n[i] = q + t, 1
                bmesh.ops.bisect_plane(bm, geom=top + list({e for f in top for e in f.edges}) + list({v for f in top for v in f.verts}), dist=1e-6, plane_co=at, plane_no=n)
        for v in bm.verts:
            if v.co.z > Z - 1e-5: v.co.z -= max(dip(v.co[i] - q) for i, q in creases)
    put(material, bm)
skirt("cloth", [(0, -.012), (0, 0), (.004, 0), (.008, 0), (.012, 0), (.016, 0), (.0205, 0), (.03, 0), (.05, 0)] + [(.05 + .0265 * i, 0) for i in range(1, 18)] + [(.497, 0), (.513, .0022), (.5168, .0022), (.5190, .0017), (.5212, .0022), (.549, .0022), (.551, 0), (.549, -.002)], True)
# The fold rises gently: at a sharp step the shadow split open into a row of light dashes (N283). The seam is a shallow groove all round; single stitches
# were thinner than a pixel from everywhere the camera goes and flickered as dashes (N297).
for x in (-.52, .52):
    for y in (-.22, .22): rod("steel", (x, y, .08), (x, y, .60), .014); caster(x, y, .038, x)
def bowl(r, h, wall=.0011):
    """Pressed bowl: a flat floor that turns into the wall in one curve, and a rolled rim; the outside apart from the rest, and closed: as an open sheet its faces were turned inwards. Long flat strips of wall broke the mirrored room into triangles (N653). Outside the flat foot is wider: the first centimetre of the curve stood 2 mm over the cloth, and light fell under it (N911)."""
    side = [(r * (.46 + .50 * math.sin(math.radians(a)) ** .9), .0016 + h * .94 * (1 - math.cos(math.radians(a)))) for a in range(10, 91, 10)]
    rim = [(r * .96 + .0030 + .0030 * math.cos(math.radians(a)), h * .94 + .0036 + .0030 * math.sin(math.radians(a))) for a in range(-60, 181, 40)]
    out = [(0, .0004), (r * .54, .0004)] + side[1:] + rim[:1]
    return out + [(max(0, x - .0003), z + .0003) for x, z in out[::-1]], rim + [(x - wall, z + wall * .4) for x, z in side[::-1]] + [(r * k, .0016 + wall) for k in (.44, .22)] + [(0, .0016 + wall)]
for x, y, r, h in ((-.42, .10, .085, .060), (-.25, .13, .065, .050)):
    for m, part in zip(("basin", "steel"), bowl(r, h)): lathe(m, part, Matrix.Translation((x, y, Z)), 48)  # seen from above the outside mirrors the cloth, which the room's reflection does not hold: grey, it was lighter than the cloth and cut the bowl off from it (N911)
    # The wall leans far out over a small foot: the lamps' shadow begins a centimetre beside the foot, and the bowl hung over a light strip (N911). Twice as many layers as elsewhere, out past the rim: from above, the rim hides all the cloth further in.
    shade([[[(x + r * m * math.cos(t), y + r * m * math.sin(t)) for t in (2 * math.pi * i / 40 for i in range(40))]] for m in (.56, .59, .63, .67, .72, .77, .82, .87, .92, .97, 1.02, 1.07, 1.13, 1.20)], Z - .0008, group[0])
def dish(material, centre, l, w, h, liner, r=.022, wall=.0012):
    """Pressed tray: a floor with round corners, a leaning wall and a rolled rim, in one piece, with a cloth cut to its floor. Under a rim of 5 mm a sliver of the dark wall showed as dots (N671)."""
    def ring(grow, z):
        a, b, c = l / 2 + grow, w / 2 + grow, r + grow; return [(sx * (a - c) + c * math.cos(math.radians(q0 + 90 * k / 8)), sy * (b - c) + c * math.sin(math.radians(q0 + 90 * k / 8)), z) for sx, sy, q0 in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)) for k in range(9)]
    levels = [(-.010, 0), (-.004, .0010), (0, .0045), (.003, h - .003)] + [(.0058 + .0034 * math.cos(math.radians(t)), h + .0034 * math.sin(math.radians(t))) for t in (-35, -8, 20, 48, 76, 110, 145, 175)] + [(.003 - wall, h - .003), (-wall, .0055), (-.0045, .0022), (-.010, .0016)]
    bm = bmesh.new(); rows = [[bm.verts.new(p) for p in ring(g, z)] for g, z in levels]
    for a, b in zip(rows, rows[1:]):
        for k in range(len(a)): q = (k + 1) % len(a); bm.faces.new((a[k], a[q], b[q], b[k]))
    bm.faces.new(rows[0][::-1]); bm.faces.new(rows[-1]); put(material, bm, Matrix.Translation(centre))
    # The cloth keeps the creases of its folding and climbs the wall unevenly; flat and cut to the floor it looked like paint (N840). Creases and waves only go down: the shades of the instruments lie flat just above.
    hx, hy, c = l / 2 - .0105, w / 2 - .0105, r - .0105; folds_x, folds_y = (-.064, .069), (.006,); dip = lambda d: .0014 * math.exp(-(d / .0036) ** 2)
    def lines(half, creases):
        fine = {round(s * (half - t), 5) for s in (-1, 1) for t in (0, .0015, .004, .0075, .0115)} | {round(q + t, 5) for q in creases for t in (-.0085, -.0045, -.0022, 0, .0022, .0045, .0085)}; at = -half
        while at < half: at += .019; fine |= {round(at, 5)} if at < half and min(abs(at - f) for f in fine) > .007 else set()
        return sorted(fine)
    def lie(x, y): return .0072 - max(dip(x - q) for q in folds_x) - dip(y - folds_y[0]) - .0011 * (.5 - .5 * math.sin(61 * x + 23 * y + 1) * math.cos(47 * y - 19 * x))
    xs, ys = lines(hx, folds_x), lines(hy, folds_y); bm = bmesh.new(); grid = []; nx, ny = len(xs), len(ys)
    for y in ys:
        grid.append([])
        for x in xs:
            u, v = abs(x) - (hx - c), abs(y) - (hy - c); reach = math.hypot(u, v); f = min(1, c / reach) if u > 0 and v > 0 else 1; px, py = (math.copysign(hx - c + u * f, x), math.copysign(hy - c + v * f, y)) if f < 1 else (x, y); grid[-1].append(bm.verts.new((px, py, lie(px, py))))
    for j in range(ny - 1):
        for i in range(nx - 1): bm.faces.new((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]))
    edge = grid[0][:-1] + [row[-1] for row in grid[:-1]] + grid[-1][:0:-1] + [row[0] for row in grid[:0:-1]]; rows = [edge]; out = []
    for v in edge:
        u, t = abs(v.co.x) - (hx - c), abs(v.co.y) - (hy - c); d = Vector((max(u, 0), max(t, 0), 0)) if u > 0 and t > 0 else Vector((1, 0, 0)) if u >= c - 1e-6 else Vector((0, 1, 0)); d.normalize(); out.append(Vector((math.copysign(d.x, v.co.x), math.copysign(d.y, v.co.y), 0)))
    climb = [.0012 + .0060 * (.5 + .5 * math.sin(4.1 * math.atan2(v.co.y, v.co.x) + 21 * v.co.x + 2)) ** 1.6 for v in edge]; lean = lambda z: -.0012 + .003 * (z - .0055) / (h - .0085) - .0006
    for step in range(5):
        row = []
        for v, d, e in zip(edge, out, climb): z = (.0076, .0072 + .55 * e, .0072 + e, .0071 + e, .0030)[step]; grow = .0070 if step in (0, 4) else .0105 + lean(z) - (.0008 if step < 3 else 0); row.append(bm.verts.new((v.co.x + d.x * grow, v.co.y + d.y * grow, z)))
        rows.append(row)
    for a, b in zip(rows, rows[1:]):
        for k in range(len(a)): q = (k + 1) % len(a); bm.faces.new((a[q], a[k], b[k], b[q]))
    bm.faces.new(rows[-1]); bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); assert all(len(e.link_faces) == 2 for e in bm.edges); put(liner, bm, Matrix.Translation(centre))
# One pressed tray with a rolled rim; four bars had left open corners, and the bare floor beside the cloth shone as a white line (N495).
dish("steel", (.02, -.02, Z + .0005), .40, .27, .022, "linen")
def taper(a, b, ra, rb, n=12):
    m, l = aim(a, b); lathe("instrument", [(0, 0), (ra, 0), (rb, l * .97), (0, l)], m, n)


def blade(a, b, side, wide=.0080, tip=.0030):
    """Half of a pair of scissors: thick at the back, thin at the cutting edge, tapering to a rounded tip. As a flat bar it was one white strip with a stepped end (N705). Closed, the blades cover each other: with the back of the upper one in the middle, its dark side was a dotted line (N808)."""
    m, l = aim(a, b); bm = bmesh.new(); rows = []; n = 9
    for i in range(n + 1):
        t = i / n; w = (tip + (wide - tip) * (1 - t) ** .8) * (1 if t < .9 else math.sqrt(max(.04, 1 - ((t - .9) / .1) ** 2))); back = -side * w * .55; front = back + side * w
        rows.append([bm.verts.new((back + (front - back) * f, h, l * t)) for f, h in ((0, 0), (.12, .0011), (.45, .0012), (1, 0), (.45, -.0006), (.12, -.0006))])
    k = len(rows[0])
    for a_, b_ in zip(rows, rows[1:]):
        for q in range(k): bm.faces.new((a_[q], a_[(q + 1) % k], b_[(q + 1) % k], b_[q]))
    bm.faces.new(rows[0][::-1]); bm.faces.new(rows[-1]); bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:]); put("instrument", bm, m)


# Each keeps to its own place: at 48 mm the rings of neighbours ran through each other (N494).
# Darker than the poles, as matt instruments look beside them: in the steel of the poles a shank two pixels wide was one white line (N807).
# Ringed instruments lying side by side: haemostats of two lengths, a needle holder with short jaws, scissors with flat blades (N421; they were crossed grey rods).
for k, (kind, long) in enumerate((("clamp", .180), ("clamp", .180), ("clamp", .140), ("needle", .165), ("scissors", .170), ("scissors", .145))):
    x = -.125 + .058 * k; m = Matrix.Translation((x, -.02, Z + .0100)) @ Matrix.Rotation(random.uniform(-.05, .05), 4, "Z"); lock = long * {"clamp": .60, "needle": .72, "scissors": .52}[kind] - .098; tip = long - .098; turn_ = Matrix.Rotation(math.atan2(m[1][0], m[0][0]), 4, "Z")
    for s in (-1, 1):
        hose("instrument", [m @ Vector((s * .0125 + .0112 * math.cos(t), -.085 + .0135 * math.sin(t), 0)) for t in (2 * math.pi * q / 12 for q in range(13))], .0024, n=10); taper(m @ Vector((s * .0085, -.074, 0)), m @ Vector((-s * .0012, lock + .003, .0008 * s)), .0026, .0036)
        if kind == "scissors": blade(m @ Vector((-s * .0016, lock - .002, .0011 * s)), m @ Vector((-s * .0004, tip, .0007 * s)), -s)
        else: taper(m @ Vector((-s * .0016, lock - .002, 0)), m @ Vector((-s * .0007, tip, .0035 if kind == "clamp" and k % 2 else 0)), .0034 if kind == "needle" else .0030, .0018 if kind == "needle" else .0012)
    # The cloth is dark close along what lies on it: without that the instruments looked drawn on it (N863). The lamps' shadow is too coarse for bars this thin.
    lies = [(m @ Vector((s * .0085, -.074, 0)), m @ Vector((-s * .0012, lock, 0)), .0026, .0036) for s in (-1, 1)] + [(m @ Vector((0, lock, 0)), m @ Vector((0, tip, 0)), .0046, .0024)]; layers = []
    for w in (.0002, .0007, .0013, .0020, .0028, .0038, .0050):
        faces = []
        for a, b, ra, rb in lies: d = (b - a).normalized(); n_ = Vector((-d.y, d.x, 0)); a, b = a - d * w, b + d * w; faces.append([Vector((q.x, q.y, 0)) for q in (a - n_ * (ra + w), b - n_ * (rb + w), b + n_ * (rb + w), a + n_ * (ra + w))])
        for s in (-1, 1):
            ring_ = [[m @ Vector((s * .0125 + (.0112 + e * (.0024 + w)) * math.cos(t), -.085 + (.0135 + e * (.0024 + w)) * math.sin(t), 0)) for t in (2 * math.pi * q / 16 for q in range(16))] for e in (-1, 1)]
            faces += [[Vector((q.x, q.y, 0)) for q in (ring_[0][i], ring_[1][i], ring_[1][(i + 1) % 16], ring_[0][(i + 1) % 16])] for i in range(16)]
        layers.append(faces)
    shade(layers, Z + .0069, group[0])
    box("instrument", m @ Vector((0, lock, .0004)), (.0098, .0145, .0062), .0024, turn_); lathe("instrument", [(.0027, 0), (.0027, .0004), (.0022, .0008), (0, .0008)], Matrix.Translation(m @ Vector((0, lock, .0034))), 20)
    if kind == "scissors": box("dark", m @ Vector((0, lock, .00425)), (.0040, .0006, .0001), 0, turn_ @ Matrix.Rotation(.6, 4, "Z"))  # slot of the screw
    else:  # two arms that pass each other: one bar hung between the shanks (N652). Teeth of half a millimetre between them broke into black dots.
        for s in (-1, 1): taper(m @ Vector((s * .0076, -.060 - .0012 * s, .0002 + .0006 * s)), m @ Vector((-s * .0024, -.060 - .0012 * s, .0002 + .0006 * s)), .0017, .0014)  # round: a flat upper side shone as a white block (N704)
def folded(material, x, y, z, sx, sy, h, turn=0, layers=3):
    """Cloth folded to a flat packet: three layers that do not lie quite on each other, the folds round at the front, the top sagging between them (N420)."""
    for q in range(layers):
        bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1); bm.transform(Matrix.Diagonal((sx + linen_.uniform(-.010, .004), sy + linen_.uniform(-.012, .004), h / layers * .98, 1)))
        bmesh.ops.bevel(bm, geom=bm.edges[:], offset=h * .465 / layers, segments=3, profile=.5, affect="EDGES")
        long = [e for e in bm.edges if e.calc_length() > .1]; bmesh.ops.subdivide_edges(bm, edges=long, cuts=3, use_grid_fill=True); a, b, c = (linen_.uniform(0, 6.28) for _ in range(3))
        for v in bm.verts: v.co.z += h * .07 * (math.sin(17 * v.co.x + a) + math.sin(23 * v.co.y + b) + .6 * math.sin(41 * v.co.x + 29 * v.co.y + c)); v.co.y += .003 * math.sin(31 * v.co.x + b); v.co.x += .003 * math.sin(27 * v.co.y + c)
        put(material, bm, Matrix.Translation((x + linen_.uniform(-.003, .003), y + linen_.uniform(-.003, .003), z + h * (q + .5) / layers)) @ Matrix.Rotation(turn + linen_.uniform(-.012, .012), 4, "Z"))


def wrapped(x, y, z, sx, sy, h, turn):
    """Instrument set in a cloth: soft uneven body, the two side flaps folded in, the last flap laid over them with its tip to the front and taped (N661)."""
    spin = Matrix.Translation((x, y, z)) @ Matrix.Rotation(turn, 4, "Z"); a, b, c = (linen_.uniform(0, 6.28) for _ in range(3))
    def soft(p): q = p.z / h + .5; return Vector((p.x * (1 + .012 * math.sin(3 * q + a)), p.y * (1 + .014 * math.sin(4 * q + b)), p.z + q * .0022 * (math.sin(19 * p.x + a) + math.sin(23 * p.y + b) + .6 * math.sin(37 * p.x - 31 * p.y + c))))
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1); bm.transform(Matrix.Diagonal((sx, sy, h, 1))); bmesh.ops.bevel(bm, geom=bm.edges[:], offset=.010, segments=4, profile=.5, affect="EDGES")
    bmesh.ops.subdivide_edges(bm, edges=[e for e in bm.edges if e.calc_length() > .02], cuts=5, use_grid_fill=True)
    for v in bm.verts: v.co = soft(v.co)
    put("linen", bm, spin)
    X, Y = sx / 2, sy / 2
    def flap(corners, lift):  # a sheet in quads that lies on the body, folded over its edge where the corners go past it
        p00, p10, p11, p01 = (Vector(q) for q in corners); bm = bmesh.new(); n = 9; rows = []
        for i in range(n + 1):
            row = []
            for k in range(n + 1):
                u, v = i / n, k / n; q = (p00 * (1 - u) + p10 * u) * (1 - v) + (p01 * (1 - u) + p11 * u) * v; edge = min(1, 9 * min(v, 1) if v < .5 else 9 * (1 - v)); row.append(bm.verts.new(soft(Vector((q.x, q.y, h / 2))) + Vector((0, 0, lift * (.55 + .45 * edge) + .0006 * math.sin(40 * q.x + 25 * q.y + b)))))
            rows.append(row)
        for r0, r1 in zip(rows, rows[1:]):
            for k in range(n): bm.faces.new((r0[k], r1[k], r1[k + 1], r0[k + 1]))
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
        if sum(f.normal.z for f in bm.faces) < 0: bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
        mid = sum((v.co for v in bm.verts), Vector()) / len(bm.verts)
        for out, down in ((.0030, .0006), (.0035, lift + .0006)):  # the turned hem rolls over and runs out on the cloth below: a sheer edge was in its own shade and read as a black line
            rim = [e for e in bm.edges if e.is_boundary]; new = bmesh.ops.extrude_edge_only(bm, edges=rim)["geom"]
            for v in new:
                if isinstance(v, bmesh.types.BMVert): away = Vector((v.co.x - mid.x, v.co.y - mid.y, 0)).normalized(); v.co += away * out - Vector((0, 0, down))
        put("linen", bm, spin)
    for s in (-1, 1): flap(((s * (X - .011), -Y + .013), (s * (X - .011), Y - .013), (s * .012, Y * .30), (s * .012, -Y * .42)), .0016)
    flap(((-X + .018, Y - .012), (X - .018, Y - .012), (.020, -Y * .52), (-.020, -Y * .52)), .0032)
    put_tape(spin, soft(Vector((0, -Y * .52, h / 2))) + Vector((0, 0, .0042)))


def put_tape(spin, p):  # in several quads: the app draws a part with eight corners as a box, and two plain strips have eight
    bm = bmesh.new(); bmesh.ops.create_grid(bm, x_segments=1, y_segments=4, size=.5); bm.transform(Matrix.Diagonal((.019, .058, 1, 1))); print_flat("card", bm, spin @ Matrix.Translation(p) @ Matrix.Rotation(.05, 4, "X"))


linen_ = random.Random(661)
for x, y, sx, sy, sz, turn_ in ((.42, .08, .26, .20, .070, .05), (.41, .08, .20, .16, .050, -.08)):
    z = Z + (.035 if sx > .22 else .095); wrapped(x, y, z, sx, sy, sz, turn_)
for k in range(3): folded("cotton", .42, -.17, Z + .001 + .021 * k, .108, .108, .021, .06 * k, 2)  # swabs of folded gauze; four plain slabs looked like boards, layers of 4 mm like a comb (N663)

# Drawer cart with a row of bins against the far wall.
stand("far side", 2.20, -.55); box("white", (0, 0, .52), (.66, .46, .78), .020); box("white", (0, 0, .925), (.72, .52, .030), .012)
for k, (z, h) in enumerate(((.845, .085), (.745, .085), (.645, .085), (.515, .145), (.300, .245))): box("teal", (0, -.231, z), (.58, .014, h), .005); box("steel", (0, -.243, z + h * .22), (.20, .012, .014), .004); box("steel", (-.21, -.2392, z + h * .2), (.078, .0024, .030), .001); plate("paper", (-.21, -.2407, z + h * .2), .070, .022); plate("dark", (-.217, -.2410, z + h * .2 + .0035), .044, .0044); plate("seam", (-.212, -.2410, z + h * .2 - .0050), .054, .0026)  # card in a holder, with a name (N602)
for x in (-.28, .28):
    for y in (-.17, .17): caster(x, y, .045, x + y)
for x in (-.30, .30): rod("steel", (x, .19, .94), (x, .19, 1.50), .011)
for z in (1.17, 1.33): box("wire", (0, .17, z - .006), (.62, .11, .022), .003)
for k in range(10):
    x, z = -.244 + .122 * (k % 5), (1.215, 1.375)[k // 5]; box("glass", (x, .165, z), (.112, .10, .080), .006)
    # packs stand side by side and lean a little; each bin has its own kind (N591)
    rnd = random.Random(40 + k); mix = (("paper", "paper", "white"), ("linen", "paper", "linen"), ("blue", "paper", "blue"), ("paper", "white", "seam"), ("orange", "paper", "paper"))[(k * 3) % 5]; n = rnd.randint(6, 9); w = .094 / n
    for i in range(n):
        tall = rnd.uniform(.040, .058); box(mix[rnd.randrange(3)], (x - .047 + w * (i + .5), .170 - rnd.uniform(0, .006), z - .037 + tall / 2), (w * rnd.uniform(.62, .86), .078, tall), 0, Matrix.Rotation(rnd.uniform(-.10, .10), 4, "Y"))
    plate("paper", (x, .1146, z + .020), .058, .021); plate("dark", (x - .006, .1144, z + .0245), .036, .0040); plate("seam", (x, .1144, z + .0165), .047, .0022)  # a flat label with a name
rod("orange", (-.24, -.08, .94), (-.24, -.08, 1.06), .062, .006, 60); rod("red", (-.24, -.08, 1.06), (-.24, -.08, 1.075), .064, .004, 48); [printed(m, .0620 * k, a, b, half, Matrix.Translation((-.24, -.08, 0))) for m, k, a, b, half in (("paper", 1.006, .968, 1.034, 46), ("red", 1.014, 1.016, 1.0345, 46), ("seam", 1.014, 1.001, 1.009, 30), ("grey", 1.014, .9925, .9953, 41), ("grey", 1.014, .9865, .9893, 38), ("grey", 1.014, .9805, .9833, 41), ("grey", 1.014, .9745, .9773, 22))];  # labelled (N550)
bottle("glass", .02, .02, .94, .034, .19, "white", True); bottle("red", .12, .04, .94, .034, .17); bottle("white", .22, .02, .94, .040, .15)

linen_ = random.Random(11)
# Wire rack with suture boxes and folded linen.
stand("far side", 2.24, -1.62)
for x in (-.46, .46):
    for y in (-.19, .19): rod("steel", (x, y, .09), (x, y, 1.75), .0115); caster(x, y, .038, x)
for z in (.22, .62, 1.00, 1.32, 1.66):
    for y in (-.19, .19): box("wire", (0, y, z - .010), (.92, .012, .032), .003)  # matt lip, several pixels high: a bright wire broke into white steps (N339)
    for x in (-.46, .46): box("wire", (x, 0, z - .010), (.012, .38, .032), .003)
    box("wire", (0, 0, z), (.91, .37, .006), 0)
# Three printed lines a box in place of one grey field (N506). The print is flat and lies close on the box: as thin bars, or 0.8 mm off it, its upper edges broke into dashes (N498).
stack_ = random.Random(532)
for row, z in enumerate((1.00, 1.32)):
    for k in range(7):
        x = -.385 + .128 * k + stack_.uniform(-.0025, .0025); y = -.05 + stack_.uniform(-.008, .008)   # put there by hand: no two stacks stand in line (N532); two boxes of one stack do, or their narrow step broke into teeth
        tall_ = {(0, 2): 1, (1, 1): 1, (1, 4): 0, (0, 5): 1}.get((row, k), 2)
        # One body for the whole stack, with rounded edges and a printed joint: the groove between two rounded boxes broke into dashes (N654).
        if tall_: box("card", (x, y, z + .006 + .0805 * tall_ / 2), (.118, .20, .0805 * tall_), .0016)
        for q in range(1, tall_): plate("grey", (x, y - .1003, z + .006 + .0805 * q), .1148, .0022)
        for q in range(tall_):  # some are used up: fourteen full pairs looked like a print (N599)
            h = .0805
            # Each kind of box has its own print: a band below, a field at the side, or a broad band above the words. One print in five colours looked stamped (N783).
            c = (k * 2 + q * 3 + row) % 5; dx, dz, bw, bh, side_, words = ((0, .20, .1148, .018, 0, .54), (-.0424, .42, .030, .046, .027, .42), (0, .60, .1148, .028, 0, .22), (0, .20, .1148, .018, 0, .54), (.0424, .42, .030, .046, -.008, .42))[c]
            plate(("teal", "orange", "blue", "red", "linen")[c], (x + dx, y - .1003, z + .006 + h * dz + h * q), bw, bh); plate("grey", (x, y - .1003, z + .006 + h * .80 + h * q), .1148, .0022); [plate("grey", (x - .022 + side_ - (.056 - l) / 2, y - .1003, z + .006 + h * words + h * q + up), l, t) for up, l, t in ((.0085, .056, .0050), (.0005, .040, .0032), (-.0070, .048, .0032))]
        for m, w, up in (("white", .030, .0003), ("seam", .0030, .0006)):  # tape over the flaps of the uppermost box: its lid was a bare white face (N613)
            if tall_: bm = bmesh.new(); bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=.5); bm.transform(Matrix.Diagonal((w, .1968, 1, 1))); print_flat(m, bm, Matrix.Translation((x, y, z + .006 + .0805 * tall_ + up)))
for x, n_ in ((-.30, 5), (-.02, 6), (.27, 4)):
    for k in range(n_): folded("linen" if x < .2 else "cloth", x + random.uniform(-.006, .006), -.02 + random.uniform(-.006, .006), .624 + .038 * k, .24, .28, .038, linen_.uniform(-.03, .03))
for x in (-.28, .10): box("card", (x, 0, .225 + .11), (.33, .30, .22), .004); plate("blue", (x, -.1503, .36), .20, .050)
bottle("white", .34, -.03, .226, .060, .24); bottle("white", .34, .10, .226, .060, .24)

# Fronts of the cabinet (N270, N276): the preserved ones were two plain slabs. Drawers and doors with narrow dark gaps, bar handles, a dark plinth set back below.
stand("far side", 1.888, 1.167); box("dark", (0, .0105, .05), (1.798, .003, .10), 0); lathe("grey", [(.0050, .0002), (.0050, .0030), (.0065, .0045), (.0105, .0045), (.0125, .0025), (.0125, .0002)], Matrix.Translation((-.165, .009, .030)) @ FACE, 28)  # grommet: the lead of the monitor went through the bare plinth (N628)
box("seam", (0, .0015, .5005), (1.794, .020, .801), 0)   # reaches the worktop: the pale body showed as a bright line under it (N727); lies 1.5 mm behind the fronts: a deep gap one or two pixels wide broke into dashes with a dark halo
def front(column, low, high, handle):
    x = -.6735 + .449 * column; box("front", (x, 0, (low + high) / 2), (.443, .020, high - low - .006), .0015); z = high - .055
    a, b = ((x - .07, z), (x + .07, z)) if handle == 0 else ((x + handle * .185, high - .18), (x + handle * .185, high - .04))
    rod("brushed", (a[0], -.027, a[1]), (b[0], -.027, b[1]), .0055, .002, 32)  # with 14 sides the gloss changed at every edge, and the lamp was a row of white dots there (N947)
    for t in (.12, .88): q = (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t); rod("brushed", (q[0], -.009, q[1]), (q[0], -.027, q[1]), .0042, .0005, 10)
for low, high in ((.100, .335), (.335, .535), (.535, .715), (.715, .895)): front(1, low, high, 0)
for column, handle in ((0, 1), (2, 1), (3, -1)): front(column, .715, .895, 0); front(column, .100, .715, handle)
# On and over the cabinet: bottles, jars, kidney dish, glove boxes, clock, sockets.
stand("far side", 2.15, 1.18); C = .952; bottle("glass", .62, .06, C, .036, .21, "blue", True); bottle("red", .52, .08, C, .036, .19); bottle("carton", .43, .06, C, .040, .17)
for x, r, h in ((.26, .055, .13), (.13, .048, .11)):  # pressed lid: rolled rim, a groove, a low dome and a turned knob, of darker metal, for the light face up looked like paper (N590)
    at = Matrix.Translation((x, .08, C)); lathe("satin", [(0, 0), (r - .003, 0), (r, .003), (r, h)], at, 64)
    lathe("brushed", [(r * .98, h - .002), (r * 1.05, h), (r * 1.06, h + .003), (r * 1.06, h + .008), (r * 1.04, h + .011), (r * .98, h + .012), (r * .93, h + .009), (r * .88, h + .009), (r * .82, h + .013), (r * .62, h + .017), (r * .36, h + .019), (0, h + .020)], at, 64)
    lathe("steel", [(r * .10, h + .018), (r * .09, h + .026), (r * .17, h + .029), (r * .19, h + .033), (r * .17, h + .037), (r * .08, h + .039), (0, h + .039)], at, 32)
OUT = ((0, .72), (.004, .80), (.030, .96))   # looks down at the light counter, whose light the app does not throw back: a light colour stands for it (N368)
for m, ring in (("carton", OUT), ("satin", (OUT[-1], (.036, 1.0), (.034, .95), (.006, .76), (.005, 0.02)))):
  bm = bmesh.new(); rows = []
  for z, g in ring:
    rows.append([bm.verts.new((.115 * g * math.cos(t), .055 * g * math.sin(t) - .035 * math.cos(t) ** 2 * g, z)) for t in (2 * math.pi * k / 40 for k in range(40))])
  for a, b in zip(rows, rows[1:]):
    for k in range(40): bm.faces.new((a[k], a[(k + 1) % 40], b[(k + 1) % 40], b[k]))
  put(m, bm, Matrix.Translation((-.10, -.02, C)))
box("grey", (-.52, .04, C + .012), (.34, .24, .022), .006); box("grey", (-.52, .165, C + .130), (.34, .012, .23), .006, Matrix.Rotation(math.radians(-14), 4, "X")); LID = Matrix.Translation((-.52, .165, C + .130)) @ Matrix.Rotation(math.radians(-14), 4, "X")
for m, w, h, y in (("dark", .330, .218, -.0066), ("screen", .306, .186, -.0072)):  # switched off: black glass in a dark frame, keys and touch pad (N338)
    bm = bmesh.new(); bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=.5); bm.transform(Matrix.Diagonal((w, h, 1, 1))); print_flat(m, bm, LID @ Matrix.Translation((0, y, 0)) @ FACE)
# A record page is open on it: a list beside a sheet with lines, nothing that can be read; the bare dark field looked like a board (N565).
for m, x, z, w, h, up in [("grey", 0, 0, .306, .186, 3), ("blue", 0, .0865, .306, .013, 6), ("seam", -.115, -.0065, .076, .173, 6), ("paper", .040, -.0065, .214, .161, 6), ("grey", -.010, .060, .090, .0052, 9)] + [("grey", .040 - (.190 - l) / 2, .043 - .0125 * k, l, .0026, 9) for k, l in enumerate((.190, .168, .182, .120, .190, .176, .150, .186, .090))] + [("grey", -.115, .066 - .018 * k, .058, .0032, 9) for k in range(8)]:
    bm = bmesh.new(); bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=.5); bm.transform(Matrix.Diagonal((w, h, 1, 1))); print_flat(m, bm, LID @ Matrix.Translation((x, -.0072 - .0001 * up, z)) @ FACE)
for m, y, w, d in (("dark", .085, .300, .105), ("key", -.030, .1030, .0680)):
    bm = bmesh.new(); bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=.5); bm.transform(Matrix.Diagonal((w, d, 1, 1))); print_flat(m, bm, Matrix.Translation((-.52, y, C + .0236)))
bm = bmesh.new(); bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=.5); bm.transform(Matrix.Diagonal((.100, .065, 1, 1))); print_flat("grey", bm, Matrix.Translation((-.52, -.030, C + .0244)))  # the touch pad has the colour of the case in a dark line: in a colour of its own it looked like a piece of paper (N913)
bm = bmesh.new()  # keys: four rows and the space bar, a little lighter than the field under them (N360)
for x, y, w in [(-.1375 + .025 * i, .124 - .0205 * j, .0205) for i in range(12) for j in range(4)] + [(0, .042, .118), (-.105, .042, .055), (.105, .042, .055)]:
    bm.faces.new([bm.verts.new((x + a * w / 2, y + b * .0082, 0)) for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))])
print_flat("key", bm, Matrix.Translation((-.52, 0, C + .0244)))
stand("far side", EAST, .95)
def glove(k):
    """Crumpled end of a glove that stands out of the dark opening of its box (N359)."""
    rnd = random.Random(20 + k); waves = [(rnd.randint(3, 7), rnd.uniform(0, 6.28), rnd.uniform(-1.5, 1.5)) for _ in range(4)]; bm = bmesh.new(); bmesh.ops.create_uvsphere(bm, u_segments=32, v_segments=16, radius=1)
    for v in bm.verts:
        a = math.atan2(v.co.y, v.co.x); v.co *= 1 + .10 * sum(math.sin(n * a + p + q * v.co.z * 3) for n, p, q in waves) * (1 - .5 * abs(v.co.z)); v.co.x *= .044; v.co.y *= .017; v.co.z *= .024
    put("nitrile", bm, Matrix.Translation((.42 + .008 * (k - 1), -.110, 1.477 + .14 * k)) @ FACE @ Matrix.Rotation(.12 * (k - 1), 4, "Z"))
box("glass", (.42, -.06, 1.62), (.27, .115, .44), .006)
for k in range(3): box("carton", (.42, -.058, 1.48 + .14 * k), (.245, .10, .115), .004); disc("dark", .050, 0, .0006, Matrix.Translation((.42, -.1086, 1.48 + .14 * k)) @ FACE @ Matrix.Diagonal((1.3, .55, 1, 1)), 28); glove(k); text("dark", "SML"[k], .042, Matrix.Translation((.516, -.1085, 1.48 + .14 * k)) @ FACE)
box("orange", (.05, -.07, 1.52), (.15, .13, .24), .012); box("satin", (.05, -.0025, 1.50), (.186, .005, .190), .0015); box("satin", (.05, -.0705, 1.432), (.157, .137, .022), .0025); [rod("steel", (.05 + s * .084, -.004, z), (.05 + s * .084, -.0085, z), .0055, .001, 14) for s in (-1, 1) for z in (1.425, 1.575)];  # wall plate and strap: it hung on nothing (N649)
box("red", (.05, -.07, 1.655), (.156, .136, .030), .008); plate("paper", (.05, -.1356, 1.52), .100, .110); plate("red", (.05, -.1362, 1.558), .100, .034); plate("seam", (.05, -.1362, 1.5265), .066, .011)
for k, w in enumerate((.082, .078, .082, .044)): plate("grey", (.05 - (.082 - w) / 2, -.1362, 1.509 - .010 * k), w, .0036)  # one word and small print: two equal thick bars on every label looked like blanks (N581)
box("red", (.05, -.070, 1.679), (.104, .096, .022), .007); plate("dark", (.05, -.1183, 1.679), .074, .009); plate("seam", (.05, -.1353, 1.605), .118, .0026)  # the mouth for the needles and the line to which it may be filled (N582)
box("satin", (-.59, -.012, 1.36), (.68, .022, .13), .003)  # reaches past the third gas outlet (N352); as bare steel its narrow upper side broke into light and dark crumbs (N937)
for k in range(5): m = ("red", "red", "carton", "carton", "carton")[k]; box(m, (-.86 + .085 * k, -.026, 1.36), (.070, .008, .080), .003); [spot(c, -.86 + .085 * k + u, 1.36 + v, r, y) for c, u, v, r, y in (("grey", 0, 0, .0225, -.0304), ("dark", -.0095, 0, .0034, -.0307), ("dark", .0095, 0, .0034, -.0307))]; [plate("socket", (-.86 + .085 * k, -.0307, 1.36 + .0195 * v), .0075, .0040) for v in (-1, 1)]  # round, with earth clips, like those low on the wall (N579); flat, for a raised ring broke into white dots
for k, m in enumerate(("linen", "white", "grey")): rod("steel", (-.43 + .07 * k, -.022, 1.36), (-.43 + .07 * k, -.036, 1.36), .024, .002, 24); rod(m, (-.43 + .07 * k, -.036, 1.36), (-.43 + .07 * k, -.052, 1.36), .017, .002, 20)
K = Matrix.Translation((1.15, 0, 2.18)) @ FACE; lathe("dark", [(.160, .001), (.160, .030), (.153, .036), (.147, .036), (.146, .026)], K, 56); disc("dial", .147, .020, .024, K, 48)
for k in range(60): a = math.radians(6 * k); l = .022 if k % 5 == 0 else .009; box("dark", K @ Vector(((.138 - l / 2) * math.sin(a), (.138 - l / 2) * math.cos(a), .0245)), (l, .0045 if k % 5 == 0 else .002, .0006), 0, FACE @ Matrix.Rotation(math.pi / 2 - a, 4, "Z"))
for k in range(12): a = math.radians(30 * (k + 1)); text("dark", str(k + 1), .026, K @ Matrix.Translation((.100 * math.sin(a), .100 * math.cos(a), .0248)))
# The hands point to twelve and are turned by RoomLife (N317).
CLOCK = place[0] @ K @ Vector((0, 0, .029))
for hand, m, l, w, z in (("hour", "dark", .078, .010, .0280), ("minute", "dark", .118, .007, .0295), ("second", "red", .125, .0025, .0310)):
    group[0] = "clock " + hand + "|"; box(m, K @ Vector((0, l * .40, z)), (w, l, .0008), 0, FACE); disc(m, w * 1.1, z - .0004, z + .0004, K, 20)
group[0] = "far side|"

# Sliding door in the tail wall, as operating rooms have: leaf on a covered rail, small window, long handle, kick plate; elbow switch and light switch beside it (N380).
# Not "front": the app turns the edges of those towards the floor, which holds for faces that look along x only. The pane is clear glass before a dim corridor; as frosted glass it was a flat grey board (N720). No rounding on the long edges: from across the room it is narrower than a pixel and broke into white dots.
stand("tail entrance", .15, SOUTH, 180); box("leaf", (0, -.030, 1.065), (1.20, .044, 2.12), 0); box("brushed", (.12, -.050, 2.185), (1.62, .100, .150), 0); box("grey", (.12, -.050, 2.1092), (1.60, .092, .0030), 0);  # below, the cover is open: the dark track; as steel its underside mirrored the green cloths over a third of its length (N929)
plate("brushed", (0, -.0535, .165), 1.14, .250)
for s in (-1, 1): box("brushed", (s * .635, -.022, 1.065), (.070, .044, 2.12), 0)
for u, v, w, h in ((-.1575, 0, .025, .600), (.1575, 0, .025, .600), (0, .2875, .290, .025), (0, -.2875, .290, .025)): box("grey", (-.18 + u, -.0600, 1.52 + v), (w, .024, h), 0)  # a frame that stands before the glass
box("pane", (-.18, -.0530, 1.52), (.292, .006, .552), 0); [plate(m, (-.18 + u, -.0563, z), w, h) for m, u, z, w, h in (("grey", 0, 1.315, .290, .140), ("brushed", 0, 1.455, .290, .012), ("carton", .030, 1.735, .110, .016))]  # seen through it: floor, rail and ceiling light of the corridor
rod("steel", (.46, -.105, .80), (.46, -.105, 1.35), .014, .003, 16)
for z in (.88, 1.27): rod("steel", (.46, -.105, z), (.46, -.050, z), .009, .001, 10)
box("carton", (.84, -.007, 1.16), (.086, .014, .126), .004); box("carton", (.84, -.0155, 1.16), (.052, .007, .084), .002)
box("brushed", (.84, -.006, .96), (.120, .012, .120), .003); disc("grey", .034, 0, .006, Matrix.Translation((.84, -.0120, .96)) @ FACE, 28)

stand("tail band", 0, SOUTH, 180)   # the green band that the three other walls have, up to the door frame on both sides (N397)
for x0, x1 in ((-EAST, -.15 - .67), (-.15 + .67, -WEST)): box("trim", ((x0 + x1) / 2, -.015, -.5091 - FLOOR), (x1 - x0, .030, .160), .004)

# Floor: steel bucket on wheels with a cloth folded over its rim (as in Operating_theatre.jpg), stool of the anaesthetist, mat where the surgeon stands, welded joints of the vinyl.
stand("bucket", .62, -.95, 0); place[0] = place[0] @ Matrix.Scale(.8, 4); star("steel", .20, 5, .075); lathe("steel", [(.160 + .007 * math.sin(math.pi * k / 6), .108 - .007 * math.cos(math.pi * k / 6)) for k in range(13)], Matrix(), 96)  # a bent round bar: a flat one threw the whole lamp back (N455)
lathe("steel", [(0, .070), (.115, .070), (.128, .078), (.158, .330), (.166, .334), (.166, .340), (.154, .338), (.126, .090), (0, .084)], Matrix(), 44); # The cloth is gathered over the rim: folds deepen away from the rim on the outside, and the hem hangs unevenly (N284); inside the cloth lies on the wall, since folds of 4 mm threw blotched shadows in the grazing light (N682).
liner = random.Random(3); folds_ = [(k, liner.uniform(0, 6.28), liner.uniform(.5, 1) * (7 / k) ** .5) for k in (5, 7, 11, 16, 23, 31)]; bm = bmesh.new(); rows = []; M_ = 120
for r, z, deep, hang in ((.1796, .2480, 1, 1), (.1812, .2476, 1, 1), (.1822, .2490, 1, 1), (.1822, .2560, .98, .93), (.1812, .2625, .96, .88), (.180, .275, .9, .75), (.177, .305, .6, .35), (.174, .332, .2, 0), (.171, .341, .1, 0), (.167, .3455, .1, 0), (.1625, .347, .1, 0), (.158, .3455, .1, 0), (.153, .341, .1, 0), (.148, .333, .06, 0), (.129, .240, .09, 0), (.118, .175, .11, 0), (.111, .142, .18, 0), (.103, .122, .26, 0), (.090, .110, .16, 0), (.070, .1045, .08, 0), (.035, .103, .03, 0)):
    ring = []
    for k in range(M_):
        t = 2 * math.pi * k / M_; w = sum(a * math.sin(n * t + q) for n, q, a in folds_) / 2.6; low = math.sin(2 * t + 1) * .5 + math.sin(3 * t + 4) * .35 + .3 * w
        ring.append(bm.verts.new(((r + .013 * deep * w * min(1, r / .1)) * math.cos(t), (r + .013 * deep * w * min(1, r / .1)) * math.sin(t), z + .034 * hang * low + (.006 * w if r < .1 else 0))))
    rows.append(ring)
for a, b in zip(rows, rows[1:]):
    for k in range(M_): bm.faces.new((a[k], a[(k + 1) % M_], b[(k + 1) % M_], b[k]))
bm.faces.new(rows[-1]); put("cloth", bm)
stand("stool", 1.34, 1.52); star("steel", .25, 5); rod("steel", (0, 0, .09), (0, 0, .50), .022); rod("dark", (0, 0, .09), (0, 0, .28), .030); lathe("dark", [(0, .495), (.150, .495), (.166, .499), (.1745, .508), (.178, .521), (.1785, .534), (.1768, .544), (.1742, .5482), (.1772, .5492), (.1786, .5518), (.1772, .5545), (.1742, .5550), (.1712, .5535), (.1655, .5572), (.150, .5618), (.110, .5655), (.05, .567), (0, .567)], Matrix(), 56)  # the cushion bulges and carries piping round its seam (N499)
stand("floor", 0, 0, 0); box("mat", (-.86, .10, .006), (.56, 1.25, .012), .004)
for k in range(17): box("mat", (-1.108 + .031 * k, .10, .0135), (.014, 1.19, .004), .0015)
# Column of the operating table (N269): three sleeves that slide into each other, wiper lips between them, screwed covers and the pump pedal on the surgeon's side.
stand("table", 0, .107, 0); box("brushed", (0, 0, .081), (.360, .450, .058), .003); box("dark", (0, 0, .110), (.353, .443, .010), .001); box("brushed", (0, 0, .220), (.360, .450, .214), .003); box("brushed", (0, 0, .392), (.322, .412, .130), .003); box("brushed", (0, 0, .520), (.284, .374, .140), .008)
# The wiper lips cap the sleeves, and the foot is parted by a dark joint: the round top edges of the steel lay under the lamps and were a white line of broken steps (N968).
for w, d, z in ((.360, .450, .333), (.322, .412, .463)): pressed("dark", 0, 0, z, w, d, .005, ((-.0170, .0050), (-.0025, .0030), (.0002, .0014), (.0014, -.0010), (.0014, -.0080), (.0004, -.0094), (-.0060, -.0094)))
for s in (-1, 1):
    for y in (-.195, .195):
        for z in (.130, .310): rod("steel", (s * .1795, y, z), (s * .1830, y, z), .0065, .0015, 14)
    for x in (-.150, .150):
        for z in (.130, .310): rod("steel", (x, s * .2245, z), (x, s * .2280, z), .0065, .0015, 14)
box("dark", (-.1805, .10, .0850), (.004, .060, .034), .001)
hose("steel", [(-.172, .10, .086), (-.200, .10, .087), (-.235, .10, .091), (-.300, .10, .092), (-.345, .10, .088)], .009); box("satin", (-.350, .10, .0900), (.078, .108, .010), .003)
box("dark", (-.350, .10, .0980), (.074, .104, .008), .003)  # rubber pad with broad ribs on a plate that turns on a pin: it was a plain block (N952)
for k in range(5): box("dark", (-.376 + .013 * k, .10, .1022), (.0070, .098, .0044), .0018)
rod("steel", (-.306, .069, .091), (-.306, .131, .091), .0080, .0015, 24)
for s in (-1, 1): box("satin", (-.311, .10 + s * .024, .0905), (.022, .007, .019), .002)
# What carries the side rails, and the foot of the column: brackets with a cap screw through the rail, a rubber edge on the floor, covers of the floor screws (N447, N448).
for s in (-1, 1):
    for y in (-.45, -.03, .34, .66): box("satin", (s * .2890, y - .107, .604), (.0290, .026, .016), .003); rod("steel", (s * .3255, y - .107, .607), (s * .3300, y - .107, .607), .0070, .0015, 18); rod("dark", (s * .3299, y - .107, .607), (s * .3303, y - .107, .607), .0032, 0, 6)
    for y in (-.355, .355): rod("grey", (s * .215, y, .0595), (s * .215, y, .0635), .013, .0015, 24)
box("dark", (0, 0, .006), (.508, .808, .012), .003)
# Contact shades under the five wheels of the anaesthesia machine, which stands where anaesthesia_station.py puts it (PLACE, FRONT, RIGHT and the base there): it alone seemed to hover (N870).
place[0] = Matrix(); wheels = []
for k in range(5):
    a = math.radians(90 + 72 * k); front, right = Vector((-1, -.25, 0)).normalized(), Vector((.25, -1, 0)).normalized(); d = right * math.cos(a) - front * math.sin(a)
    wheels.append((Vector((.72, 1.12, 0)) - front * .09 + d * .286, d, Vector((-d.y, d.x, 0))))
shade([[[c + d * (.017 * m * math.cos(t)) + a * ((.012 + .007 * m) * math.sin(t)) for t in (2 * math.pi * i / 20 for i in range(20))] for c, d, a in wheels] for m in (.8, 1, 1.25, 1.5, 1.8, 2.15, 2.6)])
# Mains leads (N255): the devices of the photographs all trail one over the floor to a socket low on the wall. They lie in slack, uneven bends.
stand("leads", 0, 0, 0); box("white", (2.488, .03, .45), (.022, .30, .085), .004)
for y in (-.07, .03, .13):  # edges nearly sharp: rounded, they shone as a dotted line one pixel wide (N912); round sockets with a raised frame, two contacts and earth clips, as in Korea (N298)
    box("paper", (2.4765, y, .45), (.005, .090, .078), .0006); T_ = Matrix(((0, 0, -1, 2.474), (-1, 0, 0, y), (0, 1, 0, .45), (0, 0, 0, 1)))
    lathe("paper", [(.0215, 0), (.0215, .003), (.0245, .003), (.0245, 0)], T_, 32); disc("grey", .0215, 0, .0006, T_, 32)
    for s in (-1, 1): disc("dark", .0030, .0006, .0010, T_ @ Matrix.Translation((s * .0095, 0, 0)), 12); box("steel", (0, 0, 0), (.006, .003, .0016), .0004, T_ @ Matrix.Translation((0, s * .0195, .0014)))
for y in (-.07, .13): rod("dark", (2.475, y, .45), (2.440, y, .45), .017, .004, 18)
under(hose("dark", [(1.735, -.40, .90), (1.80, -.39, .72), (1.79, -.33, .30), (1.80, -.27, .03), (1.76, -.12, .006), (1.63, .02, .006), (1.60, .13, .006), (1.70, .19, .006), (1.88, .12, .006), (2.05, -.02, .006), (2.24, -.06, .007), (2.37, -.06, .05), (2.42, -.07, .24), (2.425, -.07, .40), (2.442, -.07, .45)], .0045), .0045)
under(hose("grey", [(.90, 1.10, .16), (.96, 1.05, .05), (1.08, .97, .006), (1.17, .80, .006), (1.24, .62, .006), (1.40, .52, .006), (1.55, .40, .006), (1.68, .32, .006), (1.79, .235, .006), (1.93, .205, .006), (2.12, .185, .006), (2.30, .15, .008), (2.40, .135, .08), (2.425, .13, .28), (2.425, .13, .41), (2.442, .13, .45)], .0042), .0042)  # round the corner of the cabinet: it ran through it
stand("floor", 0, 0, 0)
for x in (-1.6, 1.12):  # flat faces: the sides of a bar, half a millimetre high, broke the weld line into light and dark dots (N775). Two to a strip: the app takes a part of 8 corners for a box. As wide as a weld, 4.4 mm (by eye): at 7 mm it looked like a strip of tape (N991)
    bm = bmesh.new(); [bm.faces.new([bm.verts.new((x + u, y, .0008)) for u, y in ((-.0022, a), (.0022, a), (.0022, b), (-.0022, b))]) for a, b in ((SOUTH, 0), (0, NORTH))]; parts.setdefault(group[0] + "cove", bmesh.new()); print_flat("cove", bm, Matrix())  # the front is given: worked out, one of the two looked down

# Window of the door in the wall at the head, in the manner of the one in the tail wall; the app hides the flat teal square of the older scene (N755).
stand("back entrance", -1.25, 2.4700, 0)
for u, v, w, h in ((-.2375, 0, .025, .520), (.2375, 0, .025, .520), (0, .2475, .450, .025), (0, -.2475, .450, .025)): box("grey", (u, -.0080, 1.669 + v), (w, .024, h), 0)
box("pane", (0, -.0010, 1.669), (.452, .006, .472), 0); [plate(m, (u, -.0043, z), w, h) for m, u, z, w, h in (("grey", 0, 1.490, .450, .112), ("carton", .060, 1.845, .150, .016))]
box("grey", (.390, -.003, 1.069), (.062, .006, .300), 0); [box("grey", (.390, -.010, z), (.022, .014, .018), 0) for z in (.990, 1.148)]; disc("grey", .011, 0, .003, Matrix.Translation((.390, -.006, .945)) @ FACE, 16)  # plate, posts and lock behind the handle, which hung in the air (N762)


def world(p): return Vector((p.x, p.z + FLOOR, p.y))
def turn(d): return Vector((d.x, d.z, d.y))


for name, _ in flat: parts.setdefault(name, bmesh.new())
for last in ("instrument", "cotton"): parts["set table|" + last] = parts.pop("set table|" + last)  # last, so that the numbers of the other meshes stay
[parts.__setitem__(k, parts.pop(k)) for k in ("floor|shade", "far side|shade", "set table|shade", "set table|basin", "drip|tubing")]  # with the floor: with the leads it would hide them with the trolley
group[0] = "trolley|"  # not with the mat on the floor: the app hides an item that stands in the way of the eye, and the welds of the floor went with it
for place[0], c, size_ in soot: box("mat", c, size_, 0)
records, objects = export("Room", FIRST, MATERIALS, world, turn)
save("Room", records, {"room_source": "tools/ct_splenectomy/operating_room.py: own parametric models, not part of the preserved scene; display only", "clock_centre_unity_m": [round(v, 5) for v in world(CLOCK)]})
# Foot of the Mayo stand (N961), in place of the flat disc of the older scene, whose edge had corners and on which the pole stood without a joint: a bent tube on four casters that reaches
# under the plate, and the outer tube with its clamp, in which the pole slides. The app moves the parts named "Mayo stand" and stretches only the pole, so what must keep its shape belongs to the foot. Shape and sizes are display choices.
parts.clear(); flat.clear(); stand("base", .64, -.1326, 0); TUBE = .0785
bow = [(-.24, .30), (-.24, .20), (-.24, .055)] + [(-.185 - .055 * math.cos(math.radians(q)), .055 - .055 * math.sin(math.radians(q))) for q in (22, 45, 68)] + [(-.185, 0), (-.09, 0), (.005, 0)] + [(.005 + .055 * math.sin(math.radians(q)), .055 - .055 * math.cos(math.radians(q))) for q in (22, 45, 68)] + [(.06, .055), (.06, .20), (.06, .30)]
hose("chrome", [(x, y, TUBE) for x, y in bow], .0125, n=20)
for x in (-.24, .06):
    lathe("dark", [(.0136, 0), (.0138, .010), (.0125, .0135), (.008, .0160), (0, .0168)], aim((x, .292, TUBE), (x, .4, TUBE))[0], 24)
    for y, a in ((.275, 1.1 if x > 0 else 2.0), (.062, -1.9 if x > 0 else -1.2)): caster(x, y, .025, a)
lathe("chrome", [(0, .060), (.0195, .060), (.0215, .062), (.0215, .098), (.0195, .102), (.0165, .104), (.0165, .440), (.0125, .440), (0, .440)], Matrix(), 36)
lathe("dark", [(.0166, .418), (.0215, .418), (.0230, .4195), (.0230, .4490), (.0215, .4505), (.0122, .4505), (.0122, .4400), (.0166, .4400)], Matrix(), 36)
rod("chrome", (.020, 0, .4345), (.046, 0, .4345), .0045, .001, 14); lathe("dark", [(0, 0), (.010, 0), (.0125, .002), (.0125, .010), (.010, .0125), (0, .0125)], aim((.044, 0, .4345), (.1, 0, .4345))[0], 20)
made = {}
for name, bm in list(parts.items()):
    kind = name.split("|")[1]
    if kind == "shade": continue
    to = made.setdefault("feet|dark" if kind == "dark" else "base|chrome", bmesh.new()); m = bpy.data.meshes.new("part"); bm.to_mesh(m); to.from_mesh(m); bpy.data.meshes.remove(m)
parts.clear(); flat.clear(); parts.update(made); FOOT = {"chrome": ((.35, .40, .42), .35, .65), "dark": MATERIALS["dark"]}  # the colour of the pole
stood, _ = export("Mayo stand", 54, FOOT, world, turn); path = os.path.join(room_parts.OUT, "manifest.json"); text = open(path, encoding="utf-8").read(); d = json.loads(text)
keep_ = [r for r in d["records"] if not r["name"].startswith(("Mayo stand base", "Mayo stand feet"))]; at = next(i for i, r in enumerate(keep_) if r["name"].startswith("Mayo stand pole")); d["records"] = keep_[:at] + stood + keep_[at:]
for end in (".bytes", ".bytes.meta"):
    if os.path.exists(os.path.join(room_parts.OUT, "mesh_008" + end)): os.remove(os.path.join(room_parts.OUT, "mesh_008" + end))  # the disc
open(path, "w", encoding="utf-8").write(json.dumps(d, indent=2, ensure_ascii=False) + ("\n" if text.endswith("\n") else "")); print("MODEL Mayo stand foot triangles", sum(r["triangles"] for r in stood))
if "--" in sys.argv:
    shown = [o for o in objects if not o.name.startswith(("joints right", "above"))]
    preview(shown, MATERIALS, (("", (-2.6, .05, 2.1), (1.2, -.05, .75), 26), ("-tail", (-.3, -.3, 1.7), (2.1, -1.1, .75), 26), ("-top", (-1.2, .2, 1.1), (.5, .1, 2.1), 26), ("-head", (.0, .4, 1.6), (2.4, 1.0, 1.3), 24)), sys.argv[-1], (1300, 900), (-.8, 0, 2.6), 90)
