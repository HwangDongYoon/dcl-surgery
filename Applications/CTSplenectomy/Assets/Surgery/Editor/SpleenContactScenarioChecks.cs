using System;
using System.Collections.Generic;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;
// Editor scenario for the opt-in spleen/neighbour guard (v2). Run with and without -surgerySpleenOrganContact.
// Drags the stage-6 spleen in four directions, releases and ticks recovery, and records the largest per-step vertex jump.
// Synthetic, engineering only; no GPU, no OS input, clinicalValidation=false.
public static class SpleenContactScenarioChecks
{
    const BindingFlags H=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Get<T>(object o,string n)=>(T)o.GetType().GetField(n,H).GetValue(o);
    static object Call(object o,string n,params object[] a)=>o.GetType().GetMethod(n,H).Invoke(o,a);
    static void Need(bool c,string m){if(!c)throw new Exception(m);}
    public static void Check()
    {
        bool flag=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySpleenOrganContact")>=0;
        foreach(var dir in new[]{Vector2.up,Vector2.down,Vector2.left,Vector2.right})Run(flag,dir);
    }
    static void Run(bool flag,Vector2 dir)
    {
        var root=new GameObject("spleen contact scenario");var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();
        try
        {
            world.Initialize(session);typeof(SurgerySession).GetField("world",H).SetValue(session,world);typeof(SurgerySession).GetField("selfTesting",H).SetValue(session,true);
            typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,6);typeof(SurgerySession).GetProperty("IsHome").SetValue(session,false);Get<HashSet<int>[]>(session,"records")[6].UnionWith(new[]{0,1});
            world.Interaction.FillStage(5);world.SetStage(6,new HashSet<int>{0,1},false,false,false);world.SetView("operative");session.SelectTool(5);
            for(int i=0;i<200&&!(bool)Call(world,"AuditSpleenGuide",2);i++){}
            var start=world.TargetScreenPoint(2);var type=typeof(SurgerySession).GetNestedType("PointerSample",H);
            void Pointer(Vector2 p,bool held,bool down,bool up){var sample=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{p,held,down,up},null);Call(session,"HandlePointer",sample);}
            var filter=Get<GameObject>(world,"spleen").GetComponent<MeshFilter>();var previous=filter.sharedMesh.vertices;float jump=0;int frames=0;int before=session.CompletedActions;
            void Sample(){var now=filter.sharedMesh.vertices;for(int i=0;i<now.Length;i++)jump=Mathf.Max(jump,(now[i]-previous[i]).magnitude);previous=now;frames++;}
            Debug.Log("DCL_SPLEEN_CONTACT_SCENARIO_START guide="+(bool)Call(world,"AuditSpleenGuide",2)+" pointer="+world.CheckSpleenPointer(start)+" start="+start+" spleenPos="+Get<GameObject>(world,"spleen").transform.position.ToString("F4"));
            Pointer(start,true,true,false);Debug.Log("DCL_SPLEEN_CONTACT_SCENARIO_DOWN gesture="+Get<int>(session,"forcepsGesture")+" status="+session.StatusMessage);bool engaged=world.SpleenNeighbourContactEngaged;string refusal=world.SpleenContactRefusal;
            for(int k=1;k<=8;k++){Pointer(start+dir*(world.StrokeTravelPixels*2*k/8f),true,false,false);world.TickSpleenMotion(Time.fixedDeltaTime);Sample();}
            var end=start+dir*world.StrokeTravelPixels*2;bool releasable=world.CanReleaseForceps(end,2);
            Pointer(end,false,false,true);
            for(int i=0;i<600&&world.SpleenMotionActive;i++){world.TickSpleenMotion(Time.fixedDeltaTime);Sample();}
            var audit=world.SpleenMeshAudit;
            Need(audit.finite,"nonfinite spleen mesh");
            if(!flag)Need(!engaged,"guard engaged without the flag");
            else Need(engaged||refusal!=null,"flag on but neither engaged nor refused with a reason");
            Debug.Log("DCL_SPLEEN_CONTACT_SCENARIO flag="+flag+" dir="+dir+" engaged="+engaged+" refusal="+(refusal??"none")+" held="+world.SpleenNeighbourContactHeld+" active="+world.SpleenMotionActive+" maxStepJumpM="+jump.ToString("R")+" frames="+frames+" remainingMaxM="+audit.maximum.ToString("R")+" completedBefore="+before+" completedAfter="+session.CompletedActions+" blocked="+world.SpleenLimitBlocked+" releasable="+releasable+" synthetic=true gpu=false clinical=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(root);}
    }
}
