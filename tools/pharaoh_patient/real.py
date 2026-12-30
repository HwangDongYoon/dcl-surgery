# Realism pass. blender -b --python real.py -- <pose.json> <outdir> [samples] [hair_count]
# Shape: sculpted skin + joint angles only. Coat: strand curves grown on the posed skin (rendering detail, not body shape).
import bpy,sys,os,json,math,numpy as np
sys.path.insert(0,os.path.dirname(__file__))
from fk import *
a=sys.argv[sys.argv.index('--')+1:];POSE,OUT=a[0],a[1];SPP=int(a[2]) if len(a)>2 else 96;NH=int(a[3]) if len(a)>3 else 900000
os.makedirs(OUT,exist_ok=True);HERE=os.path.dirname(__file__)
COL=json.load(open(os.path.join(HERE,os.environ.get('COL_JSON','coat_colours.json'))));HC=json.load(open(os.path.join(HERE,os.environ.get('HAIR_JSON','hair.json'))))
bodies,joints=load_model();V,T,F,bones=load_skin()
# weld UV-seam duplicates (24065 -> 16952 positions) so normals, smoothing and shading are continuous
_u,_first,_inv=np.unique(np.round(V,6),axis=0,return_index=True,return_inverse=True);_inv=_inv.ravel()
V=V[_first];F=_inv[F]
for _b in bones:
    _v,_k=np.unique(_inv[_b['vid']],return_index=True);_b['vid']=_v;_b['w']=_b['w'][_k]
# subdivide the sculpted surface (Catmull-Clark, shape-preserving) so flat-lying hair follows a smooth surface;
# bone weights ride along as interpolated point attributes
if HC.get('subdiv',0)>0:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _me=bpy.data.meshes.new('tmp');_me.from_pydata(V.tolist(),[],F.tolist());_me.update()
    for _i,_b in enumerate(bones):
        _a=np.zeros(len(V),np.float32);_a[_b['vid']]=_b['w'];_me.attributes.new('w%d'%_i,'FLOAT','POINT').data.foreach_set('value',_a)
    _ob=bpy.data.objects.new('tmp',_me);bpy.context.scene.collection.objects.link(_ob)
    _md=_ob.modifiers.new('s','SUBSURF');_md.levels=HC['subdiv'];_md.render_levels=HC['subdiv']
    _dg=bpy.context.evaluated_depsgraph_get();_m2=_ob.evaluated_get(_dg).to_mesh();_m2.calc_loop_triangles()
    _co=np.zeros(len(_m2.vertices)*3);_m2.vertices.foreach_get('co',_co);V=_co.reshape(-1,3)
    _t=np.zeros(len(_m2.loop_triangles)*3,np.int32);_m2.loop_triangles.foreach_get('vertices',_t);F=_t.reshape(-1,3)
    for _i,_b in enumerate(bones):
        _a=np.zeros(len(V),np.float32);_m2.attributes['w%d'%_i].data.foreach_get('value',_a);_nz=np.where(_a>1e-4)[0];_b['vid']=_nz;_b['w']=_a[_nz].astype(float)
    print('SUBDIV verts',len(V),'tris',len(F))
# refine the prepuce patch before the shape edit (2026-12-11, issue #196): the 3 cm sheath dome on the ~4 mm subdivided grid was drawn by
# edges stretched to ~26 mm, which read as a faceted, slanted wedge. Splitting the flat triangles there adds vertices on the same surface
# (shape-preserving, no new form); bone weights are interpolated by bmesh. prepuce.refine_cuts 0 or absent: no change.
_PR=json.load(open(os.path.join(HERE,os.environ.get('SHAPE_JSON','shape.json')))).get('prepuce',{}) if os.environ.get('SHAPE','1')!='0' else {}
if _PR.get('refine_cuts',0)>0:
    import bmesh
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _me=bpy.data.meshes.new('ref');_me.from_pydata(V.tolist(),[],F.tolist());_me.update()
    for _i,_b in enumerate(bones):
        _a=np.zeros(len(V),np.float32);_a[_b['vid']]=_b['w'];_me.attributes.new('w%d'%_i,'FLOAT','POINT').data.foreach_set('value',_a)
    _F0,_n0=F.copy(),len(V)  # coarse topology: smoothing keeps it for the original vertices (see smooth)
    _bm=bmesh.new();_bm.from_mesh(_me);_bm.normal_update();_pad=_PR['refine_margin_m']
    _x0,_x1,_yw=_PR['orifice_x_m']-_PR['length_m']-_pad,_PR['orifice_x_m']+_pad,_PR['half_width_m']+_pad
    _in=lambda v:_x0<v.co.x<_x1 and abs(v.co.y)<_yw and v.normal.z<0  # ventral skin over the sheath footprint
    _ed=[e for e in _bm.edges if all(_in(v) for v in e.verts)];_nE,_rv=len(_ed),np.unique([v.index for e in _ed for v in e.verts])
    bmesh.ops.subdivide_edges(_bm,edges=_ed,cuts=_PR['refine_cuts'],use_grid_fill=True);bmesh.ops.triangulate(_bm,faces=_bm.faces[:])
    _bm.to_mesh(_me);_bm.free()
    _co=np.zeros(len(_me.vertices)*3);_me.vertices.foreach_get('co',_co);V=_co.reshape(-1,3)
    _me.calc_loop_triangles();_t=np.zeros(len(_me.loop_triangles)*3,np.int32);_me.loop_triangles.foreach_get('vertices',_t);F=_t.reshape(-1,3)
    for _i,_b in enumerate(bones):
        _a=np.zeros(len(V),np.float32);_me.attributes['w%d'%_i].data.foreach_get('value',_a);_nz=np.where(_a>1e-4)[0];_b['vid']=_nz;_b['w']=_a[_nz].astype(float)
    # each new vertex lies on a coarse triangle (flat split): find it and keep the barycentric weights
    _new=V[_n0:];_ft=_F0[np.isin(_F0,_rv).any(1)]
    _A,_B,_C=V[_ft[:,0]],V[_ft[:,1]],V[_ft[:,2]];_best=np.full(len(_new),np.inf);_PI=np.zeros((len(_new),3),int);_PW=np.zeros((len(_new),3))
    for _k in range(len(_ft)):
        _e0,_e1,_q=_B[_k]-_A[_k],_C[_k]-_A[_k],_new-_A[_k];_d00,_d01,_d11=_e0@_e0,_e0@_e1,_e1@_e1;_den=_d00*_d11-_d01*_d01
        if _den<=0:continue
        _d20,_d21=_q@_e0,_q@_e1;_v=(_d11*_d20-_d01*_d21)/_den;_w=(_d00*_d21-_d01*_d20)/_den;_u=1-_v-_w
        _bc=np.c_[_u,_v,_w];_off=np.linalg.norm(_q-np.outer(_v,_e0)-np.outer(_w,_e1),axis=1)+np.clip(-_bc.min(1),0,None)
        _m=_off<_best;_best[_m]=_off[_m];_PI[_m]=_ft[_k];_PW[_m]=np.clip(_bc[_m],0,1)/np.clip(_bc[_m],0,1).sum(1,keepdims=True)
    assert _best.max()<1e-5,_best.max()  # bmesh stores float32 positions
    print('PREPUCE refine edges',_nE,'verts',len(V),'tris',len(F),'parent fit',_best.max())
# user-approved shape edits (2026-11-26), parameters and sources in shape.json; SHAPE=0 renders the unedited sculpt
if os.environ.get('SHAPE','1')!='0':
    from shape import apply_shape
    _ec=[load_skin(ROOT+'assets/skins/%s.skn'%e)[0].mean(0) for e in('m_Eye_L','m_Eye_R')]
    _SC=json.load(open(os.path.join(HERE,os.environ.get('SHAPE_JSON','shape.json'))))
    if 'ear_drop' in _SC or 'ear_flap' in _SC:_EARV=V.copy()  # golden (#125): ear coat mask from the unedited pinna, which the drop moves below z 0.74
    V=apply_shape(V,F,bones,_SC,_ec);print('SHAPE applied')
    if 'body_fit' in _SC:  # 2026-12-22 breed-size fit (see body_fit.py); absent for the golden
        from body_fit import Fit,volume_l;_BF=Fit(V,F,bones,_SC['body_fit']);V=_BF.slim_chest(V);_BF.anchor_chest(V)
    from shape import head_pts;EYEX=lambda P:head_pts(P,_SC);COL['eyeball_radius_m']*=_SC['head']['scale'];COL['eyeball_inset_m']*=_SC['head']['scale']
else:EYEX=lambda P:P
# ---- muscle-relief: lift the skin where the model's own muscle meshes lie close beneath it (rest space) ----
import glob,mathutils
from mathutils.kdtree import KDTree
mus=[f for f in glob.glob(ROOT+'assets/skins/m_*.skn') if 'Eye' not in f]
MV_all=np.concatenate([load_skin(f)[0] for f in mus])
kd=KDTree(len(MV_all))
for i,p in enumerate(MV_all):kd.insert(p,i)
kd.balance()
dist=np.array([kd.find(p)[2] for p in V])
import struct as _st
def _stl(f):
    b=open(f,'rb').read();n=_st.unpack('<I',b[80:84])[0];a=np.frombuffer(b,np.uint8,n*50,84).reshape(n,50)
    return np.unique(a[:,12:48].copy().view('<f4').reshape(-1,3).astype(float),axis=0)
BV=np.concatenate([_stl(f) for f in glob.glob(ROOT+'assets/meshes/*.stl')])
kb=KDTree(len(BV))
for i,p in enumerate(BV):kb.insert(p,i)
kb.balance()
bdist=np.array([kb.find(p)[2] for p in V])
P=json.load(open(POSE));bad=check_ranges(joints,P['q']);assert not bad,bad
x0,q0=fk(bodies,joints,{});x1,q1=fk(bodies,joints,P['q'])
bi={b['name']:i for i,b in enumerate(bodies)}
RR=np.eye(3)
if 'root_rot' in P:
    rx,ry,rz=[math.radians(t) for t in P['root_rot']]
    Rx=np.array([[1,0,0],[0,math.cos(rx),-math.sin(rx)],[0,math.sin(rx),math.cos(rx)]]);Ry=np.array([[math.cos(ry),0,math.sin(ry)],[0,1,0],[-math.sin(ry),0,math.cos(ry)]]);Rz=np.array([[math.cos(rz),-math.sin(rz),0],[math.sin(rz),math.cos(rz),0],[0,0,1]])
    RR=Rz@Ry@Rx
# per-vertex blended affine (LBS is linear, so blending matrices == blending results)
BODY_SCALE=_SC['body_fit']['scale'] if '_BF' in globals() else 1.0  # uniform patient scale: skin, coat and eyes all pass through vertex_affines
def vertex_affines(Vn,bs):
    M=np.zeros((len(Vn),3,4));tw=np.zeros(len(Vn))
    for bn in bs:
        b=bi[bn['name']];R=qmat(q1[b])@qmat(q0[b]).T;t=x1[b]-R@x0[b]
        A=np.hstack([RR@R,(RR@t)[:,None]]);M[bn['vid']]+=bn['w'][:,None,None]*A;tw[bn['vid']]+=bn['w']
    return M*BODY_SCALE/np.maximum(tw,1e-12)[:,None,None]
