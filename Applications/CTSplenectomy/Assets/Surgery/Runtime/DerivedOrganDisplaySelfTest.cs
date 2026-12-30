using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace DCL.Surgery
{
    // Isolated triangles test routing and rejection. They are never patient/model assets.
    public static class DerivedOrganDisplaySelfTest
    {
        static byte[] Bytes(object value)=>Encoding.UTF8.GetBytes(JsonUtility.ToJson(value));
        static void Reject(Action action,string name)
        {try{action();}catch(Exception e) when(e is InvalidDataException||e is ArgumentException){return;}throw new Exception("Derived invalid fixture accepted: "+name);}
        public static void Run()
        {
            var root=new GameObject("Derived fixture scope");var prefab=new GameObject("Fixture prefab");
            var mesh=new Mesh();var mesh2=new Mesh();var mat=new Material(Shader.Find("DCL/StandardLit"));
            try
            {
                var sourceBytes=Resources.Load<TextAsset>("CT/manifest").bytes;
                var source=JsonUtility.FromJson<DerivedOrganDisplay.Reference>(Encoding.UTF8.GetString(sourceBytes));
                var liver=source.outputs.Single(o=>o.name=="liver");
                mesh.vertices=new[]{Vector3.zero,Vector3.right,Vector3.forward};mesh.triangles=new[]{0,1,2};mesh.RecalculateNormals();mesh.RecalculateBounds();
                mesh2.vertices=new[]{Vector3.right,new Vector3(2,0,2),Vector3.forward};mesh2.triangles=new[]{0,1,2};mesh2.RecalculateNormals();mesh2.RecalculateBounds();
                var node=new GameObject("Liver");node.transform.SetParent(prefab.transform,false);node.AddComponent<MeshFilter>().sharedMesh=mesh;node.AddComponent<MeshRenderer>().sharedMaterial=mat;
                var second=new GameObject("LiverSecond");second.transform.SetParent(prefab.transform,false);second.AddComponent<MeshFilter>().sharedMesh=mesh2;second.AddComponent<MeshRenderer>().sharedMaterial=mat;
                var record=new DerivedOrganDisplay.Record{displayId="display.liver",sourceMeshId="liver",sourceMeshSha256=liver.sha256,sourceLabelIds=liver.label_ids,sourceVertices=liver.vertices,sourceTriangles=liver.triangles,displayVertices=6,displayTriangles=2,classification="derived_display",identificationStatus="CT-labelled region",nodePaths=new[]{"Liver","LiverSecond"},parameterIds=new[]{"fixture.triangle"},boundsMetres=new DerivedOrganDisplay.BoundsMetres{min=new[]{0f,0f,0f},max=new[]{2f,0f,2f}},comparisonEvidence="isolated test triangle; no anatomy comparison",knownLimitations="test only"};
                var manifest=new DerivedOrganDisplay.Manifest{schemaVersion=1,contractId="dcl.derived-organ-display.v1",assetVersion="test-fixture",referenceManifestSha256=DerivedOrganDisplay.Sha(sourceBytes),sourceLabelSha256=source.source_sha256,coordinateSpace="unity-ct-centred-metres",prefabResource=DerivedOrganDisplay.PrefabKey,authoringCommit=new string('a',40),parameterRecord="fixture-parameters.json",clinicalValidation=false,records=new[]{record},files=new[]{new DerivedOrganDisplay.FileHash{path="Resources/PatientVisuals/DerivedOrgans.prefab",sha256=new string('b',64)},new DerivedOrganDisplay.FileHash{path="fixture-parameters.json",sha256=new string('c',64)}}};
                byte[] valid=Bytes(manifest);
                Action<Action<DerivedOrganDisplay.Manifest>,string> invalid=(change,name)=>{var copy=JsonUtility.FromJson<DerivedOrganDisplay.Manifest>(Encoding.UTF8.GetString(valid));change(copy);Reject(()=>DerivedOrganDisplay.ReadManifest(Bytes(copy),sourceBytes),name);};
                invalid(m=>m.schemaVersion=-1,"schema");invalid(m=>m.records[0].displayId="display.spleen","unknown ID");
                invalid(m=>m.records=new[]{m.records[0],m.records[0]},"duplicate region");
                invalid(m=>m.referenceManifestSha256=new string('0',64),"reference hash");invalid(m=>m.records[0].sourceMeshSha256=new string('0',64),"mesh hash");
                invalid(m=>m.records[0].sourceLabelIds=new[]{-1},"labels");invalid(m=>m.coordinateSpace="blender-world","coordinate space");
                invalid(m=>m.records[0].nodePaths=new[]{"../Liver"},"unsafe path");invalid(m=>m.files[0].path="/absolute.prefab","absolute file");
                invalid(m=>m.clinicalValidation=true,"clinical role");
                Reject(()=>DerivedOrganDisplay.ReadManifest(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(valid).Replace("\"clinicalValidation\":false,","")),sourceBytes),"omitted clinical role");
                Reject(()=>DerivedOrganDisplay.ReadManifest(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(valid).Replace("\"clinicalValidation\":false","\"clinicalValidation\":false,\"clinicalValidation\":false")),sourceBytes),"duplicate clinical role");
                var parsed=DerivedOrganDisplay.ReadManifest(valid,sourceBytes);
                parsed.records[0].nodePaths=new[]{"Missing"};Reject(()=>DerivedOrganDisplay.ValidateGeometry(prefab,parsed),"missing node");parsed.records[0].nodePaths=new[]{"Liver","LiverSecond"};
                node.transform.localPosition=Vector3.right;Reject(()=>DerivedOrganDisplay.ValidateGeometry(prefab,parsed),"import transform");node.transform.localPosition=Vector3.zero;
                mesh.normals=new[]{new Vector3(float.NaN,0,0),Vector3.forward,Vector3.forward};Reject(()=>DerivedOrganDisplay.ValidateGeometry(prefab,parsed),"nonfinite normal");mesh.RecalculateNormals();
                node.AddComponent<BoxCollider>();Reject(()=>DerivedOrganDisplay.ValidateGeometry(prefab,parsed),"unexpected component");UnityEngine.Object.DestroyImmediate(node.GetComponent<BoxCollider>());
                parsed.records[0].displayTriangles++;Reject(()=>DerivedOrganDisplay.ValidateGeometry(prefab,parsed),"import counts");parsed.records[0].displayTriangles--;
                parsed.records[0].boundsMetres.max[0]++;Reject(()=>DerivedOrganDisplay.ValidateGeometry(prefab,parsed),"import bounds");parsed.records[0].boundsMetres.max[0]--;
                string geometry=DerivedOrganDisplay.ValidateGeometry(prefab,parsed);
                var originals=new Dictionary<string,GameObject>();foreach(string id in DerivedOrganDisplay.RegionIds){var g=new GameObject("Reference "+id);g.transform.SetParent(root.transform,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;originals.Add(id,g);}
                var display=new DerivedOrganDisplay(originals);
                Reject(()=>display.Install(prefab,valid,sourceBytes,null,root.transform),"missing receipt");
                var receipt=new DerivedOrganDisplay.Receipt{schemaVersion=1,sourceFilesVerified=true,manifestSha256=DerivedOrganDisplay.Sha(valid),referenceManifestSha256=DerivedOrganDisplay.Sha(sourceBytes),geometrySha256=geometry,prefabResource=DerivedOrganDisplay.PrefabKey};
                receipt.geometrySha256="mismatch";Reject(()=>display.Install(prefab,valid,sourceBytes,receipt,root.transform),"receipt mismatch");receipt.geometrySha256=geometry;
                if(display.Available||originals.Values.Any(g=>!g.activeSelf))throw new Exception("Rejected delivery altered display");
                display.Install(prefab,valid,sourceBytes,receipt,root.transform);
                var replacement=root.transform.Find(prefab.name+"(Clone)").gameObject;
                display.Apply(true,false);if(replacement.activeSelf||originals.Values.Any(g=>!g.activeSelf))throw new Exception("Reference mode visibility");
                display.Apply(true,true);if(!replacement.activeSelf||originals["liver"].activeSelf||originals.Where(p=>p.Key!="liver").Any(p=>!p.Value.activeSelf))throw new Exception("Subset replacement/double render");
                var selected=display.SelectedFilters("liver");var reference=originals["stomach"].GetComponent<MeshFilter>();
                if(selected.Length!=2||selected[0].transform!=replacement.transform.Find("Liver")||selected[1].transform!=replacement.transform.Find("LiverSecond")||display.SelectedFilters("stomach")[0]!=reference)throw new Exception("Selected organ mesh routing failed");
                var cameraNode=new GameObject("Projected vertex fixture");cameraNode.transform.SetParent(root.transform,false);cameraNode.transform.position=new Vector3(0,0,-5);var camera=cameraNode.AddComponent<Camera>();
                var depthNode=new GameObject("Depth fixture");depthNode.transform.SetParent(root.transform,false);var depthFilter=depthNode.AddComponent<MeshFilter>();var depthMesh=new Mesh();
                try{depthMesh.vertices=new[]{new Vector3(0,0,1),Vector3.zero,Vector3.right};depthMesh.triangles=new[]{0,1,2};depthFilter.sharedMesh=depthMesh;var screen=(Vector2)camera.WorldToScreenPoint(Vector3.zero);if(SurgeryWorld.ClosestProjectedVertex(camera,depthFilter,screen,0)!=1)throw new Exception("Projected selection chose a farther depth candidate");
                    depthMesh.vertices=new[]{camera.ScreenToWorldPoint(new Vector3(screen.x,screen.y,6)),camera.ScreenToWorldPoint(new Vector3(screen.x+0.75f,screen.y,5)),camera.ScreenToWorldPoint(new Vector3(screen.x+1.5f,screen.y,4))};
                    if(SurgeryWorld.ClosestProjectedVertex(camera,depthFilter,screen,1)!=1)throw new Exception("Projected tie tolerance drifted beyond the nearest candidate");}
                finally{UnityEngine.Object.DestroyImmediate(depthMesh);}
                var projected=selected[0].transform.TransformPoint(new Vector3(1.9f,7f,1.9f));
                if(SurgeryWorld.ClosestOrganVertex(selected,projected)!=new Vector3(2,0,2))throw new Exception("Closest organ vertex did not use selected multi-mesh geometry");
                replacement.transform.localScale=new Vector3(4,1,0.25f);replacement.transform.rotation=Quaternion.Euler(0,35,0);
                var nonuniformPoint=selected[0].transform.TransformPoint(new Vector3(0.6f,0,0.9f));
                if(SurgeryWorld.ClosestOrganVertex(selected,nonuniformPoint)!=Vector3.right)throw new Exception("Closest organ vertex ignored scaled world distance");
                replacement.transform.localScale=Vector3.one;replacement.transform.rotation=Quaternion.identity;
                var firstSource=selected[0].sharedMesh;var secondSource=selected[1].sharedMesh;var shared=firstSource.bounds;shared.Encapsulate(secondSource.bounds);
                using(var firstMotion=new TissueOrganMotion(selected[0],0.1f,1,0.85f,4,0.1f,0.02f,shared,true))
                using(var secondMotion=new TissueOrganMotion(selected[1],0.1f,1,0.85f,4,0.1f,0.02f,shared,true))
                {
                    var centreAnchor=new Vector3(0,0,shared.center.z);firstMotion.Grab(centreAnchor,Vector3.up*0.05f);secondMotion.Grab(centreAnchor,Vector3.up*0.05f);float held=0;
                    for(int i=0;i<60;i++)
                    {
                        if(i==30){firstMotion.Release();secondMotion.Release();}
                        firstMotion.Step(0.02f,Vector3.zero);secondMotion.Step(0.02f,Vector3.zero);
                        if(i==29)held=firstMotion.MeshAudit().maximum;
                        var a=selected[0].sharedMesh.vertices;var b=selected[1].sharedMesh.vertices;
                        if(i==29&&Mathf.Abs(a[2].y)<=0)throw new Exception("Midpoint contact did not deform the shared vertex");
                        if(i==29)
                        {
                            var hit=SurgeryWorld.ClosestOrganVertexBinding(selected,selected[0].transform.TransformPoint(a[2]));var bound=hit.filter==selected[0]?firstMotion:secondMotion;var restVertex=bound.RestVertex(hit.index);
                            if(Vector3.Distance(restVertex,hit.vertex)<=0.00001f||Vector3.Distance(restVertex+bound.OffsetAt(restVertex.z),hit.vertex)>0.00001f)throw new Exception("Deformed organ re-grab did not recover its rest vertex exactly once");
                        }
                        if(Vector3.Distance(a[1],b[0])>0.00001f||Vector3.Distance(a[2],b[2])>0.00001f)throw new Exception("Derived shared edge separated");
                        var an=selected[0].sharedMesh.normals;var bn=selected[1].sharedMesh.normals;
                        if(Vector3.Distance(an[1],bn[0])>0.00001f||Vector3.Distance(an[2],bn[2])>0.00001f)throw new Exception("Derived shared edge normals separated");
                    }
                    if(held<=0||firstMotion.MeshAudit().maximum>=held||!firstMotion.MeshAudit().finite||!secondMotion.MeshAudit().finite||node.GetComponent<MeshFilter>().sharedMesh!=mesh)throw new Exception("Derived instance deformation or source preservation failed");
                }
                if(selected[0].sharedMesh!=firstSource||selected[1].sharedMesh!=secondSource)throw new Exception("Derived meshes were not restored");
                var normalMesh=new Mesh();var normalNode=new GameObject("Normal deformation fixture");normalNode.transform.SetParent(root.transform,false);var normalFilter=normalNode.AddComponent<MeshFilter>();
                try
                {
                    normalMesh.vertices=new[]{new Vector3(0,0,0),new Vector3(1,0,0),new Vector3(0,0,0.25f),new Vector3(1,0,0.25f),new Vector3(0,0,1),new Vector3(1,0,1)};
                    normalMesh.triangles=new[]{0,1,2,1,3,2,2,3,4,3,5,4};normalMesh.RecalculateNormals();normalMesh.RecalculateBounds();normalFilter.sharedMesh=normalMesh;
                    using(var motion=new TissueOrganMotion(normalFilter,0.1f,1,0.85f,4,0.1f,0.02f,null,true))
                    {
                        motion.Grab(new Vector3(0,0,0.5f),Vector3.up*0.05f);motion.Step(0.02f,Vector3.zero);
                        const float z=0.25f,h=0.001f;float slope=(motion.OffsetAt(z+h).y-motion.OffsetAt(z-h).y)/(2*h);
                        var expected=new Vector3(0,-1,slope).normalized;var actual=normalFilter.sharedMesh.normals[2];
                        if(Mathf.Abs(slope)<0.00001f||Vector3.Distance(actual,expected)>0.0001f)throw new Exception("Transported organ normal does not match deformed surface slope");
                    }
                }
                finally{UnityEngine.Object.DestroyImmediate(normalMesh);}

                display.Apply(false,true);if(replacement.activeSelf)throw new Exception("Hidden operative/anatomy display leaked");
                display.Apply(true,false);if(replacement.activeSelf||!originals["liver"].activeSelf||display.SelectedFilters("liver")[0]!=originals["liver"].GetComponent<MeshFilter>())throw new Exception("Reference restore");
                Debug.Log("DCL_DERIVED_SELF_TEST PASS rejection=20 subset=true mutually-exclusive=true source-unchanged=true");
            }
            finally{UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(prefab);UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(mesh2);UnityEngine.Object.DestroyImmediate(mat);}
        }
    }
}
