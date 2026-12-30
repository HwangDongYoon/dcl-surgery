"""Generate review meshes from preserved CT labels. Never edits source labels.

Numpy-only marching tetrahedra; topology/isovalue interpolation are mathematical
constants. Display sampling and smoothing are recorded in the output manifest.
"""
import hashlib
import json
import struct
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'work/abdomen/scripts'))
from common import read_nrrd

SOURCE = ROOT / 'work/shared-layer-contract-20261002/merged/merged_labels.nrrd'
OUT = ROOT / 'Applications/CTSplenectomy/Assets/Resources/CT'
# bowel_field_sigma_mm / bowel_field_isovalue (stage 11e, 2026-11-19, educational approximation): the bowel label of all loops on coarse voxels
# showed as stacked flat slabs with steep steps in the wound (HILUM-CAPTURE-64). A 1.5 mm Gaussian occupancy blur cuts the crease share after the
# display finish from 3.1 % to 0.7 %; at isovalue 0.45 the thin bridges between lobes stay as in the label (at 0.5 a see-through gap grew,
# HILUM-CAPTURE-69), and the volume is 4.4 % above the label boundary. 2.0 mm opened a new hole. Display mesh only; labels unchanged.
# liver_field_sigma_mm (stage 11f, 2026-11-19, educational approximation): the liver's ventral top was a 1 mm in-plane voxel staircase, three flat
# +y planes over 3.6 % of its surface seen as an angular dark-red plate in the wound (HILUM-CAPTURE-73 survey); a 1.5 mm occupancy blur at the
# body's isovalue 0.5 leaves about 1.2 % (the true flat top). Display mesh only; labels unchanged.
# liver_field_pin_labels / _cells / _ramp_cells (stage 11f): the blurred liver alone moved the boundary it shares with the stomach (no stomach
# sample on the liver surface, three inside it; TissueMotionChecks, HILUM-CAPTURE-82). Within 5 strided cells of the stomach label the field
# stays the unblurred 0/1 label, ramping to the blur over 2 more cells, so the shared boundary comes out exactly as at sigma 0 (all
# 2337 stomach vertices on the liver kept bitwise) while the free ventral top is smoothed (+y flat share 4.4 % -> 1.2 %, volume -0.5 %). Only the stomach is
# pinned: pinning to the 11e bowel (re-extracted 4.4 % larger) too left it in front of the liver, and the free-organ fixture found no
# liver to grab (OrganContactPrecisionProbe, HILUM-CAPTURE-83).
# joint_organs / joint_k_upsample / joint_sdf_sigma_mm / joint_crop_margin_cells (stage 11g, 2026-12-04, engineering assumption, educational
# approximation; operator ct-joint-k-interp option A): liver, stomach and kidneys were extracted one by one from 2 mm thick axial slices, so their
# fronts showed flat 2 mm slice terraces (normal within 5 deg of +-z: liver 14.5 %, stomach 20.8 % of the area; the liver's stomach-facing side,
# kept unblurred by the 11f pin, 38 %; ct-liver-column-clip-1, SCREEN-CHECK-283). Now each of the three gets, per axial slice, an in-plane signed
# distance (exact Euclidean, mm, voxel centres; a slice without the organ is +1 slice spacing, so ends close as a dome within one slice) on the
# strided grid, linearly interpolated along k by joint_k_upsample (shape-based interpolation; a 3D distance kept the terraces), optionally
# Gaussian-blurred by joint_sdf_sigma_mm (0 = off), and every fine voxel goes to the label with the smallest distance; the background (every
# other voxel) has its own signed distance, held at no less than -1 slice spacing so ends still close within one slice; a constant background
# level opened slivers between touching organs. Each organ is extracted at the zero of the smallest other distance minus its own, so neighbours share one
# boundary and the 11f liver blur and pin are no longer used for the liver. The other organs keep the unchanged surface() path.
# joint_crop_margin_cells only bounds the work grid around the three labels; it changes no vertex. joint_tie_offset_mm (numerical tie-break,
# not a tissue value): grid nodes equidistant from two organs sit exactly on the iso level and collapse into coincident vertices (8 non-manifold
# liver edges at 4x); every joint field is lowered by 0.001 mm, which leaves such nodes outside both organs (about 1 um, far below the 0.36 mm
# voxel) and no node exactly on the level (asserted). joint_limit_labels: labels that take part in the partition as neighbours but are not
# extracted here (the bowel keeps its own 11e mesh), so the interpolated liver/stomach/kidneys stop at their boundary instead of growing into
# them between slices. joint_smoothing_iterations: Laplacian passes for the joint organs (fraction smoothing_fraction); each organ is smoothed
# on its own, which pulls shared boundaries apart. Display mesh only; labels unchanged.
# Chosen (operator pick 2026-12-04, provisional until renders): joint_k_upsample 4, joint_sdf_sigma_mm 1.0, the only tried setting (2x/4x, blur
# 0/0.5/1.0 mm) near 3 % of the area within 5 deg of +-z for all three organs. joint_union_pairs liver+stomach (user decision 2026-12-04 "B: 틈
# 없음"): without it their interface, which runs between slices, opened gaps up to 1.8 mm where an organ absent from both slices (+1 slice
# end-cap value) won halfway; with it the contact is closed (max 0.11 mm) and liver axial is 3.0 % (accepted). joint_min_component_fraction 0.1
# (engineering assumption; numerical clean-up, not anatomy) removes the one stray piece the union split leaves.
# liver_caudal_contours (2026-12-25, engineering choice for display; the user saw the liver end "as if cut"): label 20 was contoured in two rounds and
# loses 13.8 cm2 between slices k 144 and 143, while the CT shows the liver tapering over the spleen for up to 9 slices more. The file holds the
# outline of that wedge, slice by slice, and of the ventral surface on k 144 to 152, where the label lies up to 4.4 mm below the CT surface.
# Its ventral border stays under the abdominal wall that the program draws, which is thicker than the wall in this CT (method in the file).
# It joins the liver in the joint partition only: the labels on disk, and the meshes of the spleen
# candidate, body and bowel, stay as they are.
PARAMS = dict(liver_caudal_contours='tools/ct_splenectomy/liver_caudal_contours.json', inplane_stride=3, smoothing_iterations=6, smoothing_fraction=0.18, body_field_sigma_mm=2.0, body_field_isovalue=0.5, bowel_field_sigma_mm=1.5, bowel_field_isovalue=0.45, liver_field_sigma_mm=1.5, liver_field_pin_labels=[23], liver_field_pin_cells=5, liver_field_pin_ramp_cells=2, weld_precision_voxel_decimals=4,
              joint_organs={'liver': [20], 'stomach': [23], 'kidneys': [26, 27]}, joint_k_upsample=4, joint_sdf_sigma_mm=1.0, joint_crop_margin_cells=4, joint_tie_offset_mm=0.001,
              joint_limit_labels={'bowel': [24, 25]}, joint_smoothing_iterations=6,
              joint_union_pairs=[['liver', 'stomach']], joint_min_component_fraction=0.1)
