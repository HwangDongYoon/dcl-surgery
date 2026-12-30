"""Soft hairy edge for the white chest star of the Pharaoh. usage: blender -b --python star_edge.py -- <PatientVisualsPharaoh> star_s1.json
The white in skin_albedo.png ended in a hard saw-toothed line, and brown strands stood on white skin: the strands turned white over a wider band than the
skin did (2026-12-26). This paints short hairs across the edge into the texture, each white or tan by the share of white around its root, and gives the
strands of all three poses their colour by the same share. Only the marking in the box is touched; tail_s1.json does the same for the white tip of the tail (N337). Not repeatable on its own result: start from the committed files."""
import sys,os,re,json,struct,hashlib,numpy as np,bpy
from mathutils.kdtree import KDTree
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));rg=np.random.default_rng(437);lo,hi=np.array(J['box_m']);unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12)
meta=open(os.path.join(d,'export.json'),encoding='utf-8').read();name=J.get('entry','star_edge');assert name not in json.loads(meta),'already done'
b=open(os.path.join(d,'skin.bytes'),'rb').read();v,m=struct.unpack('<2i',b[:8]);S=np.frombuffer(b,'<f4',v*8,8).reshape(v,8).astype(float);T=np.frombuffer(b,'<i4',m,8+v*32).reshape(-1,3)
def load(p):
    b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);o=8+n*k*12;return b,o,np.frombuffer(b,'<f4',n*k*3,8).reshape(n,k,3),np.frombuffer(b,'<f4',n*3,o).reshape(n,3)
path=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(path);W,H=im.size;px=np.empty(W*H*4,'f4');im.pixels.foreach_get(px);px=px.reshape(H,W,4)
# texels of the region with their place on the body
inside=lambda p:((p>lo)&(p<hi)).all(-1)
at,pos,nrm=[],[],[]
for t in T[inside(S[T,:3].mean(1))]:
    u=S[t,6:8]*[W,H]-.5;a=np.floor(u.min(0)).astype(int);e=np.ceil(u.max(0)).astype(int)+1;g=np.stack(np.meshgrid(np.arange(a[0],e[0]),np.arange(a[1],e[1])),-1).reshape(-1,2)
    M=np.array([u[0]-u[2],u[1]-u[2]]).T
    if abs(np.linalg.det(M))<1e-9:continue
    w=(np.linalg.inv(M)@(g-u[2]).T).T;w=np.c_[w,1-w.sum(1)];ok=(w>-.35).all(1)  # a little over the border, for the padding beside a texture seam
    at.append(g[ok]);pos.append(w[ok]@S[t,:3]);nrm.append(w[ok]@S[t,3:6])
at=np.concatenate(at);pos=np.concatenate(pos);nrm=unit(np.concatenate(nrm));key,i=np.unique(at[:,1]*W+at[:,0],return_index=True);at=at[i];pos=pos[i];nrm=nrm[i];old=px[at[:,1],at[:,0],:3].astype(float)
sat=(old.max(1)-old.min(1))/np.maximum(old.max(1),1e-6);white=np.clip((J['tan_saturation']-sat)/(J['tan_saturation']-J['white_saturation']),0,1)
print('STAR texels',len(at),'white area share',white.mean().round(3))
if 'white_tone' in J:  # N355: the skin under the white was a cold grey-white and read as metal in the shade; it takes the cream of its own white hair. Run after the edge.
    new=old*(1+white[:,None]*(np.array(J['white_tone'])-1))
    if 'even' in J:  # N355, third step: single texels at full red and green turned mint green in the cool shade; they take the mean colour of the white, and part of the difference in brightness goes
        lum=old@np.array([.2126,.7152,.0722]);mean=np.average(old,axis=0,weights=white);new=old+white[:,None]*(mean*J['white_tone']*((lum/(mean@np.array([.2126,.7152,.0722])))**(1-J['even']))[:,None]-old);new/=np.maximum(new.max(1),1)[:,None]  # too bright: darker in the same hue, or the clipped red leaves green
    px[at[:,1],at[:,0],:3]=np.clip(new,0,1);im.pixels.foreach_set(px.ravel());im.filepath_raw=path;im.file_format='PNG';im.save()
    for f in [os.path.join(d,q,'fibres.bytes') for q in('','Poses/dorsal_relaxed','Poses/lateral')] if 'strand_tone' in J else []:  # the white hair itself; which strands are white is decided once, on the tied pose
        b,o,Q,c=load(f);n=c.copy();hit=np.where(inside(Q[:,0].astype(float))&(c@np.array([.2126,.7152,.0722])>.5))[0] if f.endswith(os.path.join(d,'','fibres.bytes')) else hit;n[hit]=c[hit]*np.array(J['strand_tone'],'f4');b=b[:o]+n.astype('<f4').tobytes()+b[o+n.size*4:];open(f,'wb').write(b)
        if f==os.path.join(d,'','fibres.bytes'):meta=re.sub(r'("fibres.bytes": ")\w+',lambda q:q[1]+hashlib.sha256(b).hexdigest(),meta);print('TONE strands',len(hit))
    meta=re.sub(r'("skin_albedo.png": ")\w+',lambda q:q[1]+hashlib.sha256(open(path,'rb').read()).hexdigest(),meta);meta=re.sub(r'\s*\}\s*$',lambda q:',\n "'+name+'": '+json.dumps({'_src':'star_edge.py '+os.path.basename(js),'texels':int((white>0).sum())})+'\n}\n',meta);json.loads(meta)
    open(os.path.join(d,'export.json'),'w',encoding='utf-8',newline='\n').write(meta);print('TONE',old[white>.9].mean(0).round(3),'to',new[white>.9].mean(0).round(3));sys.exit(0)
