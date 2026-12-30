# Parameterised shape edits on the sculpted skin, applied in rest space before skinning (user approved 2026-11-26: "형상 수정 허용").
# Every edit is a smooth displacement field of the existing vertices: no new geometry, no generative tool.
# Each field is masked by the skin's own bone weights so edits blend across regions without seams.
# Parameters and their sources: shape.json.
import numpy as np

_BP={}  # bone rest origins (skin bindpos), set by apply_shape
def _ss(t):t=np.clip(t,0,1);return t*t*(3-2*t)
def _g(x,c,s):return np.exp(-0.5*((x-c)/s)**2)

def _rot_y(P,piv,deg):
    a=np.radians(deg);c,s=np.cos(a),np.sin(a);d=P-piv
    return piv+np.c_[c*d[:,0]+s*d[:,2],d[:,1],-s*d[:,0]+c*d[:,2]]

def _vnormals(V,F):
    n=np.zeros_like(V);fn=np.cross(V[F[:,1]]-V[F[:,0]],V[F[:,2]]-V[F[:,0]])
    for k in range(3):np.add.at(n,F[:,k],fn)
    return n/np.maximum(np.linalg.norm(n,axis=1),1e-12)[:,None]

def apply_shape(V,F,bones,C,eye_c):
    V=V.copy();V0=V.copy();names=[b['name'] for b in bones];_BP.update({b['name']:np.asarray(b['bindpos'],float) for b in bones})
    W=np.zeros((len(V),len(bones)))
    for i,b in enumerate(bones):W[b['vid'],i]=b['w']
    W/=np.maximum(W.sum(1),1e-12)[:,None]
    def wsum(pred):return W[:,[i for i,n in enumerate(names) if pred(n)]].sum(1)
    head=wsum(lambda n:n in('skull','jaw'));jaw=wsum(lambda n:n=='jaw')
    neck=wsum(lambda n:n.startswith('C_'))
    trunk=wsum(lambda n:n in('torso','pelvis') or n.startswith('L_'))
    paw=wsum(lambda n:n.startswith(('finger','toe')))

    m=C['mouth']  # close the sculpted open "smile": extra jaw rotation about the mandible hinge
    V=V+jaw[:,None]*(_rot_y(V,np.array(m['hinge_m']),m['extra_close_deg'])-V)

    n=C['nose']  # blunt the cone-shaped nose tip
    tip=V[head>0.5,0].max();x0=tip-n['blunt_depth_m'];d=np.clip(V[:,0]-x0,0,None)
    V[:,0]-=head*d*(1-n['blunt_keep'])

    f=C['foreface']  # lengthen and taper the foreface in front of the stop: "blunt wedge", foreface slightly longer than skull
    t=np.clip(V[:,0]-f['stop_x_m'],0,None);r=_ss(t/f['blend_m'])
    span=V[head>0.5,0].max()-f['stop_x_m'];u=np.clip(t/span,0,1)
    V[:,0]+=head*(f['stretch']-1)*t*r
    V[:,1]*=1+head*(f.get('width_all',1.0)-1)*r  # whole foreface wider: 'deep wedge', not a pinched tube
    V[:,1]*=1-head*(1-f['tip_width'])*u**1.5
    zc=f['axis_z_m'];V[:,2]=zc+(V[:,2]-zc)*(1-head*(1-f['tip_height'])*u**1.5)
    V[:,2]-=jaw*f.get('chin_drop_m',0.0)*u  # deeper lower jaw toward the tip: a chin, a deep muzzle
    V[:,2]-=head*f.get('tip_drop_m',0.0)*u**2  # straight, slightly down-turned nose line instead of an upturned tip
    ns=f.get('nose_scale')  # issue #125 golden: tip_width/tip_height also enlarge the nose leather; shrink the front band back about its centre (Pharaoh JSON has no key: unchanged)
    if ns:
        tx=V[head>0.5,0].max();L_=f['nose_len_m'];w=head*_ss((V[:,0]-(tx-L_))/(0.5*L_));b=w>0.5
        zc_=V[b,2].mean();k=1-w*(1-ns)
        V[:,1]*=k;V[:,2]=zc_+(V[:,2]-zc_)*k

    it=int(f.get('smooth_iters',0))  # relax sculpt lumps on the lengthened foreface (evaluators: 'lumpy blobs on the bridge')
    if it:
        E=np.unique(np.sort(np.r_[F[:,[0,1]],F[:,[1,2]],F[:,[2,0]]],1),axis=0);dg=np.maximum(np.bincount(E.ravel(),minlength=len(V)),1)[:,None]
        mk=(head*r)[:,None]*f.get('smooth_lambda',0.5)
        for _ in range(it):
            nb=np.zeros_like(V);np.add.at(nb,E[:,0],V[E[:,1]]);np.add.at(nb,E[:,1],V[E[:,0]]);V=V+mk*(nb/dg-V)
    e=C['eyelid']  # almond eye: draw upper and lower lids toward the eye's horizontal line
    for c in eye_c:
        dd=np.hypot(V[:,0]-c[0],V[:,2]-c[2]);side=(np.sign(V[:,1])==np.sign(c[1]))
        k=head*side*_g(dd,e['ring_r_m'],e['ring_w_m'])*(np.abs(V[:,1])>abs(c[1])-0.01)
        V[:,2]=c[2]+(V[:,2]-c[2])*(1-e['close']*k)
        V[:,0]=c[0]+(V[:,0]-c[0])*(1+e['widen']*k)

    for rs in C.get('region_smooth',[]):  # relax sculpted skin ripples in a region (evaluators: 'crumpled rubber folds on the neck'); mask = summed weight of bones with these name prefixes
        mk=wsum(lambda n,p=tuple(rs['prefixes']):n.startswith(p))
        if 'zmax_m' in rs:mk=mk*_ss((rs['zmax_m']-V[:,2])/0.02)
        E=np.unique(np.sort(np.r_[F[:,[0,1]],F[:,[1,2]],F[:,[2,0]]],1),axis=0);dg=np.maximum(np.bincount(E.ravel(),minlength=len(V)),1)[:,None]
        for _ in range(int(rs['iters'])):
            nb=np.zeros_like(V);np.add.at(nb,E[:,0],V[E[:,1]]);np.add.at(nb,E[:,1],V[E[:,0]]);V=V+(mk*rs['lambda'])[:,None]*(nb/dg-V)
    hf=C.get('eye_hollow_fill')
    if hf:  # shallower orbital hollow around the eye: the hollows above/below the eye render as dark 'painted brow patches' (shading, not colour: unchanged by coat colour, flow, lift, relief)
        N_=_vnormals(V,F)
        for c in eye_c:
            dd=np.linalg.norm(V-c,axis=1);g_=head*np.exp(-0.5*((dd-hf['ring_r_m'])/hf['ring_w_m'])**2)*(np.sign(V[:,1])==np.sign(c[1]))
            V=V+N_*(g_*hf['depth_m'])[:,None]
    tt=C.get('tail_taper')
    if tt:  # tail thins from root to tip (evaluators: 'tail the same thickness root to tip'); each caudal bone's ring scaled about that bone's centroid, blended by weight
        ci=[i for i,n in enumerate(names) if n.startswith('Ca_')];dom_=W.argmax(1);cen=np.zeros_like(V);sc_=np.zeros(len(V));wt=np.zeros(len(V))
        for i in ci:
            k_=int(names[i][3:]);dm=dom_==i
            if not dm.any():continue
            c_=V[dm].mean(0);s_=1-tt['tip_scale_loss']*np.clip((k_-tt['from_bone'])/(21-tt['from_bone']),0,1)**tt['power']
            cen+=W[:,i:i+1]*c_;sc_+=W[:,i]*s_;wt+=W[:,i]
        m_=wt>1e-6;cen[m_]/=wt[m_,None];sc_[m_]/=wt[m_]
        V[m_]=cen[m_]+(V[m_]-cen[m_])*(1-wt[m_,None]*(1-sc_[m_,None]))
    lm=C.get('landmarks')
    if lm:  # lean-sighthound surface landmarks (evaluators: 'boneless sausage torso, no ribs, shoulder blade or hip bones'); outward/inward along the normal
        N_=_vnormals(V,F);d_=np.zeros(len(V))
        r=lm.get('ribs')
        if r:
            hw_=_prof(V[trunk>0.5,0],np.abs(V[trunk>0.5,1]),V[:,0],np.max,0.01)
            lat=np.clip((np.abs(V[:,1])/np.maximum(hw_,1e-3)-r.get('lat_from',0.55))/r.get('lat_ramp',0.3),0,1)
            box=_ss((V[:,0]-r['x_min_m'])/0.02)*_ss((r['x_max_m']-V[:,0])/0.02)*_ss((V[:,2]-r['z_min_m'])/0.02)*_ss((r['z_max_m']-V[:,2])/0.02)
            d_+=trunk*lat*box*r['amp_m']*np.sin(np.pi*np.clip((V[:,0]-r['x_min_m'])/(r['x_max_m']-r['x_min_m']),0,1))*np.cos(2*np.pi*(V[:,0]+r.get('slant',0.0)*(V[:,2]-r['z_max_m'])+r.get('curve',0.0)*(V[:,2]-r['z_max_m'])**2-r['x_min_m'])/r['spacing_m'])  # window: strongest mid-range, slanted like ribs (dorsocaudal to ventrocranial)
        for b_ in lm.get('bumps',[]):  # point bumps (tuber coxae) and line ridges (spine of scapula) mirrored left/right
            for sy in(1,-1):
                p0=np.array(b_['p0_m'])*[1,sy,1];p1=np.array(b_.get('p1_m',b_['p0_m']))*[1,sy,1];ab=p1-p0;L2=max(ab@ab,1e-12)
                t_=np.clip(((V-p0)@ab)/L2,0,1);q=p0+t_[:,None]*ab
                d_+=b_['amp_m']*np.exp(-0.5*(np.linalg.norm(V-q,axis=1)/b_['sigma_m'])**2)
        V=V+N_*d_[:,None]
    nk=C['neck']  # lean neck and clean throat line
    V[:,1]*=1-neck*(1-nk['width'])
    sp=np.interp(V[:,0],nk['spine_x_m'],nk['spine_z_m']);below=np.clip((sp-V[:,2])/nk['depth_m'],0,1)
    V[:,2]+=neck*below*nk['throat_lift_m']

    tk=C['trunk']  # deep chest to the elbow, moderate tuck-up, ribs sprung over a narrower waist
    vent=_ss((tk['mid_z_m']-V[:,2])/(tk['mid_z_m']-tk['bottom_z_m']))
    dz=-tk['brisket_drop_m']*_g(V[:,0],tk['brisket_x_m'],tk['brisket_s_m'])+tk['tuck_lift_m']*_g(V[:,0],tk['tuck_x_m'],tk['tuck_s_m'])
    V[:,2]+=trunk*vent*dz
    V[:,1]*=1-trunk*(1-tk['waist_width'])*_g(V[:,0],tk['tuck_x_m'],tk['tuck_s_m'])
    V[:,1]*=1+trunk*(tk['rib_spring']-1)*_g(V[:,0],tk['brisket_x_m'],tk['brisket_s_m'])
    V[:,1]*=1+trunk*(tk.get('width_all',1.0)-1)  # issue #125 golden: broader trunk everywhere (Pharaoh JSON has no key: unchanged)

    p=C['paw']  # separate toes: shallow grooves between four digits on the dorsal paw
    N=_vnormals(V,F);gr=np.zeros(len(V))
    for side in(1,-1):
        for nm in(('finger_L','finger_R'),('toe_L','toe_R')):
            mm=np.isin(np.array(names)[W.argmax(1)],nm[0 if side>0 else 1])
            if not mm.any():continue
            yc=V[mm,1].mean();hw=(V[mm,1].max()-V[mm,1].min())/2
            u=(V[:,1]-yc)/hw
            g=sum(_g(u,c,p['groove_w']) for c in(-0.5,0,0.5))*_ss((V[:,2]-p['above_z_m'])/0.006)
            gr+=np.where(np.abs(V[:,0]-V[mm,0].mean())<0.06,g,0)*(np.sign(V[:,1])==side)
    V-=N*(paw*gr*p['groove_depth_m'])[:,None]

    for pre,amt in C['muscle']['bulge_m'].items():  # muscle mass under the skin: thigh, second thigh, shoulder
        V+=N*(wsum(lambda n,pre=pre:n.startswith(pre))*amt)[:,None]

    if 'skull_width' in C:  # issue #125 golden: broad skull behind the stop (Pharaoh JSON has no key)
        sk=C['skull_width'];V[:,1]*=1+head*(sk['width']-1)*_ss((sk['x_max_m']-V[:,0])/sk['blend_m'])
    if 'ear_drop' in C:V=_ear_drop(V,head,C['ear_drop'],V0)
    if 'ear_flap' in C:V=_ear_flap(V,head,C['ear_flap'],V0)  # issue #125 golden: re-lay the erect pinna as a flap folded over a hinge  # issue #125 golden: fold the erect pinna into a hanging ear (absent for the Pharaoh)
    V=V+head[:,None]*(head_pts(V,C)-V)  # whole head larger about the skull-neck junction (last, so the edits above keep their rest-space anchors)
    if 'sculpt' in C:V=_sculpt(V,F,W,names,C['sculpt'])  # 2026-11-27 re-sculpt of muzzle and legs, final rest-space coordinates
    if 'prepuce' in C:V=add_prepuce(V,F,C['prepuce'])  # 2026-12-07 issue #178: neutered male, after every other edit
    return V

