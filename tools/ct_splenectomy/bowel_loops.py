#!/usr/bin/env python3
"""Display-only bowel loops swept along the skeleton of the CT bowel segmentation.

User decision 2026-11-11 (option A in docs/ct-splenectomy/design/BOWEL_LOOP_DISPLAY.md): the CT bowel
segmentation is one blob; show tubes that follow its centre lines instead. The CT mesh stays the contact
and judgment surface. Output uses the CT mesh byte layout (int32 nv, int32 ni, float32 xyz*nv, int32 idx*ni)
in the same local frame as Resources/CT/bowel.bytes, plus a JSON receipt with the source hash and settings.

Stage 15 (2026-11-22, user decision 8 via W_DCL_OPERATOR, educational approximation, nothing measured): separate pieces under
MIN_COMPONENT_FRACTION of the vertices are dropped (a broken-off short loop showed as a floating oval), and the two tubes of a
joint meet in a smooth union of JOINT_BLEND_MM instead of a crease (it read as a pit in close-c).

Needs numpy only. Usage: bowel_loops.py <bowel.bytes> <out.bytes> <receipt.json> [source note for the receipt]
"""
import hashlib, heapq, json, struct, sys
import numpy as np

VOXEL = 0.001          # m; CT bowel extent is about 118 x 70 x 188 mm
MIN_RADIUS_VOX = 2.5   # ridge voxels must be at least this deep inside the blob
RIDGE_DIRECTIONS = 9   # of 13 axis pairs where the voxel is a distance maximum (tube centre lines)
MIN_PATH_MM = 40.0     # shorter skeleton branches are pruned (stage 16: short stubs read as noodle ends)
SMOOTH_PASSES = 30      # stage 16: centre lines bend in broad loops, not short wiggles
RADIUS_SMOOTH_PASSES = 200 # radius varies slowly along a loop instead of beading with the inscribed radius
GRID_MM = 1.0          # surface extraction grid
SAMPLE_MM = 0.5        # ball spacing along a centre line
TAUBIN_PASSES = 6
GROOVE_MM = 1.5        # depth of the crease cut where two different loops touch
GROOVE_WIDTH_MM = 2.0  # crease width (field difference between the two nearest loops)
GROOVE_BLUR_PASSES = 4  # soften the crease edges; a sharp crease leaves cells joining two sheets (dark specks)
RADIUS_SCALE = 0.95    # tube radius as a fraction of the local inscribed radius, so tubes stay inside the CT surface
JOIN_MM = 0.0          # stage 16: 0 = no T-joins. A joined end made the tubes branch like noodles; the real small intestine is one unbranched tube, so ends stay round tips that read as a loop passing under another (was 12 mm)
JOINT_BLEND_MM = 2.0   # smooth-union width between the two tubes of a joint; the plain ball union left a 0.7 mm crease pit there
RADIUS_FLOOR_QUANTILE = 0.5  # stage 16: no tube thinner than this quantile of the CT inscribed radius, so the bowel keeps one calibre instead of thinning to noodles; derived from the CT, not a measured diameter
MIN_COMPONENT_FRACTION = 0.05  # surface pieces with fewer vertices than this share of the whole are dropped (a broken-off short loop)


def load(path):
    data = open(path, 'rb').read()
    nv, ni = struct.unpack('<ii', data[:8])
    v = np.frombuffer(data, '<f4', nv * 3, 8).reshape(nv, 3).astype(np.float64)
    t = np.frombuffer(data, '<i4', ni, 8 + nv * 12).reshape(-1, 3)
    return data, v, t