def apply(M,p):return np.einsum('nij,nj->ni',M[:,:,:3],p)+M[:,:,3]
MV=vertex_affines(V,bones)
if '_BF' in globals():
    _rl=volume_l(V,F)*BODY_SCALE**3;MV[:,:,3]+=_BF.pull_joints(apply(MV,V),_rl);print('BODYFIT rest_L %.2f posed_L %.2f scale %.3f pull_share %.2f'%(_rl,volume_l(apply(MV,V),F),BODY_SCALE,_BF.share))
W=np.zeros((len(V),len(bones)))
for i,b in enumerate(bones):W[b['vid'],i]=b['w']
dom=np.array([bones[d]['name'] for d in W.argmax(1)])
# markings (same rules as render.py)
white=np.zeros(len(V));flesh=np.zeros(len(V))
white[np.isin(dom,['Ca_19','Ca_20','Ca_21'])]=1
white[np.isin(dom,['finger_L','finger_R','toe_L','toe_R'])]=np.clip((0.016-V[np.isin(dom,['finger_L','finger_R','toe_L','toe_R']),2])/0.010,0,1)  # toes, soft edge
if not HC.get('white_toes',True):white[np.isin(dom,['finger_L','finger_R','toe_L','toe_R'])]=0  # FCI: white toes permitted, not required
sk=np.isin(dom,['skull','jaw','torso','C_1','C_2','C_3','C_4','C_5','C_6','C_7'])
_ang=np.arctan2(V[:,2]-0.415,V[:,1]);_rr=np.hypot((V[:,0]-0.235)/0.03,V[:,1]/0.018);white[sk&(_rr<1.35+0.3*np.sin(5*_ang)*np.cos(3*_ang+1))&(V[:,2]<0.47)&(V[:,2]>0.36)]=1  # irregular star
nose_x=V[dom=='skull',0].max();lipz=V[(dom=='skull')&(V[:,0]>nose_x-0.03),2].min()
flesh[(dom=='skull')&(V[:,0]>nose_x-HC.get('leather_len_m',0.010))&(V[:,2]>lipz+0.016)]=1
# ---------- hair strands, grown in rest space then carried by the root vertex's affine ----------
rng=np.random.default_rng(7)
def vnormals(Vx):
    n=np.zeros_like(Vx);fn=np.cross(Vx[F[:,1]]-Vx[F[:,0]],Vx[F[:,2]]-Vx[F[:,0]])
    for k in range(3):np.add.at(n,F[:,k],fn)
    return n/np.maximum(np.linalg.norm(n,axis=1),1e-12)[:,None]
N0=vnormals(V)
flesh*=(N0[:,0]>HC.get('leather_facing',0.6))
reg=np.full(len(V),'body',dtype=object)
reg[np.isin(dom,['skull','jaw'])]='head'
reg[np.char.startswith(dom.astype(str),'Ca_')]='tail'
for k in ['upper_arm','lower_arm','hand','finger','upper_leg','lower_leg','foot','toe']:
    reg[np.char.startswith(dom.astype(str),k)]='limb'
if 'paw' in HC['length_m']:  # distal limb as its own region: real short coats are shortest on forearm/shank/paw, thigh and upper arm carry near-body coat
    for k in HC.get('paw_bones',['lower_arm','hand','finger','lower_leg','foot','toe']):reg[np.char.startswith(dom.astype(str),k)]='paw'  # golden (2026-12-23): carpus and tarsus down only
# ears: skull verts far above the cranium midline
_ev=globals().get('_EARV',V);ear=(dom=='skull')&(_ev[:,2]>0.74)&(np.abs(_ev[:,1])>0.025);reg[ear]='ear'
_NE=vnormals(_EARV) if '_EARV' in globals() else N0  # golden (#125): concave side judged on the unedited erect pinna
innerear=ear&(_NE[:,0]>0.3)  # ear surface facing forward = pinna concave side
iew=innerear.astype(float)
_ss=lambda t:np.clip(t,0,1)**2*(3-2*np.clip(t,0,1))
if HC.get('ear_base_z'):  # the concave pinna runs down to z 0.695 behind x 0.355 (measured, forward-facing lateral skull surface); a flat cut at 0.74 left its lower half in dense head coat: a hard tan band under a pink top
    _eb,_ex=HC['ear_base_z'],HC['ear_front_x']
    ear|=(dom=='skull')&(V[:,2]>_eb)&(V[:,0]<_ex)&(np.abs(V[:,1])>0.025);reg[ear]='ear'
    iew=ear*np.clip((_NE[:,0]-0.15)/0.3,0,1)*_ss((globals().get('_EARV',V)[:,2]-_eb)/HC['ear_base_blend_m']);innerear=iew>0.5
nohair=flesh>0
# mouth interior / lips: jaw & skull verts whose normal points inward toward the head axis
axis=np.c_[V[:,0],np.zeros(len(V)),np.full(len(V),lipz)]  # muzzle axis at lip height
inner=np.isin(dom,['skull','jaw'])&(np.einsum('ij,ij->i',N0,V-axis)<0)&(V[:,0]>V[dom=='skull',0].mean()+0.03)&(flesh==0)&(V[:,2]<lipz+0.006)  # mouth interior, lips' inner side
nohair|=inner
lip=smooth(inner.astype(float),2) if False else None
# vertex adjacency smoothing (removes hard seams where hair length/density/flow change by region)
_FE=_F0 if _PR.get('refine_cuts',0)>0 else F  # refined prepuce patch: smoothing runs on the coarse graph, so no vertex outside the patch moves
E=np.r_[_FE[:,[0,1]],_FE[:,[1,2]],_FE[:,[2,0]]];E=np.unique(np.sort(E,1),axis=0)
deg=np.bincount(E.ravel(),minlength=len(V)).astype(float)
SM=4**HC.get('subdiv',0)  # keep the same spatial smoothing radius on the denser mesh
def _ss(t):t=np.clip(t,0,1);return t*t*(3-2*t)
def smooth(x,it):
    x=np.asarray(x,float).copy();it=int(it*SM);d=np.maximum(deg,1)
    for _ in range(it):
        if x.ndim==1:nb=(np.bincount(E[:,0],x[E[:,1]],len(V))+np.bincount(E[:,1],x[E[:,0]],len(V)))/d
        else:nb=np.stack([(np.bincount(E[:,0],x[E[:,1],k],len(V))+np.bincount(E[:,1],x[E[:,0],k],len(V)))/d for k in range(x.shape[1])],1)
        x=0.5*x+0.5*nb
    if _PR.get('refine_cuts',0)>0 and it>0:x[_n0:]=np.einsum('nk,nk...->n...',_PW,x[_PI])  # new patch vertices: from their coarse triangle
    return x
if HC.get('leather_soft_iters'):  # soft leather edge: coat thins into the planum instead of a cut disc
    _f0=flesh>0;flesh=np.clip(smooth(flesh,HC['leather_soft_iters'])*1.6,0,1);nohair=(nohair&~_f0)|(flesh>HC.get('leather_bare_above',0.5))
dcap=np.minimum(dist,HC['relief_cap_m']);detail=smooth(dcap,HC['relief_smooth_iters'])-dcap
relief=HC['relief_max_m']*np.tanh(HC['relief_gain']*smooth(detail,HC['relief_post_smooth'])/HC['relief_max_m'])  # soft limit, no clipped plateaus
relief[np.isin(dom,['skull','jaw'])|np.char.startswith(dom.astype(str),'Ca_')]=0
bcap=np.minimum(bdist,HC['bone_cap_m']);bdet=smooth(bcap,HC['relief_smooth_iters'])-bcap
brel=HC['bone_max_m']*np.tanh(HC['bone_gain']*smooth(bdet,HC['relief_post_smooth'])/HC['bone_max_m'])*smooth(np.clip(1-bdist/HC['bone_cap_m'],0,1),4)  # fade, no hard cut
brel[np.char.startswith(dom.astype(str),'Ca_')|ear]=0
brel[np.isin(dom,['skull','jaw'])]*=HC.get('bone_head_scale',1.0)  # c3: 3.5 mm skull relief read as lumps on the muzzle
relief=relief+brel;print('BONE relief mm',round(brel.min()*1000,2),round(brel.max()*1000,2))
V=V+N0*relief[:,None];N0=vnormals(V);print('RELIEF mm min/max',round(relief.min()*1000,2),round(relief.max()*1000,2))
vlen=np.array([HC['length_m'][r] for r in reg])
for _k,_v in HC.get('length_bones_m',{}).items():vlen[np.char.startswith(dom.astype(str),_k)&np.isin(reg,['body','limb'])]=_v  # golden full coat (2026-12-23): own length per bone, e.g. the neck ruff
vlen=smooth(vlen,HC['smooth_iters'])
vlift=smooth(np.array([HC['lift'][r] for r in reg]),HC['smooth_iters'])
vden=smooth(np.array([HC['density'][r] for r in reg]),HC['smooth_iters'])
if HC.get('nose_ring_m'):  # coat round the nose leather shortens and lies flat: full head-length coat stood up as a thick collar ('flat plate set in a fur ring')
    _f=np.where(flesh>0)[0];_c=np.where(np.isin(dom,['skull','jaw'])&(V[:,0]>nose_x-HC['nose_ring_m']-0.01)&(flesh==0))[0];_d=np.full(len(V),9.0)
    for _i in range(0,len(_c),1000):_d[_c[_i:_i+1000]]=np.sqrt(((V[_c[_i:_i+1000],None]-V[None,_f])**2).sum(2)).min(1)
    _w=_ss(1-_d/HC['nose_ring_m']);vlen*=1-(1-HC['nose_ring_len'])*_w;vlift*=1-(1-HC['nose_ring_lift'])*_w
    print('NOSE ring verts',int((_w>0).sum()),'flesh',len(_f))
vflow=smooth(np.array([HC['flow'][r] for r in reg],float),HC.get('flow_smooth_iters',HC['smooth_iters']))  # flow_smooth_iters (2026-12-07): wider blend of coat direction across region borders only
if HC.get('throat_flow'):  # throat and front of neck: hair runs down to the chest, not back toward the jaw (backward flow on a forward-facing throat crossed into ridges: 'crumpled folds on the neck')
    _tw=np.char.startswith(dom.astype(str),'C_')*np.clip((N0[:,0]-0.1)/0.4,0,1);_tw=smooth(_tw,4)
    vflow=vflow*(1-_tw[:,None])+_tw[:,None]*np.array(HC['throat_flow'],float)
