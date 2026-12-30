"""No ruled parting between neck and chest. usage: blender -b --factory-startup -P soft_part.py -- <PatientVisuals folder> soft_part.json
Where the golden's neck coat meets the chest coat, the two lays part along one line, and bare_hair.py had set half of its short hair there against the coat: the
line read as a fish bone (N915). Here every strand of the part takes the lay of one long strand picked at random close by, turned to its own skin. Away
from a parting all neighbours lie alike and nothing changes; on it the two sides mix. Root, length, colour and count stay. A strand that would enter
the skin keeps its old lay. Tied pose only: the other poses have a coat of their own. It runs once (`soft_part` in export.json). --demo runs the check."""
import sys,os,re,json,struct,hashlib,numpy as np
unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12)
def turn(a,b,v):  # v turned by the smallest rotation that takes unit a to unit b
    c=np.cross(a,b);d=(a*b).sum(-1)[...,None];s=lambda w:np.cross(c,w);return v+s(v)+s(s(v))/np.maximum(1+d,1e-3)
def main(d,js):
    from mathutils.kdtree import KDTree
    from mathutils.bvhtree import BVHTree
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"soft_part"' not in meta,'already done';rg=np.random.default_rng(J['seed'])
    b=open(os.path.join(d,'skin.bytes'),'rb').read();nv,ni=struct.unpack('<2i',b[:8]);S=np.frombuffer(b,'<f4',nv*8,8).reshape(nv,8).astype(float);T=np.frombuffer(b,'<i4',ni,8+nv*32).reshape(-1,3)
    f=os.path.join(d,'fibres.bytes');b=open(f,'rb').read();n,k=struct.unpack('<2i',b[:8]);Q=np.frombuffer(b,'<f4',n*k*3,8).reshape(n,k,3).astype(float);r=Q[:,0]
    lo,hi=np.array(J['box_m']);wide=J['near_m'];I=np.where(((r>lo)&(r<hi)).all(1))[0];W=np.where(((r>lo-2*wide)&(r<hi+2*wide)).all(1))[0];L=np.linalg.norm(np.diff(Q,axis=1),axis=2).sum(1)
    A=S[T,:3];C=A.mean(1);N=np.cross(A[:,1]-A[:,0],A[:,2]-A[:,0]);N*=np.sign((unit(N)*S[T,3:6].mean(1)).sum(1).mean());near=np.where(((C>lo-.1)&(C<hi+.1)).all(1))[0]
    bv=BVHTree.FromPolygons(S[:,:3].tolist(),T[near].tolist());P=unit(S[:,3:6]);vk=KDTree(nv)
    for i,x in enumerate(S[:,:3]):vk.insert(x,i)
    vk.balance();nrm=np.zeros((n,3));nrm[W]=[P[vk.find(x)[1]] for x in r[W]]
    coat=W[L[W]>J['coat_from_m']];kd=KDTree(len(coat))
    for i,j in enumerate(coat):kd.insert(r[j],i)
    def above(c):  # height of each point over the skin; farther than 0.1 m counts as 0.1
        h=[bv.find_nearest(x,.1) for x in c];return np.array([.1 if q[0] is None else (np.array(x)-np.array(q[0]))@unit(N[near[q[2]]]) for x,q in zip(c,h)])
    kd.balance();out=Q.copy();ways=unit(Q[:,-1]-Q[:,0]);took=kept=0;angle=[]
    for i in I:
        q=kd.find_range(r[i],2*wide)
        q=[h for h in q if nrm[coat[h[1]]]@nrm[i]>J['same_side']]
        if not q:continue
        g=np.array([np.exp(-.5*(h[2]/wide)**2) for h in q]);j=coat[q[rg.choice(len(q),p=g/g.sum())][1]]
        if ways[i]@ways[j]>J['alike'] and L[i]>J['coat_from_m']:continue
        c=turn(nrm[j],nrm[i],Q[j]-r[j])*(L[i]/L[j])+r[i];up=above(c[1:]);bad=up.min()<-J['inside_m'] or up.max()>min(max(above(Q[i,1:]).max(),0)+J['lift_m'],J['stand_m']) or (L[i]>J['long_m'] and unit(c[-1]-c[0])@ways[i]<J['long_turn'])
        if bad:kept+=1;continue
        out[i]=c;took+=1;angle.append(np.degrees(np.arccos(np.clip(unit(c[-1]-c[0])@ways[i],-1,1))))
    print('PART strands in the box',len(I),'laid anew',took,'of them long',int((L[I]>J['coat_from_m']).sum()),'kept, would enter the skin or stand off it',kept,'turned by p50 %.0f p90 %.0f deg'%tuple(np.percentile(angle,[50,90])))
    l2=np.linalg.norm(np.diff(out[I],axis=1),axis=2).sum(1);assert np.abs(l2-L[I]).max()<1e-4 and (out[:,0]==Q[:,0]).all()
    b=b[:8]+out.astype('<f4').tobytes()+b[8+n*k*12:];open(f,'wb').write(b);meta,m=re.subn(r'("fibres.bytes": ")\w+',lambda q:q[1]+hashlib.sha256(b).hexdigest(),meta,count=1);assert m
    meta=re.sub(r'\s*\}\s*$',lambda q:',\n "soft_part": '+json.dumps({'_src':'soft_part.py '+os.path.basename(js),'strands':took})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8',newline='\n').write(meta)
def demo():
    r=np.random.default_rng(1);a,b=unit(r.normal(size=(50,3))),unit(r.normal(size=(50,3)));v=r.normal(size=(50,3));k=(a*b).sum(1)>-.9;assert np.abs(turn(a,b,a)-b)[k].max()<1e-9 and np.abs(np.linalg.norm(turn(a,b,v),axis=1)-np.linalg.norm(v,axis=1))[k].max()<1e-9;print('demo ok')
if __name__=='__main__':
    if '--demo' in sys.argv:demo()
    else:main(*sys.argv[sys.argv.index('--')+1:][:2])
