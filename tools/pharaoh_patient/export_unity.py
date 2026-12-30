# Export the posed Pharaoh Hound for the CTSplenectomy Unity app (issue #178).
# Called from real.py when EXPORT=<dir> is set, after the skin, eyes and coat exist in the Blender scene.
# Frame: Unity patient-local metres, X = -Blender y (patient left = +X when dorsal), Y = Blender z (ventral up when dorsal), Z = Blender x (cranial).
# Files: skin.bytes (pos, normal, uv, indices), skin_albedo.png (baked base colour), eyes.bytes, eye_albedo.png,
# fibres.bytes (strand points + per-strand colour/width), export.json (counts, bounds, sources, hashes).
import bpy, os, json, struct, hashlib, math, numpy as np

def to_unity(P):
    P = np.asarray(P, float)
    return np.stack([-P[..., 1], P[..., 2], P[..., 0]], -1)

def _sha(path):
    return hashlib.sha256(open(path, 'rb').read()).hexdigest()

def _split_by_uv(me):
    """Unity needs one uv per vertex: split mesh vertices at UV seams. Returns pos, nrm, uv, tris."""
    me.calc_loop_triangles()
    nl = len(me.loops)
    lv = np.zeros(nl, np.int64); me.loops.foreach_get('vertex_index', lv)
    luv = np.zeros(nl * 2, np.float32); me.uv_layers.active.data.foreach_get('uv', luv); luv = luv.reshape(-1, 2)
    co = np.zeros(len(me.vertices) * 3); me.vertices.foreach_get('co', co); co = co.reshape(-1, 3)
    vn = np.zeros(len(me.vertices) * 3); me.vertices.foreach_get('normal', vn); vn = vn.reshape(-1, 3)
    key = np.c_[lv, np.round(luv * 65536).astype(np.int64)]
    uk, first, inv = np.unique(key, axis=0, return_index=True, return_inverse=True); inv = inv.ravel()
    tl = np.zeros(len(me.loop_triangles) * 3, np.int64); me.loop_triangles.foreach_get('loops', tl)
    tris = inv[tl].reshape(-1, 3)
    src = lv[first]
    return co[src], vn[src], luv[first], tris

def _bake_base_colour(ob, size, path, margin=8):
    sc = bpy.context.scene
    img = bpy.data.images.new(os.path.basename(path), size, size, alpha=False, float_buffer=False)
    for mat in ob.data.materials:
        nt = mat.node_tree; tn = nt.nodes.new('ShaderNodeTexImage'); tn.image = img; nt.nodes.active = tn
    bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); bpy.context.view_layer.objects.active = ob
    sc.render.engine = 'CYCLES'; sc.cycles.samples = 16; sc.cycles.use_denoising = False
    sc.render.bake.use_pass_direct = False; sc.render.bake.use_pass_indirect = False; sc.render.bake.use_pass_color = True
    sc.render.bake.margin = margin
    bpy.ops.object.bake(type='DIFFUSE', pass_filter={'COLOR'})
    img.filepath_raw = path; img.file_format = 'PNG'; img.save()

def _unwrap(ob, angle_deg=66, island_margin=0.003):
    bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.uv.smart_project(angle_limit=math.radians(angle_deg), island_margin=island_margin)
    bpy.ops.object.mode_set(mode='OBJECT')

def _write_mesh(path, pos, nrm, uv, tris):
    with open(path, 'wb') as f:
        f.write(struct.pack('<2i', len(pos), tris.size))
        f.write(np.c_[pos, nrm, uv].astype('<f4').tobytes())
        f.write(tris.astype('<i4').tobytes())

def hair_rgb(melanin, redness, tint, radial_roughness):
    """Approximate base colour of a Principled Hair (melanin) strand.
    Blender/Chiang 2016: melanin_qty = -ln(1-m); sigma_a = eu*(0.506,0.841,1.653) + pheo*(0.343,0.733,1.924), eu=qty*(1-r), pheo=qty*r.
    Inverse of Chiang's colour mapping: c = exp(-sqrt(sigma_a) * D(beta)), D = 5.969 - 0.215b + 2.532b^2 - 10.73b^3 + 5.574b^4 + 0.245b^5."""
    q = -np.log(np.clip(1 - np.asarray(melanin, float), 1e-4, 1))
    eu, ph = q * (1 - redness), q * redness
    sa = eu[:, None] * np.array([0.506, 0.841, 1.653]) + ph[:, None] * np.array([0.343, 0.733, 1.924])
    b = radial_roughness
    D = 5.969 - 0.215 * b + 2.532 * b**2 - 10.73 * b**3 + 5.574 * b**4 + 0.245 * b**5
    return np.exp(-np.sqrt(sa) * D) * np.asarray(tint, float)[None, :]