def _tube_profile(a,b,H,f,n=400):
    """Sheath cross-section from the top down one side, as (radial, height, normal) samples by arc length: a quarter ellipse with
    half width a and height b (the round top), a vertical wall, then a fillet of radius f into the body wall; total height H.
    Radial grows monotonically, so a partial fade never folds."""
    c=H-b;assert c>f>0,(c,f)
    p1=np.linspace(0,np.pi/2,n);n1=np.c_[b*np.sin(p1),a*np.cos(p1)];n1/=np.linalg.norm(n1,axis=1)[:,None]
    seg1=np.c_[a*np.sin(p1),c+b*np.cos(p1),n1]
    z2=np.linspace(c,f,n);seg2=np.c_[np.full(n,a),z2,np.ones(n),np.zeros(n)]
    p3=np.linspace(0,np.pi/2,n);seg3=np.c_[a+f-f*np.cos(p3),f-f*np.sin(p3),np.cos(p3),np.sin(p3)]
    P=np.r_[seg1,seg2,seg3];s=np.r_[0,np.cumsum(np.linalg.norm(np.diff(P[:,:2],axis=0),axis=1))]
    return s,P,s[n-1]  # last: arc length of the round top

def add_prepuce(V,F,P):
    """Prepuce as a tube on the ventral midline of the caudal abdomen (rest frame: x cranial, z up, y lateral; issue #196, 2026-12-11).
    Cross-section (_tube_profile): round top (half ellipse, half_width_m by top_height_m), vertical sides, fillet_m into the body wall;
    height height_m. The skinned pose stretches this skin about 1.6 times sideways, so the rest top is taller than wide.
    The cranial end is the same section turned about a vertical axis (a round cap); its most cranial point, at the height of the
    cap centre, sits at orifice_x_m and carries the orifice (a dimple with a raised lip, facing cranially). Caudally the tube runs to
    orifice_x_m - length_m and fades into the body wall over the last base_blend_m. Each footprint vertex maps to the profile point
    at the same fraction of arc length, so wall vertices spread along the surface instead of stretching into slivers.
    Displacement is straight ventral (-z) plus the in-plane spread: per-vertex normals cross in the concave inguinal valley (2026-12-08)."""
    N=_vnormals(V,F);xo,L,H,a,f=P['orifice_x_m'],P['length_m'],P['height_m'],P['half_width_m'],P['fillet_m']
    s,Pr,so=_tube_profile(a,P['top_height_m'],H,f);re=a+f;xc=xo-a;x,y=V[:,0],V[:,1]
    cap=x>xc;dx=np.where(cap,x-xc,0.0);rf=np.hypot(dx,y);inside=rf<re
    t=np.clip(rf/re,0,1)*s[-1];pr=np.interp(t,s,Pr[:,0]);h=np.interp(t,s,Pr[:,1]);nr=np.interp(t,s,Pr[:,2]);nh=np.interp(t,s,Pr[:,3])
    # orifice: surface distance from the cranial point at the cap-centre height (end of the top arc), along arc and around the cap
    az=np.arctan2(y,np.maximum(dx,1e-9))*cap+(~cap)*np.pi/2*np.sign(y)
    dd=np.hypot(t-so,pr*az);R=P['orifice_radius_m']
    off=-P['orifice_depth_m']*np.exp(-0.5*(dd/(0.6*R))**2)+P['lip_height_m']*np.exp(-0.5*((dd-1.4*R)/(0.3*R))**2)
    off*=cap  # the orifice is on the cap only
    pr=pr+off*nr;h=h+off*nh
    w=_ss((x-(xo-L))/P['base_blend_m'])*inside*_ss((-N[:,2]-P.get('ventral_from',0.3))/P['ventral_ramp'])  # ventral skin only
    u=np.where(rf>1e-9,1/np.maximum(rf,1e-9),0.0)
    nx=np.where(cap,xc+dx*u*pr,x);ny=np.where(cap,y*u*pr,np.sign(y)*pr)
    return V+np.c_[(nx-x)*w,(ny-y)*w,-h*w]

