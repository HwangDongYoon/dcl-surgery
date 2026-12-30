"""Rest the tied golden's dorsum on a flat table (issue #125, PR #244 review: golden floated 4.5 cm median, trunk 7-9 cm, over the table).
surg_p7 extends the lumbar spine so thorax and pelvis touch y=0 and the lumbar dorsum arches up to 9 cm; the Pharaoh's vacuum positioner
fills that hollow, the golden has none (user decision). In a recumbent dog the viscera's weight lets the lumbar dorsum settle onto the
table, so each vertex drops by the trunk's lowest height b(z) at its station, the whole trunk column alike. The drop fades to 0 caudal of
TRUNK_Z (the tail keeps its shape). Cranial of it the neck, head and forelimbs share one drop, the lowest height found there, so they keep
their shape and the head rests on the table. Until 2026-12-23 the drop faded out over the 6 cm of neck behind the jaw: the throat became a
flat 45 deg ramp that read as a pale band with two straight edges, and the head stood 5 cm over the table. Until #248 item 1 (user decision '배 낮춰 맞춤') the drop faded to 0 over 0.2 m above the dorsum and
the ventral surface stayed put, which left the trunk 6-8 cm deeper than the pre-sag body (0.35 m midline depth at the xiphoid against
0.28 m); dropping the column keeps the body's depth. Normals get the change of the welded
area-weighted face normal (after minus before) added to the exported normal, so unmoved vertices keep Blender's normals exactly and the
flank over the fade band no longer shades with pre-sag normals (#248 item 2). Unity patient-local frame (export_unity.py header).
Run on an EXPORT dir with Blender's Python: blender -b --python sag.py -- <export dir>   (edits skin.bytes, eyes.bytes, fibres.bytes,
ties.json, export.json in place). An ultrasound pose (#259 review: its trunk must sit where the re-fitted CT expects it) takes the tied
pose's drop: blender -b --python sag.py -- <pose dir> <unsagged tied export dir>; files the pose dir lacks are skipped."""
import sys,os,struct,json,hashlib,numpy as np
BIN_M=0.02; HALF_X_M=0.2; TRUNK_Z=(-0.7,0.30); TAPER_M=0.06; LIFT_M=0.002; HAIR_PILE_M=0.012  # HAIR_PILE: thickness of the hair layer lying on the table, visual assumption. LIFT: the app's table support is not quite flat (-2 mm before the sag)
a=sys.argv[sys.argv.index('--')+1:];d=a[0];ref=a[1] if len(a)>1 else d
def rd(p):
    b=open(p,'rb').read();nv,ni=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',nv*8,8).reshape(-1,8).copy(),b[8+nv*32:],nv,ni
R=rd(os.path.join(ref,'skin.bytes'))[0][:,:3]
V,tail,nv,ni=rd(os.path.join(d,'skin.bytes'));P=V[:,:3]
m=np.abs(R[:,0])<HALF_X_M;zs=np.arange(R[:,2].min(),R[:,2].max()+BIN_M,BIN_M)
low=np.array([R[m&(R[:,2]>=z)&(R[:,2]<z+BIN_M),1].min(initial=np.inf) for z in zs]);low[~np.isfinite(low)]=0
low=np.minimum.reduce([np.roll(low,k) for k in (-1,0,1)])  # lowest of neighbouring bins: never drop a point below the table
head=zs>=TRUNK_Z[1]; low[head]=R[m&(R[:,2]>=TRUNK_Z[1]),1].min()  # neck, head and forelimbs beyond the trunk: one rigid drop
def drop(Q):
    z=Q[:,2];b=np.interp(z,zs+BIN_M/2,low)
    t=np.clip((z-TRUNK_Z[0])/TAPER_M,0,1)
    Q[:,1]-=b*t-LIFT_M;return Q
def welded_normals(Q,tris,key):  # area-weighted face normals summed over vertices sharing a position (UV seams stay smooth)
    f=np.cross(Q[tris[:,1]]-Q[tris[:,0]],Q[tris[:,2]]-Q[tris[:,0]]);N=np.zeros((key.max()+1,3))
    for k in range(3):np.add.at(N,key[tris[:,k]],f)
    return N[key]/np.maximum(np.linalg.norm(N[key],axis=1,keepdims=True),1e-12)
tris=np.frombuffer(tail,'<i4',ni).reshape(-1,3);key=np.unique(P.round(6),axis=0,return_inverse=True)[1].ravel()
P0=P.copy();N0=welded_normals(P0,tris,key);P[:]=drop(P);dy=P0[:,1]-P[:,1]+LIFT_M
Nv=V[:,3:6].copy();Nn=Nv+welded_normals(P,tris,key)-N0;V[:,3:6]=Nn/np.maximum(np.linalg.norm(Nn,axis=1,keepdims=True),1e-12)
assert P[:,1].min()>-1e-4,P[:,1].min()
open(os.path.join(d,'skin.bytes'),'wb').write(struct.pack('<2i',nv,ni)+V.astype('<f4').tobytes()+tail)
if os.path.exists(os.path.join(d,'eyes.bytes')):
 E,et,env,eni=rd(os.path.join(d,'eyes.bytes'));E[:,:3]=drop(E[:,:3]);open(os.path.join(d,'eyes.bytes'),'wb').write(struct.pack('<2i',env,eni)+E.astype('<f4').tobytes()+et)
fb=open(os.path.join(d,'fibres.bytes'),'rb').read();ns,nseg=struct.unpack('<2i',fb[:8]);n=ns*nseg*3
F=np.frombuffer(fb,'<f4',n,8).reshape(-1,3).copy();F=drop(F)
# long hair that hung free under the arched back ends below the table after the drop: lay it on the table, each strand at its own small height
F=F.reshape(ns,nseg,3);rest=np.minimum(LIFT_M+np.random.default_rng(67).random(ns)*HAIR_PILE_M,F[:,0,1]);F[:,1:,1]=np.maximum(F[:,1:,1],rest[:,None]);F=F.reshape(-1,3)
open(os.path.join(d,'fibres.bytes'),'wb').write(fb[:8]+F.astype('<f4').tobytes()+fb[8+n*4:])
if os.path.exists(os.path.join(d,'ties.json')):
 T=json.load(open(os.path.join(d,'ties.json')))
 for t in T['ties']:t['centre']=drop(np.array([t['centre']],float))[0].round(5).tolist()
 json.dump(T,open(os.path.join(d,'ties.json'),'w'),indent=1)
if os.path.exists(os.path.join(d,'export.json')):
 info=json.load(open(os.path.join(d,'export.json')))
 info['weight_sag']={'_src':'sag.py (PR #244 review: golden rests on a flat table)','fade_m':None,'half_x_m':HALF_X_M,'trunk_z_m':list(TRUNK_Z),'taper_m':TAPER_M,'lift_m':LIFT_M,'head_drop_m':round(float(low[head][0]),4),'max_drop_m':round(float(dy.max()),4)}  # applied drop; low.max() also counts the tapered-out head bins
 info['skin']['bounds_m']=[P.min(0).round(4).tolist(),P.max(0).round(4).tolist()]
 info['hashes']={fn:hashlib.sha256(open(os.path.join(d,fn),'rb').read()).hexdigest() for fn in sorted(os.listdir(d)) if fn!='export.json'}
 json.dump(info,open(os.path.join(d,'export.json'),'w'),indent=1)
print('SAG max_drop',dy.max().round(4),'normals changed',int((np.abs(V[:,3:6]-Nv).max(1)>1e-4).sum()),'of',nv)
