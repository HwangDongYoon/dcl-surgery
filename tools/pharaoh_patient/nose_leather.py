"""Colour and border of the nose leather. usage: blender -b --python nose_leather.py -- <PatientVisuals folder> nose_leather_<patient>.json
1. The Pharaoh's leather was baked sand-coloured with greenish flecks and read as stone. It takes the declared flesh colour; the flecks keep fleck_share of their
   contrast. 2. Between leather and coat lay a bare rim of coat-coloured skin with a stepped edge (clearest on the golden). The leather grows over it by grow_m
   and fades out over fade_m. Only skin_albedo.png changes: no skin point and no strand moves."""
import bpy,sys,os,re,json,struct,hashlib,numpy as np
from mathutils.kdtree import KDTree
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));ip=os.path.join(d,'skin_albedo.png')
mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"nose_leather"' not in meta,'already done'
b=open(os.path.join(d,'skin.bytes'),'rb').read();n,m=struct.unpack('<2i',b[:8]);S=np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float);T=np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3);X=S[:,:3]
im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)
mid=X[np.abs(X[:,0])<.03];tip=mid[mid[:,2].argmax()];c=X[T].mean(1);r=np.linalg.norm(c-tip,axis=1);q=np.where(r<J['near_m'])[0]
at=np.clip((S[T[q],6:8].mean(1)*[W,H]).astype(int),0,[W-1,H-1]);C=A[at[:,1],at[:,0],:3]
leather=np.median(C[r[q]<.012],0);coat=np.array(J['coat_srgb'])/255;t=lambda K:(K-leather)@(coat-leather)/((coat-leather)@(coat-leather));lead=t(C)<J['toward_coat']
# the one piece of leather at the tip: the lips have the same colour and stay as they are
P=np.unique(np.round(X*1e6).astype(np.int64),axis=0,return_inverse=True)[1].ravel()[T[q]]
e=np.sort(np.concatenate([P[:,[0,1]],P[:,[1,2]],P[:,[2,0]]]),1);o=np.tile(np.arange(len(q)),3);s=np.lexsort((e[:,1],e[:,0]));e,o=e[s],o[s];same=(e[1:]==e[:-1]).all(1);a,b_=o[:-1][same],o[1:][same];k=lead[a]&lead[b_];a,b_=a[k],b_[k];lab=np.arange(len(q))
while True:
    new=lab.copy();np.minimum.at(new,a,lab[b_]);np.minimum.at(new,b_,lab[a]);new=new[new]
    if (new==lab).all():break
    lab=new
Y=X[T[q]];area=np.linalg.norm(np.cross(Y[:,1]-Y[:,0],Y[:,2]-Y[:,0]),axis=1)/2;size=np.bincount(lab,area*lead,len(q));piece=lab==size.argmax()
# every texel of these faces with its place on the skin
tx,ty,pos,own=[],[],[],[]
for i,j in enumerate(q):
    U=S[T[j],6:8]*[W,H];lo=np.maximum(np.floor(U.min(0)-1).astype(int),0);hi=np.minimum(np.ceil(U.max(0)+1).astype(int),[W,H])
    gx,gy=np.meshgrid(np.arange(lo[0],hi[0]),np.arange(lo[1],hi[1]));gx,gy=gx.ravel(),gy.ravel();M=np.c_[U[1]-U[0],U[2]-U[0]];det=np.linalg.det(M)
    if abs(det)<1e-12 or not len(gx):continue
    w=(np.c_[gx+.5,gy+.5]-U[0])@np.linalg.inv(M).T;w=np.c_[1-w.sum(1),w];ok=w.min(1)>-.35;w=np.clip(w[ok],0,1);w/=w.sum(1,keepdims=True)
    tx.append(gx[ok]);ty.append(gy[ok]);pos.append(w@X[T[j]]);own.append(np.full(ok.sum(),i))
tx,ty,pos,own=map(np.concatenate,(tx,ty,pos,own));_,f=np.unique(ty.astype(np.int64)*W+tx,return_index=True);tx,ty,pos,own=tx[f],ty[f],pos[f],own[f];K=A[ty,tx,:3].copy();is_=piece[own]&(t(K)<J['toward_coat'])
# 1. colour: declared flesh, times what is left of the flecks
base=np.median(K[is_],0);out=K.copy()
if 'flesh_srgb' in J:
    light=K@[.2126,.7152,.0722];light=light/np.median(light[is_]);out[is_]=np.array(J['flesh_srgb'])/255*(1+(light[is_,None]-1)*J['fleck_share'])
# 2. border: nearest leather texel lends its colour, whole up to grow_m-fade_m, none beyond grow_m
idx=np.where(is_)[0];step=idx[::3];kd=KDTree(len(step))
for i,j in enumerate(step):kd.insert(pos[j],i)
kd.balance();grown=0
for i in np.where(~is_&(np.linalg.norm(pos-tip,axis=1)<J['near_m']))[0]:
    _,j,g=kd.find(pos[i])
    if g<J['grow_m']:u=np.clip((J['grow_m']-g)/J['fade_m'],0,1);u=u*u*(3-2*u);src=out[is_].mean(0) if g>J['grow_m']/2 else out[step[j]];out[i]=out[i]*(1-u)+src*u;grown+=1
A[ty,tx,:3]=np.clip(out,0,1);im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
h=hashlib.sha256(open(ip,'rb').read()).hexdigest();meta,k=re.subn(r'("skin_albedo.png": ")\w+',lambda m_:m_[1]+h,meta);assert k
note='"nose_leather": '+json.dumps({'_src':'nose_leather.py '+os.path.basename(js)+': colour and border of the nose leather in skin_albedo.png','leather_texels':int(is_.sum()),'border_texels':grown,'leather_srgb_before':(base*255).round().tolist(),'leather_srgb_after':(np.median(out[is_],0)*255).round().tolist()})
meta=re.sub(r'\s*\}\s*$',lambda m_:',\n '+note+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta);print('LEATHER',note)
