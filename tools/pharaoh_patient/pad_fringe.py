"""Hair over the edge of the carpal pads. usage: blender -b --factory-startup -P pad_fringe.py -- <PatientVisuals folder> pad_fringe.json
carpal_pad.py ended the coat at the leather, so the pad looked cut out with a knife. Part of the hair rooted round it is laid over the edge, on the skin of
each pose. Count, roots and colours stay; no skin point moves. It runs once, after carpal_pad.py (`pad_fringe` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read
from eye_lids import load,save,unit,POSES
def main(d,js):
    J=json.load(open(js));pad=json.load(open(os.path.join(os.path.dirname(os.path.abspath(js)),'carpal_pad.json')));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"carpal_pad"' in meta and '"pad_fringe"' not in meta,'needs carpal_pad.py, and runs once'
    R=pad['radius_m'];S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);Q,_,_=load(os.path.join(d,'fibres.bytes'));g=np.random.default_rng(J['seed']);sets=[]
    for s in(-1,1):
        c=np.array(pad['centre_m'])*[s,1,1];i=np.linalg.norm(X-c,axis=1).argmin();r=np.linalg.norm(Q[:,0]-c,axis=1);j=np.where((r>=R)&(r<R+J['ring_m']))[0];j=j[g.random(len(j))<J['share']];sets.append((i,j,g.uniform(*J['over_m'],len(j)),np.radians(J['swing_deg'])*g.uniform(-1,1,len(j))))
    n=sum(len(x[1]) for x in sets);assert n>60,n
    for q in POSES:
        Y,_t=read(os.path.join(d,q,'skin.bytes'));fp=os.path.join(d,q+'fibres.bytes');P,c_,r_=load(fp);P=P.copy();k=P.shape[1];t=np.linspace(0,1,k)[None,:,None]
        for i,j,over,turn in sets:
            c=Y[i,:3].astype(float);F=T[(np.linalg.norm(Y[T,:3]-c,axis=2)<.03).all(1)];tree=BVHTree.FromPolygons(Y[:,:3].tolist(),F.tolist());a=P[j,0].astype(float);v=c-a;l=np.linalg.norm(v,axis=1);up=unit(Y[i,3:6].astype(float));v=unit(v);v=v*np.cos(turn)[:,None]+np.cross(up,v)*np.sin(turn)[:,None]
            w=a[:,None]+t*v[:,None]*(np.maximum(l-R,0)+over)[:,None,None];lift=J['lift_m'][0]+(J['lift_m'][1]-J['lift_m'][0])*np.linspace(0,1,k)
            for m in range(len(j)):
                for h in range(1,k):x,nn,_,_=tree.find_nearest(w[m,h].tolist());P[j[m],h]=np.array(x)+np.array(nn)*(1 if np.dot(nn,up)>0 else -1)*lift[h]
        assert np.isfinite(P).all();save(fp,P,c_,r_)
    print('PAD FRINGE strands',n);meta,f=re.subn(r'("fibres.bytes": ")\w+',lambda m:m[1]+hashlib.sha256(open(os.path.join(d,'fibres.bytes'),'rb').read()).hexdigest(),meta);assert f
    meta=re.sub(r'\s*\}\s*$',lambda m:',\n "pad_fringe": '+json.dumps({'_src':'pad_fringe.py '+os.path.basename(js)+': hair over the edge of the carpal pads','strands':n})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
