"""Body size fit for the exported patient (2026-12-22, user report "the Pharaoh looks too big").

Reads the optional "body_fit" block of the shape JSON; without it nothing changes (golden). Three steps:
  slim_chest   rest shape: narrower, shallower rib cage and shoulders behind the neck, waist untouched
  anchor_chest skin weights: midline chest skin follows the torso instead of the tied-forward forelimbs (it webbed between them)
  pull_joints  posed skin: linear blend skinning swelled the shoulder and groin blends, so that skin moves inward along its normal
and "scale", a uniform scale that real.py applies to every posed position. Values and their sources are in the shape JSON."""
import numpy as np

FORE, HIND = ('scapula', 'upper_arm', 'lower_arm', 'hand', 'finger'), ('upper_leg', 'lower_leg', 'foot', 'toe')
MASK_PASSES = 60    # smoothing passes for the masks on the subdivided skin (about 4 mm edges); display smoothness only
NORMAL_PASSES = 30

def _ss(t): t = np.clip(t, 0, 1); return t * t * (3 - 2 * t)
def _blend(w): return 4 * w * (1 - w)  # 1 where two bones share the skin equally, 0 where it is rigid

def volume_l(P, F):
    a, b, c = P[F[:, 0]], P[F[:, 1]], P[F[:, 2]]; return abs(np.einsum('ij,ij->i', a, np.cross(b, c)).sum() / 6) * 1000

class Fit:
    def __init__(self, V, F, bones, C):
        self.F, self.C, self.bones, self.n = F, C, bones, len(V)
        e = np.concatenate([F[:, [0, 1]], F[:, [1, 2]], F[:, [2, 0]]]); self.e = np.concatenate([e, e[:, ::-1]])
        self.deg = np.maximum(np.bincount(self.e[:, 0], minlength=self.n), 1).astype(float)
    def _smooth(self, x, n):
        x = np.asarray(x, float)
        for _ in range(n): x = 0.5 * x + 0.5 * np.bincount(self.e[:, 0], x[self.e[:, 1]], self.n) / self.deg
        return x
    def _share(self, *prefix):
        w = np.zeros(self.n); total = np.zeros(self.n)
        for b in self.bones:
            total[b['vid']] += b['w']
            if b['name'].startswith(prefix): w[b['vid']] += b['w']
        return w / np.maximum(total, 1e-12)
    def slim_chest(self, V):
        C = self.C['chest']; V = V.copy()
        m = np.clip(self._share('torso', 'L_', 'pelvis') + self._share('scapula') + C['upper_arm_share'] * self._share('upper_arm'), 0, 1)
        m = self._smooth(m, MASK_PASSES); ramp = lambda k: _ss((V[:, 0] - C[k][0]) / (C[k][1] - C[k][0])); z = C['mid_z_m']
        mw, md = m * ramp('width_x_m'), m * ramp('depth_x_m')
        V[:, 1] *= 1 - mw * (1 - C['width'])
        V[:, 2] = np.where(V[:, 2] < z, z - (z - V[:, 2]) * (1 - md * (1 - C['depth'])), V[:, 2]); return V
    def anchor_chest(self, V):
        C = self.C['anchor']; y = np.abs(V[:, 1])
        r = self._smooth((1 - _ss((y - C['y_full_m']) / (C['y_none_m'] - C['y_full_m']))) * _ss((V[:, 2] - C['z_from_m']) / C['z_blend_m']), C['passes'])
        torso = next(b for b in self.bones if b['name'] == 'torso'); moved = np.zeros(self.n)
        for b in self.bones:
            if b['name'].startswith(('scapula', 'upper_arm')): d = b['w'] * r[b['vid']]; moved[b['vid']] += d; b['w'] = b['w'] - d
        w = moved; w[torso['vid']] += torso['w']; torso['vid'] = np.where(w > 0)[0]; torso['w'] = w[torso['vid']]
    def pull_joints(self, S, rest_l):
        """Inward offset (n,3) in metres for posed positions S of a body that holds rest_l litres standing."""
        F = self.F; fn = np.cross(S[F[:, 1]] - S[F[:, 0]], S[F[:, 2]] - S[F[:, 0]])
        N = np.stack([sum(np.bincount(F[:, k], fn[:, a], self.n) for k in range(3)) for a in range(3)], 1)
        N /= np.maximum(np.linalg.norm(N, axis=1), 1e-12)[:, None]
        N = np.stack([self._smooth(N[:, a], NORMAL_PASSES) for a in range(3)], 1); N /= np.maximum(np.linalg.norm(N, axis=1), 1e-9)[:, None]
        d = self.C['pull']['fore_m'] * self._smooth(_blend(self._share(*FORE)), MASK_PASSES) + self.C['pull']['hind_m'] * self._smooth(_blend(self._share(*HIND)), MASK_PASSES)
        d = -N * d[:, None]
        # A pose that did not swell needs no pull: use only the share that brings the posed volume down to swell_ratio x the rest volume.
        v0, v1, goal = volume_l(S, F), volume_l(S + d, F), self.C['pull']['swell_ratio'] * rest_l
        self.share = float(np.clip((v0 - goal) / max(v0 - v1, 1e-9), 0, 1)); return d * self.share