labels, fields, spacing = read_nrrd(SOURCE)
def with_caudal_liver():
    out=labels.copy()
    for k,runs in json.loads((ROOT/PARAMS['liver_caudal_contours']).read_text(encoding='utf-8'))['slices'].items():
        for run in runs:
            columns=np.arange(run['i'][0],run['i'][-1]+1);top=np.rint(np.interp(columns,run['i'],run['top'])).astype(int);bottom=np.rint(np.interp(columns,run['i'],run['bottom'])).astype(int)
            for i,a,b in zip(columns,bottom,top):out[int(k),a:b+1,i]=PARAMS['joint_organs']['liver'][0]
    return out
where = np.argwhere(labels > 0)
centre = (where.min(axis=0) + where.max(axis=0)) / 2
corners = np.array([[0,0,0],[0,0,1],[0,1,1],[0,1,0],[1,0,0],[1,0,1],[1,1,1],[1,1,0]])
tetrahedra = [[0,5,1,6],[0,1,2,6],[0,2,3,6],[0,3,7,6],[0,7,4,6],[0,4,5,6]]
edges = [(0,1),(1,2),(2,0),(0,3),(1,3),(2,3)]
cases = {1:[0,3,2],2:[0,1,4],3:[1,4,2,2,4,3],4:[1,2,5],5:[0,3,5,0,5,1],6:[0,2,5,0,5,4],7:[5,4,3]}
cases.update({15-k:[v[i+j] for i in range(0,len(v),3) for j in [0,2,1]] for k,v in list(cases.items())})

