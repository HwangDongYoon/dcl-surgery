"""Tiling pictures of fine surface for close views (CloseDetail.hlsl). usage: python3 tiles.py <output folder> [kind ...] (needs numpy only)
Each kind is one function below that returns pack(height, tone, gloss); add your own there and in KINDS.
Red and green: slope of the surface along x and y, 0.5 = level, full range +-SPAN. Blue: height for the colour (creases and pits dark). Alpha: share of the gloss.
Drawn from random numbers, no photograph. Sizes are declared visual assumptions judged on player pictures, not measured on tissue; clinicalValidation=false."""
import sys,os,struct,zlib,numpy as np
N=1024;SPAN=1.0
def png(path,a):
    h,w,c=a.shape;raw=b''.join(b'\0'+r.tobytes() for r in a);k=lambda t,d:struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d))
    open(path,'wb').write(b'\x89PNG\r\n\x1a\n'+k(b'IHDR',struct.pack('>2I5B',w,h,8,6,0,0,0))+k(b'IDAT',zlib.compress(raw,9))+k(b'IEND',b''))
def band(rg,mm,size,wide=.5,stretch=1):
    """noise that repeats with the picture, of one wave length (mm), mean 0, deviation 1"""
    f=np.fft.fftfreq(N,mm/N);fx,fy=np.meshgrid(f,f);r=np.hypot(fx,fy*stretch)*size;r[0,0]=1e-9
    a=np.fft.ifft2(np.fft.fft2(rg.standard_normal((N,N)))*np.exp(-(np.log(r)/wide)**2)).real;return a/a.std()
def cells(rg,mm,size,long,warp):
    """random cells, long times longer along x: depth 0 to 1 of the fold between them, width given in cells, deeper where it runs along x; and the number of the cell. Repeats with the picture"""
    ny=round(mm/size);nx=round(mm/size/long);pts=rg.random((ny,nx,2))*.8+.1;val=rg.random((ny,nx));y,x=np.mgrid[0:N,0:N]/N;x=(x*nx+warp[0]/long)%nx;y=(y*ny+warp[1])%ny;ix=np.floor(x).astype(int);iy=np.floor(y).astype(int);P=[]
    for j in(-2,-1,0,1,2):
        for i in(-2,-1,0,1,2):
            q=pts[(iy+j)%ny,(ix+i)%nx];P.append((ix+i+q[...,0],iy+j+q[...,1],val[(iy+j)%ny,(ix+i)%nx]))
    D=np.array([(px-x)**2+(py-y)**2 for px,py,_ in P]);k=D.argmin(0);take=lambda c:np.take_along_axis(np.array([p[c] for p in P]),k[None],0)[0];ax,ay=take(0),take(1);edge=np.full((N,N),9.);run=np.zeros((N,N))
    for px,py,_ in P:
        ux,uy=px-ax,py-ay;l=np.hypot(ux,uy);far=l>1e-9;l=np.where(far,l,1);e=np.where(far,((ax+px)/2-x)*ux/l+((ay+py)/2-y)*uy/l,9);near=e<edge;edge=np.where(near,e,edge);run=np.where(near,np.abs(uy)/l,run)
    return edge,take(2),.25+.75*run**2
def pits(rg,mm,size,radius):
    """a pit at a random place in each cell: 1 in its middle, 0 outside"""
    n=round(mm/size);pts=rg.random((n,n,2))*.7+.15;big=rg.random((n,n))*.6+.7;y,x=np.mgrid[0:N,0:N]*(n/N);ix=x.astype(int);iy=y.astype(int);out=np.zeros((N,N))
    for j in(-1,0,1):
        for i in(-1,0,1):q=pts[(iy+j)%n,(ix+i)%n];r=np.hypot(ix+i+q[...,0]-x,iy+j+q[...,1]-y)*(mm/n)/(radius*big[(iy+j)%n,(ix+i)%n]);out=np.maximum(out,np.clip(1-r*r,0,1)**2)
    return out
