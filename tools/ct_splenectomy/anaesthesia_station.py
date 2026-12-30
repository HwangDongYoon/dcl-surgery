"""Anaesthesia machine with patient monitor for the operating room of the CT splenectomy app (user decision 2026-12-27, issue: vital signs step 3).

Own parametric model. How the parts look and sit together follows two photographs of a small veterinary circle-system machine and its monitor (user request
2026-12-27: closer to real references), looked at only, none copied into the repository:
  commons.wikimedia.org/wiki/File:Veterinary_anesthesia_machine_close-up_in_Newark,_New_Jersey.jpg (CC BY 4.0)
  commons.wikimedia.org/wiki/File:Anesthesia_and_monitoring_equipment_at_a_veterinary_clinic_in_Newark,_New_Jersey.jpg (CC BY 4.0)
No maker's name or mark is copied. Display only: sizes are judged by eye, nothing here is a functional or clinical dimension.

blender -b --factory-startup -P tools/ct_splenectomy/anaesthesia_station.py [-- preview.png]
Writes records "Anaesthesia ..." into Surgery/EnvironmentAssets/Resources/ExistingScene (manifest.json and mesh_NNN.bytes); running it again replaces them.
Blender frame of the model: x right as seen from the front, y away from the viewer, z up from the floor, metres.
"""
import bmesh, math, os, random, sys
from mathutils import Matrix, Vector
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from room_parts import *

FIRST = 35                      # first mesh number after the preserved scene
PLACE = Vector((0.72, -0.78, 1.12))  # Unity world: beside the head end of the table, on the floor (floor top of the preserved room)
FRONT = Vector((-1, 0, -0.25)).normalized()  # Unity direction the front faces: the surgeon's side
RIGHT = Vector((0.25, 0, -1)).normalized()
MATERIALS = {  # linear colour, roughness, metallic, opacity
    "chrome": ((0.52, 0.53, 0.55), 0.12, 1), "chrome shade": ((0.11, 0.115, 0.125), 0.16, 0.9), "metal": ((0.55, 0.57, 0.58), 0.28, 0.9), "aluminium": ((0.60, 0.61, 0.62), 0.42, 0.6), "black": ((0.016, 0.017, 0.019), 0.38, 0),
    "rubber": ((0.020, 0.020, 0.022), 0.62, 0), "housing": ((0.50, 0.51, 0.50), 0.42, 0), "granules": ((0.42, 0.42, 0.405), 0.75, 0), "canister": ((0.27, 0.27, 0.26), 0.9, 0),
    "white": ((0.48, 0.49, 0.48), 0.45, 0), "cuff": ((0.36, 0.41, 0.42), 0.30, 0), "blue": ((0.05, 0.38, 0.70), 0.35, 0), "purple": ((0.12, 0.018, 0.18), 0.30, 0),
    "green": ((0.015, 0.27, 0.13), 0.35, 0), "keys": ((0.035, 0.20, 0.40), 0.4, 0), "print": ((0.012, 0.012, 0.014), 0.6, 0), "glass": ((0.020, 0.024, 0.026), 0.04, 0, 0.13), "grey": ((0.22, 0.24, 0.26), 0.5, 0)}
parts.update({k: bmesh.new() for k in MATERIALS}); random.seed(7)


# Base: five legs with forked casters, round steel post.
lathe("black", [(0, .055), (.052, .055), (.055, .06), (.055, .105), (.04, .12), (0, .12)], Matrix.Translation((0, .09, 0)))
for k in range(5):
    a = math.radians(90 + 72 * k); d = Vector((math.cos(a), math.sin(a), 0)); end = Vector((0, .09, 0)) + d * .27; spin = Matrix.Rotation(a, 4, "Z")
    box("black", Vector((0, .09, .088)) + d * .15, (.26, .034, .026), .006, spin); box("black", end + Vector((0, 0, .088)), (.036, .040, .030), .008, spin)
    rod("metal", end + Vector((0, 0, .066)), end + Vector((0, 0, .078)), .013); across = Vector((-d.y, d.x, 0)); c = end + d * .016 + Vector((0, 0, .031)); lean = Matrix.Rotation(math.radians(24), 4, "Y")
    box("metal", end + d * .006 + Vector((0, 0, .066)), (.034, .036, .003), .001, spin)
    for t in (-1, 1): box("metal", end + d * .010 + across * .0165 * t + Vector((0, 0, .048)), (.018, .0025, .042), .001, spin @ lean)
    rod("black", c - across * .012, c + across * .012, .031, .006, 32)
    for t in (-1, 1): rod("aluminium", c + across * .0121 * t, c + across * .0132 * t, .017, .0005, 24); rod("metal", c + across * .013 * t, c + across * .020 * t, .005, .001, 10)
