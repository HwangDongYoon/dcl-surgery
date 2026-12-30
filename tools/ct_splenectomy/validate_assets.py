"""Check exported geometry integrity and immutable source identity; not clinical validation."""
import hashlib,json,struct,sys,math
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
CT=ROOT/'Applications/CTSplenectomy/Assets/Resources/CT'
SCENE=ROOT/'Applications/CTSplenectomy/Assets/Surgery/EnvironmentAssets/Resources/ExistingScene'
ct=json.loads((CT/'manifest.json').read_text(encoding='utf-8'));scene=json.loads((SCENE/'manifest.json').read_text(encoding='utf-8'))
assert hashlib.sha256((ROOT/ct['source']).read_bytes()).hexdigest()==ct['source_sha256'],'CT source changed'
checked=[]
for folder,records,stride in [(CT,ct['outputs'],3),(SCENE,scene['records'],6)]:
 for r in records:
  file=r.get('file',r['name']);data=(folder/(file+'.bytes')).read_bytes()
  assert hashlib.sha256(data).hexdigest()==r['sha256'],file+' hash'
  nv,ni=struct.unpack_from('<ii',data);assert nv>0 and ni>0 and ni%3==0
  assert len(data)==8+nv*stride*4+ni*4
  values=struct.unpack_from('<'+'f'*(nv*stride),data,8);assert all(math.isfinite(x) for x in values)
  indices=struct.unpack_from('<'+'i'*ni,data,8+nv*stride*4);assert min(indices)>=0 and max(indices)<nv
  assert len(data)<50*1024*1024,'Use approved large-data storage'
  checked.append(dict(file=file,vertices=nv,triangles=ni//3,sha256=r['sha256']))
assert scene['cloth_only_translation_m']==[0,0,0],'Do not break source cloth-body registration'
assert ct['candidate50_status'].startswith('REVIEW/UNCERTAIN')
vfolder=ROOT/'Applications/CTSplenectomy/Assets/Resources/CTVolume'
volume=json.loads((vfolder/'manifest.json').read_text(encoding='utf-8'))
assert hashlib.sha256((ROOT/volume['source']).read_bytes()).hexdigest()==volume['source_sha256']
assert sum(c['count'] for c in volume['chunks'])==volume['depth']
for c in volume['chunks']:
 raw=(vfolder/(c['file']+'.bytes')).read_bytes()
 assert len(raw)==volume['width']*volume['height']*c['count']*2
 assert hashlib.sha256(raw).hexdigest()==c['sha256']
print('CT_VOLUME PASS original source hash and all slice chunks')
print('ASSET_INTEGRITY PASS' ,len(checked),'meshes; hashes, finite coordinates, index bounds, payload sizes, original CT and cloth placement')
if '--report' in sys.argv:
 p=ROOT/'QA/CTSplenectomy/asset-validation.json';p.parent.mkdir(parents=True,exist_ok=True)
 p.write_text(json.dumps(dict(result='PASS',clinical_validation=False,checked=checked),indent=2)+'\n')
# Display-only bowel loops (tools/ct_splenectomy/bowel_loops.py): the receipt must match the current CT bowel and the shipped loop mesh.
loops_receipt=json.loads((ROOT/'docs/ct-splenectomy/BOWEL_LOOPS_RECEIPT.json').read_text(encoding='utf-8'))
loops=(ROOT/'Applications/CTSplenectomy/Assets/Resources/DerivedDisplay/bowel_loops.bytes').read_bytes()
assert loops_receipt['sourceSha256']==hashlib.sha256((CT/'bowel.bytes').read_bytes()).hexdigest(),'Bowel loops built from another CT bowel'
assert loops_receipt['outputSha256']==hashlib.sha256(loops).hexdigest(),'Bowel loop mesh changed without its receipt'
lnv,lni=struct.unpack_from('<ii',loops);assert lnv>0 and lni>0 and lni%3==0 and len(loops)==8+lnv*12+lni*4
assert all(math.isfinite(x) for x in struct.unpack_from('<'+'f'*(lnv*3),loops,8))
lidx=struct.unpack_from('<'+'i'*lni,loops,8+lnv*12);assert min(lidx)>=0 and max(lidx)<lnv
print('Bowel loops OK',lnv,'vertices',lni//3,'triangles')
