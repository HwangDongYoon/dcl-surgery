using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Surgery
{
    // The driver builds a pipeline the first time a shader is drawn with a given target and mesh layout, and the picture stops meanwhile (260 ms
    // when the first scrub sponge was picked up, issue 236). Resources/ShaderStates/<graphics API> lists the pipelines a whole case uses;
    // they are built while the scene loads. Without a list for the graphics API in use nothing changes. Behind the loading screen a few are built
    // beside each slice of start-up work, because all at once they hold back the first frame (2.5 s instead of 0.9 s after launch).
    // After a shader, material or render target change, record the list again with tools/ops/record-shader-list.sh (-surgeryTraceShaders).
    // Every development player that draws checks the list at quit (DCL_SHADER_LIST_CHECK): a warning names the shaders the list lacks.
    static class ShaderWarmup
    {
        internal const string TraceFlag="-surgeryTraceShaders";
        static GraphicsStateCollection shipped,trace;static string tracePath;
        internal static string TracePath(string[] args){int at=Array.IndexOf(args,TraceFlag);return at>=0&&at+1<args.Length&&Debug.isDebugBuild?Path.GetFullPath(args[at+1]):null;}

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void Begin()
        {
            if(Application.isEditor||SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)return;
            shipped=Resources.Load<GraphicsStateCollection>("ShaderStates/"+SystemInfo.graphicsDeviceType);tracePath=TracePath(Environment.GetCommandLineArgs());
            if(Debug.isDebugBuild&&(tracePath!=null||shipped!=null)){trace=new GraphicsStateCollection();trace.BeginTrace();}
            if(tracePath!=null)return;
            if(shipped==null){if(Debug.isDebugBuild)Debug.Log("DCL_SHADER_LIST none for "+SystemInfo.graphicsDeviceType);return;}
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoShaderWarmup")>=0)return;
            waiting=true;if(trace!=null)Application.quitting+=Check;
            if(!LoadingScreen.Wanted(Environment.GetCommandLineArgs()))Step(true);
        }
        const int StatesPerSlice=5; // start-up of about 30 slices of 150 ms; 82 states of about 28 ms each on the reference Mac
        static bool waiting;static JobHandle job;
        // Called by the loading screen beside each slice of start-up work, and with all=true for whatever is left at its end.
        internal static void Step(bool all)
        {
            if(!waiting)return;
            job=all?shipped.WarmUp(job):shipped.WarmUpProgressively(StatesPerSlice,job);JobHandle.ScheduleBatchedJobs();
            if(!all&&!shipped.isWarmedUp)return;
            waiting=false;job.Complete();Debug.Log($"DCL_SHADER_WARMUP states={shipped.completedWarmupCount}/{shipped.totalGraphicsStateCount} variants={shipped.variantCount} t={Time.realtimeSinceStartup:F3}");
        }
        static void Check()
        {
            // What this run drew, against the list. The engine's own cacheMissCollection reported listed entries and stayed silent on a removed one.
            // A missing variant always warns: that shader is compiled in the middle of the case. A single state does not, because some depend on the
            // moment something is drawn: a closure walk without the loading screen draws one state the list of 82 lacks (the coat over a depth buffer that is
            // not kept, 2026-12-25); of six more walks after an earlier recording, one drew 2 that its list of 65 lacked, the others none; the
            // first start with an empty shader cache drew 7 on both patients, and no frame over 12 ms came from them.
            // The limit of a quarter lies far above that and far below a change of render target or sample count, which alters almost every state.
            // A run without a window draws into other targets, so there only the variants are compared.
            trace.EndTrace();var drawn=new List<GraphicsStateCollection.ShaderVariant>();trace.GetVariants(drawn);var all=new GraphicsStateCollection();AddStates(all,shipped);int known=all.totalGraphicsStateCount;AddStates(all,trace);
            int states=all.totalGraphicsStateCount-known;var missing=drawn.Where(v=>!shipped.ContainsVariant(v.shader,v.passId,v.keywords)).Select(v=>v.shader?v.shader.name:"none").ToArray();
            string text=$"DCL_SHADER_LIST_CHECK listed={shipped.totalGraphicsStateCount} compared={known} built={shipped.completedWarmupCount} drawn={trace.totalGraphicsStateCount} missing_variants={missing.Length} missing_states={states}";
            if(missing.Length==0&&shipped.completedWarmupCount==shipped.totalGraphicsStateCount&&(Application.isBatchMode||states*4<trace.totalGraphicsStateCount))Debug.Log(text);
            else Debug.LogWarning(text+" shaders="+string.Join(", ",missing.Distinct().OrderBy(n=>n))+" | the shader list is out of date: run tools/ops/record-shader-list.sh");
        }
        // The states of a collection with the place inside the render pass left out: it differs from run to run (Direct3D12, 2026-12-26: of four more
        // walks every state the list lacked differed in nothing else), and one build came out on both sides of the limit above.
        static void AddStates(GraphicsStateCollection to,GraphicsStateCollection from)
        {
            var variants=new List<GraphicsStateCollection.ShaderVariant>();from.GetVariants(variants);var states=new List<GraphicsStateCollection.GraphicsState>();
            foreach(var v in variants)
            {
                to.AddVariant(v.shader,v.passId,v.keywords);from.GetGraphicsStatesForVariant(v,states);
                foreach(var s in states){var state=s;state.subPassIndex=0;to.AddGraphicsStateForVariant(v,state);}
            }
        }
        internal static void EndTrace()
        {
            if(tracePath==null)return;
            trace.EndTrace();
            if(File.Exists(tracePath))trace.Append(new GraphicsStateCollection(tracePath));
            bool saved=trace.SaveToFile(tracePath);Debug.Log($"DCL_SHADER_TRACE saved={saved} states={trace.totalGraphicsStateCount} variants={trace.variantCount} path={tracePath}");
        }
    }
    public sealed partial class SurgerySession
    {
        // Draws what a learner can bring on screen: every stage with every tool, the guided gestures, the views, the anatomy view, home and the review.
        IEnumerator TraceShaders()
        {
            replayingInput=true;SurgeryUI.ReplayOverUI=1;yield return Frames(120);
            Begin(true);yield return Frames(30);
            for(int guard=0;!IsComplete&&guard<StageCount;guard++)
            {
                IsReviewOpen=false;if(StageIndex==1||StageIndex==3)FillStandardConfirmations(false);if(StageIndex==3||StageIndex==4)FillStandardConfirmations(true);world.RefreshInteraction();
                var centre=new Vector2(Screen.width,Screen.height)/2;
                for(int tool=0;tool<ToolNames.Length;tool++){SelectTool(tool);TracePointer(centre,false,false,false);yield return Frames(4);}
                for(int turn=0;turn<12&&!CanAdvance;turn++)
                {
                    IsReviewOpen=false;SelectTool(ExpectedTool);if(StageIndex==4)BeginPreparedDrape();var path=world.StepGuidePath(out _,out _);if(path.Length==0)break;
                    TracePointer(path[0],false,false,false);yield return Frames(4);TracePointer(path[0],true,true,false);
                    int steps=Mathf.Max(30,path.Length-1); // every station of a sweep counts, in about 30 frames
                    for(int i=1;i<=steps;i++){if(i%(steps/30)==0)yield return null;float at=(path.Length-1f)*i/steps;int from=Mathf.Min((int)at,path.Length-1),to=Mathf.Min(from+1,path.Length-1);TracePointer(Vector2.Lerp(path[from],path[to],at-from),true,false,false);}
                    yield return null;TracePointer(path[path.Length-1],false,false,true);yield return Frames(6);
                }
                foreach(string view in new[]{"overview","detail","operative"}){SetView(view);yield return Frames(20);}
                ToggleAnatomy();yield return Frames(10);ToggleAnatomy();yield return Frames(4);
                Debug.Log($"DCL_SHADER_TRACE stage={StageIndex} actions={CompletedActions}/{RequiredActions}");Advance();yield return Frames(30);
            }
            IsReviewOpen=true;Changed?.Invoke();yield return Frames(30);Restart();yield return Frames(30);
            ShaderWarmup.EndTrace();Application.Quit();
        }
        static IEnumerator Frames(int count){for(int i=0;i<count;i++)yield return null;}
        void TracePointer(Vector2 at,bool held,bool down,bool up){replayPointer=new PointerSample(at,held,down,up);HandlePointer(replayPointer.Value);}
    }
}
