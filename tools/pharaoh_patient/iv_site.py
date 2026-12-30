"""Place for the intravenous catheter on the foreleg: short hair under a tape band and the outline of the limb there (N410). usage: python3 iv_site.py -- (needs numpy only)
<PatientVisuals folder> <golden|pharaoh> iv_site.json paw_form.json
The site lies elbow_m from the tie at the wrist toward the elbow. Three outlines of the limb (both rims of the tape and its middle) and the direction of the front
of the forearm, where the cephalic vein runs, go into ties.json as `iv`; the room code draws tape and catheter. The coat there is cut short, as it is before a
catheter is set, and hair from beside it is pressed flat. Only the tied pose changes. Roots, strand count, order and colours stay; no skin point moves.
It runs once: start from files without `iv_site` in export.json."""
import sys,os,re,json,struct,hashlib,numpy as np
d,who,js,soles=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"iv_site"' not in meta,'the site is already prepared'
AROUND=48;unit=lambda v:v/np.linalg.norm(v);step=lambda t:(lambda x:x*x*(3-2*x))(np.clip(t,0,1))
b=open(os.path.join(d,'skin.bytes'),'rb').read();n,ni=struct.unpack('<2i',b[:8]);X=np.frombuffer(b,'<f4',n*8,8).reshape(n,8)[:,:3].astype(float);T=np.frombuffer(b,'<i4',ni,8+n*32).reshape(-1,3)
f=os.path.join(d,'fibres.bytes');fb=open(f,'rb').read();m,k=struct.unpack('<2i',fb[:8]);Q=np.frombuffer(fb,'<f4',m*k*3,8).reshape(m,k,3).astype(float);Q0=Q.copy()
tp=os.path.join(d,'ties.json');ties=json.load(open(tp,encoding='utf-8'));e=next(t for t in ties['ties'] if t['name']==J['leg']);a=unit(np.array(e['axis']));R=e['radius']
sole=json.load(open(soles))['soles'][who][J['leg']];front=np.array(sole['toward_toes']);front=unit(front-(front@a)*a);side=np.cross(a,front)      # the toes point the way the front of the forearm faces
def outline(at,c):  # hull of the limb cut square to the axis, as (angle from the front, distance) about its own middle
    s=(X-c)@a;r=np.linalg.norm(X-c-s[:,None]*a,axis=1);near=T[(r[T]<J['gate']*R).all(1)&(np.abs(s[T])<.02).all(1)];h=s[near]-at;cut=near[(h.min(1)<0)&(h.max(1)>=0)];P=[]
    for i,j in((0,1),(1,2),(2,0)):
        p,q=cut[:,i],cut[:,j];g=(s[p]-at)*(s[q]-at)<0;p,q=p[g],q[g];w=((at-s[p])/(s[q]-s[p]))[:,None];P.append(X[p]*(1-w)+X[q]*w)
    P=np.concatenate(P)-c;P=np.stack([P@front,P@side],1);mid=(P.min(0)+P.max(0))/2;t=np.arange(AROUND)*2*np.pi/AROUND;o=np.stack([np.cos(t),np.sin(t)],1)
    # a tape spans hollows: support distance of the hull along each ray = smallest over directions of support/cos
    dense=np.linspace(0,2*np.pi,720,endpoint=False);D=np.stack([np.cos(dense),np.sin(dense)],1);sup=((P-mid)@D.T).max(0);co=o@D.T;L=np.where(co>.05,sup/np.maximum(co,.05),9).min(1)
    return c+at*a+mid[0]*front+mid[1]*side,o,L
c=np.array(e['centre'])-a*J['elbow_m']
for _ in range(3):c=outline(0,c)[0]      # follow the limb: the axis at the wrist is not that of the whole forearm
W=J['tape_m'];rings=[];size=[]
for at in(-W/2,0,W/2):
    mid,o,L=outline(at,c);L=(np.roll(L,1)+2*L+np.roll(L,-1))/4+J['pad_m'];rings.append(mid+L[:,None]*(o[:,:1]*front+o[:,1:]*side));size.append(L)
s=(X-c)@a;r=np.linalg.norm(X-c-s[:,None]*a,axis=1);loc=np.where((np.abs(s)<.1)&(r<2.5*R))[0];Y=X[loc]
def skin(p):  # nearest skin point, on a grid of 5 mm cells
    return np.concatenate([Y[np.argmin(((q[:,None]-Y[None])**2).sum(2),1)] for q in np.array_split(p,max(1,len(p)//400+1))])
root=Q[:,0]-c;rs=root@a;rr=np.linalg.norm(root-rs[:,None]*a,axis=1);I=np.where((np.abs(rs)<J['reach_m'])&(rr<J['gate']*R+.3*np.abs(rs)))[0]
length=np.linalg.norm(np.diff(Q[I],axis=1),axis=2).sum(1);short=J['cut_m']/np.maximum(length,J['cut_m']);w=step((np.abs(rs[I])-J['cut_half_m'])/J['cut_fade_m']);w=short+(1-short)*w
Q[I]=Q[I][:,:1]+(Q[I]-Q[I][:,:1])*w[:,None,None]
z=np.abs((Q[I]-c)@a);g=J['press']+(1-J['press'])*step((z-W/2)/J['rise_m']);g[:,0]=1;i,j=np.where(g<1);p=skin(Q[I[i],j]);Q[I[i],j]=p+(Q[I[i],j]-p)*g[i,j][:,None]
under=np.abs((Q[I[i],j]-c)@a)<W/2;high=np.linalg.norm(Q[I[i],j]-p,axis=1)[under]*1e3;moved=np.zeros(m,bool);moved[I]=True
assert np.isfinite(Q).all() and (Q[:,0]==Q0[:,0]).all() and (Q[~moved]==Q0[~moved]).all()
got={'leg':J['leg'],'middle':c.round(5).tolist(),'outline_mm_min_max':[[round(float(x.min())*1e3,1),round(float(x.max())*1e3,1)] for x in size],'strands':len(I),'hair_length_mm_p50_before_in_the_cut':round(float(np.median(length[np.abs(rs[I])<J['cut_half_m']]))*1e3,1),'hair_height_under_tape_mm_p50_p90_p99':np.percentile(high,[50,90,99]).round(1).tolist()};print('IV',who,got,'front',front.round(2))
nb=fb[:8]+Q.astype('<f4').tobytes()+fb[8+m*k*12:];assert len(nb)==len(fb);open(f,'wb').write(nb)
ties['iv']={'_src':'iv_site.py: three outlines of the foreleg along the tape band (elbow rim, middle, wrist rim), 48 points each (x, y, z) in patient metres; the first point of each faces `front`, the vein side','leg':J['leg'],'centre':c.round(5).tolist(),'axis':a.round(5).tolist(),'front':front.round(5).tolist(),'tape':W,'ring':[round(float(x),5) for q in rings for x in q.ravel()]}
tb=(json.dumps(ties,indent=1)+'\n').encode();open(tp,'wb').write(tb)
for name,x in(('fibres.bytes',nb),('ties.json',tb)):meta,q=re.subn(r'("'+re.escape(name)+r'"\s*:\s*")[0-9a-f]{64}',r'\g<1>'+hashlib.sha256(x).hexdigest(),meta);assert q==1,name
i=meta.rstrip().rindex('}');meta=meta[:i].rstrip()+',\n "iv_site": '+json.dumps({'_src':'iv_site.py: short hair and limb outlines for the catheter tape','json':os.path.basename(js),**got},ensure_ascii=False)+'\n}\n';json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
