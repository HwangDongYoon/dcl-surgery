# pitch_search.py <dump.bin>: offline search of CT pitch + pivot (x axis through (0,Py,Pz)) from the -surgeryPitchDump probe data.
# Bands: 8 along the cut within the retracted half-width; gap = skin - organ top. Ventral check: |x|<=0.05, 0.08 m beyond the cut ends.
import sys,struct,numpy as np
b=open(sys.argv[1],'rb').read();o=0
def rd(fmt):
    global o;v=struct.unpack_from(fmt,b,o);o+=struct.calcsize(fmt);return v
fz,hw,hl,x0,z0,cell=rd('<6f');nx,nz=rd('<2i');skin=np.frombuffer(b,'<f4',nx*nz,o).reshape(nz,nx);o+=4*nx*nz
(n,)=rd('<i');org=np.frombuffer(b,'<f4',3*n,o).reshape(n,3).astype(float);o+=12*n
(n,)=rd('<i');bone=np.frombuffer(b,'<f4',3*n,o).reshape(n,3).astype(float);o+=12*n
def envelope(p,c=0.003):
    # topmost vertex per 3 mm (x,z) cell: only these can be the shallowest after a pitch of a few tens of degrees about x
    key=np.rint(p[:,0]/c).astype(np.int64)*100000+np.rint(p[:,2]/c).astype(np.int64);order=np.lexsort((-p[:,1],key));k=key[order];first=np.r_[True,k[1:]!=k[:-1]];return p[order[first]]
org=envelope(org);bone=envelope(bone);print("envelope organ",len(org),"bone",len(bone))
def H(x,z):
    i=np.rint((x-x0)/cell).astype(int);k=np.rint((z-z0)/cell).astype(int);ok=(i>=0)&(k>=0)&(i<nx)&(k<nz);h=np.full(x.shape,np.nan);h[ok]=skin[k[ok],i[ok]];return h
cz=fz-hl
def turn(p,deg,py,pz):
    a=np.radians(deg);c,s=np.cos(a),np.sin(a);dy,dz=p[:,1]-py,p[:,2]-pz;return np.stack([p[:,0],py+dy*c+dz*s,pz-dy*s+dz*c],1)
def score(deg,py,pz):
    p=turn(org,deg,py,pz);h=H(p[:,0],p[:,2]);g=h-p[:,1];fin=np.isfinite(g)
    near=fin&(np.abs(p[:,2]-fz)<=hl+0.08);win=fin&(np.abs(p[:,0])<=hw)&(np.abs(p[:,2]-fz)<=hl)
    k=np.clip(((p[:,2]-cz)/(2*hl)*8).astype(int),0,7);bands=np.array([g[win&(k==j)].min() if (win&(k==j)).any() else np.inf for j in range(8)])
    q=turn(bone,deg,py,pz);hb=H(q[:,0],q[:,2]);gb=hb-q[:,1];nb=np.isfinite(gb)&(np.abs(q[:,2]-fz)<=hl+0.08)
    vo=g[near&~win].min() if (near&~win).any() else np.inf
    return bands,vo,gb[nb].min()
base=score(0,0,0);VO=float(sys.argv[2]) if len(sys.argv)>2 else min(base[1],0.010)-1e-4;BM=float(sys.argv[3]) if len(sys.argv)>3 else base[2]-1e-4;print("base bands",np.round(base[0]*1000,1),"ventralOrganMin(outside window) %.1f boneMin %.1f mm"%(base[1]*1000,base[2]*1000))
best=None
skin_mid=lambda z:H(np.array([0.0]),np.array([z]))[0]
for pz in np.arange(cz-0.10,cz+2*hl+0.001,0.02):
    for d in np.arange(0.0,0.08,0.004):
        py=skin_mid(pz)-d
        if not np.isfinite(py):continue
        for deg in np.arange(0,32,1.0):
            bands,vo,bm=score(deg,py,pz)
            if not np.isfinite(bands).all() or bands.min()<0.010 or vo<VO or bm<BM:continue
            key=bands.max()
            wz=org[(np.abs(org[:,0])<=hw)&(np.abs(org[:,2]-fz)<=hl)];shift=turn(wz,deg,py,pz)[:,2].mean()-wz[:,2].mean()
            if abs(shift)>0.02:continue
            if best is None or key<best[0]:best=(key,deg,py,pz,bands,vo,bm,shift)
key,deg,py,pz,bands,vo,bm,shift=best
print("best pitch %.1f deg pivot y %.4f z %.4f (cut caudal end z %.4f): bands"%(deg,py,pz,cz),np.round(bands*1000,1),"max %.1f mm; ventralOrganMin %.1f boneMin %.1f mm; window organ z shift %.1f mm"%(key*1000,vo*1000,bm*1000,shift*1000))
# refine around the coarse optimum
b2=None
for pz2 in np.arange(pz-0.02,pz+0.0201,0.004):
    for d in np.arange(-0.012,0.0121,0.002):
        py2=py+d
        for deg2 in np.arange(deg-2,deg+2.01,0.25):
            bands,vo,bm=score(deg2,py2,pz2)
            if not np.isfinite(bands).all() or bands.min()<0.010 or vo<VO or bm<BM:continue
            wz=org[(np.abs(org[:,0])<=hw)&(np.abs(org[:,2]-fz)<=hl)];shift=turn(wz,deg2,py2,pz2)[:,2].mean()-wz[:,2].mean()
            if abs(shift)>0.02:continue
            if b2 is None or bands.max()<b2[0]:b2=(bands.max(),deg2,py2,pz2,bands,vo,bm,shift)
key,deg,py,pz,bands,vo,bm,shift=b2
print("refined pitch %.2f deg pivot y %.4f z %.4f: bands"%(deg,py,pz),np.round(bands*1000,1),"max %.1f; ventralOrganMin %.1f boneMin %.1f mm; z shift %.1f mm"%(key*1000,vo*1000,bm*1000,shift*1000))
p=turn(org,deg,py,pz);g=H(p[:,0],p[:,2])-p[:,1];near=np.isfinite(g)&(np.abs(p[:,2]-fz)<=hl+0.08)&~((np.abs(p[:,0])<=hw)&(np.abs(p[:,2]-fz)<=hl));i=np.where(near)[0][np.argmin(g[near])];print("ventral organ min at x %.3f z %.3f (cut %.3f..%.3f)"%(p[i,0],p[i,2],cz,cz+2*hl))
q=turn(bone,deg,py,pz);gb=H(q[:,0],q[:,2])-q[:,1];nb=np.isfinite(gb)&(np.abs(q[:,2]-fz)<=hl+0.08);j=np.where(nb)[0][np.argmin(gb[nb])];print("bone min at x %.3f z %.3f"%(q[j,0],q[j,2]))
p0=org;g0=H(p0[:,0],p0[:,2])-p0[:,1];n0=np.isfinite(g0)&(np.abs(p0[:,2]-fz)<=hl+0.08)&~((np.abs(p0[:,0])<=hw)&(np.abs(p0[:,2]-fz)<=hl));i0=np.where(n0)[0][np.argmin(g0[n0])];print("base ventral organ min at x %.3f z %.3f"%(p0[i0,0],p0[i0,2]))
