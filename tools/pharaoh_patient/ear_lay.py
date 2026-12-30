"""Lay the golden's hanging ears for a recumbent patient (issue #125; user report 2026-12 of an unreal look, review 2026-12-25).
shape.py folds the erect pinna down beside the cheek of the STANDING dog. Turned on its back the patient kept that shape, so both ears stood
0.19 m up beside the throat as stiff triangles, with their hair running from the tip to the root and the edges bare.
This step edits a finished export (after sag.py, remap_pose.py and tone.py) in place and touches only the ears:
  skin.bytes    ear vertices: the erect pinna (an export of the same shape JSON without `ear_flap`) bent over at its base and laid down
  fibres.bytes  points of the strands rooted on those vertices, carried along and turned toward the tip; colours and radii stay
Every other vertex and strand keeps its bytes. Two lays: `table` (dorsal: down beside the head onto the table, tip toward the shoulder, concave side up) and
`cheek` (lateral: folded back and flat against the side of the head and neck, coat outward; the same mesh serves right and left side down, and gravity holds the
upper ear on the cheek and the lower one between head and table).
Unity patient-local frame in metres (export_unity.py header). Every number is in the ear JSON; visual assumptions, not measured on a dog.
Then `flesh` in place of the lay, once, pales the skin of the concave side in skin_albedo.png.
Then `rim`, once per pose, puts hair over the bare outline: ear_lay.py -- rim <pose dir> <table|cheek> <erect export dir> <flap export dir> <ear json>
Run: blender -b --python ear_lay.py -- <pose dir> <table|cheek> <erect export dir> <flap export dir> <ear json>
The two exports come from real.py with the same pose; only their skins are read, so few strands and a small texture are enough."""
import sys,os,struct,json,numpy as np
def ss(t):t=np.clip(t,0,1);return t*t*(3-2*t)
def unit(a):return a/np.maximum(np.linalg.norm(a,axis=-1,keepdims=True),1e-12)
def rd(p):
    b=open(p,'rb').read();nv,ni=struct.unpack('<2i',b[:8])
    return np.frombuffer(b,'<f4',nv*8,8).reshape(-1,8).astype(float),np.frombuffer(b,'<i4',ni,8+nv*32).reshape(-1,3),b
def onto(vp,tp,tris,n):  # posed corner positions on the committed vertex layout (see remap_pose.py)
    assert tp.shape==tris.shape,(tp.shape,tris.shape)
    o=np.zeros((n,3));o[tris.ravel()]=vp[tp.ravel(),:3];return o
def welded_normals(Q,tris,key):
    f=np.cross(Q[tris[:,1]]-Q[tris[:,0]],Q[tris[:,2]]-Q[tris[:,0]]);N=np.zeros((key.max()+1,3))
    for k in range(3):np.add.at(N,key[tris[:,k]],f)
    return unit(N)[key]
def slerp(A,B,t):  # rotations from frame A to frame B (rows = axes) at shares t: (n,3,3)
    R=B.T@A;ang=np.arccos(np.clip((np.trace(R)-1)/2,-1,1));ax=np.array([R[2,1]-R[1,2],R[0,2]-R[2,0],R[1,0]-R[0,1]]);ax=ax/np.linalg.norm(ax)
    K=np.array([[0,-ax[2],ax[1]],[ax[2],0,-ax[0]],[-ax[1],ax[0],0]]);th=np.asarray(t)[:,None,None]*ang
    return np.einsum('nij,kj->nki',np.eye(3)+np.sin(th)*K+(1-np.cos(th))*(K@K),A)