POST = .09
rod("chrome", (0, POST, .10), (0, POST, 1.30), .016, .002, 48)  # Plated: the brushing lay across the post in bent lines, and it looked like a tube of scratched glass (N994).
# Oxygen cylinder behind the post (medical oxygen cylinders are white in Korea): valve with key, regulator, gauge, green hose to the flowmeter.
OX, OY = -.090, POST + .055
lathe("white", [(0, .10), (.046, .10), (.054, .112)] + [(.018 + .036 * math.cos(math.radians(a)), .562 + .076 * math.sin(math.radians(a))) for a in range(0, 91, 15)] + [(.018, .645), (0, .645)], Matrix.Translation((OX, OY, 0)), 48)  # round shoulder: five rows left corners in its outline (N681)
lathe("chrome", [(.015, .640), (.015, .665), (.011, .668), (.011, .70), (0, .70)], Matrix.Translation((OX, OY, 0)), 24); box("metal", (OX, OY, .690), (.036, .040, .034), .004)
rod("chrome", (OX, OY - .01, .690), (OX, OY - .055, .690), .010); fluted("black", aim((OX, OY, .706), (OX, OY, .73))[0], .016, .012, 8)
gauge(aim((OX - .012, OY - .030, .722), (OX - .020, OY - .075, .735))[0], .022, .016, [(-120 + 24 * k, .16) for k in range(11)], 70); rod("chrome", (OX - .004, OY - .03, .692), (OX - .012, OY - .034, .722), .005)
for z in (.25, .50): lathe("black", [(.0545, z - .010), (.0565, z - .010), (.0565, z + .010), (.0545, z + .010)], Matrix.Translation((OX, OY, 0)), 48); box("black", (-.035, POST + .03, z), (.055, .030, .016), .003)
hose("green", [(OX, OY - .050, .690), (OX - .012, OY - .078, .692), (OX - .075, OY - .085, .73), (-.222, POST, .86), (-.220, POST - .024, .98), (-.196, POST - .037, 1.035), (-.170, POST - .037, 1.052), (-.128, POST - .032, 1.05)], .0055)  # in front of the thin post of the shelf: it ran through it (N920)
# Instrument shelf with two thin posts and the bar that carries the flowmeter and the vaporizer.
SHELF, FRONT_POST = .872, POST - .012
# One pressed plate with round corners and its edge turned down: a bare board of 4 mm with sharp corners looked cut from paper (N962).
pressed("grey", 0, .115, SHELF, .40, .20, .014, ((-.0050, .0020), (-.0028, .0016), (-.0010, .0004), (0, -.0018), (0, -.0150), (-.0008, -.0158), (-.0020, -.0150), (-.0020, -.0030)))
# painted grey like the shelves of the trolley: bare metal of either kind burned white under the lamps, with broken streaks (N921)
rod("metal", (0, POST, SHELF - .03), (0, POST, SHELF - .003), .026)
for x in (-.180, .180):
    rod("aluminium", (x, FRONT_POST, SHELF), (x, FRONT_POST, 1.225), .0075); rod("metal", (x, FRONT_POST, SHELF + .002), (x, FRONT_POST, SHELF + .010), .013); fluted("chrome", Matrix.Translation((x, FRONT_POST, 1.243)), .009, .007, 10)
