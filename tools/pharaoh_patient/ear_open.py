"""Inside of the golden's laid ears. usage: blender -b --factory-startup -P ear_open.py -- <PatientVisuals folder> ear_open.json
The open face of the ear was coat-coloured skin under a level coat, so it read as a square flat board (N370). This paints pale skin there, darker toward the
ear canal, with shallow lengthwise folds; the coat runs in from the outline in uneven points, and only fine sparse hair stays on the bare part.
Changes skin_albedo.png and takes the same strands out of all three poses (fewer strands to draw). No skin point moves, so caches hold.
Run it after skin_room.py and under_coat.py. It runs once (`ear_open` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
from mathutils.kdtree import KDTree
from mathutils.bvhtree import BVHTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,raster,POSES
from eye_lids import load,save,ss,unit
def main(d,js):
    import bpy
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"skin_room"' in meta and '"ear_open"' not in meta,'needs the packed picture, once'
    S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);B=J['box_m'];inn=(np.abs(X[:,0])>B['x'])&(X[:,1]<B['y'])&(X[:,2]>B['z'][0])&(X[:,2]<B['z'][1])
    ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)
    Q0,C,rad=load(os.path.join(d,'fibres.bytes'));k=Q0.shape[1];out=np.zeros(len(Q0),bool);bare=np.zeros(len(Q0));rg=np.random.default_rng(J['seed']);got={}
    for s in(-1,1):
        t=T[(inn&(X[:,0]*s>0))[T].all(1)];n=np.cross(X[t[:,1]]-X[t[:,0]],X[t[:,2]]-X[t[:,0]]);up=unit(n)[:,1]>J['facing'];assert up.sum()>200,'no open face'
        # outline of the open face as seen from above (creases inside the ear are no outline), away from the head
        top=t[up];hi=np.unique(top);xz=X[hi][:,[0,2]];mid=xz.mean(0);g=.001;lo=X[t].reshape(-1,3)[:,[0,2]].min(0)-6*g;P=X[t];h=np.linspace(0,1,6);dots=np.concatenate([P[:,0]*(1-a-b)+P[:,1]*a+P[:,2]*b for a in h for b in h if a+b<=1.001])[:,[0,2]]
        c=((dots-lo)/g).astype(int);G=np.zeros(c.max(0)+8,bool);G[c[:,0],c[:,1]]=True;near4=lambda Z:np.roll(Z,1,0)&np.roll(Z,-1,0)&np.roll(Z,1,1)&np.roll(Z,-1,1)
        for _ in range(2):G=G|~near4(~G)   # one cell wider: closes pinholes between the points
        rim=np.argwhere(G&~near4(G))*g+lo+g/2;M=np.stack([rim[:,0],0*rim[:,0],rim[:,1]],1);M=M[np.abs(M[:,0])>J['rim_from_x_m']];kd=KDTree(len(M))
        for j,p in enumerate(M):kd.insert((p[0],0,p[2]),j)
        kd.balance();ax=np.linalg.svd(xz-mid,full_matrices=False)[2]
        def cover(P):  # 0 on coat, 1 on bare skin
            r=np.array([kd.find((p[0],0,p[2]))[2] for p in P]);a=np.arctan2(P[:,2]-mid[1],(P[:,0]-mid[0])*s)*.05/J['streak_m'];n0=np.floor(a).astype(int);tab=np.random.default_rng(J['seed']+s).random(4096);f=ss(a-n0);jag=tab[n0%4096]*(1-f)+tab[(n0+1)%4096]*f
            return ss((r-J['coat_m']*(1+J['coat_uneven']*(2*jag-1)))/J['over_m'])
        who,wt=raster(S[:,6:8],top,W,H);y,x=np.where(who>=0);P=(X[top[who[y,x]]]*wt[y,x][...,None]).sum(1);w=cover(P);old=A[y,x,:3].astype(float)
        deep=1-ss((np.abs(P[:,0])-B['x'])/J['deep_m']);F=(np.array(J['flesh_srgb'])*(1-deep[:,None])+np.array(J['deep_srgb'])*deep[:,None])/255
        wide=np.percentile(np.abs(P[:,2]-mid[1]),97);v=(P[:,2]-mid[1])/wide;f=0
        for at,b in J['folds']:f=f+np.exp(-((v-at*(.4+.6*(1-deep)))/b)**2)
        g=np.random.default_rng(J['seed']).standard_normal((256,256));q=P[:,[0,2]]/J['mottle_m'];c=np.floor(q).astype(int);u=ss(q-c);G=lambda a,b:g[(c[:,0]+a)%256,(c[:,1]+b)%256];m=(G(0,0)*(1-u[:,0])+G(1,0)*u[:,0])*(1-u[:,1])+(G(0,1)*(1-u[:,0])+G(1,1)*u[:,0])*u[:,1]
        F=F*(1-J['fold_dark']*np.minimum(f,1))[:,None]*(1+J['mottle']*np.clip(m,-2,2))[:,None];A[y,x,:3]=np.clip(old*(1-w[:,None])+F*w[:,None],0,1)
        ids,inv=np.unique(top,return_inverse=True);tree=BVHTree.FromPolygons(X[ids].tolist(),inv.reshape(-1,3).tolist());lo,h=X[ids].min(0)-.003,X[ids].max(0)+.003;near=np.where(((Q0[:,0]>lo)&(Q0[:,0]<h)).all(1))[0];near=np.array([j for j in near if (tree.find_nearest(Q0[j,0].tolist())[3] or 0)<.0025])
        z=cover(Q0[near,0].astype(float));bare[near]=z;out[near]=rg.random(len(near))<J['thin']*z
        name='left' if s>0 else 'right';got[name]={'open_mm2':int(np.linalg.norm(n[up],axis=1).sum()/2*1e6),'texels':int(len(x)),'bare_share':round(float(w.mean()),2),'strands':int(len(near)),'strands_out':int(out[near].sum())};print('EAR OPEN',name,got[name],'mean before',(old.mean(0)*255).round(),'outline points',len(M))
    im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
    for p in POSES:
        fp=os.path.join(d,p,'fibres.bytes');Q,C,rad=load(fp);assert len(Q)==len(out);z=(1-J['short']*bare)[:,None,None];h=bare>0;Q=Q.copy();Q[h]=Q[h][:,:1]+(Q[h]-Q[h][:,:1])*z[h];save(fp,Q[~out],C[~out],rad)
    sha=lambda n:hashlib.sha256(open(os.path.join(d,n),'rb').read()).hexdigest()
    for n in('skin_albedo.png','fibres.bytes'):meta,c=re.subn(r'("'+re.escape(n)+r'": ")\w+',lambda m_:m_[1]+sha(n),meta);assert c
    meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "ear_open": '+json.dumps({'_src':'ear_open.py '+os.path.basename(js)+': skin and hair of the open face of the laid ears',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta);print('EAR OPEN strands left',int((~out).sum()))
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