def voxelize(v, t):
    lo = v.min(0) - 2 * VOXEL
    shape = np.ceil((v.max(0) + 2 * VOXEL - lo) / VOXEL).astype(int)
    # Parity along z: every triangle toggles the columns whose centres it covers in xy, at its z.
    hits = [[] for _ in range(shape[0] * shape[1])]
    a, b, c = v[t[:, 0]], v[t[:, 1]], v[t[:, 2]]
    for i in range(len(t)):
        p0, p1, p2 = a[i], b[i], c[i]
        xs = (min(p0[0], p1[0], p2[0]) - lo[0]) / VOXEL - 0.5, (max(p0[0], p1[0], p2[0]) - lo[0]) / VOXEL - 0.5
        ys = (min(p0[1], p1[1], p2[1]) - lo[1]) / VOXEL - 0.5, (max(p0[1], p1[1], p2[1]) - lo[1]) / VOXEL - 0.5
        d = (p1[1] - p2[1]) * (p0[0] - p2[0]) + (p2[0] - p1[0]) * (p0[1] - p2[1])
        if abs(d) < 1e-18:
            continue
        for ix in range(int(np.ceil(xs[0])), int(np.floor(xs[1])) + 1):
            for iy in range(int(np.ceil(ys[0])), int(np.floor(ys[1])) + 1):
                x, y = lo[0] + (ix + 0.5) * VOXEL, lo[1] + (iy + 0.5) * VOXEL
                w0 = ((p1[1] - p2[1]) * (x - p2[0]) + (p2[0] - p1[0]) * (y - p2[1])) / d
                w1 = ((p2[1] - p0[1]) * (x - p2[0]) + (p0[0] - p2[0]) * (y - p2[1])) / d
                w2 = 1 - w0 - w1
                if w0 < 0 or w1 < 0 or w2 < 0:
                    continue
                hits[ix * shape[1] + iy].append(w0 * p0[2] + w1 * p1[2] + w2 * p2[2])
    grid = np.zeros(shape, bool)
    zc = lo[2] + (np.arange(shape[2]) + 0.5) * VOXEL
    for ix in range(shape[0]):
        for iy in range(shape[1]):
            h = hits[ix * shape[1] + iy]
            if len(h) < 2:
                continue
            h = np.sort(h)
            for k in range(0, len(h) - 1, 2):
                grid[ix, iy] |= (zc >= h[k]) & (zc <= h[k + 1])
    return grid, lo


def distance(grid):
    # Chamfer 3-4-5 style approximation with 26-neighbour relaxation; good enough for ridge detection.
    big = 1e9
    dist = np.where(grid, big, 0.0)
    steps = [(dx, dy, dz) for dx in (-1, 0, 1) for dy in (-1, 0, 1) for dz in (-1, 0, 1) if (dx, dy, dz) != (0, 0, 0)]
    while True:
        prev = dist.copy()
        for dx, dy, dz in steps:
            shifted = np.roll(dist, (dx, dy, dz), (0, 1, 2)) + np.sqrt(dx * dx + dy * dy + dz * dz)
            dist = np.minimum(dist, np.where(grid, shifted, 0.0))
        if np.array_equal(prev, dist):
            return dist


def ridge(dist):
    pairs = [(1, 0, 0), (0, 1, 0), (0, 0, 1), (1, 1, 0), (1, -1, 0), (1, 0, 1), (1, 0, -1), (0, 1, 1), (0, 1, -1),
             (1, 1, 1), (1, 1, -1), (1, -1, 1), (1, -1, -1)]
    count = np.zeros(dist.shape, int)
    for d in pairs:
        f = np.roll(dist, d, (0, 1, 2)); b = np.roll(dist, tuple(-x for x in d), (0, 1, 2))
        count += (dist >= f) & (dist >= b)
    return (count >= RIDGE_DIRECTIONS) & (dist >= MIN_RADIUS_VOX)


