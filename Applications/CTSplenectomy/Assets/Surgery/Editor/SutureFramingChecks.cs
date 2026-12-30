using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using DCL.Surgery;
using UnityEngine;

public static class SutureFramingChecks
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object owner,string name)=>(T)owner.GetType().GetField(name,Private).GetValue(owner);
    static void Need(bool ok,string label){if(!ok)throw new InvalidOperationException(label);}
    public static void CheckAndBuild(){typeof(SutureClosureChecks).GetMethod("CheckCompiledSource",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);Check();BuildMac.Build();}
    static Bounds Projection(Camera camera,Vector3[] points)
    {
        var first=camera.WorldToViewportPoint(points[0]);var bounds=new Bounds(first,Vector3.zero);
        foreach(var point in points){var pixel=camera.WorldToViewportPoint(point);Need(float.IsFinite(pixel.x)&&float.IsFinite(pixel.y)&&pixel.z>camera.nearClipPlane,"Invalid visible source projection");bounds.Encapsulate(pixel);}
        return bounds;
    }
    public static void CheckDeepAndBuild(){CheckDeepOnly();SutureClosureChecks.CheckClosureBundle();BuildMac.Build();}
    public static void CheckDeepOnly(){typeof(SutureClosureChecks).GetMethod("CheckCompiledSource",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);CheckDeep();}
    static void CheckDeep()
    {
        var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryFramingOutput");Need(at>=0&&at<args.Length-1&&Path.IsPathRooted(args[at+1]),"Explicit deep framing output");string folder=args[at+1];Need(!Directory.Exists(folder),"Fresh deep framing directory");Directory.CreateDirectory(folder);
        var root=new GameObject("Deep closure critical UI visibility");var rows=new List<string>{"layer,stitch,phase,progress,pressed,view,width,height,min_x,min_y,max_x,max_y"};
        try
        {
            var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();world.Initialize(session);world.Interaction.FillStage(5);Field<HashSet<int>[]>(session,"records")[5].UnionWith(Enumerable.Range(0,SurgerySession.Steps[5].count));typeof(SurgerySession).GetProperty("IsHome").SetValue(session,false);
            var camera=Field<Camera>(world,"cameraView");var left=Field<OperativeToolHand>(world,"supportHand");var right=Field<OperativeToolHand>(world,"operativeHand");var render=typeof(SurgeryWorld).GetMethod("RenderState",Private);var pose=typeof(SurgeryWorld).GetMethod("PoseSupportHand",Private);
            foreach(int layer in new[]{11,12})foreach(int stitch in new[]{0,SurgerySession.Steps[layer].count-1})foreach(var phase in new[]{SuturePhase.PullThrough,SuturePhase.Approximate})foreach(float progress in new[]{0f,.5f,1f})foreach(bool pressed in new[]{false,true})foreach(string view in new[]{"operative","detail"})foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(3024,1834)})
            {
                typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,layer);var records=Field<HashSet<int>[]>(session,"records");records[layer].Clear();records[layer].UnionWith(Enumerable.Range(0,stitch));session.ActiveSuture.phase=phase;typeof(SurgerySession).GetProperty("SelectedTool").SetValue(session,8);world.SetStage(layer,new HashSet<int>(records[layer]),false,false,false);world.SetView(view);
                var target=new RenderTexture(size.x,size.y,0);
                try{camera.targetTexture=target;camera.aspect=(float)size.x/size.y;typeof(SurgeryWorld).GetField("skinSutureProgress",Private).SetValue(world,progress);render.Invoke(world,null);right.Select(8);var closure=Field<SutureClosureView>(world,layer==11?"fasciaClosure":"subcutisClosure");try{pose.Invoke(world,new object[]{pressed,true});}catch{closure.TrySupportTarget(out var expected,out var normal,out var revision,out var attachment);var surface=Field<ExistingSurgicalScene>(world,"existing");Debug.LogError("DCL_DEEP_CONTACT_FAILURE layer="+layer+" stitch="+stitch+" phase="+phase+" progress="+progress+" pressed="+pressed+" view="+view+" size="+size+" expected="+expected.ToString("R")+" actual="+left.SupportWitness.ToString("R")+" patientY="+surface.PatientHeight(left.SupportWitness.x,left.SupportWitness.z).ToString("R")+" rightTip="+right.WorkingTip.ToString("R"));throw;}if(stitch==SurgerySession.Steps[layer].count-1&&pressed&&size.x==1280){var lm=Field<VetLabXR.Redesign.Spatial.FullInfluenceHandSkin>(left,"sourceSkin").OutputTransform.GetComponent<MeshFilter>();var rm=Field<VetLabXR.Redesign.Spatial.FullInfluenceHandSkin>(right,"sourceSkin").OutputTransform.GetComponent<MeshFilter>();var tools=right.GetComponentsInChildren<MeshFilter>().Where(f=>f!=rm&&f.GetComponent<Renderer>()?.enabled==true).ToArray();bool backfaces=Physics.queriesHitBackfaces;try{Physics.queriesHitBackfaces=true;Need(SutureSeamAudit.Crossings(lm,new[]{rm})+SutureSeamAudit.Crossings(rm,new[]{lm})+SutureSeamAudit.Crossings(lm,tools)+SutureSeamAudit.Crossings(tools,new[]{lm})==0,"Reprojected terminal deep support crosses operative hand/tool");}finally{Physics.queriesHitBackfaces=backfaces;}}var bounds=Projection(camera,new[]{right.WorkingTip,left.SupportWitness}.Concat(closure.Guide()).ToArray());Need(bounds.min.x>=.22f&&bounds.max.x<=.90f&&bounds.min.y>=.18f&&bounds.max.y<=.78f,"Deep tool grip/support witness/guide behind closed workspace UI");rows.Add(string.Join(",",new[]{layer.ToString(),stitch.ToString(),phase.ToString(),progress.ToString("R"),pressed.ToString(),view,size.x.ToString(),size.y.ToString(),bounds.min.x.ToString("R"),bounds.min.y.ToString("R"),bounds.max.x.ToString("R"),bounds.max.y.ToString("R")}));}
                finally{camera.targetTexture=null;UnityEngine.Object.DestroyImmediate(target);}
            }
            Debug.Log("DCL_DEEP_UI_FRAMING PASS cases="+(rows.Count-1)+" criticalOnly=true forearmNotRequired=true");
        }
        finally{File.WriteAllLines(Path.Combine(folder,"deep-framing.csv"),rows);UnityEngine.Object.DestroyImmediate(root);}
    }
    // Knot/Cut framing (diag 277, rewritten 2026-12-02): the parts the learner must see -- the left hand's thread pinch, the right
    // tool's working tip and the suture guide -- stay inside the workspace clear of the menus, in both views and both aspects.
    // Whole gloves are not required: the forearms enter from outside the frame (Windows SCREEN 247 wants their cut ends off screen).
    public static void Check()
    {
        var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryFramingOutput");
        Need(at>=0&&at==Array.LastIndexOf(args,"-surgeryFramingOutput")&&at<args.Length-1&&Path.IsPathRooted(args[at+1]),"Explicit framing output required");
        string folder=args[at+1];Need(!Directory.Exists(folder),"New evidence directory required");Directory.CreateDirectory(folder);
        var root=new GameObject("Skin tying critical framing diagnostic277");var rows=new System.Text.StringBuilder("method,stitch,phase,progress,pressed,view,aspect,pinch_x,pinch_y,tip_x,tip_y,guide_min_x,guide_min_y,guide_max_x,guide_max_y\n");
        int failures=0,checks=0;
        try
        {
            var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();world.Initialize(session);
            var camera=Field<Camera>(world,"cameraView");var left=Field<OperativeToolHand>(world,"supportHand");var right=Field<OperativeToolHand>(world,"operativeHand");
            var render=typeof(SurgeryWorld).GetMethod("RenderState",Private);var update=typeof(SurgeryWorld).GetMethod("UpdateCamera",Private);var pose=typeof(SurgeryWorld).GetMethod("PoseSupportHand",Private);
            typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,13);
            bool Inside(Vector3 v)=>v.z>camera.nearClipPlane&&v.x>=.22f&&v.x<=.90f&&v.y>=.18f&&v.y<=.78f;
            foreach(SutureMethod method in Enum.GetValues(typeof(SutureMethod)))
            foreach(int stitch in new[]{0,SurgerySession.Steps[13].count-1})
            foreach(var phase in new[]{SuturePhase.Knot,SuturePhase.Cut})
            foreach(float progress in phase==SuturePhase.Knot?new[]{0f,.5f,1f}:new[]{0f})
            foreach(bool pressed in new[]{false,true})
            foreach(string view in new[]{"operative","detail"})
            {
                var records=Field<HashSet<int>[]>(session,"records");records[13].Clear();records[13].UnionWith(Enumerable.Range(0,stitch));
                session.SkinSuture.method=method;session.SkinSuture.phase=phase;typeof(SurgerySession).GetProperty("SelectedTool").SetValue(session,phase==SuturePhase.Cut?7:8);
                world.SetStage(13,new HashSet<int>(records[13]),false,false,false);world.SetView(view);
                typeof(SurgeryWorld).GetField("skinSutureProgress",Private).SetValue(world,progress);render.Invoke(world,null);right.Select(phase==SuturePhase.Cut?7:8);pose.Invoke(world,new object[]{pressed,true});
                foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(3024,1834)})
                {
                    var target=new RenderTexture(size.x,size.y,0);
                    try
                    {
                        camera.targetTexture=target;float aspect=(float)size.x/size.y;camera.aspect=aspect;update.Invoke(world,null);
                        var pinch=camera.WorldToViewportPoint(left.SupportWitness);var tip=camera.WorldToViewportPoint(right.WorkingTip);
                        var guide=Field<SutureClosureView>(world,"skinClosure").Guide().Select(camera.WorldToViewportPoint).ToArray();
                        bool ok=Inside(pinch)&&Inside(tip)&&guide.All(Inside);
                        if(!ok){failures++;Debug.LogWarning("DCL_CLOSURE_FRAMING277_FAIL "+method+" stitch="+stitch+" "+phase+" p="+progress+" pressed="+pressed+" "+view+" "+size+" pinch="+pinch.ToString("F3")+" tip="+tip.ToString("F3"));}
                        // Closure consumes projected endpoints, not the unrelated world-plane ray used by free tools.
                        var ends=Field<SutureClosureView>(world,"skinClosure").Guide();
                        Need(world.TrySutureStart(camera.WorldToScreenPoint(ends[0]),stitch)&&world.FinishSkinSuture(camera.WorldToScreenPoint(ends[ends.Length-1])),"Visible guide rejected by actual closure input");
                        rows.AppendLine(string.Join(",",new[]{method.ToString(),stitch.ToString(),phase.ToString(),progress.ToString("R"),pressed.ToString(),view,aspect.ToString("R"),pinch.x.ToString("R"),pinch.y.ToString("R"),tip.x.ToString("R"),tip.y.ToString("R"),guide.Min(g=>g.x).ToString("R"),guide.Min(g=>g.y).ToString("R"),guide.Max(g=>g.x).ToString("R"),guide.Max(g=>g.y).ToString("R")}));checks++;
                    }
                    finally{camera.targetTexture=null;UnityEngine.Object.DestroyImmediate(target);}
                }
            }
            File.WriteAllText(Path.Combine(folder,"framing.csv"),rows.ToString());Need(failures==0,"Critical tying framing failures="+failures);
            Debug.Log("DCL_CLOSURE_FRAMING277 PASS cases="+checks+" critical=pinch,tip,guide wholeGloveRequired=false guide_ray=true");
        }
        finally{UnityEngine.Object.DestroyImmediate(root);}
    }
}
