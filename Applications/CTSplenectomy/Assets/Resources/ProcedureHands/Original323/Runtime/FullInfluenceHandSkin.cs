using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
namespace VetLabXR.Redesign.Spatial
{
 // Unity skins the original renderer on the GPU with every original influence (SkinWeights.Unlimited).
 // Contact, HUD projection and seam audits read a Burst full-influence skin of the same pose: local positions
 // on the output clone mesh, world positions in WorldVertex. The job is checked once against the former
 // double-precision reference skin.
 public sealed class FullInfluenceHandSkin : MonoBehaviour
 {
  [SerializeField] private SkinnedMeshRenderer source;
  [SerializeField] private SourceMetricFkRig driver;
  private Mesh mesh;private GameObject rendered;private bool initialized,verified;
  private Vector3[] rest,output;private byte[] counts;private BoneWeight1[] weights;private int[] starts;
  private NativeArray<float3> restNative,local;private NativeArray<int> startsNative,boneIndices,nonFinite;
  private NativeArray<float> boneWeights;private NativeArray<float4x4> deformNative;
  private int parallelChunks=1;
  public const float BakeToleranceMetres=1e-5f;
  public void SetParallelChunks(int value){if(value<1||value>32)throw new ArgumentOutOfRangeException(nameof(value));parallelChunks=value;}
  public Mesh OutputMesh=>mesh;
  public Transform OutputTransform=>rendered==null?null:rendered.transform;
  // Last evaluated local vertices, the array uploaded to OutputMesh. Read only: callers must not write to it.
  public Vector3[] OutputVertices=>output;
  public Renderer SurfaceRenderer=>source;
  public int VertexCount=>rest==null?0:rest.Length;
  // Skinned positions from the last Evaluate; world positions use the output transform as it is now, as the clone mesh did.
  public Matrix4x4 LocalToWorld=>rendered.transform.localToWorldMatrix;
  public Vector3 LocalVertex(int index){if(mesh==null||index<0||index>=local.Length)throw new ArgumentOutOfRangeException(nameof(index));return local[index];}
  public Vector3 WorldVertex(int index)=>LocalToWorld.MultiplyPoint3x4(LocalVertex(index));
  // One vertex at the pose the rig last evaluated, without skinning the whole surface; the output mesh keeps its last pose.
  public Vector3 PosedWorldVertex(int index)
  {
   if(mesh==null||index<0||index>=rest.Length)throw new ArgumentOutOfRangeException(nameof(index));
   posedBind??=source.sharedMesh.bindposes;posedBones??=source.bones;var point=rest[index];var sum=Vector3.zero;
   for(int j=starts[index];j<starts[index+1];j++)sum+=weights[j].weight*posedBones[weights[j].boneIndex].localToWorldMatrix.MultiplyPoint3x4(posedBind[weights[j].boneIndex].MultiplyPoint3x4(point));
   return sum;
  }
  private Matrix4x4[] posedBind;private Transform[] posedBones;
  public void CopyWorldVertices(Vector3[] target){if(mesh==null||target==null||target.Length!=local.Length)throw new ArgumentException("Exact original surface vertex correspondence required.");var m=LocalToWorld;for(int i=0;i<target.Length;i++)target[i]=m.MultiplyPoint3x4(local[i]);}
  public static double EvaluateMs;public static int Evaluations,SkippedEvaluations;
  // Deform matrices of the last uploaded skin: an unchanged set means the same local vertices, so the job and upload are skipped (same pose fed several times per frame).
  private float4x4[] lastDeform;
  // ponytail: fixed 1e-6 bound (unitless rotation terms, metres for translation) absorbs float round-off of a rigid hand move at rest; local vertices then differ by about 1e-6 m. Make it a registry value if contact audits need tighter.
  const float DeformTolerance=1e-6f;
  // -surgeryHideHands: keep the renderer enabled for the surface checks but draw nothing (fill-rate diagnosis).
  public static bool RenderHidden;
  public void Configure(SkinnedMeshRenderer skin,SourceMetricFkRig rig)
  {
   if(source!=null||mesh!=null)throw new InvalidOperationException("Full influence skin already initialized.");
   source=skin;driver=rig;Initialize();Evaluate();
  }
  private void OnEnable(){if(source!=null){if(mesh==null)Initialize();source.enabled=true;source.forceRenderingOff=RenderHidden;rendered.SetActive(true);Evaluate();}}
  private void Initialize()
  {
   if(source==null||driver==null||source.sharedMesh==null)throw new InvalidOperationException("Pinned source mesh and metric driver required.");
   rest=source.sharedMesh.vertices;
   if(source.sharedMesh.normals.Length!=rest.Length)throw new InvalidOperationException("Original complete normals required.");
   using(var values=source.sharedMesh.GetBonesPerVertex())counts=values.ToArray();
   using(var values=source.sharedMesh.GetAllBoneWeights())weights=values.ToArray();
   if(counts.Length!=rest.Length)throw new InvalidOperationException("Exact original vertex/influence inventory required.");
   starts=new int[counts.Length+1];for(int i=0;i<counts.Length;i++)starts[i+1]=checked(starts[i]+counts[i]);
   if(starts[starts.Length-1]!=weights.Length)throw new InvalidOperationException("Original influence stream not consumed exactly.");
   int boneCount=source.bones.Length;
   if(source.sharedMesh.bindposes.Length!=boneCount)throw new InvalidOperationException("Exact original bone/bind inventory required.");
   foreach(var weight in weights)if(weight.boneIndex<0||weight.boneIndex>=boneCount||weight.weight<=0||float.IsNaN(weight.weight)||float.IsInfinity(weight.weight))throw new InvalidOperationException("Every finite positive assigned original influence required.");
   restNative=new NativeArray<float3>(rest.Length,Allocator.Persistent);for(int i=0;i<rest.Length;i++)restNative[i]=rest[i];
   local=new NativeArray<float3>(rest.Length,Allocator.Persistent);output=new Vector3[rest.Length];
   startsNative=new NativeArray<int>(starts,Allocator.Persistent);nonFinite=new NativeArray<int>(1,Allocator.Persistent);
   boneIndices=new NativeArray<int>(weights.Length,Allocator.Persistent);boneWeights=new NativeArray<float>(weights.Length,Allocator.Persistent);
   for(int i=0;i<weights.Length;i++){boneIndices[i]=weights[i].boneIndex;boneWeights[i]=weights[i].weight;}
   deformNative=new NativeArray<float4x4>(boneCount,Allocator.Persistent);
   QualitySettings.skinWeights=SkinWeights.Unlimited;source.quality=SkinQuality.Auto;
   // ponytail: fixed generous bounds instead of per-frame bounds skinning; tighten if culling ever matters.
   source.updateWhenOffscreen=false;var restBounds=source.sharedMesh.bounds;source.localBounds=new Bounds(restBounds.center,restBounds.size+Vector3.one*2);
   initialized=true;source.enabled=true;source.forceRenderingOff=RenderHidden;
   rendered=new GameObject("Original hand full-influence mesh");rendered.transform.SetParent(source.transform,false);
   mesh=Instantiate(source.sharedMesh);mesh.name+=" full-influence runtime clone";mesh.MarkDynamic();
   rendered.AddComponent<MeshFilter>().sharedMesh=mesh;
   var clone=rendered.AddComponent<MeshRenderer>();clone.sharedMaterials=source.sharedMaterials;clone.enabled=false;
  }
  public void Evaluate()
  {
   if(mesh==null){Initialize();lastDeform=null;}
   long started=System.Diagnostics.Stopwatch.GetTimestamp();
   driver.Evaluate();
   var bind=source.sharedMesh.bindposes;var bones=source.bones;
   if(bind.Length!=bones.Length||bones.Length!=deformNative.Length)throw new InvalidOperationException("Exact original bone/bind inventory required.");
   var inverse=rendered.transform.worldToLocalMatrix;
   for(int i=0;i<bones.Length;i++)deformNative[i]=inverse*bones[i].localToWorldMatrix*bind[i];
   bool same=lastDeform!=null&&lastDeform.Length==bones.Length;
   for(int i=0;same&&i<bones.Length;i++)same=math.cmax(math.abs(deformNative[i].c0-lastDeform[i].c0))<=DeformTolerance&&math.cmax(math.abs(deformNative[i].c1-lastDeform[i].c1))<=DeformTolerance&&math.cmax(math.abs(deformNative[i].c2-lastDeform[i].c2))<=DeformTolerance&&math.cmax(math.abs(deformNative[i].c3-lastDeform[i].c3))<=DeformTolerance;
   if(same){SkippedEvaluations++;EvaluateMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;return;}
   nonFinite[0]=0;
   new SkinJob{rest=restNative,starts=startsNative,boneIndices=boneIndices,boneWeights=boneWeights,deform=deformNative,local=local,nonFinite=nonFinite}.Schedule(rest.Length,256).Complete();
   if(nonFinite[0]!=0)throw new InvalidOperationException("Finite rendered vertex required.");
   local.Reinterpret<Vector3>().CopyTo(output);mesh.SetVertices(output);mesh.RecalculateBounds();
   if(lastDeform==null||lastDeform.Length!=bones.Length)lastDeform=new float4x4[bones.Length];
   for(int i=0;i<bones.Length;i++)lastDeform[i]=deformNative[i];
   if(!verified){Verify();verified=true;}
   EvaluateMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency;Evaluations++;
  }
  [BurstCompile]
  private struct SkinJob:IJobParallelFor
  {
   [ReadOnly]public NativeArray<float3> rest;[ReadOnly]public NativeArray<int> starts,boneIndices;[ReadOnly]public NativeArray<float> boneWeights;[ReadOnly]public NativeArray<float4x4> deform;
   [WriteOnly]public NativeArray<float3> local;
   [NativeDisableParallelForRestriction]public NativeArray<int> nonFinite;
   public void Execute(int vertex)
   {
    var point=new float4(rest[vertex],1);float3 sum=0;
    for(int j=starts[vertex];j<starts[vertex+1];j++)sum+=boneWeights[j]*math.mul(deform[boneIndices[j]],point).xyz;
    local[vertex]=sum;
    if(math.any(!math.isfinite(sum)))nonFinite[0]=1;
   }
  }
  // One-time check that the Burst skin keeps all nine-influence vertices: the reference skin is the former per-frame path.
  private void Verify()
  {
   var bind=source.sharedMesh.bindposes;var bones=source.bones;var baked=mesh.vertices;
   if(baked.Length!=rest.Length)throw new InvalidOperationException("Exact original surface vertex correspondence required.");
   var inverse=Matrix(rendered.transform.worldToLocalMatrix);var deform=new double[bones.Length][];
   for(int i=0;i<bones.Length;i++)deform[i]=Multiply(Multiply(inverse,Matrix(bones[i].localToWorldMatrix)),Matrix(bind[i]));
   var worst=new double[parallelChunks];
   void EvaluateRange(int chunk,int first,int last)
   {
    int offset=starts[first];
    for(int vertex=first;vertex<last;vertex++)
    {
     double px=0,py=0,pz=0;var point=rest[vertex];
     for(int j=0;j<counts[vertex];j++)
     {
      var weight=weights[offset++];var a=deform[weight.boneIndex];double w=weight.weight;
      px+=w*(a[0]*point.x+a[1]*point.y+a[2]*point.z+a[3]);py+=w*(a[4]*point.x+a[5]*point.y+a[6]*point.z+a[7]);pz+=w*(a[8]*point.x+a[9]*point.y+a[10]*point.z+a[11]);
     }
     var b=baked[vertex];double d=Math.Sqrt((px-b.x)*(px-b.x)+(py-b.y)*(py-b.y)+(pz-b.z)*(pz-b.z));
     if(double.IsNaN(d))throw new InvalidOperationException("Finite baked vertex required.");
     worst[chunk]=Math.Max(worst[chunk],d);
    }
   }
   int chunks=parallelChunks;
   if(chunks==1)EvaluateRange(0,0,rest.Length);
   else System.Threading.Tasks.Parallel.For(0,chunks,chunk=>{int first=(int)((long)rest.Length*chunk/chunks),last=(int)((long)rest.Length*(chunk+1)/chunks);EvaluateRange(chunk,first,last);});
   double maximum=0;foreach(double value in worst)maximum=Math.Max(maximum,value);
   if(maximum>BakeToleranceMetres)throw new InvalidOperationException("Burst skin deviates from the full-influence reference by "+maximum.ToString("R")+" m.");
  }
  private void LateUpdate(){if(mesh!=null)Evaluate();}
  private void OnDisable(){if(initialized&&source!=null)source.enabled=false;if(rendered!=null)rendered.SetActive(false);}
  private void OnDestroy()
  {
   OnDisable();if(rendered!=null){if(Application.isPlaying)Destroy(rendered);else DestroyImmediate(rendered);}if(mesh!=null){if(Application.isPlaying)Destroy(mesh);else DestroyImmediate(mesh);}
   if(restNative.IsCreated)restNative.Dispose();if(local.IsCreated)local.Dispose();if(startsNative.IsCreated)startsNative.Dispose();
   if(boneIndices.IsCreated)boneIndices.Dispose();if(boneWeights.IsCreated)boneWeights.Dispose();if(deformNative.IsCreated)deformNative.Dispose();if(nonFinite.IsCreated)nonFinite.Dispose();
  }
  private static double[] Matrix(Matrix4x4 matrix){var result=new double[16];for(int r=0;r<4;r++)for(int c=0;c<4;c++)result[r*4+c]=matrix[r,c];return result;}
  private static double[] Multiply(double[] a,double[] b){var result=new double[16];for(int r=0;r<4;r++)for(int c=0;c<4;c++)for(int k=0;k<4;k++)result[r*4+c]+=a[r*4+k]*b[k*4+c];return result;}
 }
}
