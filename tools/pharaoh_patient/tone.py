"""Scale the coat colour of a finished export in place: strand colours in every pose and the skin under the coat.
Geometry, strand widths and the clipped-field texture stay as they are. Run once per export; export.json keeps the gain.

blender -b --python tools/pharaoh_patient/tone.py -- <export folder> <coat json with realtime_tone_gain_linear>
blender -b --python tools/pharaoh_patient/tone.py -- <export folder> ear     (inner ear only: take the coat grade's extra green and blue back)
"""
import bpy, glob, hashlib, json, os, struct, sys
import numpy as np

# Skin texels that belong to the coat: brighter than pads, nose and claws (sRGB luma about 0.46 and less) and not the pink inner ear (blue over
# green about 1.0; tan coat 0.73, pale coat 0.87). Declared assumption, read from the golden albedo of 2026-12-23.
LUMA = (0.50, 0.62)
PINK = (0.92, 0.98)
# The inner ear is also redder than pads (red over green 1.43 against 1.04) and brighter than nose and claws (luma 0.56 against 0.13).
RED = (1.15, 1.30)
EAR_LUMA = (0.30, 0.40)


def step(edge, x):
    t = np.clip((x - edge[0]) / (edge[1] - edge[0]), 0, 1)
    return t * t * (3 - 2 * t)


def tone_skin(c, gain):
    """c: sRGB 0-1, n x 3. Returns the toned colour; pads, nose, claws and inner ear come back unchanged."""
    w = step(LUMA, c @ [0.2126, 0.7152, 0.0722]) * (1 - step(PINK, c[:, 2] / np.maximum(c[:, 1], 1e-6)))
    return c * (1 - w[:, None]) + c * np.asarray(gain) ** (1 / 2.2) * w[:, None]


def ungrade_ear(c, gain):
    """The real-time skin gain lifts green and blue to match the tan coat; on the pink inner ear that gives mauve. Inner ear texels get the
    red gain on all three channels instead. gain: realtime_grade.skin_gain_srgb of the export (sRGB values)."""
    w = step(EAR_LUMA, c @ [0.2126, 0.7152, 0.0722]) * step(PINK, c[:, 2] / np.maximum(c[:, 1], 1e-6)) * step(RED, c[:, 0] / np.maximum(c[:, 1], 1e-6))
    return c * (1 - w[:, None]) + c * (gain[0] / np.asarray(gain)) * w[:, None]


def ear(out):
    ep = os.path.join(out, 'export.json')
    info = json.load(open(ep))
    assert 'inner_ear' not in info['realtime_grade'], 'the inner ear of this export is already done'
    sp = os.path.join(out, 'skin_albedo.png')
    im = bpy.data.images.load(sp)
    px = np.array(im.pixels[:]).reshape(-1, 4)
    new = np.round(ungrade_ear(px[:, :3], info['realtime_grade']['skin_gain_srgb']) * 255) / 255
    print('EAR skin texels changed', int((np.abs(new - px[:, :3]).max(1) > 1 / 512).sum()), 'of', len(px))
    px[:, :3] = new
    im.pixels[:] = px.ravel()
    im.save()
    info['realtime_grade']['inner_ear'] = 'red gain on all channels (tone.py ungrade_ear)'
    info['hashes']['skin_albedo.png'] = hashlib.sha256(open(sp, 'rb').read()).hexdigest()
    json.dump(info, open(ep, 'w'), indent=1)


def main(out, coat):
    if coat == 'ear':
        return ear(out)
    gain = json.load(open(coat))['realtime_tone_gain_linear']
    ep = os.path.join(out, 'export.json')
    info = json.load(open(ep))
    assert 'tone_gain_linear' not in info['realtime_grade'], 'this export is already toned'
    for fp in [os.path.join(out, 'fibres.bytes')] + sorted(glob.glob(os.path.join(out, 'Poses', '*', 'fibres.bytes'))):
        b = bytearray(open(fp, 'rb').read())
        s, n = struct.unpack('<2i', b[:8])
        o = 8 + s * n * 12
        rgb = np.frombuffer(bytes(b[o:o + s * 12]), '<f4').reshape(s, 3)
        b[o:o + s * 12] = (rgb * gain).astype('<f4').tobytes()
        open(fp, 'wb').write(b)
        print('TONE', fp, rgb.mean(0), '->', (rgb * gain).mean(0))
    sp = os.path.join(out, 'skin_albedo.png')
    im = bpy.data.images.load(sp)
    px = np.array(im.pixels[:]).reshape(-1, 4)
    new = np.round(tone_skin(px[:, :3], gain) * 255) / 255
    print('TONE skin texels changed', int((np.abs(new - px[:, :3]).max(1) > 1 / 512).sum()), 'of', len(px))
    px[:, :3] = new
    im.pixels[:] = px.ravel()
    im.save()
    info['realtime_grade']['tone_gain_linear'] = gain
    info['coat_json'] = os.path.basename(coat)
    for fn in ('fibres.bytes', 'skin_albedo.png'):
        info['hashes'][fn] = hashlib.sha256(open(os.path.join(out, fn), 'rb').read()).hexdigest()
    json.dump(info, open(ep, 'w'), indent=1)


def check():
    g = [0.58, 0.46, 0.32]
    c = np.array([[200, 173, 127], [122, 117, 105], [185, 128, 132], [38, 30, 28]]) / 255  # tan coat, pad, inner ear, nose
    t = tone_skin(c, g)
    assert np.allclose(t[0], c[0] * np.array(g) ** (1 / 2.2)) and np.allclose(t[1:], c[1:])
    e = ungrade_ear(c, [1.1, 1.25, 1.65])
    assert np.allclose(np.delete(e, 2, 0), np.delete(c, 2, 0)) and np.allclose(e[2] * 255, [185, 112.6, 88], atol=0.1)


check()
if '--' in sys.argv:
    main(*sys.argv[sys.argv.index('--') + 1:])