if HC.get('tracts'):  # 2026-12-04 hair tracts: local streams and whorls anchored to rest-pose joints (left side, mirrored). Evaluators: 'no cowlicks, partings or direction changes at elbow, neck, thigh'
    for _t in HC['tracts']:
        _o=np.array(_t.get('off',[0,0,0]),float)
        for _sy in (1,-1):
            _p=x0[bi[_t['at']+('_L' if _sy>0 else '_R')]] if _t['at']+'_L' in bi else x0[bi[_t['at']]]
            _p=_p+_o*np.array([1,_sy,1]);_d=np.linalg.norm(V-_p,axis=1);_w=_t.get('w',1.0)*_ss(1-_d/_t['r_m'])*((V[:,1]*_sy)>-0.005 if _t['at']+'_L' in bi or _o[1]!=0 else 1)
            if 'facing' in _t:_w=_w*np.clip(N0@(np.array(_t['facing'],float)*np.array([1,_sy,1]))/0.5,0,1)
            if 'dir' in _t:_td=np.tile(np.array(_t['dir'],float)*np.array([1,_sy,1]),(len(V),1))
            else:  # whorl: radial from centre (sign +1 diverging, -1 converging), turned by spiral_deg about the normal
                _r=(V-_p)*_t.get('sign',1);_r-=N0*np.einsum('ij,ij->i',_r,N0)[:,None];_r/=np.maximum(np.linalg.norm(_r,axis=1),1e-9)[:,None]
                _a=np.radians(_t.get('spiral_deg',0)*_sy);_td=_r*np.cos(_a)+np.cross(N0,_r)*np.sin(_a)
            _cur=vflow/np.maximum(np.linalg.norm(vflow,axis=1),1e-9)[:,None]
            vflow=_cur*(1-_w)[:,None]+_td*_w[:,None];print('TRACT',_t['at'],_sy,'verts w>0.5',int((_w>0.5).sum()))
            if _o[1]==0 and _t['at']+'_L' not in bi:break
    vflow=smooth(vflow,HC.get('tract_smooth',3))
wsoft=smooth(white.astype(float),HC['white_feather_iters'])
_tail=np.char.startswith(dom.astype(str),'Ca_');wsoft[_tail]=np.where(np.isin(dom[_tail],['Ca_20','Ca_21']),1.0,np.where(dom[_tail]=='Ca_19',HC.get('tail_tip_feather',0.0),0.0))  # tip only; feathering must not run up the thin tail
lip=np.clip(smooth(inner.astype(float),3)*3,0,1)*(~inner)*np.isin(dom,['skull','jaw'])
_ec=[EYEX(load_skin(ROOT+'assets/skins/%s.skn'%e)[0]).mean(0) for e in ('m_Eye_L','m_Eye_R')]
_de=np.min([np.linalg.norm(V-c_,axis=1) for c_ in _ec],0)
eyerim=np.clip(1-(_de-COL['eyeball_radius_m'])/0.004,0,1)*(_de<COL['eyeball_radius_m']+0.004)
if HC.get('eyerim_margin_iters'):  # dark bare lid margin only: skin next to the part hidden inside the eyeball. Measured 2026-12-02: the r+4 mm sphere mask darkened and bared a 24 x 22 mm patch reaching 13 mm above the eye centre (the 'painted brow patches')
    _in=(_de<COL['eyeball_radius_m']).astype(float);eyerim=np.maximum(_in,np.clip(smooth(_in,HC['eyerim_margin_iters'])*HC.get('eyerim_margin_gain',3.0),0,1))
paw=np.isin(dom,['finger_L','finger_R','toe_L','toe_R'])
_tipx=np.where(np.isin(dom,['finger_L','finger_R']),V[:,0]-np.where(paw,V[:,0],-9).max(),0)
claw=paw&(V[:,2]<0.012)&(V[:,0]>np.array([V[dom==d,0].max() if paw[i] else 9 for i,d in enumerate(dom)])-0.008)
pad=paw&(N0[:,2]<-0.5)
print('PAD verts',int(pad.sum()),'above 6 mm',int((pad&(V[:,2]>0.006)).sum()),'z pct',np.round(np.percentile(V[pad,2],[5,50,95]),4) if pad.any() else '')
if HC.get('pad_max_z_m'):pad&=V[:,2]<HC['pad_max_z_m']  # sole pads only: down-facing rest normals also caught the toe tops (bare dark ovals)
_nx=V[dom=='skull',0].max();nostril=np.zeros(len(V))
_ns=HC.get('nostril_scale',1.0)
_nz=HC.get('nostril_z_m',0.022);_ny=HC.get('nostril_y_m',0.007)  # colour follows the sculpted nostril position (shape.json muzzle nostril_*)
for sy in (1,-1):nostril=np.maximum(nostril,np.exp(-(((V[:,0]-(_nx-0.002))/(0.0025*_ns))**2+((V[:,1]-sy*_ny*_ns)/(0.0022*_ns))**2+((V[:,2]-(lipz+_nz))/(0.0025*_ns))**2)))
nostril*=0.85*(flesh>0)
nostril=np.maximum(nostril,0.7*(flesh>0)*np.exp(-(V[:,1]/0.0008)**2)*(V[:,2]<lipz+HC.get('philtrum_dark_top_m',0.024)))
nohair|=claw|pad|(eyerim>0.5)
if HC.get('lip_margin_m',0):  # outer edge of the upper lip as a bare, dark strip along its whole length (nose to mouth corner)
    from shape import _prof
    _hm=np.isin(dom,['skull','jaw']);_X=V[:,0];_hw=_prof(_X[_hm],np.abs(V[_hm,1]),_X,np.max,0.004)
    _ou=(dom=='skull')&(np.abs(V[:,1])>0.6*_hw)&(_X>HC['lip_x_m'][0])&(_X<HC['lip_x_m'][1])
    _uz=_prof(_X[_ou],V[_ou,2],_X,np.min,0.006)
    _lm=_ou&(V[:,2]-_uz<HC['lip_margin_m']);lip=np.maximum(lip,_lm.astype(float));nohair|=_lm;print('LIP margin verts',int(_lm.sum()))
if HC.get('lip_bare',0):nohair|=lip>HC['lip_bare']  # bare, pigmented lip margin (evaluators: 'no dark lip edge'); threshold on the lip band
if _PR.get('bare_cap'):  # 2026-12-11 issue #196: on the cranial face of the sheath cap the skin normal points along the caudal coat flow, so strands
    # stood off the rim as a comb of dark dashes. The cap (cranial of its centre, inside the footprint, ventral) carries no coat, like the orifice skin.
    _re=_PR['half_width_m']+_PR['fillet_m'];_xc=_PR['orifice_x_m']-_PR['half_width_m']
    _bx=(V[:,0]>_xc)&(np.hypot(V[:,0]-_xc,V[:,1])<_re)
    _bc=_bx&(V[:,2]<V[_bx,2].min()+2*_PR['height_m']);nohair|=_bc;print('PREPUCE bare cap verts',int(_bc.sum()))
tri_ok=~nohair[F].any(1)
def _dil(a,n):  # 2026-12-04: grow a vertex mask by n rings (max over triangles); leather colour covers the bare rim strip between leather and coat
    for _ in range(n):
        _m=a[F].max(1);a=a.copy()
        for _j in range(3):np.maximum.at(a,F[:,_j],_m)
    return a
_Sp=apply(MV,V);A=0.5*np.linalg.norm(np.cross(_Sp[F[:,1]]-_Sp[F[:,0]],_Sp[F[:,2]]-_Sp[F[:,0]]),axis=1)*tri_ok  # posed area: stretched skin keeps its coat density
vden=vden*(1-iew*(1-HC['inner_ear_density']))
if HC.get('periocular_density_mult'):  # test 2026-12-02: the dark brow patch disappears with sparse coat (300k strands), so it is a coat-pile effect, not skin colour or shading
    _pk=np.clip(1-(_de-COL['eyeball_radius_m'])/HC['periocular_r_m'],0,1);vden=vden*(1-(1-HC['periocular_density_mult'])*smooth(_pk,2))
if HC.get('paw_density_mult'):vden=np.where(np.isin(dom,['finger_L','finger_R','toe_L','toe_R']),vden*HC['paw_density_mult'],vden)  # dense short hair over the toes: grooves showed bare skin (SKINDEBUG)  # soft: hair thins gradually into the ear
ventralskin=np.zeros(len(V))
if HC.get('ventral_sparse'):  # #225 item 3 (2026-12-16): ventral trunk, axilla, groin and inner limbs carry a sparser coat than the flanks; rest-frame normals, z up
    _vs=HC['ventral_sparse'];_down=_ss((-N0[:,2]-_vs['from'])/_vs['ramp'])*np.isin(reg,['body','limb'])
    _zb=V[reg=='body',2].min();_prox=_ss((V[:,2]-(_zb-_vs['limb_below_trunk_m']))/_vs['limb_below_trunk_m'])  # only the proximal limb: axilla, groin and inner thigh, not the shin or forearm
    _medial=_ss((-np.sign(V[:,1]+1e-12)*N0[:,1]-_vs['from'])/_vs['ramp'])*(reg=='limb')*_prox;_down=_down*np.where(reg=='limb',_prox,1);_w=smooth(np.maximum(_down,_medial),HC['smooth_iters'])
    vden=vden*(1-(1-_vs['density_mult'])*_w);print('VENTRAL sparse weight>0.5 vertices',int((_w>0.5).sum()),'of',len(V))
    ventralskin=_w*_vs.get('skin_mix',0)  # thinner coat shows more of the skin: its base colour moves toward ventral_skin_rgb
dens=vden[F].mean(1);pw=A*dens;pw/=pw.sum()
ti=rng.choice(len(F),NH,p=pw);u=rng.random(NH);v=rng.random(NH);m=u+v>1;u[m]=1-u[m];v[m]=1-v[m]
f=F[ti];root=V[f[:,0]]*(1-u-v)[:,None]+V[f[:,1]]*u[:,None]+V[f[:,2]]*v[:,None]
nrm=N0[f[:,0]]*(1-u-v)[:,None]+N0[f[:,1]]*u[:,None]+N0[f[:,2]]*v[:,None];nrm/=np.linalg.norm(nrm,axis=1)[:,None]
rv=f[np.arange(NH),np.argmax(np.c_[1-u-v,u,v],1)];rg=reg[rv]
flow=vflow[rv].copy()
# tail: point along the tail toward its tip (rest-space tail runs -x and down)
if HC.get('flow_fallback'):  # where the coat flow is nearly parallel to the skin normal (forward-facing brow, nose top, ear base) its tangent part vanishes and the strand stands on end: blend toward a fallback tangent direction
    _t0=flow-nrm*np.einsum('ij,ij->i',flow,nrm)[:,None];_tn=np.linalg.norm(_t0,axis=1)/np.maximum(np.linalg.norm(flow,axis=1),1e-9)
    _fb=np.tile(np.array(HC['flow_fallback']['dir'],float),(NH,1))
    if HC['flow_fallback'].get('mirror_y'):_fb[:,1]*=np.sign(root[:,1]+1e-12)  # lateral component points away from the midline on each side (2026-12-04: brow hair runs up and outward)
    _fb=_fb-nrm*np.einsum('ij,ij->i',nrm,_fb)[:,None];_fb/=np.maximum(np.linalg.norm(_fb,axis=1),1e-9)[:,None]
    _wf=_ss(1-_tn/HC['flow_fallback']['below']);print('FLOW fallback strands',int((_wf>0.5).sum()),'of',NH)
    flow=_t0/np.maximum(np.linalg.norm(_t0,axis=1),1e-9)[:,None]*(1-_wf)[:,None]+_fb*_wf[:,None]
