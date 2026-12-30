"""Open nostrils and lips in the declared colour. usage: blender -b --python nostril.py -- <PatientVisuals folder> nostril_<patient>.json
The sculpted nostrils were shallow dents with folds that looked torn, in a flat plate (N227). They are filled from the leather around them, then an opening the shape of
a comma goes into the head: round in front beside the midline, narrowing into the slit under the wing. Points of the nose only; triangles, uv, coat and body stay. The two
ultrasound poses move the head as one stiff piece and take the same points. The Pharaoh's lips were baked dark grey and read as metal in the open mouth (N226)."""
import bpy,sys,os,re,struct,json,hashlib,numpy as np
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"nostrils"' not in meta,'already done'
b=open(os.path.join(d,'skin.bytes'),'rb').read();n,m=struct.unpack('<2i',b[:8]);S=np.frombuffer(b,'<f4',n*8,8).reshape(n,8).copy();T=np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3);X=S[:,:3].astype(float)
mid=X[np.abs(X[:,0])<.03];tip=mid[mid[:,2].argmax()].copy();tip[0]=J['middle_x_m'];mm=1e-3
near=np.where(np.linalg.norm(X-tip,axis=1)<.045)[0];key,first,inv=np.unique(np.round(X[near]*1e7).astype(np.int64),axis=0,return_index=True,return_inverse=True);inv=inv.ravel();P=X[near][first]-tip;N=len(P)
at=np.full(n,-1);at[near]=inv;F=at[T];F=F[(F>=0).all(1)];F=F[(F[:,0]!=F[:,1])&(F[:,1]!=F[:,2])&(F[:,2]!=F[:,0])]
e=np.concatenate([F[:,[0,1]],F[:,[1,2]],F[:,[2,0]]]);e=np.unique(np.sort(e,1),axis=0);i=np.r_[e[:,0],e[:,1]];j=np.r_[e[:,1],e[:,0]];deg=np.bincount(i,minlength=N)
def seg(p,a,c):t=np.clip(((p-a)@(c-a))/((c-a)@(c-a)),0,1);return np.linalg.norm(p-a-t[:,None]*(c-a),axis=1),t
def slit(p,rad):  # signed distance (m) to the comma: round front opening, then the slit along its bends; negative inside
    best=np.full(len(p),1.);u=np.linspace(0,1,25);B=np.c_[(1-u)**3,3*u*(1-u)**2,3*u*u*(1-u),u**3];L=B@np.array(J['line_mm'])*mm;R=B@np.array(J['radius_mm'])*mm*rad # one bend, no corners
    for k in range(len(L)-1):
        g,t=seg(p,L[k],L[k+1]);best=np.minimum(best,g-(R[k]+(R[k+1]-R[k])*t))
    return best
def flat(p):return np.c_[np.abs(p[:,0]),p[:,1]]
# 1. smooth sheet: the sculpted nostrils and their torn folds go; everything within fill_mm of the comma, in front, is filled from its surroundings
s=slit(flat(P),1);zone=(s<J['fill_mm']*mm)&(P[:,2]>-J['deep_mm']*mm)&(deg>0)
free=np.where(zone)[0];idx=np.full(N,-1);idx[free]=np.arange(len(free));print('points',N,'filled',len(free))
def lap(v):r=-v*deg[:,None];np.add.at(r,i,v[j]);return r/np.maximum(deg,1)[:,None]
def lapT(v):w=v/np.maximum(deg,1)[:,None];r=-w*deg[:,None];np.add.at(r,i,w[j]);return r
def solve(Q):
    A=lambda x:(lambda v:lapT(lap(v))[free])(np.concatenate([x,np.zeros((1,3))])[idx]);fix=Q.copy();fix[free]=0;rhs=-lapT(lap(fix))[free];x=Q[free].copy();r=rhs-A(x);p=r.copy();rr=(r*r).sum(0)
    for k in range(6000):
        q=A(p);al=rr/np.maximum((p*q).sum(0),1e-300);x+=al*p;r-=al*q;n2=(r*r).sum(0)
        if n2.max()<1e-20:break
        p=r+n2/np.maximum(rr,1e-300)*p;rr=n2
    print('solve steps',k,n2.max());o=Q.copy();o[free]=x;return o
Q=solve(P)
def normals(Q):
    c=np.cross(Q[F[:,1]]-Q[F[:,0]],Q[F[:,2]]-Q[F[:,0]]);r=np.zeros_like(Q)
    for k in range(3):np.add.at(r,F[:,k],c)
    return r/np.maximum(np.linalg.norm(r,axis=1),1e-30)[:,None]
