"""Shared drawing and export for the parametric room models of the CT splenectomy app (anaesthesia_station.py, operating_room.py).
Blender frame of a model: right-handed, metres, z up from the floor. A script gives the function that turns its points into Unity world points.
"""
import bpy, bmesh, hashlib, json, math, os, random, struct, uuid
from mathutils import Matrix, Vector

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Applications/CTSplenectomy/Assets/Surgery/EnvironmentAssets/Resources/ExistingScene")
parts = {}             # group + material -> mesh so far
flat = []              # printed faces: they keep their own front, which no closed surface tells
place = [Matrix()]     # where the item being drawn stands
group = [""]           # prefix of the record name


def print_flat(material, bm, matrix):
    bm.transform(place[0] @ matrix); flat.append((group[0] + material, bm))


def put(material, bm, matrix=Matrix()):
    if material in ("glass", "film"): bmesh.ops.triangulate(bm, faces=bm.faces[:])  # clear faces cover each other in the order they are drawn: cut at the end, half of each quad came last, and the liquid in a bottle showed a row of teeth (N457)
    bm.transform(place[0] @ matrix); mesh = bpy.data.meshes.new("part"); bm.to_mesh(mesh); bm.free(); parts.setdefault(group[0] + material, bmesh.new()).from_mesh(mesh); bpy.data.meshes.remove(mesh)


def aim(a, b):
    d = Vector(b) - Vector(a); return Matrix.Translation(a) @ d.to_track_quat("Z", "Y").to_matrix().to_4x4(), d.length


def box(material, centre, size, bevel=0.004, turn=Matrix()):
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1); bm.transform(Matrix.Diagonal((*size, 1)))
    if bevel: bmesh.ops.bevel(bm, geom=bm.edges[:], offset=bevel, segments=3 if bevel < .010 else 7, profile=0.5, affect="EDGES")
    put(material, bm, Matrix.Translation(centre) @ turn)


def lathe(material, profile, matrix=Matrix(), n=40):
    """profile: (radius, height) from bottom to top, turned about z; ends with radius 0 are closed."""
    bm = bmesh.new(); rings = []
    for r, h in profile:
        rings.append([bm.verts.new((0, 0, h))] if r < 1e-6 else [bm.verts.new((r * math.cos(2 * math.pi * i / n), r * math.sin(2 * math.pi * i / n), h)) for i in range(n)])
    for a, b in zip(rings, rings[1:]):
        for i in range(n):
            j = (i + 1) % n
            if len(a) == 1 and len(b) == 1: continue
            bm.faces.new([a[0], b[j], b[i]] if len(a) == 1 else [a[i], a[j], b[0]] if len(b) == 1 else [a[i], a[j], b[j], b[i]])
    put(material, bm, matrix)


def pressed(material, x, y, z, w, d, r, rows):
    """Closed plate or cap with round corners: rows of (how far outside the outline, height), from the top round the edge to the underside."""
    bm = bmesh.new(); rings = [[bm.verts.new((x + sx * (w / 2 - r) + (r + grow) * math.cos(math.radians(q + 15 * k)), y + sy * (d / 2 - r) + (r + grow) * math.sin(math.radians(q + 15 * k)), z + up)) for sx, sy, q in ((1, 1, 0), (-1, 1, 90), (-1, -1, 180), (1, -1, 270)) for k in range(7)] for grow, up in rows]
    for a, b in zip(rings, rings[1:]):
        for k in range(28): bm.faces.new((a[k], b[k], b[(k + 1) % 28], a[(k + 1) % 28]))
    bm.faces.new(rings[0]); bm.faces.new(rings[-1][::-1]); put(material, bm)


def rod(material, a, b, r, round_=0.002, n=24):
    m, l = aim(a, b); e = min(round_, r * 0.5); lathe(material, [(0, 0), (r - e, 0), (r, e), (r, l - e), (r - e, l), (0, l)], m, n)


