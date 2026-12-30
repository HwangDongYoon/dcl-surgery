"""Pads on the soles. usage: blender -b --python paw_pads.py -- <PatientVisuals folder> <golden|pharaoh> paw_j1.json
real.py paints the whole sole in one flat colour and leaves it bare. On a dog on its back the soles face the viewer, so a front paw read as a cut-off stump
(2026-12-26). This paints four digital pads and the three-lobed main pad dark into skin_albedo.png, gives the skin between them the colour of the coat
skin above the sole, and grows short hair there. Coat hair of the toes that would lie across a pad ends at the pad's edge (N102). No skin point moves. The new strands come first in fibres.bytes of all three poses and move with their
skin triangle (the app swaps those meshes, so counts must agree). It runs once: start from files without a `paw_pads` entry in export.json."""
import bpy,sys,os,re,json,struct,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
d,who,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));K=J[who];unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12);rg=np.random.default_rng(449)
def rd(p):
    b=open(p,'rb').read();n,m=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float),np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3)
def load(p):
    b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);f=np.frombuffer(b,'<f4',-1,8);return f[:n*k*3].reshape(n,k,3),f[n*k*3:n*(k*3+3)].reshape(n,3),f[n*(k*3+3):]
mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"paw_pads"' not in meta,'the pads are already there'
S,T=rd(os.path.join(d,'skin.bytes'));X=S[:,:3];Q,C,_=load(os.path.join(d,'fibres.bytes'));k=Q.shape[1];c=X[T].mean(1);cr=np.cross(X[T[:,1]]-X[T[:,0]],X[T[:,2]]-X[T[:,0]]);area=np.linalg.norm(cr,axis=1)/2;g=unit(cr);g*=np.sign((g*S[T,3:6].mean(1)).sum(1).mean())
ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4);sole=np.array(K['sole_srgb'])/255.
flat=np.abs(A[...,:3]-sole).max(2)<2.5/255;px=lambda uv:np.clip((uv*[W,H]).astype(int),0,[W-1,H-1]);at=px(S[T,6:8].mean(1));bare=flat[at[:,1],at[:,0]];vt=px(S[:,6:8]);vf=flat[vt[:,1],vt[:,0]];rim=vf[T].any(1)|bare  # rim: hairless triangles, the ring that runs from the sole's colour into the coat's included
new=np.zeros((H,W,3));hit=np.zeros((H,W),bool);paint=lambda c_:c_
tree=BVHTree.FromPolygons(X.tolist(),T.tolist());nq,nc,tri,bar=[],[],[],[];keep=np.ones(len(Q))  # share of its length that each coat strand keeps
def lobes(m):  # main pad: a rounded triangle, one lobe toward the toes and three behind
    x,y,a,b=m;return [[x,y+.22*b,.66*a,.76*b],[x-.46*a,y-.38*b,.5*a,.56*b],[x+.46*a,y-.38*b,.5*a,.56*b],[x,y-.36*b,.5*a,.6*b]]
def depth(p,L):  # 1 inside a pad, 0 outside, soft edge; p in the sole's frame
    w=1+J['waver']*np.sin(7*p[:,0]+3*np.sin(9*p[:,1]))*np.cos(8*p[:,1]);o=np.zeros(len(p));r=lambda e:np.sqrt(((p[:,0]-e[0])/e[2])**2+((p[:,1]-e[1])/e[3])**2)*w
    main=-np.log(sum(np.exp(-6*r(e)) for e in lobes(L['main'])))/6;q=np.minimum(main,np.min([r(e) for e in L['digits']],0));t=np.clip((1-q)/J['edge'],0,1);return t*t*(3-2*t)
