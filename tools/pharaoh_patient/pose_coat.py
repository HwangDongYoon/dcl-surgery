"""Coat of the ultrasound poses, taken from the coat of the tied pose. usage: blender -b --factory-startup -P pose_coat.py -- <PatientVisuals folder> [--check | --own]
Each pose had been given a coat of its own at the first export, so strand n lay on another part of the body in every pose. Tools that chose strands by number
on the tied pose then changed strangers in the other two: 111 hairs of the carpal pads ran from leg to leg like rubber bands (N890), and hair was taken away,
turned and coloured in the wrong places. Here every strand of the tied pose is carried to the same place of the skin of the other poses, turned with the skin
round its root and lifted where it would sink in. Colours and order are those of the tied pose. Hair on the lid shells stays as each pose has it.
Run it after any change to the hair or the skin; running it twice changes nothing. --check writes nothing and fails if a strand has stretched.
For the Pharaoh. The golden keeps the coats grown for each pose: its long hair, laid for stretched legs, looked tangled on bent ones (2026-12-29). With --own
its strands take the colour of the tied strand at the same place of the skin, and hair is left out where the tied coat is bare: inside the mouth, nostrils and
ears (N895: earlier tools had coloured and left out strangers by number). Never choose its strands by number for another pose; --check then compares the longest part of any strand with that of the tied pose."""
import sys,os,re,json,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
MOST=.002 # m: a part of a strand may be this much longer than in the tied pose (declared engineering assumption: far below a visible stretch, above what lifting it over the skin takes)
unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12)
OWN=1.5 # coats grown for each pose: longest part of a strand against the longest of the tied coat (declared engineering assumption: the golden's differ by 1.11, stretched hair by 20 and more)
BARE=.004 # m: with no tied root this near, the place is bare (declared engineering assumption: in the tied coat 99.9 % of roots have a neighbour within 3.4 mm)
step=lambda Q:np.linalg.norm(np.diff(Q,axis=1),axis=2)
def stretched(tied,pose,most=MOST):
    """Strands of which a part is more than `most` metres longer than in the tied pose. Length alone does not tell: the golden has long parts in every pose."""
    assert tied.shape==pose.shape,('poses differ in strands',tied.shape,pose.shape);return np.where((step(pose)-step(tied)).max(1)>most)[0]
def turns(X,Y,T,rounds=4):
    """How the skin round each point is turned from X to Y. Points on a seam of the picture are one point."""
    _,one=np.unique(np.round(X/1e-6).astype(np.int64),axis=0,return_inverse=True);one=one.ravel();n=one.max()+1;E=np.concatenate([T[:,[0,1]],T[:,[1,2]],T[:,[2,0]]]);E=np.r_[E,E[:,::-1]];a,b=one[E[:,0]],one[E[:,1]]
    H=np.einsum('ni,nj->nij',X[E[:,1]]-X[E[:,0]],Y[E[:,1]]-Y[E[:,0]]).reshape(-1,9);add=lambda v,i:np.stack([np.bincount(i,v[:,c],n) for c in range(9)],1);H=add(H,a);m=np.maximum(np.bincount(a,minlength=n),1)[:,None]
    for _ in range(rounds):H=(H+add(H[b],a)/m)/2
    U,_,V=np.linalg.svd(H.reshape(-1,3,3));D=np.tile(np.eye(3),(n,1,1));D[:,2,2]=np.sign(np.linalg.det(U@V));return (U@D@V)[one] # row vectors: y = x @ R