if HC.get('brow_flow'):  # 2026-12-04 DIRDEBUG: on the brow the backward head flow projects to a straight-down strand band that reads as a painted oval; blend brow strands toward a declared up/back/outward stream
    _bf=HC['brow_flow'];_bd=np.tile(np.array(_bf.get('dir',[0,0,1]),float),(NH,1));_bd[:,1]*=np.sign(root[:,1]+1e-12)
    _ez=np.mean([c_[2] for c_ in _ec]);_wb=_ss(1-_de[rv]/_bf['r_m'])*np.clip((root[:,2]-_ez)/_bf.get('above_blend_m',0.006),0,1)*(rg=='head')
    _wd=_wb if 'dir' in _bf else np.zeros(NH)  # no 'dir': keep the flow, only add the brow jitter below
    _bd-=nrm*np.einsum('ij,ij->i',nrm,_bd)[:,None];_bd/=np.maximum(np.linalg.norm(_bd,axis=1),1e-9)[:,None]
    _f0=flow-nrm*np.einsum('ij,ij->i',flow,nrm)[:,None];_f0/=np.maximum(np.linalg.norm(_f0,axis=1),1e-9)[:,None]
    flow=_f0*(1-_wd)[:,None]+_bd*_wd[:,None];print('BROW flow strands w>0.5',int((_wb>0.5).sum()))
    flow+=np.cross(nrm,flow)*np.tan(np.radians(_bf.get('jitter_deg',0.0)))*rng.normal(0,1,NH)[:,None]*_wb[:,None]  # extra direction scatter on the brow softens the highlight boundary
def pnoise(seed,iters):  # 2026-12-04: patch-scale noise per vertex (smoothed white noise, rescaled to unit std), for coat variation between patches
    _z=smooth(np.random.default_rng(seed).normal(0,1,len(V)),iters);return (_z-_z.mean())/max(_z.std(),1e-12)
if HC.get('flow_noise'):  # patchy hair direction: rotate the flow about the skin normal by a smooth noise angle (evaluators: 'hair never changes direction, even velvet')
    _a=np.radians(HC['flow_noise']['deg'])*pnoise(31,HC['flow_noise']['iters'])[rv];flow=flow*np.cos(_a)[:,None]+np.cross(nrm,flow)*np.sin(_a)[:,None]
flow+=np.cross(nrm,flow)*np.tan(np.radians(HC['flow_jitter_deg']))*rng.normal(0,1,NH)[:,None]
flow-= nrm*np.einsum('ij,ij->i',flow,nrm)[:,None];flow/=np.maximum(np.linalg.norm(flow,axis=1),1e-9)[:,None]
L=vlen[rv]*(0.75+0.5*rng.random(NH))
if HC.get('length_spread'):  # uneven coat: lognormal length spread plus a few longer guard hairs, so the surface is not a uniform pile (evaluators: 'uniform velvet/felt')
    _rl=np.random.default_rng(23);L=vlen[rv]*np.exp(_rl.normal(0,HC['length_spread'],NH));_gd=_rl.random(NH)<HC.get('guard_frac',0.0);L[_gd]*=HC.get('guard_len',1.0)
if HC.get('seam_lift'):  # 2026-12-04: where coat streams converge (negative divergence of the vertex flow), hair piles up into a visible ridge; lift scales with -div
    _E=np.r_[F[:,[0,1]],F[:,[1,2]],F[:,[2,0]]];_E=np.unique(np.sort(_E,1),axis=0);_dv=V[_E[:,1]]-V[_E[:,0]];_l2=np.maximum((_dv**2).sum(1),1e-12)
    _fn=vflow-N0*np.einsum('ij,ij->i',vflow,N0)[:,None];_fn/=np.maximum(np.linalg.norm(_fn,axis=1),1e-9)[:,None]
    _g=np.einsum('ij,ij->i',_fn[_E[:,1]]-_fn[_E[:,0]],_dv)/_l2;_div=np.zeros(len(V));_cnt=np.zeros(len(V))
    for _k in (0,1):np.add.at(_div,_E[:,_k],_g);np.add.at(_cnt,_E[:,_k],1)
    _div=smooth(_div/np.maximum(_cnt,1),HC['seam_lift'].get('iters',2));_ref=HC['seam_lift'].get('div_ref') or np.percentile(np.clip(-_div,0,None),HC['seam_lift']['pct']);_cv=np.clip(-_div/_ref,0,1)  # pct: reference = that percentile of convergence over all verts
    vlift=vlift*(1+HC['seam_lift']['gain']*_cv);print('SEAM verts cv>0.5',int((_cv>0.5).sum()),'div pct',np.round(np.percentile(_div,[1,50,99]),1))
lift=vlift[rv]
if HC.get('stray'):  # 2026-12-04: a few strands stand off the skin so the silhouette gets a hair edge (evaluators: 'coat is a thin coating, no hair edge on the outline')
    _st=np.random.default_rng(43).random(NH)<HC['stray']['frac'];lift=np.where(_st,lift*HC['stray']['lift_mult'],lift);print('STRAY strands',int(_st.sum()))
if HC.get('lift_noise'):lift=lift*np.clip(1+HC['lift_noise']['amp']*pnoise(37,HC['lift_noise']['iters'])[rv],0.2,3)  # patchy lift: some patches lie flatter, some stand more
if HC.get('feather'):  # issue #125 golden: longer feathering on the underside, the back of the legs and the tail (Pharaoh hair JSON has no key)
    _fe=HC['feather'];_fw=smooth(np.max([v_*np.char.startswith(dom.astype(str),k_) for k_,v_ in _fe['caudal_bones'].items()],0),HC['smooth_iters'])[rv] if 'caudal_bones' in _fe else (rg=='limb')  # share of the caudal feathering per bone, blended: none on the paws (2026-12-23: 6-9 cm tufts stood off all four)
    for _k,(_j,_e) in _fe.get('caudal_taper',{}).items():  # feathering share along a bone: full at its own joint, _e at the next joint (_j)
        for _s in 'LR':
            _a,_b=x0[bi[_k+'_'+_s]],x0[bi[_j+'_'+_s]];_t=_ss(((root-_a)@(_b-_a))/((_b-_a)@(_b-_a)));_fw=np.where(dom[rv]==_k+'_'+_s,_fw*(1-(1-_e)*_t),_fw)
    L=L*(1+_fe['ventral']*np.clip(-nrm[:,2],0,1)+_fe['caudal']*np.clip(-nrm[:,0],0,1)*_fw+_fe.get('tail',0)*(rg=='tail'))
nseg=int(HC.get('nseg',4));pts=np.zeros((NH,nseg,3))
for k in range(nseg):
    s=k/(nseg-1);d=nrm*(lift*(1-HC.get('lift_taper',0.6)*s))[:,None]+flow*(1.0)+np.array([0,0,-HC.get('droop',0.0)*s])  # droop: long coat falls toward rest-space ground (golden, issue #125)
    d/=np.linalg.norm(d,axis=1)[:,None]
    pts[:,k]=(root-nrm*HC.get('root_sink_m',0.0004)) if k==0 else pts[:,k-1]+d*(L/(nseg-1))[:,None]
pts+=rng.normal(0,1,pts.shape)*(L[:,None,None]*HC.get('kink',0.04))*(np.arange(nseg)>0)[None,:,None]
if HC.get('wave'):  # wavy coat (golden, 2026-12-23): neighbouring strands bend sideways together; the phase varies slowly over the skin
    _wv=HC['wave'];_wa=np.arange(nseg)/(nseg-1);_wp=_wa[None,:]*L[:,None]*2*np.pi/_wv['length_m']+3*pnoise(53,_wv['iters'])[rv][:,None]
    pts+=np.cross(nrm,flow)[:,None,:]*(_wv['amp_m']*_wa[None,:]*np.minimum(1,L[:,None]/_wv['length_m'])*np.sin(_wp))[:,:,None]
if HC.get('clump'):  # short-coat clumping: strands sharing a cell lean their tips toward the cell's mean strand, so the coat shows direction streaks instead of uniform velvet (evaluators 2026-12-02: 'uniform velvet/felt, no hair direction')
    _cs=HC['clump']['cell_m'];_key=np.floor(root/_cs).astype(np.int64);_,_ci=np.unique(_key,axis=0,return_inverse=True);_ci=_ci.ravel();_nc=np.bincount(_ci)
    _off=pts-pts[:,:1];_m=np.stack([np.stack([np.bincount(_ci,_off[:,k,j])/_nc for j in range(3)],1) for k in range(nseg)],1)
    _w=HC['clump']['pull']*(np.arange(nseg)/(nseg-1))**HC['clump'].get('power',1.0)
    pts=pts[:,:1]+_off*(1-_w)[None,:,None]+_m[_ci]*_w[None,:,None]
# --- vibrissae ---
WK=HC['whiskers'];_rng2=np.random.default_rng(11)
_mz=np.where((dom=='skull')&(V[:,0]>_nx-0.035)&(V[:,0]<_nx-0.008)&(np.abs(V[:,1])>0.006)&(V[:,2]<lipz+0.02)&(V[:,2]>lipz-0.004)&(flesh==0)&(N0[:,0]<HC.get('whisker_max_facing',2.0)))[0]  # optional: no whisker roots on the forward-facing nose front (default off; 0.5 removed most whiskers)
_br=np.where((eyerim<0.02)&(_de<COL['eyeball_radius_m']+0.012)&(V[:,2]>np.array([c_[2] for c_ in _ec]).mean()+0.006))[0]
wsel=np.r_[_rng2.choice(_mz,WK['muzzle_n'],replace=False),_rng2.choice(_br,WK['brow_n'],replace=False)]
wL=np.r_[np.full(WK['muzzle_n'],WK['muzzle_len_m']),np.full(WK['brow_n'],WK['brow_len_m'])]*(0.7+0.6*_rng2.random(len(wsel)))
wd=N0[wsel]*0.6+np.c_[np.full(len(wsel),0.6),np.zeros(len(wsel)),np.full(len(wsel),-0.1)]+_rng2.normal(0,0.25,(len(wsel),3));wd/=np.linalg.norm(wd,axis=1)[:,None]
wn=6;wp=np.zeros((len(wsel),wn,3))
for k in range(wn):
    t=k/(wn-1);wp[:,k]=V[wsel]+wd*(wL*t)[:,None]+np.array([0,0,-1.0])*(WK['droop']*wL*t*t)[:,None]
