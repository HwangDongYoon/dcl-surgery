"""Smoother shading of the stretched groin and flank skin. usage: blender -b --python groin_shade.py -- <PatientVisuals folder> groin_shade.json | groin_fold.json | chest_fold.json | flank_fold.json
The pose stretches the skin between thigh and belly, and the mesh keeps ripples of 1 to 1.5 mm there. In light that only grazes the flank they showed as dark
scratches (stage 13, 2026-12-27; the same with shadows off, and no relief map is in use). This turns the vertex normals toward their neighbours' average.
A real fold, where the skin turns further than fold_deg, keeps its shading. Positions, triangles and uv stay, so the coat, the drapes and the wound do not move. It runs once per pose: start from files without the note of that json in export.json.
groin_fold.json (N149) is the second run: the crease between far thigh and belly, where the mesh is crumpled and folded over itself, with its folds smoothed too.
chest_fold.json (N156) is the third run: breastbone and armpits, pleated by the pose with the forelimbs forward."""
import sys,os,re,json,struct,hashlib,numpy as np
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();key=J.get('note','groin_shade');assert f'"{key}"' not in meta,'the groin is already smoothed'
def ramp(a,lo,hi,f):return np.clip((a-lo+f)/f,0,1)*np.clip((hi+f-a)/f,0,1)
got={}
for pose in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    f=os.path.join(d,pose+'skin.bytes');b=open(f,'rb').read();n,ni=struct.unpack('<2i',b[:8]);assert len(b)==8+n*32+ni*4
    v=np.frombuffer(b,'<f4',n*8,8).reshape(n,8).copy();t=np.frombuffer(b,'<i4',ni,8+n*32).reshape(-1,3)
    _,first,inv=np.unique(np.round(v[:,:3]*1e5).astype(np.int64),axis=0,return_index=True,return_inverse=True);inv=inv.ravel();m=len(first);T=inv[t]  # one point per place: uv seams split it
    N=np.zeros((m,3));np.add.at(N,inv,v[:,3:6].astype(float));N/=np.linalg.norm(N,axis=1,keepdims=True)+1e-30
    E=np.concatenate([T[:,[0,1]],T[:,[1,2]],T[:,[2,0]]]);E=E[E[:,0]!=E[:,1]];E=np.unique(np.sort(E,1),axis=0);E=np.concatenate([E,E[:,::-1]]);deg=np.maximum(np.bincount(E[:,0],minlength=m),1)[:,None];S=N.copy()
    for _ in range(J['passes']):S=.5*S+.5*np.stack([np.bincount(E[:,0],S[E[:,1],c],m) for c in range(3)],1)/deg
    S/=np.linalg.norm(S,axis=1,keepdims=True)+1e-30;p=v[first,:3].astype(float);bend=np.degrees(np.arccos(np.clip((S*N).sum(1),-1,1)))
    w=J['share']*ramp(np.abs(p[:,0]),*J['x_m'],J['fade_m'])*ramp(p[:,2],*J['z_m'],J['fade_m'])*np.clip((J['fold_deg'][1]-bend)/(J['fold_deg'][1]-J['fold_deg'][0]),0,1)
    d3=((1-w)[:,None]*N+w[:,None]*S);d3/=np.linalg.norm(d3,axis=1,keepdims=True)+1e-30;turn=np.degrees(np.arccos(np.clip((d3*N).sum(1),-1,1)))
    on=w[inv]>0;v[on,3:6]=d3[inv][on].astype('<f4');assert np.isfinite(v).all()
    nb=b[:8]+v.tobytes()+b[8+n*32:];assert len(nb)==len(b);old=np.frombuffer(b,'<f4',n*8,8).reshape(n,8);assert (old[:,[0,1,2,6,7]]==v[:,[0,1,2,6,7]]).all();open(f,'wb').write(nb)
    got[pose or 'tied']={'points':int(on.sum()),'turned_deg_p50_p95_max':[round(float(x),1) for x in np.percentile(turn[w>0],[50,95,100])]};print('GROIN',pose or 'tied',got[pose or 'tied'])
    if not pose:h=hashlib.sha256(nb).hexdigest();meta,k=re.subn(r'("skin\.bytes"\s*:\s*")[0-9a-f]{64}',r'\g<1>'+h,meta);assert k==1
i=meta.rstrip().rindex('}');note=json.dumps({'_src':'groin_shade.py: vertex normals of groin and flank turned toward their neighbours; no point moved','json':os.path.basename(js),'poses':got},ensure_ascii=False)
meta=meta[:i].rstrip()+f',\n "{key}": '+note+'\n}\n';json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