def _prof(x,v,xq,fn,step):  # per-slice envelope value (max/min) along x, interpolated; empty slices skipped
    e=np.arange(x.min(),x.max()+step,step);c=[];o=[]
    for a in e:
        k=np.abs(x-a)<step*0.75
        if k.sum()>=3:c.append(a);o.append(fn(v[k]))
    return np.interp(xq,c,o)

def _sculpt(V,F,W,names,S):
    V=V.copy();nm=list(names);X=V[:,0]
    sk=W[:,nm.index('skull')];jw=W[:,nm.index('jaw')];hd=sk+jw;js=jw/np.maximum(hd,1e-9)
    jf=_ss((js-0.35)/0.3)  # lip-margin vertices carry mixed skull/jaw weights: sharpen so the two lips move apart in the edits below
    m=S.get('muzzle')
    if m:
        up=(hd>0.5)&(js<0.5)&(X>m['x0_m']);lo=(hd>0.5)&(js>=0.5)&(X>m['x0_m']);tip=X[hd>0.5].max()
        top=_prof(X[up],V[up,2],X,np.max,0.004);uz=_prof(X[up],V[up,2],X,np.min,0.004)
        jt=_prof(X[lo],V[lo,2],X,np.max,0.004);jb=_prof(X[lo],V[lo,2],X,np.min,0.004);jtip=X[lo].max()
        # A: straighter, less down-sloping nasal bridge (FCI: parallel planes); lift grows toward the nose, zero at the lip line
        lift=m['top_lift_m']*np.clip((X-m['x0_m'])/(tip-m['x0_m']),0,1)
        V[:,2]+=hd*(1-jf)*(X>m['x0_m'])*lift*_ss((V[:,2]-uz)/np.maximum(top-uz,1e-3))
        # B: close the open lip slit: raise the lower lip to just under the upper lip, zero at the jaw underside (deeper lower jaw)
        g=np.clip(uz-m['lip_overlap_m']-jt,0,m['lip_max_m'])*_ss((X-m['x0_m'])/0.01)*(X<=jtip+0.002)
        V[:,2]+=hd*jf*g*_ss((V[:,2]-jb)/np.maximum(jt-jb,1e-3))
        # C: longer lower jaw (stronger chin closer under the nose)
        V[:,0]+=hd*jf*m['jaw_extend_m']*_ss((X-m['jaw_x0_m'])/max(jtip-m['jaw_x0_m'],1e-3))
        # D: nostrils, alar slits and philtrum pressed into the nose along the skin normal (positions shared with real.py nose colours)
        N=_vnormals(V,F);sd=W.argmax(1)==nm.index('skull');nx=V[hd>0.5,0].max();lz=V[sd&(V[:,0]>nx-0.03),2].min();d=np.zeros(len(V))
        nb_=m.get('nose_pull_keep',1.0)
        if nb_<1:  # pull the nose cap back: measured s13, nose stands ~2 cm ahead of lip and jaw; compress x beyond nose_pull_x_m above the lip (interior palate ends behind it)
            x0_=m['nose_pull_x_m'];k_=(hd>0.5)*_ss((V[:,2]-m['nose_pull_zmin_m'])/0.006)*(V[:,0]>x0_)
            V[:,0]=np.where(k_>0,V[:,0]-k_*(V[:,0]-x0_)*(1-nb_),V[:,0]);N=_vnormals(V,F);nx=V[hd>0.5,0].max()
        rb=m.get('nose_round_m',0)
        if rb:  # round the top-front edge of the muzzle end into the bridge: measured s34, the nose front is a flat vertical plate ~48 mm tall (lip+2..+50 mm), read as a mole snout
            zc=lz+m['nose_round_z0_m'];ztp=V[(hd>0.5)&(V[:,0]>nx-0.01),2].max();u_=np.clip((V[:,2]-zc)/max(ztp-zc,1e-3),0,1)
            V[:,0]-=hd*rb*u_**2*_ss((V[:,0]-(nx-m['nose_round_len_m']))/m['nose_round_len_m']);N=_vnormals(V,F);nx=V[hd>0.5,0].max()
        uf=m.get('under_fill_m',0)
        if uf:  # bring upper lip and chin forward under the nose: measured s13, the nose cap stood ~2 cm ahead of lip and jaw (mole/pig snout); dog nose overhangs the lip only a little
            zb=m['under_fill_top_m'];V[:,0]+=hd*uf*_ss((V[:,0]-m['under_fill_x0_m'])/0.03)*_ss((zb-V[:,2])/m.get('under_fill_blend_m',0.015));N=_vnormals(V,F)
        tw=m.get('tip_widen',0)
        if tw:  # wider muzzle end so the nose sits flush on a wedge, not a cap on a thin tube (evaluators: 'muzzle thins to a tube, nose pops out like a plug')
            g_=np.exp(-0.5*((V[:,0]-(nx-m['tip_widen_x_m']))/m['tip_widen_s_m'])**2);V[:,1]*=1+hd*tw*g_;N=_vnormals(V,F)
        pb=m.get('pad_bulge_m',0)
        if pb:  # nose leather as a raised block standing proud of the haired skin (bare planum, wraps over the top), instead of a flat disc on a tube end
            pw=sd*_ss((V[:,0]-(nx-m['pad_len_m']))/0.003)*_ss((V[:,2]-(lz+0.016))/0.003)*np.clip((N[:,0]-0.1)/0.3,0,1)
            V+=N*(pw*pb)[:,None];N=_vnormals(V,F)
        nf=m.get('nose_fwd_m',0)
        if nf:  # domed forward bulge of the leather front over the upper lip, after the pad bulge (before it, the moved nx put the pad's 3 mm ramp on the top surface: crease): s38 side view read as a flat plate slanting back (all evaluators 'too flat in side view')
            V[:,0]+=sd*nf*np.exp(-0.5*((V[:,2]-(lz+m['nose_fwd_z_m']))/m['nose_fwd_sz_m'])**2-0.5*(V[:,1]/m['nose_fwd_sy_m'])**2)*_ss((V[:,0]-(nx-m['nose_fwd_len_m']))/m['nose_fwd_len_m']);N=_vnormals(V,F);nx=V[hd>0.5,0].max()
        for sy in(1,-1):
            ns=int(m.get('slit_steps',2));tt=np.linspace(0,1,ns)  # comma nostril: opening plus a slit sweeping sideways-back-down (steps>2 draws the curve)
            for cx,cy,cz,sg,dp in [tuple((1-u_)*m['nostril_'+k]+u_*m['slit_'+k] for k in ('x_m','y_m','z_m','sigma_m','depth_m')) for u_ in tt]:
                d=np.maximum(d,dp*np.exp(-0.5*(((V[:,0]-(nx-cx))**2+(V[:,1]-sy*cy)**2+(V[:,2]-(lz+cz))**2)/sg**2)))
        ph=m['philtrum_depth_m']*np.exp(-0.5*(V[:,1]/m['philtrum_sigma_m'])**2)*_ss((V[:,0]-(nx-0.012))/0.004)*(_ss((lz+m['philtrum_top_m']-V[:,2])/m['philtrum_top_blend_m']) if m.get('philtrum_top_blend_m') else (V[:,2]<lz+m['philtrum_top_m']))  # soft top: s36 hard cut left a dark step at the groove's top end
        V-=N*(hd*np.maximum(d,ph))[:,None]
        ab=m.get('alar_bulge_m',0)
        if ab:  # 2026-12-06 alar wing: rounded fold standing proud over the comma slit (evaluators: 'nostril a flat cut with no wing curling in'); default off
            N=_vnormals(V,F);g_=sum(np.exp(-0.5*(((V[:,0]-(nx-m['alar_x_m']))**2+(V[:,1]-sy*m['alar_y_m'])**2+(V[:,2]-(lz+m['alar_z_m']))**2)/m['alar_sigma_m']**2)) for sy in(1,-1))
            V+=N*(hd*ab*g_*(1-np.clip(d/(0.5*m['nostril_depth_m']),0,1)))[:,None]  # not inside the pressed opening
        lp=m.get('lip_line')
        if lp:  # E: straight lip line. The upper-lip margin (outer half of the section) rises into a 'smile' toward the corner; move a band around it onto a straight line from the nose to the mouth corner
            X=V[:,0];hw=_prof(X[hd>0.5],np.abs(V[hd>0.5,1]),X,np.max,0.004);ou=(hd>0.5)&(jf<0.5)&(np.abs(V[:,1])>0.6*hw)&(X>lp['x_back_m'])&(X<lp['x_front_m'])
            uo=_prof(X[ou],V[ou,2],X,np.min,0.006)
            zt=lp['z_front_m']+(X-lp['x_front_m'])*lp['slope']
            band=np.exp(-0.5*((V[:,2]-uo)/lp['band_m'])**2)*_ss((X-lp['x_back_m'])/lp.get('back_fade_m',0.01))*_ss((lp['x_front_m']-X)/0.01)
            V[:,2]+=hd*band*np.clip(zt-uo,-lp['max_m'],lp['max_m'])
            # lip edge: the upper lip margin stands slightly proud of the lower jaw, giving a real lip edge and its shadow
            N=_vnormals(V,F);uo2=_prof(X[ou],V[ou,2],X,np.min,0.006)
            ed=(1-jf)*np.exp(-0.5*((V[:,2]-uo2-lp['edge_above_m'])/lp['edge_band_m'])**2)*_ss((X-lp.get('edge_x_back_m',lp['x_back_m']))/0.02)*_ss((lp['x_front_m']-0.01-X)/0.01)
            V+=N*(hd*ed*lp['edge_m'])[:,None]
    for bn,cn,ops in S.get('legs',[]):  # leg sections in the bone frame: t along the bone (0 origin, 1 child joint), c caudal, l lateral
        for sd_ in('L','R'):
            b=nm.index(bn+'_'+sd_);w=np.minimum(W[:,b]+W[:,nm.index(cn+'_'+sd_)],1);k=w>1e-4  # bone + child weight: joint landmarks (carpus, hock) sit where the two blend
            if not k.any():continue
            o=_BP[bn+'_'+sd_];e=_BP[cn+'_'+sd_]-o;Ln=np.linalg.norm(e);a=e/Ln
            c=np.array([-1.,0,0])+a[0]*a;c/=np.linalg.norm(c);l=np.cross(a,c)
            P=V-o;t=P@a/Ln;dm=k&(W.argmax(1)==b)
            cen=np.stack([_prof(t[dm],P[dm,j],t[k],np.mean,0.05) for j in range(3)],1);R=P[k]-cen
            R=R-np.outer(R@a,a);rc=R@c;rl=R@l
            ec=_prof(t[dm],P[dm]@c,t[k],np.max,0.05)-cen@c;ec=np.maximum(ec,1e-3)
            dsp=np.zeros((k.sum(),3))
            for op in ops:
                gg=_g(t[k],op['t'],op['s'])
                if op['op']=='scale':dsp+=gg[:,None]*((op['c']-1)*rc[:,None]*c+(op['l']-1)*rl[:,None]*l)
                if op['op']=='caudal':dsp+=(gg*op['m']*np.clip(rc/ec,0,1)**2)[:,None]*c
            V[k]+=w[k,None]*dsp
    sp=S.get('spur_flatten')
    if sp:  # backward spur behind the carpus (measured 12-14 mm proud of the leg outline at z 0.08-0.09 m): pull its caudal side back toward the outline
        for sy in(1,-1):
            k=(np.abs(V[:,1]-sy*sp['y_m'])<sp['yw_m'])*_ss((V[:,2]-sp['z0_m'])/0.01)*_ss((sp['z1_m']-V[:,2])/0.01)*(V[:,0]<sp['x_back_m'])*(V[:,0]>sp['x_back_m']-0.035)  # foreleg only (hind metatarsus shares this height)
            V[:,0]+=k*(sp['x_back_m']-V[:,0])*(1-sp['keep'])
    return V

