"""Claw on the first digit of the forepaws. usage: blender -b --factory-startup -P dew_claw.py -- <PatientVisuals folder> dew_claw.json
The digit was a bare knob without a claw (N752). A small curved cone is added to the skin of all three poses, turned with the skin round it; its picture
coordinates all point at one dark spot of the pads. The start-up caches have to be written again. It runs once (`dew_claw` in export.json)."""
import sys,os,re,json,hashlib,struct,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,POSES
unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12)
def claw(J,s):
    """Points, normals and triangles of one claw in the tied pose; s: -1 near leg, 1 far leg."""
    m=np.array([-s,1,1.]);n,k=J['rings'],J['around'];t=np.linspace(0,1,n);way=unit(np.array(J['way'])+t[:,None]*np.array(J['curve']));c=np.array(J['root_m'])+np.r_[[[0,0,0]],np.cumsum((way[1:]+way[:-1])/2*J['length_m']/(n-1),0)]
    side=unit(np.cross(way,np.array(J['curve'])));up=np.cross(side,way);a=np.arange(k)*2*np.pi/k;r=np.maximum(1-t**J['blunt'],0)**.75;r[-1]=.04
    P=c[:,None]+(r*J['wide_m'])[:,None,None]*np.cos(a)[None,:,None]*side[:,None]+(r*J['deep_m'])[:,None,None]*np.sin(a)[None,:,None]*up[:,None]
    i,j=np.mgrid[:n-1,:k];p,q=i*k+j,i*k+(j+1)%k;F=np.concatenate([np.stack([p,q,p+k],-1).reshape(-1,3),np.stack([q,q+k,p+k],-1).reshape(-1,3)]);P=P.reshape(-1,3)
    tip=len(P);P=np.r_[P,[c[-1]+way[-1]*2e-4]];F=np.r_[F,[[(n-1)*k+x,(n-1)*k+(x+1)%k,tip] for x in range(k)]];P*=m
    f=np.cross(P[F[:,1]]-P[F[:,0]],P[F[:,2]]-P[F[:,0]]);N=np.stack([np.bincount(F.ravel(),np.repeat(f[:,x],3),len(P)) for x in range(3)],1);N=unit(N)
    if (N[k*2:k*3]*(P[k*2:k*3]-(c*m)[2])).sum()<0:F,N=F[:,::-1],-N  # outward
    return P,N,F
def main(d,js):
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"dew_claw"' not in meta,'already done'
    import bpy
    sole=np.array(json.load(open(os.path.join(os.path.dirname(os.path.abspath(js)),'paw_form.json')))['soles']['pharaoh'][J['colour_from']]['mid']);S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float)
    im=bpy.data.images.load(os.path.join(d,'skin_albedo.png'));W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4);i=np.where(np.linalg.norm(X-sole,axis=1)<.015)[0];xy=np.clip((S[i,6:8]*[W,H]).astype(int),0,[W-1,H-1]);uv=S[i[A[xy[:,1],xy[:,0],:3].sum(1).argmin()],6:8]
    legs=[]
    for s in(-1,1):
        P,N,F=claw(J,s);r=np.linalg.norm(X-P[0],axis=1);assert r.min()<.004,('the claw is not on the leg',r.min());legs.append((P,N,F,np.where(r<.01)[0]))
    for q in POSES:
        p=os.path.join(d,q,'skin.bytes');S1,T1=read(p);assert (T1==T).all();Y=S1[:,:3].astype(float);new,tri=[S1],[T1];n=len(S1)
        for P,N,F,near in legs:
            a,c=X[near],Y[near];U,_,V=np.linalg.svd((a-a.mean(0)).T@(c-c.mean(0)));R=U@np.diag([1,1,np.sign(np.linalg.det(U@V))])@V;off=np.linalg.norm((a-a.mean(0))@R+c.mean(0)-c,axis=1).max();assert off<.004,off
            new.append(np.c_[(P-a.mean(0))@R+c.mean(0),N@R,np.repeat(uv[None],len(P),0)]);tri.append(F+n);n+=len(P)
        S2,T2=np.concatenate(new).astype('<f4'),np.concatenate(tri).astype('<i4');open(p,'wb').write(struct.pack('<2i',len(S2),T2.size)+S2.tobytes()+T2.tobytes());print('DEW CLAW',q or 'tied','points',len(S1),'to',len(S2))
    meta,n=re.subn(r'("skin.bytes": ")\w+',lambda m:m[1]+hashlib.sha256(open(os.path.join(d,'skin.bytes'),'rb').read()).hexdigest(),meta);assert n
    meta=re.sub(r'\s*\}\s*$',lambda m:',\n "dew_claw": '+json.dumps({'_src':'dew_claw.py '+os.path.basename(js)+': claw on the first digit of the forepaws','points_added':int(len(S2)-len(S1))})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
