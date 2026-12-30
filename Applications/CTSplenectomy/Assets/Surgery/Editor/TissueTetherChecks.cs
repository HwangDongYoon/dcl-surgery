using System;
using System.Collections.Generic;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;
public static class TissueTetherChecks
{
 const BindingFlags H=BindingFlags.Instance|BindingFlags.NonPublic;
 static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,H).Invoke(o,a);
 static T Get<T>(object o,string n)=>(T)o.GetType().GetField(n,H).GetValue(o);
 static void Need(bool c,string m){if(!c)throw new Exception(m);}
 public static void Check(){Pure();World();}
 static void Pure()
 {
  var o=new[]{Vector3.zero};var a=new[]{Vector3.forward};var r=new[]{1f};float t;
  var v=TissueTether.Limit(o,a,r,new Vector3(0,0,-.5f),.1f,.25f,out t);Need(v==new Vector3(0,0,-.5f)&&t==0,"shortening pull changed");
  v=TissueTether.Limit(o,a,r,new Vector3(.3f,0,0),.1f,.25f,out t);Need(v==new Vector3(.3f,0,0)&&t==0,"pull within slack changed");
  float previous=0;foreach(var pull in new[]{.05f,.1f,.2f,.5f,1f,10f,1000f})
  {v=TissueTether.Limit(o,a,r,new Vector3(0,0,pull),.1f,.25f,out t);float length=(a[0]+v).magnitude;Need(length<=1.25f+1e-5f&&v.z>=previous-1e-6f&&v.z<=pull+1e-6f,"stretch exceeded maximum or was not monotonic at "+pull);previous=v.z;if(pull>.1f)Need(length>1.1f&&t>0&&t<=1,"no resistance past slack at "+pull);}
  Need(previous>.249f,"saturation did not approach maximum");
  // Every tether constrains: the second, shorter one governs a pull away from both.
  var o2=new[]{Vector3.zero,new Vector3(0,0,.5f)};var a2=new[]{Vector3.forward,Vector3.forward};var r2=new[]{1f,.5f};
  v=TissueTether.Limit(o2,a2,r2,new Vector3(0,0,10),.1f,.25f,out t);Need(Vector3.Distance(a2[1]+v,o2[1])<=.625f+1e-5f&&t>.99f,"shorter tether not governing");
  var over=new[]{new Vector3(0,0,2)};
  v=TissueTether.Limit(o,over,r,Vector3.forward,.1f,.25f,out t);Need(v==Vector3.zero&&t==1,"overstretched attachment lengthened");
  v=TissueTether.Limit(o,over,r,Vector3.back,.1f,.25f,out _);Need(v==Vector3.back,"overstretched attachment could not shorten");
  v=TissueTether.Limit(o,over,r,Vector3.back*100,.1f,.25f,out _);Need((over[0]+v).magnitude<=over[0].magnitude&&v.magnitude<=over[0].magnitude,"overstretched pull passed its nearest point");
  foreach(var bad in new Action[]{()=>TissueTether.Limit(new[]{new Vector3(float.NaN,0,0)},a,r,Vector3.forward,.1f,.25f,out _),()=>TissueTether.Limit(o,new[]{new Vector3(0,float.PositiveInfinity,0)},r,Vector3.forward,.1f,.25f,out _),()=>TissueTether.Limit(o,a,new[]{0f},Vector3.forward,.1f,.25f,out _),()=>TissueTether.Limit(o,a,r,Vector3.forward,.3f,.25f,out _),()=>TissueTether.Limit(o,a,r,new Vector3(float.NaN,0,0),.1f,.25f,out _),()=>TissueTether.Limit(o,a2,r,Vector3.forward,.1f,.25f,out _)})
  {bool threw=false;try{bad();}catch(ArgumentException){threw=true;}Need(threw,"invalid tether input accepted");}
  Debug.Log("DCL_TISSUE_TETHER_MATH PASS");
 }
 static void World()
 {
  var root=new GameObject("spleen tether");var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();try{
  world.Initialize(session);Need(Get<bool>(world,"spleenTetherPrototype")== (Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoSpleenTether")<0),"spleen tether default/opt-out mismatch");typeof(SurgerySession).GetField("world",H).SetValue(session,world);typeof(SurgerySession).GetField("selfTesting",H).SetValue(session,true);typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,7);typeof(SurgerySession).GetProperty("IsHome").SetValue(session,false);var records=(HashSet<int>[])typeof(SurgerySession).GetField("records",H).GetValue(session);records[6].UnionWith(new[]{0,1,2});world.Interaction.FillStage(5);world.SetStage(7,new HashSet<int>(),false,false,false);world.SetView("operative");session.SelectTool(5);
  var spleen=Get<GameObject>(world,"spleen");var rest=spleen.transform.position;var restVertices=spleen.GetComponent<MeshFilter>().sharedMesh.vertices;
  float slack=Get<float>(world,"spleenTetherSlack"),maximum=Get<float>(world,"spleenTetherMaximum");
  var section=Get<List<Vector3>>(world,"spleenSectionVertices");spleen.GetComponent<MeshFilter>().sharedMesh.GetVertices(section);var fixedRest=(float[])((float[])Call(world,"PedicleRestLengths")).Clone();var savedSection=section.ToArray();for(int i=0;i<section.Count;i++)section[i]+=new Vector3(.01f,.02f,.03f);var movedRest=(float[])Call(world,"PedicleRestLengths");for(int i=0;i<fixedRest.Length;i++)Need(fixedRest[i]==movedRest[i],"rest length changed with organ deformation");typeof(SurgeryWorld).GetField("spleenTetherRestLengths",H).SetValue(world,null);var reconstructed=(float[])Call(world,"PedicleRestLengths");for(int i=0;i<fixedRest.Length;i++)Need(fixedRest[i]==reconstructed[i],"rest length was derived from deformed surface");for(int i=0;i<section.Count;i++)section[i]=savedSection[i];

  float Strain(){var origins=(Vector3[])Call(world,"PedicleOrigins");var points=(Vector3[])Call(world,"SpleenAttachments",spleen.transform.position);var lengths=(float[])Call(world,"PedicleRestLengths");float s=float.NegativeInfinity;for(int i=0;i<origins.Length;i++)s=Mathf.Max(s,Vector3.Distance(origins[i],points[i])/lengths[i]-1);return s;}
  Vector2 Start(){for(int i=0;i<200&&!(bool)Call(world,"AuditSpleenGuide",0);i++)System.Threading.Thread.Sleep(10);return world.TargetScreenPoint(0);}
  float Pull(bool tether)
  {
   typeof(SurgeryWorld).GetField("spleenTetherPrototype",H).SetValue(world,tether);var start=Start();var away=(start-world.SupportScreenPoint).normalized;Need(float.IsFinite(away.x),"support coincides with spleen");
   world.PrepareSpleenGesture();Need((bool)Call(world,"BindSpleenContact",start),"spleen surface unavailable");float worst=float.NegativeInfinity;
   for(int step=1;step<=8;step++){world.ShowToolDrag(start,start+away*60*step,0);worst=Mathf.Max(worst,Strain());}
   if(tether)Need(world.SpleenTetherTension>0,"taut branches kept display bow");
   world.ClearGesture();for(int i=0;i<2000&&world.SpleenMotionActive;i++)Call(world,"TickSpleenMotion",Time.fixedDeltaTime,Vector3.zero);
   Need(!world.SpleenMotionActive&&Vector3.Distance(spleen.transform.position,rest)<=1e-4f&&world.SpleenTetherTension==0,"cancelled pull did not restore pose");
   var vertices=spleen.GetComponent<MeshFilter>().sharedMesh.vertices;for(int i=0;i<vertices.Length;i++)Need(Vector3.Distance(vertices[i],restVertices[i])<=1e-4f,"cancelled pull left deformation");
   Need(!records[7].Contains(0)&&world.SpleenMeshAudit.finite,"cancelled pull recorded action or produced invalid mesh");
   return worst;
  }
  float free=Pull(false),tethered=Pull(true);
  Need(free>maximum,"fixture pull too small to exercise the tether: "+free);Need(tethered<=maximum+1e-4f&&tethered>slack,"tethered strain outside slack..maximum: "+tethered);
  var begin=Start();var end=world.SupportScreenPoint;world.PrepareSpleenGesture();Need((bool)Call(world,"BindSpleenContact",begin),"support contact unavailable");world.ShowToolDrag(begin,Vector2.Lerp(begin,end,.3f),0);world.ClearGesture(false,true);Call(world,"BeginSpleenSupportSettlement");
  for(int i=0;i<400&&!records[7].Contains(0);i++)Call(world,"TickSpleenMotion",Time.fixedDeltaTime,Vector3.zero);Need(records[7].Contains(0)&&world.SpleenSupported&&world.SpleenTetherTension==0,"tether blocked support placement");
  foreach(int next in new[]{8,9}){typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,next);world.SetStage(next,new HashSet<int>(),false,false,false);Need(world.SpleenSupported&&!world.SpleenRemoved&&world.SpleenTetherTension==0,"supported tether affected stage "+next);}
  Debug.Log("DCL_SPLEEN_TETHER_LATER_STAGES PASS stage8=true stage9=true supported=true tensionZero=true synthetic=true GPU=false OSInput=false");
  Debug.Log("DCL_SPLEEN_TETHER PASS freeStrain="+free.ToString("R")+" tetheredStrain="+tethered.ToString("R")+" slack="+slack.ToString("R")+" maximum="+maximum.ToString("R")+" restored=true supportCompleted=true synthetic=true gpu=false OSInput=false");
  }finally{UnityEngine.Object.DestroyImmediate(root);}
 }
}
