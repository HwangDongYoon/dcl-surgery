"""Open skin that the pose folded over itself. usage: python3 skin_unfold.py <PatientVisuals folder> skin_unfold.json [--dry]   (needs numpy only)
Where the tied limbs crumple the skin (behind the sheath, groin, armpit) some faces lie upside down on their neighbours. They are lit from the wrong side and
stood there as jagged black cracks (N834, N835, 2026-12-29: 59 % of the dark pixels there lie on such faces, 2 % elsewhere; shadows, hair and stubble ruled out).
The points of a fold and a few millimetres round it are relaxed toward their neighbours, as a stretched skin would lie, and no point goes further than
most_m: without that limit the deep fold of the armpit was pulled out by 25 mm. A few faces deep in a fold stay turned (printed). A normal
stays where it still fits the skin (it was smooth over the fold already; made anew everywhere, a ledge showed beside the sheath) and is made anew elsewhere. The hair goes with its root. Everything else, uv and triangles stay. Each pose by itself. Skin moves: write the start-up caches again."""
import sys,os,re,json,struct,hashlib,numpy as np
d,js=sys.argv[1:3];dry='--dry' in sys.argv;J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert dry or '"skin_unfold"' not in meta,'the skin is already unfolded'
unit=lambda X:X/(np.linalg.norm(X,axis=-1,keepdims=True)+1e-30);got={}
for pose in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    f=os.path.join(d,pose+'skin.bytes')
    if not os.path.exists(f):continue
    b=open(f,'rb').read();n,ni=struct.unpack('<2i',b[:8]);assert len(b)==8+n*32+ni*4
    v=np.frombuffer(b,'<f4',n*8,8).reshape(n,8).copy();t=np.frombuffer(b,'<i4',ni,8+n*32).reshape(-1,3)
    _,first,inv=np.unique(np.round(v[:,:3]*1e6).astype(np.int64),axis=0,return_index=True,return_inverse=True);inv=inv.ravel()  # one point per place: uv seams split it
    P=v[first,:3].astype(float);N0=np.zeros_like(P);np.add.at(N0,inv,v[:,3:6].astype(float));N0=unit(N0);m=len(P)
    box=(np.abs(P[:,0])<J['x_m'])&(P[:,2]>J['z_m'][0])&(P[:,2]<J['z_m'][1]);T=inv[t];T=T[box[T].all(1)];T=T[(T[:,0]!=T[:,1])&(T[:,1]!=T[:,2])&(T[:,2]!=T[:,0])]
    use=np.unique(T);new=np.full(m,-1);new[use]=np.arange(len(use));T=new[T];p=P[use];k=len(use)
    E=np.concatenate([T[:,[0,1]],T[:,[1,2]],T[:,[2,0]]]);E=np.unique(np.sort(E,1),axis=0);rim=np.zeros(k,bool);u,c=np.unique(np.sort(np.concatenate([T[:,[0,1]],T[:,[1,2]],T[:,[2,0]]]),1),axis=0,return_counts=True);rim[u[c==1].ravel()]=True
    E=np.concatenate([E,E[:,::-1]]);deg=np.maximum(np.bincount(E[:,0],minlength=k),1)[:,None];mean=lambda X:np.stack([np.bincount(E[:,0],X[E[:,1],a],k) for a in range(X.shape[1])],1)/deg
    edge=np.median(np.linalg.norm(p[E[:,0]]-p[E[:,1]],axis=1));wide=lambda w:max(1,int(round((w/edge)**2)))  # passes of averaging that reach w
    face=lambda q:np.cross(q[T[:,1]]-q[T[:,0]],q[T[:,2]]-q[T[:,0]])
    def folded(q):
        g=face(q);S=np.zeros((k,3));[np.add.at(S,T[:,a],g) for a in range(3)];S=unit(S)
        for _ in range(wide(J['around_m'])):S=.5*S+.5*mean(S)
        return (unit(g)*unit(S[T].mean(1))).sum(1)<np.cos(np.radians(J['fold_deg']))
    q=p.copy();bad=folded(q);before=int(bad.sum());touched=np.zeros(k,bool);rounds=0
    while bad.any() and rounds<J['rounds']:
        rounds+=1;w=np.zeros((k,1));w[np.unique(T[bad])]=1;ring=max(1,int(np.ceil(J['give_m']*(1+.5*(rounds-1))/edge)))
        for s in range(ring):w=np.maximum(w,np.stack([np.maximum.reduceat(w[E[np.argsort(E[:,0],kind='stable'),1],0],np.r_[0,np.cumsum(np.bincount(E[:,0],minlength=k))[:-1]])],1)-1/ring)
        w=np.clip(w*2,0,1);w[rim]=0;touched|=w[:,0]>0
        for _ in range(J['passes']):
            q=q+w*.5*(mean(q)-q);D=q-p;l=np.linalg.norm(D,axis=1,keepdims=True);q=p+D*np.minimum(1,J['most_m']/np.maximum(l,1e-12))
        bad=folded(q)
    move=q-p;far=np.linalg.norm(move,axis=1);assert far.max()<J['most_m']+1e-6,f'{pose or "tied"}: a point moves {far.max()*1e3:.1f} mm'
    g=face(q);S=np.zeros((k,3));[np.add.at(S,T[:,a],g) for a in range(3)];S=unit(S)
    for _ in range(2):S=unit(.5*S+.5*mean(S))
    lo,hi=np.cos(np.radians(J['keep_deg'][::-1]));own=np.clip(((N0[use]*S).sum(1)-lo)/(hi-lo),0,1)[:,None]  # 1: the direction it had is kept
    D=np.zeros((m,3));D[use]=move;NN=N0.copy();NN[use]=unit(N0[use]*own+S*(1-own));on=(np.linalg.norm(D,axis=1)>1e-6)[inv]
    v[on,:3]+=D[inv][on].astype('<f4');turn=on&(np.linalg.norm(NN-N0,axis=1)>1e-3)[inv];v[turn,3:6]=NN[inv][turn].astype('<f4');assert np.isfinite(v).all()
    ff=os.path.join(d,pose+'fibres.bytes');fb=open(ff,'rb').read();ns,np_=struct.unpack('<2i',fb[:8]);a=np.frombuffer(fb,'<f4',-1,8).copy();H=a[:ns*np_*3].reshape(ns,np_,3)
    # Hair moves with the nearest moved skin point, looked up in cells of give_m.
    M=np.where(far>1e-6)[0];cell=J['give_m'];hairs=0
    if len(M):
        from collections import defaultdict
        where=defaultdict(list);[where[tuple(c)].append(i) for c,i in zip(np.floor(p[M]/cell).astype(int),M)];lo,hi=p[M].min(0)-cell,p[M].max(0)+cell
        for i in np.where(((H[:,0]>lo)&(H[:,0]<hi)).all(1))[0]:
            c=np.floor(H[i,0]/cell).astype(int);near=[j for x in(-1,0,1) for y in(-1,0,1) for z in(-1,0,1) for j in where.get((c[0]+x,c[1]+y,c[2]+z),())]
            if not near:continue
            near=np.array(near);r=np.linalg.norm(p[near]-H[i,0],axis=1);j=r.argmin()
            if r[j]<2*edge:H[i]+=move[near[j]].astype('<f4');hairs+=1
    got[pose or 'tied']={'folded_before':before,'folded_after':int(bad.sum()),'rounds':rounds,'points_moved':int((far>1e-6).sum()),'moved_mm_p50_p95_max':[round(float(x)*1e3,2) for x in np.percentile(far[M],[50,95,100])] if len(M) else [0,0,0],'hairs':hairs,'edge_mm':round(float(edge)*1e3,2)};print('UNFOLD',pose or 'tied',got[pose or 'tied'],flush=True)
    if dry:continue
    nb=b[:8]+v.tobytes()+b[8+n*32:];nf=fb[:8]+a.tobytes();assert len(nb)==len(b) and len(nf)==len(fb);open(f,'wb').write(nb);open(ff,'wb').write(nf)
    if not pose:
        for name,x in(('skin.bytes',nb),('fibres.bytes',nf)):meta,z=re.subn(r'("'+re.escape(name)+r'"\s*:\s*")[0-9a-f]{64}',r'\g<1>'+hashlib.sha256(x).hexdigest(),meta);assert z==1,name
if not dry:
    i=meta.rstrip().rindex('}');meta=meta[:i].rstrip()+',\n "skin_unfold": '+json.dumps({'_src':'skin_unfold.py: skin folded over itself by the pose laid open (N834, N835)','json':os.path.basename(js),'poses':got})+'\n}\n';json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