def text(material, string, size, matrix, round_=0, along=0, fine=2):
    """Printed characters as flat faces in the plane z = 0 of the matrix, centred. With round_ they follow a cylinder of that radius behind the plane, moved along its girth. fine: steps in each curve of the letters."""
    c = bpy.data.curves.new("t", "FONT"); c.body = string; c.size = size; c.align_x = "CENTER"; c.align_y = "CENTER"; c.resolution_u = fine; o = bpy.data.objects.new("t", c)
    bpy.context.scene.collection.objects.link(o); mesh = bpy.data.meshes.new_from_object(o.evaluated_get(bpy.context.evaluated_depsgraph_get())); bm = bmesh.new(); bm.from_mesh(mesh)
    if round_:
        for v in bm.verts: a = (v.co.x + along) / round_; v.co = Vector((round_ * math.sin(a), v.co.y, round_ * math.cos(a) - round_))
    print_flat(material, bm, matrix); bpy.data.objects.remove(o); bpy.data.curves.remove(c); bpy.data.meshes.remove(mesh)


def printed(material, r, z0, z1, half, matrix):
    """Field printed on the front of a cylinder, from -half to half degrees."""
    n = 24; bm = bmesh.new(); at = [math.radians(-90 - half + 2 * half * k / n) for k in range(n + 1)]; low, high = ([bm.verts.new((r * math.cos(a), r * math.sin(a), z)) for a in at] for z in (z0, z1))
    for k in range(n): bm.faces.new((low[k], low[k + 1], high[k + 1], high[k]))
    print_flat(material, bm, matrix)


def gauge(matrix, r, depth, marks, needle, labels=()):
    """Round gauge, its face towards +z of the matrix: drum, white face, scale, needle, glass. marks: (angle, length); angles in degrees, 0 = up, clockwise."""
    def at(angle, radius, z): a = math.radians(90 - angle); return matrix @ Matrix.Translation((radius * math.cos(a), radius * math.sin(a), z)) @ Matrix.Rotation(a, 4, "Z")
    lathe("black", [(0, -depth), (r * .93, -depth), (r, -depth + r * .07), (r, -.002), (r * .97, .003), (r * .91, .003), (r * .90, -.004)], matrix, 56); lathe("white", [(r * .90, -.005), (0, -.005)], matrix, 48)
    for angle, l in marks: box("print", (0, 0, 0), (r * l, r * .020 if l > .1 else r * .012, .0004), 0, at(angle, r * (.82 - l / 2), -.0048))
    for angle, word in labels: a = math.radians(90 - angle); text("print", word, r * .21, matrix @ Matrix.Translation((r * .54 * math.cos(a), r * .54 * math.sin(a), -.0045)))
    box("print", (0, 0, 0), (r * .86, r * .035, .0006), 0, at(needle, r * .27, -.0036)); lathe("print", [(r * .07, -.0045), (r * .07, -.003), (0, -.003)], matrix, 16); lathe("glass", [(r * .92, .0005), (0, .0022)], matrix, 40)


def fluted(material, matrix, r, h, n=18):
    """Knob with grip ribs."""
    lathe(material, [(0, 0), (r * .92, 0), (r * .92, h - .002), (r * .82, h), (0, h)], matrix, n * 2)
    for k in range(n): a = 2 * math.pi * k / n; box(material, (0, 0, 0), (r * .12, r * .16, h * .86), 0, matrix @ Matrix.Rotation(a, 4, "Z") @ Matrix.Translation((r * .94, 0, h * .46)))