def skeleton_paths(mask, dist):
    pts = np.argwhere(mask)
    index = {tuple(p): i for i, p in enumerate(pts)}
    # Graph over ridge voxels within 2 voxels; minimum spanning forest keeps one path through each tube.
    edges = []
    offs = [(dx, dy, dz) for dx in range(-2, 3) for dy in range(-2, 3) for dz in range(-2, 3) if (dx, dy, dz) > (0, 0, 0)]
    for i, p in enumerate(pts):
        for o in offs:
            j = index.get((p[0] + o[0], p[1] + o[1], p[2] + o[2]))
            if j is not None:
                edges.append((float(np.sqrt(o[0] ** 2 + o[1] ** 2 + o[2] ** 2)), i, j))
    edges.sort()
    parent = list(range(len(pts)))

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]; x = parent[x]
        return x
    adj = [[] for _ in pts]
    for w, i, j in edges:
        ri, rj = find(i), find(j)
        if ri != rj:
            parent[ri] = rj; adj[i].append((j, w)); adj[j].append((i, w))
    # Repeatedly take the longest path of each tree (double sweep), drop it, and keep remaining long branches.
    alive = [True] * len(pts); paths = []

    def farthest(src):
        best = {src: 0.0}; prev = {src: None}; heap = [(0.0, src)]
        while heap:
            d, u = heapq.heappop(heap)
            if d > best[u]:
                continue
            for v, w in adj[u]:
                if alive[v] and d + w < best.get(v, 1e18):
                    best[v] = d + w; prev[v] = u; heapq.heappush(heap, (d + w, v))
        end = max(best, key=best.get)
        return end, best[end], prev
    for start in range(len(pts)):
        while alive[start]:
            a, _, _ = farthest(start)
            b, length, prev = farthest(a)
            path = []; u = b
            while u is not None:
                path.append(u); u = prev[u]
            for u in path:
                alive[u] = False
            if length * VOXEL * 1000 >= MIN_PATH_MM:
                paths.append(path)
    return pts, paths


def join_ends(paths, pts, dist, grid):
    """Centre lines (voxel index coordinates) with inscribed radii (voxels), and the joints (point, radius in voxels, the
    two path indices).

    Skeleton paths stop one voxel short of the path they branch from, and separate ridge pieces stop short of each other, so
    narrowed tips there left visible notches between tubes. An end within JOIN_MM of another path, with the straight segment
    inside the blob, is extended to that path's centre line at no more than its radius (and no more than the local inscribed
    radius on the way, so the bridge stays inside the CT surface through thin necks), so the tubes merge."""
    lines = [pts[p].astype(float) for p in paths]; radii = [dist[tuple(pts[p].T)].astype(float) for p in paths]
    owner = np.concatenate([np.full(len(p), i) for i, p in enumerate(paths)]); allp = np.concatenate(lines); allr = np.concatenate(radii)
    out = []; joins = []
    for i, (line, r) in enumerate(zip(lines, radii)):
        for k in (0, len(line) - 1):
            d = np.linalg.norm(allp - line[k], axis=1); d[owner == i] = np.inf; j = int(np.argmin(d)); seg = None
            if d[j] * VOXEL * 1000 <= JOIN_MM:
                n = max(1, int(np.ceil(d[j]))); f = np.arange(1, n + 1)[:, None] / n; s = line[k] + (allp[j] - line[k]) * f
                if grid[tuple(np.round(s).astype(int).T)].all():
                    local = np.maximum(dist[tuple(np.round(s).astype(int).T)], 1.5)
                    seg = s; sr = np.minimum(r[k] + (min(r[k], allr[j]) - r[k]) * f[:, 0], local)
            if seg is not None:
                joins.append((allp[j], min(r[k], allr[j]), i, int(owner[j])))
                line, r = (np.vstack([seg[::-1], line]), np.concatenate([sr[::-1], r])) if k == 0 else (np.vstack([line, seg]), np.concatenate([r, sr]))
        out.append((line, r))
    return out, joins


