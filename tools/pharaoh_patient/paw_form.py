"""Pads that bulge. usage: python3 paw_form.py -- (needs numpy only) <PatientVisuals folder> <golden|pharaoh> paw_form.json paw_j1.json
paw_pads.py painted the pads on a sole that is flat to its border, so from the operator's side a front paw looked cut off (N322). This raises each painted pad
to a low dome, lets the skin between them lie a little deeper and rounds the border off. Skin points and the hair rooted near them move together, in all
three poses; no point is added. It runs once: start from files without a `paw_form` entry in export.json."""
import sys,os,re,json,struct,hashlib,numpy as np
d,who,js,layout=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));PADS=json.load(open(layout))[who];unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-12);step=lambda t:(lambda x:x*x*(3-2*x))(np.clip(t,0,1))
mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"paw_form"' not in meta,'the pads are already raised'
def rd(p):
    b=open(p,'rb').read();n,m=struct.unpack('<2i',b[:8]);return b,np.frombuffer(b,'<f4',n*8,8).reshape(n,8).copy(),np.frombuffer(b,'<i4',m,8+n*32).reshape(-1,3)
def lobes(m):x,y,a,b=m;return [[x,y+.22*b,.66*a,.76*b],[x-.46*a,y-.38*b,.5*a,.56*b],[x+.46*a,y-.38*b,.5*a,.56*b],[x,y-.36*b,.5*a,.6*b]]  # as in paw_pads.py
def move(P,f):  # how far a point of the tied pose goes, along the sole's outward direction
    q=P-np.array(f['mid']);x,y=q@np.array(f['across'])/f['half'][0],q@np.array(f['toward_toes'])/f['half'][1];deep=-(q@np.array(f['out']));L=PADS['fore' if f['fore'] else 'hind']
    r=lambda e:np.sqrt(((x-e[0])/e[2])**2+((y-e[1])/e[3])**2);dome=lambda a:np.sqrt(np.clip(1-a*a,0,1))*step((1-a)/.35)
    main=-np.log(sum(np.exp(-6*r(e)) for e in lobes(L['main'])))/6;h=np.maximum(J['main_m']*dome(main),np.max([J['digit_m']*dome(r(e)) for e in L['digits']],0));h-=J['between_m']*(1-step(h/.002))
    e=np.sqrt(x*x+y*y);inside=e<1.6
    return np.where(inside,h*(e<1.35)-J['rim_m']*step((e-J['rim_from'])/(J['rim_to']-J['rim_from']))*(h<.001),0)*step(1-deep/J['fade_m'])*step((1.6-e)/.3)
_,S0,T=rd(os.path.join(d,'skin.bytes'));X=S0[:,:3].astype(float);F=J['soles'][who];sets=[]
for name,f in F.items():
    near=np.where((np.linalg.norm(X-np.array(f['mid']),axis=1)<.06)&(X[:,0]*np.sign(f['mid'][0])>0))[0];sets.append((name,f,near,move(X[near],f)));print('FORM',who,name,'points',len(near),'moved mm',(1000*sets[-1][3].min()).round(1),'to',(1000*sets[-1][3].max()).round(1))
_,w=np.unique(X.round(6),axis=0,return_inverse=True);w=w.ravel()  # points doubled along a texture seam share one normal
def normals(Y):c=np.cross(Y[T[:,1]]-Y[T[:,0]],Y[T[:,2]]-Y[T[:,0]]);n=np.stack([np.bincount(w[T].ravel(),np.repeat(c[:,i],3),w.max()+1) for i in range(3)],1);return unit(n)[w]
b=open(os.path.join(d,'fibres.bytes'),'rb').read();n,k=struct.unpack('<2i',b[:8]);R0=np.frombuffer(b,'<f4',n*k*3,8).reshape(n,k,3)[:,0].astype(float);sha={}
for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    b,S,t2=rd(os.path.join(d,p+'skin.bytes'));assert (t2==T).all();Y=S[:,:3].astype(float);N0=normals(Y);fb=open(os.path.join(d,p+'fibres.bytes'),'rb').read();Q=np.frombuffer(fb,'<f4',n*k*3,8).reshape(n,k,3).copy()
    for name,f,near,h in sets:
        a,c=X[near],Y[near];U,_,V=np.linalg.svd((a-a.mean(0)).T@(c-c.mean(0)));R=U@np.diag([1,1,np.sign(np.linalg.det(U@V))])@V;out=np.array(f['out'])@R;err=np.linalg.norm((a-a.mean(0))@R+c.mean(0)-c,axis=1).max()
        Y[near]+=h[:,None]*out;j=np.where((np.linalg.norm(R0-np.array(f['mid']),axis=1)<.06)&(R0[:,0]*np.sign(f['mid'][0])>0))[0];Q[j]+=(move(R0[j],f)[:,None]*out)[:,None];print('FORM',p or 'tied',name,'strands',len(j),'paw off a rigid turn by mm',(1000*err).round(2))
    N1=normals(Y);moved=np.linalg.norm(N1-N0,axis=1)>1e-3;S[:,:3]=Y;S[moved,3:6]=(N1*np.sign((N0*S[:,3:6]).sum(1,keepdims=True)))[moved];s=b[:8]+S.astype('<f4').tobytes()+b[8+S.size*4:];q=fb[:8]+Q.astype('<f4').tobytes()+fb[8+Q.size*4:]
    open(os.path.join(d,p+'skin.bytes'),'wb').write(s);open(os.path.join(d,p+'fibres.bytes'),'wb').write(q)
    if not p:sha={'skin.bytes':hashlib.sha256(s).hexdigest(),'fibres.bytes':hashlib.sha256(q).hexdigest()}
for f,h in sha.items():meta,c=re.subn(r'("%s": ")\w+'%re.escape(f),lambda m:m[1]+h,meta);assert c,f
meta=re.sub(r'\s*\}\s*$',lambda m:',\n "paw_form": '+json.dumps({'_src':'paw_form.py '+who+' '+os.path.basename(js)})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8',newline='\n').write(meta)