def bend(P,ring,geo,s,lay,J,side):
    """P: erect ear vertices of one side (s = +1/-1), ring: which of them border the rest of the head, geo: way along the skin from there. Returns the laid positions, u (arc length from the root, m), v/half width and the tip direction."""
    c=P.mean(0);a1=np.linalg.svd(P-c,full_matrices=False)[2][0];a1=a1*np.sign(-a1[1])          # along the pinna, toward the tip (down in dorsal)
    top=P[(P-c)@a1>np.percentile((P-c)@a1,60)];n=np.linalg.svd(top-top.mean(0),full_matrices=False)[2][2];a3=n-(n@a1)*a1;a3=unit(a3*np.sign(a3[2]));a2=np.cross(a3,a1)  # a3: concave face, forward
    # height u above the slanted plane of the ring where the pinna leaves the head; one level across the pinna would tear the skin along the ring
    rc=P[ring].mean(0);b=np.linalg.svd(P[ring]-rc,full_matrices=False)[2][2];b=b*np.sign(b@a1);h=(P-c)@a1;u=np.clip(((P-rc)@b)/(b@a1),0,None);H=u.max();h0=(rc-c)@a1
    # drift of the pinna's middle away from the straight root axis goes out with u, so the laid sheet is centred on its curve
    root=P[np.abs(h-h0)<0.006].mean(0);O=root-((root-c)@a1-h0)*a1
    v=(P-O)@a2;d=(P-O)@a3;g=np.linspace(0,H,24);w=np.maximum(np.abs(u[:,None]-g[None])<H/12,1e-9)
    cv=(w*v[:,None]).sum(0)/w.sum(0);cd=(w*d[:,None]).sum(0)/w.sum(0);e=ss(u/J['blend_m']);v=v-e*np.interp(u,g,cv);d=d-e*np.interp(u,g,cd)
    out=np.array([s,0,0.]);up=np.array([0,1.,0]);ck=J['caudal_deg'][lay]*np.pi/180
    if lay=='table':t=np.cos(ck)*out-np.sin(ck)*np.array([0,0,1.]);nn=up
    else:t=np.cos(ck)*up-np.sin(ck)*np.array([0,0,1.]);nn=-out
    A=np.stack([a1,a2,a3]);S=np.linspace(0,H,400);Lb=J['bend_m'];fr=slerp(A,np.stack([t,np.cross(nn,t),nn]),ss(S/Lb))
    stretch=1+(J['length']-1)*ss(S/J['blend_m']);ds=np.gradient(S)*stretch;C=O+np.cumsum(fr[:,0]*ds[:,None],0)-fr[0,0]*ds[0];arc=np.cumsum(ds)
    iv=lambda M:np.stack([np.interp(u,S,M[:,k]) for k in range(3)],1)
    W=unit(iv(fr[:,1]));N=unit(iv(fr[:,2]));T=unit(iv(fr[:,0]));wd=1+(J['width']-1)*e;th=1+(J['thick']-1)*e
    half=np.interp(u,g,[np.percentile(np.abs(v[np.abs(u-q)<H/30]),98) for q in g]);r=np.clip(v/np.maximum(half,1e-4),-1,1)
    # rounded tip: the outline runs from the pinna's own (pointed, sighthound) to a rounded one of the same base width
    rnd=half[(u>0.25*H)&(u<0.45*H)].max()*np.sqrt(np.clip(1-(u/H)**J['tip_power'],0,1));v=v*(1+e*J['tip_round']*(rnd/np.maximum(half,1e-4)-1)*(half>1e-4))
    mid=iv(C)+(v*wd)[:,None]*W
    lay_=ss((u-J['settle_from_m'])/J['settle_over_m'])
    # soft lie: the free part rests on what is under it, with slow waves and the edges a little raised (the pinna keeps some of its cup)
    a=np.interp(u,S,arc);wave=J['wave_m']*np.sin(2*np.pi*(a/J['wave_length_m']+0.35*r*s+(0.2 if s>0 else 0.55)))+J['curl_m']*r**2
    if lay=='table':
        y=J['rest_m']+wave;mid[:,1]+=lay_*(y-mid[:,1])
        Q=mid+(d*th)[:,None]*N;Q[:,1]=np.where(u>0,np.maximum(Q[:,1],J['table_gap_m']),Q[:,1])
        # the side lobe of the cupped base folds against the head: what stands clear of the sheet keeps only a thin pad outside the head's side
        fl=side(Q[:,1],Q[:,2],s);o=Q[:,0]*s-fl;c=J['pad_m'];k=ss((Q[:,1]-J['rest_m']-J['lobe_from_m'])/J['lobe_over_m']);Q[:,0]=np.where(o>0,s*(fl+(1-k)*o+k*c*(1-np.exp(-o/c))),Q[:,0])
    else:
        x=side(mid[:,1],mid[:,2],s)+J['cheek_gap_m']+wave;mx=mid[:,0]*s;mx=mx+lay_*(x-mx);mid[:,0]=s*mx
        Q=mid+(d*th)[:,None]*N
        # the weight of the head or of the ear itself presses the whole pinna, its cupped base too, to a thin pad on the side of the head:
        # height over the skin h becomes c(1-exp(-h/c)), so the order of the layers stays and points on the skin do not move
        Q=P+ss(geo/J['ring_m'])[:,None]*(Q-P);fl=side(Q[:,1],Q[:,2],s);h=Q[:,0]*s-fl;c=J['pad_m'];h=np.where(h>0,c*(1-np.exp(-h/c)),h);h=np.where(lay_>0,np.maximum(h,J['skin_gap_m']*lay_+(1-lay_)*h),h);Q[:,0]=s*(fl+h)
        return Q,a,r,T,W,H
    k=ss(geo/J['ring_m'])[:,None];Q=P+k*(Q-P);return Q,a,r,T,W,H
def way(P0,E,tris,m):
    """Way along the ear's skin from the line where it leaves the head (Dijkstra by relaxation over welded edges): welded index, border flag and way per vertex, edges inside the ear."""
    key=np.unique(P0.round(6),axis=0,return_inverse=True)[1].ravel();ek=np.sort(np.concatenate([tris[:,[0,1]],tris[:,[1,2]],tris[:,[2,0]]]),1);ek=ek[m[ek].any(1)]
    ringk=np.zeros(key.max()+1,bool);cr=ek[m[ek[:,0]]!=m[ek[:,1]]];ringk[key[cr.ravel()]]=True;ek=ek[m[ek].all(1)];ka,kb=key[ek[:,0]],key[ek[:,1]];el=np.linalg.norm(E[ek[:,0]]-E[ek[:,1]],axis=1)
    geo=np.where(ringk,0.,1.)
    for _ in range(400):
        g0=geo.copy();np.minimum.at(geo,ka,g0[kb]+el);np.minimum.at(geo,kb,g0[ka]+el)
        if (g0==geo).all():break
    return key,ringk[key],geo[key],ka,kb
