"""The inside of the mouth without coat. usage: blender -b --python mouth_lining.py -- <PatientVisuals folder> mouth_lining.json
At the corner of the golden's mouth the lips stand a little apart, and the surface behind them had the colour of the coat and hair on it: a pale oval that read as a badly
made eye (N559). Skin that sees little of the world from inside the mouth takes the colour of its lining and loses its hair, in all poses alike.
No point of the skin moves, so drapes, topology and wound stay. Run it once, before `eye_lids.py -- hair`, which keeps its strands at the end of the list."""
import bpy,sys,os,re,struct,json,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
def ramp(a,lo,hi):t=np.clip((hi-a)/(hi-lo),0,1);return t*t*(3-2*t)
def main(d,js):
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"mouth_lining"' not in meta,'already done'
    b=open(os.path.join(d,'skin.bytes'),'rb').read();n,m=struct.unpack('<2i',b[:8]);S=np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float);T=np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3);X=S[:,:3]
    mid=X[np.abs(X[:,0])<.03];tip=mid[mid[:,2].argmax()].copy();tip[0]=0;D=X-tip
    box=(-D[:,2]>J['behind_m'][0])&(-D[:,2]<J['behind_m'][1])&(np.abs(D[:,0])<J['half_width_m'])&(D[:,1]>J['height_m'][0])&(D[:,1]<J['height_m'][1])
    near=T[(np.linalg.norm(X[T].mean(1)-tip,axis=1)<.2)];tree=BVHTree.FromPolygons(X.tolist(),near.tolist())
    k=np.arange(J['rays'])+.5;z=1-2*k/J['rays'];a=k*2.399963;ball=np.c_[np.sqrt(1-z*z)*np.cos(a),np.sqrt(1-z*z)*np.sin(a),z]
    def free(p,nn):w=ball[ball@nn>.1];o=(p+nn*3e-4);return np.mean([tree.ray_cast(o.tolist(),r.tolist(),J['reach_m'])[0] is None for r in w])
    F=T[box[T].all(1)];ids=np.unique(F);nn=S[ids,3:6];op=np.ones(n);op[ids]=[free(p,q) for p,q in zip(X[ids],nn)]
    w=np.zeros(n);w[ids]=ramp(op[ids],*J['open_share']);F=T[w[T].max(1)>0]
    ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4);I=np.zeros((H,W))
    def paint(I,F,share,edge):  # the share of each texel, edge texels past the triangle
        for f,s in zip(F,share):
            U=S[f,6:8]*[W,H];lo=np.floor(U.min(0)-1).astype(int);hi=np.ceil(U.max(0)+1).astype(int);M=np.c_[U[1]-U[0],U[2]-U[0]]
            if abs(np.linalg.det(M))<1e-9 or (hi-lo).max()>200:continue
            gx,gy=[g.ravel() for g in np.meshgrid(np.arange(max(lo[0],0),min(hi[0],W)),np.arange(max(lo[1],0),min(hi[1],H)))];c=(np.c_[gx+.5,gy+.5]-U[0])@np.linalg.inv(M).T;c=np.c_[1-c.sum(1),c];ok=c.min(1)>-edge;I[gy[ok],gx[ok]]=np.maximum(I[gy[ok],gx[ok]],np.clip(c[ok],0,1)@s)
        return I
    paint(I,F,w[F],.6)
    # The cheek inside shares texels with the lip outside: what the outside uses keeps its colour.
    c=np.clip((S[:,6:8]*[W,H]).astype(int),0,[W-1,H-1]);on=I>0
    for a in(0,1):on=on|np.roll(on,4,a)|np.roll(on,-4,a)
    G=T[(w[T].min(1)<1)&on[c[:,1],c[:,0]][T].any(1)];I=np.minimum(I,1-paint(np.zeros((H,W)),G,1-w[G],.1))
    C=np.clip(I,0,1)[...,None];lum=A[...,:3].mean(2,keepdims=True);A[...,:3]=A[...,:3]*(1-C)+C*np.minimum(np.array(J['lining_srgb'])/255,np.maximum(lum*1.3,.08)*np.array([1.4,.8,.8]));im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
    area=np.linalg.norm(np.cross(X[F[:,1]]-X[F[:,0]],X[F[:,2]]-X[F[:,0]]),axis=1)/2;skin=BVHTree.FromPolygons(X.tolist(),F.tolist())
    def load(p):
        q=open(p,'rb').read();c,s=struct.unpack('<2i',q[:8]);f=np.frombuffer(q,'<f4',-1,8);return f[:c*s*3].reshape(c,s,3),f[c*s*3:c*(s*3+3)].reshape(c,3),f[c*(s*3+3):]
    Q,_,_=load(os.path.join(d,'fibres.bytes'));R=Q[:,0]-tip;cand=np.where((-R[:,2]>J['behind_m'][0]-.005)&(-R[:,2]<J['behind_m'][1]+.005)&(np.abs(R[:,0])<J['half_width_m']+.005)&(np.abs(R[:,1])<.05))[0];drop=np.zeros(len(Q),bool)
    for i in cand:
        at,_,t,_=skin.find_nearest(Q[i,0].tolist(),.0008)
        if at is not None and w[F[t]].mean()>.5:drop[i]=True
    hs={}
    for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
        fp=os.path.join(d,p+'fibres.bytes');q,c,r=load(fp);assert len(q)==len(Q),'poses differ in strands';nb=struct.pack('<2i',int((~drop).sum()),q.shape[1])+q[~drop].tobytes()+c[~drop].tobytes()+r.tobytes();open(fp,'wb').write(nb);hs[p]=hashlib.sha256(nb).hexdigest()
    for name,h in(('fibres.bytes',hs['']),('skin_albedo.png',hashlib.sha256(open(ip,'rb').read()).hexdigest())):meta,_=re.subn(r'("'+re.escape(name)+r'"\s*:\s*")[0-9a-f]{64}',r'\g<1>'+h,meta)
    got={'lining_mm2':round(float((area*w[F].mean(1)).sum()*1e6)),'strands_out':int(drop.sum())};print('MOUTH',os.path.basename(d.rstrip('/')),got,'texels',int((I>.5).sum()))
    i=meta.rstrip().rindex('}');meta=meta[:i].rstrip()+',\n "mouth_lining": '+json.dumps({'_src':'mouth_lining.py '+os.path.basename(js)+': skin_albedo.png and strands inside the mouth, all poses',**got})+'\n}\n';json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if '--' in sys.argv:main(*sys.argv[sys.argv.index('--')+1:])
