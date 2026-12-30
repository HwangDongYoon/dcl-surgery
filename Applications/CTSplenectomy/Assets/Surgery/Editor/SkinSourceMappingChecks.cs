using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DCL.Surgery;
using UnityEngine;

public static class SkinSourceMappingChecks
{
    [Serializable] sealed class Doc { public Part[] parts; }
    [Serializable] sealed class Part { public string part,unity_vertices_sha256,unity_triangles_sha256,ids_sha256;public int vertices,triangles; }
    static string Hash(byte[] b){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
    static byte[] Encode(Action<BinaryWriter> write){using(var m=new MemoryStream())using(var w=new BinaryWriter(m)){write(w);return m.ToArray();}}
    static TextAsset Bytes(byte[] bytes)=>new TextAsset(Encoding.UTF8.GetString(bytes));
    static int[][] Resolve(SkinSourceMapping map,MeshFilter[] filters)=>(int[][])typeof(SkinSourceMapping).GetMethod("Resolve",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(map,new object[]{filters});
    static void Reject(Action act){try{act();}catch(TargetInvocationException e) when(e.InnerException is InvalidDataException){return;}throw new Exception("invalid source mapping accepted");}
    public static void Check()
    {
        var obj=new GameObject("skin");var mesh=new Mesh();var filter=obj.AddComponent<MeshFilter>();filter.sharedMesh=mesh;
        var map=obj.AddComponent<SkinSourceMapping>();var original=new[]{new Vector3(0,1,0),new Vector3(1,1,0),new Vector3(0,1,1)};var triangles=new[]{0,1,2};mesh.vertices=original;mesh.triangles=triangles;
        var vertexBytes=Encode(w=>{foreach(var v in original){w.Write(v.x);w.Write(v.y);w.Write(v.z);}});var triangleBytes=Encode(w=>{foreach(var i in triangles)w.Write(i);});var idBytes=Encode(w=>{w.Write(7);w.Write(8);w.Write(9);});
        var doc=new Doc{parts=new[]{new Part{part="skin",vertices=3,triangles=1,unity_vertices_sha256=Hash(vertexBytes),unity_triangles_sha256=Hash(triangleBytes),ids_sha256=Hash(idBytes)}}};var manifest=JsonUtility.ToJson(doc);map.manifest=new TextAsset(manifest);map.manifestSha256=Hash(Encoding.UTF8.GetBytes(manifest));map.idFiles=new[]{Bytes(idBytes)};
        try
        {
            var filters=new[]{filter};var result=Resolve(map,filters);if(result.Length!=1||result[0].Length!=3||result[0][0]!=7||result[0][2]!=9)throw new Exception("valid identity not preserved");
            var pin=map.manifestSha256;map.manifestSha256=new string('0',64);Reject(()=>Resolve(map,filters));map.manifestSha256=pin;
            var id=map.idFiles[0];map.idFiles[0]=Bytes(Encode(w=>{w.Write(7);w.Write(9);w.Write(8);}));Reject(()=>Resolve(map,filters));map.idFiles[0]=id;
            var changed=(Vector3[])original.Clone();changed[1].x=2;mesh.vertices=changed;Reject(()=>Resolve(map,filters));mesh.vertices=original;
            mesh.triangles=new[]{0,2,1};Reject(()=>Resolve(map,filters));mesh.triangles=triangles;
            obj.name="other";Reject(()=>Resolve(map,filters));obj.name="skin";
            var topology=typeof(SurgeryWorld).Assembly.GetType("DCL.Surgery.WeldedSkinTopology",true);var construct=BindingFlags.Instance|BindingFlags.NonPublic;var p0=new Vector3(0,0,0);var p1=new Vector3(1,0,0);var p2=new Vector3(1,0,1);var p3=new Vector3(0,0,1);var positions=new[]{new[]{p0,p1,p2},new[]{p0,p2,p3}};var faces=new[]{new[]{0,1,2},new[]{0,1,2}};
            object Build(int[][] source)=>Activator.CreateInstance(topology,construct,null,new object[]{positions,faces,null,source},null);int Count(object value)=>((Vector3[])topology.GetField("vertices",construct).GetValue(value)).Length;
            if(Count(Build(new[]{new[]{0,1,2},new[]{0,2,3}}))!=4)throw new Exception("verified matching seam not joined");
            if(Count(Build(new[]{new[]{0,1,2},new[]{4,5,6}}))!=6)throw new Exception("different source identities joined");
            var nonmanifold=Activator.CreateInstance(topology,construct,null,new object[]{new[]{positions[0],positions[1],positions[1]},new[]{faces[0],faces[1],faces[1]},null,new[]{new[]{0,1,2},new[]{0,2,3},new[]{0,2,3}}},null);if(Count(nonmanifold)!=9)throw new Exception("nonmanifold source edge joined");
            try{Build(new[]{new[]{0,1,2},new[]{0,1,3}});throw new Exception("mismatched source position accepted");}catch(TargetInvocationException error) when(error.InnerException is InvalidOperationException){}
            var other=new GameObject("other skin");var otherMesh=UnityEngine.Object.Instantiate(mesh);var otherFilter=other.AddComponent<MeshFilter>();otherFilter.sharedMesh=otherMesh;
            try{using(var bridge=new SutureSkinBridge(new[]{filter,otherFilter},SurgeryProfile.Load(),0,2,null,new[]{new[]{0,1,2},new[]{3,4,5}})){var matches=(System.Collections.IDictionary)typeof(SutureSkinBridge).GetField("matchingParts",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(bridge);foreach(System.Collections.DictionaryEntry pair in matches)if(((System.Collections.IList)pair.Value).Count!=1)throw new Exception("different source identities treated as matching parts");}}
            finally{UnityEngine.Object.DestroyImmediate(other);UnityEngine.Object.DestroyImmediate(otherMesh);}
            Debug.Log("DCL_SKIN_SOURCE_MAPPING_PASS valid=true manifest=true ids=true vertices=true winding=true name=true differentIdentities=true differentPositions=true synthetic=true clinical=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);UnityEngine.Object.DestroyImmediate(mesh);}
    }
}