def main(d,lay,erect,flap,js):
    J=json.load(open(js));V,tris,raw=rd(os.path.join(d,'skin.bytes'));n=len(V);P0=V[:,:3].copy()
    ev,et,_=rd(os.path.join(erect,'skin.bytes'));fv,ft,_=rd(os.path.join(flap,'skin.bytes'));E=onto(ev,et,tris,n);F=onto(fv,ft,tris,n)
    E[:,1]+=np.median((F-E)[:,1]);ear=np.linalg.norm(E-F,axis=1)>J['ear_from_m'];m=ear&(V[:,2]>0.3);assert (ear==m).all(),'the exports differ outside the head'
    sh=np.median((P0-F)[m],0);assert np.abs((P0-F)[m]-sh).max()<2e-4,np.abs((P0-F)[m]-sh).max();E+=sh  # sag.py drops the head as one
    head=~m&(V[:,2]>0.3)&(np.abs(V[:,0])<0.09);HP=P0[head]
    b=0.004;ys,zs=np.arange(0,0.25,b),np.arange(0.28,0.60,b);G={}
    for s in(1,-1):  # side of the head as a height field in x, holes filled from neighbours, a little smoothed
        g=np.full((len(ys),len(zs)),-1.);q=HP[HP[:,0]*s>0.02];i=np.clip((q[:,1]/b).round().astype(int),0,len(ys)-1);j=np.clip(((q[:,2]-0.28)/b).round().astype(int),0,len(zs)-1);np.maximum.at(g,(i,j),q[:,0]*s)
        for _ in range(60):
            p=np.pad(g,1,mode='edge');nb=np.stack([p[1:-1,:-2],p[1:-1,2:],p[:-2,1:-1],p[2:,1:-1]]);k=(nb>=0).sum(0);fill=np.where(nb>=0,nb,0).sum(0)/np.maximum(k,1);g=np.where((g<0)&(k>0),fill-0.001,g)
        for _ in range(3):
            p=np.pad(g,1,mode='edge');g=np.maximum(g,(p[1:-1,:-2]+p[1:-1,2:]+p[:-2,1:-1]+p[2:,1:-1])/4)
        G[s]=g
    def side(y,z,s):
        fy=np.clip(y/b,0,len(ys)-1.001);fz=np.clip((z-0.28)/b,0,len(zs)-1.001);i=fy.astype(int);j=fz.astype(int);p=fy-i;q=fz-j;g=G[s]
        return (g[i,j]*(1-p)+g[i+1,j]*p)*(1-q)+(g[i,j+1]*(1-p)+g[i+1,j+1]*p)*q
    key,ring,geo,ka,kb=way(P0,E,tris,m)
    P=P0.copy();U=np.zeros(n);R=np.zeros(n);T=np.zeros((n,3));W=np.zeros((n,3))
    for s in(1,-1):
        k=np.where(m&(P0[:,0]*s>0))[0];P[k],U[k],R[k],T[k],W[k],H=bend(E[k],ring[k],geo[k],s,lay,J,side)
        print('EAR',lay,'left' if s>0 else 'right','verts',len(k),'erect height',round(H,4),'box',P[k].min(0).round(3),P[k].max(0).round(3))
    near=m[tris].any(1);touch=np.zeros(n,bool);touch[tris[near].ravel()]=True
    nk=key.max()+1;S=np.zeros((nk,3));S[key]=P;w=(ss(geo/J['ring_m'])*m)[np.unique(key,return_index=True)[1]][:,None]  # soften folds of the pressed base
    deg=np.bincount(np.r_[ka,kb],minlength=nk)[:,None]
    for _ in range(int(J['smooth'][lay])):
        A=np.zeros((nk,3));np.add.at(A,ka,S[kb]);np.add.at(A,kb,S[ka]);S+=0.5*w*np.where(deg>0,A/np.maximum(deg,1)-S,0)
    P[m]=S[key][m]
    ed=np.concatenate([tris[:,[0,1]],tris[:,[1,2]],tris[:,[2,0]]]);ed=ed[m[ed[:,0]]!=m[ed[:,1]]];gap=lambda X:np.linalg.norm(X[ed[:,0]]-X[ed[:,1]],axis=1)*1000
    print('EAR border edges',len(ed),'length mm max: standing',gap(E).max().round(2),'committed',gap(P0).max().round(2),'laid',gap(P).max().round(2))
    N0=V[:,3:6].copy();dN=welded_normals(P,tris,key)-welded_normals(P0,tris,key);N=N0.copy();N[touch]=unit(N0[touch]+dN[touch])
    V[:,:3]=np.where(m[:,None],P,P0);V[:,3:6]=N
    new=bytearray(raw);rec=np.frombuffer(raw,'<f4',n*8,8).reshape(-1,8).copy();rec[m,:3]=P[m];rec[touch,3:6]=N[touch];new[8:8+n*32]=rec.tobytes()
    hair(d,J,lay,P0,N0,P,N,tris,near,U,np.where(m,geo,0),R,T,W,side);open(os.path.join(d,'skin.bytes'),'wb').write(new)
def rooted(P0,tris,near,Q,J):
    """Strands on the ear and their triangle in tris[near]; and strands within root_reach_m of the ear that grow on other skin. The folded ear touches the cheek:
    until 2026-12-26 the coat under it was taken for ear coat and carried off with the ear, which left a bare crescent beside each ear."""
    from mathutils.bvhtree import BVHTree
    def tree(t):ids,inv=np.unique(t,return_inverse=True);return BVHTree.FromPolygons(P0[ids].tolist(),inv.reshape(-1,3).tolist())
    e=P0[tris[near]].reshape(-1,3);z0,z1=e[:,2].min()-0.005,e[:,2].max()+0.005;c=P0[tris][:,:,2];ear=tree(tris[near]);rest=tree(tris[~near&(c.max(1)>z0)&(c.min(1)<z1)])
    si,tn,other=[],[],[]
    for i in np.where((Q[:,0,2]>z0)&(Q[:,0,2]<z1)&(np.abs(Q[:,0,0])<0.1))[0]:
        _,_,k,dist=ear.find_nearest(Q[i,0].tolist())
        if k is None or dist>=J['root_reach_m']:continue
        o=rest.find_nearest(Q[i,0].tolist())[3]
        if o is not None and o<dist-1e-5:other.append(i)
        else:si.append(i);tn.append(k)
    return np.array(si),np.array(tn),np.array(other)