Mw=MV[wsel];Wp=np.einsum('nij,nkj->nki',Mw[:,:,:3],wp)+Mw[:,None,:,3]
bw=np.c_[1-u-v,u,v];Mr=MV[f[:,0]]*bw[:,0,None,None]+MV[f[:,1]]*bw[:,1,None,None]+MV[f[:,2]]*bw[:,2,None,None]  # barycentric blend of vertex affines (no per-vertex cells)
Pp=np.einsum('nij,nkj->nki',Mr[:,:,:3],pts)+Mr[:,None,:,3]
if HC.get('repose_normals',False):  # blended skinning tilts the posed skin away from the strand's carried normal at bent joints (stifle, flank fold): turn each strand about its root onto the posed skin normal (HAIRDIAG: those strands were 100% buried)
    _Np=vnormals(_Sp);_np=(_Np[f]*bw[:,:,None]).sum(1);_np/=np.linalg.norm(_np,axis=1)[:,None]
    _nc=np.einsum('nij,nj->ni',Mr[:,:,:3],nrm);_nc/=np.linalg.norm(_nc,axis=1)[:,None]
    _k=np.cross(_nc,_np);_s=np.linalg.norm(_k,axis=1);_c=np.einsum('ij,ij->i',_nc,_np);_k/=np.maximum(_s,1e-12)[:,None]
    _v=Pp-Pp[:,:1];_kv=np.einsum('nj,nkj->nk',_k,_v)
    Pp=Pp[:,:1]+_v*_c[:,None,None]+np.cross(_k[:,None,:],_v)*_s[:,None,None]+_k[:,None,:]*(_kv*(1-_c)[:,None])[:,:,None]
    print('REPOSE strands tilted >20 deg',int((_c<np.cos(np.radians(20))).sum()))
iswhite=rng.random(NH)<np.clip((wsoft[rv]-0.15)/0.5+HC.get('white_edge_noise',0.25)*rng.normal(0,1,NH),0,1)*(wsoft[rv]>0)  # white_edge_noise: per-strand jitter of the white/tan boundary, only at a boundary (2026-12-26: it turned 1.4 % of all other strands white too)
mel=np.where(iswhite,HC['white_melanin'],HC['melanin']*(1+HC['melanin_var']*rng.normal(0,1,NH))).clip(0,1)
if HC.get('white_melanin_var'):mel=np.where(iswhite,(HC['white_melanin']*(1+HC['white_melanin_var']*rng.normal(0,1,NH))).clip(0,1),mel)  # 2026-12-07 per-strand tone spread inside white patches (evaluators: 'no per-hair grain in the chest patch'); default off
if HC.get('white_patch'):mel=np.where(iswhite,(mel*(1+HC['white_patch']['amp']*pnoise(43,HC['white_patch']['iters'])[rv])).clip(0,1),mel)  # patch-scale tone variation inside white areas; default off
if HC.get('melanin_patch'):mel=np.where(iswhite,mel,(mel*(1+HC['melanin_patch']['amp']*pnoise(41,HC['melanin_patch']['iters'])[rv])).clip(0,1))  # patch-scale colour variation
# darker along the topline (dorsal strands), lighter underside: visual assumption
mel=np.where(iswhite,mel,(mel*(1+HC['dorsal_dark']*np.clip(nrm[:,2],0,1)*(rg!='head')-HC['ventral_light']*np.clip(-nrm[:,2],0,1)*np.where(rg=='head',HC.get('head_ventral_light_scale',1.0),1.0))).clip(0,1))
hcol=np.c_[mel,np.zeros(NH),np.zeros(NH)]
S=apply(MV,V)
if HC.get('settle'):  # golden full coat (2026-12-23): long hair falls in the posed patient, not in the standing rest pose. 'droop' bends hair toward the
    # rest-space ground, which is the ceiling for a dog on its back: belly and leg feathering stood up over the clipped field. Each strand is laid again from
    # its root: its own direction, bent toward the ground by 'gravity' (growing to the tip), kept outside the skin and above the table.
    from mathutils.bvhtree import BVHTree
    _st=HC['settle'];_bv=BVHTree.FromPolygons(S.tolist(),F.tolist());_near=_bv.find_nearest;_rs=np.random.default_rng(61);_pile=_rs.random(NH)*_st['pile'];_floor=S[:,2].min()+_rs.random(NH)*_st['table_pile_m']
    _gv=_st['gravity']*np.where(rg=='tail',_st['tail_share'],1.0);_Q=Pp.copy();_Ls=np.linalg.norm(np.diff(Pp,axis=1),axis=2)
    for k in range(1,nseg):
        _d=(Pp[:,k]-Pp[:,k-1])/np.maximum(_Ls[:,k-1],1e-9)[:,None];_d[:,2]-=_gv*k/(nseg-1)
        _d/=np.maximum(np.linalg.norm(_d,axis=1),1e-9)[:,None];_p=_Q[:,k-1]+_d*_Ls[:,k-1][:,None]
        _hit=[_near(q) for q in _p.tolist()];_c=np.array([h[0] for h in _hit]);_n=np.array([h[1] for h in _hit])
        _up=_pile*np.minimum(L,_st['pile_len_m'])*k/(nseg-1);_in=_up-np.einsum('ij,ij->i',_p-_c,_n);_p+=_n*np.clip(_in,np.where(_n[:,2]>0.3,np.minimum(_in+_st['crest_m'],0),0),_st['push_max_m'])[:,None]  # on upward-facing skin no point stands more than crest_m over that layer; lies on the coat below it: a random share of its length above the skin
        _p[:,2]=np.maximum(_p[:,2],np.minimum(_floor,_Q[:,0,2]));_d=_p-_Q[:,k-1];_Q[:,k]=_Q[:,k-1]+_d*(_Ls[:,k-1]/np.maximum(np.linalg.norm(_d,axis=1),1e-9))[:,None]
    print('SETTLE tip moved mm p50/p95',np.round(np.percentile(np.linalg.norm(_Q[:,-1]-Pp[:,-1],axis=1),[50,95])*1000,1),'tips under the skin',round(float(np.mean(_in>_st['push_max_m'])),4));Pp=_Q
if os.environ.get('HAIRDIAG'):  # how far each strand tip stands above the posed skin
    _Np=vnormals(S);_Sr=(S[f]*bw[:,:,None]).sum(1);_n=(_Np[f]*bw[:,:,None]).sum(1);_n/=np.linalg.norm(_n,axis=1)[:,None]
    _h=np.einsum('ij,ij->i',Pp[:,-1]-_Sr,_n);_hm=np.einsum('nkj,nj->nk',Pp-_Sr[:,None],_n).max(1)
    for nm_,m_ in (('all',np.ones(NH,bool)),('ventral',nrm[:,2]<-0.5),('dorsal',nrm[:,2]>0.5),('lateral',np.abs(nrm[:,2])<0.3),('periocular',(_de[rv]<COL['eyeball_radius_m']+0.016)&(eyerim[rv]<0.02)),('head_other',(rg=='head')&(_de[rv]>COL['eyeball_radius_m']+0.03)),('paw',np.isin(dom[rv],['finger_L','finger_R','toe_L','toe_R'])),('paw_dorsal',np.isin(dom[rv],['finger_L','finger_R','toe_L','toe_R'])&(nrm[:,2]>0.3))):
        print('HAIRDIAG',nm_,int(m_.sum()),'tip_mm_med',round(float(np.median(_h[m_]))*1000,2),'buried_frac',round(float((_hm[m_]<0.0003).mean()),3),'low_frac',round(float((_h[m_]<0.0008).mean()),3))
    for _d in ['finger_L','finger_R','toe_L','toe_R']:
        _m=dom==_d;print('FOOTDIAG',_d,'min_mm',round((S[_m,2].min()-S[:,2].min())*1000,1),'pad_min_mm',round((S[_m&pad,2].min()-S[:,2].min())*1000,1) if (_m&pad).any() else None,'claw_min_mm',round((S[_m&claw,2].min()-S[:,2].min())*1000,1) if (_m&claw).any() else None)
    np.save(os.path.join(OUT,'hairdiag.npy'),np.c_[_Sr,_h,_hm]);sys.exit(0)
# ---------- scene ----------
bpy.ops.wm.read_factory_settings(use_empty=True);sc=bpy.context.scene
gz=-min(S[:,2].min(),Pp[:,:,2].min()) if False else -S[:,2].min()
gz-=HC.get('ground_sink_m',0.0)*BODY_SCALE  # evaluators: paws hover on claw tips; let pads meet the floor (claws sink a few mm)
S[:,2]+=gz;Pp[:,:,2]+=gz
def lin(c):c=np.asarray(c)/255 if np.max(c)>1 else np.asarray(c);return tuple(np.where(c<=0.04045,c/12.92,((c+0.055)/1.055)**2.4))+(1,)
def mesh(name,Vp,Fp,mat):
    me=bpy.data.meshes.new(name);me.from_pydata(Vp.tolist(),[],Fp.tolist());me.update()
    for p in me.polygons:p.use_smooth=True
    me.materials.append(mat);ob=bpy.data.objects.new(name,me);sc.collection.objects.link(ob);return me,ob
# skin under the coat
ms=bpy.data.materials.new('skin');ms.use_nodes=True;nt=ms.node_tree;bs=nt.nodes['Principled BSDF']
af=nt.nodes.new('ShaderNodeAttribute');af.attribute_name='flesh';aw=nt.nodes.new('ShaderNodeAttribute');aw.attribute_name='white'
mw=nt.nodes.new('ShaderNodeMix');mw.data_type='RGBA';mw.inputs['A'].default_value=lin(COL['tan_dark']);mw.inputs['B'].default_value=lin(HC.get('white_skin_rgb',COL['white']));nt.links.new(aw.outputs['Fac'],mw.inputs['Factor'])
mf=nt.nodes.new('ShaderNodeMix');mf.data_type='RGBA';mf.inputs['B'].default_value=lin(COL['nose_flesh']);nt.links.new(mw.outputs[2],mf.inputs['A']);nt.links.new(af.outputs['Fac'],mf.inputs['Factor'])
al=nt.nodes.new('ShaderNodeAttribute');al.attribute_name='lip';ml=nt.nodes.new('ShaderNodeMix');ml.data_type='RGBA';ml.inputs['B'].default_value=lin(COL['lip_dark']);nt.links.new(mf.outputs[2],ml.inputs['A']);nt.links.new(al.outputs['Fac'],ml.inputs['Factor'])
ai=nt.nodes.new('ShaderNodeAttribute');ai.attribute_name='innerear';mi2=nt.nodes.new('ShaderNodeMix');mi2.data_type='RGBA';mi2.inputs['B'].default_value=lin(COL['inner_ear']);nt.links.new(ml.outputs[2],mi2.inputs['A']);nt.links.new(ai.outputs['Fac'],mi2.inputs['Factor'])
ad=nt.nodes.new('ShaderNodeAttribute');ad.attribute_name='dark';md=nt.nodes.new('ShaderNodeMix');md.data_type='RGBA';md.inputs['B'].default_value=lin(COL['dark_skin']);vn=nt.nodes.new('ShaderNodeTexWave');vn.wave_type='BANDS';vn.inputs['Scale'].default_value=90;vn.inputs['Distortion'].default_value=12;vn.inputs['Detail'].default_value=6
vr=nt.nodes.new('ShaderNodeMath');vr.operation='MULTIPLY';nt.links.new(vn.outputs['Fac'],vr.inputs[0]);nt.links.new(ai.outputs['Fac'],vr.inputs[1])
vm=nt.nodes.new('ShaderNodeMix');vm.data_type='RGBA';vm.blend_type='MULTIPLY';nt.links.new(vr.outputs[0],vm.inputs['Factor']);vm.inputs['B'].default_value=lin(COL['ear_vessel']);nt.links.new(mi2.outputs[2],vm.inputs['A'])
nt.links.new(vm.outputs[2],md.inputs['A']);nt.links.new(ad.outputs['Fac'],md.inputs['Factor'])
_sk=md
if HC.get('ventral_sparse',{}).get('skin_mix'):
    avs=nt.nodes.new('ShaderNodeAttribute');avs.attribute_name='ventralskin';mvs=nt.nodes.new('ShaderNodeMix');mvs.data_type='RGBA';mvs.inputs['B'].default_value=lin(HC['ventral_sparse']['skin_rgb']);nt.links.new(md.outputs[2],mvs.inputs['A']);nt.links.new(avs.outputs['Fac'],mvs.inputs['Factor']);_sk=mvs
