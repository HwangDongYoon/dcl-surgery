"""Leather grain on the pads of the soles. usage: blender -b --factory-startup -P pad_grain.py -- <PatientVisuals folder> <golden|pharaoh> pad_grain.json
The painted pads were stretched into smeared stripes on their steep sides and had no grain (N753). The grain is laid by place on the skin, not by place in the picture, so nothing
stretches. Only skin_albedo.png changes. It runs once (`pad_grain` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,raster
from nose_edge import cells,ss
def main(d,who,js):
    import bpy
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"pad_grain"' not in meta,'already done'
    soles=json.load(open(os.path.join(os.path.dirname(os.path.abspath(js)),'paw_form.json')))['soles'][who];S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4);got={}
    for n,f in soles.items():
        c=np.array(f['mid']);F=T[(np.linalg.norm(X[T]-c,axis=2)<J['near_m']).all(1)];wh,wt=raster(S[:,6:8],F,W,H);y,x=np.where(wh>=0);p=(X[F[wh[y,x]]]*wt[y,x][...,None]).sum(1);a=A[y,x,:3]
        on=1-ss((a.mean(1)-J['dark'][0])/(J['dark'][1]-J['dark'][0]));tone=1+J['grain']*(2*ss(cells(p/J['cone_m'],J['seed'])/.55)-1)+J['broad']*(2*ss(cells(p/J['broad_m'],J['seed']+1))-1);k=(on*J['even'])[:,None]
        A[y,x,:3]=np.clip((a*(1-k)+np.array(J['pad_srgb'])/255*k)*(1+on*(tone-1))[:,None],0,1);got[n]=int((on>.5).sum());assert got[n]>500,got
    print('PAD GRAIN',got);im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
    meta,n=re.subn(r'("skin_albedo.png": ")\w+',lambda m:m[1]+hashlib.sha256(open(ip,'rb').read()).hexdigest(),meta);assert n
    meta=re.sub(r'\s*\}\s*$',lambda m:',\n "pad_grain": '+json.dumps({'_src':'pad_grain.py '+os.path.basename(js)+': leather grain on the pads of the soles','texels':got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
