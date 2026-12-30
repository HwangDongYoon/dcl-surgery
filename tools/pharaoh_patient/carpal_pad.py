"""Bare leather on the carpal pad. usage: blender -b --factory-startup -P carpal_pad.py -- <PatientVisuals folder> carpal_pad.json
The pad behind the wrist was a knob covered with coat, like a hairy bead beside the rope (N728). This paints it dark in skin_albedo.png, takes the hair off it and ends
the coat hair that would lie across it. No skin point moves; all three poses lose the same strands. It runs once (`carpal_pad` in export.json)."""
import sys,os,re,json,hashlib,numpy as np
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from skin_room import read,raster
from eye_lids import load,save,POSES
from nose_edge import cells,ss
def main(d,js):
    import bpy
    J=json.load(open(js));mp=os.path.join(d,'export.json');meta=open(mp,encoding='utf-8').read();assert '"carpal_pad"' not in meta,'already done'
    S,T=read(os.path.join(d,'skin.bytes'));X=S[:,:3].astype(float);ip=os.path.join(d,'skin_albedo.png');im=bpy.data.images.load(ip);W,H=im.size;A=np.empty(W*H*4,'f4');im.pixels.foreach_get(A);A=A.reshape(H,W,4)
    Q,C,rad=load(os.path.join(d,'fibres.bytes'));k=Q.shape[1];keep=np.ones(len(Q));gone=np.zeros(len(Q),bool);R=J['radius_m'];done=0
    for s in(-1,1):
        c=np.array(J['centre_m'])*[s,1,1];assert np.linalg.norm(X-c,axis=1).min()<.003,'the pad is not on the skin'
        F=T[(np.linalg.norm(X[T]-c,axis=2)<2*R).all(1)];who,wt=raster(S[:,6:8],F,W,H);y,x=np.where(who>=0);p=(X[F[who[y,x]]]*wt[y,x][...,None]).sum(1)
        wave=1+J['uneven']*np.sin(p@[900.,500,700])*np.cos(p@[-400.,800,600]);on=ss((R*wave-np.linalg.norm(p-c,axis=1))/J['edge_m']+.5)[:,None];tone=1+J['grain']*(2*ss(cells(p/J['grain_m'],J['seed'])/.5)-1)
        A[y,x,:3]=np.clip(A[y,x,:3]*(1-on)+on*np.array(J['pad_srgb'])/255*tone[:,None],0,1);done+=int((on>.5).sum())
        r=np.linalg.norm(Q-c,axis=2);bare=r[:,0]<R;gone|=bare;over=(r<R)&~bare[:,None];j=np.where(over.any(1))[0];keep[j]=np.maximum((over[j].argmax(1)-.5)/(k-1),J['least'])
    assert done>200 and gone.sum()>50,(done,int(gone.sum()))
    j=np.where((keep<1)&~gone)[0];at=np.arange(k)*keep[j][:,None];i=np.minimum(at.astype(int),k-2);w=(at-i)[:,:,None];row=np.arange(len(j))[:,None];got={'texels':done,'strands_out':int(gone.sum()),'strands_ended':len(j)};print('CARPAL PAD',got)
    for q in POSES:
        fp=os.path.join(d,q+'fibres.bytes');P,c_,r_=load(fp);P=P.copy();z=P[j];P[j]=(1-w)*z[row,i]+w*z[row,i+1];save(fp,P[~gone],c_[~gone],r_)
    im.pixels.foreach_set(A.ravel());im.filepath_raw=ip;im.file_format='PNG';im.save()
    for f in('skin_albedo.png','fibres.bytes'):meta,n=re.subn(r'("%s": ")\w+'%re.escape(f),lambda m:m[1]+hashlib.sha256(open(os.path.join(d,f),'rb').read()).hexdigest(),meta);assert n
    meta=re.sub(r'\s*\}\s*$',lambda m:',\n "carpal_pad": '+json.dumps({'_src':'carpal_pad.py '+os.path.basename(js)+': bare leather on the carpal pads',**got})+'\n}\n',meta);json.loads(meta);open(mp,'w',encoding='utf-8').write(meta)
if __name__=='__main__':main(*sys.argv[sys.argv.index('--')+1:])
