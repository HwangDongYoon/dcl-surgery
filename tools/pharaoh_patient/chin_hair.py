"""Short hair on the bare front of the lip. usage: blender -b --factory-startup -P chin_hair.py -- <PatientVisuals folder> chin_hair.json
No strand grew on about 16 by 12 mm of the lip below the nose, so a smooth pink plate lay in the coat (N666). Short strands now grow there along the lay of the hair
beside it, and the skin under them takes the tone it has under that hair; the rim of the lip stays bare. All three poses get the same strands, moved with the head;
no skin point moves. They stand before the lid hair, which has to stay last. It runs once (`chin_hair` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import raster
from eye_lids import rd,load,save,lid_hair,unit,POSES
from nose_edge import cells,ss
def main(d,js):
    import bpy
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"chin_hair"' not in meta,'already done'
    S,T=rd(os.path.join(d,'skin.bytes'));X=S[:,:3];Q,C,rad=load(os.path.join(d,'fibres.bytes'));k=Q.shape[1];lid=lid_hair(d,Q);rg=np.random.default_rng(J['seed']);lo,hi=np.array(J['box_min_m']),np.array(J['box_max_m']);mid=(lo+hi)/2
    F=T[(np.linalg.norm(X[T].mean(1)-mid,axis=1)<.05)];ids,inv=np.unique(F,return_inverse=True);skin=BVHTree.FromPolygons(X[ids].tolist(),inv.reshape(-1,3).tolist())
    by=np.where((np.linalg.norm(Q[:len(Q)-lid,0]-mid,axis=1)<.03)&(Q[:len(Q)-lid,0,1]>lo[1]-.006))[0];K=KDTree(len(by))
    for i,p in enumerate(Q[by,0].tolist()):K.insert(p,i)
    K.balance();inside=lambda p:(p>lo).all(-1)&(p<hi).all(-1);open_=lambda p:skin.ray_cast((p+[0,.0003,0]).tolist(),(0,1,0),.05)[0] is None
    A3=X[F];area=np.linalg.norm(np.cross(A3[:,1]-A3[:,0],A3[:,2]-A3[:,0]),axis=1)/2;pick=inside(A3.mean(1));f=np.where(pick)[0];n=int(area[f].sum()*1e6*J['hair_per_mm2']);t=f[rg.choice(len(f),n,p=area[f]/area[f].sum())]
    b=rg.random((n,2));b=np.where(b.sum(1,keepdims=True)>1,1-b,b);w=np.stack([1-b.sum(1),b[:,0],b[:,1]],1);root=(A3[t]*w[...,None]).sum(1);nor=unit((S[F[t],3:6]*w[...,None]).sum(1));new,tint=[],[]
    way=unit(Q[by,-1]-Q[by,0]);size=np.linalg.norm(np.diff(Q[by],axis=1),axis=2).sum(1);u=np.linspace(0,1,k)
    for p,m in zip(root,nor):
        if K.find(p.tolist())[2]<J['bare_m'] or not open_(p):continue
        o=np.array([i for _,i,_ in K.find_n(p.tolist(),J['neighbours'])]);g=way[o].mean(0)+J['scatter']*rg.standard_normal(3);g=unit(g-(g@m)*m);side=np.cross(m,g)*J['bend']*rg.standard_normal();L=np.median(size[o])*rg.uniform(*J['length_share']);h=rg.uniform(*J['lift_m']);s=[p]
        for a in u[1:]:
            q=p+L*(a*g+a*a*side);c,cn,_,_=skin.find_nearest(q.tolist());cn=np.array(cn);cn=cn if cn@m>0 else m;s.append(np.array(c)+h*np.sin(a*np.pi*.6)*cn)
        new.append(s);tint.append(C[by[rg.choice(o)]])
    N=np.array(new);assert len(N)>200 and np.isfinite(N).all(),len(N);R=KDTree(len(N))
    for i,p in enumerate(N[:,0].tolist()):R.insert(p,i)
    R.balance();ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4);wide=J['tone_edge_m'];G=F[(X[F].mean(1)>lo-3*wide).all(1)&(X[F].mean(1)<hi+3*wide).all(1)];who,wt=raster(S[:,6:8],G,W,H);y,x=np.where(who>=0);p=(X[G[who[y,x]]]*wt[y,x][...,None]).sum(1)
    own=np.array([R.find(q)[2] for q in p.tolist()]);old=np.array([K.find(q)[2] for q in p.tolist()]);ref=A[y,x,:3][(old<.0005)&(own>.003)];assert len(ref)>50;ref=np.median(ref,0)
    on=(J['tone']*ss(1-own/wide)*ss((old-.0004)/.0012))[:,None];tone=1+J['tone_uneven']*(2*ss(cells(p/.0011,J['seed'])/.5)-1);A[y,x,:3]=np.clip(A[y,x,:3]*(1-on)+on*ref*tone[:,None],0,1)
    got={'strands':len(N),'texels':int((on>.3).sum()),'tone_srgb':(ref*255).round().tolist()};print('CHIN HAIR',got)
    head=ids[(np.abs(X[ids]-mid)<[.02,.015,.02]).all(1)]
    for q in POSES:
        sh=0
        if q:P,_=rd(os.path.join(d,q+'skin.bytes'));o=(P-S)[head][:,:3];sh=np.median(o,0);assert np.abs(o-sh).max()<.0005,'the head turned in '+q
        fp=os.path.join(d,q+'fibres.bytes');P,c_,r_=load(fp);i=len(P)-lid;save(fp,np.concatenate([P[:i],N+sh,P[i:]]),np.concatenate([c_[:i],np.array(tint),c_[i:]]),r_)
    im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
    for f_ in('skin_albedo.png','fibres.bytes'):meta,c=re.subn(r'("%s": ")\w+'%re.escape(f_),lambda m_:m_[1]+hashlib.sha256(open(os.path.join(d,f_),'rb').read()).hexdigest(),meta);assert c
    meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "chin_hair": '+json.dumps({'_src':'chin_hair.py '+os.path.basename(js)+': short hair on the bare front of the lip',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