def tree(p):
    t=KDTree(len(p))
    for i,x in enumerate(p):t.insert(x,i)
    t.balance();return t
pick=rg.choice(len(at),min(len(at),J['samples']),replace=False);grid=tree(pos[pick]);wp=white[pick]
def around(p,turn,value,wide,only=None):  # mean of a value of the texels around p that face the same way (the throat lies on the chest)
    g_=grid if only is None else tree(pos[pick][only]);x_=value if only is None else value[only];f_=nrm[pick] if only is None else nrm[pick][only];out=np.zeros((len(p),)+x_.shape[1:])
    for i,x in enumerate(p):
        n=g_.find_range(x,2*wide) or [g_.find(x)];k=np.array([q[1] for q in n],int);g=np.exp(-.5*(np.array([q[2] for q in n])/wide)**2)*np.clip(f_[k]@turn[i],0,1)**2+1e-9;out[i]=np.tensordot(g,x_[k],1)/g.sum()
    return out
share=lambda p,turn:around(p,turn,wp,J['soft_m'])
files=[os.path.join(d,p,'fibres.bytes') for p in('','Poses/dorsal_relaxed','Poses/lateral')];_,_,Q,C=load(files[0]);r=Q[:,0].astype(float);near=np.where(inside(r))[0];lay=unit((Q[near,-1]-Q[near,0]).astype(float));rt=tree(r[near])
# painted hairs: roots on random texels near the edge, along the coat
sh=share(pos[pick],nrm[pick]);edge=np.where((sh>.002)&(sh<.998))[0];sp=np.ptp(pos,0)
hs=rg.choice(edge,J['hairs']);root=pos[pick][hs];col=(rg.random(len(hs))<np.clip((sh[hs]-.5)*J['contrast']+.5,0,1)).astype(float);dirs=np.array([lay[[q[1] for q in rt.find_n(x,8)]].mean(0) for x in root]);dirs=unit(dirs+.12*rg.normal(size=dirs.shape))
L=J['hair_m']*rg.uniform(J.get('shortest',.6),1.2,len(hs));steps=np.arange(0,1.0001,.05);pts=(root[:,None]+dirs[:,None]*(L[:,None,None]*(steps[None,:,None]-.3))).reshape(-1,3);own=np.repeat(np.arange(len(hs)),len(steps));pt=tree(pts)
sb=share(pos,nrm);band=np.where((sb>.004)&(sb<.996))[0]
new=old.copy();W1=around(pos[band],nrm[band],old[pick],J['colour_m'],wp>.97);T1=around(pos[band],nrm[band],old[pick],J['colour_m'],wp<.03);LUM=np.array([.2126,.7152,.0722]);M1=around(pos[band],nrm[band],old[pick]@LUM,J['near_m']) if J.get('grain') else None;print('STAR white',W1.mean(0).round(3),'tan',T1.mean(0).round(3),'band texels',len(band),'hairs',len(hs))
for j,i in enumerate(band):
    n=pt.find_n(pos[i],24);o=np.unique([own[q[1]] for q in n if q[2]<J['width_m']])
    if len(o)==0:continue
    w=J['streaks']*col[np.sort(o)[-J['top']:]].mean()+(1-J['streaks'])*np.clip((sb[i]-.5)*J['contrast']+.5,0,1);t=w*W1[j]+(1-w)*T1[j];new[i]=t*np.clip(old[i]@LUM/M1[j],J['least'],J['most']) if J.get('grain') else t  # grain: hairs of the skin picture stay as brightness round the mean of the place. A wide band without them read as paint, and with only the colour difference taken off a sooty rim ran round the star (2026-12-29)
px[at[:,1],at[:,0],:3]=np.clip(new,0,1);im.pixels.foreach_set(px.ravel());im.filepath_raw=path;im.file_format='PNG';im.save()
# strands: the same share decides, with colours of strands of that kind nearby
lum=np.array([.2126,.7152,.0722]);at_=tree(pos);sr=share(r[near],nrm[[at_.find(x)[1] for x in r[near]]]);pr=np.clip((sr-.5)*J['contrast']+.5,0,1);want=rg.random(len(near))<pr;is_white=C[near]@lum>.5;wi=np.where(is_white)[0]
A,B=tree(r[near][is_white]),tree(r[near][~is_white]);bi=np.where(~is_white)[0];change=np.where((want!=is_white)&((sr>.01)|is_white))[0];src={int(c):int((wi if want[c] else bi)[[q[1] for q in (A if want[c] else B).find_n(r[near][c],8)][rg.integers(8)]]) for c in change}
print('STAR strands in the box',len(near),'white before',is_white.sum(),'after',int(is_white.sum()+sum(1 if want[c] else -1 for c in change)))
for f in files:
    b,o,_,c=load(f);n=c.copy()
    for a,s in src.items():n[near[a]]=c[near[s]]
    b=b[:o]+n.astype('<f4').tobytes()+b[o+n.size*4:];open(f,'wb').write(b)
    if f==files[0]:meta=re.sub(r'("fibres.bytes": ")\w+',lambda q:q[1]+hashlib.sha256(b).hexdigest(),meta)
meta=re.sub(r'("skin_albedo.png": ")\w+',lambda q:q[1]+hashlib.sha256(open(path,'rb').read()).hexdigest(),meta)
meta=re.sub(r'\s*\}\s*$',lambda q:',\n "'+name+'": '+json.dumps({'_src':'star_edge.py '+os.path.basename(js),'strands_recoloured':len(src)})+'\n}\n',meta);json.loads(meta);open(os.path.join(d,'export.json'),'w',encoding='utf-8').write(meta)
