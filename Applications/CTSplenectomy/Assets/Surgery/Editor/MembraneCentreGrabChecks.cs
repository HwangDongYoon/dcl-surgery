using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;
public static class MembraneCentreGrabChecks
{
 const BindingFlags H=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
 static T Get<T>(object o,string n)=>(T)o.GetType().GetField(n,H).GetValue(o);
 static object Call(object o,string n,params object[] a)=>o.GetType().GetMethods(H).Single(m=>m.Name==n&&m.GetParameters().Length==a.Length).Invoke(o,a);
 public static void Run(){Check(0);Check(1);}
 static void Check(int target)
 {
  var root=new GameObject("membrane centre fixture");var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();try
  {
   world.Initialize(session);typeof(SurgerySession).GetField("world",H).SetValue(session,world);typeof(SurgerySession).GetField("selfTesting",H).SetValue(session,true);typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,6);typeof(SurgerySession).GetProperty("IsHome").SetValue(session,false);var done=new HashSet<int>();if(target==1){done.Add(0);Get<HashSet<int>[]>(session,"records")[6].Add(0);}world.Interaction.FillStage(5);world.SetStage(6,done,false,false,false);world.SetView("operative");session.SelectTool(5);if(target==1)Call(world,"WaitForOrganContactForTest");
   var pv=Get<ProcedureVisuals>(world,"procedureVisuals");var motion=Get<TissueOrganMotion[]>(pv,"explorationMotion")[target];bool compliant=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryRigidOrganGrab")<0;if((Get<float>(motion,"grabCompliance")>0)!=compliant)throw new Exception("membrane grab mode not applied");var filter=(MeshFilter)Call(pv,"ExplorationFilter",target);var camera=Get<Camera>(world,"cameraView");var vertices=filter.sharedMesh.vertices;var indices=filter.sharedMesh.triangles;float centre=filter.sharedMesh.bounds.center.z;Vector2 best=default;float bestDistance=float.PositiveInfinity;int found=0;
   for(int t=0;t<indices.Length;t+=Math.Max(3,(indices.Length/360/3)*3))
   {var p=(vertices[indices[t]]+vertices[indices[t+1]]+vertices[indices[t+2]])/3;var screen=camera.WorldToScreenPoint(filter.transform.TransformPoint(p));if(screen.z<=0)continue;world.PrepareExplorationGesture();if(!(bool)Call(world,"BindExplorationContact",target,(Vector2)screen))continue;found++;float distance=Mathf.Abs(Get<Vector3>(pv,"contactRest").z-centre);if(distance<bestDistance){bestDistance=distance;best=screen;}}
   if(found==0)throw new Exception("no visible membrane point target="+target);world.PrepareExplorationGesture();if(!(bool)Call(world,"BindExplorationContact",target,best))throw new Exception("contact lost");object[] args={Vector3.zero};if(!(bool)Call(pv,"TryExplorationContact",args))throw new Exception("start missing");var start=(Vector3)args[0];string record=JsonUtility.ToJson(Call(session,"CaptureProgress"));world.ShowToolDrag(best,best+Vector2.left*30,target);world.TickExplorationMotion(Time.fixedDeltaTime);args[0]=Vector3.zero;if(!(bool)Call(pv,"TryExplorationContact",args))throw new Exception("contact lost during drag");var finish=(Vector3)args[0];Debug.Log("DCL_MEMBRANE_CENTRE target="+target+" found="+found+" anchorDistanceM="+bestDistance.ToString("R")+" movedM="+Vector3.Distance(start,finish).ToString("R")+" maxM="+world.ExplorationMotionOffset(target).ToString("R")+" synthetic=true GPU=false OSInput=false");float moved=Vector3.Distance(start,finish);float expected=SurgeryProfile.Load().Get("spleen.scale.y","m")*SurgeryProfile.Load().Get("spleen.motion.max_fraction","ratio");if(moved<expected*.5f)throw new Exception("membrane centre did not follow drag target="+target);world.ClearGesture();for(int i=0;i<400&&world.ExplorationMotionOffset(target)>0;i++)world.TickExplorationMotion(Time.fixedDeltaTime);if(world.ExplorationMotionOffset(target)>0||record!=JsonUtility.ToJson(Call(session,"CaptureProgress")))throw new Exception("membrane release or record restore failed target="+target);Debug.Log("DCL_MEMBRANE_CENTRE_RECOVERY PASS target="+target+" recordsPreserved=true synthetic=true GPU=false OSInput=false");
  }finally{UnityEngine.Object.DestroyImmediate(root);}
 }
}
