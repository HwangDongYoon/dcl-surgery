"""Lossless signed-16-bit CT chunks for the in-app slice viewer (not a label-map replay)."""
import sys,json,hashlib,struct
from pathlib import Path
import numpy as np
ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/'work/abdomen/scripts'))
from common import read_nrrd
source=ROOT/'work/abdomen/source/abdomen_66053.nrrd'
volume,fields,spacing=read_nrrd(source)
labels,label_fields,_=read_nrrd(ROOT/'work/shared-layer-contract-20261002/merged/merged_labels.nrrd')
assert volume.shape==labels.shape
for field in ('space origin','space directions','sizes'):assert fields[field]==label_fields[field],field
out=ROOT/'Applications/CTSplenectomy/Assets/Resources/CTVolume';out.mkdir(parents=True,exist_ok=True)
chunk_depth=24;chunks=[]
for start in range(0,len(volume),chunk_depth):
 data=np.ascontiguousarray(volume[start:start+chunk_depth],dtype='<i2').tobytes();name='chunk_%03d'%(start//chunk_depth)
 (out/(name+'.bytes')).write_bytes(data);chunks.append(dict(file=name,path=name+'.bytes',bytes=len(data),start=start,count=min(chunk_depth,len(volume)-start),sha256=hashlib.sha256(data).hexdigest()))
manifest=dict(source=str(source.relative_to(ROOT)),source_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),width=volume.shape[2],height=volume.shape[1],depth=volume.shape[0],chunk_depth=chunk_depth,spacing_mm=spacing,origin=fields['space origin'],directions=fields['space directions'],encoding='signed 16-bit little-endian original intensity; no resampling',window_centre=40,window_width=400,window_source='Existing source helper soft-tissue display preset; visualization assumption, not diagnostic validation',playback_slices_per_second=6,chunks=chunks)
(out/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n');print('CT_VOLUME_EXPORT',volume.shape,len(chunks),'chunks; label geometry matches')
