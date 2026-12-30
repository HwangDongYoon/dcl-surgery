"""Carry a posed Pharaoh skin export onto the tied export's vertex layout (issue #214, ultrasound guide poses).
real.py EXPORT unwraps the posed mesh again (smart UV project), so a re-posed export splits its vertices at different UV seams and
cannot be swapped in for the tied mesh. Both exports triangulate the same subdivided mesh in the same order, so each triangle corner
names the same source vertex in both: the posed position and normal of that corner are written onto the tied vertex, keeping the tied
UVs (and so the tied skin_albedo.png), vertex count and triangles. Every tied vertex must receive one position only (asserted).
Run with Blender's Python (numpy): blender -b --python remap_pose.py -- <tied skin.bytes> <posed skin.bytes> <out skin.bytes>"""
import sys,struct,numpy as np
tied,posed,out=sys.argv[sys.argv.index('--')+1:]
def rd(p):
    b=open(p,'rb').read();nv,ni=struct.unpack('<2i',b[:8])
    v=np.frombuffer(b,'<f4',nv*8,8).reshape(-1,8);t=np.frombuffer(b,'<i4',ni,8+nv*32).reshape(-1,3);return v,t
vt,tt=rd(tied);vp,tp=rd(posed)
assert tt.shape==tp.shape,(tt.shape,tp.shape)
a=tt.ravel();b=tp.ravel()
new=np.zeros_like(vt);new[:,6:8]=vt[:,6:8]
new[a,:6]=vp[b,:6]
# every corner that shares a tied vertex must come from the same posed position (same source vertex)
err=np.abs(new[a,:3]-vp[b,:3]).max()
print('REMAP corners',len(a),'max corner mismatch',err,'unset',len(vt)-len(np.unique(a)))
assert err<1e-6
with open(out,'wb') as f:
    f.write(struct.pack('<2i',len(new),tt.size));f.write(new.astype('<f4').tobytes());f.write(tt.astype('<i4').tobytes())