def carry(Q,X,Y,NY,T,skin):
    """Strands Q on the skin X, on the skin Y."""
    from mathutils.bvhtree import BVHTree
    R=turns(X,Y,T);seg=step(Q)
    def bound(p):
        """Each point keeps its place over the skin nearest to it."""
        f=np.empty(len(p),int);at=np.empty((len(p),3))
        for i,x in enumerate(p.tolist()):h=skin.find_nearest(x);f[i]=h[2];at[i]=h[0]
        a,b,c=(X[T[f,i]] for i in range(3));u,v,w=b-a,c-a,at-a;uu,uv,vv,wu,wv=((p*q).sum(1) for p,q in((u,u),(u,v),(v,v),(w,u),(w,v)));den=np.maximum(uu*vv-uv*uv,1e-24);s,t=(vv*wu-uv*wv)/den,(uu*wv-uv*wu)/den;B=np.stack([1-s-t,s,t],1).clip(0,1);B/=B.sum(1,keepdims=True)
        U,_,V=np.linalg.svd((R[T[f]]*B[:,:,None,None]).sum(1));M=U@V;return np.einsum('ni,nij->nj',p-at,M)+(Y[T[f]]*B[:,:,None]).sum(1),M,np.einsum('ni,nij->nj',unit(np.cross(b-a,c-a)),M)
    root,M,up=bound(Q[:,0]);P=np.einsum('nki,nij->nkj',Q-Q[:,:1],M)+root[:,None]
    for k in range(1,Q.shape[1]): # the parts keep their length; a point nearer to another limb goes with its root
        goal=bound(Q[:,k])[0];stiff=P[:,k].copy();far=np.linalg.norm(goal-stiff,axis=1)>.6*np.linalg.norm(Q[:,k]-Q[:,0],axis=1);way=np.where(far[:,None],stiff,goal)-P[:,k-1];new=P[:,k-1]+seg[:,k-1:k]*unit(way);P[:,k:]+=(new-stiff)[:,None]
    # Where the skin bends together a strand would run into it: the part that would is laid on the skin instead, at its own length.
    far=np.linalg.norm(P-Q,axis=2).max(1)>1e-4;to=BVHTree.FromPolygons(Y.tolist(),T.tolist());lift=0
    def depth(tree,p):h=tree.find_nearest(p,.03);return (0.,None,None) if h[0] is None else (float((np.array(p)-h[0])@np.array(h[1])),np.array(h[0]),np.array(h[1]))
    for i in np.where(far)[0]:
        for k in range(1,Q.shape[1]):
            d,at_,n=depth(to,P[i,k].tolist())
            if d>=-2e-4:continue
            least=min(depth(skin,Q[i,k].tolist())[0],3e-4)
            if d>=least-2e-4:continue
            p=P[i,k]
            for _ in range(3):
                if n@up[i]<0: # nearest is the far side of a thin part: go out on the side of the root
                    h=to.ray_cast((p+up[i]*.04).tolist(),(-up[i]).tolist(),.04)
                    if h[0] is None:break
                    at_,n=np.array(h[0]),np.array(h[1])
                p=P[i,k-1]+seg[i,k-1]*unit(at_+n*least-P[i,k-1]);d,at_,n=depth(to,p.tolist())
                if d>=least-2e-4 or n is None:break
            P[i,k:]+=p-P[i,k];lift+=1
    return P,int(far.sum()),lift
def place(P,X,Y,root):
    """For each root P on the skin Y: the nearest of the roots `root` at the same place of the skin X, and how far away it is."""
    from mathutils.kdtree import KDTree
    def near(A,B):
        t=KDTree(len(A))
        for i,p in enumerate(A.tolist()):t.insert(p,i)
        t.balance();h=[t.find(p) for p in B.tolist()];return np.array([x[1] for x in h],int),np.array([x[2] for x in h])
    return near(root,X[near(Y,P)[0]])
