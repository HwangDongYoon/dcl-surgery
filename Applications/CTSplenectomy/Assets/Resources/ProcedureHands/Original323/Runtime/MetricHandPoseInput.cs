using System;
using System.Collections.Generic;
using UnityEngine;
namespace VetLabXR.Redesign.Spatial
{
 [Serializable]public sealed class MetricFingerInputBinding
 {
  public int schema;public string sourceSha256,fixtureSha256,reviewStatus,unit,limits;
  public int baselineNativeFrame,referenceNativeFrame;public float thumbReferenceNativeFrame,indexReferenceNativeFrame;public MetricFingerHandBinding[] hands;
 }
 [Serializable]public sealed class MetricFingerHandBinding
 {
  public string renderer;public string[] boneNames,boneParents;public MetricFingerJointBinding[] joints;
 }
 [Serializable]public sealed class MetricFingerJointBinding
 {
  public int controlIndex;public string boneName,channel;public Quaternion baseline,reference;
 }
 // A pose/input seam only. No surface pad inference, speed/clinical thresholds or learner credit.
 public sealed class MetricHandPoseInput
 {
  private readonly SourceMetricFkRig rig;private readonly FullInfluenceHandSurface surface;
  private readonly MetricFingerJointBinding[] joints;private readonly Vector3 initialWorldPosition;
  public MetricHandPoseInput(FullInfluenceHandSkin skin,Mesh expectedMesh,MetricFingerHandBinding binding)
  {
   if(skin==null||binding==null||binding.renderer!=skin.name)throw new ArgumentException("Exact original renderer input binding required.");
   rig=skin.GetComponentInParent<SourceMetricFkRig>(true);
   if(rig==null||binding.boneNames==null||binding.boneParents==null||binding.boneNames.Length!=rig.BoneCount||binding.boneParents.Length!=rig.BoneCount||binding.joints==null)throw new ArgumentException("Exact original control/parent inventory required.");
   for(int i=0;i<rig.BoneCount;i++)
   {
    int parent=rig.Parent(i);string name=parent<0?null:rig.Control(parent).name;
    bool parentMatches=parent<0?string.IsNullOrEmpty(binding.boneParents[i]):name==binding.boneParents[i];
    if(rig.Control(i).name!=binding.boneNames[i]||!parentMatches)throw new ArgumentException("Original logical bone/parent mismatch at "+i+" actual="+rig.Control(i).name+" parent="+name+" expected="+binding.boneNames[i]+" parent="+binding.boneParents[i]);
   }
   var used=new HashSet<int>();joints=new MetricFingerJointBinding[binding.joints.Length];
   for(int i=0;i<joints.Length;i++)
   {
    var joint=binding.joints[i];
    if(joint==null||joint.controlIndex<0||joint.controlIndex>=rig.BoneCount||!used.Add(joint.controlIndex)||rig.Control(joint.controlIndex).name!=joint.boneName||(joint.channel!="thumb"&&joint.channel!="index"))throw new ArgumentException("Explicit unique logical finger controls required.");
    Validate(joint.baseline);Validate(joint.reference);
    joints[i]=new MetricFingerJointBinding{controlIndex=joint.controlIndex,boneName=joint.boneName,channel=joint.channel,baseline=joint.baseline,reference=joint.reference};
   }
   surface=new FullInfluenceHandSurface(skin,expectedMesh);initialWorldPosition=rig.transform.position;
  }
  public HandSurfaceSnapshot Pose(Vector3 worldDeltaMetres,float thumbReferenceAmount,float indexReferenceAmount)
  {
   SetControls(worldDeltaMetres,thumbReferenceAmount,indexReferenceAmount);return surface.CaptureAfterInput();
  }
  // The controls alone: the caller evaluates the rig and reads what it needs.
  public void SetControls(Vector3 worldDeltaMetres,float thumbReferenceAmount,float indexReferenceAmount)
  {
   if(rig==null||!Finite(worldDeltaMetres.x)||!Finite(worldDeltaMetres.y)||!Finite(worldDeltaMetres.z)||!Finite(thumbReferenceAmount)||!Finite(indexReferenceAmount))throw new ArgumentException("Finite pose inputs and live original rig required.");
   if(thumbReferenceAmount<0||thumbReferenceAmount>1||indexReferenceAmount<0||indexReferenceAmount>1)throw new ArgumentOutOfRangeException("Reference amounts must be within their declared zero-to-one interpolation range.");
   rig.transform.position=initialWorldPosition+worldDeltaMetres;
   foreach(var joint in joints){float amount=joint.channel=="thumb"?thumbReferenceAmount:indexReferenceAmount;rig.Control(joint.controlIndex).localRotation=amount==0?joint.baseline:amount==1?joint.reference:Quaternion.Slerp(joint.baseline,joint.reference,amount);}
  }
  static void Validate(Quaternion value){if(!Finite(value.x)||!Finite(value.y)||!Finite(value.z)||!Finite(value.w)||!Mathf.Approximately(Quaternion.Dot(value,value),1))throw new ArgumentException("Finite normalized recorded source quaternion required.");}
  static bool Finite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
 }
}


