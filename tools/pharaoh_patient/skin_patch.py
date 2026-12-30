"""Own places in the skin picture for skin that was stretched over a few texels (N914). usage: blender -b --factory-startup -P skin_patch.py -- <PatientVisuals folder> skin_patch.json
On the Pharaoh's chest and flanks one texel covered up to 70 mm: the grain ran in zigzags like wood. A flat tone there read as a bald band. The stretched
triangles get points of their own at the end of the list (order and places of all others stay), a free place in the picture, the colour of the sound skin
round them, and a grain drawn along the hairs that grow there. All poses; run once; write the start-up caches again afterwards."""
import bpy,sys,os,re,json,struct,hashlib,numpy as np
from mathutils.kdtree import KDTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,raster,POSES
def tree(P):
    t=KDTree(len(P))
    for i,p in enumerate(P.tolist()):t.insert(p,i)
    t.balance();return t
def stretch(X,U,T,W):
    e=X[T[:,1:]]-X[T[:,:1]];u=(U[T[:,1:]]-U[T[:,:1]])*W;det=u[:,0,0]*u[:,1,1]-u[:,0,1]*u[:,1,0];ok=np.abs(det)>1e-9;s=np.full(len(T),99.)
    s[ok]=1e3*np.linalg.svd(np.einsum('tij,tjk->tik',np.linalg.inv(u[ok]),e[ok]),compute_uv=False)[:,0];return s,np.linalg.norm(np.cross(e[:,0],e[:,1]),axis=1)/2
def spread(n,t):
    lab=np.arange(n)
    while True:
        m=lab[t].min(1);new=lab.copy();np.minimum.at(new,t.ravel(),np.repeat(m,3));new=new[new]
        if (new==lab).all():return lab[t[:,0]]
        lab=new
def look(P,U,x):
    H,W=P.shape[:2];p=U*[W,H]-.5;i=np.floor(p).astype(int);g=p-i;C=0
    for a in(0,1):
        for h in(0,1):C=C+P[np.clip(i[:,1]+h,0,H-1),np.clip(i[:,0]+a,0,W-1),:3]*(np.abs(1-a-g[:,0])*np.abs(1-h-g[:,1]))[:,None]
    return C
