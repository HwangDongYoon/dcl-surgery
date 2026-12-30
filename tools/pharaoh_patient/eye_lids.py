"""Half-open lids over the eyes of a finished export (issue #125; review of PR 420, 2026-12-25).
real.py sets a bare sphere into the open socket and export_unity.py bakes it after transform_apply, which loses the object coordinates
its iris is drawn in: the exported eye was a lidless ball of one flat brown. An anaesthetised dog lies with the lids half shut.
Rewrites eyes.bytes (per eye a cap round the gaze: ball inside the lid opening, a thin lid shell around it that ends under the skin),
eye_albedo.png (iris and pupil turned down and inward, third eyelid over the inner corner, lid margin, lid in the colour of the skin beside the eye) and eye_gloss.png (alpha = share of
patient.pharaoh.eye_smoothness; red = metallic = 0). No skin or coat point moves, so no cloth or topology cache changes.
Both eyes share one texture: u,v = azimuthal map round the gaze, u toward the nose, v toward the top of the head.
Unity patient-local frame in metres (export_unity.py header). Every number is in the eye JSON.
Run: blender -b --python eye_lids.py -- <data dir> <eyes.bytes of the export with the plain balls> <eye json> <coat json>
Only the pictures again: ... -- picture <data dir> <eye json> <coat json>"""
import sys,os,struct,json,numpy as np
def ss(t):t=np.clip(t,0,1);return t*t*(3-2*t)
def unit(a):return a/np.maximum(np.linalg.norm(a,axis=-1,keepdims=True),1e-12)
def rd(p):
    b=open(p,'rb').read();nv,ni=struct.unpack('<2i',b[:8]);return np.frombuffer(b,'<f4',nv*8,8).reshape(-1,8).astype(float),np.frombuffer(b,'<i4',ni,8+nv*32).reshape(-1,3)
def slit(A,B,J):  # degrees outside (+) or inside (-) the lid opening at A toward the nose, B toward the top of the head
    h=np.where(B>0,J['slit_upper_deg'],J['slit_lower_deg']);x=np.abs(A)/J['slit_half_length_deg'];return np.where(x<1,np.abs(B)-h*(1-np.minimum(x,1)**J['slit_power']),np.hypot(np.abs(A)-J['slit_half_length_deg'],B))
POSES='','Poses/dorsal_relaxed/','Poses/lateral/'
def load(p):
    b=open(p,'rb').read();n,k=struct.unpack('<2i',b[:8]);f=np.frombuffer(b,'<f4',-1,8);return f[:n*k*3].reshape(n,k,3),f[n*k*3:n*(k*3+3)].reshape(n,3),f[n*(k*3+3):]
def save(p,q,c,r):open(p,'wb').write(struct.pack('<2i',len(q),q.shape[1])+q.astype('<f4').tobytes()+c.astype('<f4').tobytes()+r.tobytes())
def lid_hair(d,Q):
    """How many strands at the end of the list an earlier run put on the lids: they are rooted exactly on them."""
    from mathutils.bvhtree import BVHTree
    V,T=rd(os.path.join(d,'eyes.bytes'));shell=BVHTree.FromPolygons(V[:,:3].tolist(),T.tolist());old=0
    while shell.find_nearest(Q[len(Q)-1-old,0].tolist())[3]<1e-6:old+=1
    return old