for t in json.load(open(os.path.join(d,'ties.json')))['ties']:
    o=np.array(t['centre']);side=np.sign(o[0]);L=K['fore' if t['fore'] else 'hind'];q=np.where(bare&(np.linalg.norm(c-o,axis=1)<.2)&(c[:,0]*side>0))[0];m=np.median(c[q],0);q=q[np.linalg.norm(c[q]-m,axis=1)<.05]
    n=unit((g[q]*area[q][:,None]).sum(0));v=c[q].mean(0)-o;v=unit(v-(v@n)*n);u=np.cross(v,n);u*=-np.sign(u[0])*side;ext=lambda a:np.percentile((c[q]-m)@a,[.5,99.5]);ex,ey=ext(u),ext(v);mid=m+u*ex.mean()+v*ey.mean();hx,hy=np.ptp(ex)/2,np.ptp(ey)/2
    own=lambda P:np.stack([(P-mid)@u/hx,(P-mid)@v/hy],1)
    # skin colour above the sole: the coat's skin within 25 mm that is not sole and not claw
    r=np.where(~bare&(np.linalg.norm(c-m,axis=1)<.05))[0];a=A[at[r,1],at[r,0],:3];a=a[a.max(1)>.3];K_=np.median(a,0);skin=K_*J['between']
    foot=np.where((np.linalg.norm(c-m,axis=1)<.075)&(c[:,0]*side>0))[0]  # every triangle of the paw: only texels of the sole's colour change
    for i in foot:
        U=S[T[i],6:8]*[W,H]-.5;lo=np.maximum(np.floor(U.min(0)).astype(int),0);hi=np.minimum(np.ceil(U.max(0)).astype(int),[W-1,H-1]);gx,gy=np.meshgrid(np.arange(lo[0],hi[0]+1),np.arange(lo[1],hi[1]+1));gx,gy=gx.ravel(),gy.ravel()
        M=np.stack([U[0]-U[2],U[1]-U[2]],1)
        if abs(np.linalg.det(M))<1e-9:continue
        ab=np.linalg.solve(M,(np.stack([gx,gy],1)-U[2]).T).T;w=np.stack([ab[:,0],ab[:,1],1-ab.sum(1)],1);ok=(w>-.6).all(1);w=np.clip(w[ok],0,1);w/=w.sum(1,keepdims=True);gx,gy=gx[ok],gy[ok];p=depth(own(w@X[T[i]]),L)[:,None];inside=(ab[ok]>=0).all(1)&(ab[ok].sum(1)<=1)
        o_=A[gy,gx,:3];t_=np.clip((o_-sole)@(K_-sole)/((K_-sole)@(K_-sole)),0,1)[:,None]  # 0 sole colour, 1 coat skin; between them the old soft edge
        on=np.linalg.norm(o_-sole-t_*(K_-sole),axis=1)<.06  # a mix of just these two, not a claw
        z=(flat[gy,gx]|((o_.max(1)>.3)&(t_[:,0]<.97)&(rim[i]|(on&(t_[:,0]<.8)))))&(~hit[gy,gx]|inside);new[gy[z],gx[z]]=(p*np.array(J['pad_srgb'])/255+(1-p)*((1-t_)*skin+t_*o_))[z];hit[gy[z],gx[z]]=True
    j=np.where((np.linalg.norm(Q[:,0]-m,axis=1)<J['toe_hair_m'])&(Q[:,0,0]*side>0))[0];P=Q[j].astype(float).reshape(-1,3);over=((depth(own(P),L)>.3)&((P-mid)@n>-J['pad_deep_m'])).reshape(-1,k);over[:,0]=False;hitp=over.any(1);keep[j[hitp]]=np.minimum(keep[j[hitp]],np.maximum((over[hitp].argmax(1)-.5)/(k-1),J['least']));print('PADS',t['name'],'coat strands over a pad',int(hitp.sum()),'of',len(j),'length left',np.round(np.percentile(keep[j[hitp]],[5,50,95]),2) if hitp.any() else '-')
    q=foot[rim[foot]];e=q[depth(own(c[q]),L)<.3];want=int(round(area[e].sum()*J['hair_per_m2']));n0=len(nq);near=np.where(np.linalg.norm(Q[:,0]-m,axis=1)<.05)[0]
    b=np.sort(rg.random((want,2)),1);b=np.stack([b[:,0],b[:,1]-b[:,0],1-b[:,1]],1)
    for a_,w in zip(rg.choice(e,want,p=area[e]/area[e].sum()),b):
        x=w@X[T[a_]];nn=g[a_]
        if nn@n<-.2 or depth(own(x[None]),L)[0]>.3:continue
        lay=unit(v+J['uneven']*rg.standard_normal(3));lay=unit(lay-(lay@nn)*nn);hl=J['hair_m']*rg.uniform(J['short'],1);f=np.arange(k)/(k-1);y=x+nn*2e-5+hl*(f[:,None]*lay+J['rise']*(f*f)[:,None]*nn)
        for s_ in range(1,k):
            h=tree.ray_cast((y[s_]+n*J['over_m']).tolist(),(-n).tolist(),J['over_m'])[0]
            if h is not None:y[s_]=np.array(h)+n*1e-4
        if np.linalg.norm(np.diff(y,axis=0),axis=1).sum()>1.6*hl:continue
        nq.append(y);nc.append(C[rg.choice(near)]);tri.append(a_);bar.append(w)
    print('PADS',t['name'],'sole mm2',round(area[q].sum()*1e6),'half width and length mm',round(hx*1e3,1),round(hy*1e3,1),'skin between sRGB',(skin*255).round(),'strands',len(nq)-n0,'of',want)