def blur_field(field, sigma_mm, voxel_mm):
    # Physical-space Gaussian occupancy smoothing of display skin only.
    for axis, spacing_mm in enumerate(voxel_mm):
        sigma=sigma_mm/spacing_mm
        radius=int(np.ceil(3*sigma))
        x=np.arange(-radius,radius+1)
        kernel=np.exp(-0.5*(x/sigma)**2);kernel/=kernel.sum()
        pads=[(0,0)]*3;pads[axis]=(radius,radius)
        padded=np.pad(field,pads,mode='edge')
        output=np.zeros_like(field)
        for index,weight in enumerate(kernel):
            region=[slice(None)]*3;region[axis]=slice(index,index+field.shape[axis])
            output+=padded[tuple(region)]*weight
        field=output
    return field

def pin_weight(pin, pin_cells, ramp_cells):
    # 0 within pin_cells (26-neighbour Chebyshev distance on the strided grid) of the pinned labels, rising linearly to 1 over ramp_cells.
    limit=pin_cells+ramp_cells;dist=np.full(pin.shape,limit,dtype=np.int32);reached=pin.copy();dist[reached]=0
    for d in range(1,limit):
        padded=np.pad(reached,1);grown=reached.copy()
        for a in range(3):
            for b in range(3):
                for c in range(3):grown|=padded[a:a+pin.shape[0],b:b+pin.shape[1],c:c+pin.shape[2]]
        dist[grown&~reached]=d;reached=grown
    return np.clip((dist-pin_cells)/max(ramp_cells,1),0,1)

def surface(mask, field_sigma_mm=None, isovalue=None, pin=None):
    step=PARAMS['inplane_stride']
    m=mask[:,::step,::step].astype(np.float32)
    if field_sigma_mm:
        binary=m.astype(np.float64)
        # Pinned organs stay in float64 through blur and blend: float32 here opens 24 edges in the liver (Windows C# port accumulates in double).
        m=blur_field(binary if pin is not None else m,field_sigma_mm,[spacing[2],spacing[1]*step,spacing[0]*step])
        if pin is not None:
            w=pin_weight(pin[0][:,::step,::step],pin[1],pin[2]);m=binary*(1-w)+m.astype(np.float64)*w
    return extract(np.pad(m,1),isovalue if isovalue is not None else PARAMS['body_field_isovalue'])