def head_pts(P,C):  # same transform for points rigidly on the skull (eye muscle rings)
    h=C['head'];piv=np.array(h['pivot_m']);return piv+(P-piv)*h['scale']

if __name__=='__main__':  # self-check: zero-strength config leaves the mesh unchanged; default config moves only intended regions
    import json,os,sys;sys.path.insert(0,os.path.dirname(__file__));from fk import load_skin,ROOT
    V,T,F,b=load_skin();C=json.load(open(os.path.join(os.path.dirname(__file__),'shape.json')))
    Z=json.loads(json.dumps(C));Z['mouth']['extra_close_deg']=0;Z['nose']['blunt_keep']=1;Z['foreface'].update(stretch=1,tip_width=1,tip_height=1,tip_drop_m=0)
    Z['eyelid'].update(close=0,widen=0);Z['neck'].update(width=1,throat_lift_m=0);Z['trunk'].update(brisket_drop_m=0,tuck_lift_m=0,waist_width=1,rib_spring=1);Z['paw']['groove_depth_m']=0;Z['head']['scale']=1;Z['muscle']['bulge_m']={}
    ec=[load_skin(ROOT+'assets/skins/%s.skn'%e)[0].mean(0) for e in('m_Eye_L','m_Eye_R')]
    assert np.abs(apply_shape(V,F,b,Z,ec)-V).max()<1e-12
    D=np.linalg.norm(apply_shape(V,F,b,C,ec)-V,axis=1);print('SHAPE moved verts',int((D>1e-4).sum()),'max mm',round(D.max()*1000,1))
    W=np.zeros((len(V),len(b)))
    for i,x in enumerate(b):W[x['vid'],i]=x['w']
    dom=np.array([b[d]['name'] for d in W.argmax(1)]);tip=np.isin(dom,['Ca_%d'%i for i in range(11,22)])
    assert D[tip].max()<1e-4,'tail moved'
    print('SHAPE self-check ok')

