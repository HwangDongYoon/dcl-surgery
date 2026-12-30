"""Hair where the coat parts and shows bare skin. usage: blender -b --python bare_hair.py -- <PatientVisuals folder> bare_hair.json
For the golden only: the Pharaoh's coat has no such parting. In the tied pose the coat parts along the lip between neck and chest: a bright line of bare skin, seen from the head end (2026-12-27).
fold_hair.py does not reach it, because this skin is not inside out. This looks at the patient from J['views'], finds skin that no strand covers, and
grows short hair of the coat's colour there, half of it against the coat. The strands come first in fibres.bytes of all three poses and move with their
skin triangle. No skin point moves. It runs once per `entry` in export.json (bare_hair if none is given).
toe_hair.json (N972): the same for the backs of the golden's paws, where the toes were smooth and bald round the claws."""
import sys,os,re,json,struct,hashlib,numpy as np
from mathutils.kdtree import KDTree
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12);rg=np.random.default_rng(1227)
def rd(p):
    b=open(p,'rb').read();n,m=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float),np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3)
def load(p):
    b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);f=np.frombuffer(b,'<f4',-1,8);return f[:n*k*3].reshape(n,k,3),f[n*k*3:n*(k*3+3)].reshape(n,3),f[n*(k*3+3):]
mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();entry=J.get('entry','bare_hair');assert '"%s"'%entry not in meta,'the hair is already there'
S,T=rd(os.path.join(d,'skin.bytes'));X=S[:,:3];Q,C,_=load(os.path.join(d,'fibres.bytes'));k=Q.shape[1];c=X[T].mean(1);cr=np.cross(X[T[:,1]]-X[T[:,0]],X[T[:,2]]-X[T[:,0]]);area=np.linalg.norm(cr,axis=1)/2
g=unit(cr);g*=np.sign((g*S[T,3:6].mean(1)).sum(1).mean());z0,z1=J['z_m'];part=(c[:,2]>z0)&(c[:,2]<z1)&(c[:,1]>J['y_from_m']);t=np.where((c[:,2]>z0-.05)&(c[:,2]<z1+.15))[0];px=J['pixel_m']
near=(Q[:,0,2]>z0-.05)&(Q[:,0,2]<z1+.05);F=Q[near].astype(float);bare=np.zeros(len(T),bool);step=[(i,j) for i in np.linspace(0,1,9) for j in np.linspace(0,1,9) if i+j<1.001]
def box(a,r):  # mean over a (2r+1) square
    a=np.pad(a.astype(float),((r+1,r),(r+1,r))).cumsum(0).cumsum(1);n=2*r+1;return (a[n:,n:]-a[:-n,n:]-a[n:,:-n]+a[:-n,:-n])
for w in unit(np.array(J['views'],float)):
    u=unit(np.cross([0,1,0],w));B=np.stack([u,np.cross(w,u),w],1);A=X[T[t]]@B;o=A.reshape(-1,3).min(0)[:2];W,H=np.ceil((A.reshape(-1,3).max(0)[:2]-o)/px).astype(int)+1;z=np.full(W*H,-9.);who=np.full(W*H,-1);cov=np.zeros(W*H,bool)
    for i,j in step:
        p=A[:,0]*(1-i-j)+A[:,1]*i+A[:,2]*j;a=((p[:,:2]-o)/px).astype(int);q=a[:,1]*W+a[:,0];r=np.argsort(p[:,2]);r=r[p[r,2]>=z[q[r]]];z[q[r]]=p[r,2];who[q[r]]=t[r]
    f=F@B
    for a in range(k-1):
        for h in np.linspace(0,1,16,endpoint=False):
            p=f[:,a]*(1-h)+f[:,a+1]*h;e=((p[:,:2]-o)/px).astype(int);ok=(e>=0).all(1)&(e[:,0]<W)&(e[:,1]<H);q=e[ok,1]*W+e[ok,0];cov[q[p[ok,2]>z[q]-.0003]]=True
    r=int(round(J['share_m']/px));seen=(who>=0).reshape(H,W);open_=seen&~cov.reshape(H,W);share=box(open_,r)/np.maximum(box(seen,r),1);hit=np.unique(who.reshape(H,W)[seen&(share>J['bare_share'])]);bare[hit]=True;print('BARE view',w.round(2),'triangles',len(hit),'share of bare pixels',round(open_.sum()/seen.sum(),4))
