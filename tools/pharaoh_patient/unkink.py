"""Lay hair again where it was bent sharply. usage: blender -b --python unkink.py -- <PatientVisuals folder> unkink_k1.json [--tied]
Where the skin is hollow (armpit, throat, between the thighs) the points of a strand were pushed off the skin one by one, some to one side of the hollow and
some to the other, so the strand became a zigzag; in the golden's armpit such strands looked like broken straw (2026-12-26). Every strand of such a region is
laid along the skin. Its length and height are limited to shares of the width of the hollow, for with one length and height everywhere the coat of the open
thigh became short and flat. A strand starts in the direction of the straight hair around the region (smoothed over neighbours on skin facing the same way), follows the
skin at a low height and ends where the skin folds. Tried before and seen in the app: relaxing the zigzag, copying one straight neighbour, and the mean of
six; each left hooked ends beside the near armpit or a bright fan in the far one, because the strands kept their full length off the skin.
The tail is left out: its feathers lie between the thighs, were taken for a hollow and lost up to a third of their length (N81, 2026-12-27).
Roots, colours and counts stay, in all three poses. --tied: the first pose only, for a quick look."""
import sys,os,re,json,struct,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree
d,js=sys.argv[sys.argv.index('--')+1:][:2];J=json.load(open(js));only='--tied' in sys.argv
meta=open(os.path.join(d,'export.json'),encoding='utf-8').read()
def rd(p):
    b=open(p,'rb').read();n,m=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',n*8,8).reshape(n,8).astype(float),np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3)
unit=lambda X:X/(np.linalg.norm(X,axis=-1,keepdims=True)+1e-12)
def bend(P):
    D=unit(np.diff(P,axis=1));return np.degrees(np.arccos(np.clip((D[:,1:]*D[:,:-1]).sum(2),-1,1)))