def _ear_drop(V,head,e,V0=None):
    """Hanging ear from the erect pinna (issue #125, golden). Per side, ear vertices (head-weighted, above base_z, lateral of min_y,
    caudal of front_x) are shortened toward the base, widened along x about the ear's centre, then turned about a cranio-caudal axis
    through (y=+-pivot_y, z=pivot_z) so the tip falls outward and down. The turn grows with height over blend_m, so the base bends
    instead of kinking. Declared visual assumptions; sizes in shape JSON."""
    V=V.copy()
    for sgn in (1,-1):
        y=V[:,1]*sgn
        if 'pre_z_m' in e:  # select the pinna in unedited rest space (the same mask real.py uses for ear coat), so no cranium skin is folded with it
            r=(head>0.5)*(V0[:,1]*sgn>e.get('pre_min_y_m',0.025))*_ss((V0[:,2]-e['pre_z_m'])/e['blend_m'])
        else:r=head*(y>e['min_y_m'])*(V[:,0]<e['front_x_m'])*_ss((V[:,2]-e['base_z_m'])/e['blend_m'])
        if not r.any():continue
        cx=np.average(V[:,0],weights=r)
        if e.get('flat',0):  # flatten the cupped pinna toward its best-fit plane before the fold, so it hangs as a flap
            k=r>0.5;c=V[k].mean(0);_,_,vt=np.linalg.svd(V[k]-c,full_matrices=False);n=vt[2]
            V-=(e['flat']*r*((V-c)@n))[:,None]*n
        if e.get('twist_deg'):  # turn the pinna about a vertical axis first, so its concave (forward) face looks lateral and the fold lays it against the cheek
            k=r>0.5;cxy=V[k,:2].mean(0);t=sgn*np.radians(e['twist_deg'])*r;dx,dy=V[:,0]-cxy[0],V[:,1]-cxy[1];ct,st=np.cos(t),np.sin(t)
            V[:,0]=cxy[0]+ct*dx-st*dy;V[:,1]=cxy[1]+st*dx+ct*dy
        V[:,2]=e['base_z_m']+(V[:,2]-e['base_z_m'])*(1-r*(1-e['length']))
        V[:,0]=cx+(V[:,0]-cx)*(1+r*(e['width']-1))
        a=-sgn*np.radians(e['angle_deg'])*r;py,pz=sgn*e['pivot_y_m'],e['pivot_z_m']
        dy,dz=V[:,1]-py,V[:,2]-pz;c,s=np.cos(a),np.sin(a)
        V[:,1]=py+c*dy-s*dz;V[:,2]=pz+s*dy+c*dz
        V[:,1]+=sgn*r*e.get('out_m',0.0)
        V[:,0]+=r*e.get('forward_m',0.0)
    return V

