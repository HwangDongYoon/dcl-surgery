using System;
using System.Linq;
using DCL.Surgery;
using UnityEngine;
public static class SutureCutSupportChecks
{
 public static void Check(){var p=SurgeryProfile.Load();var root=new GameObject("Cut support fixture");var mat=new Material(Shader.Find("DCL/PatientCutaway"));try{var scene=root.AddComponent<ExistingSurgicalScene>();scene.Load(mat);if(!scene.Available)throw new Exception("missing reference patient");foreach(bool deep in new[]{false,true})using(var view=new SutureClosureView(root.transform,deep?Array.Empty<MeshFilter>():scene.PatientFilters(),p,scene.FieldZ,6,mat,mat,_=>{},deep?(Func<int,bool,Vector3>)((i,opposite)=>new Vector3(opposite?.01f:-.01f,.08f,scene.FieldZ)):null)){foreach(SutureMethod method in Enum.GetValues(typeof(SutureMethod))){var state=new SutureClosureState{method=method,phase=SuturePhase.Cut};view.SetTool(7);view.Apply(state,0,true);var line=root.GetComponentsInChildren<LineRenderer>().Single(l=>l.name=="Pending cut thread tails");if(!view.TrySupportTarget(out var target,out _,out _,out _)||Vector3.Distance(target,line.GetPosition(0))>p.Get("needle.float_tolerance","m"))throw new Exception("support differs from displayed cut tail "+deep+"/"+method);}}Debug.Log("DCL_SUTURE_CUT_SUPPORT PASS skin=true deep=true methods=3 displayedTail=true synthetic=true clinical=false");}finally{UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(mat);}}
}