def hose(material, points, r, rib=0, pitch=0.007, n=12, bend=.157):
    """Smooth tube through the points; rib: height of the corrugation."""
    p = [Vector(q) for q in points]; dense = []; n = max(n, 20) if rib else n
    for i in range(len(p) - 1):
        a, b, c, d = p[max(i - 1, 0)], p[i], p[i + 1], p[min(i + 2, len(p) - 1)]
        for k in range(40):
            t = k / 40; dense.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    dense.append(p[-1]); path = [dense[0]]
    if rib:
        step = left = pitch / 4
        for a, b in zip(dense, dense[1:]):
            l = (b - a).length; at = left
            while at <= l: path.append(a.lerp(b, at / l)); at += step
            left = at - l
    else:  # a ring every 12 mm, and one for every 9 degrees of a bend: with the length alone a finger ring had six corners and stayed open (N494, N497)
        gone = 0; heading = None
        for a, b in zip(dense, dense[1:]):
            d = b - a; gone += d.length
            if d.length < 1e-7: continue
            if heading is None: heading = d
            if gone >= .012 or d.angle(heading) > bend: path.append(b); gone = 0; heading = d
        if (path[-1] - dense[-1]).length > 1e-5: path.append(dense[-1])
    bm = bmesh.new(); side = None; rings = []
    for i, q in enumerate(path):
        d = (path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]).normalized()
        side = (d.orthogonal() if side is None else side - d * side.dot(d)).normalized(); up = d.cross(side); rr = r + rib * (0, .75, 1, .75)[i % 4]  # round ribs with a narrow valley: square ones on twelve corners looked cut from card (N642)
        rings.append([bm.verts.new(q + rr * (math.cos(2 * math.pi * k / n) * side + math.sin(2 * math.pi * k / n) * up)) for k in range(n)])
    for a, b in zip(rings, rings[1:]):
        for k in range(n): bm.faces.new([a[k], a[(k + 1) % n], b[(k + 1) % n], b[k]])
    bm.faces.new(rings[0][::-1]); bm.faces.new(rings[-1]); put(material, bm)
    return dense


def write(prefix, number, name, material, verts, normals, tris):
    data = struct.pack("<ii", len(verts), len(tris)) + b"".join(struct.pack("<3f", *v) for v in verts) + b"".join(struct.pack("<3f", *n) for n in normals) + struct.pack(f"<{len(tris)}i", *tris)
    file = f"mesh_{number:03d}"; open(os.path.join(OUT, file + ".bytes"), "wb").write(data); meta = os.path.join(OUT, file + ".bytes.meta")
    if not os.path.exists(meta): open(meta, "w").write(f"fileFormatVersion: 2\nguid: {uuid.uuid5(uuid.NAMESPACE_URL, f'dcl/{prefix.lower()}/' + file).hex}\nTextScriptImporter:\n  externalObjects: {{}}\n  userData:\n  assetBundleName:\n  assetBundleVariant:\n")
    colour, rough, metal = material[:3]
    return {"name": prefix + " " + name, "file": file, "category": "environment", "color": [*colour, material[3] if len(material) > 3 else 1.0], "roughness": rough, "metallic": metal,
            "vertices": len(verts), "triangles": len(tris) // 3, "sha256": hashlib.sha256(data).hexdigest()}


def export(prefix, first, materials, world, turn):
    """Writes one record per group and material as "<prefix> <group><material>", replacing the records of that prefix, and returns the Blender objects."""
    for name, _ in flat: parts.setdefault(name, bmesh.new())
    records = []; objects = []
    for name, bm in parts.items():
        # Four-sided faces are cut only when written: cut before, their halves pulled the normals of a round post 5 degrees apart between its ends, and it looked fluted, with a glint in dots at its edge (N773).
        bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 4]); bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
        for f in [f for n, f in flat if n == name]:
            bmesh.ops.triangulate(f, faces=f.faces[:]); m = bpy.data.meshes.new("part"); f.to_mesh(m); f.free(); bm.from_mesh(m); bpy.data.meshes.remove(m)
        mesh = bpy.data.meshes.new(name); bm.to_mesh(mesh)
        for p in mesh.polygons: p.use_smooth = True
        mesh.set_sharp_from_angle(angle=math.radians(60 if name.endswith("granules") else 40)); o = bpy.data.objects.new("weigh", mesh); bpy.context.scene.collection.objects.link(o)
        w = o.modifiers.new("weigh", "WEIGHTED_NORMAL"); w.keep_sharp = True; w.weight = 100  # the flat faces keep their own shading; the rounding beside them carries the whole turn
        weighed = bpy.data.meshes.new_from_object(o.evaluated_get(bpy.context.evaluated_depsgraph_get())); bpy.data.objects.remove(o); bpy.data.meshes.remove(mesh); mesh = weighed; index = {}; verts = []; normals = []; tris = []; corner = mesh.corner_normals
        mesh.calc_loop_triangles()
        for p in mesh.loop_triangles:
            ids = []
            for l in p.loops:
                v = mesh.vertices[mesh.loops[l].vertex_index].co; n = corner[l].vector; key = (mesh.loops[l].vertex_index, *(round(c, 3) for c in n))
                if key not in index: index[key] = len(verts); verts.append(world(v)); normals.append(turn(n))
                ids.append(index[key])
            tris += [ids[0], ids[2], ids[1]]  # the Blender frame is right-handed, Unity's is not
        material = materials[name.split("|")[-1]]; records.append(write(prefix, first + len(records), name.replace("|", " "), material, verts, normals, tris)); o = bpy.data.objects.new(name, mesh); o["material"] = name.split("|")[-1]; objects.append(o)
    return records, objects