# Limb tie anchors for the table ties (LimbTies.cs), in the same form as LimbPoseSolver.Tie: ring centre, distal axis, mean ring radius.
# The carpus/tarsus is where the skin's dominant bone changes from forearm/shank to paw. The band and axis rings repeat LimbPoseSolver's
# tie rule (centre ring 0.015-0.025 m, axis ring 0.05-0.06 m proximal to the joint); here the distance is measured along the limb axis.
TIE_RING_M = (0.015, 0.025)
TIE_AXIS_RING_M = (0.05, 0.06)
TIE_ENVELOPE = 0.95  # declared assumption: share of ring skin points inside the band radius; the rest is local bulge the band compresses

def ties(S, F, dom):
    S = np.asarray(S, float); out = []
    for prox, dist, fore in (('lower_arm', ('hand', 'hand_anchor'), True), ('lower_leg', ('foot', 'foot_anchor'), False)):
        for side in 'LR':
            a = dom == prox + '_' + side; b = np.isin(dom, [d + '_' + side for d in dist])
            if not a.any() or not b.any(): raise ValueError('limb bones missing: ' + prox + '_' + side)
            tri = F[a[F].any(1) & b[F].any(1)]; edge = np.unique(tri[a[tri]])  # forearm/shank vertices on triangles that touch the paw
            joint = S[edge].mean(0); up = S[a].mean(0) - joint; up /= np.linalg.norm(up)
            t = (S - joint) @ up
            ring = a & (t >= TIE_RING_M[0]) & (t < TIE_RING_M[1]); above = a & (t >= TIE_AXIS_RING_M[0]) & (t < TIE_AXIS_RING_M[1])
            if ring.sum() < 8 or above.sum() < 8: raise ValueError('tie ring too sparse: ' + prox + '_' + side)
            centre = S[ring].mean(0); axis = centre - S[above].mean(0); axis /= np.linalg.norm(axis)
            # The ring is not round (the palmar/plantar side bulges), so the vertex mean sits off the limb centre. Use the centre of the
            # ring's extent across the axis, and a radius that keeps TIE_ENVELOPE of the ring inside the band (the band wraps the outline).
            u = np.cross(axis, [0.0, 0.0, 1.0] if abs(axis[2]) < 0.9 else [1.0, 0.0, 0.0]); u /= np.linalg.norm(u); v = np.cross(axis, u)
            q = S[ring] - centre; cu, cv = q @ u, q @ v
            centre = centre + u * (cu.min() + cu.max()) / 2 + v * (cv.min() + cv.max()) / 2
            q = S[ring] - centre; q -= np.outer(q @ axis, axis); radius = float(np.percentile(np.linalg.norm(q, axis=1), TIE_ENVELOPE * 100))
            c, d = to_unity(centre), to_unity(axis)
            out.append({'name': ('fore' if fore else 'hind') + ('+x' if c[0] > 0 else '-x'), 'centre': c.round(5).tolist(), 'axis': d.round(5).tolist(),
                        'radius': round(radius, 5), 'fore': fore, 'ring_vertices': int(ring.sum())})
    return out

# Real-time grade (issue #178 coat follow-up). At the app's camera distances the 70-20 um strands cover far less than a pixel, so the
# baked skin colour carries most of the coat's look, and the single-strand Chiang colour lacks the brightening that strand-to-strand
# scattering gives a dense coat in Cycles. Both are lifted by per-channel gains on 8-bit sRGB values (clamped), set in the coat JSON
# (realtime_skin_gain_srgb, realtime_fibre_gain_srgb) and chosen by blind ranking of native captures; see that JSON's _realtime note.
def grade_skin(path, gain):
    im = bpy.data.images.load(path); px = np.array(im.pixels[:]).reshape(-1, 4)
    c = np.round(px[:, :3] * 255); px[:, :3] = np.minimum(c * _gain_map(c / 255, gain), 255) / 255
    im.pixels[:] = px.ravel(); im.save(); bpy.data.images.remove(im)

def grade_fibres(rgb, gain):
    c = np.power(rgb, 1 / 2.2); return np.minimum(c * _gain_map(c, gain), 1.0) ** 2.2

# White markings (toes, tail tip, star) keep their colour: the gain fades out with sRGB saturation, min/max channel from WHITE_FADE[0]
# (tan coat about 0.23-0.30) to WHITE_FADE[1] (white coat 0.93). Declared assumption; without it the gains clip the white toes
# (Windows COAT182-325: 28% of right hind toe pixels at min(RGB)>=240).
WHITE_FADE = (0.45, 0.85)
def _gain_map(c, gain):
    s = c.min(1) / np.maximum(c.max(1), 1e-6); w = np.clip((s - WHITE_FADE[0]) / (WHITE_FADE[1] - WHITE_FADE[0]), 0, 1)[:, None]
    return np.asarray(gain, float)[None, :] * (1 - w) + w