def main(d,js):
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"skin_patch"' not in meta,'already done';rg=np.random.default_rng(J['seed'])
    S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);U=S[:,6:8].astype(float);n=len(S);ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)
    s,area=stretch(X,U,T,W);c=X[T].mean(1)+[0,-.0795,.2166];_,ix=np.unique(np.round(X*1e5).astype(int),axis=0,return_inverse=True);ix=ix.ravel()
    trunk=(c[:,2]>J['from_z_m'])&(c[:,2]<J['to_z_m'])&~((np.abs(c[:,0])<J['middle_m'])&(c[:,2]<J['sheath_to_z_m']));k=trunk&(s>J['stretched_mm'])
    for _ in range(J['grow']):on=np.zeros(ix.max()+1,bool);on[ix[T[k]]]=True;k=on[ix[T]].any(1)&trunk
    k=np.where(k)[0];lab=spread(ix.max()+1,ix[T[k]]);keep=[l for l in np.unique(lab) if (area[k][(lab==l)&(s[k]>J['stretched_mm'])]).sum()*1e4>J['least_cm2']]
    # sound skin: colour at its points, and the points themselves
    worst=np.zeros(n);np.maximum.at(worst,T.ravel(),np.repeat(s,3));near=np.where((worst<J['sound_mm'])&(worst>0)&(np.abs(X[:,2]+.2166-.1)<.6))[0];C=look(A,U[near],0);sound=tree(X[near]);normal=S[:,3:6].astype(float)
    who,wt=raster(U.astype('f4'),T,W,H);full=np.zeros(len(T),bool);full[np.where(s<J['sound_mm'])[0]]=True;y_,x_=np.where((who>=0)&full[np.maximum(who,0)]);v=T[who[y_,x_]];TX=(X[v]*wt[y_,x_][...,None]).sum(1);TC=A[y_,x_,:3].copy()
    # pieces: triangles that face one way, seen from there
    boxes=[];new=[]
    for l in keep:
        t=k[lab==l];e=X[T[t]];N=np.cross(e[:,1]-e[:,0],e[:,2]-e[:,0]);N/=np.linalg.norm(N,axis=1)[:,None]+1e-12;N*=np.sign((N*normal[T[t]].mean(1)).sum(1))[:,None];left=np.arange(len(t))
        while len(left):
            m=(N[left]*area[t[left]][:,None]).sum(0);m=N[left][(N[left]@(m/np.linalg.norm(m)+1e-12)).argmax()];hit=left[N[left]@m>J['facing']];left=np.setdiff1d(left,hit);u0=np.cross(m,[0,1,0] if abs(m[1])<.9 else [0,0,1]);u0/=np.linalg.norm(u0);v0=np.cross(m,u0)
            for q in np.unique(part:=spread(ix.max()+1,ix[T[t[hit]]])):
                r=t[hit[part==q]];ids,inv=np.unique(T[r],return_inverse=True);P=np.c_[X[ids]@u0,X[ids]@v0]*1e3/J['mm_per_texel'];P=P if np.ptp(P[:,1])>=np.ptp(P[:,0]) else np.c_[-P[:,1],P[:,0]];P-=P.min(0);new.append((l,r,ids,inv.reshape(-1,3),P));boxes.append(P.max(0)+J['gap_texels'])
    print('PATCH pieces',len(boxes),'share of the free place %.2f'%(sum(b[0]*b[1] for b in boxes)/(J['room'][2]*J['room'][3])),'largest',sorted([[int(b[0]),int(b[1])] for b in boxes],key=lambda b:-b[0]*b[1])[:8],flush=True)
    x0,y0,rw,rh=J['room'];order=np.argsort([-b[1] for b in boxes]);px=py=row=0;add=[];T2=T.copy();NU=[];base=n
    for i in order:
        w,h=boxes[i];assert w<rw,'piece too wide'
        if px+w>rw:px=0;py+=row;row=0
        l,r,ids,inv,P=new[i];NU.append((P+[x0+px,y0+py]+np.array([.5,.5])*J['gap_texels']/2)/[W,H]);T2[r]=base+inv;add.append(ids);base+=len(ids);px+=w;row=max(row,h)
    assert py+row<=rh,'no room';add=np.concatenate(add);NU=np.concatenate(NU);U2=np.r_[U,NU];X2=np.r_[X,X[add]];print('PATCH patches',len(keep),'pieces',len(new),'points added',len(add),'rows used',int(py+row),'of',rh,flush=True)
    moved=np.concatenate([q[1] for q in new]);who,wt=raster(U2.astype('f4'),T2[moved],W,H);y,x=np.where(who>=0);tri=moved[who[y,x]];w=wt[y,x];P=(X2[T2[tri]]*w[...,None]).sum(1);patch=dict(zip(k,lab));mine=np.array([patch[i] for i in tri]);old=look(A,(U[T[tri]]*w[...,None]).sum(1),0);bad=(worst[T[tri]]*w).sum(1)
    def tone(Q):
        o=np.empty((len(Q),3))
        for i,p in enumerate(Q.tolist()):
            f=sound.find_n(p,J['tone_points']);dd=np.array([g[2] for g in f]);h=np.exp(-.5*(dd/max(J['tone_m'],dd[0]))**2);o[i]=(C[[g[1] for g in f]]*h[:,None]).sum(0)/h.sum()
        return o
    coarse,ci=np.unique(np.round(P/.003).astype(int),axis=0,return_inverse=True);ci=ci.ravel();cent=np.zeros((len(coarse),3));np.add.at(cent,ci,P);cent/=np.bincount(ci)[:,None];ct=tree(cent);CT=tone(cent);T_=np.empty_like(P)
    for i,p in enumerate(P.tolist()):f=ct.find_n(p,4);h=np.array([1/(g[2]+3e-4) for g in f]);T_[i]=(CT[[g[1] for g in f]]*h[:,None]).sum(0)/h.sum()
    # grain: noise drawn out along the hairs that grow there, as strong as the grain of the sound skin
    b=open(os.path.join(d,'fibres.bytes'),'rb').read();c_,k_=struct.unpack('<2i',b[:8]);F=np.frombuffer(b,'<f4',c_*k_*3,8).reshape(c_,k_,3).astype(float);box=((F[:,0]>P.min(0)-.02)&(F[:,0]<P.max(0)+.02)).all(1);root=F[box,0];way=F[box,-1]-root;way/=np.linalg.norm(way,axis=1)[:,None]+1e-9;hairs=tree(root);DC=np.empty((len(cent),3))
    for i,p in enumerate(cent.tolist()):f=hairs.find_n(p,24);h=np.array([1/(g[2]+.002) for g in f]);DC[i]=(way[[g[1] for g in f]]*h[:,None]).sum(0)
    W_=np.empty_like(P)
    for i,p in enumerate(P.tolist()):f=ct.find_n(p,4);W_[i]=sum(DC[g[1]]/(g[2]+3e-4) for g in f)
    W_/=np.linalg.norm(W_,axis=1)[:,None]+1e-9;table=rg.normal(size=(64,64,64)).astype('f4')
    def noise(Q):
        q=np.floor(Q).astype(int);f=Q-q;f=f*f*(3-2*f);o=0
        for a in(0,1):
            for b_ in(0,1):
                for e_ in(0,1):o=o+table[(q[:,0]+a)&63,(q[:,1]+b_)&63,(q[:,2]+e_)&63]*np.abs(1-a-f[:,0])*np.abs(1-b_-f[:,1])*np.abs(1-e_-f[:,2])
        return o
    grain=0
    for wide,share in zip(J['strand_m'],J['strand_share']):
        long=J['strand_long']*wide;ts=np.arange(-long,long+wide/2,wide/2);g=sum((1-abs(t)/(long+wide))*noise((P+t*W_)/wide+17*share) for t in ts);grain=grain+share*g/g.std()
    grain/=grain.std();m=np.abs(TX[:,None,2]-cent[None,::200,2]).min(1)<.05;ys,xs=y_[m],x_[m];on=np.zeros((H,W,4),'f4');on[y_[m],x_[m]]=np.c_[TC[m],np.ones(m.sum())];R=int(J['calm_m']*1e3/J['mm_per_texel']);ker=np.exp(-.5*(np.arange(-2*R,2*R+1)/R)**2);B=on
    for ax in(0,1):B=sum(np.roll(B,i-2*R,ax)*ker[i] for i in range(len(ker)))
    ratio=TC[m]/np.maximum(B[ys,xs,:3]/B[ys,xs,3:],1e-3);strong=np.array([np.percentile(ratio[:,i],84)-np.percentile(ratio[:,i],16) for i in range(3)])/2;print('PATCH grain of the sound skin',strong.round(3),'hairs',len(root),flush=True)
    out=T_*np.clip(1+grain[:,None]*strong,.4,1.8)
    h=np.clip((bad-J['sound_mm'])/(J['stretched_mm']-J['sound_mm']),0,1)[:,None];h=h*h*(3-2*h);out=old*(1-h)+out*h
    sub=A[y0:y0+rh,x0:x0+rw];M=np.zeros(sub.shape[:2],bool);sub[y-y0,x-x0,:3]=out;M[y-y0,x-x0]=True
    for _ in range(J['gap_texels']//2):  # the colour of a rim runs out into the gap
        ways=((0,1),(0,-1),(1,0),(-1,0));a=sum(np.roll(sub[...,:3]*M[...,None],o,(0,1)) for o in ways);m=sum(np.roll(M.astype('f4'),o,(0,1)) for o in ways);f=~M&(m>0);sub[f,:3]=a[f]/m[f][:,None];M|=f
    im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
    for q in POSES:
        p=os.path.join(d,q,'skin.bytes');V,t=read(p);assert (t==T).all() and np.abs(V[:,6:8]-U).max()<1e-5,q+' has other pieces';E=V[add].copy();E[:,6:8]=NU;V=np.r_[V,E];b=struct.pack('<2i',len(V),T2.size)+V.astype('<f4').tobytes()+T2.astype('<i4').tobytes();open(p,'wb').write(b)
        if not q:meta=re.sub(r'("skin\.bytes"\s*:\s*")\w+',lambda m:m[1]+hashlib.sha256(b).hexdigest(),meta,count=1)
    meta=re.sub(r'("skin_albedo\.png"\s*:\s*")\w+',lambda m:m[1]+hashlib.sha256(open(ip,'rb').read()).hexdigest(),meta);meta=re.sub(r'\s*\}\s*$',lambda m:',\n "skin_patch": '+json.dumps({'_src':'skin_patch.py '+os.path.basename(js),'points_added':int(len(add)),'pieces':len(new)})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8',newline='\n').write(meta)
    s2,_=stretch(X2,U2,T2[moved],W);print('PATCH stretch of the moved skin, mm per texel: before max %.1f, after max %.2f'%(s[moved].max(),s2.max()))
if __name__=="__main__":main(*sys.argv[sys.argv.index('--')+1:])