for p in('','Poses/dorsal_relaxed/','Poses/lateral/')[:1 if only else 3]:
    f=os.path.join(d,p+'fibres.bytes');b=open(f,'rb').read();n,k=struct.unpack('<2i',b[:8]);a=np.frombuffer(b,'<f4',-1,8).copy();Q=a[:n*k*3].reshape(n,k,3);R=Q.astype(float)
    V,T=rd(os.path.join(d,p+'skin.bytes'));tree=BVHTree.FromPolygons(V[:,:3].tolist(),T.tolist());VN=unit(V[:,3:6])
    def at(q,reach):  # nearest skin point with its smooth normal
        l,g,i,_=tree.find_nearest(q,reach)
        if l is None:return None
        t=T[i];w=1/(np.linalg.norm(V[t,:3]-np.array(l),axis=1)+1e-6);return np.array(l),unit(w@VN[t])
    B=bend(R).max(1);bent=B>J['bent_deg'];kd=KDTree(n)
    for i in range(n):kd.insert(R[i,0].tolist(),i)
    kd.balance();cand=set()
    for i in np.where(bent)[0]:cand.update(j for _,j,_ in kd.find_n(R[i,0].tolist(),J['region_n']))
    cand=np.array(sorted(cand));nb={i:[j for _,j,_ in kd.find_n(R[i,0].tolist(),J['region_n'])] for i in cand}
    tail=(np.abs(R[:,0,0])<J['tail_x_m'])&(R[:,0,2]<J['tail_z_m'])
    I=[i for i in cand if not tail[i] and (bent[i] or np.mean(bent[nb[i]])>=J['region_share'])];N=np.zeros((n,3));gap=np.full(n,float(J['gap_m']))
    for i in I:  # width of the hollow: nearest skin seen from the root, straight out and 45 degrees to four sides
        m=N[i]=at(R[i,0].tolist(),1)[1];s1=unit(np.cross(m,[1,0,0] if abs(m[0])<.7 else [0,1,0]));s2=np.cross(m,s1);o=(R[i,0]+m*.001).tolist()
        for v in(m,m+s1,m-s1,m+s2,m-s2):
            h=tree.ray_cast(o,unit(v).tolist(),J['gap_m'])
            if h[0] is not None:gap[i]=min(gap[i],h[3])
    I=np.array(I);inI=np.zeros(n,bool);inI[I]=True
    good=np.where(~inI)[0];kg=KDTree(len(good))
    for i in good:kg.insert(R[i,0].tolist(),int(i))
    kg.balance()
    L=np.linalg.norm(np.diff(R,axis=1),axis=2).sum(1);lie=unit(R[:,-1]-R[:,0]);dirs=np.zeros((n,3));cache={}
    def nrm(j):
        if inI[j]:return N[j]
        if j not in cache:cache[j]=at(R[j,0].tolist(),1)[1]
        return cache[j]
    for i in I:
        pick=[j for _,j,dist in kg.find_n(R[i,0].tolist(),J['look_at']) if dist<J['reach_m'] and nrm(j)@N[i]>J['same_way']][:J['mean_of']]
        v=lie[pick].sum(0) if pick else lie[i];v=v-(v@N[i])*N[i];dirs[i]=unit(v)
    for _ in range(J['smooth']):  # neighbours on skin facing the same way lie alike
        new=dirs.copy()
        for i in I:
            v=np.zeros(3)
            for j in nb.get(i,()):
                if inI[j] and N[j]@N[i]>J['same_way']:v+=dirs[j]
            v-=(v@N[i])*N[i]
            if np.linalg.norm(v)>1e-6:new[i]=unit(v)
        dirs=new
    rng=np.random.default_rng(J['seed']);r1=rng.normal(size=n);r2=rng.random(n);stop=0
    for i in I:
        q=dirs[i];m=N[i];q=q*np.cos(r1[i]*J['stray'])+np.cross(m,q)*np.sin(r1[i]*J['stray']);own=min(L[i],max(gap[i]*J['gap_share'],J['stub_m']));ds=own/(k-1);h1=min(gap[i]*J['height_share'],own*J['steep'])*(.3+.7*r2[i]);rise=own*J['rise_share']
        c=R[i,0].copy();P=[R[i,0]];pn=m
        for j in range(1,k):
            z=at((c+q*ds).tolist(),J['reach_m'])
            if z is None or z[1]@pn<J['fold']:break
            c,g=z;q=q-(q@g)*g;q=unit(q);pn=g;s=j*ds;P.append(c+g*(h1*(1-np.exp(-s/rise))))
        if len(P)<k:
            stop+=1
            if len(P)==1:P.append(R[i,0]+unit(q+m*.5)*J['stub_m'])
            P=np.array(P);w=np.linspace(0,len(P)-1,k);w0=np.minimum(w.astype(int),len(P)-2);P=P[w0]*(1-(w-w0))[:,None]+P[w0+1]*(w-w0)[:,None]
        Q[i]=P
    LN=np.linalg.norm(np.diff(Q[I].astype(float),axis=1),axis=2).sum(1);bb=bend(Q[I].astype(float))
    o=b[:8]+a.tobytes();open(f,'wb').write(o)
    if not p:sha=hashlib.sha256(o).hexdigest()
    print('UNKINK',p or 'tied','bent',int(bent.sum()),'laid',len(I),'of',n,'stop at a fold',stop,'length before/after',np.percentile(L[I],[10,50,90]).round(4)*1e3,np.percentile(LN,[10,50,90]).round(4)*1e3,'bend max p99',np.percentile(bb.max(1),99).round(),'total p90',np.percentile(bb.sum(1),90).round(),flush=True)
meta=re.sub(r'("fibres.bytes": ")\w+',lambda m:m[1]+sha,meta);note='"unkink": '+json.dumps({'_src':'unkink.py '+os.path.basename(js)+': regions of sharply bent strands laid along the skin, fibres.bytes of all three poses'})
if '"unkink"' not in meta:meta=re.sub(r'\s*\}\s*$',lambda m:',\n '+note+'\n}\n',meta)
json.loads(meta);open(os.path.join(d,'export.json'),'w',encoding='utf-8').write(meta)