def hair(d,J,lay,P0,N0,P,N,tris,near,U,GEO,R,T,W,side):
    from mathutils.bvhtree import BVHTree
    tr=tris[near]
    fp=os.path.join(d,'fibres.bytes');b=bytearray(open(fp,'rb').read());ns,nk=struct.unpack('<2i',b[:8]);Q=np.frombuffer(bytes(b),'<f4',ns*nk*3,8).reshape(ns,nk,3).copy()
    si,tn,_=rooted(P0,tris,near,Q,J);t=tr[tn];A,B,C=(P0[t[:,k]] for k in range(3));q=Q[si,0].astype(float);n0=np.cross(B-A,C-A);den=np.maximum((n0*n0).sum(1),1e-30)
    wa=(np.cross(C-B,q-B)*n0).sum(1)/den;wb=(np.cross(A-C,q-C)*n0).sum(1)/den;w=np.clip(np.stack([wa,wb,1-wa-wb],1),0,1);w/=w.sum(1,keepdims=True)
    mix=lambda X:(X[t]*(w if X.ndim==1 else w[:,:,None])).sum(1)
    n0=unit(mix(N0))
    if lay=='table':  # part of the coat on the face that lies on the table, where nobody sees it, grows on the open face instead: same number of strands
        open_=np.where(N[tr].mean(1)[:,1]>0.3)[0];open_=open_[(GEO[tr[open_]]>J['ring_m']).all(1)];io,vo=np.unique(tr[open_],return_inverse=True);to=BVHTree.FromPolygons(P[io].tolist(),vo.reshape(-1,3).tolist())
        rg=np.random.default_rng(125);q1=mix(P);mv=(mix(N)[:,1]<-0.2)&(mix(GEO)>J['ring_m'])&(rg.random(len(si))<J['open_face_share']);w=w.copy();t=t.copy()
        for i in np.where(mv)[0]:
            loc,_,k,ds=to.find_nearest(q1[i].tolist());tt=tr[open_[k]];M=np.stack([P[tt[0]]-P[tt[2]],P[tt[1]]-P[tt[2]]],1);ab=np.linalg.lstsq(M,np.array(loc)-P[tt[2]],rcond=None)[0];ww=np.clip([ab[0],ab[1],1-ab.sum()],0,1);t[i]=tt;w[i]=ww/ww.sum()
        print('EAR hair moved to the open face',int(mv.sum()))
    root=mix(P);u,geo,r,tip,wid=mix(U),mix(GEO),mix(R),unit(mix(T)),unit(mix(W));n1=unit(mix(N))
    pts=Q[si].astype(float);rel=pts-pts[:,:1];dirn=rel[:,-1];tang=lambda a,nn:unit(a-(a*nn).sum(1,keepdims=True)*nn)
    f0=tang(dirn,n0);s0=np.cross(n0,f0);g=ss(geo/J['hair_turn_m'])[:,None]
    if lay!='table':tip=unit(np.stack([0*u,0*u+np.cos(np.radians(J['caudal_deg'][lay])),0*u-np.sin(np.radians(J['caudal_deg'][lay]))],1))  # pressed on the neck: all of the ear's coat runs one way
    f1=tang((1-g)*unit(dirn)+g*(tip+(J['edge_fan']*np.sign(r)*r**2)[:,None]*wid),n1);s1=np.cross(n1,f1)
    grow=1+J['base_hair']*np.exp(-u/J['base_hair_m'])*ss(geo/J['ring_m'])+J['edge_hair']*ss((np.abs(r)-0.45)/0.45)*ss(u/0.01);grow=grow[:,None]
    x=(rel*f0[:,None]).sum(2)*grow;y=(rel*s0[:,None]).sum(2)*grow;z=(rel*n0[:,None]).sum(2);x=np.abs(x)
    new=root[:,None]+x[...,None]*f1[:,None]+y[...,None]*s1[:,None]+np.maximum(z,0.0006*np.linspace(0,1,nk))[...,None]*n1[:,None]
    k=np.linspace(0,1,nk)[None]**2*(np.linalg.norm(rel[:,-1],axis=1)*grow[:,0])[:,None]*J['droop']  # free ends sink onto what is under them
    if lay=='table':
        rng=np.random.default_rng(67);pile=J['pile_m']*rng.random(len(si));new[...,1]-=k*g;new[:,1:,1]=np.maximum(new[:,1:,1],np.minimum(0.002+pile,root[:,1])[:,None])
    else:
        s=np.sign(root[:,0])[:,None];new[...,0]-=s*k*g;fl=side(new[...,1].ravel(),new[...,2].ravel(),1).reshape(k.shape);fr=side(new[...,1].ravel(),new[...,2].ravel(),-1).reshape(k.shape);f=np.where(s>0,fl,fr)
        keep=np.minimum(f+0.001,np.abs(root[:,:1]));new[:,1:,0]=(s*np.maximum(new[...,0]*s,keep))[:,1:]
    L0=np.linalg.norm(np.diff(pts,axis=1),axis=2).sum(1);L1=np.linalg.norm(np.diff(new,axis=1),axis=2).sum(1)
    print('EAR hair',len(si),'length mm before',np.percentile(L0*1000,[10,50,90]).round(1),'after',np.percentile(L1*1000,[10,50,90]).round(1),'turned toward the tip',round(float((((new[:,-1]-new[:,0])*tip).sum(1)>0).mean()),3))
    Q[si]=new;b[8:8+ns*nk*12]=Q.astype('<f4').tobytes();open(fp,'wb').write(b)
def flesh(d,erect,flap,js):
    """Skin of the ear's concave side in skin_albedo.png: from salmon with a high-contrast vessel pattern to dull flesh with a faint one."""
    import bpy
    J=json.load(open(js));V,tris,_=rd(os.path.join(d,'skin.bytes'));n=len(V);ev,et,_=rd(os.path.join(erect,'skin.bytes'));fv,ft,_=rd(os.path.join(flap,'skin.bytes'))
    E=onto(ev,et,tris,n);F=onto(fv,ft,tris,n);E[:,1]+=np.median((F-E)[:,1]);m=np.linalg.norm(E-F,axis=1)>J['ear_from_m']
    sp=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(sp);W,H=im.size;px=np.array(im.pixels[:],np.float32).reshape(H,W,4);on=np.zeros((H,W),bool)
    for q in V[tris[m[tris].all(1)]][:,:,6:8]*[W,H]:  # texels under the ear's triangles, with one texel of margin
        x0,y0=np.maximum(np.floor(q.min(0)).astype(int)-1,0);x1,y1=np.ceil(q.max(0)).astype(int)+1;on[y0:y1,x0:x1]=True
    c=px[...,:3];w=on*ss((c[...,0]/np.maximum(c[...,1],1e-6)-J['flesh_red_over_green'][0])/(J['flesh_red_over_green'][1]-J['flesh_red_over_green'][0]));k=w>0.5
    L=np.array([.2126,.7152,.0722]);mean=c[k].mean(0);r=np.array(J['flesh_ratio']);T=r*(mean@L)/(r@L)*J['flesh_luma'];new=T+J['flesh_pattern']*(c-mean);out=c+w[...,None]*(new-c)
    px[...,:3]=np.where(w[...,None]>0,np.round(out*255)/255,c);im.pixels[:]=px.ravel();im.save()
    print('EAR flesh texels',int(k.sum()),'mean sRGB',(mean*255).round(1),'->',(px[...,:3][k].mean(0)*255).round(1),'luma',round(float(mean@L),4),'->',round(float(px[...,:3][k].mean(0)@L),4))
