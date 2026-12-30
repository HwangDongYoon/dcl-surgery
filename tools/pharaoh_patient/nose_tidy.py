"""Nose and unbaked texels. usage: blender -b --python nose_tidy.py -- <PatientVisuals folder> nose_tidy.json
1. The golden's skin texture was baked before export_unity.fill_unbaked existed: 6,882 texels were pure black and showed as black specks on the face. They
   take the colour of the skin around them. 2. Skin inside the nostrils had the colour of the coat and short coat hair grew there. Small pieces of coat
   colour with nose leather all round, and thin lines of it across the leather, take the leather's colour, and hair rooted on the leather goes, in all three poses. No skin point moves."""
import bpy,sys,os,re,json,struct,hashlib,numpy as np
from mathutils.kdtree import KDTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)));d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js))
def rd(p):
    b=open(p,'rb').read();n,m=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float),np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3)
mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"nose_tidy"' not in meta,'already done'
S,T=rd(os.path.join(d,'skin.bytes'));X=S[:,:3];ip=os.path.join(d,'skin_albedo.png')
src=open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'export_unity.py'),encoding='utf-8').read();exec(src[src.index('def fill_unbaked'):src.index('def grade_existing')])  # export_unity.py itself runs the whole export
def image():
    im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);return im,W,H,A.reshape(H,W,4)
im,W,H,A=image();u_=np.clip((S[T,6:8].mean(1)*[W,H]).astype(int),0,[W-1,H-1]);u_=np.unique(u_[A[u_[:,1],u_[:,0],:3].max(1)==0],axis=0);black=len(u_);bpy.data.images.remove(im)
if black:fill_unbaked(ip,X,S[:,6:8],T)
im,W,H,A=image();c=X[T].mean(1);px=lambda uv:np.clip((uv*[W,H]).astype(int),0,[W-1,H-1])
mid=X[np.abs(X[:,0])<.03];tip=mid[mid[:,2].argmax()];far=np.linalg.norm(c-tip,axis=1);q=np.where(far<J['near_m']*2)[0];at=px(S[T[q],6:8].mean(1));C=A[at[:,1],at[:,0],:3]
leather=np.median(C[far[q]<.012],0);coat=np.median(C[far[q]>J['near_m']*1.6],0);dark=(C-leather)@(coat-leather)/((coat-leather)@(coat-leather))<J['toward_coat']  # the dark groove between the nostrils stays
P=np.unique(np.round(X*1e6).astype(np.int64),axis=0,return_inverse=True)[1].ravel()[T[q]]
Y=X[T[q]];area=np.linalg.norm(np.cross(Y[:,1]-Y[:,0],Y[:,2]-Y[:,0]),axis=1)/2;first=dark.copy();near_=np.where(far[q]<J['near_m'])[0];kn=KDTree(len(q))
for i,j in enumerate(q):kn.insert(c[j],i)
kn.balance();ring={i:np.array([h[1] for h in kn.find_range(c[q[i]],J['line_m'])]) for i in near_ if not dark[i]}
for _ in range(3):  # thin coat-coloured lines across the leather
    turn=[i for i,r in ring.items() if not dark[i] and (area[r]*dark[r]).sum()>.5*area[r].sum()];dark[turn]=True
e=np.sort(np.concatenate([P[:,[0,1]],P[:,[1,2]],P[:,[2,0]]]),1);o=np.tile(np.arange(len(q)),3);s=np.lexsort((e[:,1],e[:,0]));e,o=e[s],o[s];same=(e[1:]==e[:-1]).all(1);a,b=o[:-1][same],o[1:][same];k_=dark[a]==dark[b];a,b=a[k_],b[k_]
lab=np.arange(len(q))
while True:
    n=lab.copy();np.minimum.at(n,a,lab[b]);np.minimum.at(n,b,lab[a]);n=n[n]
    if (n==lab).all():break
    lab=n
size=np.bincount(lab,area,len(q))[lab];small=~dark&(size<J['piece_m2'])&(far[q]<J['near_m']);big=np.where(first&(size>J['piece_m2']))[0];small|=dark&~first
kd=KDTree(len(big))
for i,j in enumerate(big):kd.insert(c[q[j]],i)
kd.balance();rg=np.random.default_rng(123);cols=C[big];used=np.zeros((H,W),bool);rest=np.setdiff1d(np.arange(len(T)),q[small]);r_=px(S[T[rest],6:8].mean(1));used[r_[:,1],r_[:,0]]=True;done=np.zeros((H,W),bool)
for i in np.where(small)[0]:
    U=S[T[q[i]],6:8]*[W,H];lo=np.maximum(np.floor(U.min(0)-.5).astype(int),0);hi=np.minimum(np.ceil(U.max(0)+.5).astype(int),[W,H]);col=cols[kd.find(c[q[i]])[1]]
    for y in range(lo[1],hi[1]):
        for x in range(lo[0],hi[0]):
            if not used[y,x] and not done[y,x]:A[y,x,:3]=col;done[y,x]=True
    x,y=at[i];A[y,x,:3]=col;done[y,x]=True
im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
on=q[dark&(size>J['piece_m2'])&(far[q]<J['near_m'])];on=np.concatenate([on,q[small]]);skin=KDTree(len(q));is_=np.isin(q,on)
for i,j in enumerate(q):skin.insert(c[j],i)
skin.balance()
b=open(os.path.join(d,'fibres.bytes'),'rb').read();n,k=struct.unpack('<2i',b[:8]);f=np.frombuffer(b,'<f4',-1,8);R=f[:n*k*3].reshape(n,k,3)[:,0];gone=np.zeros(n,bool)
for i in np.where(np.linalg.norm(R-tip,axis=1)<J['near_m'])[0]:gone[i]=is_[skin.find(R[i].tolist())[1]]
sha={}
for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    fp=os.path.join(d,p+'fibres.bytes');b=open(fp,'rb').read();n2,k2=struct.unpack('<2i',b[:8]);assert (n2,k2)==(n,k),'poses differ in strands';f=np.frombuffer(b,'<f4',-1,8);rad=f[n*(k*3+3):];keep=~gone
    b=struct.pack('<2i',int(keep.sum()),k)+f[:n*k*3].reshape(n,-1)[keep].tobytes()+f[n*k*3:n*(k*3+3)].reshape(n,3)[keep].tobytes()+(rad if len(rad)!=n else rad[keep]).tobytes();open(fp,'wb').write(b)
    if not p:sha['fibres.bytes']=hashlib.sha256(b).hexdigest()
sha['skin_albedo.png']=hashlib.sha256(open(ip,'rb').read()).hexdigest()
for name,h in sha.items():meta,m=re.subn(r'("%s": ")\w+'%re.escape(name),lambda m_:m_[1]+h,meta);assert m,name
note='"nose_tidy": '+json.dumps({'_src':'nose_tidy.py '+os.path.basename(js)+': unbaked texels filled and nostrils in the leather colour in skin_albedo.png, hair on the nose leather taken away in all three poses','texels_filled':black,'texels_in_nostrils':int(done.sum()),'strands_removed':int(gone.sum())})
meta=re.sub(r'\s*\}\s*$',lambda m_:',\n '+note+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta);print('NOSE',note,'radii',len(rad),'strands',n)
