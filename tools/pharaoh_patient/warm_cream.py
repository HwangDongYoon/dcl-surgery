"""Pale patches of the golden's coat keep the hue of the coat. usage: blender -b --python warm_cream.py -- <PatientVisuals folder> warm_w1.json
The pigment of the coat varies in patches (melanin_patch in the hair recipe). Where a patch is palest its hair is nearly neutral, and beside the gold it looked
like a blue-grey stain: under the jaw and on the cheek of the golden (2026-12-26; the skin below has the normal colour). The mean colour of the hair round
each strand may be no bluer than blue_max; g follows the coat's own relation between green and blue, brightness stays. Strand places and counts stay."""
import sys,os,re,json,struct,hashlib,numpy as np
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));LUM=np.array([.2126,.7152,.0722]);sha=None
def rd(p):
    b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);return b[:8],np.frombuffer(b,'<f4',-1,8).copy(),n,k
def local(X,C,h):  # mean colour of the strands in the 27 cells round each strand
    c=np.floor(X/h).astype(np.int64)+5000;key=c@np.array([10**8,10**4,1]);u,i=np.unique(key,return_inverse=True);cnt=np.bincount(i);s=np.stack([np.bincount(i,C[:,a]) for a in range(3)],1);o=np.zeros_like(C);t=np.zeros(len(C))
    for e in np.ndindex(3,3,3):
        q=key+(np.array(e)-1)@np.array([10**8,10**4,1]);p=np.searchsorted(u,q).clip(0,len(u)-1);ok=u[p]==q;o+=s[p]*ok[:,None];t+=cnt[p]*ok
    return o/t[:,None]
head,a,n,k=rd(os.path.join(d,'fibres.bytes'));X=a[:n*k*3].reshape(n,k,3)[:,0].astype(float);C=a[n*k*3:n*(k*3+3)].reshape(n,3).astype(float)
M=local(X,C,J['cell_m']);b,g=M[:,2]/M[:,0],M[:,1]/M[:,0];slope,off=np.polyfit(b,g,1);bad=b>J['blue_max'];q=np.minimum(b,J['blue_max'])
W=np.stack([np.ones(n),(slope*q+off)/(slope*b+off),q/b],1);N=C*W;N*=((C@LUM)/(N@LUM))[:,None];C2=np.where(bad[:,None],N,C)
for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
    f=os.path.join(d,p+'fibres.bytes');h2,a2,n2,k2=rd(f);assert (n2,k2)==(n,k),'poses must hold the same strands'
    a2[n*k*3:n*(k*3+3)]=C2.astype('<f4').ravel();o=h2+a2.tobytes();open(f,'wb').write(o);sha=sha or hashlib.sha256(o).hexdigest()
after=local(X,C2,J['cell_m']);print('WARM strands changed',int(bad.sum()),'of',n,'local blue/red max',b.max().round(3),'to',(after[:,2]/after[:,0]).max().round(3),'mean brightness',(C@LUM).mean().round(4),(C2@LUM).mean().round(4),flush=True)
f=os.path.join(d,'export.json');meta=open(f,encoding='utf-8').read();meta=re.sub(r'("fibres.bytes": ")\w+',lambda m:m[1]+sha,meta);note='"warm_cream": '+json.dumps({'_src':'warm_cream.py '+os.path.basename(js)+': colour of the pale hair patches, fibres.bytes of all three poses'})
if '"warm_cream"' not in meta:meta=re.sub(r'\s*\}\s*$',lambda m:',\n '+note+'\n}\n',meta)
json.loads(meta);open(f,'w',encoding='utf-8').write(meta)
