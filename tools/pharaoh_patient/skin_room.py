"""A finer skin picture from the same file size. usage: blender -b --factory-startup -P skin_room.py -- <PatientVisuals folder> skin_room.json
The pieces of the Pharaoh's skin covered 9 % of skin_albedo.png: 0.77 mm per texel, five pixels from 30 cm, so the grain under the coat read as clay
(N686). This packs the same pieces closely, the head finer than the body, and copies the picture over. No piece is cut, no skin point moves and the order of
the points stays, so caches and poses hold; only the picture coordinates change, in all poses. The old grain under the hair is averaged away:
run under_coat.py afterwards (its entry in export.json is taken out). It runs once (`skin_room` in export.json)."""
import bpy,sys,os,re,json,struct,hashlib,time,numpy as np
from mathutils.kdtree import KDTree
POSES=('','Poses/dorsal_relaxed','Poses/lateral')
def read(p):
    b=open(p,'rb').read();n,m=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',n*8,8).reshape(n,8).copy(),np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3)
def raster(U,T,W,H):
    """Triangle and weights of every texel a piece covers, its rim included."""
    who=np.full((H,W),-1,np.int32);wt=np.zeros((H,W,3),'f4');tri=(U*[W,H]-.5)[T];lo=np.floor(tri.min(1)-.6).astype(int);span=(np.ceil(tri.max(1)+.6).astype(int)-lo).max(1)+1
    for rim in(1.2,0):  # the inside is written last
        for a,z in((0,4),(4,6),(6,9),(9,14),(14,24),(24,48),(48,400)):
            ids=np.where((span>a)&(span<=z))[0];oy,ox=np.mgrid[0:z,0:z];o=np.stack([ox.ravel(),oy.ravel()],1)
            for part in np.array_split(ids,max(1,len(ids)*z*z//4000000)):
                if not len(part):continue
                P=tri[part];g=lo[part][:,None]+o;e0=P[:,0]-P[:,2];e1=P[:,1]-P[:,2];det=e0[:,0]*e1[:,1]-e0[:,1]*e1[:,0];good=np.abs(det)>1e-9;det=np.where(good,det,1);r=g-P[:,2][:,None]
                w0=(r[...,0]*e1[:,1,None]-r[...,1]*e1[:,0,None])/det[:,None];w1=(e0[:,0,None]*r[...,1]-e0[:,1,None]*r[...,0])/det[:,None];w=np.stack([w0,w1,1-w0-w1],-1)
                edge=rim/np.maximum(np.sqrt(np.abs(det)),1);ok=(w>=-edge[:,None,None]).all(-1)&good[:,None]&(g>=0).all(-1)&(g<[W,H]).all(-1);r_,q_=np.where(ok);v=np.clip(w[r_,q_],0,1);v/=v.sum(1,keepdims=True);x,y=g[r_,q_].T;who[y,x]=part[r_];wt[y,x]=v
    return who,wt
def blur(A,s):
    k=np.exp(-.5*(np.arange(-4,5)/s)**2);k/=k.sum()
    for ax in(0,1):A=sum(np.roll(A,i-4,ax)*k[i] for i in range(9)).astype('f4')
    return A
def pack(box,W,gap,cell=4):
    """Corner of every upright box and the largest scale at which all fit in W x W: tallest first, each where the skyline is lowest."""
    order=np.argsort(-box[:,1],kind='stable')
    def lay(s):
        n=np.ceil((box*s+gap)/cell).astype(int);sky=np.zeros(W//cell,int);at=np.zeros((len(box),2))
        for i in order:
            w,h=n[i]
            if w>len(sky):return None
            top=np.lib.stride_tricks.sliding_window_view(sky,w).max(1);x=int(top.argmin());y=top[x]+h
            if y>len(sky):return None
            at[i]=x*cell,top[x]*cell;sky[x:x+w]=y
        return at
    a,b,best=0,1,None
    while lay(b) is not None:a,b=b,b*2
    for _ in range(9):
        m=(a+b)/2;r=lay(m)
        if r is None:b=m
        else:a,best=m,r
    return best,a
def main(d,js):
    J=json.load(open(js));t0=time.time();say=lambda *a:print('ROOM',*a,'s',round(time.time()-t0,1),flush=True);mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"skin_room"' not in meta,'already packed'
    S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3];U=S[:,6:8].astype(float);n=len(S)
    lab=np.arange(n)
    while True:  # pieces: the smallest index spreads along the triangles
        m=lab[T].min(1);new=lab.copy();np.minimum.at(new,T.ravel(),np.repeat(m,3));new=new[new]
        if (new==lab).all():break
        lab=new
    ids,k=np.unique(lab[T[:,0]],return_inverse=True);A=np.linalg.norm(np.cross(X[T[:,1]]-X[T[:,0]],X[T[:,2]]-X[T[:,0]]),axis=1)/2;mid=X[np.abs(X[:,0])<.03];tip=mid[mid[:,2].argmax()]
    head=np.bincount(k,A*(np.linalg.norm(X[T].mean(1)-tip,axis=1)<J['head_m']))>J['head_share']*np.bincount(k,A);say('pieces',len(ids),'head pieces',int(head.sum()))
    e=U[T];B=np.abs(np.cross(e[:,1]-e[:,0],e[:,2]-e[:,0]))/2;ia,ib=np.bincount(k,A),np.bincount(k,B);size=np.sqrt(ia/np.maximum(ib,1e-12))*np.where(head,J['finer'],1);med=np.median(np.sqrt(ia/np.maximum(ib,1e-12))[ia>1e-4]);size=np.clip(size/med,.3,4)  # one scale for the body whatever a piece had
    which=np.zeros(n,int);which[T.ravel()]=np.repeat(k,3);Q=U*size[which][:,None]*.25
    im=bpy.data.images.load(os.path.join(d,'skin_albedo.png'));W,H=im.size
    lo=np.full((len(ids),2),9.);hi=-lo
    for j in range(3):np.minimum.at(lo,k,Q[T[:,j]]);np.maximum.at(hi,k,Q[T[:,j]])
    box=(hi-lo)*W;tall=box[:,1]>=box[:,0];at,s=pack(np.where(tall[:,None],box,box[:,::-1]),W,J['gap_texels']);z=(Q-lo[which])*W;z=np.where(tall[which][:,None],z,np.c_[z[:,1],box[which,0]-z[:,0]]);N=(z*s+at[which]+J['gap_texels']/2)/W;assert N.min()>=0 and N.max()<=1 # a lying piece is turned, not mirrored
    f=N[T];B2=np.abs(np.cross(f[:,1]-f[:,0],f[:,2]-f[:,0]))/2;mm=lambda h:round(float(np.sqrt(A[h].sum()/B2[h].sum())*1000/W),3);say('packed: share of the picture',round(float(B2.sum()),3),'mm per texel head',mm(head[k]),'body',mm(~head[k]));assert B2.sum()>B.sum(),'no gain'
    P=np.empty(W*H*4,'f4');im.pixels.foreach_get(P);P=P.reshape(H,W,4)
    b=open(os.path.join(d,'fibres.bytes'),'rb').read();c,s=struct.unpack('<2i',b[:8]);root=np.frombuffer(b,'<f4',c*s*3,8).reshape(c,s,3)[:,0];tree=KDTree(c)
    for i,p in enumerate(root.tolist()):tree.insert(p,i)
    tree.balance();coat=np.clip((J['coat_m']-np.array([tree.find_n(p,3)[2][2] for p in X.tolist()]))/(.4*J['coat_m']),0,1);say('coated points',round(float(coat.mean()),3))
    who,_=raster(U,T,W,H);on=(who>=0).astype('f4')[...,None];calm=blur(P[...,:3]*on,J['calm_texels'])/np.maximum(blur(on,J['calm_texels']),1e-3);calm=np.where(on>0,calm,P[...,:3]);say('old picture read')
    who,wt=raster(N,T,W,H);y,x=np.where(who>=0);v=T[who[y,x]];w=wt[y,x];p=(U[v]*w[...,None]).sum(1)*[W,H]-.5;i=np.floor(p).astype(int);g=(p-i).astype('f4');hair=(coat[v]*w).sum(1)[:,None];C=0
    for a in(0,1):
        for h in(0,1):xx=np.clip(i[:,0]+a,0,W-1);yy=np.clip(i[:,1]+h,0,H-1);C=C+(P[yy,xx,:3]*(1-hair)+calm[yy,xx]*hair)*(np.abs(1-a-g[:,0])*np.abs(1-h-g[:,1]))[:,None]
    O=np.zeros((H,W,3),'f4');M=np.zeros((H,W,1),'f4');O[y,x]=C;M[y,x]=1;say('copied texels',len(y))
    for _ in range(J['gap_texels']+2):  # the colour of a rim runs out into the gap
        a=sum(np.roll(O,o,(0,1)) for o in((0,1),(0,-1),(1,0),(-1,0)));m=sum(np.roll(M,o,(0,1)) for o in((0,1),(0,-1),(1,0),(-1,0)));new=(M[...,0]==0)&(m[...,0]>0);O[new]=a[new]/m[new];M[new]=1
    O[M[...,0]==0]=O[y,x].mean(0);P[...,:3]=O;im.pixels.foreach_set(P.ravel());im.filepath_raw=os.path.join(d,'skin_albedo.png');im.file_format='PNG';im.save()
    for q_ in POSES:
        fp=os.path.join(d,q_,'skin.bytes');V,t=read(fp);assert len(V)==n and (t==T).all() and np.abs(V[:,6:8]-U).max()<1e-5,q_+' has other pieces';V[:,6:8]=N;nb=struct.pack('<2i',n,t.size)+V.astype('<f4').tobytes()+t.tobytes();assert len(nb)==os.path.getsize(fp);open(fp,'wb').write(nb)
        if not q_:meta=re.sub(r'("skin\.bytes"\s*:\s*")[0-9a-f]{64}',lambda m_:m_[1]+hashlib.sha256(nb).hexdigest(),meta)
    meta=re.sub(r'("skin_albedo\.png"\s*:\s*")[0-9a-f]{64}',lambda m_:m_[1]+hashlib.sha256(open(os.path.join(d,'skin_albedo.png'),'rb').read()).hexdigest(),meta);M_=json.loads(meta);assert 'under_coat' in M_;meta=re.sub(r',\s*"under_coat":\s*\{[^{}]*\}','',meta);assert 'under_coat"' not in meta
    meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "skin_room": '+json.dumps({'_src':'skin_room.py '+os.path.basename(js),'pieces':len(ids),'mm_per_texel_head':mm(head[k]),'mm_per_texel_body':mm(~head[k])})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta);say('DONE')
if __name__=="__main__":main(*sys.argv[sys.argv.index('--')+1:])
