"""Ropes that lie on the limb, and coat pressed flat under them. usage: blender -b --python rope_fit.py -- <PatientVisuals folder> rope_fit.json
A tie was a round ring at a radius that holds nearly all of the limb, so it stood up to 6 mm off the flat sides of the oval limb, and the coat went through it
without giving way: the ropes looked like loose rings on the fur (2026-12-27). This measures the outline of the limb under each of the two wraps, writes it as
`ring` into ties.json (LimbTies.cs draws the wraps along it), and lays the hair under the wraps down. Only the tied pose has ropes, so only its coat changes.
Roots, strand count, order, colours and radii stay; no skin point moves. It runs once: start from files without `rope_fit` in export.json."""
import sys,os,re,json,struct,hashlib,numpy as np
from mathutils.kdtree import KDTree
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"rope_fit"' not in meta,'the ropes are already fitted'
AROUND=48;B=J['band_m']
b=open(os.path.join(d,'skin.bytes'),'rb').read();n,ni=struct.unpack('<2i',b[:8]);X=np.frombuffer(b,'<f4',n*8,8).reshape(n,8)[:,:3].astype(float);T=np.frombuffer(b,'<i4',ni,8+n*32).reshape(-1,3)
f=os.path.join(d,'fibres.bytes');fb=open(f,'rb').read();m,k=struct.unpack('<2i',fb[:8]);Q=np.frombuffer(fb,'<f4',m*k*3,8).reshape(m,k,3).astype(float);Q0=Q.copy();moved=np.zeros(m,bool)
def hull(p):  # counter-clockwise convex hull, monotone chain
    p=p[np.lexsort((p[:,1],p[:,0]))]
    def half(q):
        h=[]
        for c in q:
            while len(h)>1 and (h[-1][0]-h[-2][0])*(c[1]-h[-2][1])-(h[-1][1]-h[-2][1])*(c[0]-h[-2][0])<=0:h.pop()
            h.append(c)
        return h[:-1]
    return np.array(half(p)+half(p[::-1]))
tp=os.path.join(d,'ties.json');ties=json.load(open(tp,encoding='utf-8'));got={}
for e in ties['ties']:
    c=np.array(e['centre']);a=np.array(e['axis']);a/=np.linalg.norm(a);R=e['radius'];s=(X-c)@a;r=np.linalg.norm(X-c-s[:,None]*a,axis=1)
    u=np.cross(a,[0,1,0] if abs(a[1])<.9 else [1,0,0]);u/=np.linalg.norm(u);v=np.cross(a,u);near=T[(r[T]<1.7*R).all(1)];ring=[];rad=[]
    for at in(-B/2,B/2):
        h=s[near]-at;cut=near[(h.min(1)<0)&(h.max(1)>=0)];P=[]
        for i,j in((0,1),(1,2),(2,0)):
            p,q=cut[:,i],cut[:,j];g=(s[p]-at)*(s[q]-at)<0;p,q=p[g],q[g];w=((at-s[p])/(s[q]-s[p]))[:,None];P.append(X[p]*(1-w)+X[q]*w)
        P=np.concatenate(P)-c;H=hull(np.stack([P@u,P@v],1));assert len(H)>8,e['name'];mid=(H.min(0)+H.max(0))/2;G=H-mid;G2=np.roll(G,-1,0);out=[]
        for t in np.arange(AROUND)*2*np.pi/AROUND:  # where the ray from the middle leaves the hull
            o=np.array([np.cos(t),np.sin(t)]);E=G2-G;den=o[0]*E[:,1]-o[1]*E[:,0];ok=np.abs(den)>1e-12;D=np.where(ok,den,1);L=(G[:,0]*E[:,1]-G[:,1]*E[:,0])/D;z=(G[:,0]*o[1]-G[:,1]*o[0])/D;hit=L[ok&(L>0)&(z>=-1e-9)&(z<=1+1e-9)];assert len(hit);out.append(hit.max())
        out=np.array(out);out=(np.roll(out,1)+2*out+np.roll(out,-1))/4+J['pad_m'];rad.append(out)
        for t,l in zip(np.arange(AROUND)*2*np.pi/AROUND,out):ring+=list(c+a*at+u*(mid[0]+l*np.cos(t))+v*(mid[1]+l*np.sin(t)))
    e['ring']=[round(float(x),5) for x in ring]
    root=Q[:,0]-c;rs=root@a;rr=np.linalg.norm(root-rs[:,None]*a,axis=1);L=np.where((np.abs(rs)<J['reach_m'])&(rr<1.7*R+.3*np.abs(rs)))[0]  # strands rooted on this limb; tail and thigh hair crosses the plane of the wraps too
    z=np.abs((Q[L]-c)@a);g=np.clip((z-B)/J['rise_m'],0,1);g=J['press']+(1-J['press'])*g*g*(3-2*g);g[:,0]=1;todo=(g<1).any(1);L=L[todo];g=g[todo]
    loc=np.where((np.abs(s)<.08)&(r<2.5*R))[0];tree=KDTree(len(loc))
    for i,x in enumerate(loc):tree.insert(X[x],i)
    tree.balance();lift=[]
    for i,w in zip(L,g):
        for j in range(1,k):
            if w[j]<1:
                p,_,h=tree.find(Q[i,j]);p=np.array(p);
                if abs((Q[i,j]-c)@a)<B:lift.append((h,h*w[j]))
                Q[i,j]=p+(Q[i,j]-p)*w[j]
    moved[L]=True;lift=np.array(lift)*1e3
    got[e['name']]={'ring_radius_mm_min_max':[round(float(np.min(rad))*1e3,1),round(float(np.max(rad))*1e3,1)],'round_ring_was_mm':round(R*1e3,1),'strands':len(L),'hair_height_under_rope_mm_p90':[round(float(x),1) for x in np.percentile(lift,90,axis=0)]};print('ROPE',e['name'],got[e['name']])
assert np.isfinite(Q).all() and (Q[:,0]==Q0[:,0]).all() and (Q[~moved]==Q0[~moved]).all()
nb=fb[:8]+Q.astype('<f4').tobytes()+fb[8+m*k*12:];assert len(nb)==len(fb);open(f,'wb').write(nb)
ties['_ring']='rope_fit.py: outline of the limb under the two wraps, 48 points each (x, y, z), counter-clockwise about the axis, with the pressed hair';tb=(json.dumps(ties,indent=1)+'\n').encode();open(tp,'wb').write(tb)
for name,x in(('fibres.bytes',nb),('ties.json',tb)):meta,q=re.subn(r'("'+re.escape(name)+r'"\s*:\s*")[0-9a-f]{64}',r'\g<1>'+hashlib.sha256(x).hexdigest(),meta);assert q==1,name
i=meta.rstrip().rindex('}');meta=meta[:i].rstrip()+',\n "rope_fit": '+json.dumps({'_src':'rope_fit.py: ropes along the outline of the limb, hair pressed under them','json':os.path.basename(js),'ties':got},ensure_ascii=False)+'\n}\n';json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
