using System;
using System.Collections.Generic;
using System.IO;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace DCL.Surgery
{
    // Display-only bowel loops (user decision 2026-11-11, option A in docs/ct-splenectomy/design/BOWEL_LOOP_DISPLAY.md): tubes swept along
    // the skeleton of the CT bowel segmentation by tools/ct_splenectomy/bowel_loops.py. The CT bowel mesh stays the contact and judgment
    // surface; its renderer stays enabled for every check but is not drawn. The loops follow a smooth displacement field of the CT bowel
    // (rest = the CT mesh as loaded): CT vertex displacements are binned on a coarse grid and blurred past a tube radius, so a tube moves as a
    // whole instead of its top and bottom following different CT vertices (which crumpled the loops under the spleen bed).
    public sealed class BowelLoopDisplay:IDisposable
    {
        readonly MeshFilter source;readonly Mesh mesh;readonly Vector3[] rest;readonly Vector3[] sourceRest;readonly int[] sourceCell;readonly Vector3 lo;readonly Vector3Int size;
        // The CT vertex bins never change, so the blurred counts and each loop vertex's trilinear weights (already divided by count and total weight) are fixed at load.
        // Per-step work (bin, 3x3 separable blur, apply) runs as Burst jobs on persistent buffers; Mono took ~22 ms per step for the same arithmetic.
        NativeArray<float3> sum,sumScratch;readonly NativeArray<float3> restNative,currentNative,sourceRestNative;NativeArray<float3> sourceNowNative,sourceNextNative;readonly NativeArray<int> cellNative,corner;readonly NativeArray<float> coefficient;
        const float Cell=0.004f;const int BlurPasses=3;
        Mesh lastSource;bool applied;
        public GameObject Host{get;}

        BowelLoopDisplay(MeshFilter bowel,Vector3[] loops,int[] triangles)
        {
            source=bowel;sourceRest=bowel.sharedMesh.vertices;rest=loops;
            var bounds=bowel.sharedMesh.bounds;foreach(var v in loops)bounds.Encapsulate(v);float margin=Cell*(BlurPasses+2);lo=bounds.min-Vector3.one*margin;
            size=Vector3Int.CeilToInt((bounds.max+Vector3.one*margin-lo)/Cell)+Vector3Int.one;int cells=size.x*size.y*size.z;
            sourceCell=new int[sourceRest.Length];for(int i=0;i<sourceRest.Length;i++){var c=Vector3Int.FloorToInt((sourceRest[i]-lo)/Cell);sourceCell[i]=(c.z*size.y+c.y)*size.x+c.x;}
            var count=new float[cells];foreach(int cell in sourceCell)count[cell]+=1;var countScratch=new float[cells];
            for(int pass=0;pass<BlurPasses;pass++)for(int axis=0;axis<3;axis++){Blur(count,countScratch,axis);(count,countScratch)=(countScratch,count);}
            var cornerManaged=new int[loops.Length*8];var weights=new float[loops.Length*8];
            for(int v=0;v<loops.Length;v++)
            {
                var f=(loops[v]-lo)/Cell-Vector3.one*0.5f;var b=Vector3Int.FloorToInt(f);var t=f-(Vector3)b;float weight=0;
                for(int k=0;k<8;k++){int dx=k&1,dy=k>>1&1,dz=k>>2;int x=Mathf.Clamp(b.x+dx,0,size.x-1),y=Mathf.Clamp(b.y+dy,0,size.y-1),z=Mathf.Clamp(b.z+dz,0,size.z-1),i=(z*size.y+y)*size.x+x;
                    float w=(dx==0?1-t.x:t.x)*(dy==0?1-t.y:t.y)*(dz==0?1-t.z:t.z);cornerManaged[v*8+k]=i;weights[v*8+k]=count[i]>0?w/count[i]:0;if(count[i]>0)weight+=w;}
                for(int k=0;k<8;k++)weights[v*8+k]=weight>0?weights[v*8+k]/weight:0; // zero displacement where no CT vertex reached
            }
            sum=new NativeArray<float3>(cells,Allocator.Persistent);sumScratch=new NativeArray<float3>(cells,Allocator.Persistent);sourceNowNative=new NativeArray<float3>(sourceRest.Length,Allocator.Persistent);sourceNextNative=new NativeArray<float3>(sourceRest.Length,Allocator.Persistent);sourceRestNative=new NativeArray<float3>(sourceRest.Length,Allocator.Persistent);for(int i=0;i<sourceRest.Length;i++)sourceRestNative[i]=sourceRest[i];
            cellNative=new NativeArray<int>(sourceCell,Allocator.Persistent);corner=new NativeArray<int>(cornerManaged,Allocator.Persistent);coefficient=new NativeArray<float>(weights,Allocator.Persistent);
            restNative=new NativeArray<float3>(loops.Length,Allocator.Persistent);for(int i=0;i<loops.Length;i++)restNative[i]=loops[i];currentNative=new NativeArray<float3>(restNative,Allocator.Persistent);
            Host=new GameObject("Display bowel loops (CT skeleton tubes)");Host.transform.SetParent(bowel.transform,false);
            mesh=new Mesh{name="Display bowel loops",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.MarkDynamic();mesh.vertices=loops;mesh.triangles=triangles;mesh.SetUVs(0,loops);/* rest place, for the fine surface (CloseDetail.hlsl) */mesh.RecalculateNormals();mesh.RecalculateBounds();
            Host.AddComponent<MeshFilter>().sharedMesh=mesh;Host.AddComponent<MeshRenderer>().sharedMaterial=bowel.GetComponent<MeshRenderer>().sharedMaterial;
            bowel.GetComponent<MeshRenderer>().forceRenderingOff=true;
        }

        // Null when the derived asset is absent, so a build without it keeps drawing the CT bowel.
        public static BowelLoopDisplay TryCreate(MeshFilter bowel,System.Func<Vector3,Vector3> fit)
        {
            var asset=Resources.Load<TextAsset>("DerivedDisplay/bowel_loops");if(asset==null||bowel==null||bowel.sharedMesh==null)return null;
            using var r=new BinaryReader(new MemoryStream(asset.bytes));int nv=r.ReadInt32(),ni=r.ReadInt32();
            if(nv<=0||ni<=0||ni%3!=0||asset.bytes.Length!=8L+nv*12L+ni*4L)throw new InvalidDataException("Bowel loop mesh dimensions");
            var v=new Vector3[nv];StartupCache.ReadInto(r,v);for(int i=0;i<nv;i++){v[i]=fit(v[i]); /* baked unfitted, like the CT meshes */if(!float.IsFinite(v[i].x)||!float.IsFinite(v[i].y)||!float.IsFinite(v[i].z))throw new InvalidDataException("Bowel loop vertex");}
            var t=new int[ni];StartupCache.ReadInto(r,t);for(int i=0;i<ni;i++){if(t[i]<0||t[i]>=nv)throw new InvalidDataException("Bowel loop index");}SurgeryProfile.OrganWinding(t);
            return new BowelLoopDisplay(bowel,v,t);
        }

        // Re-apply the CT displacement when the displayed CT bowel mesh changed (swap or motion); cheap no-op otherwise. A moving bowel only
        // gets new vertices when an organ step is committed, so equal vertices keep the loops as they are.
        public void Sync(bool moving,bool force=false)
        {
            var m=source.sharedMesh;if(m==null||(!moving&&m==lastSource))return;lastSource=m;if(m.vertexCount!=sourceRest.Length)return;
            using(var data=Mesh.AcquireReadOnlyMeshData(m))data[0].GetVertices(sourceNextNative.Reinterpret<Vector3>());
            using(var same=new NativeArray<bool>(1,Allocator.TempJob)){new SameJob{a=sourceNextNative,b=sourceNowNative,same=same}.Run();if(applied&&same[0]&&!force)return;}
            applied=true;(sourceNowNative,sourceNextNative)=(sourceNextNative,sourceNowNative);
            new BinJob{cell=cellNative,now=sourceNowNative,rest=sourceRestNative,sum=sum}.Run();
            for(int pass=0;pass<BlurPasses;pass++)for(int axis=0;axis<3;axis++){new BlurJob{from=sum,to=sumScratch,sx=size.x,sy=size.y,sz=size.z,axis=axis}.Schedule(sum.Length,1024).Complete();(sum,sumScratch)=(sumScratch,sum);}
            new ApplyJob{rest=restNative,sum=sum,corner=corner,coefficient=coefficient,current=currentNative}.Schedule(currentNative.Length,1024).Complete();
            mesh.SetVertices(currentNative);mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
        public void Dispose(){foreach(var a in new[]{sum,sumScratch,restNative,currentNative,sourceRestNative,sourceNowNative,sourceNextNative})if(a.IsCreated)a.Dispose();if(cellNative.IsCreated)cellNative.Dispose();if(corner.IsCreated)corner.Dispose();if(coefficient.IsCreated)coefficient.Dispose();}
        internal float MaximumOffsetForTest{get{float max=0;for(int i=0;i<rest.Length;i++)max=Mathf.Max(max,math.length(currentNative[i]-(float3)rest[i]));return max;}}
        // The drawn loops must equal a full refresh from the CT bowel mesh as it is now.
        internal bool DrawnMatchesSourceForTest(){var drawn=mesh.vertices;var normals=mesh.normals;Sync(true,true);var now=mesh.vertices;var nowNormals=mesh.normals;for(int i=0;i<now.Length;i++)if(!drawn[i].Equals(now[i])||!normals[i].Equals(nowNormals[i]))return false;return true;}
        internal bool SourceHidden=>source.GetComponent<MeshRenderer>().enabled&&source.GetComponent<MeshRenderer>().forceRenderingOff;

        [BurstCompile]struct SameJob:IJob
        {
            [ReadOnly]public NativeArray<float3> a,b;public NativeArray<bool> same;
            public void Execute(){same[0]=false;for(int i=0;i<a.Length;i++)if(math.any(a[i]!=b[i]))return;same[0]=true;}
        }
        [BurstCompile]struct BinJob:IJob
        {
            [ReadOnly]public NativeArray<int> cell;[ReadOnly]public NativeArray<float3> now,rest;public NativeArray<float3> sum;
            public void Execute(){for(int i=0;i<sum.Length;i++)sum[i]=0;for(int i=0;i<cell.Length;i++)sum[cell[i]]+=now[i]-rest[i];}
        }
        // Separable 3-cell box blur along one axis (from -> to); every output cell is independent, so cells run in parallel.
        [BurstCompile]struct BlurJob:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> from;[WriteOnly]public NativeArray<float3> to;public int sx,sy,sz,axis;
            public void Execute(int i){int stride=axis==0?1:axis==1?sx:sx*sy,n=axis==0?sx:axis==1?sy:sz,k=axis==0?i%sx:axis==1?i/sx%sy:i/(sx*sy);var v=from[i];if(k>0)v+=from[i-stride];if(k<n-1)v+=from[i+stride];to[i]=v;}
        }
        [BurstCompile]struct ApplyJob:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> rest,sum;[ReadOnly]public NativeArray<int> corner;[ReadOnly]public NativeArray<float> coefficient;[WriteOnly]public NativeArray<float3> current;
            public void Execute(int v){float3 d=0;int o=v*8;for(int k=0;k<8;k++)d+=sum[corner[o+k]]*coefficient[o+k];current[v]=rest[v]+d;}
        }
        // Load-time blur of the bin counts (same kernel as BlurJob).
        void Blur(float[] from,float[] to,int axis)
        {
            int sx=size.x,sy=size.y,sz=size.z,stride=axis==0?1:axis==1?sx:sx*sy,n=axis==0?sx:axis==1?sy:sz;
            for(int z=0;z<sz;z++)for(int y=0;y<sy;y++){int row=(z*sy+y)*sx;for(int x=0;x<sx;x++){int i=row+x,k=axis==0?x:axis==1?y:z;var v=from[i];if(k>0)v+=from[i-stride];if(k<n-1)v+=from[i+stride];to[i]=v;}}
        }
    }
}