nt.links.new(_sk.outputs[2],bs.inputs['Base Color'])
if HC.get('paw_skin_rgb'):  # skin between the toes seen through the coat read as dark ovals (SKINDEBUG): paw skin takes the coat's tan; mask excludes pads, claws and white toes
    apw=nt.nodes.new('ShaderNodeAttribute');apw.attribute_name='pawskin';mp=nt.nodes.new('ShaderNodeMix');mp.data_type='RGBA';mp.inputs['B'].default_value=lin(HC['paw_skin_rgb']);nt.links.new(_sk.outputs[2],mp.inputs['A']);nt.links.new(apw.outputs['Fac'],mp.inputs['Factor']);nt.links.new(mp.outputs[2],bs.inputs['Base Color'])
if os.environ.get('SKINDEBUG'):
    for l in list(nt.links):
        if l.to_socket==bs.inputs['Base Color']:nt.links.remove(l)
    bs.inputs['Base Color'].default_value=(0.5,0.5,0.5,1) if os.environ['SKINDEBUG']=='clay' else (0,1,0,1);bs.inputs['Roughness'].default_value=0.6  # clay: grey form check without coat
sw=nt.nodes.new('ShaderNodeMapRange');sw.inputs['To Min'].default_value=0.03;sw.inputs['To Max'].default_value=0.3;nt.links.new(ai.outputs['Fac'],sw.inputs['Value']);nt.links.new(sw.outputs[0],bs.inputs['Subsurface Weight'])  # SSS mainly on the inner ear
bs.inputs['Subsurface Radius'].default_value=(0.004,0.0015,0.0008)
# nose leather bumps + wetness
nz=nt.nodes.new('ShaderNodeTexVoronoi');nz.inputs['Scale'].default_value=HC.get('leather_cell_scale',450);bump=nt.nodes.new('ShaderNodeBump');bump.inputs['Strength'].default_value=1.0;bump.inputs['Distance'].default_value=HC.get('leather_bump_m',0.0006)
mb=nt.nodes.new('ShaderNodeMath');mb.operation='MULTIPLY';nt.links.new(nz.outputs['Distance'],mb.inputs[0]);nt.links.new(af.outputs['Fac'],mb.inputs[1]);nt.links.new(mb.outputs[0],bump.inputs['Height']);nt.links.new(bump.outputs[0],bs.inputs['Normal'])
rr=nt.nodes.new('ShaderNodeMapRange');rr.inputs['To Min'].default_value=0.6;rr.inputs['To Max'].default_value=HC.get('leather_roughness',0.28);nt.links.new(af.outputs['Fac'],rr.inputs['Value'])
re=nt.nodes.new('ShaderNodeMapRange');re.inputs['To Min'].default_value=0.0;re.inputs['To Max'].default_value=0.25;nt.links.new(ai.outputs['Fac'],re.inputs['Value'])
ra=nt.nodes.new('ShaderNodeMath');ra.operation='ADD';nt.links.new(rr.outputs[0],ra.inputs[0]);nt.links.new(re.outputs[0],ra.inputs[1]);nt.links.new(ra.outputs[0],bs.inputs['Roughness'])
if HC.get('leather_groove'):  # 2026-12-04 nose: polygonal plates separated by dark grooves, wet plate tops (evaluators: 'rubbery, clay-like nose'); values declared in hair json
    _lg=HC['leather_groove'];_ve=nt.nodes.new('ShaderNodeTexVoronoi');_tc=nt.nodes.new('ShaderNodeTexCoord');nt.links.new(_tc.outputs['Object'],_ve.inputs['Vector']);_ve.feature='DISTANCE_TO_EDGE';_ve.inputs['Scale'].default_value=_lg['scale'];_ve.inputs['Randomness'].default_value=_lg.get('randomness',1.0)
    if _lg.get('scale_var'):  # 2026-12-06 plates vary in size across the nose: low-frequency noise drives the Voronoi scale (evaluators: 'every plate the same size'); default off
        _sn=nt.nodes.new('ShaderNodeTexNoise');nt.links.new(_tc.outputs['Object'],_sn.inputs['Vector']);_sn.inputs['Scale'].default_value=_lg['var_noise_scale']
        _sv=nt.nodes.new('ShaderNodeMapRange');_sv.inputs['To Min'].default_value=_lg['scale']*(1-_lg['scale_var']);_sv.inputs['To Max'].default_value=_lg['scale']*(1+_lg['scale_var']);_sv.inputs['From Min'].default_value=0.3;_sv.inputs['From Max'].default_value=0.7
        nt.links.new(_sn.outputs['Fac'],_sv.inputs['Value']);nt.links.new(_sv.outputs[0],_ve.inputs['Scale'])
    _gm=nt.nodes.new('ShaderNodeMapRange');_gm.inputs['From Min'].default_value=0.0;_gm.inputs['From Max'].default_value=_lg['width'];_gm.inputs['To Min'].default_value=1.0;_gm.inputs['To Max'].default_value=0.0;nt.links.new(_ve.outputs['Distance'],_gm.inputs['Value'])
    if _lg.get('fine_ratio'):  # blend toward a finer Voronoi layer by the nosefine mask (no scale warping)
        _vf=nt.nodes.new('ShaderNodeTexVoronoi');_vf.feature='DISTANCE_TO_EDGE';_vf.inputs['Scale'].default_value=_lg['scale']*_lg['fine_ratio'];nt.links.new(_tc.outputs['Object'],_vf.inputs['Vector'])
        _an=nt.nodes.new('ShaderNodeAttribute');_an.attribute_name='nosefine';_mx=nt.nodes.new('ShaderNodeMix');_mx.data_type='FLOAT'
        nt.links.new(_ve.outputs['Distance'],_mx.inputs[2]);nt.links.new(_vf.outputs['Distance'],_mx.inputs[3]);nt.links.new(_an.outputs['Fac'],_mx.inputs[0]);nt.links.new(_mx.outputs[0],_gm.inputs['Value'])
    if _lg.get('profile')=='smooth':_gm.interpolation_type='SMOOTHSTEP'  # rounded cobble domes with soft shaded gaps instead of a thin dark line
    if _lg.get('width_var'):  # 2026-12-06 groove width varies along the net (evaluators: 'every groove the same width and darkness'): noise drives the groove width +/- width_var
        _wn=nt.nodes.new('ShaderNodeTexNoise');nt.links.new(_tc.outputs['Object'],_wn.inputs['Vector']);_wn.inputs['Scale'].default_value=_lg['width_noise_scale']
        _wr=nt.nodes.new('ShaderNodeMapRange');_wr.inputs['From Min'].default_value=0.3;_wr.inputs['From Max'].default_value=0.7;_wr.inputs['To Min'].default_value=_lg['width']*(1-_lg['width_var']);_wr.inputs['To Max'].default_value=_lg['width']*(1+_lg['width_var'])
        nt.links.new(_wn.outputs['Fac'],_wr.inputs['Value']);nt.links.new(_wr.outputs[0],_gm.inputs['From Max'])
    _gf=nt.nodes.new('ShaderNodeMath');_gf.operation='MULTIPLY';nt.links.new(_gm.outputs[0],_gf.inputs[0]);nt.links.new(af.outputs['Fac'],_gf.inputs[1])  # groove mask on the leather only
    if _lg.get('skip_dark'):  # 2026-12-06 no plates inside the nostril openings (smooth dark mucosa; evaluator: 'cobble texture runs into the nostril'); plate bump and groove fade out by the 'dark' mask
        _ad2=nt.nodes.new('ShaderNodeAttribute');_ad2.attribute_name='dark';_inv=nt.nodes.new('ShaderNodeMath');_inv.operation='SUBTRACT';_inv.inputs[0].default_value=1.0;nt.links.new(_ad2.outputs['Fac'],_inv.inputs[1])
        _gf2=nt.nodes.new('ShaderNodeMath');_gf2.operation='MULTIPLY';nt.links.new(_gf.outputs[0],_gf2.inputs[0]);nt.links.new(_inv.outputs[0],_gf2.inputs[1]);_gf=_gf2
    if _lg.get('fine_shallow'):  # grooves shallower and lighter where plates are fine (edge, nostrils): groove mask x (1 - k*nosefine)
        _an2=nt.nodes.new('ShaderNodeAttribute');_an2.attribute_name='nosefine';_fs=nt.nodes.new('ShaderNodeMath');_fs.operation='MULTIPLY_ADD';_fs.inputs[1].default_value=-_lg['fine_shallow'];_fs.inputs[2].default_value=1.0;nt.links.new(_an2.outputs['Fac'],_fs.inputs[0])
        _gf3=nt.nodes.new('ShaderNodeMath');_gf3.operation='MULTIPLY';nt.links.new(_gf.outputs[0],_gf3.inputs[0]);nt.links.new(_fs.outputs[0],_gf3.inputs[1]);_gf=_gf3
    _gb=nt.nodes.new('ShaderNodeBump');_gb.inputs['Strength'].default_value=1.0;_gb.inputs['Distance'].default_value=_lg['depth_m'];_gb.invert=True;nt.links.new(_gf.outputs[0],_gb.inputs['Height']);nt.links.new(bump.outputs[0],_gb.inputs['Normal']);nt.links.new(_gb.outputs[0],bs.inputs['Normal'])
    _bc=bs.inputs['Base Color'].links[0].from_socket;_dk=nt.nodes.new('ShaderNodeMix');_dk.data_type='RGBA';_dk.blend_type='MULTIPLY';_dk.inputs['B'].default_value=(1-_lg['dark'],)*3+(1,)
    nt.links.new(_gf.outputs[0],_dk.inputs['Factor']);nt.links.new(_bc,_dk.inputs['A']);nt.links.new(_dk.outputs[2],bs.inputs['Base Color'])
    _rg=nt.nodes.new('ShaderNodeMath');_rg.operation='MULTIPLY_ADD';_rg.inputs[1].default_value=_lg['rough_groove_add'];nt.links.new(_gf.outputs[0],_rg.inputs[0]);nt.links.new(ra.outputs[0],_rg.inputs[2]);nt.links.new(_rg.outputs[0],bs.inputs['Roughness'])
