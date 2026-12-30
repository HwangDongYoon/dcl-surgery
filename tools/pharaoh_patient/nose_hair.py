"""No hair on the nose leather. usage: blender -b --python nose_hair.py -- <PatientVisuals folder> nose_hair.json
nose_tidy.py took this hair away once, but nose_leather.py and nostril.py changed the leather's border and the nostrils after it, and a few pale strands
crossed the golden's nostrils again (N665). Strands rooted on skin of the leather's colour go, in all poses alike. No skin point and no texel changes.
Run it after those two. The lid hair stays at the end of the list."""
import bpy,sys,os,re,struct,json,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
def main(d,js):
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();M=json.loads(meta);assert 'nose_hair' not in M,'already done'
    b=open(os.path.join(d,'skin.bytes'),'rb').read();n,m=struct.unpack('<2i',b[:8]);S=np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float);T=np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3);X=S[:,:3]
    im=bpy.data.images.load(os.path.join(d,'skin_albedo.png'));W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)
    def load(p):
        q=open(p,'rb').read();c,s=struct.unpack('<2i',q[:8]);f=np.frombuffer(q,'<f4',-1,8);return f[:c*s*3].reshape(c,s,3),f[c*s*3:c*(s*3+3)].reshape(c,3),f[c*(s*3+3):]
    Q,_,_=load(os.path.join(d,'fibres.bytes'));mid=X[np.abs(X[:,0])<.03];tip=mid[mid[:,2].argmax()]
    F=T[np.linalg.norm(X[T].mean(1)-tip,axis=1)<J['near_m']+.02];tree=BVHTree.FromPolygons(X.tolist(),F.tolist());I=np.where(np.linalg.norm(Q[:,0]-tip,axis=1)<J['near_m'])[0]
    def tone(p):
        at,_,t,_=tree.find_nearest(p.tolist());V=S[F[t]];w=np.linalg.lstsq(np.r_[V[:,:3].T,[[1,1,1]]],np.r_[np.array(at),1],rcond=None)[0];u=w@V[:,6:8];return A[min(int(u[1]%1*H),H-1),min(int(u[0]%1*W),W-1),:3]*255
    L=np.array([tone(Q[i,0]) for i in I]);leather=np.array(M['nose_leather']['leather_srgb_after']);coat=np.median(L,0);v=coat-leather;assert np.linalg.norm(v)>20,'leather and coat have one colour'
    drop=np.zeros(len(Q),bool);drop[I[(L-leather)@v/(v@v)<J['toward_coat']]]=True
    for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
        fp=os.path.join(d,p+'fibres.bytes');q,c,r=load(fp);assert len(q)==len(Q),'poses differ in strands';nb=struct.pack('<2i',int((~drop).sum()),q.shape[1])+q[~drop].tobytes()+c[~drop].tobytes()+r.tobytes();open(fp,'wb').write(nb)
        if not p:h=hashlib.sha256(nb).hexdigest()
    meta=re.sub(r'("fibres\.bytes"\s*:\s*")[0-9a-f]{64}',r'\g<1>'+h,meta);got={'strands_out':int(drop.sum()),'leather_and_coat_srgb':[leather.round().tolist(),coat.round().tolist()]};print('NOSE HAIR',os.path.basename(d.rstrip('/')),got,'of',len(I))
    i=meta.rstrip().rindex('}');meta=meta[:i].rstrip()+',\n "nose_hair": '+json.dumps({'_src':'nose_hair.py '+os.path.basename(js)+': strands rooted on the nose leather, all poses',**got})+'\n}\n';json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if '--' in sys.argv:main(*sys.argv[sys.argv.index('--')+1:])