def leaf(d,erect,drop,js):
    """Concave side of the Pharaoh's erect ears in skin_albedo.png (N417). It was one bright pink sheet that ended on a sharp line, so the laid tip read as a plastic
    triangle. Dull flesh, darker toward the base, long shallow folds of the cartilage, and coat that runs in from the rim in thin points. Run once per texture."""
    import bpy
    from mathutils.kdtree import KDTree
    J=json.load(open(js));V,tris,_=rd(os.path.join(d,'skin.bytes'));n=len(V);ev,et,_=rd(os.path.join(erect,'skin.bytes'));fv,ft,_=rd(os.path.join(drop,'skin.bytes'))
    E=onto(ev,et,tris,n);F=onto(fv,ft,tris,n);E[:,1]+=np.median((F-E)[:,1]);m=(np.linalg.norm(E-F,axis=1)>J['ear_from_m'])&(V[:,2]>0.3)
    sp=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(sp);W,H=im.size;px=np.array(im.pixels[:],np.float32).reshape(H,W,4);src=px[...,:3].copy();L=np.array([.2126,.7152,.0722])
    uv=V[:,6:8]*[W,H];vc=src[np.clip(uv[:,1].astype(int),0,H-1),np.clip(uv[:,0].astype(int),0,W-1)];pink=(vc@L>J['leaf_luma_from'])&(vc[:,0]/np.maximum(vc[:,1],1e-6)<J['leaf_red_over_green_to'])
    r=np.array(J['leaf_ratio']);seen=[]
    for s in(1,-1):
        k=np.where(m&(E[:,0]*s>0))[0];bare=k[pink[k]];fur=k[vc[k,0]/np.maximum(vc[k,1],1e-6)>J['leaf_coat_red_over_green_from']];q=E[bare];c0=q.mean(0);ax=np.linalg.svd(q-c0,full_matrices=False)[2];a1=ax[0]*np.sign(-ax[0][1]);a2=ax[1]*np.sign(ax[1][0])*s
        h=(q-c0)@a1;h0,h1=np.percentile(h,[1,99.8]);v=(q-c0)@a2;bins=np.linspace(h0,h1,25);b=np.clip(np.digitize(h,bins)-1,0,23)
        lo=np.array([np.percentile(v[b==i],2) if (b==i).sum()>5 else np.nan for i in range(24)]);hi=np.array([np.percentile(v[b==i],98) if (b==i).sum()>5 else np.nan for i in range(24)]);mid=.5*(bins[1:]+bins[:-1]);ok=np.isfinite(lo)
        t=KDTree(len(fur))
        for i,p in enumerate(E[fur]):t.insert(p.tolist(),i)
        t.balance();coat=np.median(vc[fur],0);flesh=vc[bare].mean(0);T=r*(flesh@L)/(r@L)*J['leaf_luma']
        inear=np.zeros(n,bool);inear[k]=True;near=np.zeros(n,bool);near[bare]=True
        for f in tris[inear[tris].all(1)&near[tris].any(1)]:
            a,bb,cc=uv[f];x0,y0=np.floor(uv[f].min(0)).astype(int)-1;x1,y1=np.ceil(uv[f].max(0)).astype(int)+2;x0,y0=max(x0,0),max(y0,0);x1,y1=min(x1,W),min(y1,H)
            yy,xx=np.mgrid[y0:y1,x0:x1];D=(bb[0]-a[0])*(cc[1]-a[1])-(cc[0]-a[0])*(bb[1]-a[1])
            if abs(D)<1e-9:continue
            w1=((xx+.5-a[0])*(cc[1]-a[1])-(cc[0]-a[0])*(yy+.5-a[1]))/D;w2=((bb[0]-a[0])*(yy+.5-a[1])-(xx+.5-a[0])*(bb[1]-a[1]))/D;inside=(w1>-.3)&(w2>-.3)&(w1+w2<1.3)   # with a margin, for the mipmaps
            for y,x,p1,p2 in zip(yy[inside],xx[inside],w1[inside],w2[inside]):
                P=E[f[0]]+p1*(E[f[1]]-E[f[0]])+p2*(E[f[2]]-E[f[0]]);seen.append((y,x,*((P-c0)@a1,(P-c0)@a2),t.find(P.tolist())[2],s))
        A=np.array([z for z in seen if z[5]==s]);y,x=A[:,0].astype(int),A[:,1].astype(int);hh=np.clip((A[:,2]-h0)/(h1-h0),0,1);l,u=np.interp(A[:,2],mid[ok],lo[ok]),np.interp(A[:,2],mid[ok],hi[ok]);ac=np.clip(2*(A[:,3]-l)/np.maximum(u-l,1e-4)-1,-1.2,1.2)
        old=src[y,x];new=T+J['leaf_pattern']*(old-flesh);fold=np.zeros(len(A))
        for at,wide in J['leaf_folds']:fold+=np.exp(-((ac-at*(.35+.65*hh))/wide)**2)*(1-ss((hh-.75)/.25))   # they gather toward the base and end before the tip
        new=new*(1-J['leaf_fold_dark']*np.minimum(fold,1))[:,None]*(1-J['leaf_base_dark']*(1-ss(hh/.6)))[:,None]
        run=J['leaf_rim_m']*(.45+.55*np.abs(np.sin(A[:,2]/J['leaf_point_m']*np.pi+3*np.sin(A[:,2]/J['leaf_point_m']*.37)))**2);cover=J['leaf_rim_cover']*(1-ss(A[:,4]/run))
        fromcoat=old@L<J['leaf_luma_from'];out=new+cover[:,None]*(coat-new);out[fromcoat]=old[fromcoat];px[y,x,:3]=np.round(np.clip(out,0,1)*255)/255
        print('EAR leaf','left' if s>0 else 'right','bare verts',len(bare),'texels',len(A),'long mm',round((h1-h0)*1000,1),'wide mm',round((u-l).max()*1000,1),'mean sRGB',(flesh*255).round(),'->',(px[y,x,:3][~fromcoat].mean(0)*255).round(),'coat',(coat*255).round())
    im.pixels[:]=px.ravel();im.save()
    import re,hashlib;mp=os.path.join(d,'export.json');h=hashlib.sha256(open(sp,'rb').read()).hexdigest();meta=re.sub(r'("skin_albedo.png": ")\w+',lambda q:q[1]+h,open(mp,encoding='utf-8',newline='').read());open(mp,'w',encoding='utf-8',newline='').write(meta)
