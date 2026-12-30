using System;
using System.IO;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace DCL.SoftTissue
{
    // Simulation proxy of one CT organ plus the embedding that carries its full render mesh: each render vertex stores the proxy triangle it
    // projects onto, barycentric coordinates and a signed offset along that triangle's normal. File "DCLSTP01" from OrganProxyBuilder.
    public sealed class OrganProxy : IDisposable
    {
        public string organ,sourceSha256;public float3[] vertices;public int3[] triangles;
        public NativeArray<int> embedTriangle;public NativeArray<float3> embedWeights;   // (u, v, offset)
        public float maximumOffset;
        public static OrganProxy Read(byte[] bytes)
        {
            using var r=new BinaryReader(new MemoryStream(bytes));
            if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(8))!="DCLSTP01")throw new InvalidDataException("Invalid organ proxy signature");
            var p=new OrganProxy{organ=r.ReadString(),sourceSha256=r.ReadString()};int nv=r.ReadInt32(),nt=r.ReadInt32(),ne=r.ReadInt32();p.maximumOffset=r.ReadSingle();
            p.vertices=new float3[nv];for(int i=0;i<nv;i++)p.vertices[i]=new float3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
            p.triangles=new int3[nt];for(int i=0;i<nt;i++)p.triangles[i]=new int3(r.ReadInt32(),r.ReadInt32(),r.ReadInt32());
            p.embedTriangle=new NativeArray<int>(ne,Allocator.Persistent);p.embedWeights=new NativeArray<float3>(ne,Allocator.Persistent);
            for(int i=0;i<ne;i++){p.embedTriangle[i]=r.ReadInt32();p.embedWeights[i]=new float3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());}
            return p;
        }
        public static void Write(BinaryWriter w,string organ,string sourceSha,float3[] v,int3[] t,int[] embedTri,float3[] embedWeights,float maxOffset)
        {
            w.Write(System.Text.Encoding.ASCII.GetBytes("DCLSTP01"));w.Write(organ);w.Write(sourceSha);w.Write(v.Length);w.Write(t.Length);w.Write(embedTri.Length);w.Write(maxOffset);
            foreach(var x in v){w.Write(x.x);w.Write(x.y);w.Write(x.z);}foreach(var x in t){w.Write(x.x);w.Write(x.y);w.Write(x.z);}
            for(int i=0;i<embedTri.Length;i++){w.Write(embedTri[i]);w.Write(embedWeights[i].x);w.Write(embedWeights[i].y);w.Write(embedWeights[i].z);}
        }
        // Render positions from the current proxy particles (slice `first` of the world's particle array).
        public JobHandle Reconstruct(NativeArray<float3> particles,int first,NativeArray<int3> worldTriangles,int triFirst,NativeArray<float3> render,JobHandle dependency=default)
            =>new Embed{particles=particles,first=first,triangles=worldTriangles,triFirst=triFirst,embedTriangle=embedTriangle,embedWeights=embedWeights,render=render}.Schedule(render.Length,512,dependency);
        [BurstCompile(CompileSynchronously=true)] struct Embed:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> particles;[ReadOnly]public NativeArray<int3> triangles;[ReadOnly]public NativeArray<int> embedTriangle;[ReadOnly]public NativeArray<float3> embedWeights;public int first,triFirst;
            [WriteOnly]public NativeArray<float3> render;
            public void Execute(int i)
            {
                var t=triangles[triFirst+embedTriangle[i]];var w=embedWeights[i];var a=particles[t.x];var b=particles[t.y];var c=particles[t.z];
                var n=math.normalizesafe(math.cross(b-a,c-a));render[i]=a+(b-a)*w.x+(c-a)*w.y+n*w.z;
            }
        }
        public void Dispose(){if(embedTriangle.IsCreated)embedTriangle.Dispose();if(embedWeights.IsCreated)embedWeights.Dispose();}
    }
}
