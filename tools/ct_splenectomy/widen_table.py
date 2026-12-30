"""Make the operating table 1.50 x 0.60 m (was 1.45 x 0.55 m). Run once after export_existing_scene.py: python3 widen_table.py
2026-12-23 user report "the patients are too big for the table". Both sizes are ordinary veterinary tables: product listings read that day gave
1.40 x 0.50, 1.40 x 0.51 and 1.50 x 0.60 m (outer size); the largest is used. Each vertex moves outward by half the growth, so the rounded
edges, rails and thickness keep their size. Refuses to run on meshes that are not the 1.45 x 0.55 m originals."""
import array,hashlib,json,struct
from pathlib import Path
SCENE=Path(__file__).resolve().parents[2]/'Applications/CTSplenectomy/Assets/Surgery/EnvironmentAssets/Resources/ExistingScene'
GROW=0.05  # m, added to width and length
CENTRE=(0.0,0.10737)  # tabletop centre x, z in the CT-centred frame (m)
PARTS={'Own neutral working tabletop270','Own OR328 table side rail -1','Own OR328 table side rail 1','Own OR328 table under housing'}
def extent(v):return [max(v[k::3])-min(v[k::3]) for k in range(3)]
manifest=SCENE/'manifest.json';text=manifest.read_text(encoding='utf-8');done=0
for r in json.loads(text)['records']:
    if r['name'] not in PARTS:continue
    p=SCENE/(r['file']+'.bytes');b=bytearray(p.read_bytes());old=hashlib.sha256(b).hexdigest();assert old==r['sha256'],p
    n=struct.unpack('<i',b[:4])[0];v=array.array('f',b[8:8+n*12]);before=extent(v)
    if 'tabletop' in r['name']:assert abs(before[0]-0.55)<1e-3 and abs(before[2]-1.45)<1e-3,('table already changed',before)
    for i in range(0,n*3,3):
        for k,c in((0,CENTRE[0]),(2,CENTRE[1])):v[i+k]+=GROW/2 if v[i+k]>c else -GROW/2
    after=extent(v);assert abs(after[2]-before[2]-GROW)<1e-5 and abs(after[1]-before[1])<1e-9
    b[8:8+n*12]=v.tobytes();p.write_bytes(b);text=text.replace(old,hashlib.sha256(b).hexdigest());done+=1;print(r['name'],[round(x,4) for x in before],[round(x,4) for x in after])
assert done==len(PARTS);manifest.write_bytes(text.encode('utf-8'))