def rim(d,lay,erect,flap,js):
    """Hair over the bare outline of the laid ear (review of PR 420): the coat starts beside the rim and runs away from it, so the skin edge showed as a
    sharp dark arc. Strands of the underside, which nobody sees, are rooted along the outline instead and lean out over it. Run once, after the lay.
    Only fibres.bytes changes; the fringe under the edge adds strands (as many in every pose), no skin point moves."""
    from mathutils.bvhtree import BVHTree
    J=json.load(open(js));V,tris,_=rd(os.path.join(d,'skin.bytes'));n=len(V);P=V[:,:3];ev,et,_=rd(os.path.join(erect,'skin.bytes'));fv,ft,_=rd(os.path.join(flap,'skin.bytes'))
    E=onto(ev,et,tris,n);F=onto(fv,ft,tris,n);E[:,1]+=np.median((F-E)[:,1]);m=np.linalg.norm(E-F,axis=1)>J['ear_from_m']
    fp=os.path.join(d,'fibres.bytes');b=bytearray(open(fp,'rb').read());ns,nk=struct.unpack('<2i',b[:8]);Q=np.frombuffer(bytes(b),'<f4',ns*nk*3,8).reshape(ns,nk,3).copy()
    key=np.unique(P.round(6),axis=0,return_inverse=True)[1].ravel();rg=np.random.default_rng(420);hd=tris[~m[tris].any(1)];hd=hd[(P[hd][:,:,2].min(1)>0.2)&(np.abs(P[hd][:,:,0]).max(1)<0.2)]
    ih,vh=np.unique(hd,return_inverse=True);head=BVHTree.FromPolygons(P[ih].tolist(),vh.reshape(-1,3).tolist())
    def rest(H):  # strands rest on the head or the table, never under it
        for h in H:
            for p in range(1,nk):
                y=h[p]
                if lay=='table' and y[1]<0.002:y[1]=0.002
                loc,nn,_,ds=head.find_nearest(y.tolist())
                if loc is not None and (y-np.array(loc))@np.array(nn)<0.001 and ds<0.02:h[p]=np.array(loc)+0.001*np.array(nn)
    more,tint=[],[];C=np.frombuffer(bytes(b),'<f4',ns*3,8+ns*nk*12).reshape(ns,3)
    for s in(1,-1):
        up=np.array([0,1.,0]) if lay=='table' else np.array([s,0,0.]);t=tris[m[tris].all(1)&(P[tris][:,:,0]*s>0).all(1)];N=unit(np.cross(P[t[:,1]]-P[t[:,0]],P[t[:,2]]-P[t[:,0]]));c=N@up
        ax=[0,2] if lay=='table' else [1,2];X=P[t].mean(1);q=1e-3;lo=P[t].reshape(-1,3)[:,ax].min(0)-0.02;S=np.concatenate([P[t]@np.eye(3),P[t].mean(1,keepdims=True)],1).reshape(-1,3)[:,ax];ij=((S-lo)/q).astype(int);G=np.zeros(ij.max(0)+25,bool);G[ij[:,0],ij[:,1]]=True
        for _ in range(2):G=G|np.roll(G,1,0)|np.roll(G,-1,0)|np.roll(G,1,1)|np.roll(G,-1,1)   # shadow of the ear on what it lies on, closed over its triangles
        ed=np.concatenate([t[:,[0,1]],t[:,[1,2]],t[:,[2,0]]]);fc=np.tile(np.arange(len(t)),3);k=np.sort(key[ed],1);o=np.lexsort((k[:,1],k[:,0]));k,ed,fc=k[o],ed[o],fc[o];i=np.where((k[1:]==k[:-1]).all(1))[0]
        i=i[(c[fc[i]]>0)!=(c[fc[i+1]]>0)];A,B=P[ed[i,0]],P[ed[i,1]];out=N[fc[i]]+N[fc[i+1]];out=unit(out-(out@up)[:,None]*up);M=(A+B)/2
        z=((M+J['rim_clear_m']*out)[:,ax]-lo)/q;z=np.clip(z.astype(int),0,np.array(G.shape)-1);ok=~G[z[:,0],z[:,1]];A,B,out,M=A[ok],B[ok],out[ok],M[ok]
        ring=P[np.unique(tris[(m[tris].sum(1)%3)!=0])];ring=ring[ring[:,0]*s>0].mean(0);away=M-ring;away-=(away@up)[:,None]*up;far=np.linalg.norm(away,axis=1);ok=far>J['rim_from_m'];A,B,out,away,far=A[ok],B[ok],out[ok],away[ok],far[ok]
        L=np.linalg.norm(B-A,axis=1);want=int(L.sum()*J['rim_hair_per_m'][lay])
        under=np.where(c<-0.3)[0];iu,vu=np.unique(t,return_inverse=True);tree=BVHTree.FromPolygons(P[iu].tolist(),vu.reshape(-1,3).tolist());R=Q[:,0];lo3,hi3=P[iu].min(0)-.002,P[iu].max(0)+.002;don=[]
        for j in np.where(((R>lo3)&(R<hi3)).all(1))[0]:
            loc,_,f,ds=tree.find_nearest(R[j].tolist())
            if f is not None and ds<J['root_reach_m'] and c[f]<-0.3:don.append(j)
        don=np.array(don);assert len(don)>want,(len(don),want);don=rg.permutation(don)[:want];e=rg.choice(len(L),want,p=L/L.sum());h=rg.random(want)[:,None]
        g=A[e]+h*(B-A)[e]-(J['rim_inset_m']*rg.random(want))[:,None]*out[e];top=t[c>0.3];it,vt=np.unique(top,return_inverse=True);tt=BVHTree.FromPolygons(P[it].tolist(),vt.reshape(-1,3).tolist());g=np.array([tt.find_nearest(x.tolist())[0][:] for x in g])
        dr=unit(out[e]+J['rim_lean']*unit(away[e])+J['rim_scatter']*rg.standard_normal((want,3)));dr=unit(dr-(dr@up)[:,None]*up+J['rim_lift']*up);l=J['rim_length_m']*(0.6+0.8*rg.random(want));x=np.linspace(0,1,nk)[None,:,None]
        new=g[:,None]+x*l[:,None,None]*dr[:,None]-J['rim_droop']*x**2*l[:,None,None]*up
        rest(new);Q[don]=new
        # the outline stands up to 5 mm above the middle of the sheet while its coat runs level, so that coat was buried under the skin at the rim:
        # every strand of the open face is lifted onto the skin it crosses and falls again beyond the outline
        ti=[j for j in np.where(((Q[:,0]>lo3)&(Q[:,0]<hi3)).all(1))[0] if (lambda h:h[0] is not None and h[3]<J['root_reach_m'])(tt.find_nearest(Q[j,0].tolist()))];nup=0;most=0.
        for j in ti:
            y=Q[j].astype(float);add=0.;ch=False
            for p in range(1,nk):
                a=y[p]+J['rim_over_m']*up;loc,_,_,_=tt.ray_cast(a.tolist(),(-up).tolist(),2*J['rim_over_m']);hv=y[p]@up
                if loc is not None:
                    need=np.array(loc)@up+J['rim_skin_gap_m']*p/(nk-1)-hv;add=max(need,add*J['rim_fall'],0.)
                else:add*=J['rim_fall']
                if add>1e-5:y[p]+=add*up;ch=True;most=max(most,add)
            if ch:Q[j]=y;nup+=1
        # from table height the strip under the edge showed bare skin: new strands there, leaning out like the rim's. First in the file: the app blends the
        # coat in file order without depth (V59Fibre.shader), so as the last ones they were painted over the rim hair above them and drew a seam
        w=np.where(c<J['fringe_facing'])[0];X=P[t[w]].mean(1);dm=np.full(len(w),np.inf);nm=np.zeros(len(w),int);M=(A+B)/2
        for a in range(0,len(w),1024):D=np.linalg.norm(X[a:a+1024,None]-M[None],axis=2);dm[a:a+1024]=D.min(1);nm[a:a+1024]=D.argmin(1)
        ar=np.linalg.norm(np.cross(P[t[w,1]]-P[t[w,0]],P[t[w,2]]-P[t[w,0]]),axis=1)/2*(dm<J['fringe_m']);nf=int(J['fringe_hair']);e=rg.choice(len(w),nf,p=ar/ar.sum());h=np.sort(rg.random((nf,2)),1);h=np.stack([h[:,0],h[:,1]-h[:,0],1-h[:,1]],1)
        g=(P[t[w[e]]]*h[:,:,None]).sum(1);dr=unit(out[nm[e]]+J['fringe_off_skin']*N[w[e]]+J['rim_scatter']*rg.standard_normal((nf,3)))
        ne=int(J['edge_strands']);e=rg.choice(len(L),ne,p=L/L.sum());g=np.concatenate([g,A[e]+rg.random(ne)[:,None]*(B-A)[e]])   # and on the edge itself, fanned from down to just above level: its thickness showed as a dark line
        dr=np.concatenate([dr,unit(out[e]+J['rim_lean']*unit(away[e])+J['rim_scatter']*rg.standard_normal((ne,3))+(J['edge_fan_up'][0]+(J['edge_fan_up'][1]-J['edge_fan_up'][0])*rg.random(ne))[:,None]*up)]);nf+=ne;l=(J['rim_length_m']*(0.6+0.8*rg.random(nf)))[:,None,None]
        new=g[:,None]+x*l*dr[:,None]-J['rim_droop']*x**2*l*up;rest(new);more.append(new);tint.append(C[rg.choice(np.array(ti),nf)]);print('EAR fringe strands',nf,'on mm2',round(ar.sum()*1e6))
        print('EAR rim lifted',nup,'of',len(ti),'most mm',round(most*1000,1));print('EAR rim',lay,'left' if s>0 else 'right','outline m',round(float(L.sum()),3),'strands',want,'of underside',int((c<-0.3).sum()),'faces')
    rad=bytes(b[8+ns*nk*12+ns*12:]);Q=np.concatenate(more+[Q]);C=np.concatenate(tint+[C]);open(fp,'wb').write(struct.pack('<2i',len(Q),nk)+Q.astype('<f4').tobytes()+C.astype('<f4').tobytes()+rad);print('EAR rim strands in all',len(Q))
