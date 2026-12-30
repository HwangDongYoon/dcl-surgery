using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DCL.Surgery;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// This is a build receipt, not a claim of anatomical/clinical validation.
public sealed class DerivedOrganBuildValidator : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    [Serializable] public sealed class Parameters {public int schemaVersion;public string version;public Parameter[] parameters;public Source[] sources;}
    [Serializable] public sealed class Parameter {public string id,unit,classification,sourceId,uncertainty,rationale,consumer,version;public float value=float.NaN;}
    [Serializable] public sealed class Source {public string id,reference;}
    public int callbackOrder=>0;
    public const string Root="Assets/Surgery/PatientAssets/";
    const string PrefabPath=Root+"Resources/PatientVisuals/DerivedOrgans.prefab";
    const string ManifestPath=Root+"Resources/PatientVisuals/derived-organs-manifest.json";
    const string ReferencePath="Assets/Resources/CT/manifest.json";
    const string ReceiptPath="Assets/Resources/DerivedOrganReceipt.json";
    public void OnPreprocessBuild(BuildReport report){Prepare();}
    public void OnPostprocessBuild(BuildReport report){Clear();}
    public static void Clear(){if(File.Exists(ReceiptPath))AssetDatabase.DeleteAsset(ReceiptPath);}
    public static void Prepare()
    {
        Clear();
        // Duplicate resource keys anywhere in Assets are ambiguous and must not bypass validation.
        var keys=new[]{DerivedOrganDisplay.PrefabKey,DerivedOrganDisplay.ManifestKey,DerivedOrganDisplay.ReceiptKey};
        foreach(string key in keys)
        {
            var matches=AssetDatabase.GetAllAssetPaths().Where(p=>!AssetDatabase.IsValidFolder(p)&&p.Contains("/Resources/")&&Path.ChangeExtension(p.Substring(p.LastIndexOf("/Resources/",StringComparison.Ordinal)+"/Resources/".Length),null)==key).ToArray();
            string expected=key==DerivedOrganDisplay.ReceiptKey?ReceiptPath:key==DerivedOrganDisplay.PrefabKey?PrefabPath:ManifestPath;
            DerivedOrganDisplay.Require(matches.Length<=1&&matches.All(p=>p==expected),"duplicate/outside-owner resource key");
        }
        if(!File.Exists(PrefabPath)&&!File.Exists(ManifestPath)){Debug.Log("DCL_DERIVED_BUILD no delivery; reference only");return;}
        try
        {
            DerivedOrganDisplay.Require(File.Exists(PrefabPath)&&File.Exists(ManifestPath),"incomplete delivery");
            var manifestBytes=File.ReadAllBytes(ManifestPath);var referenceBytes=File.ReadAllBytes(ReferencePath);
            var manifest=DerivedOrganDisplay.ReadManifest(manifestBytes,referenceBytes);
            var listed=new HashSet<string>();
            foreach(var file in manifest.files)
            {
                string path=Root+file.path;
                DerivedOrganDisplay.Require(path!=ManifestPath&&File.Exists(path)&&!new FileInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint)&&DerivedOrganDisplay.Sha(File.ReadAllBytes(path))==file.sha256,"raw file hash: "+file.path);
                listed.Add(path);
            }
            foreach(string path in AssetDatabase.GetDependencies(PrefabPath,true))
            {
                if(path=="Resources/unity_builtin_extra"||path=="Library/unity default resources")continue;
                DerivedOrganDisplay.Require(path.StartsWith(Root,StringComparison.Ordinal)&&listed.Contains(path)&&listed.Contains(path+".meta"),"unhashed/outside-owner dependency: "+path);
            }
            ValidateParameters(File.ReadAllText(Root+manifest.parameterRecord),manifest);
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            string geometry=DerivedOrganDisplay.ValidateGeometry(prefab,manifest);
            var receipt=new DerivedOrganDisplay.Receipt{schemaVersion=1,sourceFilesVerified=true,manifestSha256=DerivedOrganDisplay.Sha(manifestBytes),referenceManifestSha256=DerivedOrganDisplay.Sha(referenceBytes),geometrySha256=geometry,prefabResource=DerivedOrganDisplay.PrefabKey};
            Directory.CreateDirectory(Path.GetDirectoryName(ReceiptPath));File.WriteAllText(ReceiptPath,JsonUtility.ToJson(receipt,true),new UTF8Encoding(false));
            AssetDatabase.ImportAsset(ReceiptPath,ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("DCL_DERIVED_BUILD verified "+manifest.assetVersion+" regions="+manifest.records.Length+" geometry="+geometry);
        }
        catch(Exception e){Clear();throw new BuildFailedException("Derived organ delivery rejected: "+e.Message);}
    }
    public static void ValidateParameters(string json,DerivedOrganDisplay.Manifest manifest)
    {
        var document=JsonUtility.FromJson<Parameters>(json);
        DerivedOrganDisplay.Require(document!=null&&document.schemaVersion==1&&!string.IsNullOrWhiteSpace(document.version)&&document.parameters!=null&&document.sources!=null,"parameter document");
        var sources=new HashSet<string>();foreach(var source in document.sources)DerivedOrganDisplay.Require(source!=null&&!string.IsNullOrWhiteSpace(source.id)&&!string.IsNullOrWhiteSpace(source.reference)&&sources.Add(source.id),"parameter source");
        var ids=new HashSet<string>();
        foreach(var p in document.parameters)
            DerivedOrganDisplay.Require(p!=null&&!string.IsNullOrWhiteSpace(p.id)&&ids.Add(p.id)&&!float.IsNaN(p.value)&&!float.IsInfinity(p.value)&&!string.IsNullOrWhiteSpace(p.unit)&&new[]{"measured","human_proxy","engineering","derived","legacy_contract"}.Contains(p.classification)&&sources.Contains(p.sourceId)&&!string.IsNullOrWhiteSpace(p.uncertainty)&&!string.IsNullOrWhiteSpace(p.rationale)&&!string.IsNullOrWhiteSpace(p.consumer)&&!string.IsNullOrWhiteSpace(p.version),"parameter provenance");
        foreach(var record in manifest.records)foreach(string id in record.parameterIds)DerivedOrganDisplay.Require(ids.Contains(id),"parameter provenance ID: "+id);
        // Unit conversion, authoring-consumer completeness and human-surrogate source details remain owner numeric-policy gates.
    }
}