def pack(h,mm,shade,gloss):
    d=mm/N;sx=(np.roll(h,-1,1)-np.roll(h,1,1))/(2*d);sy=(np.roll(h,-1,0)-np.roll(h,1,0))/(2*d);print('mean square slope',(sx*sx+sy*sy).mean().round(4),'slope 50/95/100 %',np.percentile(np.hypot(sx,sy),[50,95,100]).round(3),'height mm',h.min().round(3),h.max().round(3),'shade mean',shade.mean().round(3),'gloss mean',gloss.mean().round(3))
    return np.round(np.clip(np.stack([sx/SPAN/2+.5,sy/SPAN/2+.5,shade-shade.mean()+.5,gloss-gloss.mean()+.5],2),0,1)*255).astype(np.uint8)
def level(a,mm,longest):
    """waves longer than this (mm) nearly out of every channel: small pictures of the tile average the threads away, and what stayed was a mottled cloth from two metres"""
    f=np.fft.fftfreq(N,mm/N);r=np.hypot(*np.meshgrid(f,f))*longest;keep=.1+.9*(1-np.exp(-r**4));keep[0,0]=1
    return np.round(np.clip(np.stack([np.fft.ifft2(np.fft.fft2(a[...,k]/255.)*keep).real for k in range(4)],2),0,1)*255).astype(np.uint8)
def skin():
    """clipped skin: folds that run one way (x, round the trunk), hardly darker than the skin between them, and few dark pits of hairs"""
    mm=40.;rg=np.random.default_rng(1228);w=np.stack([band(rg,mm,5),band(rg,mm,5)])
    big,_,way=cells(rg,mm,1.1,2.4,w*.16);small,own,way2=cells(rg,mm,.5,1.7,w*.22);pit=pits(rg,mm,1.7,.15)
    fades=np.clip(.55+.45*band(rg,mm,3.5),0,1.3);fades2=np.clip(.7+.45*band(rg,mm,2),.1,1.3) # a fold deepens and runs out: of one strength all over, the net read as cracked glaze
    crease=np.exp(-(big/.13)**2)*way*fades;fine=np.exp(-(small/.17)**2)*way2*fades2
    b8,b3=band(rg,mm,8),band(rg,mm,3) # waves of a few mm broke the shine into white blobs: next to none of them
    h=.001*b8+.0008*b3-.05*crease-.016*fine+.006*(own-.5)*(1-fine)-.045*pit+.0025*band(rg,mm,.3)
    # clouds of 2.4 and 9 mm at .07 outlived the folds in the small versions of the picture: the golden looked sandy from a metre (N477; clouds in the gloss did the same where the skin shines)
    return pack(h,mm,.5-.10*crease-.04*fine-.75*pit+.06*(own-.5)+.02*band(rg,mm,2.4)+.02*band(rg,mm,9),.5-.25*crease-.2*pit+.015*band(rg,mm,6)+.015*band(rg,mm,1.2))
def serosa():
    mm=50.;rg=np.random.default_rng(1229);fibre=band(rg,mm,.7,.4,.18);dimple=band(rg,mm,2.6,.35);h=.03*dimple+.008*band(rg,mm,.9)+.0025*fibre
    return pack(h,mm,.5+.03*band(rg,mm,11)+.08*band(rg,mm,3.2)+.05*band(rg,mm,.9)+.035*fibre,.5+.05*band(rg,mm,7)+.12*band(rg,mm,2)-.05*np.abs(dimple))