def _ear_flap(V,head,e,V0):
    """Hanging ear (issue #125, golden). The pinna (head-weighted, unedited z > pre_z_m, |y| > pre_min_y_m) is described in its own
    principal frame: u along its height from the root, v across its width, d through its thickness (d > 0 on the forward, concave face).
    It is re-laid in the y-z plane over a half-circle hinge of radius hinge_m that starts at the root and turns outward, then hangs
    straight down beside the skull; arc length = u * length. The concave face ends on the inside of the fold, against the head.
    x keeps the root's x plus v * width (v is mostly cranio-caudal). Declared visual assumptions; sizes in shape JSON."""
    V=V.copy()
    for sgn in (1,-1):
        m=(head>0.5)&(V0[:,2]>e['pre_z_m'])&(V0[:,1]*sgn>e.get('pre_min_y_m',0.025))
        if m.sum()<10:continue
        P=V[m];c=P.mean(0);_,_,vt=np.linalg.svd(P-c,full_matrices=False)
        a1=vt[0]*np.sign(vt[0][2]);a3=vt[2]*np.sign(vt[2][0]);a2=np.cross(a3,a1)
        u=(P-c)@a1;u-=np.percentile(u,e.get('root_pct',3));u=np.clip(u,0,None);v=(P-c)@a2;d=(P-c)@a3
        root=P[u<np.percentile(u,8)].mean(0);R=e['hinge_m'];s=u*e['length'];th=e.get('thick',1.0)
        yb,zb=root[1]*sgn,root[2];cy=yb+R
        arc=s<np.pi*R;ang=np.pi-s/R
        y=np.where(arc,cy+R*np.cos(ang),yb+2*R);z=np.where(arc,zb+R*np.sin(ang),zb-(s-np.pi*R))
        ny=np.where(arc,-np.cos(ang),-1.0);nz=np.where(arc,-np.sin(ang),0.0)  # unit normal toward the inside of the fold
        y=y+th*d*ny;z=z+th*d*nz
        x=root[0]+e.get('forward_m',0.0)+v*e.get('width',1.0)*np.sign(a2[0] if abs(a2[0])>1e-6 else 1)
        Q=np.c_[x,sgn*(y+e.get('out_m',0.0)),z]
        if e.get('blend_m'):Q=P+_ss(u/e['blend_m'])[:,None]*(Q-P)  # root band eases from the skull surface into the hinge, so faces at the mask edge do not tear
        V[m]=Q
        if 'tuck_y_m' in e:  # the pinna's lateral rim below the flap mask stays erect as a lobe: press it flat against the skull side
            t=(head>0.5)&~m&(V0[:,2]>e['tuck_z_m'])&(V0[:,1]*sgn>e['tuck_y_m'])
            V[t,1]=sgn*(e['tuck_y_m']+(V[t,1]*sgn-e['tuck_y_m'])*e.get('tuck_keep',0.2))
    return V