def fill_unbaked(path, pos, uv, tris):
    """Colour every texel the bake left at exactly 0. Skin triangles smaller than a texel can miss every texel centre; the hole then reads as a
    black slit where another pose stretches that skin. Texels inside such a triangle take the colour of the skin around it on the surface
    (pos joins vertices split at UV seams); the rest take the mean of the nearest coloured texels (halve the image until full, then fill back)."""
    im = bpy.data.images.load(path); w, h = im.size; a = np.array(im.pixels[:], dtype=np.float32).reshape(h, w, 4); c = a[..., :3]; empty0 = float((c.max(2) == 0).mean())
    join = np.unique(np.round(pos * 1e6).astype(np.int64), axis=0, return_inverse=True)[1].ravel()[tris]; K = np.array([(1, 1, 1), (4, 1, 1), (1, 4, 1), (1, 1, 4)], float); K /= K.sum(1)[:, None]
    q = np.einsum('kc,tcx->tkx', K, uv[tris]); iy = np.clip((q[..., 1] * h).astype(int), 0, h - 1); ix = np.clip((q[..., 0] * w).astype(int), 0, w - 1); nv = join.max() + 1
    for _ in range(40):
        col = c[iy, ix]; ok = col.max(2) > 0; todo = ~ok.all(1)
        if not todo.any(): break
        n = ok.sum(1); tc = (col * ok[..., None]).sum(1) / np.maximum(n, 1)[:, None]; good = n > 0
        cnt = np.bincount(join[good].ravel(), minlength=nv); vc = np.stack([np.bincount(join[good].ravel(), np.repeat(tc[good, k], 3), nv) for k in range(3)], 1) / np.maximum(cnt, 1)[:, None]
        have = cnt[join] > 0; m = have.sum(1); fc = (vc[join] * have[..., None]).sum(1) / np.maximum(m, 1)[:, None]; t, k = np.nonzero(~ok & (m > 0)[:, None])
        if not len(t): break
        c[iy[t, k], ix[t, k]] = np.where(good[t, None], tc[t], fc[t])
    def fill(c, ok):
        if ok.all() or min(ok.shape) < 2 or any(n % 2 for n in ok.shape): return c
        q = lambda v: v[0::2, 0::2] + v[1::2, 0::2] + v[0::2, 1::2] + v[1::2, 1::2]
        n = q(ok.astype(np.float32)); half = q(c * ok[..., None]) / np.maximum(n, 1)[..., None]
        return np.where(ok[..., None], c, fill(half, n > 0).repeat(2, 0).repeat(2, 1))
    a[..., :3] = fill(c, c.max(2) > 0); assert a[..., :3].max(2).min() > 0, 'texture still has unbaked texels'
    im.pixels[:] = a.ravel(); im.save(); bpy.data.images.remove(im); print('FILL unbaked share %.3f' % empty0)

def grade_existing(out, col):
    """Apply the grade to an ungraded export folder in place (skin_albedo.png, fibres.bytes) and refresh export.json."""
    grade_skin(os.path.join(out, 'skin_albedo.png'), col['realtime_skin_gain_srgb'])
    fp = os.path.join(out, 'fibres.bytes'); b = bytearray(open(fp, 'rb').read()); s, n = struct.unpack('<2i', b[:8])
    o = 8 + s * n * 12; rgb = np.frombuffer(bytes(b[o:o + s * 12]), '<f4').reshape(s, 3).astype(float)
    b[o:o + s * 12] = grade_fibres(rgb, col['realtime_fibre_gain_srgb']).astype('<f4').tobytes(); open(fp, 'wb').write(b)
    ep = os.path.join(out, 'export.json'); info = json.load(open(ep)); _grade_info(info, col)
    for fn in ('skin_albedo.png', 'fibres.bytes'): info['hashes'][fn] = _sha(os.path.join(out, fn))
    json.dump(info, open(ep, 'w'), indent=1)

def _grade_info(info, col):
    info['realtime_grade'] = {'skin_gain_srgb': col['realtime_skin_gain_srgb'], 'fibre_gain_srgb': col['realtime_fibre_gain_srgb'], 'white_fade': list(WHITE_FADE), 'note': 'export_unity.grade_skin/grade_fibres'}

