"""Hair on skin folds that lie inside out. usage: blender -b --python fold_hair.py -- <PatientVisuals folder> fold_f1.json
In the tied pose the skin in front of each shoulder folds over itself, and a strip of it shows its inner side. The coat was grown on the outer side, so the
strip was bare: light broken lines on the chest, seen from the head end (2026-12-26). This grows hair on the side that shows: direction and colour
of the coat beside the strip, but short: long hair fanned out from the fold as a dark bunch. Beside a long coat it is a share of that coat: 8 mm stubs stood in the golden's 48 mm armpit coat like straw. The same strands move with their skin triangle in the ultrasound poses (the app swaps those meshes, so counts must agree).
Strands go in front of the lid hair of eye_lids.py, which must stay last. A second run replaces the strands of the first (count in export.json)."""
import sys,os,re,json,struct,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12)
def rd(p):
    b=open(p,'rb').read();n,m=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float),np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3)
def load(p):
    b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);f=np.frombuffer(b,'<f4',-1,8);return f[:n*k*3].reshape(n,k,3),f[n*k*3:n*(k*3+3)].reshape(n,3),f[n*(k*3+3):]
meta=open(os.path.join(d,'export.json'),encoding='utf-8').read();M=json.loads(meta);old=M.get('fold_hair',{}).get('strands',0)
V,VT=rd(os.path.join(d,'eyes.bytes'));S,T=rd(os.path.join(d,'skin.bytes'));X=S[:,:3];tree=BVHTree.FromPolygons(X.tolist(),T.tolist());Q,C,rad=load(os.path.join(d,'fibres.bytes'));k=Q.shape[1]
shell=BVHTree.FromPolygons(V[:,:3].tolist(),VT.tolist());lids=0
while shell.find_nearest(Q[len(Q)-1-lids,0].tolist())[3]<1e-6:lids+=1
end=len(Q)-lids;Q,C=np.concatenate([Q[:end-old],Q[end:]]),np.concatenate([C[:end-old],C[end:]]);own=len(Q)-lids
c=X[T].mean(1);cr=np.cross(X[T[:,1]]-X[T[:,0]],X[T[:,2]]-X[T[:,0]]);area=np.linalg.norm(cr,axis=1)/2;g=unit(cr);g*=np.sign((g*S[T,3:6].mean(1)).sum(1).mean())
seen=np.zeros(len(T),bool);views=unit(np.array(J['views'],float))
for v in views:
    for i in np.where((g@v<-J['turned_cos'])&(area>1e-10)&~seen)[0]:seen[i]=tree.ray_cast((c[i]+v*2e-5).tolist(),v.tolist())[0] is None
# connected strips, joined by position (the export splits vertices at texture seams)
P=np.unique(np.round(X*1e6).astype(np.int64),axis=0,return_inverse=True)[1].ravel();I=np.where(seen)[0];lab=np.arange(len(I));at={}
def top(a):
    while lab[a]!=a:lab[a]=lab[lab[a]];a=lab[a]
    return a
for a,i in enumerate(I):
    for p in P[T[i]]:
        if p in at:lab[top(a)]=top(at[p])
        else:at[p]=a