def vessels():
    """red: thin vessels under the serosa. Trees: each one narrows, bends a little, gives off branches to both sides and stops before it meets another"""
    mm=70.;rg=np.random.default_rng(1232);px=mm/N;ink=np.zeros((N,N));taken=np.zeros((N,N),int);number=0
    def grow(x,y,a,w,left,own):
        nonlocal number
        number+=1;me=number;turn=0.;since=0.;side=rg.choice([-1,1]);start=w;whole=left;kids=[]
        while left>0:
            turn=.93*turn+rg.normal(0,.016);a+=turn*.35;x+=np.cos(a)*.12;y+=np.sin(a)*.12;left-=.12;since+=.12;w=start*(.35+.65*left/whole)*(1 if own else min(1,.25+(whole-left)/5))
            ahead=taken[int((y+np.sin(a)*1.6)/px)%N,int((x+np.cos(a)*1.6)/px)%N]
            if ahead not in(0,me,own):break
            r=int(w/px)+2;iy,ix=int(y/px),int(x/px);gy,gx=np.mgrid[iy-r:iy+r+1,ix-r:ix+r+1];d=np.hypot((gx+.5)*px-x,(gy+.5)*px-y);dark=np.clip((w/2-d)/px+.5,0,1)*min(1,.35+w/.5)
            np.maximum.at(ink,(gy%N,gx%N),dark);taken[iy%N,ix%N]=me
            if since>rg.uniform(2.2,6)*(.5+start) and start>.13 and left>1.5:kids.append((x,y,a+side*rg.uniform(.45,1.0),w*rg.uniform(.45,.72),left*rg.uniform(.4,.8)));side=-side;since=0
        for k in kids:grow(*k,me)
        return whole-left
    for i in range(60):
        # a new tree starts in the widest gap; one that meets another at once is taken back
        spots=rg.uniform(0,mm,(24,2));ty,tx=np.nonzero(taken);gap=[np.hypot((tx*px-u+mm/2)%mm-mm/2,(ty*px-v+mm/2)%mm-mm/2).min() if len(tx) else mm for u,v in spots];best=int(np.argmax(gap))
        if gap[best]<4:break
        before=ink.copy(),taken.copy()
        if grow(*spots[best],rg.uniform(0,2*np.pi),rg.uniform(.30,.52),rg.uniform(20,46),0)<9:ink[:],taken[:]=before
    print('share of the surface',ink.mean().round(3));a=np.full((N,N,4),128,np.uint8);a[...,0]=np.round(ink*255);return a
def cotton():
    """gauze: plain weave of 40 x 40 threads, no two alike in width or course, creased, with loose fibres"""
    return weave_of(40,52.,1230,.209,1,260,.55,1.6,5,((20,.24),(5,.02)))
def linen():
    """drape: close weave of 120 x 120 threads, some thicker for a stretch, no creases (Relief in DrapeCloth.shader draws those), hardly any lint"""
    return level(weave_of(120,72.,1231,.10,.12,60,.40),72.,2.5)
def weave_of(threads,mm,seed,rise,creased,fibres,gap,loose=1,straight=1,folds=((14,.16),(5,.05))): # loose: how far threads wander and differ in width; an open gauze as even as a drape read as wire netting (N570). straight: how many times longer than wide the shifts are, along the thread; at 1 the threads ran in whorls like a fingerprint (N946). folds: wave length and height of the creases, mm
    rg=np.random.default_rng(seed);y,x=np.mgrid[0:N,0:N]*(threads/N);k=straight;u=x+.20*loose*band(rg,mm,11,.5,k)+.035*band(rg,mm,2.5,.5,k);v=y+.20*loose*band(rg,mm,11*k,.5,1/k)+.035*band(rg,mm,2.5*k,.5,1/k)
    iu,iv=np.floor(u).astype(int)%threads,np.floor(v).astype(int)%threads;cu,cv=u%1,v%1;over=(iu+iv)%2==0
    def thread(c,along,wide,top):return np.sqrt(np.clip(1-((c-.5)/(.52*wide))**2,0,1))*(.55+.45*np.sin(np.pi*along)*np.where(top,1,-1))
    warp=thread(cu,cv,rg.uniform(1.04-.26*loose,1.04,threads)[iu]*(1+.08*band(rg,mm,2.5)),over);weft=thread(cv,cu,rg.uniform(1.04-.26*loose,1.04,threads)[iv]*(1+.08*band(rg,mm,2.5)),~over);weave=np.maximum(warp,weft)
    lint=np.zeros((N,N))
    for _ in range(fibres):
        a=rg.uniform(0,2*np.pi);turn=rg.normal(0,.035,140).cumsum()*.6;a=a+turn;px=(rg.uniform(0,N)+np.cumsum(np.cos(a))*.8)%N;py=(rg.uniform(0,N)+np.cumsum(np.sin(a))*.8)%N
        for dx in(0,1):
            for dy in(0,1):
                w=np.abs(1-dx-px%1)*np.abs(1-dy-py%1);np.maximum.at(lint,((py.astype(int)+dy)%N,(px.astype(int)+dx)%N),w)
    crease=(band(rg,mm,folds[0][0],.4)*folds[0][1]+band(rg,mm,folds[1][0],.4)*folds[1][1])*creased;slub=.10*np.clip(band(rg,mm,9,.5,.06)-1,0,3)+.10*np.clip(band(rg,mm,9,.5,.06).T-1,0,3)
    return pack(crease+rise*weave+.03*lint,mm,.5+gap*(weave-weave.mean())+slub+.10*lint+.035*band(rg,mm,12)+.04*band(rg,mm,.5),.5+.25*(weave-weave.mean()))