if 'paws' in J:  # the backs of the paws: no hair on claws (last points of the skin), dark leather or the side of the sole (N972)
    import bpy
    K=J['paws'];im=bpy.data.images.load(os.path.join(d,'skin_albedo.png'));W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4);uv=(S[T,6:8].mean(1)*[W,H]).astype(int);tone=A[np.clip(uv[:,1],0,H-1),np.clip(uv[:,0],0,W-1),:3].mean(1);back=np.zeros(len(T),bool)
    for s in json.load(open(os.path.join(os.path.dirname(os.path.abspath(js)),'paw_form.json')))['soles'][K['who']].values():
        L=(c-np.array(s['mid']))@np.array([s['across'],s['toward_toes'],s['out']],float).T;back|=(np.linalg.norm(L,axis=1)<K['reach_m'])&(L[:,2]<K['back_m'])
    part&=back&(tone>K['leather'])&(T<len(X)-K['claw_points']).all(1)
bare&=part;e=np.where(bare)[0];want=int(round(area[e].sum()*J['hair_per_m2']));root=Q[:,0].astype(float);lay=unit((Q[:,-1]-Q[:,0]).astype(float));length=np.linalg.norm(np.diff(Q.astype(float),axis=1),axis=2).sum(1);idx=np.where(near)[0];nq,nc,tri,bar=[],[],[],[]
kd=KDTree(len(idx))
for i,j in enumerate(idx):kd.insert(root[j],i)
kd.balance();b=np.sort(rg.random((want,2)),1);b=np.stack([b[:,0],b[:,1]-b[:,0],1-b[:,1]],1);far=0
for a,w in zip(rg.choice(e,want,p=area[e]/area[e].sum()) if len(e) else [],b):
    x=w@X[T[a]];n=g[a];by=kd.find_n(x.tolist(),J['neighbours']);q=np.array([h[1] for h in by])
    if J['neighbours']/(np.pi*by[-1][2]**2)<J['coat_from_per_m2']:far+=1;continue  # no coat beside it
    q=idx[q];q=q[(g[a]*lay[q]).sum(1)>-.7];L=unit(lay[q].sum(0));L=unit(L-(L@n)*n)*(-1 if rg.random()<J['against'] else 1);L=unit(L+J['uneven']*rg.uniform(-1,1)*np.cross(n,L));j=rg.choice(q)
    hl=min(J['max_m'],J['of_coat']*length[j])*rg.uniform(J['short'],1);s=np.arange(k)/(k-1);nq.append(x+n*2e-5+hl*(s[:,None]*L+J['rise']*(s*s)[:,None]*n));nc.append(C[j]);tri.append(a);bar.append(w)
print('BARE triangles',len(e),'mm2',round(area[e].sum()*1e6,1),'strands',len(nq),'without coat',far)
if not nq:sys.exit(0)
if 'clear_m' in J:  # a straight hair ran through the rounded toe and came out again as chips: every point past the root stays this far outside
    from mathutils.bvhtree import BVHTree
    tree=BVHTree.FromPolygons(X.tolist(),T.tolist());low=0
    for h in nq:
        for i in range(1,k):
            at,_,f,_=tree.find_nearest(h[i].tolist());up=J['clear_m']-(h[i]-np.array(at))@g[f]
            if up>0:h[i]+=up*g[f];low+=1
    print('BARE points lifted out',low,'of',len(nq)*(k-1))
nq=np.array(nq);nc=np.array(nc,'<f4');tri=np.array(tri);bar=np.array(bar)
def frame(Y):
    A=Y[T[tri]];u=unit(A[:,1]-A[:,0]);n=unit(np.cross(A[:,1]-A[:,0],A[:,2]-A[:,0]));return np.stack([u,np.cross(n,u),n],1),(A*bar[:,:,None]).sum(1)
F0,x0=frame(X);rel=np.einsum('nij,nkj->nki',F0,nq-x0[:,None])
for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    Y,t2=rd(os.path.join(d,p+'skin.bytes'));assert (t2==T).all();G,x=frame(Y[:,:3]);y=np.einsum('nij,nki->nkj',G,rel)+x[:,None];q,cc,r=load(os.path.join(d,p+'fibres.bytes'));assert len(q)==len(Q) or 'paws' in J,'poses differ in strands'  # the new hair stands on skin triangles, which are the same in all poses
    q=np.concatenate([y,q]);cc=np.concatenate([nc,cc]);b=struct.pack('<2i',len(q),k)+q.astype('<f4').tobytes()+cc.astype('<f4').tobytes()+r.tobytes();open(os.path.join(d,p+'fibres.bytes'),'wb').write(b)
    if not p:meta,m=re.subn(r'("fibres.bytes": ")\w+',lambda m_:m_[1]+hashlib.sha256(b).hexdigest(),meta);assert m
note='"%s": '%entry+json.dumps({'_src':'bare_hair.py '+os.path.basename(js)+': hair where the coat parts and shows bare skin, first in fibres.bytes of all three poses','strands':len(nq)})
meta=re.sub(r'\s*\}\s*$',lambda m_:',\n '+note+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