def press(d,lay,erect,flap,js):
    """Erect pinna of the supine dog, pressed on what it lies on (Pharaoh). `ear_drop` of shape.py swings the pinna sideways inside its own plane; cartilage does
    not bend that way, so the outer edge folded into a notch and the tip stood up like a hook. Here the erect pinna is bent out of its plane, toward its concave
    side, over a cylinder of radius press_radius_m whose axis runs along the line where the pinna leaves the head: a sheet keeps every length that way.
    It ends press_deg past the level, tip toward the crown and outward, concave side up. `lateral` keeps press_share of that turn. The strands turn with their triangles."""
    from mathutils.bvhtree import BVHTree
    J=json.load(open(js));V,tris,raw=rd(os.path.join(d,'skin.bytes'));n=len(V);P0=V[:,:3].copy();ev,et,_=rd(os.path.join(erect,'skin.bytes'));fv,ft,_=rd(os.path.join(flap,'skin.bytes'))
    E=onto(ev,et,tris,n);F=onto(fv,ft,tris,n);E[:,1]+=np.median((F-E)[:,1]);m=(np.linalg.norm(E-F,axis=1)>J['ear_from_m'])&(V[:,2]>0.3)
    sh=np.median((P0-F)[m],0);assert np.abs((P0-F)[m]-sh).max()<2e-4,np.abs((P0-F)[m]-sh).max();E+=sh;P=P0.copy();key,ring,geo,_,_=way(P0,E,tris,m)
    for s in(1,-1):
        k=np.where(m&(P0[:,0]*s>0))[0];q=E[k];rc=E[k[ring[k]]].mean(0);a1=np.linalg.svd(q-q.mean(0),full_matrices=False)[2][0];a1=a1*np.sign(-a1[1])
        h=(q-rc)@a1;top=q[h>np.percentile(h,J['press_leaf_from_pct'])];a3=np.linalg.svd(top-top.mean(0),full_matrices=False)[2][2];a3=a3*np.sign(a3[2])   # concave side, forward
        rn=np.linalg.svd(E[k[ring[k]]]-rc,full_matrices=False)[2][2];rn=rn*np.sign(rn@a1);b=unit(rn-(rn@a3)*a3);a3=unit(a3);w=np.cross(b,a3)                      # b: in the sheet, square to the line where it leaves the head
        full=np.arctan2(-b[1],a3[1])+np.radians(J['press_deg']);full*=J['press_share'][lay];R=J['press_radius_m'];r=q-rc;u=r@b;z=r@a3-J['press_axis_m'];v=r@w
        u=np.maximum(u,0);low=np.minimum(r@b,0);t=np.clip(u/R,0,full);over=np.maximum(u-R*full,0);c,sn=np.cos(t),np.sin(t);U=(R-z)*sn+over*c;Z=R-(R-z)*c+over*sn
        turned=rc+(U+low)[:,None]*b+(Z+J['press_axis_m'])[:,None]*a3+v[:,None]*w;P[k]=q+ss(geo[k]/J['ring_m'])[:,None]*(turned-q)
        print('EAR press',lay,'left' if s>0 else 'right','verts',len(k),'turn deg',round(np.degrees(full),1),'arc mm',round(R*full*1000,1),'way to the tip mm',round(u.max()*1000,1),'box',P[k].min(0).round(3),P[k].max(0).round(3))
    near=m[tris].any(1);touch=np.zeros(n,bool);touch[tris[near].ravel()]=True
    N=V[:,3:6].copy();N[touch]=unit(N[touch]+welded_normals(P,tris,key)[touch]-welded_normals(P0,tris,key)[touch]);rec=np.frombuffer(raw,'<f4',n*8,8).reshape(-1,8).copy();rec[m,:3]=P[m];rec[touch,3:6]=N[touch]
    fp=os.path.join(d,'fibres.bytes');b=bytearray(open(fp,'rb').read());ns,nk=struct.unpack('<2i',b[:8]);Q=np.frombuffer(bytes(b),'<f4',ns*nk*3,8).reshape(ns,nk,3).copy()
    tr=tris[near];ids,inv=np.unique(tr,return_inverse=True);tree=BVHTree.FromPolygons(P0[ids].tolist(),inv.reshape(-1,3).tolist());lo,hi=P0[ids].min(0)-.002,P0[ids].max(0)+.002;si,tn=[],[]
    for i in np.where(((Q[:,0]>lo)&(Q[:,0]<hi)).all(1))[0]:
        loc,_,f,ds=tree.find_nearest(Q[i,0].tolist())
        if f is not None and ds<J['root_reach_m']:si.append(i);tn.append(f)
    si=np.array(si);t=tr[np.array(tn)]
    def frame(X):
        A,B,C=X[t[:,0]],X[t[:,1]],X[t[:,2]];e=B-A;g=C-A;return A,np.stack([e,g,unit(np.cross(e,g))],2)
    A0,M0=frame(P0);A1,M1=frame(P);co=np.linalg.solve(M0,(Q[si].astype(float)-A0[:,None]).transpose(0,2,1));rot=M1@np.linalg.inv(M0);uu,_,vv=np.linalg.svd(rot);rot=uu@vv        # root rides on its triangle, the strand turns with it and keeps its length
    root=A1+(M1@co[:,:,:1])[:,:,0];rel=Q[si]-Q[si][:,:1];Q[si]=root[:,None]+np.einsum('nij,nkj->nki',rot,rel);print('EAR strands',len(si))
    b[8:8+ns*nk*12]=Q.astype('<f4').tobytes();open(fp,'wb').write(b);out=bytearray(raw);out[8:8+n*32]=rec.tobytes();open(os.path.join(d,'skin.bytes'),'wb').write(out)
