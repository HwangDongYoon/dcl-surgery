using System;
using UnityEngine;
namespace VetLabXR.Redesign.Spatial
{
 [Serializable]public sealed class MetricContactPackageBinding{public int schema,sourceFrame;public string reviewStatus,sourceSha256,sourceWitnessSha256,fixtureSha256,unit,coordinateSystem,limits;public MetricContactHandBinding[] hands;}
 [Serializable]public sealed class MetricContactHandBinding{public string renderer;public MetricContactVertexBinding[] candidates;}
 [Serializable]public sealed class MetricContactVertexBinding{public string digit,distalBone;public int sourceVertexIndex,unityVertexIndex;public int[] unityVertexAliases;public Vector3 source1UnityWorldPosition;public float sourceDistanceToBoneTailMetres;}
 public sealed class MetricHandContact
 {
  private readonly MetricHandPoseInput input;private readonly int thumb,index;
  public MetricHandContact(FullInfluenceHandSkin skin,Mesh sourceMesh,MetricFingerHandBinding fingers,MetricContactHandBinding binding)
  {
   if(binding==null||skin==null||binding.renderer!=skin.name||binding.candidates==null||binding.candidates.Length!=2)throw new ArgumentException("Exact two original contact vertex bindings required.");
   bool hasThumb=false,hasIndex=false;
   foreach(var candidate in binding.candidates)
   {
    if(candidate==null||candidate.unityVertexIndex<0||sourceMesh==null||candidate.unityVertexIndex>=sourceMesh.vertexCount)throw new ArgumentException("Original mapped contact vertex required.");
    if(candidate.digit=="thumb"&&!hasThumb){thumb=candidate.unityVertexIndex;hasThumb=true;}
    else if(candidate.digit=="index"&&!hasIndex){index=candidate.unityVertexIndex;hasIndex=true;}
    else throw new ArgumentException("Distinct explicit thumb and index roles required.");
   }
   if(!hasThumb||!hasIndex||thumb==index)throw new ArgumentException("Distinct source surface thumb/index bindings required.");
   input=new MetricHandPoseInput(skin,sourceMesh,fingers);
  }
  public void SetControls(Vector3 worldDeltaMetres,float thumbAmount,float indexAmount)=>input.SetControls(worldDeltaMetres,thumbAmount,indexAmount);
  public MetricHandContactFrame Pose(Vector3 worldDeltaMetres,float thumbAmount,float indexAmount)=>new MetricHandContactFrame(input.Pose(worldDeltaMetres,thumbAmount,indexAmount),thumb,index);
 }
 public sealed class MetricHandContactFrame
 {
  public HandSurfaceSnapshot Surface{get;}
  public Vector3 ThumbWorldPosition{get;}
  public Vector3 IndexWorldPosition{get;}
  public Vector3 PinchCenter=>(ThumbWorldPosition+IndexWorldPosition)*.5f;
  public float GapMetres=>Vector3.Distance(ThumbWorldPosition,IndexWorldPosition);
  public bool AnatomicallyCertified=>false;
  internal MetricHandContactFrame(HandSurfaceSnapshot surface,int thumb,int index){Surface=surface;ThumbWorldPosition=surface.WorldPosition(thumb);IndexWorldPosition=surface.WorldPosition(index);}
 }
}