lab=np.array([top(a) for a in range(len(I))]);size=np.bincount(lab,area[I],len(I));rg=np.random.default_rng(436);nq,nc,tri,bar=[],[],[],[]
root=Q[:own,0];lay_=unit((Q[:own,-1]-Q[:own,0]).astype(float));length=np.linalg.norm(np.diff(Q[:own].astype(float),axis=1),axis=2).sum(1)
for s in np.unique(lab):
    if size[s]<J['strip_from_m2']:continue
    t=I[lab==s];m=c[t].mean(0);r=J['beside_m'];near=np.where(np.linalg.norm(root-m,axis=1)<.1)[0]
    ds=np.min(np.linalg.norm(root[near][:,None]-c[t][None],axis=2),axis=1);near=near[ds<r]
    dist=np.full(len(T),9.);q=np.where(np.linalg.norm(c-m,axis=1)<.1)[0];dist[q]=np.min(np.linalg.norm(c[q][:,None]-c[t][None],axis=2),axis=1);dens=len(near)/area[(dist<r)&~seen].sum()
    if dens<J['coat_from_per_m2']:continue  # no coat beside it (anus, lips)
    want=int(round(size[s]*dens*J['dense']));e=rg.choice(len(t),want,p=area[t]/size[s]);h=np.sort(rg.random((want,2)),1);h=np.stack([h[:,0],h[:,1]-h[:,0],1-h[:,1]],1);n0=len(nq)
    for a,w in zip(t[e],h):
        x=w@X[T[a]];n=-g[a];by=near[np.argsort(np.linalg.norm(root[near]-x,axis=1))[:J['neighbours']]];D=lay_[by];lead=D[np.argmax((D@D.T).sum(1))];same=D@lead>.5;L=unit(D[same].mean(0));L=unit(L-(L@n)*n)
        L=unit(L+J['uneven']*rg.uniform(-1,1)*np.cross(n,L));j=rg.choice(by[same]);hl=min(length[j],max(J['max_m'],J['of_coat']*length[j]))*rg.uniform(J['short'],1);f=np.arange(k)/(k-1);y=x+n*2e-5+hl*(f[:,None]*L+J['rise']*(f*f)[:,None]*n)
        for b in range(1,k):  # stay on the skin that lies over the fold
            hit=tree.ray_cast((y[b]+n*J['over_m']).tolist(),(-n).tolist(),J['over_m'])[0]
            if hit is not None:y[b]=np.array(hit)+n*J['rise']*hl*f[b]**2+n*1e-4
        if np.linalg.norm(np.diff(y,axis=0),axis=1).sum()>1.5*hl:continue
        nq.append(y);nc.append(C[j]);tri.append(a);bar.append(w)
    print('FOLD at',m.round(3),'mm2',round(size[s]*1e6),'coat per mm2',round(dens*1e-6,2),'strands',len(nq)-n0,'of',want)
nq=np.array(nq);nc=np.array(nc,'<f4');tri=np.array(tri);bar=np.array(bar)
def frame(Y):
    A=Y[T[tri]];u=unit(A[:,1]-A[:,0]);n=unit(np.cross(A[:,1]-A[:,0],A[:,2]-A[:,0]));return np.stack([u,np.cross(n,u),n],1),(A*bar[:,:,None]).sum(1)
F0,x0=frame(X);rel=np.einsum('nij,nkj->nki',F0,nq-x0[:,None])
for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    W,_=rd(os.path.join(d,p+'skin.bytes'));F,x=frame(W[:,:3]);y=np.einsum('nij,nki->nkj',F,rel)+x[:,None];q,cc,r=load(os.path.join(d,p+'fibres.bytes'));e=len(q)-lids;assert len(q)==own+old+lids,'poses differ in strands'
    q=np.concatenate([q[:e-old],y,q[e:]]);cc=np.concatenate([cc[:e-old],nc,cc[e:]]);b=struct.pack('<2i',len(q),k)+q.astype('<f4').tobytes()+cc.astype('<f4').tobytes()+r.tobytes();open(os.path.join(d,p+'fibres.bytes'),'wb').write(b);print('FOLD',p or 'tied','strands in all',len(q),'replaced',old)
    if not p:sha=hashlib.sha256(b).hexdigest()
note='"fold_hair": '+json.dumps({'_src':'fold_hair.py '+os.path.basename(js)+': hair on inside-out skin folds, fibres.bytes of all three poses','strands':len(nq)})
meta=re.sub(r'("fibres.bytes": ")\w+',lambda m_:m_[1]+sha,meta);meta=re.sub(r'"fold_hair": \{[^}]*\}',lambda m_:note,meta) if 'fold_hair' in M else re.sub(r'\s*\}\s*$',lambda m_:',\n '+note+'\n}\n',meta);json.loads(meta);open(os.path.join(d,'export.json'),'w',encoding='utf-8').write(meta)
