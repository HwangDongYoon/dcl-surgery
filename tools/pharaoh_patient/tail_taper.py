"""Taper of the Pharaoh's tail. usage: blender -b --factory-startup -P tail_taper.py -- <PatientVisuals folder> tail_taper.json [dry]
The tail was as thick at its root as at its middle and looked like a hose (N795). Skin and hair move away from its middle line, most near the root, in all
three poses; no point is added. On its back the dog held its tail up to 6 cm over the table (N817): past the mat it now comes down and lies on the table. The start-up caches have to be written again. It runs once (`tail_taper` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,POSES
from nose_edge import ss
from eye_lids import load,save
unit=lambda v:v/max(np.linalg.norm(v),1e-12)
def walk(X,c):
    """Middle line in steps of 5 mm from c to the tip."""
    line=[c];d=np.array([0,0,-1.])
    for _ in range(120):
        q=X[np.linalg.norm(X-c,axis=1)<.03];a=d
        for _ in range(3):
            m=q[np.abs((q-c)@a)<.006]
            if len(m)<6:return np.array(line)
            o=m.mean(0);h=(q-o)@a;f=np.abs(h)>.01
            if f.sum()<4:return np.array(line)
            a=unit(np.sign(h[f])@(q[f]-o));c=o
        line.append(c);c=c+a*.005;d=a
    return np.array(line)
def main(d,js,dry=None):
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"tail_taper"' not in meta,'already done'
    S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);r=J['root_m'];near=X[(np.abs(X[:,0])<.02)&(np.abs(X[:,2]-r[2])<.02)];line=walk(X,near.mean(0))
    s=np.r_[0,np.cumsum(np.linalg.norm(np.diff(line,axis=0),axis=1))];L=s[-1]
    def place(p):
        """Distance along the tail and from its middle line."""
        a,b=line[:-1],line[1:]-line[:-1];k=np.clip(((p[:,None]-a)*b).sum(2)/np.maximum((b*b).sum(1),1e-12),0,1);e=np.linalg.norm(p[:,None]-a-k[...,None]*b,axis=2);i=e.argmin(1);n=np.arange(len(p));return s[i]+k[n,i]*(s[i+1]-s[i]),e[n,i]
    box=np.where((X>line.min(0)-.03).all(1)&(X<line.max(0)+.03).all(1))[0];u,e=place(X[box]);box,u=box[e<J['reach_m']],u[e<J['reach_m']]
    # only skin that is joined to the tip: a hind paw may lie beside the tail
    _,w=np.unique(X.round(6),axis=0,return_inverse=True);w=w.ravel();on=np.zeros(w.max()+1,bool);on[w[box]]=True;t=w[T];t=t[on[t].all(1)];mark=np.zeros(len(on),bool);mark[w[box[u>L-.02]]]=True
    while True:
        more=t[mark[t].any(1)].ravel()
        if mark[more].all():break
        mark[more]=True
    keep=mark[w[box]];box,u=box[keep],u[keep];gain=lambda u:J['wider']*np.maximum(1-u/L,0)**J['power']*ss(u/J['blend_m'])
    Q=load(os.path.join(d,'fibres.bytes'))[0][:,0].astype(float);h=np.where((Q>line.min(0)-.03).all(1)&(Q<line.max(0)+.03).all(1))[0];v,e=place(Q[h]);near=np.array([np.linalg.norm(X[box]-p,axis=1).min() for p in Q[h]])<.006;ok=(e<J['reach_m'])&near;h,v=h[ok],v[ok]
    got={'points':len(box),'strands':len(h),'length_m':round(float(L),3)};print('TAIL',got)
    for q in POSES:
        p=os.path.join(d,q,'skin.bytes');S1,_=read(p);Y=S1[:,:3].astype(float);knots=np.arange(0,L+.005,.01)
        g=np.exp(-.5*((u[None]-knots[:,None])/.005)**2);mid=(g@Y[box])/g.sum(1,keepdims=True);way=np.gradient(mid,axis=0);way/=np.linalg.norm(way,axis=1,keepdims=True)
        def move(P,u):
            c,a=(np.stack([np.interp(u,knots,m[:,i]) for i in range(3)],1) for m in(mid,way));o=P-c;o-=(o*a).sum(1,keepdims=True)*a;return o*gain(u)[:,None],np.linalg.norm(o,axis=1)
        D,rad=move(Y[box],u);under=Y[box,1]+D[:,1]
        low=np.array([under[np.abs(u-k)<.006].min() if (np.abs(u-k)<.006).any() else np.nan for k in knots]);low=np.interp(knots,knots[np.isfinite(low)],low[np.isfinite(low)]);low=np.convolve(np.pad(low,2,'edge'),[.1,.2,.4,.2,.1],'valid')
        R=J['rest'];want=R['table_m']+(R['mat_m']-R['table_m'])*(1-ss((knots-R['from_m'])/R['run_m']));sink=np.minimum(want-low,0)*ss(knots/J['blend_m']) if q!='Poses/lateral' else 0*knots
        D[:,1]+=np.interp(u,knots,sink);print(' ',q or 'tied','radius mm at 5 cm steps',[f"{np.median(rad[m])*1e3:.1f}>{np.median((rad*(1+gain(u)))[m])*1e3:.1f}" for m in(np.abs(u-x)<.006 for x in np.arange(.0,L,.05)) if m.any()],'underside mm at 3 cm steps',[f'{1e3*a:.0f}>{1e3*(a+b):.0f}' for a,b in zip(low[::3],sink[::3])],'max move mm',round(float(np.linalg.norm(D,axis=1).max())*1e3,1))
        F,C,rr=load(os.path.join(d,q,'fibres.bytes'));E,_=move(F[h,0].astype(float),v);E[:,1]+=np.interp(v,knots,sink)
        if dry:continue
        S1[box,:3]+=D;b=open(p,'rb').read();open(p,'wb').write(b[:8]+S1.astype('<f4').tobytes()+b[8+S1.size*4:]);F=F.copy();F[h]+=E[:,None];save(os.path.join(d,q,'fibres.bytes'),F,C,rr)
    if dry:return
    for f in('skin.bytes','fibres.bytes'):meta,n=re.subn(r'("%s": ")\w+'%re.escape(f),lambda m:m[1]+hashlib.sha256(open(os.path.join(d,f),'rb').read()).hexdigest(),meta);assert n
    meta=re.sub(r'\s*\}\s*$',lambda m:',\n "tail_taper": '+json.dumps({'_src':'tail_taper.py '+os.path.basename(js)+': thicker root of the tail, tail on the table',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=="__main__":main(*sys.argv[sys.argv.index("--")+1:])