def picture(d,J,C,tone):
    """eye_albedo.png and eye_gloss.png. The dark margin of a lid is thin, wider toward the outer corner; only its edge on the ball is wet; the inner corner is a
    round pink pit (N707: a band of one width, shiny all over and pointed at both ends, read as a rubber ring)."""
    import bpy
    J={**J,**json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)),'eye_rim.json')))}
    n=J['texture_px'];x=((np.arange(n)+.5)/n*2-1)*J['cap_deg'];A,B=np.meshgrid(x,x);o=slit(A,B,J);rg=np.random.default_rng(125)
    gr=rg.standard_normal((n,n));gr=sum(np.roll(gr,(i,j),(0,1)) for i in range(-1,2) for j in range(-3,4))/21**.5
    e=np.hypot(A-J['gaze_medial_deg'],B+J['gaze_lower_deg'])/J['iris_deg'];pf=C['pupil_frac'];rgb=lambda v:np.array(v,float)/255
    eye=np.stack([np.interp(e,[pf,pf+.05,.75,.95,1.05],[m,i_,o_,o_*.35,m]) for m,i_,o_ in zip((.02,.015,.012),rgb(C['eye_amber_inner']),rgb(C['eye_amber']))],-1)*(1+.12*gr)[...,None]
    # third eyelid over the inner corner, its free edge a shallow arc with a darker margin
    te=A-J['third_from_deg']-J['third_curve_per_deg']*B**2;tk=ss(te/1.5+.5)[...,None];td=1-J['third_edge_dark']*np.exp(-(te/2.5)**2);eye=eye*(1-tk)+tk*(rgb(J['third_srgb'])*(td*(1+.05*gr))[...,None])
    cre=1-J['crease_dark']*np.exp(-((o-J['crease_deg'])/J['crease_width_deg'])**2)*(B>0)
    # the lid carries the grain of the coat beside it, which runs from the nose backward: dots of half a millimetre showed the edge of the lid as an oval (N708)
    px=n/(2*J['cap_deg']);gl=np.random.default_rng(708).standard_normal((n,n))
    for ax,deg in((1,J['lid_grain_long_deg']),(0,J['lid_grain_wide_deg'])):h=max(int(round(deg*px/2)),1);gl=sum(np.roll(gl,i,ax) for i in range(-h,h+1))
    lid=tone*(cre*(1+J['lid_grain']*gl/gl.std()))[...,None]
    pit=np.hypot(A-J['slit_half_length_deg']+J['pit_from_end_deg'],B)-J['pit_radius_deg'];g=J['pit_blend_deg'];out=-g*np.logaddexp(-o/g,-pit/g);s=np.clip(.5-.5*A/J['slit_half_length_deg'],0,1)
    w=(J['rim_inner_deg']+(J['rim_outer_deg']-J['rim_inner_deg'])*s)*(1+J['rim_uneven']*np.sin(A*.19+B*.07+1.3)*np.cos(A*.083-B*.11));m=ss((out-w)/(w*J['rim_fade']))
    k,q,wet=ss(o/1.0+.5),ss(.5-pit/J['pit_blend_deg']),1-ss((out-J['wet_deg'])/J['wet_deg']);mix=lambda a,b,t_:a*(1-t_)+b*t_
    lid=mix(mix(rgb(J['margin_srgb']),lid,m[...,None]),rgb(J['pit_srgb'])*(1+.06*gr)[...,None],q[...,None]);img=mix(eye,lid,k[...,None])
    sm=mix(J['smooth_eye'],mix(mix(mix(J['smooth_rim'],J['smooth_lid'],m),J['smooth_margin'],wet),J['smooth_pit'],q),k)
    for name,c3,al,space in(('eye_albedo',img,None,'sRGB'),('eye_gloss',np.zeros((n,n,3)),sm,'Non-Color')):
        im=bpy.data.images.new(name,n,n,alpha=al is not None);im.colorspace_settings.name=space;im.alpha_mode='CHANNEL_PACKED' if al is not None else 'NONE'
        im.pixels[:]=np.dstack([np.clip(c3,0,1),np.ones((n,n)) if al is None else al]).astype(np.float32).ravel();im.filepath_raw=os.path.join(d,name+'.png');im.file_format='PNG';im.save()