def back(d,before,js):
    """The cheek coat that the lay of 2026-12-25 carried off with the ears, put back where it was: ear_lay.py -- back <patient dir> <same folder before the lay> <ear json>.
    The strands keep their place in the file, their number and their colour. Later steps put strands before and after them, so their place is found by colour."""
    import re,hashlib
    J=json.load(open(js))
    def load(p):
        b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);f=np.frombuffer(b,'<f4',-1,8);return f[:n*k*3].reshape(n,k,3).copy(),f[n*k*3:n*(k*3+3)].reshape(n,3),b[8+n*k*12:]
    for p in('','Poses/dorsal_relaxed/','Poses/lateral/'):
        V,tris,_=rd(os.path.join(before,p,'skin.bytes'));W,t2,_=rd(os.path.join(d,p,'skin.bytes'));assert (tris==t2).all(),'other skin layout'
        near=(np.abs(W[:,:3]-V[:,:3]).max(1)>1e-6)[tris].any(1);Q0,C0,_=load(os.path.join(before,p,'fibres.bytes'));i=rooted(V[:,:3],tris,near,Q0,J)[2]
        f=os.path.join(d,p,'fibres.bytes');Q,C,rest=load(f);o=next(o for o in range(len(Q)-len(Q0)+1) if (C[o]==C0[0]).all() and (C[o:o+len(C0)]==C0).all())
        print('CHEEK',p or 'tied','strands put back',len(i),'way mm median',np.median(np.linalg.norm(Q[o+i,0]-Q0[i,0],axis=1)*1e3).round(1),'strands in all',len(Q))
        Q[o+i]=Q0[i];b=struct.pack('<2i',*Q.shape[:2])+Q.astype('<f4').tobytes()+rest;open(f,'wb').write(b)
        if not p:sha=hashlib.sha256(b).hexdigest()
    mp=os.path.join(d,'export.json');meta=re.sub(r'("fibres.bytes": ")\w+',lambda m:m[1]+sha,open(mp,encoding='utf-8').read())
    if '"cheek_coat"' not in meta:meta=re.sub(r'("rim": "[^"]*")',lambda m:m[1]+',\n  "cheek_coat": "ear_lay.py back on all three poses: cheek strands that the lay had carried off are where they were; fibres.bytes only"',meta)
    json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if '--' in sys.argv and sys.argv[sys.argv.index('--')+1]=='back':back(*sys.argv[sys.argv.index('--')+2:])
elif '--' in sys.argv and sys.argv[sys.argv.index('--')+1]=='rim':rim(*sys.argv[sys.argv.index('--')+2:])
elif '--' in sys.argv and sys.argv[sys.argv.index('--')+1]=='press':press(*sys.argv[sys.argv.index('--')+2:])
elif '--' in sys.argv and sys.argv[sys.argv.index('--')+1]=='leaf':leaf(*sys.argv[sys.argv.index('--')+2:])
elif '--' in sys.argv and sys.argv[sys.argv.index('--')+2]=='flesh':
    a=sys.argv[sys.argv.index('--')+1:];flesh(a[0],*a[2:])
elif '--' in sys.argv:main(*sys.argv[sys.argv.index('--')+1:])
