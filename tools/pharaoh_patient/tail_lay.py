"""Hair of the tail along its lay. usage: blender -b --factory-startup -P tail_lay.py -- <PatientVisuals folder> tail_lay.json | paw_lay.json
Strands that left the top of the golden's tail steeply crossed the hair beneath them like pen strokes (N673). Every part of a strand that stands far off the lay of the hair
round it is turned toward that lay, in each pose from that pose's own hair. Roots, lengths, colours and count stay; no skin point moves. It runs once per json (its `note` in export.json).
paw_lay.json (N754) is the second run: short hair beside the pads of the Pharaoh's soles, which lay like scattered straw."""
import sys,os,re,json,hashlib,numpy as np
from mathutils.kdtree import KDTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from eye_lids import load,save,unit,POSES
from nose_edge import ss
def main(d,js):
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();key=J.get('note','tail_lay');assert f'"{key}"' not in meta,'already laid'
    Q,_,_=load(os.path.join(d,'fibres.bytes'));I=np.where(np.any([np.linalg.norm(Q[:,0]-c,axis=1)<J['near_m'] for c in J['near']],0) if 'near' in J else (np.abs(Q[:,0,0])<J['tail_x_m'])&(Q[:,0,2]<J['tail_z_m']))[0];a0,a1=J['turn_deg'];got={}
    for p in POSES:
        fp=os.path.join(d,p+'fibres.bytes');P,c,r=load(fp);P=P.copy();q=P[I].astype(float);seg=np.linalg.norm(np.diff(q,axis=1),axis=2,keepdims=True)
        for n in range(J['rounds']+1):
            D=np.diff(q,axis=1);u=unit(D);m=((q[:,1:]+q[:,:-1])/2).reshape(-1,3);v=u.reshape(-1,3);K=KDTree(len(m))
            for i,x in enumerate(m.tolist()):K.insert(x,i)
            K.balance();lay=unit(np.array([v[[i for _,i,_ in K.find_n(x,J['neighbours'])]].mean(0) for x in m.tolist()])).reshape(u.shape);ang=np.degrees(np.arccos(np.clip((u*lay).sum(-1),-1,1)));far=int((ang>a1).sum())
            if n==0:first=far
            if n==J['rounds']:break
            w=((1-J['keep'])*ss((ang-a0)/(a1-a0)))[...,None];q[:,1:]=q[:,:1]+np.cumsum(unit(u*(1-w)+lay*w)*seg,1)
        moved=np.linalg.norm(q[:,-1]-P[I,-1],axis=1);assert np.isfinite(q).all() and far<first;P[I]=q;save(fp,P,c,r);got[p.strip('/').split('/')[-1] or 'tied']=[first,far,int((moved>.005).sum())]
    print('TAIL LAY',len(I),got)
    meta,n=re.subn(r'("fibres.bytes": ")\w+',lambda m_:m_[1]+hashlib.sha256(open(os.path.join(d,'fibres.bytes'),'rb').read()).hexdigest(),meta);assert n
    meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "'+key+'": '+json.dumps({'_src':'tail_lay.py '+os.path.basename(js)+': hair that stood off the lay turned toward it','strands':len(I),'_parts':'parts of strands further off the lay than turn_deg before and after, and strands whose tip moved over 5 mm',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
