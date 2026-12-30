using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using DCL.Surgery;
using UnityEngine;
public static class SpleenStage6CentreChecks
{
 const BindingFlags H=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
 static T Get<T>(object o,string n)=>(T)o.GetType().GetField(n,H).GetValue(o);
 static object Call(object o,string n,params object[] a)=>o.GetType().GetMethods(H).Single(m=>m.Name==n&&m.GetParameters().Length==a.Length).Invoke(o,a);
 public static void Run()
 {
  var root=new GameObject("stage six spleen fixture");var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();try
  {
   world.Initialize(session);typeof(SurgerySession).GetField("world",H).SetValue(session,world);typeof(SurgerySession).GetField("selfTesting",H).SetValue(session,true);typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,6);typeof(SurgerySession).GetProperty("IsHome").SetValue(session,false);Get<HashSet<int>[]>(session,"records")[6].UnionWith(new[]{0,1});world.Interaction.FillStage(5);world.SetStage(6,new HashSet<int>{0,1},false,false,false);world.SetView("operative");session.SelectTool(5);
   var spleen=Get<GameObject>(world,"spleen");var filter=spleen.GetComponent<MeshFilter>();var camera=Get<Camera>(world,"cameraView");var vertices=filter.sharedMesh.vertices;var indices=filter.sharedMesh.triangles;var centre=filter.sharedMesh.bounds.center.z;Vector2 best=default;float bestDistance=float.PositiveInfinity;int found=0;
   for(int t=0;t<indices.Length;t+=Math.Max(3,(indices.Length/360/3)*3))
   {
    var p=(vertices[indices[t]]+vertices[indices[t+1]]+vertices[indices[t+2]])/3;var screen=camera.WorldToScreenPoint(spleen.transform.TransformPoint(p));if(screen.z<=0)continue;world.PrepareSpleenGesture();if(!(bool)Call(world,"BindSpleenContact",(Vector2)screen))continue;found++;float distance=Mathf.Abs(Get<Vector3>(world,"spleenGrabAnchor").z-centre);if(distance<bestDistance){bestDistance=distance;best=screen;}
   }
   if(found==0)throw new Exception("no visible stage six spleen point");world.PrepareSpleenGesture();if(!(bool)Call(world,"BindSpleenContact",best))throw new Exception("centre binding lost");bool connectedBefore=world.PediclesConnected;string record=JsonUtility.ToJson(Call(session,"CaptureProgress"));var start=(Vector3)Call(world,"SpleenGrabPoint");var end=best+Vector2.left*30;world.ShowToolDrag(best,end,2);Call(world,"TickSpleenMotion",Time.fixedDeltaTime,Vector3.zero);var finish=(Vector3)Call(world,"SpleenGrabPoint");Debug.Log("DCL_STAGE6_SPLEEN_CENTRE found="+found+" anchorDistanceM="+bestDistance.ToString("R")+" movedM="+Vector3.Distance(start,finish).ToString("R")+" meshMaxM="+world.SpleenMeshAudit.maximum.ToString("R")+" synthetic=true GPU=false OSInput=false");float moved=Vector3.Distance(start,finish);if(moved<SurgeryProfile.Load().Get("spleen.scale.y","m")*SurgeryProfile.Load().Get("spleen.motion.max_fraction","ratio")*.5f)throw new Exception("spleen centre did not follow drag");world.ClearGesture();for(int i=0;i<400&&world.SpleenMotionActive;i++)world.TickSpleenMotion(Time.fixedDeltaTime);Debug.Log("DCL_STAGE6_SPLEEN_RELEASE_DIAG active="+world.SpleenMotionActive+" connected="+world.PediclesConnected+" initialConnected="+connectedBefore+" recordEqual="+(record==JsonUtility.ToJson(Call(session,"CaptureProgress"))));if(world.SpleenMotionActive||world.PediclesConnected!=connectedBefore||record!=JsonUtility.ToJson(Call(session,"CaptureProgress")))throw new Exception("stage six spleen release or progress restore failed");Debug.Log("DCL_STAGE6_SPLEEN_CENTRE_RECOVERY PASS connectedStatePreserved=true recordsPreserved=true synthetic=true GPU=false OSInput=false");
  }finally{UnityEngine.Object.DestroyImmediate(root);}
 }
}