def beside(d,J):
    """Colour of the skin picture beside both eyes, read again from the finished folder: under_coat.py and tone changes come after the lids."""
    import bpy
    V,_=rd(os.path.join(d,'eyes.bytes'));S,_=rd(os.path.join(d,'skin.bytes'));im=bpy.data.images.load(os.path.join(d,'skin_albedo.png'));w,h=im.size;px=np.array(im.pixels[:],np.float32).reshape(h,w,4)[...,:3];got=[]
    for s in(1,-1):
        E=V[V[:,0]*s>0];c=(E[:,:3].min(0)+E[:,:3].max(0))/2;g=unit(E[np.abs(E[:,6]-.5)+np.abs(E[:,7]-.5)<1e-6][:,:3].mean(0)-c);D=S[:,:3]-c;rho=np.linalg.norm(D,axis=1);r=np.linalg.norm(E[:,:3]-c,axis=1).min()
        k=(rho-r>J['coat_sample_m'][0])&(rho-r<J['coat_sample_m'][1])&(D@g>0);xy=np.clip((S[k][:,6:8]*[w,h]).astype(int),0,[w-1,h-1]);got.append(px[xy[:,1],xy[:,0]].mean(0));print('LID colour',(got[-1]*255).round(),'points',k.sum())
    return np.mean(got,0)
def main(d,balls,js,coat):
    import bpy
    old=lid_hair(d,load(os.path.join(d,'fibres.bytes'))[0]);print('LID hair taken off before the lids change',old)  # afterwards it is no longer rooted on them
    for p in POSES if old else():q,c,r=load(os.path.join(d,p+'fibres.bytes'));save(os.path.join(d,p+'fibres.bytes'),q[:len(q)-old],c[:len(c)-old],r)
    J=json.load(open(js));C=json.load(open(coat));V,_=rd(balls);S,_=rd(os.path.join(d,'skin.bytes'));cap=np.radians(J['cap_deg'])
    im=bpy.data.images.load(os.path.join(d,'skin_albedo.png'));w,h=im.size;px=np.array(im.pixels[:],np.float32).reshape(h,w,4)[...,:3]
    verts,tris,tone=[],[],[];nr,ns=J['rings'],J['segments'];th=np.linspace(0,cap,nr+1)[1:];ph=np.arange(ns+1)*2*np.pi/ns
    for s in(1,-1):
        q=V[V[:,0]*s>0];c=(q[:,:3].min(0)+q[:,:3].max(0))/2;r=np.linalg.norm(q[:,:3]-c,axis=1).max();g=unit(q[q[:,7]>q[:,7].max()-1e-4][:,:3].mean(0)-c)
        mid=S[(np.abs(S[:,0])<0.01)&(np.abs(S[:,1]-c[1])<0.1)];nose=mid[np.argmax(mid[:,2]),:3]
        a=nose-c;a=unit(a-(a@g)*g);b=np.cross(g,a);b*=-np.sign(b[1])                      # patient on its back: the top of the head is down (-y)
        D=S[:,:3]-c;rho=np.linalg.norm(D,axis=1);k=(rho<r*2.5)&(rho>r);D,rho,U=D[k]/rho[k][:,None],rho[k],S[k][:,6:8]
        k=(rho-r>J['coat_sample_m'][0])&(rho-r<J['coat_sample_m'][1])&(D@g>0);xy=np.clip((U[k]*[w,h]).astype(int),0,[w-1,h-1]);tone.append(np.median(px[xy[:,1],xy[:,0]],0))
        T,P=np.meshgrid(np.r_[0,th],ph,indexing='ij');A,B=np.degrees(T)*np.cos(P),np.degrees(T)*np.sin(P);dirs=np.cos(T)[...,None]*g+np.sin(T)[...,None]*(np.cos(P)[...,None]*a+np.sin(P)[...,None]*b)
        R=r+J['lid_thickness_m']*ss(slit(A,B,J)/J['lid_ramp_deg']);F=dirs.reshape(-1,3);lim=np.empty(len(F))
        for i in range(0,len(F),512):  # way out to the skin where it lies over the ball
            cs=F[i:i+512]@D.T;lim[i:i+512]=np.where(cs>np.cos(np.radians(3)),rho[None],np.inf).min(1)
        # the lid runs from the ball's opening onto the skin beside it: the smoothed envelope of both fills the groove round the ball and ends under the skin
        lim=lim.reshape(R.shape);env=np.maximum(R,np.where(np.isfinite(lim),np.minimum(lim-J['under_skin_m'],r*J['fill_ratio']),0));keep=ss((slit(A,B,J)-J['lid_ramp_deg'])/J['lid_ramp_deg'])
        for _ in range(int(J['fill_smooth'])):
            v=env[:,:-1];p=np.concatenate([np.repeat(v[1:2].mean(1,keepdims=True),v.shape[1],1),v,v[-1:]]);m=(p[:-2]+p[2:]+np.roll(v,1,1)+np.roll(v,-1,1))/4;m=np.c_[m,m[:,:1]];env=env+0.5*(m-env)
        R=R+keep*(np.maximum(env,r)-R);X=c+R[...,None]*dirs
        I=np.arange((nr+1)*(ns+1)).reshape(nr+1,ns+1);i,j,k,l=I[:-1,:-1].ravel(),I[1:,:-1].ravel(),I[1:,1:].ravel(),I[:-1,1:].ravel();t=np.concatenate([np.stack([i,j,k],1),np.stack([i,k,l],1)])
        X=X.reshape(-1,3);f=np.cross(X[t[:,1]]-X[t[:,0]],X[t[:,2]]-X[t[:,0]]);ok=np.linalg.norm(f,axis=1)>1e-14;t,f=t[ok],f[ok]
        out=(f*(X[t].mean(1)-c)).sum(1)<0
        if out.all():t=t[:,::-1];f=-f
        else:assert not out.any(),'cap folds over'
        key=I.copy();key[0]=0;key[:,-1]=key[:,0];key=key.ravel();N=np.zeros((len(X),3))
        for m in range(3):np.add.at(N,key[t[:,m]],f)
        uv=np.stack([.5+.5*A/J['cap_deg'],.5+.5*B/J['cap_deg']],-1).reshape(-1,2)
        tris.append(t+sum(map(len,verts)));verts.append(np.c_[X,unit(N[key]),uv]);print('EYE','left' if s>0 else 'right','centre',c.round(4),'radius mm',round(r*1000,2),'nose way',a.round(2),'top way',b.round(2),'lid over ball mm max',round((R-r).max()*1000,2))
    M,T=np.concatenate(verts),np.concatenate(tris)
    open(os.path.join(d,'eyes.bytes'),'wb').write(struct.pack('<2i',len(M),T.size)+M.astype('<f4').tobytes()+T.astype('<i4').tobytes())
    picture(d,J,C,np.mean(tone,0))
    print('EYE verts',len(M),'triangles',len(T),'lid sRGB',(tone*255).round())