for _ in range(6):  # texels of the sole's colour that no triangle covers (seam margins)
    for a,b in((0,1),(0,-1),(1,1),(1,-1)):
        h2=np.roll(hit,b,a);z=flat&~hit&h2;new[z]=np.roll(new,b,a)[z];hit|=z
gr=rg.standard_normal((H,W));gr=(gr+sum(np.roll(gr,b,a) for a in(0,1) for b in(1,-1)))/5**.5;A[hit,:3]=np.clip(new[hit]*(1+J['grain']*gr[hit])[:,None],0,1)
print('PADS texels painted',int(hit.sum()),'left in the old colour',int((flat&~hit).sum()))
im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
nq=np.array(nq);nc=np.array(nc,'<f4');tri=np.array(tri);bar=np.array(bar)
def frame(Y):
    B=Y[T[tri]];u=unit(B[:,1]-B[:,0]);n=unit(np.cross(B[:,1]-B[:,0],B[:,2]-B[:,0]));return np.stack([u,np.cross(n,u),n],1),(B*bar[:,:,None]).sum(1)
cutj=np.where(keep<1)[0];at_=np.arange(k)*keep[cutj][:,None];i0=np.minimum(at_.astype(int),k-2);w0=(at_-i0)[:,:,None].astype('f4');row=np.arange(len(cutj))[:,None]
F0,x0=frame(X);rel=np.einsum('nij,nkj->nki',F0,nq-x0[:,None]);sha={}
for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    Y,t2=rd(os.path.join(d,p+'skin.bytes'));assert (t2==T).all();F,x=frame(Y[:,:3]);y=np.einsum('nij,nki->nkj',F,rel)+x[:,None];q,cc,r=load(os.path.join(d,p+'fibres.bytes'));q=q.copy();z=q[cutj];q[cutj]=(1-w0)*z[row,i0]+w0*z[row,i0+1];q=np.concatenate([y,q]);cc=np.concatenate([nc,cc])
    b=struct.pack('<2i',len(q),k)+q.astype('<f4').tobytes()+cc.astype('<f4').tobytes()+r.tobytes();open(os.path.join(d,p+'fibres.bytes'),'wb').write(b);print('PADS',p or 'tied','strands in all',len(q))
    if not p:sha['fibres.bytes']=hashlib.sha256(b).hexdigest()
sha['skin_albedo.png']=hashlib.sha256(open(ip,'rb').read()).hexdigest()
for f,h in sha.items():meta,nn=re.subn(r'("%s": ")\w+'%re.escape(f),lambda m_:m_[1]+h,meta);assert nn,f
note='"paw_pads": '+json.dumps({'_src':'paw_pads.py '+who+' '+os.path.basename(js)+': dark pads in skin_albedo.png, hair between them first in fibres.bytes of all three poses','strands':len(nq),'coat strands ended at a pad':len(cutj)})
meta=re.sub(r'\s*\}\s*$',lambda m_:',\n '+note+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
