"""Cotton tie that holds the breathing tube to the muzzle (fault N554). usage: blender -b --factory-startup -P tools/ct_splenectomy/tube_tie.py
A strip of gauze goes round the tube at the lips, runs back along both sides of the muzzle, once round it behind the canines, and ends in a bow on the upper side.
The way of tying: cliniciansbrief.com/article/endotracheal-intubation-preparation-can-be-lifesaving (gauze round the tube first, then a bow round the muzzle) and
nature.com/articles/laban0207-23. Widths and lengths are display choices. The strip lies on the measured outline of each patient's muzzle, hair included; run it again when
skin.bytes of a patient changes. Written to Assets/Resources/TubeTie<Patient>.bytes: vertex count, index count, vertices (patient metres), triangles."""
import json, os, struct
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__)); RES = os.path.join(HERE, "../../Applications/CTSplenectomy/Assets/Resources"); mm = 1e-3
PATIENTS = {"golden": ("Golden", 30, 24 * mm), "pharaoh": ("Pharaoh", 29, 30 * mm)}  # folder, slope of the muzzle (deg), band behind the mouth
unit = lambda v: v / np.linalg.norm(v, axis=-1, keepdims=True)
profile = {}
def walk(o):
    if isinstance(o, dict):
        if "id" in o and "value" in o: profile[o["id"]] = o["value"]
        for v in o.values(): walk(v)
    elif isinstance(o, list):
        for v in o: walk(v)
walk(json.load(open(os.path.join(RES, "SurgeryProfile.json"), encoding="utf-8")))

