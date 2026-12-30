"""Takes shade that was painted into the coat's colour back out of it. usage: blender -b --python even_coat.py -- <PatientVisuals folder> even_e1.json
The strands of the golden carry the dark folds of the picture they were coloured from: in the armpit, at the root of the tail and inside the thighs the hair itself was
half as bright as beside it, with a sharp border, and stayed a black pool in full light (N369, N209). Light and shadow are the renderer's work.
Each strand is compared with the coat around it: where the mean of near_m around it is darker than the mean of wide_m, its colour is lifted by that ratio to the power share,
channel by channel, at most most. Single dark strands stay dark: only the mean of an area moves, and the whole coat is scaled back to its brightness before. Positions, radii and strand count stay. Runs once, on the tied pose; the
other poses hold the same strands."""
import sys,os,re,json,struct,hashlib,numpy as np
d,js=sys.argv[sys.argv.index('--')+1:];J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"even_coat"' not in meta,'already done'
def load(p):
    b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);o=8+n*k*12;return b,o,np.frombuffer(b,'<f4',n*k*3,8).reshape(n,k,3)[:,0].astype(float),np.frombuffer(b,'<f4',n*3,o).reshape(n,3).astype(float)
files=[os.path.join(d,p,'fibres.bytes') for p in('','Poses/dorsal_relaxed','Poses/lateral')];_,_,r,c=load(files[0]);cell=J['near_m']/2;at=np.floor((r-r.min(0))/cell).astype(int)+1;size=at.max(0)+2
def mean(sigma):  # Gaussian mean of the coat colour around every strand, over a grid
    out=[]
    for w in(np.ones(len(r)),*c.T):
        g=np.zeros(size);np.add.at(g,tuple(at.T),w);s=sigma/cell;x=np.arange(-int(3*s)-1,int(3*s)+2);k=np.exp(-.5*(x/s)**2)
        for a in range(3):g=np.apply_along_axis(lambda v:np.convolve(v,k)[len(x)//2:][:len(v)],a,g)
        out.append(g[tuple(at.T)])
    return np.stack(out[1:],1)/out[0][:,None]
near,wide=mean(J['near_m']),mean(J['wide_m']);L=np.array([.2126,.7152,.0722]);gain=np.clip(wide/near,1,J['most'])**J['share']
gain[(near@L)>=(wide@L)]=1
if J.get('white_from'):gain[(c.min(1)/c.max(1))>J['white_from']]=1  # white markings and their surroundings are not shade
gain*=(c@L).sum()/((c*gain)@L).sum()  # the coat as a whole gets no brighter
new=np.clip(c*gain,0,1);print('EVEN lifted share',((gain.max(1)>1.05).mean()).round(3),'mean brightness',(c@L).mean().round(4),'to',(new@L).mean().round(4),'largest gain',gain.max(0).round(2))
for f in files:
    b,o,_,q=load(f);n=np.clip(q*gain,0,1).astype('<f4');b=b[:o]+n.tobytes()+b[o+n.size*4:];open(f,'wb').write(b)
    if f==files[0]:meta=re.sub(r'("fibres.bytes": ")\w+',lambda m:m[1]+hashlib.sha256(b).hexdigest(),meta)
meta=re.sub(r'\s*\}\s*$',lambda m:',\n "even_coat": '+json.dumps({'_src':'even_coat.py: shade painted into the strand colours taken out; no strand moved','json':os.path.basename(js),'lifted_share':round(float((gain.max(1)>1.1).mean()),3)})+'\n}\n',meta)
json.loads(meta);open(mp,'w',encoding='utf-8',newline='\n').write(meta)
