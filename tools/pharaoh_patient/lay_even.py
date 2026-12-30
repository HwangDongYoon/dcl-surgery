"""An even lay where the hair lay in a tangle. usage: blender -b --factory-startup -P lay_even.py -- <PatientVisuals folder> lay_even.json
Between the Pharaoh's eyes the strands crossed like scattered straw (N694), and the grain that under_coat.py draws along them was a tangle too. There every
strand takes the direction that runs in from the ordered hair round it, in each pose from that pose's own hair. Root, length, bend and rise off the skin stay; no
strand is added or taken. Run it before under_coat.py. It runs once (`lay_even` in export.json)."""
import sys,os,re,json,struct,hashlib,numpy as np
from mathutils.kdtree import KDTree
unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-9)
def main(d,js):
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"lay_even"' not in meta,'already laid'
    def verts(p):b=open(p,'rb').read();n=struct.unpack('<i',b[:4])[0];return np.frombuffer(b,'<f4',n*8,8).reshape(n,8)
    def load(p):b=open(p,'rb').read();c,s=struct.unpack('<2i',b[:8]);return b,np.frombuffer(b,'<f4',c*s*3,8).reshape(c,s,3).astype(float)
    b,Q=load(os.path.join(d,'fibres.bytes'));E=verts(os.path.join(d,'eyes.bytes'))[:,:3];near=np.min([np.linalg.norm(Q[:,0]-E[E[:,0]*s>0].mean(0),axis=1) for s in(1,-1)],0);I=np.where(near<J['near_m']+.01)[0];t=KDTree(len(I))
    for a,i in enumerate(I):t.insert(Q[i,0].tolist(),a)
    t.balance();N=np.array([[a for _,a,_ in t.find_n(Q[i,0].tolist(),J['neighbours']+1)][1:] for i in I]);order=lambda u:np.linalg.norm(u[N].mean(1),axis=1);u=unit(Q[I,-1]-Q[I,0]);bad=(order(u)[N].mean(1)<J['order_below'])&(near[I]<J['near_m']);w=np.where(bad)[0];rg=np.random.default_rng(J['seed']);noise=rg.standard_normal((len(w),3))*J['uneven'];before=np.median(order(u)[w])
    for p in('','Poses/dorsal_relaxed','Poses/lateral'):
        fp=os.path.join(d,p,'fibres.bytes');b,q=load(fp);assert len(q)==len(Q);S=verts(os.path.join(d,p,'skin.bytes'));lo,hi=q[I,0].min(0)-.01,q[I,0].max(0)+.01;S=S[((S[:,:3]>lo)&(S[:,:3]<hi)).all(1)];k=KDTree(len(S))
        for i,v in enumerate(S[:,:3].tolist()):k.insert(v,i)
        k.balance();n=unit(S[[k.find(x)[1] for x in q[I,0].tolist()],3:6].astype(float));u=unit(q[I,-1]-q[I,0]);up=(u*n).sum(1);flat=unit(u-up[:,None]*n);flat[w]=0
        for _ in range(J['rounds']):m=flat[N[w]].sum(1);m-=(m*n[w]).sum(1,keepdims=True)*n[w];flat[w]=unit(m)
        m=flat[w]+noise;m=unit(m-(m*n[w]).sum(1,keepdims=True)*n[w]);to=m*np.sqrt(np.maximum(1-up[w]**2,0))[:,None]+n[w]*up[w][:,None];a=u[w];ax=np.cross(a,to);co=(a*to).sum(1)[:,None,None];r=q[I[w]]-q[I[w]][:,:1];ax_=ax[:,None]
        flip=co[:,0,0]<-.999;q[I[w]]=q[I[w]][:,:1]+r*co+np.cross(ax_,r)+ax_*(ax_*r).sum(-1,keepdims=True)/np.maximum(1+co,1e-3);q[I[w[flip]]]=load(fp)[1][I[w[flip]]]  # the turn from the old direction to the new one
        assert np.isfinite(q).all();nb=b[:8]+q.astype('<f4').tobytes()+b[8+q.size*4:];assert len(nb)==len(b);open(fp,'wb').write(nb)
        if not p:h=hashlib.sha256(nb).hexdigest();after=np.median(order(unit(q[I,-1]-q[I,0]))[w])
    meta=re.sub(r'("fibres\.bytes"\s*:\s*")[0-9a-f]{64}',lambda m_:m_[1]+h,meta);got={'strands_laid':len(w),'order_before':round(float(before),3),'order_after':round(float(after),3)};print('LAY EVEN',got);assert after>before
    meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "lay_even": '+json.dumps({'_src':'lay_even.py '+os.path.basename(js)+': direction of the strands between the eyes, all poses',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
