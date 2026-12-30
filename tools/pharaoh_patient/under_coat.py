"""Hair under the drawn strands. usage: blender -b --factory-startup -P under_coat.py -- <PatientVisuals folder> under_coat.json
Under the coat skin_albedo.png was one flat brown, so where few strands lie over it, or none catch the light, the coat was a smooth board (N542). This
draws the direction of the hair into that colour: random grain averaged along the lay of the nearest strands, in 3D, so no seam of the picture shows.
The mean colour stays. Only skin with coat roots within reach_m changes: not nose, pads, claws, inner ear. It runs once (`under_coat` in export.json)."""
import bpy,sys,os,re,json,struct,hashlib,time,numpy as np
from mathutils.kdtree import KDTree
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12);t0=time.time()
b=open(os.path.join(d,'skin.bytes'),'rb').read();n,m=struct.unpack('<2i',b[:8]);S=np.frombuffer(b,'<f4',n*8,8).reshape(n,8);T=np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3);X=S[:,:3];N=S[:,3:6]
b=open(os.path.join(d,'fibres.bytes'),'rb').read();c,k=struct.unpack('<2i',b[:8]);Q=np.frombuffer(b,'<f4',c*k*3,8).reshape(c,k,3)
mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"under_coat"' not in meta,'already drawn'
# lay of the hair and closeness of the coat at every skin point
lay=unit(Q[:,k//2]-Q[:,0]);tree=KDTree(c)
for i,p in enumerate(Q[:,0].tolist()):tree.insert(p,i)
tree.balance();near=np.zeros((n,3),int);far=np.zeros((n,3))
for i,p in enumerate(X.tolist()):
    for j,(_,q,r) in enumerate(tree.find_n(p,3)):near[i,j]=q;far[i,j]=r
way=(lay[near]/(far[...,None]+5e-4)).sum(1);way-=(way*N).sum(1,keepdims=True)*N;way=unit(way);R=J['reach_m'];coat=np.clip((R-far[:,2])/(.4*R),0,1);print('points',n,'strands',c,'coated',round(float(coat.mean()),3),'s',round(time.time()-t0,1))
ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)
rg=np.random.default_rng(J['seed']);G=rg.standard_normal((64,64,64)).astype('f4')
def grain(p,size):  # trilinear, repeats after 64 cells
    p=p/size;i=np.floor(p).astype(int);f=(p-i).astype('f4');o=0
    for a in(0,1):
        for e in(0,1):
            for g in(0,1):o=o+G[(i[:,0]+a)&63,(i[:,1]+e)&63,(i[:,2]+g)&63]*np.abs(1-a-f[:,0])*np.abs(1-e-f[:,1])*np.abs(1-g-f[:,2])
    return o
turn=np.linalg.qr(rg.standard_normal((3,3)))[0]  # off the axes, or rows of the grid show
U=S[:,6:8]*[W,H]-.5;tri=U[T];lo=np.floor(tri.min(1)-.6).astype(int);span=(np.ceil(tri.max(1)+.6).astype(int)-lo).max(1)+1;use=coat[T].max(1)>0;V=np.zeros((H,W),'f4');M=np.zeros((H,W),'f4');done=0
for a,z in((1,4),(4,6),(6,9),(9,14),(14,24),(24,48),(48,400)):
    ids=np.where(use&(span>a)&(span<=z))[0];oy,ox=np.mgrid[0:z,0:z];o=np.stack([ox.ravel(),oy.ravel()],1)
    for part in np.array_split(ids,max(1,len(ids)*z*z//4000000)):
        if not len(part):continue
        P=tri[part];g=lo[part][:,None]+o;e0=P[:,0]-P[:,2];e1=P[:,1]-P[:,2];det=e0[:,0]*e1[:,1]-e0[:,1]*e1[:,0];good=np.abs(det)>1e-9;det=np.where(good,det,1);r=g-P[:,2][:,None]
        w0=(r[...,0]*e1[:,1,None]-r[...,1]*e1[:,0,None])/det[:,None];w1=(e0[:,0,None]*r[...,1]-e0[:,1,None]*r[...,0])/det[:,None];w=np.stack([w0,w1,1-w0-w1],-1)
        edge=1.2/np.maximum(np.sqrt(np.abs(det)),1);ok=(w>-edge[:,None,None]).all(-1)&good[:,None]&(g>=0).all(-1)&(g<[W,H]).all(-1);r_,q_=np.where(ok);w=np.clip(w[r_,q_],0,1);w/=w.sum(1,keepdims=True);v=T[part][r_];gx,gy=g[r_,q_].T
        x=(X[v]*w[...,None]).sum(1);y=unit((way[v]*w[...,None]).sum(1));s=0
        for h in np.linspace(-.5,.5,J['steps']):s=s+grain((x+h*J['length_m']*y)@turn,J['width_m'])+J['lock_share']*grain((x+2.5*h*J['length_m']*y)@turn+3.3,J['lock_m'])*1.0
        V[gy,gx]=s;M[gy,gx]=(coat[v]*w).sum(1);done+=len(gx)
on=M>0;V[on]/=V[on].std();V[on]-=V[on].mean();f=np.exp(J['contrast']*np.clip(V,-2.5,2.5)*M);before=A[on,:3].mean(0);A[...,:3]*=f[...,None];A[on,:3]*=before/A[on,:3].mean(0);np.clip(A,0,1,out=A)
print('texels',done,'share of picture',round(float(on.mean()),3),'mean before',(before*255).round(2),'after',(A[on,:3].mean(0)*255).round(2),'s',round(time.time()-t0,1))
im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
meta,nn=re.subn(r'("skin_albedo\.png": ")\w+',lambda m_:m_[1]+hashlib.sha256(open(ip,'rb').read()).hexdigest(),meta);assert nn
meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "under_coat": '+json.dumps({'_src':'under_coat.py '+os.path.basename(js),'texels':int(on.sum())})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta);print('DONE',round(time.time()-t0,1),'s')
