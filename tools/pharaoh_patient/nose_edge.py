"""A clear border of the nose leather. usage: blender -b --factory-startup -P nose_edge.py -- <PatientVisuals folder> nose_edge.json nose_leather_<patient>.json
The old skin picture had smeared the border of the leather over 5 mm, so beside the scaly nose lay a smooth dark smudge without hair (N700), and on the Pharaoh
the leather's lower rim had greenish triangles (N701). On the finer picture of skin_room.py this draws the border again: leather turns into skin within edge_m,
along short streaks like hair that grows over it, and colours off the line from leather to coat are dropped. Where the shader's bumps fade out the picture carries them.
Only skin_albedo.png changes. Run it after skin_room.py and under_coat.py. It runs once (`nose_edge` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
from mathutils.kdtree import KDTree
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,raster
from eye_lids import load
ss=lambda t:(lambda u:u*u*(3-2*u))(np.clip(t,0,1))
def cells(q,seed):
    """Distance to the border between the cells of a jittered grid, in cells (0 = groove)."""
    c=np.floor(q-.5);f=np.full(len(q),9.);g=np.full(len(q),9.)
    for i in range(8):
        k=c+[i&1,i>>1&1,i>>2&1];h=np.stack([np.modf(np.abs(np.sin(k@v+seed)*43758.5453))[0] for v in([12.9,78.2,37.7],[39.3,11.1,83.2],[73.1,52.2,9.2])],1);r=np.linalg.norm(q-k-.2-.6*h,axis=1);m=r<f;g=np.where(m,f,np.minimum(g,r));f=np.where(m,r,f)
    return g-f
def main(d,js,lj):
    import bpy
    J=json.load(open(js));coat=np.array(json.load(open(lj))['coat_srgb'])/255;ip=os.path.join(d,'skin_albedo.png');mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"skin_room"' in meta and '"nose_edge"' not in meta,'needs the packed picture, once'
    S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)
    mid=X[np.abs(X[:,0])<.03];tip=mid[mid[:,2].argmax()];F=T[(np.linalg.norm(X[T]-tip,axis=2)<J['near_m']).all(1)];who,wt=raster(S[:,6:8],F,W,H);y,x=np.where(who>=0);p=(X[F[who[y,x]]]*wt[y,x][...,None]).sum(1);r=np.linalg.norm(p-tip,axis=1);K=A[y,x,:3].astype(float)
    leather=np.median(K[r<.012],0);way=coat-leather;t=(K-leather)@way/(way@way);lum=np.array([.2126,.7152,.0722])
    # smooth along the skin, not in the picture: the median of the nearest texels, so a small piece of the picture that was baked wrong follows its neighbours
    pick=np.random.default_rng(1).permutation(len(p))[::max(len(p)//30000,1)];kd=KDTree(len(pick))
    for i,j in enumerate(pick.tolist()):kd.insert(p[j],i)
    kd.balance();calm=np.array([np.median(t[pick[[q[1] for q in kd.find_n(p[j],J['calm_texels'])]]]) for j in pick.tolist()]);s=np.empty(len(p))
    for i in range(len(p)):q=kd.find_n(p[i],4);w=np.array([1/(a[2]+1e-4) for a in q]);s[i]=(w*calm[[a[1] for a in q]]).sum()/w.sum()
    k=np.where((s>.2)&(s<.8))[0];assert len(k)>50,'no border found';lo=np.where((s>.1)&(s<.2))[0][::3];hi=KDTree(len(lo))
    for i,j in enumerate(lo):hi.insert(p[j],i)
    hi.balance();far=np.where((s>.8)&(s<.9))[0][::7];wide=np.median([hi.find(p[j])[2] for j in far])/.7;gain=max(wide/J['edge_m'],1)
    out=(p-tip)/np.maximum(r,1e-6)[:,None];rg=np.random.default_rng(J['seed']);L,B=J['edge_streak_m'];u=np.stack([np.arctan2(out[:,1],out[:,0])*r/B,r/L],1);u0=np.floor(u).astype(int);v=ss(u-u0);tab=rg.random((256,256));h=lambda a,b:tab[(u0[:,0]+a)%256,(u0[:,1]+b)%256];streak=(h(0,0)*(1-v[:,0])+h(1,0)*v[:,0])*(1-v[:,1])+(h(0,1)*(1-v[:,0])+h(1,1)*v[:,0])*v[:,1]
    new=ss((s-.5+J['edge_uneven']*(2*streak-1))*gain+.5)[:,None]
    # the leather reaches to the first hairs: skin beside it without a root within bare_gap_m is leather, up to bare_reach_m from it
    Q=load(os.path.join(d,'fibres.bytes'))[0][:,0].astype(float);Q=Q[np.linalg.norm(Q-tip,axis=1)<J['near_m']+.005];root=KDTree(len(Q))
    for i,q in enumerate(Q.tolist()):root.insert(q,i)
    root.balance();on=s[pick]<.5;seen=np.zeros(len(pick),bool);todo=[int(np.where(on,r[pick],9).argmin())];seen[todo]=True   # the one piece of leather at the tip: pale lips and chin keep their picture
    while todo:
        for _,i,_ in kd.find_range(p[pick[todo.pop()]],J['same_piece_m']):
            if on[i] and not seen[i]:seen[i]=True;todo.append(i)
    L_=pick[seen];lt=KDTree(len(L_))
    for i,j in enumerate(L_.tolist()):lt.insert(p[j],i)
    lt.balance();gap=np.array([root.find(a)[2] for a in p[pick].tolist()]);gap=np.array([np.median(gap[[q[1] for q in kd.find_n(p[j],J['bare_calm_texels'])]]) for j in pick.tolist()]);r1=np.empty(len(p))
    for i in range(len(p)):q=kd.find_n(p[i],4);w=np.array([1/(a[2]+1e-4) for a in q]);r1[i]=(w*gap[[a[1] for a in q]]).sum()/w.sum()   # judged with its surroundings, or the border breaks into spots
    dl=np.array([lt.find(a)[2] for a in p.tolist()]);hair=ss((J['bare_gap_m']*(1+J['edge_uneven']*(2*streak-1))-r1)/J['edge_m']+.5);new=np.minimum(new[:,0],np.maximum(hair,ss((dl-J['bare_reach_m'])/J['edge_m'])))[:,None]
    mix=lambda q:leather*(1-q)+coat*q;shade=np.clip((K@lum)/np.maximum(mix(np.clip(t,0,1)[:,None])@lum,1e-3),.75,1.3)[:,None];C=mix(new)*shade
    a,b=J['bump_from_m'];groove=1-ss((cells(p/J['bump_m'],J['seed'])-.04)/.26);tone=J['groove_tone']+(J['groove_tone_pale']-J['groove_tone'])*ss((leather**2.2@lum-.02)/.06);C*=1-(groove*tone*ss((r-a)/(b-a))*(1-new[:,0]))[:,None];light=J['bump_light']+(J['bump_light_pale']-J['bump_light'])*ss((leather**2.2@lum-.02)/.06);C*=1+(light*(1-groove)*ss((r-a)/(b-a))*(1-new[:,0]))[:,None]
    w=ss((J['near_m']-r)/J['near_fade_m'])[:,None]*(1-ss((dl-J['bare_reach_m'])/J['border_fade_m']))[:,None];A[y,x,:3]=np.clip(K*(1-w)+C*w,0,1);im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
    got={'texels':int(len(x)),'leather_srgb':(leather*255).round().tolist(),'old_border_mm':round(float(wide)*1000,2)};print('NOSE EDGE',got,'leather texels before',int((s<.5).sum()),'after',int((new<.5).sum()))
    meta,c=re.subn(r'("skin_albedo.png": ")\w+',lambda m_:m_[1]+hashlib.sha256(open(ip,'rb').read()).hexdigest(),meta);assert c
    meta=re.sub(r'\s*\}\s*$',lambda m_:',\n "nose_edge": '+json.dumps({'_src':'nose_edge.py '+os.path.basename(js)+': border of the nose leather in skin_albedo.png',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