def surface(lines, lo, joins, floor=0.0):
    """Surface of the union of balls along the smoothed centre lines (surface nets on a GRID_MM grid).

    A swept ring tube folded on itself wherever a centre line bent tighter than its radius (dark slits), and needed caps at
    every end. The ball union has neither: ends are round and joined tubes merge. Where two different loops touch, a plain
    union fuses them into a lump; a groove of GROOVE_MM is cut along the line where the nearest two loops meet, so they read
    as separate loops at full size. The two tubes of a joint keep no groove between them there (that would reopen the seam)."""
    h = GRID_MM / 1000; centres, radii = [], []
    for line, rv in lines:
        p = lo + (line + 0.5) * VOXEL; r = np.maximum(rv, floor) * VOXEL * RADIUS_SCALE
        for k in range(max(SMOOTH_PASSES, RADIUS_SMOOTH_PASSES)):
            if k < SMOOTH_PASSES:
                p[1:-1] = (p[:-2] + 2 * p[1:-1] + p[2:]) / 4
            r[1:-1] = (r[:-2] + 2 * r[1:-1] + r[2:]) / 4
        s = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(p, axis=0), axis=1))]); q = np.arange(0, s[-1] + 1e-9, SAMPLE_MM / 1000)
        centres.append(np.stack([np.interp(q, s, p[:, i]) for i in range(3)], 1)); radii.append(np.interp(q, s, r))
    c = np.concatenate(centres); r = np.concatenate(radii); owner = np.concatenate([np.full(len(x), i) for i, x in enumerate(radii)])
    origin = (c - r[:, None]).min(0) - 3 * h; shape = np.ceil(((c + r[:, None]).max(0) + 3 * h - origin) / h).astype(int) + 1
    def splat(ci, reach):
        a = np.maximum(np.floor((ci - reach - origin) / h).astype(int), 0); b = np.minimum(np.ceil((ci + reach - origin) / h).astype(int) + 1, shape)
        g = np.stack(np.meshgrid(*[origin[i] + np.arange(a[i], b[i]) * h for i in range(3)], indexing='ij'), -1)
        return tuple(slice(a[i], b[i]) for i in range(3)), np.linalg.norm(g - ci, axis=-1)
    # Best, second and third loop: field = r - distance to the nearest ball centre (> 0 inside), per loop. The third is kept
    # because where three loops meet, the grooves of the three pairs overlap into a pit.
    field = np.full(shape, -1.0, np.float32); second = np.full(shape, -1.0, np.float32); third = np.full(shape, -1.0, np.float32)
    best = np.full(shape, -1, np.int32); runner = np.full(shape, -1, np.int32); after = np.full(shape, -1, np.int32)
    for ci, ri, oi in zip(c, r, owner):
        box, d = splat(ci, ri + GROOVE_WIDTH_MM / 1000 + 2 * h); v = (ri - d).astype(np.float32)
        f = np.stack([field[box], second[box], third[box], v]); ids = np.stack([best[box], runner[box], after[box], np.full(v.shape, oi, np.int32)])
        # This loop keeps one slot: its larger value goes in the new slot, its old slot empties. Then keep the top three.
        own = ids[:3] == oi; f[3] = np.maximum(v, np.where(own, f[:3], -1).max(0)); f[:3][own] = -1; ids[:3][own] = -1
        order = np.argsort(-f, axis=0, kind='stable')[:3]
        field[box], second[box], third[box] = np.take_along_axis(f, order, 0)
        best[box], runner[box], after[box] = np.take_along_axis(ids, order, 0)
    allow = np.ones(shape, np.float32)  # no groove between the two tubes of a joint, near the joint
    for pj, rj, a, b in joins:
        rj = rj * VOXEL; box, d = splat(lo + (pj + 0.5) * VOXEL, 3.5 * rj)
        pair = ((best[box] == a) & (runner[box] == b)) | ((best[box] == b) & (runner[box] == a))
        allow[box] = np.where(pair, np.minimum(allow[box], np.clip((d - 2.5 * rj) / rj, 0, 1)), allow[box])
    gap = np.clip(1 - (field - second) / (GROOVE_WIDTH_MM / 1000), 0, 1) * (second > -1)
    # Fade the groove out where a third loop is about as near as the second (where three loops meet).
    gap = gap * np.where(third > -1, np.clip((second - third) / (GROOVE_WIDTH_MM / 1000), 0, 1), 1)
    cut = allow * gap  # the grid has a 3-cell empty margin, so np.roll's wrap-around only meets zeros
    for _ in range(GROOVE_BLUR_PASSES):
        cut = 0.5 * cut + sum(np.roll(cut, s, a) for a in range(3) for s in (-1, 1)) / 12
    # Where two tubes are a joint (no groove), the plain union of their fields meets in a crease that reads as a pit (stage 15,
    # HILUM-CAPTURE-95 close-c); a polynomial smooth maximum (max + k*h*(1-h), k = JOINT_BLEND_MM) fills it by up to k/4.
    k = JOINT_BLEND_MM / 1000; hh = np.clip(0.5 + 0.5 * (field - second) / k, 0, 1)
    field = field + (1 - allow) * (second > -1) * k * hh * (1 - hh)
    field = field - (GROOVE_MM / 1000) * cut
    inside = field > 0; cells = tuple(n - 1 for n in shape)
    # Each sign-changing grid edge gives an interpolated crossing; a cell's vertex is the mean of its edges' crossings.
    total = np.zeros(cells + (3,)); count = np.zeros(cells); crossing = []
    for axis in range(3):
        lo_s = [slice(None)] * 3; hi_s = [slice(None)] * 3; lo_s[axis] = slice(0, -1); hi_s[axis] = slice(1, None)
        f0, f1 = field[tuple(lo_s)], field[tuple(hi_s)]; cross = inside[tuple(lo_s)] != inside[tuple(hi_s)]
        t = np.where(cross, f0 / np.where(cross, f0 - f1, 1), 0)
        pos = np.stack(np.meshgrid(*[np.arange(n) for n in f0.shape], indexing='ij'), -1).astype(float); pos[..., axis] += t
        crossing.append((cross, inside[tuple(lo_s)]))
        others = [i for i in range(3) if i != axis]
        for d0 in (0, 1):
            for d1 in (0, 1):
                sl = [slice(None)] * 3; sl[others[0]] = slice(d0, d0 + cells[others[0]]); sl[others[1]] = slice(d1, d1 + cells[others[1]])
                sl = tuple(sl); total += np.where(cross[sl][..., None], pos[sl], 0); count += cross[sl]
    index = np.full(cells, -1, np.int64); has = count > 0; index[has] = np.arange(has.sum())
    verts = origin + (total[has] / count[has][:, None]) * h
    tris = []
    for axis, (cross, first_inside) in enumerate(crossing):
        others = [i for i in range(3) if i != axis]; e = np.argwhere(cross); e = e[(e[:, others[0]] > 0) & (e[:, others[1]] > 0)]
        e = e[(e[:, axis] < cells[axis])]
        quad = []
        for d0, d1 in ((1, 1), (0, 1), (0, 0), (1, 0)):  # the four cells around the edge, in order around it
            q = e.copy(); q[:, others[0]] -= d0; q[:, others[1]] -= d1; quad.append(index[tuple(q.T)])
        quad = np.stack(quad, 1); out = np.zeros((len(e), 3)); out[:, axis] = np.where(first_inside[tuple(e.T)], 1, -1)
        # cross(v1-v0, v2-v0) must point out (renders front-facing). Orient the quad once, then split it along the diagonal
        # that keeps both halves facing out, so skewed quads do not fold (dark specks).
        v = verts[quad]; flip = (np.cross(v[:, 2] - v[:, 0], v[:, 3] - v[:, 1]) * out).sum(1) < 0
        quad[flip] = quad[flip][:, ::-1]; v = verts[quad]
        def facing(a, b, c):
            return (np.cross(v[:, b] - v[:, a], v[:, c] - v[:, a]) * out).sum(1)
        other = np.minimum(facing(0, 1, 2), facing(0, 2, 3)) < np.minimum(facing(1, 2, 3), facing(1, 3, 0))
        tris.append(np.where(other[:, None], quad[:, [1, 2, 3]], quad[:, [0, 1, 2]]))
        tris.append(np.where(other[:, None], quad[:, [1, 3, 0]], quad[:, [0, 2, 3]]))
    tris = np.concatenate(tris)
    # Taubin smoothing (shrink-free): evens out grid steps and unfolds the few faces left where a cell joins two sheets.
    edges = np.concatenate([tris[:, [0, 1]], tris[:, [1, 2]], tris[:, [2, 0]]]); edges = np.concatenate([edges, edges[:, ::-1]])
    degree = np.bincount(edges[:, 0], minlength=len(verts))[:, None]
    for _ in range(TAUBIN_PASSES):
        for weight in (0.5, -0.53):
            mean = np.zeros_like(verts); np.add.at(mean, edges[:, 0], verts[edges[:, 1]]); verts = verts + weight * (mean / degree - verts)
    # Drop small separate pieces: a broken-off short skeleton loop made a floating oval (stage 15, C2, 752 of 51,757 vertices).
    parent = np.arange(len(verts))
    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]; x = parent[x]
        return x
    for a, b in edges[: len(edges) // 2]:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra
    root = np.array([find(i) for i in range(len(verts))]); _, label, size = np.unique(root, return_inverse=True, return_counts=True)
    keep = size[label] >= MIN_COMPONENT_FRACTION * len(verts); dropped = sorted(size[size < MIN_COMPONENT_FRACTION * len(verts)].tolist())
    remap = np.cumsum(keep) - 1; tris = tris[keep[tris].all(1)]; tris = remap[tris]; verts = verts[keep]
    return verts.astype(np.float32), tris.reshape(-1).astype(np.int32), len(c), dropped


def main(src, out, receipt, note=None):
    raw, v, t = load(src)
    grid, lo = voxelize(v, t)
    dist = distance(grid)
    mask = ridge(dist)
    pts, paths = skeleton_paths(mask, dist)
    lines, joins = join_ends(paths, pts, dist, grid) if JOIN_MM > 0 else ([(pts[p].astype(float), dist[tuple(pts[p].T)].astype(float)) for p in paths], [])
    floor = float(np.quantile(np.concatenate([r for _, r in lines]), RADIUS_FLOOR_QUANTILE)) if lines else 0.0
    verts, tris, balls, dropped = surface(lines, lo, joins, floor)
    with open(out, 'wb') as f:
        f.write(struct.pack('<ii', len(verts), len(tris))); f.write(verts.astype('<f4').tobytes()); f.write(tris.astype('<i4').tobytes())
    lengths = [len(pth) for pth in paths]
    info = {"source": src.split('/')[-1], "sourceSha256": hashlib.sha256(raw).hexdigest(),
            "outputSha256": hashlib.sha256(open(out, 'rb').read()).hexdigest(), "voxelM": VOXEL,
            "insideVoxels": int(grid.sum()), "ridgeVoxels": int(mask.sum()), "paths": len(paths),
            "pathVoxelsMax": max(lengths) if lengths else 0, "pathVoxelsSum": int(sum(lengths)),
            "radiusMmRange": [float(dist[mask].min() * VOXEL * 1000), float(dist[mask].max() * VOXEL * 1000)] if mask.any() else [0, 0],
            "joinedEnds": len(joins), "radiusFloorMm": floor * VOXEL * 1000, "balls": int(balls), "droppedComponentVertices": dropped, "vertices": int(len(verts)), "triangles": int(len(tris) // 3),
            "settings": {"minRadiusVox": MIN_RADIUS_VOX, "ridgeDirections": RIDGE_DIRECTIONS, "minPathMm": MIN_PATH_MM, "gridMm": GRID_MM, "sampleMm": SAMPLE_MM, "taubinPasses": TAUBIN_PASSES, "grooveMm": GROOVE_MM, "grooveWidthMm": GROOVE_WIDTH_MM, "grooveBlurPasses": GROOVE_BLUR_PASSES,
                         "smoothPasses": SMOOTH_PASSES, "radiusSmoothPasses": RADIUS_SMOOTH_PASSES, "radiusScale": RADIUS_SCALE, "joinMm": JOIN_MM, "jointBlendMm": JOINT_BLEND_MM, "minComponentFraction": MIN_COMPONENT_FRACTION, "radiusFloorQuantile": RADIUS_FLOOR_QUANTILE},
            "note": "Display-only teaching geometry derived from the CT bowel segmentation; not an anatomical reconstruction of the true bowel path."}
    if note:
        info["sourceNote"] = note
    json.dump(info, open(receipt, 'w'), indent=2)
    print(json.dumps(info, indent=2))


if __name__ == '__main__':
    main(*sys.argv[1:5])