if HC.get('leather_wet'):  # thin wet film on the leather: clear coat on flesh only
    _cw=nt.nodes.new('ShaderNodeMath');_cw.operation='MULTIPLY';_cw.inputs[1].default_value=HC['leather_wet']['weight'];nt.links.new(af.outputs['Fac'],_cw.inputs[0]);nt.links.new(_cw.outputs[0],bs.inputs['Coat Weight'])
if HC.get('leather_rough_side'):  # 2026-12-06 wet sheen gathers on the upward-facing leather; sides and underside rougher (evaluators: 'glints spread evenly over the whole nose'); adds roughness*(1-up) on flesh only
    _gn=nt.nodes.new('ShaderNodeNewGeometry');_sz=nt.nodes.new('ShaderNodeSeparateXYZ');nt.links.new(_gn.outputs['Normal'],_sz.inputs[0])
    _rs=nt.nodes.new('ShaderNodeMapRange');_rs.inputs['From Min'].default_value=HC['leather_rough_side']['up_from'];_rs.inputs['From Max'].default_value=1.0;_rs.inputs['To Min'].default_value=HC['leather_rough_side']['add'];_rs.inputs['To Max'].default_value=0.0;nt.links.new(_sz.outputs['Z'],_rs.inputs['Value'])
    _rf=nt.nodes.new('ShaderNodeMath');_rf.operation='MULTIPLY';nt.links.new(_rs.outputs[0],_rf.inputs[0]);nt.links.new(af.outputs['Fac'],_rf.inputs[1])
    _rsum=nt.nodes.new('ShaderNodeMath');_rsum.operation='ADD';nt.links.new(bs.inputs['Roughness'].links[0].from_socket,_rsum.inputs[0]);nt.links.new(_rf.outputs[0],_rsum.inputs[1]);nt.links.new(_rsum.outputs[0],bs.inputs['Roughness'])
if HC.get('leather_spec') is not None:  # 2026-12-07 weaker base specular on the leather so point glints on the bumped plates fade and the smooth wet coat carries the sheen (evaluators: 'salt-like white points'); 0.5 = Principled default
    _sp=nt.nodes.new('ShaderNodeMapRange');_sp.inputs['To Min'].default_value=0.5;_sp.inputs['To Max'].default_value=HC['leather_spec'];nt.links.new(af.outputs['Fac'],_sp.inputs['Value']);nt.links.new(_sp.outputs[0],bs.inputs['Specular IOR Level'])
if HC.get('ear_canal'):  # 2026-12-05 inner ear: skin darkens toward the canal opening at the pinna base, plus faint vertical cartilage ridges (evaluators F51: 'uniform colour, no folds or canal shade'); values declared in hair json
    _ec=HC['ear_canal'];_bc=bs.inputs['Base Color'].links[0].from_socket;_ac=nt.nodes.new('ShaderNodeAttribute');_ac.attribute_name='earcanal'
    _mk=nt.nodes.new('ShaderNodeMath');_mk.operation='MULTIPLY';nt.links.new(_ac.outputs['Fac'],_mk.inputs[0]);_mk.inputs[1].default_value=_ec['dark']
    _mc=nt.nodes.new('ShaderNodeMix');_mc.data_type='RGBA';_mc.blend_type='MULTIPLY';_mc.inputs['B'].default_value=lin(_ec['rgb']);nt.links.new(_bc,_mc.inputs['A']);nt.links.new(_mk.outputs[0],_mc.inputs['Factor']);nt.links.new(_mc.outputs[2],bs.inputs['Base Color'])
    if _ec.get('ridge_depth_m'):
        _tc2=nt.nodes.new('ShaderNodeTexCoord');_wv=nt.nodes.new('ShaderNodeTexWave');_wv.wave_type='BANDS';_wv.bands_direction='Z';_wv.inputs['Scale'].default_value=_ec['ridge_scale'];_wv.inputs['Distortion'].default_value=_ec.get('ridge_distortion',4.0);nt.links.new(_tc2.outputs['Object'],_wv.inputs['Vector'])
        _ai2=nt.nodes.new('ShaderNodeAttribute');_ai2.attribute_name='innerear';_rm=nt.nodes.new('ShaderNodeMath');_rm.operation='MULTIPLY';nt.links.new(_wv.outputs['Fac'],_rm.inputs[0]);nt.links.new(_ai2.outputs['Fac'],_rm.inputs[1])
        _rb=nt.nodes.new('ShaderNodeBump');_rb.inputs['Distance'].default_value=_ec['ridge_depth_m'];nt.links.new(_rm.outputs[0],_rb.inputs['Height'])
        if bs.inputs['Normal'].links:nt.links.new(bs.inputs['Normal'].links[0].from_socket,_rb.inputs['Normal'])
        nt.links.new(_rb.outputs['Normal'],bs.inputs['Normal'])
# glossy coat sheen read through the short coat (evaluators p1-p3: 'no specular'); visual assumption, value in hair.json
bs.inputs['Coat Weight'].default_value=HC.get('skin_coat_weight',0.0);bs.inputs['Coat Roughness'].default_value=HC['leather_wet']['rough'] if HC.get('leather_wet') else HC.get('skin_coat_roughness',0.3)
me,ob=mesh('skin',S,F,ms)
if os.environ.get('NRMDEBUG'):  # debug only: skin shows its posed shading normal as colour (n*0.5+0.5), to see curvature kinks hidden by diffuse clay
    for _n_ in list(nt.nodes):
        if _n_.type!='OUTPUT_MATERIAL':nt.nodes.remove(_n_)
    _g=nt.nodes.new('ShaderNodeNewGeometry');_vm=nt.nodes.new('ShaderNodeVectorMath');_vm.operation='MULTIPLY_ADD';_vm.inputs[1].default_value=(0.5,0.5,0.5);_vm.inputs[2].default_value=(0.5,0.5,0.5)
    _e=nt.nodes.new('ShaderNodeEmission');nt.links.new(_g.outputs['Normal'],_vm.inputs[0]);nt.links.new(_vm.outputs[0],_e.inputs['Color']);nt.links.new(_e.outputs[0],nt.nodes['Material Output'].inputs['Surface'])

_lgf=HC.get('leather_groove',{});nosefine=np.zeros(len(V))
if _lgf.get('fine_ratio'):  # 2026-12-06 finer plates toward the leather edge and the nostrils (evaluators: 'same plate size and contrast everywhere'); 1 = fine
    _fl=_dil(flesh,HC.get('leather_dilate',0)).astype(float);nosefine=np.clip(np.maximum((1-smooth(_fl,_lgf['fine_edge_iters']))*_fl*_lgf['fine_edge_gain'],smooth(nostril,4)*_lgf['fine_nostril_gain']),0,1)
for k,vv in (('ventralskin',ventralskin),('nosefine',nosefine),('white',np.clip((wsoft-0.15)/0.5,0,1)),('flesh',_dil(flesh,HC.get('leather_dilate',0))),('lip',lip),('innerear',smooth(iew,2)),('earcanal',smooth(iew*_ss(1-(V[:,2]-HC.get('ear_base_z',0.74))/HC.get('ear_canal',{}).get('h_m',0.03)),2)),('pawskin',smooth((paw&~pad&~claw).astype(float)*(1-np.clip((wsoft-0.15)/0.5,0,1)),2)),('dark',np.clip(np.maximum.reduce([eyerim,claw.astype(float),pad.astype(float)*0.8,nostril,inner.astype(float)]),0,1))):
    at=me.attributes.new(k,'FLOAT','POINT');at.data.foreach_set('value',vv.astype(np.float32))
# eyes (user-approved eyeball primitive), wet cornea
em=bpy.data.materials.new('eye');em.use_nodes=True;en=em.node_tree;eb=en.nodes['Principled BSDF'];eb.inputs['Roughness'].default_value=0.02;eb.inputs['Coat Weight'].default_value=1.0;eb.inputs['Coat Roughness'].default_value=0.0
tc=en.nodes.new('ShaderNodeTexCoord');sp=en.nodes.new('ShaderNodeSeparateXYZ');en.links.new(tc.outputs['Object'],sp.inputs[0])
ln=en.nodes.new('ShaderNodeVectorMath');ln.operation='LENGTH';cx=en.nodes.new('ShaderNodeCombineXYZ');en.links.new(sp.outputs[0],cx.inputs[0]);en.links.new(sp.outputs[1],cx.inputs[1]);en.links.new(cx.outputs[0],ln.inputs[0])
r=COL['eyeball_radius_m']*BODY_SCALE;cr=en.nodes.new('ShaderNodeValToRGB');cr.color_ramp.interpolation='LINEAR'
pf=COL['pupil_frac'];stops=[(0.0,(0.004,0.003,0.002,1)),(pf,(0.004,0.003,0.002,1)),(pf+0.03,lin(COL['eye_amber_inner'])),(0.55,lin(COL['eye_amber'])),(0.8,lin(COL['eye_amber'])),(0.9,(0.08,0.04,0.015,1)),(1.0,(0.03,0.015,0.008,1))]
cr.color_ramp.elements[0].position=stops[0][0];cr.color_ramp.elements[0].color=stops[0][1];cr.color_ramp.elements[1].position=stops[-1][0];cr.color_ramp.elements[1].color=stops[-1][1]
for p_,c_ in stops[1:-1]:el=cr.color_ramp.elements.new(p_);el.color=c_
dv=en.nodes.new('ShaderNodeMath');dv.operation='DIVIDE';dv.inputs[1].default_value=r;en.links.new(ln.outputs['Value'],dv.inputs[0])
fz=en.nodes.new('ShaderNodeMath');fz.operation='GREATER_THAN';fz.inputs[1].default_value=0.0;en.links.new(sp.outputs[2],fz.inputs[0])
mx=en.nodes.new('ShaderNodeMix');mx.data_type='RGBA';mx.inputs['A'].default_value=(0.02,0.012,0.008,1);inz=en.nodes.new('ShaderNodeTexNoise');inz.inputs['Scale'].default_value=1800;inz.inputs['Detail'].default_value=8;en.links.new(tc.outputs['Object'],inz.inputs['Vector'])
imul=en.nodes.new('ShaderNodeMix');imul.data_type='RGBA';imul.blend_type='MULTIPLY';imul.inputs['Factor'].default_value=0.6;en.links.new(cr.outputs[0],imul.inputs['A']);en.links.new(inz.outputs['Color'],imul.inputs['B'])
en.links.new(imul.outputs[2],mx.inputs['B']);en.links.new(fz.outputs[0],mx.inputs['Factor'])
en.links.new(dv.outputs[0],cr.inputs['Fac']);en.links.new(mx.outputs[2],eb.inputs['Base Color'])
if os.environ.get('EYEDEBUG'):
    em2=en.nodes.new('ShaderNodeEmission');en.links.new(mx.outputs[2],em2.inputs[0]);em2.inputs[1].default_value=3;en.links.new(em2.outputs[0],en.nodes['Material Output'].inputs['Surface'])