def extract(m, iso, k_upsample=1, origin=None, smoothing_iterations=None):
    # Marching tetrahedra on the padded field m (inside: m >= iso), weld, metres, winding, Laplacian smoothing. origin (fine k, strided j, i of
    # the unpadded field's first sample) and k_upsample place a cropped / k-refined joint field; the default keeps the original arithmetic.
    step=PARAMS['inplane_stride']
    shape=np.array(m.shape)-1
    values=np.stack([m[c[0]:c[0]+shape[0],c[1]:c[1]+shape[1],c[2]:c[2]+shape[2]] for c in corners],axis=-1)
    inside=values>=iso
    cell=np.argwhere(inside.any(axis=-1)&~inside.all(axis=-1))
    v=values[tuple(cell.T)]
    pieces=[]
    for tet in tetrahedra:
        case=((v[:,tet]>=iso)*(1 << np.arange(4))).sum(axis=1)
        for index,edgeids in cases.items():
            origins=cell[case==index]
            if not len(origins): continue
            for e in edgeids:
                a,b=edges[e]
                va=v[case==index,tet[a]];vb=v[case==index,tet[b]]
                t=(iso-va)/(vb-va)
                pieces.append(origins+corners[tet[a]]+t[:,None]*(corners[tet[b]]-corners[tet[a]]))
            # Keep each polygon's vertices contiguous, rather than each edge batch.
            n=len(edgeids)
            grouped=np.stack(pieces[-n:],axis=1).reshape(-1,3,3)
            bits=np.array([bool(index & (1 << bit)) for bit in range(4)])
            outward=corners[tet][~bits].mean(axis=0)-corners[tet][bits].mean(axis=0)
            normals=np.cross(grouped[:,1]-grouped[:,0],grouped[:,2]-grouped[:,0])
            reverse=np.einsum('ij,j->i',normals,outward)<0
            grouped[reverse]=grouped[reverse][:,[0,2,1]]
            grouped=grouped.reshape(-1,3)
            del pieces[-n:]
            pieces.append(grouped)
    allv=np.round(np.concatenate(pieces),PARAMS['weld_precision_voxel_decimals'])
    verts,inv=np.unique(allv,axis=0,return_inverse=True)
    faces=inv.reshape(-1,3)
    faces=faces[(faces[:,0]!=faces[:,1])&(faces[:,1]!=faces[:,2])&(faces[:,0]!=faces[:,2])]
    if origin is None: verts=(verts-1)*np.array([1,step,step])-centre
    else: verts=(verts-1+np.array(origin))*np.array([1/k_upsample,step,step])-centre
    verts=verts[:,[2,1,0]]*np.array(spacing)/1000
    # Recompute winding from signed volume. Cross-product normals point outward when volume is positive.
    volume=np.einsum('ij,ij->i',verts[faces[:,0]],np.cross(verts[faces[:,1]],verts[faces[:,2]])).sum()
    if volume<0: faces=faces[:,[0,2,1]]
    original=verts.copy()
    a=np.concatenate([faces[:,0],faces[:,1],faces[:,2],faces[:,1],faces[:,2],faces[:,0]])
    b=np.concatenate([faces[:,1],faces[:,2],faces[:,0],faces[:,0],faces[:,1],faces[:,2]])
    count=np.bincount(a,minlength=len(verts))[:,None]
    for _ in range(PARAMS['smoothing_iterations'] if smoothing_iterations is None else smoothing_iterations):
        acc=np.zeros_like(verts);np.add.at(acc,a,verts[b]);verts+=(acc/np.maximum(count,1)-verts)*PARAMS['smoothing_fraction']
    return verts,faces,float(np.linalg.norm(verts-original,axis=1).max()*1000)

