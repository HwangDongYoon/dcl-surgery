"""Claws on the four toes of every paw. usage: blender -b --factory-startup -P toe_claw.py -- <PatientVisuals folder> <golden|pharaoh> toe_claw.json
The toes ended in dark round caps without claws (N933). A curved cone from dew_claw.py is added at the front of each toe, in the skin of all three poses, turned with
the skin round it. The dark of the pads had been laid on along the sole's direction and ran up the front of each toe like a thimble: behind the pad the toe
takes the colour of the coat skin round it. The claw's picture coordinates point at one spot of horn colour. No point is moved; points are added at the end, so the start-up caches have
to be written again. It runs once (`toe_claw` in export.json)."""
import sys,os,re,json,hashlib,struct,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,raster,POSES
from nose_edge import cells,ss
from dew_claw import claw
def main(d,who,js):
    import bpy
    here=os.path.dirname(os.path.abspath(js));J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"toe_claw"' not in meta,'already done'
    soles=json.load(open(os.path.join(here,'paw_form.json')))['soles'][who];pads=json.load(open(os.path.join(here,'paw_j1.json')))[who];S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float)
    from mathutils.kdtree import KDTree
    ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4);claws=[];rg=np.random.default_rng(933)
    for name,s in soles.items():
        mid=np.array(s['mid']);B=np.array([s['across'],s['toward_toes'],s['out']],float);L=(X-mid)@B.T;half=np.array(s['half']);i=np.where(np.linalg.norm(X-mid,axis=1)<J['paint_near_m'])[0]
        F=T[(np.linalg.norm(X[T]-mid,axis=2)<J['paint_near_m']).all(1)];wh,wt=raster(S[:,6:8],F,W,H);v,u=np.where(wh>=0);p=(X[F[wh[v,u]]]*wt[v,u][...,None]).sum(1);c=A[v,u,:3].astype(float);dark=1-ss((c.mean(1)-J['dark'][0])/(J['dark'][1]-J['dark'][0]));pale=ss((c.mean(1)-J['pale'][0])/(J['pale'][1]-J['pale'][0]));l=(p-mid)@B.T
        back=ss((J['pad_back_m'][0]-l[:,2]+J['waver_m']*(2*cells(p/.003,933)-1))/(J['pad_back_m'][0]-J['pad_back_m'][1]))*(l[:,1]>J['toes_from_m']);todo=np.where((dark+pale>.02)&(back>.01))[0];src=np.where((dark<.01)&(pale<.01)&(l[:,2]<J['coat_back_m']))[0];warm=c[src,0]-c[src,2];src=src[warm>np.median(warm)];src=rg.permutation(src)[:20000];kd=KDTree(len(src))
        for i_,j in enumerate(src):kd.insert(p[j],i_)
        kd.balance();coat=np.array([c[src[[h[1] for h in kd.find_n(p[j],24)]]].mean(0) for j in todo]);coat*=(1+J['grain']*(2*cells(p[todo]/.0008,934)-1))[:,None];k=(back[todo]*np.minimum(1,(dark+pale)[todo]*4))[:,None];A[v[todo],u[todo],:3]=np.clip(c[todo]*(1-k)+coat*k,0,1);print('TOE FRONT',name,'texels',len(todo))
        xy=np.clip((S[i,6:8]*[W,H]).astype(int),0,[W-1,H-1]);e=np.linalg.norm(A[xy[:,1],xy[:,0],:3]*255-J['horn_srgb'],axis=1);assert e.min()<25,e.min();uv=S[i[e.argmin()],6:8]
        for x,y,a,_ in pads['fore' if s['fore'] else 'hind']['digits']:
            k=np.where((abs(L[:,0]-x*half[0])<J['middle']*a*half[0])&(L[:,2]>J['depth_m'][0])&(L[:,2]<J['depth_m'][1])&(L[:,1]>0)&(L[:,1]<2*half[1]))[0];front=L[k,1].max();top=k[L[k,1]>front-.001];root=np.array([x*half[0],front-J['sunk_m'],L[top,2].mean()+J['above_m']])
            P,N,F=claw({**J,'root_m':(mid+root@B).tolist(),'way':(np.array(J['way'])@B).tolist(),'curve':(np.array(J['curve'])@B).tolist()},-1);near=np.where(np.linalg.norm(X-P[0],axis=1)<J['near_m'])[0];assert len(near)>20,(name,len(near))
            claws.append((P,N,F,near,uv));print('CLAW',name,'root in the sole mm',(root*1e3).round(1),'skin points near',len(near))
    out=[]
    for q in POSES:
        p=os.path.join(d,q,'skin.bytes');S1,T1=read(p);assert (T1==T).all();Y=S1[:,:3].astype(float);new,tri=[S1],[T1];n=len(S1);worst=0
        for P,N,F,near,uv in claws:
            a,c=X[near],Y[near];U,_,V=np.linalg.svd((a-a.mean(0)).T@(c-c.mean(0)));R=U@np.diag([1,1,np.sign(np.linalg.det(U@V))])@V;worst=max(worst,np.percentile(np.linalg.norm((a-a.mean(0))@R+c.mean(0)-c,axis=1),90))  # single points of a fold beside the toe go farther
            new.append(np.c_[(P-a.mean(0))@R+c.mean(0),N@R,np.repeat(uv[None],len(P),0)]);tri.append(F+n);n+=len(P)
        assert worst<.004,worst
        S2,T2=np.concatenate(new).astype('<f4'),np.concatenate(tri).astype('<i4');out.append((p,struct.pack('<2i',len(S2),T2.size)+S2.tobytes()+T2.tobytes()));print('TOE CLAW',q or 'tied','claws',len(claws),'points',len(S1),'to',len(S2),'worst fit mm %.2f'%(worst*1e3))
    for p,b in out:open(p,'wb').write(b)
    im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save();meta,n=re.subn(r'("skin_albedo.png": ")\w+',lambda m:m[1]+hashlib.sha256(open(ip,'rb').read()).hexdigest(),meta);assert n
    meta,n=re.subn(r'("skin.bytes": ")\w+',lambda m:m[1]+hashlib.sha256(open(os.path.join(d,'skin.bytes'),'rb').read()).hexdigest(),meta,count=1);assert n
    meta=re.sub(r'\s*\}\s*$',lambda m:',\n "toe_claw": '+json.dumps({'_src':'toe_claw.py '+os.path.basename(js),'points_added':int(len(S2)-len(S1))})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8',newline='\n').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
