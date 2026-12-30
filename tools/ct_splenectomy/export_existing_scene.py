"""Read-only export of the user's own v004 scene into CT-centred Unity space.
Run with Blender --background --disable-autoexec --python this.py -- <source-dir>.
No clinical promotion: outside-scan patient portions remain authored proxies.
"""
import bpy,sys,json,hashlib,struct
from pathlib import Path
import numpy as np
from mathutils import Vector,Matrix
ROOT=Path(__file__).resolve().parents[2]
SOURCE_DIR=Path(sys.argv[sys.argv.index('--')+1])
SOURCE=SOURCE_DIR/'ct_patient_on_dcl_table_v004.blend'
OUT=ROOT/'Applications/CTSplenectomy/Assets/Surgery/EnvironmentAssets/Resources/ExistingScene'
OUT.mkdir(parents=True,exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
# Recover the original author's rotation and translation from the unchanged bone mesh.
def import_stl(name):
 before=set(bpy.data.objects);bpy.ops.wm.stl_import(filepath=str(SOURCE_DIR/name));o=(set(bpy.data.objects)-before).pop()
 o.data.transform(Matrix.Scale(0.001,4));return o
raw_body=import_stl('body_solid.stl');raw_bone=import_stl('bone.stl')
def centroid(o):return sum((v.co for v in o.data.vertices),Vector())/len(o.data.vertices)
v=centroid(raw_body)-centroid(raw_bone);v.z=0
ventral=Vector((1,0,0)) if abs(v.x)>abs(v.y) else Vector((0,1,0));ventral*=1 if (v.x if abs(v.x)>abs(v.y) else v.y)>0 else -1
rot=Matrix((Vector((0,0,1)).cross(ventral),Vector((0,0,1)),ventral)).transposed().inverted()
bone=bpy.data.objects['CT patient bone (66053)']
shift=bone.matrix_world@centroid(bone)-rot@centroid(raw_bone)
bpy.data.objects.remove(raw_body,do_unlink=True);bpy.data.objects.remove(raw_bone,do_unlink=True)
header=(ROOT/'work/shared-layer-contract-20261002/merged/merged_labels.nrrd').read_bytes().split(b'\n\n',1)[0].decode()
fields=dict(line.split(':',1) for line in header.splitlines() if ':' in line and not line.startswith('#'))
origin=np.array([float(x) for x in fields['space origin'].strip().strip('()').split(',')])/1000
ct=json.loads((ROOT/'Applications/CTSplenectomy/Assets/Resources/CT/manifest.json').read_text(encoding='utf-8'))
centre=np.array(ct['centre_kji'][::-1])*np.array(ct['source_spacing_mm'])/1000
import re
directions=np.array([[float(x) for x in group.split(',')] for group in re.findall(r'\(([^)]+)\)',fields['space directions'])])
signs=np.sign(directions.diagonal())
linear=np.diag(signs)@np.array(rot.inverted())
offset=-linear@np.array(shift)-origin*signs-centre
transform=np.eye(4);transform[:3,:3]=linear;transform[:3,3]=offset
# Preserve the cloth-body relationship. The program uses the original field centre.
cloth_adjust=np.zeros(3)
scene=bpy.context.scene;deps=bpy.context.evaluated_depsgraph_get();records=[]
for o in list(bpy.data.objects):
 if o.type!='MESH' or o.hide_render:continue
 name=o.name
 category=''
 if name=='CT patient body (66053, solid)':category='skin'
 elif 'fenestrated drape' in name:category='drape'
 elif 'proxy' in name or 'torso continuation' in name:category='proxy'
 elif name.startswith(('Own OR326','Mayo stand')) or 'table ' in name or 'tabletop' in name:category='environment'
 if not category:continue
 evaluated=o.evaluated_get(deps);mesh=evaluated.to_mesh();mesh.calc_loop_triangles()
 xyz=np.empty((len(mesh.vertices),3),np.float32);mesh.vertices.foreach_get('co',xyz.ravel())
 normals=np.empty_like(xyz);mesh.vertices.foreach_get('normal',normals.ravel())
 world=np.array(o.matrix_world);total=transform@world
 xyz=xyz@total[:3,:3].T+total[:3,3]
 normals=normals@np.linalg.inv(total[:3,:3]);normals/=np.maximum(np.linalg.norm(normals,axis=1)[:,None],1e-12)
 if category=='drape':xyz+=cloth_adjust
 triangles=np.array([t.vertices[:] for t in mesh.loop_triangles],np.int32)
 if np.linalg.det(total[:3,:3])<0:triangles=triangles[:,[0,2,1]]
 for mi in sorted(set(t.material_index for t in mesh.loop_triangles)):
  indices=triangles[[t.material_index==mi for t in mesh.loop_triangles]]
  material=mesh.materials[mi] if mi<len(mesh.materials) else None
  color=[0.5,0.5,0.5,1];roughness=0.5;metallic=0
  if material:
   color=list(material.diffuse_color)
   if material.use_nodes:
    p=next((n for n in material.node_tree.nodes if n.type=='BSDF_PRINCIPLED'),None)
    if p:color=list(p.inputs['Base Color'].default_value);roughness=p.inputs['Roughness'].default_value;metallic=p.inputs['Metallic'].default_value
  file='mesh_%03d'%len(records)
  payload=struct.pack('<ii',len(xyz),indices.size)+xyz.astype('<f4').tobytes()+normals.astype('<f4').tobytes()+indices.astype('<i4').tobytes()
  (OUT/(file+'.bytes')).write_bytes(payload)
  records.append(dict(name=name,file=file,category=category,color=color,roughness=roughness,metallic=metallic,vertices=len(xyz),triangles=len(indices),sha256=hashlib.sha256(payload).hexdigest()))
 evaluated.to_mesh_clear()
manifest=dict(source_file=SOURCE.name,source_sha256=hashlib.sha256(SOURCE.read_bytes()).hexdigest(),source_body_sha256=hashlib.sha256((SOURCE_DIR/'body_solid.stl').read_bytes()).hexdigest(),source_bone_sha256=hashlib.sha256((SOURCE_DIR/'bone.stl').read_bytes()).hexdigest(),source_role='Own look-dev scene, visual source only; clinical validation pending',units='m',blender_world_to_unity_ct=transform.tolist(),recovered_rotation=[list(r) for r in rot],recovered_shift=list(shift),cloth_only_translation_m=cloth_adjust.tolist(),operative_field_center_unity_m=offset.tolist(),cloth_adjustment_reason='No independent cloth translation: preserve baked cloth-body collision relationship; program field follows original fenestration',records=records)
(OUT/'manifest.json').write_text(json.dumps(manifest,indent=2)+'\n')
print('EXPORTED',len(records),'mesh parts; transform',transform.tolist(),flush=True)
