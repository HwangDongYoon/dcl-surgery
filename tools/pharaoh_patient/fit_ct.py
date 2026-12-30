# Fit the CT organ frame into the exported Pharaoh skin (issue #178). Run: blender -b --python fit_ct.py -- <export dir> <CT dir> <out json>
# Model (same as SurgeryProfile.FitPoint): fitted = pivot + (p - pivot) * s. The table is not part of the CT fit (environment meshes stay put).
# The Pharaoh root sits at offset o (patient-local -> CT world): its back rests on the CT table contact, midline at x 0, craniocaudal oz.
#
# What is seen decides the fit. In the procedure the organs draw only inside the access window (CapsuleSurface _InSitu clip), and the anatomy
# view hides the exterior (PatientVisualBridge.Apply), so organs never show against the Pharaoh skin outside the window. The CT dog (liver
# 262 cm3) is far smaller than a Pharaoh and its wide organ block cannot sit in the deep, V-shaped sighthound trunk at a breed-sized scale,
# so the fit does not keep every organ inside the whole skin (that capped s at 0.93 and left the organs 10-15 cm below the linea).
#   1. Scale s: CT liver volume to the liver of a Pharaoh-sized dog (declared assumptions below).
#   2. Craniocaudal oz: the incision's cranial end (CT field centre z + cut.half_length, scaled) lands on the Pharaoh xiphoid; a splenectomy
#      celiotomy starts at the xiphoid and runs caudally (Fossum, Small Animal Surgery 5th ed., splenectomy).
#   3. Ventral lift ty (pivot y = table + ty / (1 - s)): every organ point under the window column at least `wall` below the ventral skin,
#      the highest at exactly `wall`, so the omentum and organs lie just under the linea as in a real abdomen. Reports the organ floor
#      above the table contact.
import bpy, sys, os, json, struct, numpy as np
from mathutils.bvhtree import BVHTree
from mathutils import Vector
a = sys.argv[sys.argv.index('--') + 1:]; EXP, CTD, OUT = a[0], a[1], a[2]
WALL = float(os.environ.get('FIT_WALL_M', '0.010'))  # declared assumption: canine ventral body wall (linea, subcutis, skin) about 1 cm
CT_LIVER_CM3 = 264.1       # CT 66053 liver mesh signed volume, joint-partition export (base a138aae; 260.9 before)
BODY_KG = float(os.environ.get('FIT_BODY_KG', '22.5'))  # declared assumption: Pharaoh Hound 20-25 kg (breed-club range; FCI-St. 248 gives no weight), midpoint; golden (issue #125) passes 29.5 (AKC 25-34 kg range midpoint)
LIVER_FRACTION = 0.03      # declared assumption: canine liver mass about 3% of body weight (textbook range 3-4%; not re-verified here)
LIVER_DENSITY = 1.05       # g/cm3, declared assumption for soft parenchyma
S = float(os.environ.get('FIT_SCALE', round((BODY_KG * 1000 * LIVER_FRACTION / LIVER_DENSITY / CT_LIVER_CM3) ** (1 / 3), 3)))
INC_END_CT = 0.0674 + 0.103  # manifest operative_field_center_unity_m z + cut.half_length (m, CT frame)
XIPHOID_Z = float(os.environ.get('FIT_XIPHOID_Z_M', '0.013'))  # rest x of BONEXiphoid_cartilage.stl (0.005-0.021, mean 0.013); rigid torso, export keeps x as z
COLUMN_X = 0.044           # window half width: 2 x cut.half_width 0.022 (the retracted opening), CT frame, scaled by s
CT_TABLE_Y = -0.07895      # CT body dorsal minimum (manifest bounds), = ct.fit.pivot.y
def read_skin(p):
    b = open(p, 'rb').read(); nv, ni = struct.unpack('<2i', b[:8])
    v = np.frombuffer(b, '<f4', nv * 8, 8).reshape(nv, 8); t = np.frombuffer(b, '<i4', ni, 8 + nv * 32).reshape(-1, 3)
    return v[:, :3].astype(float), t
def read_ct(name):
    b = open(os.path.join(CTD, name + '.bytes'), 'rb').read(); nv, ni = struct.unpack('<2i', b[:8])
    return np.frombuffer(b, '<f4', nv * 3, 8).reshape(nv, 3).astype(float)
SV, ST = read_skin(os.path.join(EXP, 'skin.bytes'))
bvh = BVHTree.FromPolygons([Vector(p) for p in SV], ST.tolist())
organs = {n: read_ct(n) for n in ('liver', 'stomach', 'bowel', 'kidneys', 'candidate50', 'artery', 'vein')}
rng = np.random.default_rng(1)
pts = np.concatenate([o[rng.choice(len(o), min(len(o), 4000), replace=False)] for o in organs.values()])
skin_back = SV[:, 1].min()
oz = INC_END_CT * S - XIPHOID_Z
o = np.array([0.0, CT_TABLE_Y - skin_back, oz])
base = np.c_[pts[:, 0] * S, CT_TABLE_Y + (pts[:, 1] - CT_TABLE_Y) * S, pts[:, 2] * S] - o  # patient-local, before the lift
field_z = 0.0674 * S - oz; half_z = 0.103 * S; half_x = COLUMN_X * S
u = (base[:, 2] - field_z) / half_z  # elliptical window, as the CapsuleSurface _InSitu clip
col = (np.abs(u) <= 1) & (np.abs(base[:, 0]) <= half_x * np.sqrt(np.clip(1 - u * u, 0, 1)))
def ventral_gap(P):
    """Distance up (+Y, ventral) from each point to the skin; nan if the ray leaves without a hit."""
    g = np.full(len(P), np.nan)
    for i, p in enumerate(P):
        hit, _, _, d = bvh.ray_cast(Vector(p), Vector((0, 1, 0)))
        if hit is not None: g[i] = d
        else:  # above the ventral skin (no skin overhead): negative gap down to it, so the lift pulls the point back under the wall (#248)
            hit, _, _, d = bvh.ray_cast(Vector(p), Vector((0, -1, 0)))
            if hit is not None: g[i] = -d
    return g
gap0 = ventral_gap(base[col])
ty = float(np.nanmin(gap0) - WALL)                 # lift that brings the highest column point to the wall depth
floor = float(base[:, 1].min() + ty)               # lowest organ point above the table contact (local y 0)
best = dict(s=S, ty=round(ty, 4), pivot=[0.0, float(CT_TABLE_Y + round(ty, 4) / (1 - S)), 0.0], offset=o.round(4).tolist(), sink=0.0,
            column_points=int(col.sum()), column_misses=int(np.isnan(gap0).sum()), margin_all=float(np.nanmin(gap0) - round(ty, 4)),
            organ_floor_above_table=floor, incision_cranial_end_local_z=float(INC_END_CT * S - oz), xiphoid_z=XIPHOID_Z, wall=WALL, sink_max=0.0,
            liver_volume_scale=S ** 3, liver_cm3=CT_LIVER_CM3 * S ** 3)
if floor < 0: best['warning'] = 'organs reach below the table contact'
best['_src'] = ('fit_ct.py window fit: s from a %.1f kg dog liver (%.0f%% body weight, %.2f g/cm3) over the CT liver %.0f cm3; incision cranial end on the '
                'xiphoid; lift so the organs under the window column sit %.3f m under the ventral skin; organs liver/stomach/bowel/kidneys/candidate50/artery/vein, '
                '4000 samples each' % (BODY_KG, LIVER_FRACTION * 100, LIVER_DENSITY, CT_LIVER_CM3, WALL))
json.dump(best, open(OUT, 'w'), indent=1); print('FIT', best)