import mathutils
eyes=[load_skin(ROOT+'assets/skins/%s.skn'%e) for e in ('m_Eye_L','m_Eye_R')];eyes=[(EYEX(e[0]),)+tuple(e[1:]) for e in eyes]
for i,e in enumerate(eyes):
    Me=vertex_affines(e[0],e[3]);c=apply(Me,e[0]).mean(0);c[2]+=gz
    Ev=apply(Me,e[0]);_w,_vec=np.linalg.eigh(np.cov((Ev-Ev.mean(0)).T));out=_vec[:,0]  # optic axis = normal of the extra-ocular muscle ring
    if np.dot(out,c-S[dom=='skull'].mean(0))<0:out=-out  # face away from the head centre  # gaze = socket opening normal from the posed skin;c=c-out*COL['eyeball_inset_m']
    if os.environ.get('NOEYEDEBUG'):continue  # debug only: no eyeball spheres, to test whether they shade the brow coat
    bpy.ops.mesh.primitive_uv_sphere_add(radius=r,location=tuple(c),segments=48,ring_count=24);eo=bpy.context.active_object;eo.data.materials.append(em)
    eo.rotation_euler=mathutils.Vector(out.tolist()).to_track_quat('Z','Y').to_euler()
    for p in eo.data.polygons:p.use_smooth=True
# hair curves
cv=bpy.data.hair_curves.new('coat');cv.add_curves([nseg]*NH)
cv.attributes['position'].data.foreach_set('vector',Pp.reshape(-1).astype(np.float32))
rad=np.tile(np.linspace(HC['radius_root_m'],HC['radius_tip_m'],nseg),NH).astype(np.float32)
if HC.get('length_spread') and HC.get('guard_frac'):rad=(rad.reshape(NH,nseg)*np.where(_gd,HC.get('guard_radius',1.0),1.0)[:,None]).ravel().astype(np.float32)  # guard hairs are coarser
if 'radius' not in cv.attributes:cv.attributes.new('radius','FLOAT','POINT')
cv.attributes['radius'].data.foreach_set('value',rad)
ca=cv.attributes.new('hcol','FLOAT_COLOR','CURVE');ca.data.foreach_set('color',np.c_[hcol,np.ones(NH)].reshape(-1).astype(np.float32))
mh=bpy.data.materials.new('hair');mh.use_nodes=True;hn=mh.node_tree;[hn.nodes.remove(x) for x in list(hn.nodes) if x.type!='OUTPUT_MATERIAL']
hb=hn.nodes.new('ShaderNodeBsdfHairPrincipled');hb.parametrization='MELANIN'
if HC.get('bsdf_model')=='HUANG':  # Huang far-field hair model: separate weight on the uncoloured primary reflection (evaluators: 'milky white velvet sheen'); elliptical fibres
    hb.model='HUANG';hb.inputs['Reflection'].default_value=HC['bsdf_reflection'];hb.inputs['Aspect Ratio'].default_value=HC.get('bsdf_aspect',0.85)
hat=hn.nodes.new('ShaderNodeAttribute');hat.attribute_name='hcol'
sx=hn.nodes.new('ShaderNodeSeparateColor');hn.links.new(hat.outputs['Color'],sx.inputs[0]);hn.links.new(sx.outputs[0],hb.inputs['Melanin']);hb.inputs['Melanin Redness'].default_value=HC['melanin_redness'];hb.inputs['Tint'].default_value=tuple(HC.get('hair_tint',[1,1,1]))+(1,);hb.inputs['Random Color'].default_value=HC['random_color']
hb.inputs['Roughness'].default_value=HC['bsdf_roughness'];[setattr(hb.inputs[k_],'default_value',v_) for k_,v_ in (('Radial Roughness',HC['bsdf_radial_roughness']),('Coat',HC['bsdf_coat'])) if k_ in hb.inputs]  # Chiang-only inputs
if 'Random Roughness' in hb.inputs:hb.inputs['Random Roughness'].default_value=HC.get('bsdf_random_roughness',0.0)  # per-strand roughness spread breaks broad highlight blobs into strand streaks (was inside the comment above until 2026-12-02, so never applied)
hn.links.new(hb.outputs[0],hn.nodes['Material Output'].inputs['Surface']);cv.materials.append(mh)
if os.environ.get('DIRDEBUG'):  # debug only: colour each strand by its posed root-to-tip direction (|x|,|y|,|z|) as emission, to map strand direction on screen
    _t=Pp[:,-1]-Pp[:,0];_t=np.abs(_t/np.linalg.norm(_t,axis=1)[:,None]);_ta=cv.attributes.new('tdir','FLOAT_COLOR','CURVE');_ta.data.foreach_set('color',np.c_[_t,np.ones(NH)].reshape(-1).astype(np.float32))
    _at=hn.nodes.new('ShaderNodeAttribute');_at.attribute_name='tdir';_em=hn.nodes.new('ShaderNodeEmission');hn.links.new(_at.outputs['Color'],_em.inputs['Color']);hn.links.new(_em.outputs[0],hn.nodes['Material Output'].inputs['Surface'])
ho=bpy.data.objects.new('coat',cv);sc.collection.objects.link(ho)
Wp[:,:,2]+=gz
wc=bpy.data.hair_curves.new('whiskers');wc.add_curves([wn]*len(wsel));wc.attributes['position'].data.foreach_set('vector',Wp.reshape(-1).astype(np.float32))
if 'radius' not in wc.attributes:wc.attributes.new('radius','FLOAT','POINT')
wc.attributes['radius'].data.foreach_set('value',np.tile(np.linspace(WK['radius_root_m'],WK['radius_tip_m'],wn),len(wsel)).astype(np.float32))
mwk=bpy.data.materials.new('whisker');mwk.use_nodes=True;wn_=mwk.node_tree;[wn_.nodes.remove(x) for x in list(wn_.nodes) if x.type!='OUTPUT_MATERIAL']
wb=wn_.nodes.new('ShaderNodeBsdfHairPrincipled');wb.parametrization='MELANIN';wb.inputs['Melanin'].default_value=WK['melanin'];wb.inputs['Roughness'].default_value=0.2;wn_.links.new(wb.outputs[0],wn_.nodes['Material Output'].inputs['Surface'])
wc.materials.append(mwk);sc.collection.objects.link(bpy.data.objects.new('whiskers',wc))
if os.environ.get('EXPORT'):  # 2026-12-07 issue #178: write the posed skin, eyes and coat for the Unity app, then stop (no render)
    import export_unity;export_unity.run(globals());sys.exit(0)
# ground + outdoor light
bpy.ops.mesh.primitive_plane_add(size=30,location=(0,0,0));gp=bpy.context.active_object
gmat=bpy.data.materials.new('ground');gmat.use_nodes=True;gn=gmat.node_tree;gb=gn.nodes['Principled BSDF']
gt=gn.nodes.new('ShaderNodeTexNoise');gt.inputs['Scale'].default_value=3;gt.inputs['Detail'].default_value=10
gr=gn.nodes.new('ShaderNodeValToRGB');gr.color_ramp.elements[0].color=lin(HC['ground_dark']);gr.color_ramp.elements[1].color=lin(HC['ground_light']);gn.links.new(gt.outputs['Fac'],gr.inputs['Fac']);gn.links.new(gr.outputs[0],gb.inputs['Base Color'])
gb.inputs['Roughness'].default_value=0.95;gbump=gn.nodes.new('ShaderNodeBump');gbump.inputs['Strength'].default_value=0.0;gn.links.new(gt.outputs['Fac'],gbump.inputs['Height']);gn.links.new(gbump.outputs[0],gb.inputs['Normal']);gp.data.materials.append(gmat)
w=bpy.data.worlds.new('w');sc.world=w;w.use_nodes=True;w.node_tree.nodes['Background'].inputs[0].default_value=lin(HC['studio_bg']);w.node_tree.nodes['Background'].inputs[1].default_value=HC['studio_ambient']
def area(name,loc,size,energy,col=(1,1,1)):
    Ld=bpy.data.lights.new(name,'AREA');Ld.energy=energy;Ld.size=size;Ld.color=col;o=bpy.data.objects.new(name,Ld);sc.collection.objects.link(o);o.location=loc
    d=np.array([0,0,0.4])-np.array(loc);o.rotation_euler=(math.atan2(math.hypot(d[0],d[1]),-d[2]),0,math.atan2(d[1],d[0])-math.pi/2)
for nm,lc,sz,en in HC['studio_lights']:area(nm,lc,sz,en)
# render
sc.render.engine='CYCLES';sc.cycles.device='GPU';pr=bpy.context.preferences.addons['cycles'].preferences;pr.compute_device_type='METAL';pr.get_devices()
for d in pr.devices:d.use=(d.type=='METAL')
sc.cycles_curves.shape=HC.get('curve_shape','THICK');sc.cycles_curves.subdivisions=3;sc.cycles.samples=SPP;sc.cycles.use_denoising=HC['denoise'];sc.render.resolution_x=1600;sc.render.resolution_y=1067;sc.render.image_settings.file_format='PNG'
sc.view_settings.view_transform='AgX';sc.view_settings.look='AgX - Medium High Contrast'
c=bpy.data.cameras.new('c');co=bpy.data.objects.new('c',c);sc.collection.objects.link(co);sc.camera=co
lo_,hi=S.min(0),S.max(0);ctr=(lo_+hi)/2
def look(cam,eye,tgt,lens):
    cam.location=tuple(eye);d=np.array(tgt)-np.array(eye);cam.rotation_euler=(math.atan2(math.hypot(d[0],d[1]),-d[2]),0,math.atan2(d[1],d[0])-math.pi/2);c.lens=lens
    c.dof.use_dof=True;c.dof.focus_distance=float(np.linalg.norm(d));c.dof.aperture_fstop=HC['fstop']
head=S[dom=='skull'].mean(0)
shots=P.get('shots',[['three_quarter',[1.1,-1.9,0.35],'body',55],['side',[0.0,-2.4,0.1],'body',55],['portrait',[0.75,-0.55,0.1],'head',85],['front',[2.2,-0.25,0.0],'body',70]])
for name,off,tg,lens in shots:
    t=ctr.copy() if tg=='body' else head.copy();
    if tg=='nose':t=S[(dom=='skull')&(V[:,0]>V[dom=='skull',0].max()-0.03)].mean(0)  # nose close-up: centre of the last 3 cm of the muzzle
    if tg=='body':t[2]=hi[2]*0.55
    if isinstance(tg,list):t=np.array([ctr[0]+tg[0],ctr[1]+tg[1],tg[2]])  # explicit target: body-centre x/y offset, absolute height (leg close-ups)
    look(co,t+np.array(off),t,lens)
    if P.get('focus_surface'):  # 2026-12-07 focus on the first skin point along the view ray (target point can sit inside the body: close-ups went soft)
        _e=t+np.array(off);_u=(t-_e)/np.linalg.norm(t-_e);_r=S-_e;_tt=_r@_u;_k=(_tt>0)&(np.linalg.norm(_r-_tt[:,None]*_u,axis=1)<0.01)
        if _k.any():c.dof.focus_distance=float(_tt[_k].min())
    sc.render.filepath=os.path.join(OUT,name+'.png');bpy.ops.render.render(write_still=True)
print('REAL done strands',NH,'bbox',lo_.round(3).tolist(),hi.round(3).tolist())
