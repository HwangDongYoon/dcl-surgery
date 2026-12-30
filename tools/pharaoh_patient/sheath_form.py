"""Round sheath of the prepuce in the tied pose. usage: blender -b --factory-startup -P sheath_form.py -- <PatientVisuals folder> sheath_form.json
Tying the hind legs apart stretched the skin of the belly sideways and drew the tube into a tent with a sharp crest (N659). This raises its shoulders to the
round section it has in the relaxed pose. The crest keeps its line, no point is added, and the hair rooted there moves along. Only the tied pose changes.
Afterwards the start-up caches have to be written again. It runs once (`sheath_form` in export.json)."""
import sys,os,re,json,hashlib,struct,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read
from nose_edge import ss
from eye_lids import load,save
def normals(Y,T,w):
    c=np.cross(Y[T[:,1]]-Y[T[:,0]],Y[T[:,2]]-Y[T[:,0]]);n=np.stack([np.bincount(w[T].ravel(),np.repeat(c[:,i],3),w.max()+1) for i in range(3)],1);return (n/np.maximum(np.linalg.norm(n,axis=1,keepdims=True),1e-15))[w]
def main(d,js):
    from mathutils.bvhtree import BVHTree
    from mathutils.kdtree import KDTree
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"sheath_form"' not in meta,'already done'
    sp=os.path.join(d,'skin.bytes');S,T=read(sp);X=S[:,:3].astype(float);B=J['base_m'];(z0,z1),(s0,s1)=J['z_m'],J['smooth_z_m'];m=.02
    near=(np.abs(X[:,0])<B+m)&(X[:,2]>s0-m)&(X[:,2]<s1+m)&(X[:,1]>.06);F=T[near[T].any(1)];tree=BVHTree.FromPolygons(X.tolist(),F.tolist())
    xs=np.arange(-B-.012,B+.0121,.001);zs=np.arange(s0-.01,s1+.0101,.001);h=np.array([[(lambda r:r.y if r else np.nan)(tree.ray_cast((x,.5,z),(0,-1,0))[0]) for x in xs] for z in zs])
    assert np.isfinite(h).mean()>.8;h=np.where(np.isfinite(h),h,np.nanmin(h));a=np.abs(xs);L,R=np.abs(xs+B).argmin(),np.abs(xs-B).argmin();t=np.clip((xs+B)/(2*B),0,1);base=h[:,[L]]*(1-t)+h[:,[R]]*t
    crest=h[:,a<.004].max(1,keepdims=True);H=crest-base;form=base+np.maximum(H,0)/(1+(a/J['half_m'])**J['round'])
    w=ss(H/J['least_m']-1)*ss((zs-z0)/J['fade_m'])[:,None]*ss((z1-zs)/J['fade_m'])[:,None]*(1-ss((a-B+.004)/.01));D=(form-h)*w;area=(ss((zs-s0)/J['fade_m'])*ss((s1-zs)/J['fade_m']))[:,None]*(1-ss((a-B+.004)/.01))
    k=np.exp(-.5*(np.arange(-4,5)/1.5)**2);k/=k.sum()
    blur=lambda A:np.apply_along_axis(lambda v:np.convolve(np.pad(v,4,'edge'),k,'valid'),1,np.apply_along_axis(lambda v:np.convolve(np.pad(v,4,'edge'),k,'valid'),0,A))
    D,area=blur(D),blur(area);low=np.min([np.roll(np.roll(np.pad(h,1,'edge'),i,0),j,1)[1:-1,1:-1] for i in(-1,0,1) for j in(-1,0,1)],0)
    def at(A,p):
        u=np.clip((p[:,0]-xs[0])/.001,0,len(xs)-1.001);v=np.clip((p[:,2]-zs[0])/.001,0,len(zs)-1.001);i,j=v.astype(int),u.astype(int);f,g=v-i,u-j;q=A[i,j]*(1-f)*(1-g)+A[i+1,j]*f*(1-g)+A[i,j+1]*(1-f)*g+A[i+1,j+1]*f*g
        return np.where((p[:,0]>xs[0])&(p[:,0]<xs[-1])&(p[:,2]>zs[0])&(p[:,2]<zs[-1]),q,0)
    on=lambda p,far=1:1-ss((at(low,p)-p[:,1])/(far*J['deep_m'])-1)
    _,wd=np.unique(X.round(6),axis=0,return_inverse=True);wd=wd.ravel();n0=normals(X,T,wd);share=at(area,X)*on(X,4)*(X[:,1]>.06);Y=X.copy();Y[:,1]+=at(D,X)*on(X)*(X[:,1]>.06)
    # smoothing, one point per place
    t2=wd[T[(share[T]>0).any(1)]];E=np.concatenate([t2[:,[0,1]],t2[:,[1,2]],t2[:,[2,0]]]);E=np.unique(np.sort(E,1),axis=0);E=np.concatenate([E,E[:,::-1]]);M=wd.max()+1;first=np.zeros(M,int);first[wd]=np.arange(len(wd));P=Y[first];g=np.zeros(M);np.maximum.at(g,wd,share);deg=np.maximum(np.bincount(E[:,0],minlength=M),1)[:,None]
    for _ in range(J['smooth']):P+=(.5*g)[:,None]*(np.stack([np.bincount(E[:,0],P[E[:,1],c],M) for c in range(3)],1)/deg-P)
    # The walls of a small fold lie on each other but are not joined: smoothed one by one they came apart. Every point takes the mean way of all points near it.
    e=np.where(g>0)[0];way=P[e]-X[first][e];rest=X[first][e];K=KDTree(len(e));near=J['even_m']
    for i,x in enumerate(rest.tolist()):K.insert(x,i)
    K.balance()
    for m,x in enumerate(rest.tolist()):f=K.find_range(x,2*near);b=np.array([q[1] for q in f]);c=np.exp(-2*(np.array([q[2] for q in f])/near)**2);P[e[m]]=rest[m]+c@way[b]/c.sum()
    Y=np.where((share>0)[:,None],P[wd],Y);moved=np.linalg.norm(Y-X,axis=1);n1=normals(Y,T,wd);turn=share>0;v=n1[first]
    for _ in range(J['normal_passes']):v+=(.5*np.minimum(4*g,1))[:,None]*(np.stack([np.bincount(E[:,0],v[E[:,1],c],M) for c in range(3)],1)/deg-v)
    old=S[:,3:6].astype(float);v=v[wd]*np.sign((n0*old).sum(1,keepdims=True));seen=old+(v-old)*np.minimum(2*share,1)[:,None];seen/=np.maximum(np.linalg.norm(seen,axis=1,keepdims=True),1e-9)
    i=moved>2e-5;assert 1000<i.sum()<60000 and moved.max()<.03,(int(i.sum()),moved.max())
    S[i,:3]=Y[i];S[turn,3:6]=seen[turn];b=open(sp,'rb').read();open(sp,'wb').write(b[:8]+S.astype('<f4').tobytes()+b[8+S.size*4:])
    fp=os.path.join(d,'fibres.bytes');Q,C,r=load(fp);Q=Q.copy();q=Q[:,0].astype(float);dy=at(D,q)*on(q)*(q[:,1]>.06);Q[:,:,1]+=dy[:,None];save(fp,Q,C,r)
    got={'points':int(i.sum()),'moved_mm_p50_max':[round(float(v)*1e3,1) for v in(np.median(moved[i]),moved.max())],'strands':int((np.abs(dy)>2e-5).sum())};print('SHEATH',got)
    for f in('skin.bytes','fibres.bytes'):meta,n=re.subn(r'("%s": ")\w+'%re.escape(f),lambda m:m[1]+hashlib.sha256(open(os.path.join(d,f),'rb').read()).hexdigest(),meta);assert n
    meta=re.sub(r'\s*\}\s*$',lambda m:',\n "sheath_form": '+json.dumps({'_src':'sheath_form.py '+os.path.basename(js)+': round sheath in the tied pose',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
