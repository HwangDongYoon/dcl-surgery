"""Give stray white strands of a finished export the colour of a coat strand beside them (issue #125 follow-up, 2026-12-26).
real.py jitters the edge of white markings per strand. Until this date the jitter also acted where there is no marking: with the edge at 0.15,
width 0.5 and noise 0.25 a strand far from any white turned white with probability 1.40 %. Measured on the Pharaoh: 1.35-1.45 % everywhere, four times
as bright as the coat, seen as bright strands beside the eye. The chest star and the tail tip stay: there the neighbours are white too.
Changes colours only. Run once per export; exports made with real.py from 2026-12-26 on do not need it.

blender -b --python tools/pharaoh_patient/stray_white.py -- <export folder>"""
import glob, hashlib, json, os, struct, sys
import numpy as np
from mathutils.kdtree import KDTree

NEIGHBOURS = 40    # strands looked at around a white one
MARKING = 0.15     # share of white among them from which it belongs to a marking (stray level 0.014)
WHITE = 0.5        # linear luminance; coat strands reach 0.35, white ones 0.74


def load(path):
    b = open(path, 'rb').read(); n, k = struct.unpack('<2i', b[:8]); o = 8 + n * k * 12
    return b, o, np.frombuffer(b, '<f4', n * k * 3, 8).reshape(n, k, 3)[:, 0], np.frombuffer(b, '<f4', n * 3, o).reshape(n, 3)


def fix(root, rgb):
    """Returns new colours and the indices of the strands that changed."""
    white = rgb @ [0.2126, 0.7152, 0.0722] > WHITE; tree = KDTree(len(root))
    for i, p in enumerate(root): tree.insert(p, i)
    tree.balance(); out = rgb.copy(); rng = np.random.default_rng(1226); done = []
    for i in np.where(white)[0]:
        near = np.array([j for _, j, _ in tree.find_n(root[i], NEIGHBOURS + 1) if j != i])
        if white[near].mean() < MARKING: out[i] = rgb[rng.choice(near[~white[near]][:8])]; done.append(i)
    return out, np.array(done, int)


def main(out):
    files = [os.path.join(out, 'fibres.bytes')] + sorted(glob.glob(os.path.join(out, 'Poses', '*', 'fibres.bytes')))
    n = 0
    for f in files:  # each pose was given its own strand colours
        b, o, root, rgb = load(f); new, done = fix(root, rgb); left = int((new @ [0.2126, 0.7152, 0.0722] > WHITE).sum()); n += len(done)
        print('STRAY WHITE', os.path.relpath(f, out), 'strands', len(rgb), 'recoloured', len(done), 'white left in markings', left)
        open(f, 'wb').write(b[:o] + new.astype('<f4').tobytes() + b[o + new.size * 4:])
    ep = os.path.join(out, 'export.json'); info = json.load(open(ep)); info['stray_white'] = {'recoloured_in_all_poses': n, 'note': 'tools/pharaoh_patient/stray_white.py'}
    if 'fibres.bytes' in info.get('hashes', {}): info['hashes']['fibres.bytes'] = hashlib.sha256(open(files[0], 'rb').read()).hexdigest()
    json.dump(info, open(ep, 'w'), indent=1)


def check():
    rng = np.random.default_rng(0); root = rng.random((4000, 3)) * [1, 1, 0]; tan = np.tile([.3, .15, .08], (4000, 1)); star = np.linalg.norm(root - [.5, .5, 0], axis=1) < .1
    stray = (rng.random(4000) < .014) & ~star; rgb = np.where((star | stray)[:, None], [.92, .71, .55], tan); new, done = fix(root, rgb)
    core = np.linalg.norm(root - [.5, .5, 0], axis=1) < .08; assert np.array_equal(new[core], rgb[core]); far = np.linalg.norm(root - [.5, .5, 0], axis=1) > .15
    assert (new[far] == [.3, .15, .08]).all() and len(fix(root, new)[1]) == 0; print('STRAY WHITE self-check PASS')


if __name__ == '__main__': check(); main(sys.argv[sys.argv.index('--') + 1])
