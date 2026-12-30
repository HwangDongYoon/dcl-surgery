using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace DCL.Surgery
{
    // Display replacements only. This contract does not identify anatomy or validate clinical accuracy.
    public sealed class DerivedOrganDisplay
    {
        public const string PrefabKey="PatientVisuals/DerivedOrgans", ManifestKey="PatientVisuals/derived-organs-manifest", ReceiptKey="DerivedOrganReceipt";
        public static readonly string[] RegionIds={"liver","stomach","bowel","artery","vein","kidneys","candidate50"};
        [Serializable] public sealed class Manifest
        {
            public int schemaVersion; public string contractId,assetVersion,referenceManifestSha256,sourceLabelSha256,coordinateSpace,prefabResource,authoringCommit,parameterRecord;
            public bool clinicalValidation=true; public Record[] records; public FileHash[] files;
        }
        [Serializable] public sealed class Record
        {
            public string displayId,sourceMeshId,sourceMeshSha256,classification,identificationStatus,comparisonEvidence,knownLimitations;
            public int[] sourceLabelIds; public string[] nodePaths,parameterIds;
            public BoundsMetres boundsMetres; public int sourceVertices,sourceTriangles,displayVertices,displayTriangles;
        }
        [Serializable] public sealed class BoundsMetres {public float[] min,max;}
        [Serializable] public sealed class FileHash {public string path,sha256;}
        [Serializable] public sealed class Receipt
        {public int schemaVersion;public string manifestSha256,referenceManifestSha256,geometrySha256,prefabResource;public bool sourceFilesVerified;}
        [Serializable] public sealed class Reference {public string source_sha256;public Source[] outputs;}
        [Serializable] public sealed class Source {public string name,sha256;public int[] label_ids;public int vertices,triangles;}
        readonly Dictionary<string,GameObject> reference;
        GameObject derived;
        HashSet<string> replacements=new HashSet<string>();
        readonly Dictionary<string,MeshFilter[]> derivedFilters=new Dictionary<string,MeshFilter[]>();
        public bool Available=>derived!=null;
        public bool UseFinished {get;private set;}
        public string Status {get;private set;}="후처리 장기 자산 미연결 · CT 기준 표시";
        public string Coverage {get;private set;}="후처리 표시 자산이 검증되면 선택할 수 있습니다.";
        public DerivedOrganDisplay(Dictionary<string,GameObject> originals){reference=originals;}
        public void Load(Transform parent,SurgeryProfile profile)
        {
            var prefab=Resources.Load<GameObject>(PrefabKey);var manifest=Resources.Load<TextAsset>(ManifestKey);
            if(prefab==null&&manifest==null)return;
            try
            {
                Require(prefab!=null&&manifest!=null,"incomplete delivery");
                var source=Resources.Load<TextAsset>("CT/manifest");var receipt=Resources.Load<TextAsset>(ReceiptKey);
                Require(source!=null&&receipt!=null,"missing build verification receipt");
                Install(prefab,manifest.bytes,source.bytes,JsonUtility.FromJson<Receipt>(receipt.text),parent);
                // Hash-verified meshes stay untouched; the CT fit goes on the instance root.
                if(derived!=null){var fit=profile.OrganFit;derived.transform.localScale=new Vector3(SurgeryProfile.CTSidesMirrored?-1:1,1,1)*(SurgeryProfile.CTFitRequested?profile.FitScale:1);derived.transform.localRotation=profile.OrganTurn;derived.transform.localPosition=fit.GetPosition();}
            }
            catch(Exception e)
            {Status="후처리 자산 검증 실패 · CT 기준 표시";Coverage="자산을 활성화하지 않았습니다. 상세 오류는 실행 로그에서 확인하세요.";Debug.LogWarning("DCL_DERIVED_REJECT "+e.Message);}
        }
        public void Install(GameObject prefab,byte[] manifestBytes,byte[] referenceBytes,Receipt receipt,Transform parent)
        {
            var manifest=ReadManifest(manifestBytes,referenceBytes);
            var fingerprint=ValidateGeometry(prefab,manifest);
            Require(receipt!=null&&receipt.schemaVersion==1&&receipt.sourceFilesVerified&&receipt.prefabResource==PrefabKey,"receipt missing/unverified");
            Require(receipt.manifestSha256==Sha(manifestBytes)&&receipt.referenceManifestSha256==Sha(referenceBytes),"receipt source hashes");
            Require(receipt.geometrySha256==fingerprint,"receipt geometry expected="+receipt.geometrySha256+" actual="+fingerprint);
            Require(manifest.records.All(r=>reference.ContainsKey(r.sourceMeshId)),"missing runtime reference region");
            // Validate everything before Instantiate: delivered prefabs must never execute scripts.
            var instance=UnityEngine.Object.Instantiate(prefab,parent,false);instance.SetActive(false);
            derived=instance;replacements=new HashSet<string>(manifest.records.Select(r=>r.sourceMeshId));
            foreach(var r in manifest.records)derivedFilters.Add(r.sourceMeshId,r.nodePaths.Select(path=>instance.transform.Find(path).GetComponent<MeshFilter>()).ToArray());
            Status="검증된 후처리 자산 연결 · 해부학 정확성 검토는 별도";
            Coverage="후처리: "+string.Join(", ",RegionIds.Where(replacements.Contains))+"\nCT 기준 유지: "+string.Join(", ",RegionIds.Where(id=>!replacements.Contains(id)))+"\nlabel 50: 미확정 CT 영역 · 비장으로 식별하지 않음";
        }
        public void Apply(bool visible,bool finished)
        {
            UseFinished=Available&&finished;
            foreach(var entry in reference)entry.Value.SetActive(!(UseFinished&&replacements.Contains(entry.Key)));
            if(derived!=null)derived.SetActive(visible&&UseFinished);
        }
        public MeshFilter[] SelectedFilters(string sourceId)
        {
            if(!reference.TryGetValue(sourceId,out var original))throw new ArgumentException("Unknown organ display region",nameof(sourceId));
            if(UseFinished&&derivedFilters.TryGetValue(sourceId,out var filters))return filters;
            var filter=original.GetComponent<MeshFilter>();if(filter==null)throw new InvalidOperationException("Reference organ has no mesh filter: "+sourceId);
            return new[]{filter};
        }
        public static Manifest ReadManifest(byte[] bytes,byte[] referenceBytes)
        {
            string json=Encoding.UTF8.GetString(bytes);
            Require(ExplicitFalse(json,"clinicalValidation"),"explicit display-only clinical role required");
            var m=JsonUtility.FromJson<Manifest>(json);
            var source=JsonUtility.FromJson<Reference>(Encoding.UTF8.GetString(referenceBytes));
            Require(m!=null&&m.schemaVersion==1&&m.contractId=="dcl.derived-organ-display.v1","schema");
            Require(!m.clinicalValidation&&m.coordinateSpace=="unity-ct-centred-metres"&&m.prefabResource==PrefabKey,"coordinate/role contract");
            Require(m.referenceManifestSha256==Sha(referenceBytes)&&source!=null&&m.sourceLabelSha256==source.source_sha256,"reference hash");
            Require(!string.IsNullOrWhiteSpace(m.assetVersion)&&Hash(m.authoringCommit,40)&&Portable(m.parameterRecord),"authoring provenance");
            Require(m.records!=null&&m.records.Length>0&&m.records.Length<=RegionIds.Length&&m.files!=null&&m.files.Length>0,"empty delivery");
            var ids=new HashSet<string>();var nodes=new HashSet<string>();var paths=new HashSet<string>();
            foreach(var f in m.files)Require(f!=null&&Portable(f.path)&&Hash(f.sha256,64)&&paths.Add(f.path),"file hash/path");
            Require(paths.Contains(m.parameterRecord)&&paths.Contains("Resources/PatientVisuals/DerivedOrgans.prefab"),"missing provenance/prefab hash");
            foreach(var r in m.records)
            {
                Require(r!=null&&RegionIds.Contains(r.sourceMeshId)&&r.displayId=="display."+r.sourceMeshId&&ids.Add(r.displayId),"region identity");
                var original=source.outputs.SingleOrDefault(o=>o.name==r.sourceMeshId);
                Require(original!=null&&r.sourceMeshSha256==original.sha256&&r.sourceLabelIds!=null&&original.label_ids!=null&&r.sourceLabelIds.SequenceEqual(original.label_ids)&&r.sourceVertices==original.vertices&&r.sourceTriangles==original.triangles,"region source");
                Require(r.classification=="derived_display"&&!string.IsNullOrWhiteSpace(r.identificationStatus)&&!string.IsNullOrWhiteSpace(r.comparisonEvidence)&&!string.IsNullOrWhiteSpace(r.knownLimitations),"region evidence");
                Require(r.sourceMeshId!="candidate50"||r.identificationStatus=="REVIEW/UNCERTAIN","candidate identity");
                Require(r.parameterIds!=null&&r.parameterIds.Length>0&&r.parameterIds.All(id=>!string.IsNullOrWhiteSpace(id))&&r.parameterIds.Distinct().Count()==r.parameterIds.Length,"parameter IDs");
                Require(r.nodePaths!=null&&r.nodePaths.Length>0&&r.nodePaths.All(p=>Portable(p)&&nodes.Add(p)),"node paths");
                Require(r.boundsMetres!=null&&Vector(r.boundsMetres.min)&&Vector(r.boundsMetres.max)&&r.displayVertices>0&&r.displayTriangles>0,"bounds/counts");
            }
            return m;
        }
        public static string ValidateGeometry(GameObject prefab,Manifest m)
        {
            Require(prefab!=null,"missing prefab");
            var mapped=new HashSet<MeshRenderer>();
            foreach(var t in prefab.GetComponentsInChildren<Transform>(true))
            {
                Require(t.localPosition.Equals(Vector3.zero)&&t.localRotation.Equals(Quaternion.identity)&&t.localScale.Equals(Vector3.one)&&t.gameObject.activeSelf,"baked identity transforms required");
                foreach(var c in t.GetComponents<Component>())Require(c!=null&&(c is Transform||c is MeshFilter||c is MeshRenderer),"unexpected component");
            }
            using(var stream=new MemoryStream())using(var writer=new BinaryWriter(stream))
            {
                foreach(var r in m.records.OrderBy(r=>r.displayId,StringComparer.Ordinal))
                {
                    int vertices=0,triangles=0;Vector3 min=Vector3.positiveInfinity,max=Vector3.negativeInfinity;
                    writer.Write(r.displayId);
                    foreach(var path in r.nodePaths.OrderBy(p=>p,StringComparer.Ordinal))
                    {
                        var node=prefab.transform.Find(path);Require(node!=null,"missing node: "+path);
                        var filter=node.GetComponent<MeshFilter>();var renderer=node.GetComponent<MeshRenderer>();
                        Require(filter!=null&&renderer!=null&&renderer.enabled&&mapped.Add(renderer)&&filter.sharedMesh!=null&&filter.sharedMesh.isReadable,"missing/unreadable mesh renderer");
                        var mesh=filter.sharedMesh;var points=mesh.vertices;var normals=mesh.normals;var uv=mesh.uv;
                        Require(points.Length>0&&normals.Length==points.Length&&(uv.Length==0||uv.Length==points.Length)&&renderer.sharedMaterials.Length==mesh.subMeshCount,"mesh attributes");
                        writer.Write(path);writer.Write(points.Length);
                        for(int i=0;i<points.Length;i++)
                        {
                            Require(Finite(points[i])&&Finite(normals[i])&&Finite(normals[i].sqrMagnitude)&&normals[i].sqrMagnitude>0,"nonfinite position/normal");
                            min=Vector3.Min(min,points[i]);max=Vector3.Max(max,points[i]);Write(writer,points[i]);Write(writer,normals[i]);
                        }
                        writer.Write(uv.Length);foreach(var value in uv){Require(Finite(value.x)&&Finite(value.y),"UV");writer.Write(value.x);writer.Write(value.y);}
                        writer.Write(mesh.subMeshCount);
                        for(int s=0;s<mesh.subMeshCount;s++)
                        {
                            Require(mesh.GetTopology(s)==MeshTopology.Triangles,"triangle topology");var indices=mesh.GetIndices(s);
                            Require(indices.Length>0&&indices.Length%3==0&&indices.All(i=>i>=0&&i<points.Length),"mesh indices");
                            writer.Write(indices.Length);foreach(int i in indices)writer.Write(i);triangles+=indices.Length/3;
                            var mat=renderer.sharedMaterials[s];Require(mat!=null&&mat.shader!=null&&mat.shader.name=="DCL/StandardLit","StandardLit (Standard stand-in) required");
                            var color=mat.color;Require(Finite(color.r)&&Finite(color.g)&&Finite(color.b)&&Finite(color.a)&&Finite(mat.GetFloat("_Glossiness"))&&Finite(mat.GetFloat("_Metallic")),"material finite values");
                            // Material/texture source bytes are checked by the build receipt. GPU shader properties
                            // are not stable in a -nographics player and are not geometry fingerprint inputs.
                        }
                        vertices+=points.Length;
                    }
                    Require(vertices==r.displayVertices&&triangles==r.displayTriangles&&min.Equals(ToVector(r.boundsMetres.min))&&max.Equals(ToVector(r.boundsMetres.max)),"import counts/bounds mismatch");
                }
                Require(mapped.Count==prefab.GetComponentsInChildren<MeshRenderer>(true).Length&&mapped.Count==prefab.GetComponentsInChildren<MeshFilter>(true).Length,"unlisted mesh");
                writer.Flush();return Sha(stream.ToArray());
            }
        }
        public static string Sha(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
        // JsonUtility defaults omitted booleans to false. Require an explicit, unique top-level false.
        static bool ExplicitFalse(string json,string field)
        {
            int depth=0,count=0;
            for(int i=0;i<json.Length;i++)
            {
                char c=json[i];if(c=='{'||c=='['){depth++;continue;}if(c=='}'||c==']'){depth--;continue;}if(c!='"')continue;
                int start=i++;while(i<json.Length){if(json[i]=='\\'){i+=2;continue;}if(json[i]=='"')break;i++;}
                if(i>=json.Length)return false;
                if(depth!=1||json.Substring(start,i-start+1)!="\""+field+"\"")continue;
                int cursor=i+1;while(cursor<json.Length&&char.IsWhiteSpace(json[cursor]))cursor++;
                if(cursor>=json.Length||json[cursor]!=':')continue;cursor++;while(cursor<json.Length&&char.IsWhiteSpace(json[cursor]))cursor++;
                if(cursor+5>json.Length||json.Substring(cursor,5)!="false")return false;cursor+=5;while(cursor<json.Length&&char.IsWhiteSpace(json[cursor]))cursor++;
                if(cursor>=json.Length||(json[cursor]!=','&&json[cursor]!='}'))return false;count++;
            }
            return count==1;
        }
        public static bool Portable(string path)=>!string.IsNullOrWhiteSpace(path)&&!path.Contains("\\")&&!path.Contains(":")&&!path.StartsWith("/")&&path.Split('/').All(p=>p!=""&&p!="."&&p!="..");
        static bool Hash(string s,int length)=>s!=null&&s.Length==length&&s.All(c=>(c>='0'&&c<='9')||(c>='a'&&c<='f'));
        static bool Vector(float[] v)=>v!=null&&v.Length==3&&v.All(Finite);
        static Vector3 ToVector(float[] v)=>new Vector3(v[0],v[1],v[2]);
        static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
        static void Write(BinaryWriter w,Vector3 v){w.Write(v.x);w.Write(v.y);w.Write(v.z);}
        public static void Require(bool condition,string reason){if(!condition)throw new InvalidDataException("Derived organs: "+reason);}
    }
}