def save(prefix, records, fields):
    path = os.path.join(OUT, "manifest.json"); text = open(path, encoding="utf-8").read(); d = json.loads(text); old = [r["file"] for r in d["records"] if r["name"].startswith(prefix + " ")]
    d["records"] = [r for r in d["records"] if not r["name"].startswith(prefix + " ")] + records; d.update(fields); used = {r["file"] for r in d["records"]}
    assert len(used) == len(d["records"]), "two records share a file"
    for f in old:
        if f not in used: [os.remove(os.path.join(OUT, f + e)) for e in (".bytes", ".bytes.meta")]
    open(path, "w", encoding="utf-8").write(json.dumps(d, indent=2, ensure_ascii=False) + ("\n" if text.endswith("\n") else ""))
    print("MODEL", prefix, "triangles", sum(r["triangles"] for r in records), "records", len(records))


def preview(objects, materials, views, path, size=(1200, 900), light=(-1, -1.5, 2.4), energy=40):
    s = bpy.context.scene
    for o in list(s.objects): bpy.data.objects.remove(o)
    for o in objects:
        m = bpy.data.materials.new(o.name); c, r, k, a = (*materials[o["material"]], 1.0)[:4]; m.use_nodes = True; b = m.node_tree.nodes["Principled BSDF"]; b.inputs["Base Color"].default_value = (*(min(1, v) for v in c), 1); b.inputs["Roughness"].default_value = r; b.inputs["Metallic"].default_value = k; b.inputs["Alpha"].default_value = a
        o.data.materials.append(m); s.collection.objects.link(o)
    s.world.use_nodes = True; s.world.node_tree.nodes["Background"].inputs[0].default_value = (.6, .65, .7, 1)
    l = bpy.data.lights.new("l", "AREA"); l.energy = energy; l.size = 1; lo = bpy.data.objects.new("l", l); lo.location = light; lo.rotation_euler = (Vector((0, 0, .7)) - lo.location).to_track_quat("-Z", "Y").to_euler(); s.collection.objects.link(lo)
    cam = bpy.data.cameras.new("c"); co = bpy.data.objects.new("c", cam); s.collection.objects.link(co); s.camera = co; s.render.engine = "BLENDER_EEVEE"; s.render.resolution_x, s.render.resolution_y = size
    for tag, eye, aim_at, lens in views:
        cam.lens = lens; co.location = eye; co.rotation_euler = (Vector(aim_at) - co.location).to_track_quat("-Z", "Y").to_euler(); s.render.filepath = path.replace(".png", tag + ".png"); bpy.ops.render.render(write_still=True)