# 2. carve: into the head along one direction that leans inwards, deep at once behind a round rim; the wing beside it swells a little
s=slit(flat(Q),1);front=(Q[:,2]>-J['deep_mm']*mm)&(deg>0);w=J['wall_mm']*mm;h=np.clip(-s/w,0,1);h=h*h*(3-2*h);Lr=np.array(J['line_mm'])*mm
g,t=seg(flat(Q),Lr[0],Lr[-1]);depth=(J['depth_mm'][0]+(J['depth_mm'][1]-J['depth_mm'][0])*t)*mm*h*front
rise=J['rim_mm']*mm*np.exp(-((s-.0012)/.0016)**2)*(s>-.0005)*front*(Q[:,2]>-.02)
side=np.sign(Q[:,0]);way=np.c_[-side*J['lean'][0],np.full(N,J['lean'][1]),-np.ones(N)];way/=np.linalg.norm(way,axis=1)[:,None];Q2=Q+way*depth[:,None]+normals(Q)*rise[:,None]
# the points of the sheet lie up to 1 mm apart: evened out round the rim, so that it runs round instead of from point to point
band=np.clip(1-np.abs(s)/(J['even_mm']*mm),0,1)*front*(deg>0)
for k in range(J['even_steps']):Q2+=.6*band[:,None]*lap(Q2)
moved=np.linalg.norm(Q2-P,axis=1)>1e-7;nn=normals(Q2);touch=moved.copy();np.logical_or.at(touch,i,moved[j]);print('moved',moved.sum(),'max mm',np.linalg.norm(Q2-P,axis=1).max()*1000)
k=touch[inv];g_=near[k];head=near[np.linalg.norm(X[near]-tip,axis=1)<.04];sign={}
for pose in sorted(os.listdir(os.path.join(d,'Poses')))+['']:
    f=os.path.join(d,'Poses',pose,'skin.bytes') if pose and not pose.endswith('.meta') else os.path.join(d,'skin.bytes') if not pose else None
    if not f:continue
    a=open(f,'rb').read();assert a[8+n*32:]==b[8+n*32:];Y=np.frombuffer(a,'<f4',n*8,8).reshape(n,8).copy();A0=X[head].mean(0);B0=Y[head,:3].mean(0,dtype=float)
    U_,_,V_=np.linalg.svd((X[head]-A0).T@(Y[head,:3]-B0));M_=U_@np.diag([1,1,np.sign(np.linalg.det(U_@V_))])@V_;rest=np.abs((X[head]-A0)@M_+B0-Y[head,:3]).max();assert rest<1e-5,(pose,rest)
    Y[g_,:3]=((Q2+tip)[inv[k]]-A0)@M_+B0;Y[g_,3:6]=nn[inv[k]]@M_;nb=a[:8]+Y.astype('<f4').tobytes()+a[8+n*32:];open(f,'wb').write(nb);sign['Poses/'+pose+'/skin.bytes' if pose else 'skin.bytes']=hashlib.sha256(nb).hexdigest()
ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);Wd,Ht=im.size;A=np.empty(Wd*Ht*4,'f4');im.pixels.foreach_get(A);A=A.reshape(Ht,Wd,4);lips=0
# 3. colour: the lips first, texels on the way from their colour to the coat's go along by their share; then the openings darken with their depth
if 'lip_srgb' in J:
    old=np.array(J['lip_from_srgb'])/255;box=T[np.linalg.norm(X[T].mean(1)-tip,axis=1)<J['lip_within_m']];M=np.zeros((Ht,Wd),bool)
    for f in box:
        U=S[f,6:8]*[Wd,Ht];lo=np.maximum(np.floor(U.min(0)).astype(int)-1,0);hi=np.ceil(U.max(0)).astype(int)+2;M[lo[1]:hi[1],lo[0]:hi[0]]=True
    w=np.clip(1-np.linalg.norm(A[...,:3]-old,axis=2)*255/J['lip_reach'],0,1)*M;A[...,:3]+=w[...,None]*(np.array(J['lip_srgb'])/255-old);lips=int((w>.5).sum())
I=np.zeros((Ht,Wd))
fs=T[(at[T]>=0).all(1)];fs=fs[(np.where(depth[at[fs]]>0,1,0).any(1))];D=depth[at[fs]]/(max(J['depth_mm'])*mm)
for f,dv in zip(fs,D):
    U=S[f,6:8]*[Wd,Ht];lo=np.maximum(np.floor(U.min(0)-1).astype(int),0);hi=np.minimum(np.ceil(U.max(0)+1).astype(int),[Wd,Ht]);gx,gy=np.meshgrid(np.arange(lo[0],hi[0]),np.arange(lo[1],hi[1]));gx,gy=gx.ravel(),gy.ravel();M=np.c_[U[1]-U[0],U[2]-U[0]]
    if abs(np.linalg.det(M))<1e-12 or not len(gx):continue
    c=(np.c_[gx+.5,gy+.5]-U[0])@np.linalg.inv(M).T;c=np.c_[1-c.sum(1),c];ok=c.min(1)>-.6;v=np.clip(c[ok]@dv,0,1);I[gy[ok],gx[ok]]=np.maximum(I[gy[ok],gx[ok]],v)
C=.9*np.minimum(I*1.6,1)[...,None];A[...,:3]=np.clip(A[...,:3]*(1-C)+np.array(J['inside_srgb'])/255*C,0,1);im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
sign['skin_albedo.png']=hashlib.sha256(open(ip,'rb').read()).hexdigest()
for name,h in sign.items():
    meta,c=re.subn(r'("'+re.escape(name)+r'"\s*:\s*")[0-9a-f]{64}',lambda m_:m_[1]+h,meta);print('hash',name,c);assert c or name.startswith('Poses')
note='"nostrils": '+json.dumps({'_src':'nostril.py '+os.path.basename(js)+': points and normals of the nose in all poses, skin_albedo.png','points_moved':int(moved.sum()),'moved_mm_max':round(float(np.linalg.norm(Q2-P,axis=1).max()*1000),2),'lip_texels':lips})
meta=re.sub(r'\s*\}\s*$',lambda m_:',\n '+note+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta);print('NOSTRILS',note)