def steel():
    """satin stainless steel: brushed along y, with scratches from use in all directions, a few of them broad enough to be seen at arm's length; wide patches would read as galvanised sheet"""
    mm=30.;rg=np.random.default_rng(1231);brush=band(rg,mm,.12,.6,14)*.35+band(rg,mm,.3,.5,10)*.4+band(rg,mm,.75,.4,9)*.5
    def scratches(count,long,pixels):
        s=np.zeros((N,N))
        for _ in range(count):
            a=rg.normal(np.pi/2,.5) if rg.random()<.6 else rg.uniform(0,np.pi);n=int(rg.exponential(long))+12;bend=np.cumsum(rg.normal(0,.0015,n));px=rg.uniform(0,N)+np.cumsum(np.cos(a+bend));py=rg.uniform(0,N)+np.cumsum(np.sin(a+bend))
            w=rg.uniform(.25,1)*np.sin(np.pi*(np.arange(n)+.5)/n)**.5
            for dx in(0,1):
                for dy in(0,1):
                    k=np.abs(1-dx-px%1)*np.abs(1-dy-py%1)*w;np.maximum.at(s,((py.astype(int)+dy)%N,(px.astype(int)+dx)%N),k)
        f=np.hypot(*np.meshgrid(np.fft.fftfreq(N),np.fft.fftfreq(N)));return np.fft.ifft2(np.fft.fft2(s)*np.exp(-2*(np.pi*pixels*f)**2)).real*max(1,2.5*pixels)
    fine,broad=scratches(110,90,0),scratches(34,150,2.2)
    return pack(.0016*brush-.003*fine-.006*broad,mm,.5+.055*brush+.11*fine+.16*broad,.5+.075*brush-.16*fine-.22*broad)
def glove():
    """thin latex over a hand: soft wrinkles that run across (x), fork nowhere and fade out, with smooth film between them"""
    mm=60.;rg=np.random.default_rng(1232);y=np.mgrid[0:N,0:N][0]/N
    def lines(count,size,sway,wide): # rows that sway; a level line of noise closed into rings and read as worms
        return np.exp(-(np.sin(np.pi*(count*y+sway*band(rg,mm,size,.4,.5)))/wide)**2)*np.clip(band(rg,mm,size*.8,.4,2.2)-.35,0,1.5)
    long=lines(9,17,.26,.28);fine=lines(22,8,.22,.38);film=band(rg,mm,14,.4)
    h=.10*long+.03*fine+.05*film+.0015*band(rg,mm,.5)
    return pack(h,mm,.5+.08*long+.04*fine,.5-.08*long-.04*fine+.04*band(rg,mm,2.5))
def lines(rg,count,length,width,depth,bend=0,angle=None,rough=0,hairs=1,spread=0):
    """count scratches or wipes that repeat with the picture: darkest or deepest in the middle of the line. length, width in pixels"""
    out=np.zeros((N,N))
    for _ in range(count):
        n=max(4,int(rg.exponential(length)+length*.3));w=width*rg.uniform(.6,1.5);a=(rg.uniform(0,np.pi) if angle is None else rg.normal(angle,rough))+np.linspace(0,rg.normal(0,bend) if bend else 0,n)
        X=rg.uniform(0,N)+np.cumsum(np.cos(a));Y=rg.uniform(0,N)+np.cumsum(np.sin(a));share=depth*rg.uniform(.3,1);r=int(np.ceil(w))+1
        for hair in range(hairs): # a cloth leaves many thin lines side by side
            off=rg.normal(0,spread) if spread else 0;px=X-off*np.sin(a);py=Y+off*np.cos(a);t=np.linspace(0,np.pi,n);fade=np.sin(t)**.5*share*(rg.uniform(.2,1)*np.clip(.6+.6*np.sin(t*rg.uniform(1,4)+rg.uniform(0,6)),0,1) if spread else 1);ix,iy=np.floor(px).astype(int),np.floor(py).astype(int)
            for j in range(-r,r+1):
                for i in range(-r,r+1):
                    k=np.clip(1-(np.hypot(ix+i-px,iy+j-py)/w)**2,0,1)*fade;np.maximum.at(out,((iy+j)%N,(ix+i)%N),k)
    return out