BAR = 1.222; box("aluminium", (0, FRONT_POST, BAR), (.40, .022, .042), .0015); box("metal", (0, POST - .001, BAR), (.05, .034, .05), .003)
# Flowmeter: black body, glass tube with a printed scale and a float, green knob.
FX, FY = -.118, FRONT_POST - .032
box("black", (FX, FY, 1.137), (.040, .038, .240), .003); box("white", (FX, FY - .0195, 1.139), (.0165, .0012, .176), 0); box("green", (FX, FY - .0196, 1.241), (.016, .0014, .012), 0)
FACE = Matrix.Rotation(math.radians(90), 4, "X"); text("white", "O2", .010, Matrix.Translation((FX, FY - .0207, 1.241)) @ FACE)
rod("glass", (FX, FY - .023, 1.046), (FX, FY - .023, 1.228), .0085, .001, 20)
# A round tube shows dark walls; without them it was a flat grey strip (N662). Metal sockets hold both ends. A bright streak of a millimetre broke into dashes.
for s in (-1, 1): box("print", (FX + s * .0075, FY - .0203, 1.139), (.0016, .0003, .172), 0)
for z in (1.0445, 1.222): rod("aluminium", (FX, FY - .023, z), (FX, FY - .023, z + .007), .0096, .0015, 24)
for k in range(17): box("print", (FX + (.0040 if k % 4 else .0030), FY - .0202, 1.058 + .0098 * k), (.0045 if k % 4 else .0070, .0003, .0007), 0)
for k in range(5): text("print", str(k), .0062, Matrix.Translation((FX - .0045, FY - .0203, 1.058 + .0392 * k)) @ FACE)
rod("black", (FX, FY - .023, 1.083), (FX, FY - .023, 1.0895), .0050, .001, 14); fluted("green", aim((FX, FY - .018, 1.033), (FX, FY - .06, 1.033))[0], .0125, .026, 12)
# Vaporizer: chrome body with the purple ring of isoflurane, turning dial with printed numbers, filler block with a sight glass, elbows on the bar.
VX, VY = .078, FRONT_POST - .066; V = Matrix.Translation((VX, VY, 0)); BOTTOM = 1.030
lathe("chrome", [(0, BOTTOM), (.043, BOTTOM), (.047, BOTTOM + .004), (.047, BOTTOM + .135), (.0455, BOTTOM + .137)], V, 64); lathe("purple", [(.0465, BOTTOM + .136), (.0482, BOTTOM + .138), (.0482, BOTTOM + .145), (.0465, BOTTOM + .147)], V, 64)
lathe("chrome", [(.0455, BOTTOM + .146), (.0455, BOTTOM + .172), (.0435, BOTTOM + .174)], V, 64); lathe("chrome", [(.0435, BOTTOM + .174), (.0472, BOTTOM + .176), (.0472, BOTTOM + .204), (.044, BOTTOM + .209), (.0405, BOTTOM + .2110), (.036, BOTTOM + .2124), (.031, BOTTOM + .2131), (.024, BOTTOM + .2136), (.016, BOTTOM + .21385), (.008, BOTTOM + .21396), (0, BOTTOM + .214)], V, 64)
# Polished metal mirrors the dark and light parts of a room as upright bands; the app has no mirror image of the room, so the bands are part of the model.
for a0, a1 in ((-128, -119), (-104, -99), (-74, -56), (-38, -33), (-12, 6), (40, 75), (110, 150), (180, 205)):
    for r, z0, z1 in ((.04715, BOTTOM + .005, BOTTOM + .134), (.04565, BOTTOM + .1475, BOTTOM + .1715)):
        bm = bmesh.new(); n = max(2, (a1 - a0) // 4); row = [[bm.verts.new((r * math.cos(math.radians(a0 + (a1 - a0) * i / n)), r * math.sin(math.radians(a0 + (a1 - a0) * i / n)), z)) for i in range(n + 1)] for z in (z0, z1)]
        for i in range(n): bm.faces.new([row[0][i], row[0][i + 1], row[1][i + 1], row[1][i]])
        print_flat("chrome shade", bm, V)
for k in range(40): a = 2 * math.pi * k / 40; box("chrome", (0, 0, 0), (.0022, .0028, .008), .0006, V @ Matrix.Rotation(a, 4, "Z") @ Matrix.Translation((.0472, 0, BOTTOM + .2025)))
lathe("purple", [(.026, BOTTOM + .2132), (.026, BOTTOM + .2158), (.0238, BOTTOM + .2176), (0, BOTTOM + .2186)], V, 64)  # sunk into the dial: over a gap its edge broke into dashes (N503)
for k, word in enumerate(("5", "4", "3", "2", "1", ".5", "0")): text("print", word, .0125, V @ Matrix.Rotation(math.radians(24 * (k - 3)), 4, "Z") @ Matrix.Translation((0, -.0476, BOTTOM + .188)) @ FACE)
box("print", (VX, VY - .0457, BOTTOM + .161), (.0016, .0006, .016), 0)
FILL = Matrix.Rotation(math.radians(22), 4, "Z"); T = V @ FILL
box("metal", T @ Vector((0, -.056, BOTTOM + .024)), (.034, .024, .040), .003, FILL); rod("chrome", T @ Vector((0, -.056, BOTTOM + .044)), T @ Vector((0, -.056, BOTTOM + .052)), .008); fluted("chrome", T @ Matrix.Translation((0, -.056, BOTTOM + .052)), .012, .014, 14)
G = T @ Matrix.Translation((0, -.068, BOTTOM + .022)) @ FACE; lathe("chrome", [(.0125, 0), (.0125, .003), (.0100, .003), (.0098, .001)], G, 28); lathe("keys", [(.0100, .0008), (0, .0008)], G, 24); lathe("glass", [(.0100, .0022), (0, .0032)], G, 24)
for x, sx in ((VX - .056, -1), (VX + .056, 1)): rod("black", (x - sx * .010, FRONT_POST - .024, BAR + .004), (x + sx * .012, FRONT_POST - .024, BAR + .004), .013, .002, 20); rod("chrome", (x - sx * .020, FRONT_POST - .030, BAR + .004), (x - sx * .008, FRONT_POST - .025, BAR + .004), .010)
hose("black", [(FX + .014, FY + .004, 1.052), (FX + .034, FY + .004, 1.040), (FX + .058, FY + .005, 1.042), (FX + .088, FY + .008, 1.080), (VX - .064, FRONT_POST - .024, 1.16), (VX - .062, FRONT_POST - .024, BAR - .004)], .0062)
hose("black", [(VX + .062, FRONT_POST - .024, BAR - .004), (VX + .068, FRONT_POST - .020, 1.12), (VX + .060, FRONT_POST - .010, .98), (.095, .055, SHELF + .03), (.092, .052, SHELF - .03), (.070, .030, .76), (.055, .012, .64), (.05, -.005, .575)], .0062)
rod("black", (.0935, .0535, SHELF - .005), (.0935, .0535, SHELF + .006), .012); rod("black", (-.0215, POST + .030, SHELF - .005), (-.0215, POST + .030, SHELF + .006), .009)
# Absorber: black plate held on the post, clear dome with latches, the canister of white soda lime pellets inside.
CX, CY = 0.0, -.100; C = Matrix.Translation((CX, CY, 0))
box("metal", (0, .035, .572), (.05, .14, .024), .003); rod("metal", (0, POST, .548), (0, POST, .600), .026); lathe("black", [(0, .556), (.106, .556), (.110, .560), (.110, .588), (.106, .592), (0, .592)], C, 64)
lathe("canister", [(0, .596), (.072, .596), (.0785, .604), (.0785, .730), (.0765, .738), (.045, .7495), (0, .7535)], C, 56); lathe("cuff", [(.0855, .716), (.0868, .716), (.0868, .734), (.0855, .734)], C, 64)
lathe("glass", [(.100, .592), (.100, .752), (.096, .770), (.084, .785), (.064, .793), (0, .796)], C, 64); lathe("black", [(.0995, .592), (.1035, .592), (.1035, .600), (.0995, .600)], C, 64)
pellet = bmesh.new(); bmesh.ops.create_icosphere(pellet, subdivisions=1, radius=1); pellets = parts["granules"]
def grain(where, normal):
    n = Vector(normal).normalized(); t = n.orthogonal().normalized(); t.rotate(Matrix.Rotation(random.uniform(0, 2 * math.pi), 3, n)); t = (t + n * random.uniform(-.25, .25)).normalized(); u = n.cross(t).normalized(); w = t.cross(u); l = random.uniform(.0025, .0031)  # about 5 mm, the upper end of the 2.5 to 5 mm (4 to 8 mesh) of real absorbent; larger ones looked like popcorn (N406). The app shades them as one surface, so that they do not flicker (N231, N271)
    m = Matrix((t * l, u * .0030, w * .0027)).transposed().to_4x4(); m.translation = Vector(where); mesh = bpy.data.meshes.new("g"); b = pellet.copy(); b.transform(m); b.to_mesh(mesh); b.free(); pellets.from_mesh(mesh); bpy.data.meshes.remove(mesh)
ROUND, ROWS = 97, 31  # packed in offset rows of grains wide enough to touch, each pushed a little aside: strewn along a spiral, as many grains lay in heaps with the smooth can bare between them (N969)
for k in range(ROUND * ROWS):
    row, i = divmod(k, ROUND); a = 2 * math.pi * (i + .5 * (row % 2)) / ROUND + random.gauss(0, .0075); r = .0803 + random.uniform(-.0004, .0004)
    grain((CX + r * math.cos(a), CY + r * math.sin(a), .600 + .137 * (row + .5) / ROWS + random.gauss(0, .0006)), (math.cos(a), math.sin(a), 0))
for k in range(900): a = 2.399963 * k + random.gauss(0, .03); q = .081 * math.sqrt((k + .5) / 900); grain((CX + q * math.cos(a), CY + q * math.sin(a), .7550 - .0165 * (q / .0785) ** 2 + random.uniform(0, .001)), (0, 0, 1))
for k in range(260): a = 2.399963 * k; q = random.uniform(.0785, .0845); grain((CX + q * math.cos(a), CY + q * math.sin(a), .7550 - .0165 * (q / .0785) ** 2 - random.uniform(0, .0015)), (0, 0, 1))  # up to the wall: a dark gap ran round the heap (N966)
for a in (math.radians(20), math.radians(160), math.radians(90)):
    o = Matrix.Translation((CX, CY, 0)) @ Matrix.Rotation(a, 4, "Z"); r3 = Matrix.Rotation(a, 4, "Z")
    box("chrome", o @ Vector((.1125, 0, .578)), (.005, .018, .030), .001, r3); box("chrome", o @ Vector((.1125, 0, .606)), (.004, .014, .022), .001, r3 @ Matrix.Rotation(math.radians(8), 4, "Y")); rod("chrome", o @ Vector((.107, -.009, .622)), o @ Vector((.107, .009, .622)), .0022, .0005, 10)
    for y in (-.008, .008): rod("chrome", o @ Vector((.115, y, .590)), o @ Vector((.107, y, .622)), .0014, .0003, 8)
# Manometer: deep black drum on the dome, printed scale; zero is up.
G = aim((-.030, CY - .015, .868), (-.030, CY - .10, .912))[0]; rod("chrome", (-.030, CY - .010, .788), (-.030, CY - .010, .830), .011); rod("black", (-.030, CY - .010, .790), (-.030, CY - .010, .802), .018)
gauge(G @ Matrix.Translation((0, 0, .020)), .046, .046, [(-126 + 4.2 * k, .15 if k % 10 == 0 else .10 if k % 5 == 0 else .06) for k in range(61)], 0, [(-84, "-40"), (-42, "-20"), (0, "0"), (42, "20"), (84, "40"), (-124, "-60"), (124, "60")])
rod("black", (-.002, CY + .040, .790), (-.002, CY + .040, .815), .012)
# Relief valve on the dome: glass body between turned rings (straight brushing ran across the round discs, N971), black knob, white cuff, blue scavenging hose down to the charcoal filter.
RX, RY = .050, CY + .012
rod("chrome", (RX, RY, .786), (RX, RY, .798), .020, .002, 64); rod("glass", (RX, RY, .798), (RX, RY, .828), .0165); rod("metal", (RX, RY, .800), (RX, RY, .826), .004, .001, 12); rod("chrome", (RX, RY, .828), (RX, RY, .838), .019, .002, 64); fluted("black", Matrix.Translation((RX, RY, .838)), .0115, .026, 14)
rod("cuff", (RX + .014, RY, .813), (RX + .048, RY + .004, .816), .0095); rod("cuff", (RX + .034, RY + .003, .815), (RX + .066, RY + .008, .817), .0125)
hose("blue", [(RX + .062, RY + .008, .817), (RX + .105, RY + .020, .812), (RX + .138, RY + .060, .74), (RX + .130, RY + .110, .60), (.13, CY + .175, .42), (.095, CY + .225, .30), (.075, CY + .235, .25)], .0115, .0022)
lathe("white", [(0, .115), (.044, .115), (.048, .12), (.048, .235), (.044, .24), (.016, .243), (.016, .256), (0, .256)], Matrix.Translation((.075, CY + .235, 0)), 40)
# The filter carries a printed label: a plain white can looked like a paper cut-out (N574).
can = Matrix.Translation((.075, CY + .235, 0)); printed("keys", .0483, .194, .222, 78, can)
# A title in the coloured band, one bold line and fine lines broken into words: three thick bars did not read as print (N621).
for m, r, z, h, words in (("white", .0486, .2045, .0075, (26, 34, 18)), ("print", .0483, .1800, .0060, (30, 22, 40)), *(("canister", .0483, .1690 - .0075 * k, .0026, w) for k, w in enumerate(((22, 12, 30, 18, 24), (14, 28, 20, 34), (30, 16, 24, 12, 20), (18, 26, 14))))):
    a = -62
    for w in words: printed(m, r, z, z + h, w / 2, can @ Matrix.Rotation(math.radians(a + w / 2), 4, "Z")); a += w + 5
# Reservoir bag: soft rubber, partly filled, with folds and a hanging loop.
rod("metal", (CX, CY, .558), (CX, CY, .525), .0165); rubber = parts["rubber"]; before = len(rubber.verts)
lathe("rubber", [(.0185, .532)] + [(.0185 + .050 * math.sin(math.pi * t ** 1.35) ** .85, .518 - .235 * t) for t in (k / 30 for k in range(1, 30))] + [(.013, .281), (.010, .268), (0, .266)], Matrix(), 64); rubber.verts.ensure_lookup_table()
for v in rubber.verts[before:]:
    a = math.atan2(v.co.y, v.co.x); t = (.518 - v.co.z) / .235; soft = max(0, min(1, t * 1.6)) * max(0, min(1, (1.08 - t) * 3)); q = 1 + soft * (.030 * math.sin(3 * a + 4 * t) + .022 * math.sin(7 * a - 5 * t)) + .05 * max(0, 1 - t * 4) * math.sin(9 * a) * (t > 0)
    v.co = Vector((CX + v.co.x * q * 1.04, CY + v.co.y * q * .74 + .010 * soft * math.sin(2.2 * t), v.co.z))
hose("rubber", [(CX, CY, .270), (CX + .008, CY, .258), (CX, CY, .246), (CX - .008, CY, .258), (CX, CY, .270)], .0024); lathe("rubber", [(.0195, .500), (.0215, .503), (.0215, .530), (.0195, .533)], C, 32)
# One-way valves of the breathing circuit: a round glass chamber with the white disc on its seat, between a body and a union nut with grip grooves, then the ports of the hoses. Square flanges on four thin screws looked like a wire cage (N967).
PORTS = []
for x in (-1, 1):
    a, n = Vector((x * .036, CY - .098, .578)), Vector((x * .10, -.86, -.50)).normalized(); m = Matrix.Translation(a) @ n.to_track_quat("Z", "Y").to_matrix().to_4x4(); up = m.to_3x3().inverted() @ Vector((0, 0, 1)); m = m @ Matrix.Rotation(math.atan2(up.y, up.x), 4, "Z")
    lathe("metal", [(.0140, -.004), (.0140, .004), (.0205, .0065), (.0215, .0075), (.0215, .0145), (.0205, .0155), (.0120, .0155), (.0120, .0195), (.0095, .0195), (0, .0170)], m, 40)
    lathe("glass", [(.0190, .0150), (.0190, .0385)], m, 36); lathe("white", [(0, .0197), (.0145, .0197), (.0150, .0202), (.0145, .0214), (0, .0214)], m, 32)
    lathe("metal", [(0, .0365), (.0170, .0365), (.0205, .0375), (.0215, .0385)] + [q for k in range(4) for q in ((.0215, .0400 + .0024 * k), (.0205, .0406 + .0024 * k), (.0205, .0412 + .0024 * k), (.0215, .0418 + .0024 * k))] + [(.0215, .0500), (.0200, .0512), (.0135, .0525), (.0125, .0535), (.0125, .066), (.0105, .066), (0, .060)], m, 40)
    PORTS.append((m @ Vector((0, 0, .050)), n))
# Monitor on the post: white housing, black front with a row of keys, knob, handle, sockets on the side for the patient cable. The app draws the picture.
tilt = Matrix.Rotation(math.radians(-8), 4, "X"); M = Matrix.Translation((.02, POST - .065, 1.445)) @ tilt; W, H, D = .285, .235, .125
rod("metal", (0, POST, 1.285), (0, POST, 1.3105), .022); box("aluminium", M @ Vector((-.01, .030, -H / 2 - .0026)), (.19, .150, .006), .002, tilt); box("housing", M.translation, (W, D, H), .016, tilt)  # the plate lies against the housing: it hung a finger below it (N547)
box("housing", M @ Vector((0, .072, -.008)), (W * .80, .040, H * .78), .014, tilt); box("black", M @ Vector((0, -D / 2 - .0005, -.004)), (.2640, .005, .2080), .004, tilt)
for k in range(6): box("keys", M @ Vector((-.085 + .031 * k, -D / 2 - .0030, -.090)), (.019, .0025, .0085), .001, tilt)
# Plain signs on the keys, in millimetres: list, freeze, up, down, alarm, home (N573).
bar = lambda x, y, w, h: [(x - w / 2, y - h / 2), (x + w / 2, y - h / 2), (x + w / 2, y + h / 2), (x - w / 2, y + h / 2)]
SIGNS = [[bar(0, y, 6, .8) for y in (-1.8, 0, 1.8)], [bar(x, 0, 1.4, 4.6) for x in (-1.4, 1.4)], [[(-2.6, -1.7), (2.6, -1.7), (0, 2.1)]], [[(2.6, 1.7), (-2.6, 1.7), (0, -2.1)]],
         [[(-2.4, -1.3), (2.4, -1.3), (1.6, -.5), (1.6, .9), (.8, 2.1), (-.8, 2.1), (-1.6, .9), (-1.6, -.5)], bar(0, -2.1, 1.4, .8)], [[(-2.9, .1), (2.9, .1), (0, 2.5)], bar(0, -1.1, 3.6, 2.4)]]
for k, sign in enumerate(SIGNS):
    for shape in sign: bm = bmesh.new(); bm.faces.new([bm.verts.new((x / 1000, y / 1000, 0)) for x, y in shape]); print_flat("housing", bm, M @ Matrix.Translation((-.085 + .031 * k, -D / 2 - .0045, -.090)) @ FACE)
F = M @ Matrix.Rotation(math.radians(90), 4, "X"); lathe("black", [(.0142, 0), (.0142, .0012), (.0125, .0012)], F @ Matrix.Translation((.112, -.090, D / 2 + .0028)), 40); lathe("housing", [(.0125, 0), (.0122, .0085), (.0112, .0108), (.0096, .0116), (.0088, .0110), (0, .0104)], F @ Matrix.Translation((.112, -.090, D / 2 + .0028)), 40)  # smooth, with a hollow for the finger: flutes of a millimetre broke into chips (N548)
for k in range(2): L = M @ Matrix.Translation((.1195, -D / 2 - .0030, .080 - .012 * k)) @ Matrix.Rotation(math.radians(90), 4, "X"); lathe("print", [(.0031, 0), (.0031, .0004), (.0024, .0004)], L, 24); lathe("keys" if k else "green", [(.0024, .0002), (.0022, .0010), (.0014, .0016), (0, .0019)], L, 24)  # round lamps with a domed cover in a dark ring: flat squares (N669)
# Air slots on the back (on the sides they broke into dots at a slant): from behind, the housing was one burnt-out white shape (N928).
for k in range(8): z = .018 + .0075 * k; box("black", M @ Vector((0, .0917, z - .03)), (.120, .0012, .0026), 0, tilt)
for x in (-1, 1): box("housing", M @ Vector((x * .062, .018, H / 2 + .012)), (.018, .026, .034), .006, tilt)
box("housing", M @ Vector((0, .018, H / 2 + .032)), (.150, .028, .014), .006, tilt); box("keys", M @ Vector((0, .018, H / 2 + .0392)), (.100, .016, .0014), .0005, tilt)
SIDE = M @ Matrix.Rotation(math.radians(90), 4, "Y")
for k, y in enumerate((-.022, .006, .034)): lathe(("green", "white", "keys")[k], [(.0095, W / 2 - .001), (.0095, W / 2 + .003), (.0065, W / 2 + .003), (.0060, W / 2 + .001), (0, W / 2 + .001)], SIDE @ Matrix.Translation((.045, y, 0)), 20)
rod("black", M @ Vector((W / 2 + .001, -.022, -.045)), M @ Vector((W / 2 + .026, -.022, -.049)), .0072); rod("cuff", M @ Vector((W / 2 + .001, .006, -.045)), M @ Vector((W / 2 + .024, .006, -.049)), .0062)
CABLES = [(M @ Vector((W / 2 + .025, -.022, -.049)), .0032), (M @ Vector((W / 2 + .023, .006, -.049)), .0036)]
hose("black", [M @ Vector((-.09, .088, -.06)), Vector((-.075, POST + .05, 1.30)), Vector((-.030, POST + .034, 1.18)), Vector((-.0215, POST + .030, .95)), Vector((-.0215, POST + .030, .80)), Vector((-.022, POST + .026, .60)), Vector((-.02, POST + .03, .30)), Vector((-.01, POST + .10, .05)), Vector((.03, POST + .30, .006)), Vector((.10, POST + .70, .006)), Vector((.088, POST + .97, .006)), Vector((.081, POST + 1.06, .020)), Vector((.080, POST + 1.12, .030))], .0036)
SCREEN = [M @ Vector((x * .108, -D / 2 - .0036, .014 + z * .0772)) for x, z in ((-1, -1), (1, -1), (1, 1), (-1, 1))]


def world(p): return PLACE + RIGHT * p.x + Vector((0, 1, 0)) * p.z - FRONT * p.y
def turn(d): return RIGHT * d.x + Vector((0, 1, 0)) * d.z - FRONT * d.y


records, objects = export("Anaesthesia", FIRST, MATERIALS, world, turn)
face = turn((SCREEN[1] - SCREEN[0]).cross(SCREEN[3] - SCREEN[0]).normalized())
records.append(write("Anaesthesia", FIRST + len(records), "monitor screen", ((0.004, 0.006, 0.008), 0.25, 0), [world(p) for p in SCREEN], [face] * 4, [0, 2, 1, 0, 3, 2]))
save("Anaesthesia", records, {"anaesthesia_source": "tools/ct_splenectomy/anaesthesia_station.py: own parametric model, not part of the preserved scene; display only",
    "breathing_ports_unity_m": [round(c, 5) for b, _ in PORTS for c in world(b)], "breathing_port_directions": [round(c, 5) for _, n in PORTS for c in turn(n)],
    "monitor_cable_ports_unity_m": [round(c, 5) for b, _ in CABLES for c in world(b)]})
if "--" in sys.argv:
    preview(objects, MATERIALS, (("", (-.75, -2.5, 1.45), (0, 0, .78), 56), ("-close", (-.45, -1.05, 1.25), (0, -.05, .88), 50), ("-top", (.15, -1.0, 1.45), (.02, 0, 1.22), 60)), sys.argv[-1], (900, 1300))
