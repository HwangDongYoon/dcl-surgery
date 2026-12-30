using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Rendering
{
    // Issue #236: once the drape is finished, coat strands V59Fibre hides whole (under or close to the drape, or clipped away in the prepared field) are dropped from the
    // draw (DrapeFibreCull.compute), so the picture does not change. Each coat renderer draws submesh 0, pointed at the strands left (submesh 1).
    // Any change of the drape, the clipped field or the stage restores the full coat in the same frame; -surgeryCoatCullOff disables it. Coats with root motion
    // stay whole: their roots move. Strands cast no shadow (V59Fibre has no ShadowCaster pass), so only the colour pass is left to cull.
    [DisallowMultipleComponent]
    public sealed class DrapeFibreCull:MonoBehaviour
    {
        const float Margin_m=0.05f; // strand segment, ribbon width and breathing, all under 0.02 m
        const int FirstStage=5; // stage 4 moves the drapes every gesture
        DrapeFibreSupport support;Renderer[] cloth;ComputeShader classify;int kernel;
        MeshRenderer[] fibres;Mesh[] meshes;NativeArray<int>[] full;SubMeshDescriptor[] whole;bool culled;int pending,generation,signature,stable;
        readonly List<GraphicsBuffer> outputs=new List<GraphicsBuffer>();NativeArray<uint>[] results;
        public void Configure(DrapeFibreSupport support,Renderer[] drapes)
        {
            if(!support||drapes==null)throw new ArgumentException("Invalid drape fibre cull");
            if(!support.enabled||Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCoatCullOff")>=0||!SystemInfo.supportsComputeShaders){enabled=false;return;}
            classify=Resources.Load<ComputeShader>("DrapeFibre/DrapeFibreCull");if(!classify)throw new InvalidOperationException("Drape fibre cull shader missing");
            kernel=classify.FindKernel("Classify");this.support=support;cloth=(Renderer[])drapes.Clone();
        }
        void LateUpdate()
        {
            if(!support)return;if(Fibres().Length==0){enabled=false;return;}
            int now=Signature();bool allowed=support.Covering&&DCL.Surgery.SurgerySession.Instance&&DCL.Surgery.SurgerySession.Instance.StageIndex>=FirstStage;
            if(now!=signature||!allowed){signature=now;stable=0;generation++;Release();if(culled)Restore();return;}
            if(work!=null){if(Array.TrueForAll(work,w=>w==null||w.handle.IsCompleted))Apply();return;}
            if(culled||pending>0||++stable<2)return;
            Classify();
        }
        static readonly string[] fieldFloats={"_FieldZ","_AuthoredField","_Prepared"},fieldVectors={"_ClipA","_ClipB","_FieldExtent","_VentralFade"}; // CoatField.hlsl
        MaterialPropertyBlock state;
        MeshRenderer[] Fibres()
        {
            if(fibres!=null)return fibres;state=new MaterialPropertyBlock();
            fibres=Array.FindAll(GetComponentsInChildren<MeshRenderer>(true),r=>r.sharedMaterial&&r.sharedMaterial.shader.name=="DCL/V59SourceFibre");
            meshes=Array.ConvertAll(fibres,r=>r.GetComponent<MeshFilter>().sharedMesh);results=new NativeArray<uint>[fibres.Length];full=new NativeArray<int>[fibres.Length];whole=new SubMeshDescriptor[fibres.Length];
            foreach(var mesh in meshes)mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;
            return fibres;
        }
        int Signature()
        {
            var hash=new HashCode();
            fibres[0].GetPropertyBlock(state);foreach(var f in fieldFloats)hash.Add(state.GetFloat(f));foreach(var v in fieldVectors)hash.Add(state.GetVector(v));hash.Add(Shader.GetGlobalMatrix("_DCLPatientShift"));
            foreach(var r in cloth){bool on=r&&r.enabled&&r.gameObject.activeInHierarchy;hash.Add(on);if(on)hash.Add(r.bounds);}
            return hash.ToHashCode();
        }
        void Classify()
        {
            support.Refresh();
            var sync=GetComponent<DCL.Surgery.PatientFibreWoundSync>();var rest=sync?sync.RootPoints:null;var block=new MaterialPropertyBlock();int id=++generation;
            classify.SetTexture(kernel,"_DrapeFibreMap",support.Map);classify.SetVector("_DrapeFibreRect",support.Rect);classify.SetFloat("_DrapeFibreEnabled",1);foreach(var f in new[]{"_DrapeFibreGap","_DrapeFibreReach"})classify.SetFloat(f,Shader.GetGlobalFloat(f));
            classify.SetVector("_DCLClipEdge",Shader.GetGlobalVector("_DCLClipEdge"));classify.SetMatrix("_PatientShift",Shader.GetGlobalMatrix("_DCLPatientShift"));classify.SetInt("_HeightSize",support.Map.width);classify.SetVector("_HeightRect",support.Rect);
            for(int i=0;i<fibres.Length;i++)
            {
                var mesh=meshes[i];fibres[i].GetPropertyBlock(block);
                if(rest==null||block.GetFloat("_RootMotionEnabled")>0.5f||mesh.subMeshCount!=1||mesh.GetVertexAttributeStream(VertexAttribute.TexCoord1)!=0||mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord1)!=VertexAttributeFormat.Float32)
                {results[i]=default;continue;} // left whole
                var vertices=mesh.GetVertexBuffer(0);var output=new GraphicsBuffer(GraphicsBuffer.Target.Structured,mesh.vertexCount,4);outputs.Add(output);
                classify.SetBuffer(kernel,"_Vertices",vertices);classify.SetBuffer(kernel,"_Hidden",output);classify.SetBuffer(kernel,"_RootPivot",rest);
                classify.SetInt("_Stride",mesh.GetVertexBufferStride(0));classify.SetInt("_RootOffset",mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord1));
                foreach(var f in fieldFloats)classify.SetFloat(f,block.GetFloat(f));foreach(var v in fieldVectors)classify.SetVector(v,block.GetVector(v));if(block.GetVectorArray("_ClipPoints") is {} points)classify.SetVectorArray("_ClipPoints",points);
                classify.SetInt("_PositionOffset",mesh.GetVertexAttributeOffset(VertexAttribute.Position));
                classify.SetInt("_VertexCount",mesh.vertexCount);classify.SetInt("_RootCount",sync.roots.Length);classify.SetMatrix("_LocalToWorld",fibres[i].localToWorldMatrix);
                classify.Dispatch(kernel,(mesh.vertexCount+63)/64,1,1);vertices.Dispose();
                int index=i;pending++;
                AsyncGPUReadback.Request(output,request=>{
                    if(id!=generation)return;pending--;
                    if(request.hasError){generation++;Release();enabled=false;Debug.LogWarning("DCL_COAT_CULL readback failed; coat left whole");return;}
                    results[index]=new NativeArray<uint>(request.GetData<uint>(),Allocator.Persistent);if(pending==0)Begin();});
            }
            if(pending==0){Release();culled=true;} // nothing to drop; wait for the next change
        }
        void Point(int i,SubMeshDescriptor range){range.bounds=whole[i].bounds;meshes[i].SetSubMesh(0,range,MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices);}
        // One coat mesh: the indices of the strands left, and world boxes round them by slices along the body. What is left is mostly head and paws, so one
        // box would span the covered trunk. As a job, because on the main thread up to 3.8 million triangles held a stage change up (DSL-582, 20 to 37 ms).
        const int Slices=16;
        [BurstCompile] struct Keep:IJob
        {
            [ReadOnly]public NativeArray<int> source;[ReadOnly]public NativeArray<uint> hidden;[ReadOnly]public NativeArray<float> vertices;
            public int stride,offset;public float4x4 toWorld;public float from,length;
            public NativeArray<int> kept,count;public NativeArray<float3> low,high; // empty slice: low above high
            public void Execute()
            {
                int n=0;for(int s=0;s<Slices;s++){low[s]=float.MaxValue;high[s]=float.MinValue;}
                for(int t=0;t+2<source.Length;t+=3)
                {
                    int a=source[t],b=source[t+1],c=source[t+2];if((hidden[a]&hidden[b]&hidden[c])!=0)continue;
                    kept[n++]=a;kept[n++]=b;kept[n++]=c;
                    int k=a*stride+offset;var p=math.transform(toWorld,new float3(vertices[k],vertices[k+1],vertices[k+2])); // each strand point starts a triangle
                    int s=math.clamp((int)((p.z-from)/length*Slices),0,Slices-1);low[s]=math.min(low[s],p);high[s]=math.max(high[s],p);
                }
                count[0]=n;
            }
        }
        sealed class Work{public Keep job;public JobHandle handle;public Mesh.MeshDataArray data;public bool read;public void Dispose(){handle.Complete();if(!read)data.Dispose();job.kept.Dispose();job.count.Dispose();job.low.Dispose();job.high.Dispose();}}
        Work[] work;
        void Begin()
        {
            work=new Work[fibres.Length];
            for(int i=0;i<fibres.Length;i++)
            {
                if(!results[i].IsCreated)continue;
                if(!full[i].IsCreated)full[i]=new NativeArray<int>(meshes[i].GetIndices(0),Allocator.Persistent);
                var data=Mesh.AcquireReadOnlyMeshData(meshes[i]);var mesh=data[0];var body=fibres[i].bounds;
                var w=work[i]=new Work{data=data,job=new Keep{source=full[i],hidden=results[i],vertices=mesh.GetVertexData<float>(0),stride=mesh.GetVertexBufferStride(0)/4,offset=mesh.GetVertexAttributeOffset(VertexAttribute.Position)/4,
                    toWorld=fibres[i].localToWorldMatrix,from=body.min.z,length=body.size.z,kept=new NativeArray<int>(full[i].Length,Allocator.Persistent,NativeArrayOptions.UninitializedMemory),count=new NativeArray<int>(1,Allocator.Persistent),
                    low=new NativeArray<float3>(Slices,Allocator.Persistent),high=new NativeArray<float3>(Slices,Allocator.Persistent)}};
                w.handle=w.job.Schedule();
            }
            JobHandle.ScheduleBatchedJobs();
        }
        void Apply()
        {
            long drawn=0,total=0;var clock=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<fibres.Length;i++)
            {
                var w=work[i];if(w==null)continue;w.handle.Complete();int n=w.job.count[0];
                var boxes=new List<Bounds>();for(int s=0;s<Slices;s++)if(w.job.low[s].x<=w.job.high[s].x){var box=new Bounds();box.SetMinMax(w.job.low[s],w.job.high[s]);box.Expand(Margin_m);boxes.Add(box);}
                w.data.Dispose();w.read=true;
                whole[i]=meshes[i].GetSubMesh(0);
                if(n==0){var none=whole[i];none.indexCount=0;Point(i,none);} // the usual case under the full drape: nothing to send to the graphics card
                else{meshes[i].subMeshCount=2;meshes[i].SetIndices(w.job.kept,0,n,MeshTopology.Triangles,1,false);Point(i,meshes[i].GetSubMesh(1));}
                DCL.Surgery.CoatPass.Coat(fibres[i],boxes.ToArray());drawn+=n;total+=full[i].Length;
            }
            culled=true;Release();
            Debug.Log("DCL_COAT_CULL colour="+drawn/3+" of "+total/3+" coat triangles applyMs="+clock.Elapsed.TotalMilliseconds.ToString("F1")+" frame="+Time.frameCount);
        }
        void Restore()
        {
            for(int i=0;i<fibres.Length;i++)if(meshes[i]&&whole[i].indexCount>0){Point(i,whole[i]);if(meshes[i].subMeshCount==2)meshes[i].subMeshCount=1;whole[i]=default;DCL.Surgery.CoatPass.Coat(fibres[i]);}
            culled=false;Debug.Log("DCL_COAT_CULL restored frame="+Time.frameCount);
        }
        void Release()
        {
            foreach(var b in outputs)b.Release();outputs.Clear();pending=0;if(work!=null)foreach(var w in work)w?.Dispose();work=null;
            if(results!=null)for(int i=0;i<results.Length;i++)if(results[i].IsCreated)results[i].Dispose();
        }
        void OnDestroy(){generation++;Release();if(culled)Restore();if(full!=null)foreach(var f in full)if(f.IsCreated)f.Dispose();}
    }
}