def squared_distance(feature, voxel_mm, axes):
    # Exact squared Euclidean distance (mm^2) from every voxel centre to the nearest True voxel centre within the given axes (axes (1, 2): per
    # axial slice), separable lower envelope done as a chunked brute-force min-plus per axis (numpy only; the work grid is small).
    d=np.where(feature,0.0,1e12)
    for axis in axes:
        spacing_mm=voxel_mm[axis]
        d=np.moveaxis(d,axis,-1);n=d.shape[-1];flat=d.reshape(-1,n);x=np.arange(n)
        w=((x[:,None]-x[None,:])*spacing_mm)**2;out=np.empty_like(flat);chunk=max(1,4000000//(n*n))
        for c in range(0,len(flat),chunk):out[c:c+chunk]=(flat[c:c+chunk,:,None]+w[None]).min(axis=1)
        d=np.moveaxis(out.reshape(d.shape),-1,axis)
    return d

def joint_fields():
    # Stage 11g: per-organ in-slice signed distance (mm, negative inside) on the strided grid cropped around the joint organs, linearly interpolated
    # along k, optional blur, then each organ's field = smallest other distance (background included) minus its own: >= 0 in its partition cell.
    step=PARAMS['inplane_stride'];f=PARAMS['joint_k_upsample'];margin=PARAMS['joint_crop_margin_cells'];organs=PARAMS['joint_organs']
    s=with_caudal_liver()[:,::step,::step];occupied=np.argwhere(np.isin(s,sum(organs.values(),[])))
    lo=np.maximum(occupied.min(axis=0)-margin,0);hi=np.minimum(occupied.max(axis=0)+margin+1,s.shape)
    s=s[lo[0]:hi[0],lo[1]:hi[1],lo[2]:hi[2]];voxel=[spacing[2],spacing[1]*step,spacing[0]*step]
    k=np.arange((s.shape[0]-1)*f+1)/f;k0=np.minimum(k.astype(int),s.shape[0]-2);t=(k-k0)[:,None,None]
    sdf={};named=list(organs.items())+list(PARAMS['joint_limit_labels'].items())
    unions=[('+'.join(p),organs[p[0]]+organs[p[1]]) for p in PARAMS['joint_union_pairs']]
    for name,ids in named+unions+[('background',None)]:
        mask=~np.isin(s,sum([i for _,i in named],[])) if ids is None else np.isin(s,ids)
        phi=np.sqrt(squared_distance(mask,voxel,(1,2)))-np.sqrt(squared_distance(~mask,voxel,(1,2)))
        if ids is None:phi=np.maximum(phi,-voxel[0])
        else:phi[~mask.any(axis=(1,2))]=voxel[0]
        phi=phi[k0]*(1-t)+phi[k0+1]*t
        if PARAMS['joint_sdf_sigma_mm']>0:phi=blur_field(phi,PARAMS['joint_sdf_sigma_mm'],[voxel[0]/f,voxel[1],voxel[2]])
        sdf[name]=phi
    # Union pairs (stage 11g revision, operator option a): two organs whose interface runs between slices (liver over stomach) compete with the
    # rest as one union (its own per-slice distance, so no gap opens between their slices) and split inside it where their own distances are
    # equal: one shared interface, contact exact up to the tie offset. Organs outside the pair see the union instead of its members.
    member={o:u for u,_ in unions for o in u.split('+')}
    fields={}
    for name in organs:
        if name in member:
            u=member[name];partner=[o for o in u.split('+') if o!=name][0]
            rest=np.min([sdf[o] for o in sdf if o not in (u,)+tuple(u.split('+'))],axis=0)
            fields[name]=np.minimum(rest-sdf[u],sdf[partner]-sdf[name])-PARAMS['joint_tie_offset_mm']
        else:
            others=np.min([sdf[o] for o in sdf if o!=name and o not in member],axis=0)
            fields[name]=others-sdf[name]-PARAMS['joint_tie_offset_mm']
        if (fields[name]==0).any():raise ValueError('joint field node exactly on the iso level: '+name)
    return fields,[lo[0]*f,lo[1],lo[2]]

FIELD_SIGMA={'body':PARAMS['body_field_sigma_mm'],'bowel':PARAMS['bowel_field_sigma_mm']}
FIELD_ISO={'bowel':PARAMS['bowel_field_isovalue']}
# Optional argument: comma-separated organ names to write (others are left as they are on disk and keep their manifest entries); default all.
ONLY=set(sys.argv[1].split(',')) if len(sys.argv)>1 else None
OUT.mkdir(parents=True,exist_ok=True)
outputs=[]
def keep_components(verts,faces,fraction):
    # Stage 11g: drop connected pieces with fewer than `fraction` of the organ's vertices (the union split left a 1560-vertex, 0.065 cm3 stomach
    # sliver at the liver's caudal edge where both organs are far; the two kidneys are about half each and stay). Vertex order is kept.
    parent=np.arange(len(verts))
    def find(x):
        r=x
        while parent[r]!=r:r=parent[r]
        while parent[x]!=r:parent[x],x=r,parent[x]
        return r
    for a,b in np.concatenate([faces[:,[0,1]],faces[:,[1,2]]]):
        ra,rb=find(a),find(b)
        if ra!=rb:parent[ra]=rb
    root=np.array([find(i) for i in range(len(verts))]);ids,count=np.unique(root,return_counts=True);keep=ids[count>=fraction*len(verts)]
    faces=faces[np.isin(root[faces[:,0]],keep)];used=np.unique(faces);index=-np.ones(len(verts),int);index[used]=np.arange(len(used))
    return verts[used],index[faces]
JOINT,JOINT_ORIGIN=joint_fields()
for name,ids in [('body',None),('liver',[20]),('stomach',[23]),('bowel',[24,25]),('kidneys',[26,27]),('candidate50',[50]),('bone',[12]),('artery',[28]),('vein',[29])]:
    if ONLY is not None and name not in ONLY: continue
    if name in JOINT:
        verts,faces,displacement=extract(np.pad(JOINT[name],1,constant_values=-1e3),0.0,PARAMS['joint_k_upsample'],JOINT_ORIGIN,PARAMS['joint_smoothing_iterations'])
        verts,faces=keep_components(verts,faces,PARAMS['joint_min_component_fraction'])
    else: verts,faces,displacement=surface(labels>0 if ids is None else np.isin(labels,ids), field_sigma_mm=FIELD_SIGMA.get(name), isovalue=FIELD_ISO.get(name))
    p=OUT/(name+'.bytes')
    p.write_bytes(struct.pack('<ii',len(verts),faces.size)+verts.astype('<f4').tobytes()+faces.astype('<i4').tobytes())
    entry=dict(name=name,label_ids=ids,vertices=len(verts),triangles=len(faces),bounds_m=[verts.min(axis=0).tolist(),verts.max(axis=0).tolist()],maximum_post_extraction_smoothing_mm=displacement,field_smoothing_applied=name in FIELD_SIGMA,field_sigma_mm=FIELD_SIGMA.get(name),field_isovalue=FIELD_ISO.get(name,PARAMS['body_field_isovalue']),sha256=hashlib.sha256(p.read_bytes()).hexdigest())
    if name in JOINT: entry.update(field_isovalue=0.0,joint_partition=dict(organs=sorted(JOINT),k_upsample=PARAMS['joint_k_upsample'],sdf_sigma_mm=PARAMS['joint_sdf_sigma_mm'],field='smallest other signed distance (background and limit labels included) minus own, mm; liver and stomach compete as one union and split where their distances are equal',union_pairs=PARAMS['joint_union_pairs'],min_component_fraction=PARAMS['joint_min_component_fraction']))
    outputs.append(entry)
    print(name,len(verts),len(faces),flush=True)
JOINT_NOTE='Stage 11g: liver, stomach and kidneys come from one shared partition of k-interpolated signed distance fields (joint_* parameters); the 11f liver blur and pin are unused; liver and stomach share one interface (union pair) and pieces under joint_min_component_fraction are dropped. Educational approximation, display mesh only.'
if ONLY is None:
    manifest=dict(source=str(SOURCE.relative_to(ROOT)),source_sha256=hashlib.sha256(SOURCE.read_bytes()).hexdigest(),source_spacing_mm=spacing,centre_kji=centre.tolist(),axes='Unity X=i, Y=j (ventral), Z=k (cranial); origin=labelled-body bounding-box centre; metres',parameters=PARAMS,parameter_classification='engineering display mesh only; original voxel labels unchanged',clinical_validation=False,field_smoothing_limitation='Body occupancy Gaussian smoothing changes the display envelope. Post-extraction displacement does not bound total deviation from source. Full surface-distance validation pending.',candidate50_status='REVIEW/UNCERTAIN; not confirmed spleen',joint_partition_note=JOINT_NOTE,outputs=outputs)
else:
    # Partial export: the existing manifest keeps every other organ's entry and text; parameters and the written entries are replaced.
    manifest=json.loads((OUT/'manifest.json').read_text(encoding='utf-8'));manifest['parameters']=PARAMS;manifest['joint_partition_note']=JOINT_NOTE
    written={o['name']:o for o in outputs};manifest['outputs']=[written.get(o['name'],o) for o in manifest['outputs']]
(OUT/'manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