def hair(d,js):
    """Short hair on the lids (Mac verify of PR 423: from very near the lid was a bare round patch in the coat). Every new strand copies a strand rooted beside
    the eye: its colour and, up to lid_hair_max_m, its length. It lies flat on the lid in the mean direction of the coat beside it, turned along the margin where
    that would cross the opening, shorter toward the margin. (Copying each donor's own direction and bend gave tufts and hooks on the golden, whose hair is long
    and uneven there: Windows review of PR 426, 2026-12-26.) As many per area as in the coat beside it, times lid_hair_dense.
    Adds the same strands to fibres.bytes of the tied pose and, moved with the head, of the ultrasound poses (the app swaps those meshes, so counts must
    agree). Changes no other strand. Run it last; it first takes away the lid hair of an earlier run."""
    from mathutils.bvhtree import BVHTree
    J=json.load(open(js));V,T=rd(os.path.join(d,'eyes.bytes'));S,st=rd(os.path.join(d,'skin.bytes'))
    Q,C,rad=load(os.path.join(d,'fibres.bytes'));k=Q.shape[1];old=lid_hair(d,Q)
    Q,C=Q[:len(Q)-old],C[:len(C)-old];print('LID hair of an earlier run',old)
    # Coat that hangs across the lid opening ends before it: on the golden a tuft from the base of the ear hid half the eye, which read as a small hole (N288).
    keep=np.ones(len(Q))
    for s in(1,-1):
        E=V[V[:,0]*s>0];c=(E[:,:3].min(0)+E[:,:3].max(0))/2;X=Q-c;rho=np.linalg.norm(X,axis=2);r=np.linalg.norm(E[:,:3]-c,axis=1).min();I,K=np.where(rho<r+J['lid_clear_over_m'])
        W=unit(X[I,K]);D=unit(E[:,:3]-c);best=np.concatenate([(W[a:a+4096]@D.T).argmax(1) for a in range(0,len(W),4096)]);ahead=(W*D[best]).sum(1)>np.cos(np.radians(3));o=slit(*((E[best,6:8]-.5)*2*J['cap_deg']).T,J)
        over=ahead&(o<J['margin_deg'])&(K>0);np.minimum.at(keep,I[over],np.maximum(K[over]-1,.3)/(k-1))
    print('LID coat cut before the opening, strands',int((keep<1).sum()),'shortest share',round(keep.min(),2))
    def cut(q):
        h=np.where(keep<1)[0];q=q.copy();at=np.arange(k)[None]*keep[h][:,None];i=np.minimum(at.astype(int),k-2);t=(at-i)[...,None];w=q[h];n=np.arange(len(h))[:,None];q[h]=w[n,i]*(1-t)+w[n,i+1]*t;return q
    Q=cut(Q)
    rg=np.random.default_rng(423);newQ,newC=[],[];lo,hi=J['lid_hair_beside_m']
    for s in(1,-1):
        t=T[V[T[:,0],0]*s>0];c=V[t[:,0]][:,:3];q=V[V[:,0]*s>0][:,:3];c=(q.min(0)+q.max(0))/2
        X=S[:,:3];m=np.linalg.norm(X[st].mean(1)-c,axis=1);near=st[m<hi*2];w=m[m<hi*2];ar=np.linalg.norm(np.cross(X[near[:,1]]-X[near[:,0]],X[near[:,2]]-X[near[:,0]]),axis=1)/2
        rr=np.linalg.norm(Q[:,0]-c,axis=1);don=np.where((rr>lo)&(rr<hi))[0];dens=len(don)/ar[(w>lo)&(w<hi)].sum();ids,inv=np.unique(near,return_inverse=True);tree=BVHTree.FromPolygons(X[ids].tolist(),inv.reshape(-1,3).tolist())
        ang=lambda uv:slit(*((uv-.5)*2*J['cap_deg']).T,J);A=V[t];area=np.linalg.norm(np.cross(A[:,1,:3]-A[:,0,:3],A[:,2,:3]-A[:,0,:3]),axis=1)/2;o=ang(A[:,:,6:8].mean(1));area=np.where(o>J['lid_hair_from_deg'],area,0)
        want=int(round(area.sum()*dens*J['lid_hair_dense']));e=rg.choice(len(t),want,p=area/area.sum());h=np.sort(rg.random((want,2)),1);h=np.stack([h[:,0],h[:,1]-h[:,0],1-h[:,1]],1);R=(A[e]*h[:,:,None]).sum(1);kept=0
        gaze=unit(V[(V[:,0]*s>0)&(np.abs(V[:,6]-.5)+np.abs(V[:,7]-.5)<1e-6)][:,:3].mean(0)-c);lid=BVHTree.FromPolygons(V[:,:3].tolist(),t.tolist())
        for x in R:
            root,nn=x[:3],unit(x[3:6]);dr=unit(root-c)
            if tree.ray_cast((root+dr*1e-5).tolist(),dr.tolist(),J['lid_hair_beside_m'][0])[0] is not None:continue       # under the skin beside the eye
            by=don[np.argsort(np.linalg.norm(Q[don,0]-root,axis=1))[:J['lid_hair_neighbours']]];j=rg.choice(by)
            at=lambda q:(lambda f:(np.array(f[0]),float(ang(V[t[f[2]]][:,6:8].mean(0)[None])[0]),np.array(f[1])))(lid.find_nearest(q.tolist()))
            flat=lambda v,m:v-(v@m)*m;lay=unit(flat(unit(Q[by,-1]-Q[by,0]).mean(0),nn))
            u=unit(flat(np.array([1.,.3,.2]),nn));w_=np.cross(nn,u);h=J['lid_hair_probe_m'];out=(at(root+u*h)[1]-at(root-u*h)[1])*u+(at(root+w_*h)[1]-at(root-w_*h)[1])*w_;out=unit(out) if out@out>0 else 0*nn  # away from the opening
            oo=float(ang(x[None,6:8])[0]);near_=1-float(ss((oo-J['lid_hair_from_deg'])/J['lid_hair_grow_deg']));lay=unit(lay-min(0,lay@out)*near_*out+J['lid_hair_away']*near_*out)
            g=J['lid_hair_short']+(1-J['lid_hair_short'])*(1-near_);L=min(np.linalg.norm(np.diff(Q[j],axis=0),axis=1).sum(),J['lid_hair_max_m'])*g*rg.uniform(1-J['lid_hair_uneven'],1);ok=False
            lay=unit(lay+J['lid_hair_uneven']*rg.uniform(-1,1)*np.cross(nn,lay))
            for g in(1,.7,.5):
                y=np.zeros((k,3));y[0]=root;p,v=root,lay
                for a in range(1,k):  # step along the lid (and past its rim on the straight), a little higher with every step
                    q=p+v*L*g/(k-1);loc,deg,m_=at(q);m_=m_*np.sign(m_@(loc-c));p=loc if np.linalg.norm(q-loc)<L*g/(k-1) else q;v=unit(flat(v,m_));h=tree.ray_cast(p.tolist(),m_.tolist(),J['lid_hair_over_m'])[0]  # where the skin lies over the lid, on the skin (farther out it is the foreleg)
                    y[a]=(p if h is None else np.array(h))+m_*J['lid_hair_rise']*L*g*a/(k-1)
                ok=deg>J['margin_deg']
                if ok:break
            assert np.linalg.norm(np.diff(y,axis=0),axis=1).sum()<2*J['lid_hair_max_m'],'lid hair stretched'
            if ok:newQ.append(y);newC.append(C[j]);kept+=1
        print('LID hair','left' if s>0 else 'right','per mm2',round(dens*1e-6,2),'lid mm2',round(area.sum()*1e6),'strands',kept,'of',want)
    eye=(V[:,:3].min(0)+V[:,:3].max(0))/2;newQ=np.array(newQ,'<f4');by=np.linalg.norm(S[:,:3]*[0,1,1]-eye*[0,1,1],axis=1)<J['lid_hair_beside_m'][1]
    for p in POSES:
        W,_=rd(os.path.join(d,p+'skin.bytes'));sh=np.median((W-S)[by][:,:3],0);q,c,r=load(os.path.join(d,p+'fibres.bytes'));q,c=q[:len(q)-old],c[:len(c)-old];assert len(q)==len(Q),'poses differ in strands';q=cut(q);q=np.concatenate([q,newQ+sh]);c=np.concatenate([c,np.array(newC,'<f4')])
        save(os.path.join(d,p+'fibres.bytes'),q,c,r);print('LID hair',p or 'tied','head moved mm',(sh*1000).round(2),'strands in all',len(q))
if __name__!='__main__':pass  # its readers are used by other tools
elif '--' in sys.argv and sys.argv[sys.argv.index('--')+1]=='hair':hair(*sys.argv[sys.argv.index('--')+2:])
elif '--' in sys.argv and sys.argv[sys.argv.index('--')+1]=='picture':  # only the two pictures: lids, hair and skin stay
    d,js,coat=sys.argv[sys.argv.index('--')+2:];J=json.load(open(js));picture(d,J,json.load(open(coat)),beside(d,J))
elif '--' in sys.argv:main(*sys.argv[sys.argv.index('--')+1:])
