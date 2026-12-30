using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace DCL.Surgery
{
    // Optional, pinned source IDs for imported patient meshes; a mismatch disables the mapping.
    public sealed class SkinSourceMapping : MonoBehaviour
    {
        [Serializable] sealed class Document { public Part[] parts; }
        [Serializable] sealed class Part
        {
            public string part,unity_vertices_sha256,unity_triangles_sha256,ids_sha256;
            public int vertices,triangles;
        }
        public TextAsset manifest;
        public string manifestSha256;
        public TextAsset[] idFiles;

        // Raw little-endian bytes, as BinaryWriter wrote them for the pinned hashes.
        static string Hash(ReadOnlySpan<byte> bytes)
        { using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256)){hash.AppendData(bytes);return BitConverter.ToString(hash.GetHashAndReset()).Replace("-","").ToLowerInvariant();} }
        static bool Matches(ReadOnlySpan<byte> bytes,string expected)
        { return !string.IsNullOrEmpty(expected)&&expected.Length==64&&string.Equals(Hash(bytes),expected,StringComparison.OrdinalIgnoreCase); }
        MeshFilter[] verifiedFilters;int[][] verified;
        // The pristine hashes are checked once; later calls (posed or pulled skin) reuse that result while the topology is unchanged.
        internal int[][] Resolve(IReadOnlyList<MeshFilter> filters)
        {
            if(verified!=null&&verifiedFilters.Length==filters.Count&&verifiedFilters.SequenceEqual(filters)&&filters.Select((f,p)=>f.sharedMesh!=null&&f.sharedMesh.vertexCount==verified[p].Length).All(x=>x))return verified;
            if(manifest==null||!Matches(manifest.bytes,manifestSha256))throw new InvalidDataException("Skin source manifest mismatch");
            var doc=JsonUtility.FromJson<Document>(manifest.text);
            if(doc==null||doc.parts==null||idFiles==null||doc.parts.Length!=idFiles.Length||doc.parts.Length!=filters.Count)throw new InvalidDataException("Skin source part count mismatch");
            var records=new Dictionary<string,int>();for(int i=0;i<doc.parts.Length;i++)if(doc.parts[i]==null||string.IsNullOrEmpty(doc.parts[i].part)||records.ContainsKey(doc.parts[i].part))throw new InvalidDataException("Invalid skin source part");else records.Add(doc.parts[i].part,i);
            var result=new int[filters.Count][];var visited=new HashSet<int>();
            var parts=new (Part part,Vector3[] vertices,int[] triangles,byte[] ids,string name)[filters.Count];
            for(int p=0;p<filters.Count;p++)
            {
                var filter=filters[p];if(filter==null||filter.sharedMesh==null||!records.TryGetValue(filter.name,out int index)||!visited.Add(index)||idFiles[index]==null)throw new InvalidDataException("Skin source filter mismatch");
                parts[p]=(doc.parts[index],filter.sharedMesh.vertices,filter.sharedMesh.triangles,idFiles[index].bytes,filter.name);
            }
            // The parts are independent: their hashes and ID reads run in parallel (start-up stage 3); the first failing part is reported as before.
            var failure=new string[parts.Length];
            System.Threading.Tasks.Parallel.For(0,parts.Length,p=>
            {
                var (part,vertices,triangles,bytes,name)=parts[p];
                if(part.vertices!=vertices.Length||part.triangles<0||(long)part.triangles*3!=triangles.Length||(long)vertices.Length*4!=bytes.Length||!Matches(System.Runtime.InteropServices.MemoryMarshal.AsBytes(vertices.AsSpan()),part.unity_vertices_sha256)||!Matches(System.Runtime.InteropServices.MemoryMarshal.AsBytes(triangles.AsSpan()),part.unity_triangles_sha256)||!Matches(bytes,part.ids_sha256)){failure[p]="Skin source mesh or ID mismatch: "+name;return;}
                var ids=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,int>(bytes).ToArray();foreach(int id in ids)if(id<0){failure[p]="Invalid skin source ID";return;}
                result[p]=ids;
            });
            foreach(var message in failure)if(message!=null)throw new InvalidDataException(message);
            verifiedFilters=filters.ToArray();verified=result;
            return result;
        }
    }
}
