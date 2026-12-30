"""Hair over the gap at the corner of the mouth. usage: blender -b --factory-startup -P lip_hair.py -- <PatientVisuals folder> lip_hair.json
The lips stand apart only at their corner, so a lone dark oval lay in the coat and read as an eye (N714; the Pharaoh's gap is under the least size and stays). Strands rooted beside the gap now run
over it along the lay of the coat there, copying colour from their neighbours. All three poses get the same strands, moved with the head; no skin point moves.
They stand before the lid hair, which has to stay last. It runs once (`lip_hair` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
from mathutils.bvhtree import BVHTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from eye_lids import rd,load,save,lid_hair,unit,POSES
def main(d,js):
    import bpy
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"lip_hair"' not in meta,'already done'
    S,T=rd(os.path.join(d,'skin.bytes'));X=S[:,:3];g=S[np.abs(X[:,0])<.03][:,:3];tip=g[g[:,2].argmax()];Q,C,rad=load(os.path.join(d,'fibres.bytes'));k=Q.shape[1];lid=lid_hair(d,Q);rg=np.random.default_rng(J['seed'])
    im=bpy.data.images.load(os.path.join(d,'skin_albedo.png'));W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)[...,:3].mean(2)
    near=T[np.linalg.norm(X[T].mean(1)-tip,axis=1)<.16];ids,inv=np.unique(near,return_inverse=True);skin=BVHTree.FromPolygons(X[ids].tolist(),inv.reshape(-1,3).tolist());c=J['cell_m'];new,tint,got=[],[],{}
    for s in(-1,1):
        v=unit(np.array([-J['view'][0]*s,J['view'][1],J['view'][2]]));e0=unit(np.cross(v,[0,1.,0]));e1=np.cross(e0,v);z0,z1=tip[2]-J['behind_m'][1],tip[2]-J['behind_m'][0];y0,y1=tip[1]+J['height_m'][0],tip[1]+J['height_m'][1]
        def hit(a,b):
            o=a*e0+b*e1+mid+.2*v;p,n,f,_=skin.ray_cast(o.tolist(),(-v).tolist(),.4);return (None,0) if p is None else (np.array(p),f)
        mid=np.array([s*.03,(y0+y1)/2,(z0+z1)/2]);m=int(.045/c);G=np.zeros((2*m,2*m),bool);D=np.full((2*m,2*m),np.nan)
        for i in range(2*m):
            for j in range(2*m):
                p,f=hit((i-m)*c,(j-m)*c)
                if p is None:continue
                D[i,j]=(p-mid)@v
                if p[0]*s>.004 and z0<p[2]<z1 and y0<p[1]<y1:
                    t=near[f];uv=S[t,6:8].mean(0);G[i,j]=A[min(int(uv[1]*H),H-1),min(int(uv[0]*W),W-1)]<J['dark']
        # largest connected piece
        lab=np.where(G,np.arange(G.size).reshape(G.shape)+1,0)
        while True:
            q=lab.copy()
            for ax in(0,1):
                for r in(1,-1):q=np.maximum(q,np.roll(lab,r,ax))
            q=np.where(G,q,0)
            if (q==lab).all():break
            lab=q
        name='left' if s>0 else 'right'
        if not G.any():print('LIP HAIR',name,'no gap');continue
        big=np.bincount(lab[G]).argmax();G=lab==big;
        if G.sum()*c*c*1e6<J['least_gap_mm2']:print('LIP HAIR',name,'gap too small',round(G.sum()*c*c*1e6,1));continue
        gi=np.argwhere(G);want=int(len(gi)*c*c*1e6*J['hair_per_mm2']);P2=np.stack([(Q[:,0]-mid)@e0,(Q[:,0]-mid)@e1],1);ce=(gi.mean(0)-m)*c
        by=np.where((np.linalg.norm(P2-ce,axis=1)<J['beside_m']+np.ptp(gi,0).max()*c/2)&(np.abs((Q[:,0]-mid)@v)<.04)&(Q[:,0,0]*s>0))[0];by=by[by<len(Q)-lid];way=Q[by,-1]-Q[by,0];way=np.stack([way@e0,way@e1],1);n0=len(new)
        for _ in range(want):
            a=(gi[rg.integers(len(gi))]+rg.random(2)-m)*c;o=by[np.argsort(np.linalg.norm(P2[by]-a,axis=1))[:40]];w=unit(unit(way[np.isin(by,o)]).mean(0)+J['scatter']*rg.standard_normal(2));b=a.copy();e=a.copy();cell=lambda x:tuple(np.clip((x/c+m).astype(int),0,2*m-1))
            for _ in range(200):
                if not G[cell(b)]:break
                b=b-w*c
            for _ in range(200):
                if not G[cell(e)]:break
                e=e+w*c
            b=b-w*rg.uniform(*J['root_back_m']);db,de=D[cell(b)],D[cell(e+w*c*2)]
            if not np.isfinite(db+de) or abs(db-de)>.012:continue
            end=a+w*rg.uniform(*J['past_m']);L=np.linalg.norm(end-b);u=np.linspace(0,1,k);side=np.array([-w[1],w[0]])*J['bend']*L*rg.standard_normal();full=max(np.linalg.norm(e-b),1e-4)
            pl=b+u[:,None]*(end-b)+(u*u)[:,None]*side;dep=db+(de-db)*np.clip(u*L/full,0,1)+rg.uniform(*J['lift_m'])*np.sin(np.minimum(u*1.6,1.35)*np.pi/2)
            new.append(mid+pl[:,:1]*e0+pl[:,1:]*e1+dep[:,None]*v);tint.append(C[rg.choice(o)])
        got[name]={'gap_mm2':round(len(gi)*c*c*1e6,1),'strands':len(new)-n0,'middle':(mid+ce[0]*e0+ce[1]*e1).round(3).tolist()};print('LIP HAIR',name,got[name],'neighbours',len(by))
    if new:
        N=np.array(new);t=np.array(tint)
        for p in POSES:
            sh=0
            if p:R,_=rd(os.path.join(d,p+'skin.bytes'));o=ids[(np.abs(X[ids]-[0,(y0+y1)/2,(z0+z1)/2])<[.045,.04,.025]).all(1)];o=(R-S)[o][:,:3];sh=np.median(o,0);assert np.percentile(np.abs(o-sh).max(1),90)<.0005,'the head turned in '+p  # forelegs beside it move
            fp=os.path.join(d,p+'fibres.bytes');q,c_,r=load(fp);i=len(q)-lid;save(fp,np.concatenate([q[:i],N+sh,q[i:]]),np.concatenate([c_[:i],t,c_[i:]]),r)
        meta=re.sub(r'("fibres.bytes": ")\w+',lambda m_:m_[1]+hashlib.sha256(open(os.path.join(d,'fibres.bytes'),'rb').read()).hexdigest(),meta)
    meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "lip_hair": '+json.dumps({'_src':'lip_hair.py '+os.path.basename(js)+': hair over the gap at the corner of the mouth',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