for who, (folder, slope, BAND) in PATIENTS.items():
    b = open(os.path.join(RES, "PatientVisuals" + folder, "skin.bytes"), "rb").read(); n, _ = struct.unpack("<2i", b[:8]); X = np.frombuffer(b, "<f4", n * 8, 8).reshape(n, 8)[:, :3].astype(float)
    f = open(os.path.join(RES, "PatientVisuals" + folder, "fibres.bytes"), "rb").read(); m, k = struct.unpack("<2i", f[:8]); Q = np.frombuffer(f, "<f4", m * k * 3, 8).reshape(-1, 3).astype(float)
    off = np.array([profile["patient.%s_fit.offset.%s" % (who, c)] for c in "xyz"]); mouth = np.array([0, profile["anaesthesia.mouth_%s.y" % who], profile["anaesthesia.mouth_%s.z" % who]]) - off
    rise = np.radians(profile["anaesthesia.tube_rise_" + who]); tube = np.array([0, np.sin(rise), np.cos(rise)]); t = np.radians(slope)
    back = np.array([0, -np.sin(t), -np.cos(t)]); up = np.array([0, np.cos(t), -np.sin(t)]); right = np.array([1., 0, 0]); frame = np.stack([right, up, back], 1)
    P = (X - mouth) @ frame; H = (Q - mouth) @ frame; keep = lambda p: p[(np.abs(p[:, 0]) < .052) & (p[:, 1] > -.062) & (p[:, 1] < .06) & (p[:, 2] > -.03) & (p[:, 2] < .07)]; P, H = keep(P), keep(H)
    # Outline of the muzzle at stations behind the mouth, as distance about its middle: a strip under tension spans the hollows.
    N = 72; ang = np.arange(N) * 2 * np.pi / N; ray = np.stack([np.sin(ang), np.cos(ang)], 1); stations = np.arange(3, 49, 3) * mm; mid, R = [], []
    dense = np.linspace(0, 2 * np.pi, 720, endpoint=False); D = np.stack([np.sin(dense), np.cos(dense)], 1); co = ray @ D.T
    for u in stations:
        s = P[np.abs(P[:, 2] - u) < 2 * mm][:, :2]; c = np.array([0, (s[:, 1].min() + s[:, 1].max()) / 2]); sup = ((s - c) @ D.T).max(0); mid.append(c); R.append(np.where(co > .05, sup / np.maximum(co, .05), 9).min(1))
    mid, R = np.array(mid), np.array(R); R = (np.roll(R, 1, 1) + 2 * R + np.roll(R, -1, 1)) / 4
    def at(u):
        x = np.clip((u - stations[0]) / (3 * mm), 0, len(stations) - 1.001); i = int(x); w = x - i; return mid[i] * (1 - w) + mid[i + 1] * w, R[i] * (1 - w) + R[i + 1] * w
    def on(u, a, h):  # point at height h over the outline
        c, r = at(u); x = (a / (2 * np.pi) * N) % N; i = int(x); w = x - i; q = r[i % N] * (1 - w) + r[(i + 1) % N] * w + h; return np.array([c[0] + q * np.sin(a), c[1] + q * np.cos(a), u])
    # Hair lies this far over the skin at the band; the strip presses the upper half down.
    near = H[np.abs(H[:, 2] - BAND) < 3 * mm]; c, r = at(BAND); d = near[:, :2] - c; a = np.arctan2(d[:, 0], d[:, 1]) % (2 * np.pi); over = np.hypot(*d.T) - np.interp(a, np.append(ang, 2 * np.pi), np.append(r, r[0])); LIFT = float(np.clip(np.percentile(over[over > -2 * mm], 85), 1 * mm, 3.5 * mm))
    V, T = [], []
    def ribbon(points, width, half, thick=.7 * mm, closed=False):
        """Flat strip: a lens-shaped section swept along the points; width: direction across the strip at each point."""
        p = np.array(points); tan = np.roll(p, -1, 0) - np.roll(p, 1, 0) if closed else np.gradient(p, axis=0); tan = unit(tan); w = np.array(width, float) if np.ndim(width) == 2 else np.tile(width, (len(p), 1)); w = unit(w - (w * tan).sum(1)[:, None] * tan); o = np.cross(tan, w)
        sec = [(-1, 0), (-.93, .8), (-.5, 1), (0, .82), (.5, 1), (.93, .8), (1, 0), (.93, -.8), (0, -1), (-.93, -.8)]; s = len(sec); base = sum(map(len, V)); wob = 1 + .07 * np.sin(np.arange(len(p)) * 1.7) * np.sin(np.arange(len(p)) * .37 + 1)
        V.append(np.concatenate([p[i] + np.array([w[i] * half * wob[i] * x + o[i] * thick * y for x, y in sec]) for i in range(len(p))]))
        for i in range(len(p) if closed else len(p) - 1):
            j = (i + 1) % len(p)
            for q in range(s): e = (q + 1) % s; T.extend([(base + i * s + q, base + j * s + q, base + i * s + e), (base + i * s + e, base + j * s + q, base + j * s + e)])
        if not closed:
            for i, flip in ((0, 0), (len(p) - 1, 1)): T.extend([(base + i * s, base + i * s + (q + 1 if flip else q), base + i * s + (q if flip else q + 1)) for q in range(1, s - 1)])
    axis = np.array([0, 0, 1.])
    ribbon([on(BAND + .5 * mm * np.sin(3 * a), a, LIFT) for a in np.linspace(0, 2 * np.pi, 96, endpoint=False)], axis, 4.2 * mm, closed=True)
    # Round the tube, where it leaves the hair of the lips.
    d = tube @ frame; ring = np.stack([right @ frame, np.cross(d, right @ frame)]); skin = P[np.linalg.norm(P - (P @ d)[:, None] * d, axis=1) < 7.5 * mm] @ d; hair = H[np.linalg.norm(H - (H @ d)[:, None] * d, axis=1) < 8 * mm] @ d
    lip = float(max(skin.max(), np.percentile(hair[hair > skin.max() - 10 * mm], 90) if (hair > skin.max() - 10 * mm).any() else -1)); g = lip - 8 * mm  # the lips lie further back above the tube than the nose does below it
    for turn, radius in ((0, 7.5 * mm), (3.8 * mm, 7.7 * mm), (7.6 * mm, 7.4 * mm)): ribbon([d * (g + turn + .8 * mm * np.sin(a)) + radius * (np.cos(a) * ring[0] + np.sin(a) * ring[1]) for a in np.linspace(0, 2 * np.pi, 40, endpoint=False)], d, 2.4 * mm, closed=True)
    for side in (-1, 1):
        a1 = side * np.radians(62); start = d * (g + 5.5 * mm) + ring[0] * side * 7.6 * mm; end = on(BAND - 1 * mm, a1, LIFT - .5 * mm); path = []  # the end is caught under the band: laid on it, one corner came through as a small triangle (N630)
        for q in np.linspace(0, 1, 30):
            p = start * (1 - q) + end * q; c, r = at(max(p[2], stations[0])); v = p[:2] - c; aa = np.arctan2(v[0], v[1]); need = np.hypot(*(on(max(p[2], stations[0]), aa, LIFT * min(1, 3 * q + .3)) - np.array([*c, 0]))[:2]); have = np.hypot(*v)
            if p[2] > 0 and have < need: p = np.array([*(c + v / have * need), p[2]])
            path.append(p)
        path = np.array(path)
        for _ in range(3): path[1:-1] = (path[:-2] + 2 * path[1:-1] + path[2:]) / 4
        c = np.array([0, at(BAND)[0][1], 0]); out = path - c; out[:, 2] = 0; ribbon(path, np.cross(np.gradient(path, axis=0), out), 3.0 * mm)
    # Bow on the upper side: two loops, two tails, a knot over them.
    def lay(x, y, h): c, r = at(BAND + y); q = on(BAND + y, 0, 0)[1] - c[1]; return on(BAND + y, x / q, LIFT + h)
    for side in (-1, 1):
        # At the tip the strip turns over without going sideways: across its own width it twisted there into a grey ear (N691).
        for reach, lean, high in ((25 * mm, .42, 8 * mm),):
            pts = []
            for q in np.linspace(0, 1, 40): x = reach * np.sin(np.pi * q) ** .75; h = 1.4 * mm + (high * np.sin(np.pi * q * .5) ** 2) * np.sin(np.pi * q) ** .5 + 1.2 * mm * q; pts.append(lay(side * x, x * lean + 1.5 * mm * np.sin(2 * np.pi * q) * np.cos(np.pi * q) ** 2, h))
            ribbon(pts, np.array([-side * lean, 0, 1.]), 3.6 * mm)
        length = (34 if side < 0 else 41) * mm; pts = [lay(side * length * q, -length * q * (.30 if side < 0 else .18) + 2 * mm * np.sin(5 * q), 1.2 * mm + 1.6 * mm * np.sin(np.pi * q)) for q in np.linspace(.02, 1, 26)]; ribbon(pts, np.array([side * .25, 0, 1.]), 3.4 * mm)
    knot = lay(0, 0, 2.4 * mm); base = sum(map(len, V)); rows, cols = 12, 20; ball = []
    for i in range(rows + 1):
        for j in range(cols): p, q = np.pi * i / rows, 2 * np.pi * j / cols; w = 1 + .07 * np.sin(3 * q + 2 * p) * np.sin(p); ball.append(knot + w * np.array([5.0 * mm * np.sin(p) * np.cos(q), 3.4 * mm * np.cos(p), 4.6 * mm * np.sin(p) * np.sin(q)]))
    V.append(np.array(ball)); T.extend(t for i in range(rows) for j in range(cols) for a, c, d in [((i * cols + j), (i + 1) * cols + j, (j + 1) % cols)] for t in ((base + a, base + c, base + i * cols + d), (base + i * cols + d, base + c, base + (i + 1) * cols + d)))
    v = np.concatenate(V) @ frame.T + mouth; tri = np.array(T, int); C = tri.reshape(-1, 3); assert np.isfinite(v).all() and len(v) < 65000
    edges = [tuple(e) for e in np.concatenate([C[:, [0, 1]], C[:, [1, 2]], C[:, [2, 0]]])]; assert len(set(edges)) == len(edges), "a face is turned over"
    # Each closed strip faces outward: the volume of a part must be positive.
    first = 0; parts = []
    for part in V:
        s = (C[:, 0] >= first) & (C[:, 0] < first + len(part)); w = v[C[s]]; vol = np.einsum("ij,ij->i", w[:, 0], np.cross(w[:, 1], w[:, 2])).sum()
        if vol < 0: C[s] = C[s][:, ::-1]
        first += len(part); parts.append(round(abs(vol) / 6 * 1e9))
    open(os.path.join(RES, "TubeTie%s.bytes" % folder), "wb").write(struct.pack("<2i", len(v), C.size) + v.astype("<f4").tobytes() + C.astype("<i4").tobytes())
    print("TIE", who, "vertices", len(v), "triangles", len(C), "lift mm %.1f" % (LIFT * 1e3), "lip mm %.1f" % (lip * 1e3), "round the muzzle mm %d" % (np.linalg.norm(np.diff(V[0][3::10], axis=0), axis=1).sum() * 1e3), "volumes mm3", parts)
