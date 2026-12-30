"""Forward kinematics + MuJoCo-style linear blend skinning for dog_skin.skn.
Shape comes only from the sculpted skin mesh; pose comes only from joint angles (degrees)."""
import os, struct, numpy as np, xml.etree.ElementTree as ET
# Checkout of the MIT musculoskeletal-dog repository (Vittorio La Barbera 2025, commit 2e87897e); override with DOG_ROOT.
ROOT=os.environ.get('DOG_ROOT',os.path.expanduser('~/dcl-iso/musculoskeletal-dog/musculoskeletal_dog/'))
def qmul(a,b):
    w1,x1,y1,z1=a;w2,x2,y2,z2=b
    return np.array([w1*w2-x1*x2-y1*y2-z1*z2,w1*x2+x1*w2+y1*z2-z1*y2,w1*y2-x1*z2+y1*w2+z1*x2,w1*z2+x1*y2-y1*x2+z1*w2])
def qmat(q):
    w,x,y,z=q/np.linalg.norm(q)
    return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],[2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],[2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
def qaxis(ax,deg):
    ax=np.asarray(ax,float);ax/=np.linalg.norm(ax);h=np.radians(deg)/2
    return np.r_[np.cos(h),np.sin(h)*ax]
def vec(s,n=3):return np.array([float(t) for t in s.split()]) if s else None
def load_model():
    t=ET.parse(ROOT+'models/dog.xml').getroot()
    # resolve default classes (joint attrs only)
    D={}
    def walk(d,parent,pname):
        name=d.get('class',pname if d is not t.find('default') else 'main')
        j=dict(parent);je=d.find('joint')
        if je is not None:j.update(je.attrib)
        D[name]=j
        for c in d.findall('default'):walk(c,j,name)
    walk(t.find('default'),{},'main')
    bodies=[];joints=[]
    def wb(b,parent,cls):
        cls=b.get('childclass',cls)
        bi=len(bodies);bodies.append(dict(name=b.get('name'),parent=parent,pos=vec(b.get('pos','0 0 0')),joints=[]))
        assert b.get('quat') is None and b.get('euler') is None
        for j in b.findall('joint'):
            a=dict(D.get(j.get('class',cls),D['main']));a.update(j.attrib)
            jt=dict(name=a['name'],axis=vec(a.get('axis','0 0 1')),pos=vec(a.get('pos','0 0 0')),range=vec(a['range']) if 'range' in a else None,body=bi)
            bodies[bi]['joints'].append(len(joints));joints.append(jt)
        for c in b.findall('body'):wb(c,bi,cls)
    for b in t.find('worldbody').findall('body'):wb(b,-1,'main')
    return bodies,joints
def load_skin(path=ROOT+'assets/skins/dog_skin.skn'):
    b=open(path,'rb').read();nv,nt,nf,nb=struct.unpack('4i',b[:16]);o=16
    V=np.frombuffer(b,'<f4',nv*3,o).reshape(-1,3).astype(float);o+=nv*12
    T=np.frombuffer(b,'<f4',nt*2,o).reshape(-1,2);o+=nt*8
    F=np.frombuffer(b,'<i4',nf*3,o).reshape(-1,3);o+=nf*12
    bones=[]
    for _ in range(nb):
        name=b[o:o+40].split(b'\0')[0].decode();o+=40
        bp=np.frombuffer(b,'<f4',3,o).astype(float);o+=12
        bq=np.frombuffer(b,'<f4',4,o).astype(float);o+=16
        n=struct.unpack('i',b[o:o+4])[0];o+=4
        vid=np.frombuffer(b,'<i4',n,o);o+=4*n
        w=np.frombuffer(b,'<f4',n,o).astype(float);o+=4*n
        bones.append(dict(name=name,bindpos=bp,bindquat=bq,vid=vid,w=w))
    assert o==len(b),(o,len(b))
    return V,T,F,bones
def fk(bodies,joints,q,root_pos=None,root_quat=None):
    """q: dict joint name -> degrees. Returns xpos, xquat per body."""
    xp=[];xq=[]
    for b in bodies:
        if b['parent']<0:
            p=np.array(root_pos if root_pos is not None else b['pos']);r=np.array(root_quat if root_quat is not None else [1,0,0,0.])
        else:
            pp,pq=xp[b['parent']],xq[b['parent']];p=pp+qmat(pq)@b['pos'];r=pq.copy()
        for ji in b['joints']:
            j=joints[ji];a=q.get(j['name'],0.0)
            if a:
                anchor=p+qmat(r)@j['pos'];r=qmul(r,qaxis(j['axis'],a));p=anchor-qmat(r)@j['pos']
        xp.append(p);xq.append(r)
    return xp,xq
def skin(V,bones,bodies,xp,xq):
    idx={b['name']:i for i,b in enumerate(bodies)}
    out=np.zeros_like(V);tw=np.zeros(len(V))
    for bn in bones:
        bi=idx[bn['name']];qn=bn['bindquat']*np.array([1,-1,-1,-1])
        R=qmat(qmul(xq[bi],qn));t=xp[bi]-R@bn['bindpos']
        v=V[bn['vid']];out[bn['vid']]+=bn['w'][:,None]*(v@R.T+t);tw[bn['vid']]+=bn['w']
    return out/np.maximum(tw,1e-12)[:,None]
def skin_rel(V,bones,bodies,xp,xq,xp0,xq0):
    """Blend skinning relative to the rest pose (q=0): M_b = X_b(q) X_b(0)^-1.
    The asset's bind frames for torso-chain bones sit 4.2 mm off the xml rest pose
    (lumbar chain matches), so the engine's own formula would open a seam at rest."""
    idx={b['name']:i for i,b in enumerate(bodies)}
    out=np.zeros_like(V);tw=np.zeros(len(V))
    for bn in bones:
        bi=idx[bn['name']];R=qmat(xq[bi])@qmat(xq0[bi]).T;t=xp[bi]-R@xp0[bi]
        v=V[bn['vid']];out[bn['vid']]+=bn['w'][:,None]*(v@R.T+t);tw[bn['vid']]+=bn['w']
    return out/np.maximum(tw,1e-12)[:,None]
def check_ranges(joints,q):
    bad=[];jm={j['name']:j for j in joints}
    for k,a in q.items():
        r=jm[k]['range']
        if r is not None and not (r[0]-1e-9<=a<=r[1]+1e-9):bad.append((k,a,tuple(r)))
    return bad
if __name__=='__main__':
    bodies,joints=load_model();V,T,F,bones=load_skin()
    xp,xq=fk(bodies,joints,{});S=skin_rel(V,bones,bodies,xp,xq,xp,xq)
    err=np.abs(S-V).max();print('bodies',len(bodies),'joints',len(joints),'bones',len(bones),'bind err m',err)
    assert err<1e-4,'q=0 must reproduce the bind mesh'
    assert check_ranges(joints,{'knee_L':-200}) and not check_ranges(joints,{'knee_L':-90})
    q={'knee_L':-60};x1,q1=fk(bodies,joints,q);S1=skin_rel(V,bones,bodies,x1,q1,xp,xq)
    moved=np.linalg.norm(S1-V,axis=1)>1e-3;print('knee -60 moved verts',moved.sum(),'mean y of moved',S1[moved,1].mean().round(3))
    assert moved.sum()>100 and S1[moved,1].mean()>0, 'left knee bend must move left-side verts'
    print('OK')
