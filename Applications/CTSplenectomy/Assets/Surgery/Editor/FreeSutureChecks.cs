using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using DCL.Surgery;
using UnityEngine;

// Focused source/geometry/input/save checks, not clinical certification or OS input.
public static class FreeSutureChecks
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object owner,string name)=>(T)owner.GetType().GetField(name,Hidden).GetValue(owner);
    static void Set(object owner,string name,object value)=>owner.GetType().GetProperty(name).SetValue(owner,value);
    static int checks;
    static void Need(bool ok,string why){checks++;if(!ok)throw new InvalidOperationException(why);}
    static object Call(object owner,string name,params object[] args)=>owner.GetType().GetMethod(name,Hidden).Invoke(owner,args);
    static SurgerySession.SavedPractice Capture(SurgerySession s)=>(SurgerySession.SavedPractice)Call(s,"CaptureProgress");
    public static void CheckOnly()
    {typeof(SutureClosureChecks).GetMethod("CheckCompiledSource",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);Check();}
    public static void CheckAndBuild()
    {
        typeof(SutureClosureChecks).GetMethod("CheckCompiledSource",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
        Check();SutureClosureChecks.CheckClosureBundle();BuildMac.Build();
    }
    public static void Check()
    {
        var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryFreeOutput");Need(at>=0&&at<args.Length-1,"Explicit output");string folder=args[at+1];Need(!Directory.Exists(folder),"New output required");Directory.CreateDirectory(folder);
        var root=new GameObject("Free examination focused282");var rows=new List<string>();var target=new RenderTexture(1280,800,0);
        try
        {
            var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();world.Initialize(session);
            typeof(SurgerySession).GetField("world",Hidden).SetValue(session,world);typeof(SurgerySession).GetField("selfTesting",Hidden).SetValue(session,true);
            var camera=Field<Camera>(world,"cameraView");camera.targetTexture=target;camera.aspect=(float)target.width/target.height;
            var profile=SurgeryProfile.Load();float offset=SutureStandard.Bite(profile);
            foreach(int layer in new[]{11,12,13})foreach(var method in layer==13?new[]{SutureMethod.Interrupted,SutureMethod.Continuous,SutureMethod.Intradermal}:new[]{SutureMethod.Interrupted})
            foreach(bool poor in new[]{false,true})
            {
                Set(session,"IsHome",false);Set(session,"IsComplete",false);Set(session,"IsPractice",false);Set(session,"StageIndex",layer);
                foreach(var record in Field<HashSet<int>[]>(session,"records"))record.Clear();
                foreach(var value in new[]{session.SkinSuture,session.FascialSuture,session.SubcutaneousSuture}){value.free=true;value.bites=Array.Empty<FreeSutureBite>();value.revision++;value.legacyBites=0;value.phase=SuturePhase.Contact;value.depth=world.ExamDepthDefault;}
                session.ActiveSuture.method=method;world.Interaction.FillStage(5);Field<HashSet<int>[]>(session,"records")[5].UnionWith(Enumerable.Range(0,SurgerySession.Steps[5].count));world.SetStage(layer,new HashSet<int>(),false,false,false);world.SetView("detail");session.SelectTool(8);
                var view=Field<SutureClosureView>(world,layer==11?"fasciaClosure":layer==12?"subcutisClosure":"skinClosure");
                var a=view.Anchor(0,false);var b=view.Anchor(0,true);a.z+=offset;b.z+=offset*2;if(poor)b.x=method==SutureMethod.Intradermal?-a.x:a.x;
                Vector2 Screen(Vector3 p)=>camera.WorldToScreenPoint(p);
                var original=a;original.z-=offset;Need(!session.IsPractice&&world.TrySutureStart(Screen(a),0),"Off-preset start accepted");
                string before=JsonUtility.ToJson(Capture(session));Need(session.BeginSuture(Screen(a)),"Free contact begins");world.ShowGesture(Screen(b),0);session.SelectTool(8);Need(JsonUtility.ToJson(Capture(session))==before,"Cancelled preview persisted");
                Need(session.BeginSuture(Screen(a)),"Contact retry");world.ShowGesture(Screen(b),0);Need(session.FinishSuture(Screen(b)),"Chosen exit accepted");
                var bite=session.ActiveSuture.Bite(0);Need(bite!=null&&session.ActiveSuture.phase==SuturePhase.Drive,"Plan retained");Need(bite.Across==(method==SutureMethod.Intradermal?poor:!poor),"Side result retained layer="+layer+" poor="+poor+" entry="+bite.entry+" exit="+bite.exit);Need(Vector3.Distance(bite.entry,original)>offset/2,"Entry not snapped to preset");
                session.SetExamDepthMillimetres((poor?0:world.ExamDepthDefault)*1000);
                a=bite.entry;b=bite.exit;
                if(layer==13&&method==SutureMethod.Interrupted&&!poor)
                {
                    string plan=JsonUtility.ToJson(Capture(session));var submerged=a+Vector3.back*offset;
                    Need(session.BeginSuture(Screen(a)),"No-exit regression start");world.ShowGesture(Screen(submerged),0);Need(session.FinishSuture(Screen(submerged)),"Submerged release still recorded");
                    Need(!session.ActiveSuture.Bite(0).emerged,"Positive depth alone is not an exit");
                    while(session.CompletedActions==0)
                    {
                        session.SelectTool(session.ActiveSuture.phase==SuturePhase.Cut?7:8);Need(session.BeginSuture(Screen(b)),"No-exit subsequent phase start");world.ShowGesture(Screen(b+Vector3.back*offset),0);Need(session.FinishSuture(Screen(b+Vector3.back*offset)),"No-exit result completed");
                    }
                    float z=(a.z+b.z)/2-Field<float>(view,"fieldZ");
                    Need(Mathf.Abs(view.Opening(z)-1)*profile.Get("cut.half_width","m")<=profile.Get("needle.float_tolerance","m"),"Planned valid opposite sites without actual exit must not pull skin");
                    Need((bool)Call(session,"RestoreProgress",JsonUtility.FromJson<SurgerySession.SavedPractice>(plan)),"Restore original planned bite after no-exit regression");world.SetStage(layer,new HashSet<int>(),false,false,false);session.SelectTool(8);
                }
                // A deliberately reversed/sideways drive is recorded, never rejected for missing the selected exit.
                var drive=a+Vector3.back*offset;Need(session.BeginSuture(Screen(a)),"Drive starts anywhere");Need(poor?Field<FreeSutureBite>(view,"freeStroke").maximumDepth<=profile.Get("needle.float_tolerance","m"):Mathf.Abs(Field<FreeSutureBite>(view,"freeStroke").maximumDepth-world.ExamDepthDefault)<=profile.Get("needle.float_tolerance","m"),"Initial pressed needle pose is included in depth observations");world.ShowGesture(Screen(drive),0);
                if(!poor){session.SetExamDepthMillimetres(0);world.ShowGesture(Screen(b),0);}
                Need(session.FinishSuture(Screen(poor?drive:b)),"Free drive accepted without a path gate");
                bite=session.ActiveSuture.Bite(0);Need(bite.driven&&bite.exitObserved&&bite.emerged==!poor,"Actual exit observed separately from planned exit");if(poor)Need(bite.exitError>0,"Missed exit measured");File.WriteAllText(Path.Combine(folder,"drive-"+layer+"-"+method+"-"+poor+".json"),JsonUtility.ToJson(bite));Need(poor?bite.maximumDepth<=profile.Get("needle.float_tolerance","m"):Mathf.Abs(bite.maximumDepth-world.ExamDepthDefault)<=profile.Get("needle.float_tolerance","m"),"Learner depth projection exceeds original float guard: "+bite.maximumDepth.ToString("R"));
                while(session.CompletedActions==0)
                {
                    var phase=session.ActiveSuture.phase;session.SelectTool(phase==SuturePhase.Cut?7:8);
                    var start=b;var end=b+Vector3.back*offset;
                    Need(session.BeginSuture(Screen(start)),"Free phase start "+phase);world.ShowGesture(Screen(end),0);Need(session.FinishSuture(Screen(end)),"Free release "+phase);
                }
                Need(session.CompletedActions==1,"Completed action, not accuracy approval");if(poor&&layer==13)Need(view.Opening(0)>0,"No fake ideal closure without emergence");var result=session.ActiveSuture.Bite(0);Need(result!=null&&(result.Across==(method==SutureMethod.Intradermal?poor:!poor)),"Bad placement not replaced");
                var saved=Capture(session);string snapshot=JsonUtility.ToJson(saved);File.WriteAllText(Path.Combine(folder,"case-"+layer+"-"+method+"-"+poor+".json"),snapshot);Need((bool)Call(session,"RestoreProgress",JsonUtility.FromJson<SurgerySession.SavedPractice>(snapshot)),"Current free Resume");
                Need(JsonUtility.ToJson(Capture(session))==snapshot,"Resume preserves chosen geometry/results");
                var bad=JsonUtility.FromJson<SurgerySession.SavedPractice>(snapshot);var state=layer==11?bad.fasciaSuture:layer==12?bad.subcutisSuture:bad.skinSuture;state.bites[0].tip.x=float.NaN;
                Need(!(bool)Call(session,"RestoreProgress",bad)&&JsonUtility.ToJson(Capture(session))==snapshot,"Nonfinite restore atomic");
                foreach(bool practice in new[]{false,true})
                {
                    var legacy=JsonUtility.FromJson<SurgerySession.SavedPractice>(snapshot);legacy.version=4;legacy.practice=practice;
                    foreach(var old in new[]{legacy.skinSuture,legacy.fasciaSuture,legacy.subcutisSuture}){old.bites=null;old.free=false;}
                    Need((bool)Call(session,"RestoreProgress",legacy),"Old save with absent new fields");
                    Need(session.ActiveSuture.free==!practice&&session.ActiveSuture.legacyBites==(practice?0:1),"Legacy mode and unassessed count");
                    Need((bool)Call(session,"RestoreProgress",JsonUtility.FromJson<SurgerySession.SavedPractice>(snapshot)),"Original free record restore after legacy check");
                }
                var copy=session.ActiveSuture.Copy();copy.bites[0].entry.x+=offset;Need(copy.bites[0].entry!=session.ActiveSuture.Bite(0).entry,"Deep record copy");
                rows.Add(layer+","+method+","+poor+","+result.maximumDepth.ToString("R")+","+result.exitError.ToString("R")+","+result.residualGap.ToString("R"));
            }
            Set(session,"IsPractice",true);session.ActiveSuture.free=false;session.ActiveSuture.bites=Array.Empty<FreeSutureBite>();session.ActiveSuture.phase=SuturePhase.Contact;Field<HashSet<int>[]>(session,"records")[13].Clear();world.SetStage(13,new HashSet<int>(),false,false,false);
            var canonical=world.SutureScreenPoint(0,false);Need(world.TrySutureStart(canonical,0)&&!world.TrySutureStart(canonical+Vector2.one*profile.Get("target.acquire_radius","px")*2,0),"Guided acquisition retained");
            File.WriteAllLines(Path.Combine(folder,"outcomes.csv"),new[]{"layer,method,poor,maximum_depth_m,exit_error_m,residual_gap_m"}.Concat(rows));Debug.Log("DCL_FREE_SUTURE282 PASS checks="+checks+" cases="+rows.Count);
        }
        finally{UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(target);}
    }
}
