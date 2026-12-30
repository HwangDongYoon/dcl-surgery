using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using DCL.Surgery;
using UnityEditor;
using UnityEngine;

// Invoke only in an isolated project copy. The method refuses to replace any delivered files.
public static class DerivedOrganBuildSelfTest
{
    const string TestRoot=DerivedOrganBuildValidator.Root;
    const string PrefabPath=TestRoot+"Resources/PatientVisuals/DerivedOrgans.prefab";
    const string ManifestPath=TestRoot+"Resources/PatientVisuals/derived-organs-manifest.json";
    const string ParameterPath="fixture-parameters.json";
    public static void RunAndBuild()
    {
        if(!Path.GetFileName(Path.GetDirectoryName(Application.dataPath)).Equals("CTSplenectomy")||!Path.GetDirectoryName(Application.dataPath).Contains("dcl-organ-integration-"))throw new Exception("Use the owned isolated integration project");
        if(File.Exists(PrefabPath)||File.Exists(ManifestPath)||File.Exists(TestRoot+ParameterPath))throw new Exception("Fixture paths already occupied");
        Directory.CreateDirectory(TestRoot+"Resources/PatientVisuals");AssetDatabase.Refresh();
        var mesh=new Mesh();mesh.vertices=new[]{Vector3.zero,Vector3.right,Vector3.up};mesh.triangles=new[]{0,1,2};mesh.RecalculateNormals();mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh,TestRoot+"fixture-mesh.asset");
        var mat=new Material(Shader.Find("DCL/StandardLit"));AssetDatabase.CreateAsset(mat,TestRoot+"fixture-material.mat");
        var root=new GameObject("Derived build fixture");var node=new GameObject("Liver");node.transform.SetParent(root.transform,false);node.AddComponent<MeshFilter>().sharedMesh=mesh;node.AddComponent<MeshRenderer>().sharedMaterial=mat;
        PrefabUtility.SaveAsPrefabAsset(root,PrefabPath);UnityEngine.Object.DestroyImmediate(root);AssetDatabase.SaveAssets();
        var parameters=new DerivedOrganBuildValidator.Parameters{schemaVersion=1,version="fixture-v1",sources=new[]{new DerivedOrganBuildValidator.Source{id="fixture",reference="Independent software routing triangle; not patient anatomy"}},parameters=new[]{new DerivedOrganBuildValidator.Parameter{id="fixture.coordinate",value=1,unit="m",classification="engineering",sourceId="fixture",uncertainty="test fixture only; no biological meaning",rationale="exercise baked coordinate import",consumer="fixture mesh",version="fixture-v1"}}};
        File.WriteAllText(TestRoot+ParameterPath,JsonUtility.ToJson(parameters),new UTF8Encoding(false));AssetDatabase.Refresh();
        byte[] reference=File.ReadAllBytes("Assets/Resources/CT/manifest.json");var source=JsonUtility.FromJson<DerivedOrganDisplay.Reference>(Encoding.UTF8.GetString(reference));var liver=source.outputs.Single(o=>o.name=="liver");
        var files=AssetDatabase.GetDependencies(PrefabPath,true).Where(p=>p.StartsWith(TestRoot,StringComparison.Ordinal)).SelectMany(p=>new[]{p,p+".meta"}).Concat(new[]{TestRoot+ParameterPath}).Distinct().ToArray();
        var manifest=new DerivedOrganDisplay.Manifest{schemaVersion=1,contractId="dcl.derived-organ-display.v1",assetVersion="isolated-build-fixture",referenceManifestSha256=DerivedOrganDisplay.Sha(reference),sourceLabelSha256=source.source_sha256,coordinateSpace="unity-ct-centred-metres",prefabResource=DerivedOrganDisplay.PrefabKey,authoringCommit=new string('a',40),parameterRecord=ParameterPath,clinicalValidation=false,files=files.Select(p=>new DerivedOrganDisplay.FileHash{path=p.Substring(TestRoot.Length),sha256=DerivedOrganDisplay.Sha(File.ReadAllBytes(p))}).ToArray(),records=new[]{new DerivedOrganDisplay.Record{displayId="display.liver",sourceMeshId="liver",sourceMeshSha256=liver.sha256,sourceLabelIds=liver.label_ids,sourceVertices=liver.vertices,sourceTriangles=liver.triangles,displayVertices=3,displayTriangles=1,nodePaths=new[]{"Liver"},parameterIds=new[]{"fixture.coordinate"},boundsMetres=new DerivedOrganDisplay.BoundsMetres{min=new[]{0f,0f,0f},max=new[]{1f,1f,0f}},classification="derived_display",identificationStatus="isolated fixture",comparisonEvidence="software test only",knownLimitations="no anatomical similarity"}}};
        string valid=JsonUtility.ToJson(manifest);File.WriteAllText(ManifestPath,valid,new UTF8Encoding(false));AssetDatabase.Refresh();DerivedOrganBuildValidator.Prepare();
        if(Resources.Load<TextAsset>(DerivedOrganDisplay.ReceiptKey)==null)throw new Exception("Receipt not imported");
        Action<Action,string> reject=(action,name)=>{try{action();}catch(UnityEditor.Build.BuildFailedException){Debug.Log("DCL_DERIVED_BUILD_TEST rejected "+name);return;}throw new Exception("Invalid build delivery accepted: "+name);};
        manifest.files[0].sha256=new string('0',64);File.WriteAllText(ManifestPath,JsonUtility.ToJson(manifest));reject(DerivedOrganBuildValidator.Prepare,"raw hash");File.WriteAllText(ManifestPath,valid);
        string parameterBytes=File.ReadAllText(TestRoot+ParameterPath);File.Delete(TestRoot+ParameterPath);reject(DerivedOrganBuildValidator.Prepare,"missing dependency");File.WriteAllText(TestRoot+ParameterPath,parameterBytes,new UTF8Encoding(false));
        var restored=JsonUtility.FromJson<DerivedOrganDisplay.Manifest>(valid);restored.files=restored.files.Where(f=>!f.path.EndsWith(".meta",StringComparison.Ordinal)).ToArray();File.WriteAllText(ManifestPath,JsonUtility.ToJson(restored));reject(DerivedOrganBuildValidator.Prepare,"missing GUID hash");File.WriteAllText(ManifestPath,valid);
        parameters.parameters[0].unit=null;try{DerivedOrganBuildValidator.ValidateParameters(JsonUtility.ToJson(parameters),restored);throw new Exception("Missing unit accepted");}catch(InvalidDataException){}
        DerivedOrganBuildValidator.Prepare();Debug.Log("DCL_DERIVED_BUILD_SELF_TEST PASS valid-receipt=true raw-hash/missing-file/meta/unit-rejected=true");
        BuildMac.Build();
    }
}
