"""Shorter strands at the end of the tail. usage: blender -b --python tail_tip.py -- <PatientVisuals folder> tail_t1.json [<folder with the hair before unkink.py shortened the tail>]
The coat of the golden's tail is about 180 mm long up to its very end, where few strands grow, so single strands stood out past the tail and over the table
end like drawn lines (2026-12-26). This draws strands that reach past the end of the tail's skin in toward their root, the more the further they reach, each to its own
distance so that the tail runs out in a point of hair, and lays strands that swing out to the side closer to the tail.
Strand count, order, roots, colours and radii stay; no skin point moves. It runs once: start from files without a `tail_tip` entry in export.json."""
import sys,os,re,json,struct,hashlib,numpy as np
d,js,*old=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));P=J['past_m'];mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"tail_tip"' not in meta,'the tail end is already drawn in'
def skin(p):
    b=open(p,'rb').read();n,_=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',n*8,8).reshape(n,8)[:,:3].astype(float)
X=skin(os.path.join(d,'skin.bytes'));mid=np.abs(X[:,0])<J['near_m'];tip=np.where(mid)[0][np.argmin(X[mid,2])];end=np.where(mid&(X[:,2]<X[tip,2]+J['end_m']))[0]  # tied pose: the tail lies toward -z between the hind paws
got={}
for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    Y=skin(os.path.join(d,p+'skin.bytes'));f=os.path.join(d,p+'fibres.bytes');b=open(f,'rb').read();n,k=struct.unpack('<2i',b[:8]);Q=np.frombuffer(b,'<f4',n*k*3,8).reshape(n,k,3).astype(float);o0=Y[tip];ax=o0-Y[end].mean(0);ax/=np.linalg.norm(ax)
    if old:  # the tail's strands as they were, matched by order and root
        c=open(os.path.join(old[0],p+'fibres.bytes'),'rb').read();assert struct.unpack('<2i',c[:8])==(n,k);O=np.frombuffer(c,'<f4',n*k*3,8).reshape(n,k,3).astype(float)
        tail=(np.abs(Q[:,0,0])<J['tail_x_m'])&(Q[:,0,2]<J['tail_z_m'])
        assert (O[tail,0]==Q[tail,0]).all();Q=Q.copy();ln=lambda q:np.linalg.norm(np.diff(q,axis=1),axis=2).sum(1).mean()*1e3;l0=ln(Q[tail]);Q[tail]=O[tail];print('BACK',p or 'tied',int(tail.sum()),'strands, mean length mm',round(l0),'->',round(ln(Q[tail])))
    # hair that swings out to the side is laid closer to the tail: its sideways way from the root shrinks, its length along the tail stays
    side=np.cross([0,1,0],ax);side/=np.linalg.norm(side);t=(np.abs(Q[:,0,0])<J['tail_x_m'])&(Q[:,0,2]<J['tail_z_m']);lat=(Q-o0)@side;w=np.abs(lat).max(1);out=t&(w>J['side_m'])
    root=np.abs(lat[out,0]);want=J['side_m']+J['side_soft_m']*(1-np.exp(-(w[out]-J['side_m'])/J['side_soft_m']));keep=(want-root)/(w[out]-root);assert (keep>0).all() and (keep<=1).all()
    Q=Q.copy();Q[out]-=((1-keep)[:,None]*(lat[out]-lat[out,:1]))[:,:,None]*side
    r=Q[:,0]-o0;away=np.linalg.norm(r-np.outer(r@ax,ax),axis=1);over=((Q-o0)@ax).max(1);far=np.argmax((Q-o0)@ax,1);run=over-r@ax;m=(away<J['near_m'])&(r@ax>-.35)&(over>0)&(run>1e-4)  # 350 mm: longer than any strand that starts on the tail and passes its end
    share=np.random.default_rng(J['seed']).uniform(J['past_least'],1,len(Q));p_=P*share[m]  # each strand has its own reach, or the tail ends in a straight cut
    s=1-(over[m]-p_*(1-np.exp(-over[m]/p_)))/run[m];assert (s>0).all() and (s<=1).all();Q[m]=Q[m,:1]+s[:,None,None]*(Q[m]-Q[m,:1])
    nb=b[:8]+Q.astype('<f4').tobytes()+b[8+n*k*12:];assert len(nb)==len(b);open(f,'wb').write(nb);after=((Q[m]-o0)@ax).max()
    print('TAIL',p or 'tied','strands',int(m.sum()),'past the end mm, longest before',round(over[m].max()*1e3),'after',round(after*1e3),'swung in from the side',int(out.sum()),'length kept, median',round(float(np.median(s)),2));got[p or 'tied']=int(m.sum())
    if not p:sha=hashlib.sha256(nb).hexdigest()
meta,nn=re.subn(r'("fibres.bytes": ")\w+',lambda m_:m_[1]+sha,meta);assert nn
note='"tail_tip": '+json.dumps({'_src':'tail_tip.py '+os.path.basename(js)+': strands past the end of the tail drawn in toward their roots','strands':got})
meta=re.sub(r'\s*\}\s*$',lambda m_:',\n '+note+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
