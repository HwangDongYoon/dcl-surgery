using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Surgery
{
    // Visual root translation only. This does not model fibre bending or tissue mechanics.
    public sealed class PatientFibreMotion : MonoBehaviour
    {
        public ComputeShader motion;
        public TextAsset[] roots;
        public string[] rootHashes;
        [StructLayout(LayoutKind.Sequential)] struct Binding
        { public int a,b,c,pad; public Vector4 weights,anchor; }
        MeshFilter[] body;
        Mesh[] meshes;
        int[][] triangles;
        int[] vertexCounts;
        MeshRenderer[] fibres;
        GraphicsBuffer bindingBuffer,deltaBuffer,rotationBuffer,pivotBuffer;int[] dominant;
        ComputeShader ownedMotion;
        MaterialPropertyBlock block;
        readonly Vector4[] layouts=new Vector4[5];
        readonly Matrix4x4[] frames=new Matrix4x4[5];
        static readonly string[] woundFloats={"_Open","_Anatomy","_FieldZ","_MovedWoundEnabled","_NonuniformWound","_AuthoredField","_Prepared"};
        static readonly string[] woundVectors={"_CutLimits","_MovedWoundRange","_ClipA","_ClipB","_FieldExtent","_VentralFade"};
        static readonly string[] woundTextures={"_IncisionMask","_ClosureMask","_MovedWound"};
        Material wound;
        int count,kernel;
        float sourceReach;
        bool failed;
        public int RootCount=>count;
        public GraphicsBuffer Deltas=>deltaBuffer;
        internal GraphicsBuffer Rotations=>rotationBuffer;
        internal GraphicsBuffer Pivots=>pivotBuffer;
        // Incision, closure and prepared-field state of the operative skin, for any coat drawn with DCL/V59SourceFibre (also PatientFibreWoundSync).
        internal static void CopyWound(Material wound,MaterialPropertyBlock block)
        {
            foreach(var property in woundFloats)block.SetFloat(property,wound.GetFloat(property));
            foreach(var property in woundVectors)block.SetVector(property,wound.GetVector(property));
            foreach(var property in woundTextures)block.SetTexture(property,wound.GetTexture(property));
            var clipPoints=wound.GetVectorArray("_ClipPoints");if(clipPoints!=null&&clipPoints.Length>0)block.SetVectorArray("_ClipPoints",clipPoints);
        }
        static void Need(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
        static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
        static string Hash(byte[] data){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
        public void Initialize()
        {
            if(deltaBuffer!=null)return;
            Need(SystemInfo.supportsComputeShaders&&motion!=null,"Fibre motion requires compute support");
            Need(roots!=null&&rootHashes!=null&&roots.Length==3&&rootHashes.Length==3,"Fibre binding groups missing");
            body=GetComponent<PatientVisualBridge>().SurfaceFilters().ToArray();
            Need(body.Length==5,"Fibre surface part count mismatch");
            var ids=GetComponent<SkinSourceMapping>().Resolve(body);
            var lookup=new Dictionary<int,int>();
            var rest=new Dictionary<int,Vector3>();
            triangles=new int[body.Length][];meshes=new Mesh[body.Length];vertexCounts=new int[body.Length];
            for(int p=0;p<body.Length;p++)
            {
                Need(body[p].transform.localToWorldMatrix==transform.localToWorldMatrix,"Fibre binding requires the pinned CT rest frame");
                var pose=GetComponent<PatientPose>();var vertices=pose!=null&&pose.Captured?pose.RestVertices(p):body[p].sharedMesh.vertices;triangles[p]=body[p].sharedMesh.triangles;vertexCounts[p]=vertices.Length;
                for(int v=0;v<ids[p].Length;v++)
                {
                    int id=ids[p][v];
                    if(rest.TryGetValue(id,out var prior))Need(prior.Equals(vertices[v]),"Source seam position mismatch");
                    else{lookup.Add(id,p*0x10000000+v);rest.Add(id,vertices[v]);}
                }
            }
            var bindings=new List<Binding>();var dominantList=new List<int>();
            // Same eight-float32-epsilon reprojection guard used by the source export.
            float extent=Math.Max(1,rest.Values.Max(p=>Math.Max(Math.Abs(p.x),Math.Max(Math.Abs(p.y),Math.Abs(p.z)))));
            float guard=8*(1f/8388608)*extent;
            for(int group=0;group<roots.Length;group++)
            {
                Need(roots[group]!=null&&roots[group].name==new[]{"GoldenHeadAndPinnaCoat680-roots","GoldenRegionalCoat670-roots","OriginalClippedFollicles769-roots"}[group],"Fibre root ordering mismatch");
                Need(roots[group]!=null&&Hash(roots[group].bytes)==rootHashes[group],"Fibre binding hash mismatch");
                using(var reader=new BinaryReader(new MemoryStream(roots[group].bytes)))
                {
                    Need(System.Text.Encoding.ASCII.GetString(reader.ReadBytes(8))=="DCL59RB1","Invalid fibre binding signature");
                    int n=reader.ReadInt32();Need(n>0&&reader.BaseStream.Length==12L+n*36L,"Invalid fibre binding length");
                    var sourceIds=new int[n*3];for(int i=0;i<sourceIds.Length;i++){sourceIds[i]=reader.ReadInt32();Need(lookup.ContainsKey(sourceIds[i]),"Unknown fibre source vertex");}
                    var weights=new Vector3[n];for(int i=0;i<n;i++){weights[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());Need(Finite(weights[i])&&weights[i].x>=0&&weights[i].y>=0&&weights[i].z>=0&&Math.Abs(weights[i].x+weights[i].y+weights[i].z-1)<=guard,"Invalid fibre barycentric weights");}
                    for(int i=0;i<n;i++)
                    {
                        var anchor=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());int a=sourceIds[i*3],b=sourceIds[i*3+1],c=sourceIds[i*3+2];
                        Need(Finite(anchor)&&(rest[a]*weights[i].x+rest[b]*weights[i].y+rest[c]*weights[i].z-anchor).magnitude<=guard,"Fibre anchor mismatch");
                        bindings.Add(new Binding{a=lookup[a],b=lookup[b],c=lookup[c],weights=weights[i],anchor=new Vector4(anchor.x,anchor.y,anchor.z,1)});
                        dominantList.Add(weights[i].x>=weights[i].y&&weights[i].x>=weights[i].z?lookup[a]:weights[i].y>=weights[i].z?lookup[b]:lookup[c]);
                    }
                }
            }
            count=bindings.Count;Need(count==332862,"V59 curve ordering/count mismatch");
            fibres=GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.sharedMaterial!=null&&r.sharedMaterial.shader.name=="DCL/V59SourceFibre").ToArray();Need(fibres.Length>0,"Fibre renderers missing");foreach(var r in fibres)DCL.Surgery.CoatPass.Coat(r);
            wound=GetComponent<PatientVisualBridge>().preparedSkin.GetComponentInChildren<MeshRenderer>(true).sharedMaterial;
            sourceReach=fibres.Max(r=>r.GetComponent<MeshFilter>().sharedMesh.bounds.size.magnitude);
            try
            {
                bindingBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,Marshal.SizeOf<Binding>());bindingBuffer.SetData(bindings);
                deltaBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,16);pivotBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,16);dominant=dominantList.ToArray();
                rotationBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,16);var identity=new Vector4[count];for(int i=0;i<count;i++)identity[i]=new Vector4(0,0,0,1);rotationBuffer.SetData(identity);
                ownedMotion=Instantiate(motion);kernel=ownedMotion.FindKernel("Follow");ownedMotion.SetBuffer(kernel,"_Bindings",bindingBuffer);ownedMotion.SetBuffer(kernel,"_RootDelta",deltaBuffer);ownedMotion.SetBuffer(kernel,"_RootPivot",pivotBuffer);ownedMotion.SetInt("_RootCount",count);
                block=new MaterialPropertyBlock();
                GetComponent<PatientPose>()?.PushRootRotations();
                Step();
            }
            catch{Release();throw;}
        }
        // Source part and vertex of the binding corner with the largest weight; its pose frame turns the whole strand.
        public (int part,int vertex) DominantVertex(int root)=>(dominant[root]>>28,dominant[root]&0x0fffffff);
        // Rotations are in the patient rest frame; the shader works in world space.
        public void SetRootRotations(Quaternion[] rest)
        {
            Need(rotationBuffer!=null&&rest.Length==count,"Fibre rotation count mismatch");
            var world=new Vector4[count];var frame=transform.rotation;var inverse=Quaternion.Inverse(frame);
            for(int i=0;i<count;i++){var q=frame*rest[i]*inverse;world[i]=new Vector4(q.x,q.y,q.z,q.w);}
            rotationBuffer.SetData(world);
        }
        public void Step()
        {
            Need(deltaBuffer!=null,"Fibre motion is not initialized");
            var inputs=new GraphicsBuffer[body.Length];
            try
            {
                for(int p=0;p<body.Length;p++)
                {
                    var mesh=body[p].sharedMesh;Need(mesh!=null,"Missing fibre surface mesh");
                    if(mesh!=meshes[p])
                    {
                        Need(mesh.vertexCount==vertexCounts[p]&&mesh.triangles.SequenceEqual(triangles[p]),"Fibre surface topology changed");
                        Need(mesh.GetVertexAttributeFormat(VertexAttribute.Position)==VertexAttributeFormat.Float32&&mesh.GetVertexAttributeDimension(VertexAttribute.Position)==3,"Unsupported fibre surface position format");
                        mesh.vertexBufferTarget|=GraphicsBuffer.Target.Raw;meshes[p]=mesh;
                    }
                    int stream=mesh.GetVertexAttributeStream(VertexAttribute.Position);
                    inputs[p]=mesh.GetVertexBuffer(stream);layouts[p]=new Vector4(mesh.GetVertexBufferStride(stream),mesh.GetVertexAttributeOffset(VertexAttribute.Position),0,0);frames[p]=body[p].transform.localToWorldMatrix;
                    ownedMotion.SetBuffer(kernel,"_Surface"+p,inputs[p]);
                }
                ownedMotion.SetVectorArray("_Layouts",layouts);ownedMotion.SetMatrixArray("_Frames",frames);ownedMotion.SetMatrix("_RestToWorld",transform.localToWorldMatrix);ownedMotion.Dispatch(kernel,(count+63)/64,1,1);
                foreach(var renderer in fibres)
                {
                    renderer.GetPropertyBlock(block);block.SetBuffer("_RootDelta",deltaBuffer);block.SetBuffer("_RootRotation",rotationBuffer);block.SetBuffer("_RootPivot",pivotBuffer);block.SetFloat("_RootMotionEnabled",1);block.SetInt("_RootCount",count);renderer.SetPropertyBlock(block);
                    if(wound!=null&&wound.HasProperty("_CutLimits")){CopyWound(wound,block);renderer.SetPropertyBlock(block);}
                    // Conservative bounds contain every current body point plus the complete source coat span.
                    var bounds=new Bounds();bool first=true;
                    foreach(var filter in body){var b=filter.sharedMesh.bounds;for(int i=0;i<8;i++){var q=b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));q=renderer.transform.InverseTransformPoint(filter.transform.TransformPoint(q));if(first){bounds=new Bounds(q,Vector3.zero);first=false;}else bounds.Encapsulate(q);}}
                    bounds.Expand(sourceReach*2);renderer.localBounds=bounds;
                }
            }
            finally{foreach(var input in inputs)input?.Dispose();}
        }
        void LateUpdate()
        {
            if(failed)return;
            try{if(deltaBuffer==null)Initialize();else Step();}
            catch(Exception e){failed=true;foreach(var r in GetComponentsInChildren<MeshRenderer>(true))if(r.sharedMaterial!=null&&r.sharedMaterial.shader.name=="DCL/V59SourceFibre")r.enabled=false;Release();Debug.LogError("DCL_FIBRE_MOTION_REJECTED "+e.Message,this);}
        }
        public void Release()
        {
            if(fibres!=null&&block!=null)foreach(var r in fibres)if(r!=null){r.GetPropertyBlock(block);block.SetFloat("_RootMotionEnabled",0);r.SetPropertyBlock(block);r.ResetLocalBounds();}
            deltaBuffer?.Dispose();bindingBuffer?.Dispose();rotationBuffer?.Dispose();pivotBuffer?.Dispose();deltaBuffer=bindingBuffer=rotationBuffer=pivotBuffer=null;
            if(ownedMotion!=null){if(Application.isPlaying)Destroy(ownedMotion);else DestroyImmediate(ownedMotion);}ownedMotion=null;
        }
        void OnDestroy()=>Release();
    }
}