def plate():
    """brushed plate in use: the brush lines of the mill, scratches of instruments and trays, wipe marks and finger marks that dull it"""
    mm=240.;rg=np.random.default_rng(1231);brush=band(rg,mm,.8,.45,60)*.6+band(rg,mm,2.2,.5,40)*.4
    # Nearly all of it runs with the brushing (y). Bundles of curved wipe marks, each of 26 thin lines, and hundreds of scratches in all directions looked like coarse hair in whorls from a metre (N584).
    fine=np.maximum(lines(rg,220,90,.9,.8,.05,np.pi/2,.10),lines(rg,45,60,.9,.8,.15));deep=lines(rg,9,130,1.1,1,.10);wipe=lines(rg,14,420,2.6,1,.06,np.pi/2,.05,18,26)
    y,x=np.mgrid[0:N,0:N]*(mm/N);touch=np.zeros((N,N))
    for _ in range(9):
        cx,cy,t=rg.uniform(0,mm),rg.uniform(0,mm),rg.uniform(0,np.pi);u=(x-cx+mm/2)%mm-mm/2;v=(y-cy+mm/2)%mm-mm/2;a,b=u*np.cos(t)+v*np.sin(t),v*np.cos(t)-u*np.sin(t);touch=np.maximum(touch,np.clip(1.25-(a/9)**2-(b/6.5)**2,0,1)*rg.uniform(.4,1))
    # the relief is far weaker than SPAN: drawn 8 times too high (plastic 4 times) to use the steps of the picture; the form share takes it back
    h=.0022*brush-.010*fine-.022*deep+.03*band(rg,mm,70,.4)
    return pack(8*h,mm,.5+.06*brush+.16*fine+.20*deep+.015*band(rg,mm,60)-.018*touch-.02*wipe,.5+.05*brush-.20*fine-.25*deep-.07*wipe-.06*touch**2*(1+.15*band(rg,mm,2.2))+.02*band(rg,mm,45))
def plastic():
    """moulded and painted housings: a fine grain of the mould, scuffs, dull places where hands go"""
    mm=90.;rg=np.random.default_rng(1232);grain=band(rg,mm,.85,.35);scuff=lines(rg,60,45,1,1,.5);rub=lines(rg,16,150,13,1,1.2)
    return pack(4*(.0055*grain-.008*scuff+.03*band(rg,mm,34,.4)),mm,.5+.03*grain-.14*scuff-.05*rub+.012*band(rg,mm,26)+.012*band(rg,mm,6),.5+.05*grain-.22*scuff-.22*rub+.05*band(rg,mm,22)+.03*band(rg,mm,4))
def bag():
    """bead bag under vacuum: film drawn tight over beads of 2 to 5 mm, pinched into creases where it has too much length, dull where it was wiped and folded"""
    mm=120.;rg=np.random.default_rng(1233);bead=pits(rg,mm,3.4,2.3)*np.clip(.75+.3*band(rg,mm,16),.15,1.3)
    fold=np.clip(lines(rg,18,200,6,1,1.1),0,1);fine=np.clip(lines(rg,90,60,3,1,.8),0,1);wipe=lines(rg,14,260,3,1,1.2,None,0,14,26)
    h=.24*bead*(1-.8*fold)+.22*fold+.06*fine+.25*band(rg,mm,34,.4)
    return level(pack(h,mm,.5+.05*(bead-.4)+.10*fold+.03*fine+.02*band(rg,mm,5),.5-.16*wipe-.10*fold+.05*band(rg,mm,9)),mm,38.)
KINDS={'BeadBagDetail':bag,'GloveDetail':glove,'SteelDetail':steel,'SkinDetail':skin,'SerosaDetail':serosa,'SerosaVessels':vessels,'CottonDetail':cotton,'LinenDetail':linen,'PlateDetail':plate,'PlasticDetail':plastic}
if __name__=='__main__':
    o=sys.argv[1];os.makedirs(o,exist_ok=True)
    for name in sys.argv[2:] or KINDS:
        a=KINDS[name]();b=a.astype(int);assert abs(b[0]-b[-1]).mean()<2.5*abs(b[0]-b[1]).mean()+1,'the picture does not repeat';png(os.path.join(o,name+'.png'),a);print(name,os.path.getsize(os.path.join(o,name+'.png')))