def run(g):
    out = os.environ['EXPORT']; os.makedirs(out, exist_ok=True)
    T = ties(g['S'], g['F'], g['dom'])
    json.dump({'_src': 'export_unity.ties: limb tie anchors, Unity patient-local metres (issue #178)', 'ties': T}, open(os.path.join(out, 'ties.json'), 'w'), indent=1)
    # TIES_ONLY also prints the posed skin bounds (before sag.py), so a pose can be checked against the table length quickly (#225 p0 overview).
    if os.environ.get('TIES_ONLY'): U = to_unity(g['S']); print('TIES', T); print('SKIN_BOUNDS', U.min(0).round(4).tolist(), U.max(0).round(4).tolist()); return
    HC = g['HC']; info = {'_src': 'real.py EXPORT, issue #178. Units metres; Unity patient-local frame (see export_unity.py header).',
                          'shape_json': os.environ.get('SHAPE_JSON'), 'hair_json': os.environ.get('HAIR_JSON'), 'coat_json': os.environ.get('COL_JSON'),
                          'pose_json': g['POSE']}
    tex = int(os.environ.get('EXPORT_TEX', '4096'))
    # skin
    skin = bpy.data.objects['skin']
    _unwrap(skin); _bake_base_colour(skin, tex, os.path.join(out, 'skin_albedo.png'))
    COL = g['COL']
    if 'realtime_skin_gain_srgb' in COL: grade_skin(os.path.join(out, 'skin_albedo.png'), COL['realtime_skin_gain_srgb'])
    pos, nrm, uv, tris = _split_by_uv(skin.data)
    fill_unbaked(os.path.join(out, 'skin_albedo.png'), pos, uv, tris)
    pos, nrm = to_unity(pos), to_unity(nrm)
    tris = tris[:, [0, 2, 1]]  # handedness flip reverses winding
    _write_mesh(os.path.join(out, 'skin.bytes'), pos, nrm, uv, tris)
    info['skin'] = {'vertices': len(pos), 'triangles': len(tris), 'bounds_m': [pos.min(0).round(4).tolist(), pos.max(0).round(4).tolist()], 'texture': tex}
    # eyes: UV spheres keep their own UVs
    eyes = [o for o in bpy.data.objects if o.type == 'MESH' and o.data.materials and o.data.materials[0].name.startswith('eye')]
    if eyes:
        bpy.ops.object.select_all(action='DESELECT')
        for o in eyes: o.select_set(True)
        bpy.context.view_layer.objects.active = eyes[0]; bpy.ops.object.convert(target='MESH'); bpy.ops.object.join(); eo = bpy.context.active_object
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        _bake_base_colour(eo, 512, os.path.join(out, 'eye_albedo.png'), margin=2)
        p2, n2, u2, t2 = _split_by_uv(eo.data); p2, n2 = to_unity(p2), to_unity(n2)
        _write_mesh(os.path.join(out, 'eyes.bytes'), p2, n2, u2, t2[:, [0, 2, 1]])
        info['eyes'] = {'vertices': len(p2), 'triangles': len(t2)}
    # coat strands
    Pp, NHs, nseg = g['Pp'], g['NH'], g['nseg']
    rgb = hair_rgb(g['mel'], HC['melanin_redness'], HC.get('hair_tint', [1, 1, 1]), HC['bsdf_radial_roughness'])
    if 'realtime_fibre_gain_srgb' in COL: rgb = grade_fibres(rgb, COL['realtime_fibre_gain_srgb'])
    P = to_unity(Pp).astype('<f4')
    rad = np.linspace(HC['radius_root_m'], HC['radius_tip_m'], nseg)
    with open(os.path.join(out, 'fibres.bytes'), 'wb') as f:
        f.write(struct.pack('<2i', NHs, nseg)); f.write(P.tobytes()); f.write(rgb.astype('<f4').tobytes()); f.write(rad.astype('<f4').tobytes())
    info['fibres'] = {'strands': int(NHs), 'points_per_strand': int(nseg), 'radius_root_m': HC['radius_root_m'], 'radius_tip_m': HC['radius_tip_m'],
                      'colour': 'Chiang 2016 inverse colour mapping of the Cycles melanin parameters (hair_rgb in export_unity.py); approximation, compare against Cycles renders'}
    if 'realtime_skin_gain_srgb' in COL: _grade_info(info, COL)
    info['hashes'] = {fn: _sha(os.path.join(out, fn)) for fn in sorted(os.listdir(out)) if fn != 'export.json'}
    json.dump(info, open(os.path.join(out, 'export.json'), 'w'), indent=1)
    print('EXPORT done', json.dumps({k: v for k, v in info.items() if k != 'hashes'}))