def own(d):
    from eye_lids import load,lid_hair,POSES;from skin_room import read
    mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"pose_coat"' not in meta,'this patient has one coat for all poses';Q,C,_=load(os.path.join(d,'fibres.bytes'));lids=lid_hair(d,Q);X=read(os.path.join(d,'skin.bytes'))[0][:,:3].astype(float);n=len(Q)-lids;note={}
    for q in POSES[1:]:
        fp=os.path.join(d,q+'fibres.bytes');P,c,r=load(fp);m=len(P)-lids;near,far=place(P[:m,0].astype(float),X,read(os.path.join(d,q,'skin.bytes'))[0][:,:3].astype(float),Q[:n,0].astype(float));c=c.copy();lum=c[:m]@[.2126,.7152,.0722];c[:m]=C[near];keep=np.r_[far<=BARE,np.ones(lids,bool)];off=np.abs(c[:m]@[.2126,.7152,.0722]/np.maximum(lum,1e-6)-1)>.25
        assert len(r)!=len(P),'radii per strand';open(fp,'wb').write(np.array([keep.sum(),P.shape[1]],'<i4').tobytes()+P[keep].astype('<f4').tobytes()+c[keep].astype('<f4').tobytes()+np.asarray(r,'<f4').tobytes());note[q.strip('/').split('/')[-1]]={'left_out':int((~keep).sum()),'strands':int(keep.sum())};print('OWN COAT',q,note,'brightness over 25 % off before',round(float(off.mean()),3))
    if '"own_coat"' not in meta:meta=re.sub(r'\s*\}\s*$',lambda m:',\n "own_coat": '+json.dumps({'_src':'pose_coat.py --own: colours of the other poses from the tied strand at the same place, no hair where the tied coat is bare','poses':note})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
def main(d,check=False):
    from eye_lids import load,save,lid_hair,POSES;from skin_room import read;from mathutils.bvhtree import BVHTree
    mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();one=not check or '"pose_coat"' in meta;Q,C,r=load(os.path.join(d,'fibres.bytes'));Q=Q.astype(float);bad=0
    if not check:
        S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);skin=BVHTree.FromPolygons(X.tolist(),T.tolist());lids=lid_hair(d,Q);own=len(Q)-lids
    for q in POSES[1:]:
        fp=os.path.join(d,q+'fibres.bytes');P,c,rr=load(fp)
        if not check:
            S1,T1=read(os.path.join(d,q,'skin.bytes'));assert (T1==T).all() and len(P)==len(Q),'poses differ';N,far,lift=carry(Q[:own],X,S1[:,:3].astype(float),S1[:,3:6],T,skin);N=np.r_[N,P[own:]];assert np.isfinite(N).all()
            print('POSE COAT',q,'strands',len(N),'on moved skin',far,'parts lifted',lift,'lid hair kept',lids);P=N
        s=stretched(Q,P) if one else np.where(step(P).max(1)>OWN*step(Q).max())[0];print('STRETCH',q,'strand by strand' if one else 'coats of their own, against the longest part','stretched:',len(s),'longest part mm, tied and here',round(float(step(Q).max())*1e3,1),round(float(step(P).max())*1e3,1));bad+=len(s)
        assert check or not len(s),'stretched hair: nothing written'
        if not check:save(fp,P,C,r)
    assert not bad,f'{bad} strands stretched against the tied pose: run pose_coat.py'
    if not check and '"pose_coat"' not in meta:
        meta=re.sub(r'\s*\}\s*$',lambda m:',\n "pose_coat": '+json.dumps({'_src':'pose_coat.py: coats of the other poses carried over from the tied pose, strand n is one hair in every pose','strands':len(Q)})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
def demo():
    a=np.zeros((3,4,3));a[:,:,0]=np.arange(4)*.03;b=a.copy();b[1,2:]+=[0,.2,0];assert stretched(a,b).tolist()==[1] and not len(stretched(a,a+.5))
    X=np.random.default_rng(1).random((200,3));Y=X+[0,0,5];near,far=place(Y[:9],X,Y,X[4:9]);assert near[4:].tolist()==list(range(5)) and far[4:].max()<1e-6 and far[:4].min()>BARE
    g=np.stack(np.meshgrid(np.arange(6.),np.arange(6.)),-1).reshape(-1,2);X=np.c_[g,np.sin(g[:,0])]*.01;T=np.array([[i,i+1,i+6] for i in range(29) if i%6<5]+[[i+1,i+7,i+6] for i in range(29) if i%6<5]);w=.7;Z=np.array([[np.cos(w),np.sin(w),0],[-np.sin(w),np.cos(w),0],[0,0,1]]);assert np.allclose(turns(X,X@Z+1,T),Z,atol=1e-6)
if __name__=='__main__':demo();a=sys.argv[sys.argv.index('--')+1:];own(a[0]) if '--own' in a else main(a[0],'--check' in a)
