using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DCL.Surgery
{
    // -surgeryGuidedWalk: from the first act of stage 8 to the end, the next part started by taking its tool and never by the button at 8 to 9 and
    // 11 to 12 to 13 (WalkBorder). Stages 8 and 9 are made with the planned gestures, stage 10 is assisted; the three closure stages as a user makes them, along the guides on the screen. Every sample goes through HandlePointer in a
    // frame of its own, with selfTesting off, so that the conditions the other self-tests skip are met here (#412 refused every stitch and passed them all).
    // -surgeryGuidedWalk detail makes them in the close view. -surgeryGuidedWalk exam makes them in exam mode, where no guide is shown:
    // aimed at the planned places, the second stitch 8 mm beside its place and the third shallow, the depth brought to the surface before the needle
    // comes out as the wheel does, the first skin stitch pulled off the flank once,
    // and a save and resume after three stitches of the abdominal wall. Exam mode is walked in the operative view: its close view
    // does not follow the stitches, the examinee moves it.
    // -surgeryWalkPictures <folder> keeps a picture of each step at the first vessel, of every finished layer, of the next one begun and of both hands in the second pull (window only).
    // The learner's saved practice is not touched. The stages before stage 8 are assisted. Not covered: those stages, the gestures of 8 and 9 and the free trial suture.
    public sealed partial class SurgerySession
    {
        const int walkSamples=12,walkWaitFrames=900;
        System.Collections.IEnumerator GuidedWalk()
        {
            replayingInput=walking=true;var clock=System.Diagnostics.Stopwatch.StartNew();var done=new List<string>();var failures=new List<string>();
            // Without a window the panel has no layout and reads as covering everything: whether a control lies over a stitch is then not checked.
            if(Application.isBatchMode)SurgeryUI.ReplayOverUI=1;
            for(int f=0;f<30;f++)yield return null;
            Begin(!walkExam);yield return null;while(StageIndex<8&&!IsComplete){Advance();yield return null;}
            // A stage that fails is reported and then assisted, so that one run shows every fault.
            for(int guard=0;!IsComplete&&guard<StageCount;guard++)
            {
                int stage=StageIndex;string failure=null;var walk=stage<10?WalkHilum(f=>failure=f):stage==10?null:WalkStage(f=>failure=f);
                while(walk!=null&&failure==null)
                {
                    // An exception inside a coroutine would only stop it: the run would hang instead of failing.
                    bool more;try{more=walk.MoveNext();}catch(Exception e){Debug.LogException(e);failure="exception: "+e.Message;break;}
                    if(!more)break;yield return walk.Current;
                }
                done.Add(stage+":"+records[stage].Count+"/"+Steps[stage].count);
                if(failure!=null){failures.Add(stage+" "+failure);Debug.LogError("DCL_GUIDED_WALK stage="+stage+" actions="+CompletedActions+" phase="+ActiveSuture.phase+" tool="+SelectedTool+" "+failure+" status="+StatusMessage);}
                if(StageIndex==stage)Advance();yield return null;if(!IsComplete&&StageIndex==stage){failures.Add(stage+" the next stage did not open");break;}
            }
            if(!IsComplete)failures.Add("the procedure was not completed");
            if(IsComplete){var result=WalkPicture("result");while(result.MoveNext())yield return result.Current;}
            replayingInput=walking=false;replayPointer=null;string counts="screen="+Screen.width+"x"+Screen.height+" stage:actions="+string.Join(",",done)+" mode="+(walkExam?"exam":"practice")+" view="+(walkDetail?"detail":"operative")+" errors="+Errors+" interface="+(Application.isBatchMode?"not-checked":"checked")+" seconds="+clock.Elapsed.TotalSeconds.ToString("F0");
            if(failures.Count>0)Debug.LogError("DCL_GUIDED_WALK FAIL "+counts+" failures="+string.Join(" | ",failures));else Debug.Log("DCL_GUIDED_WALK PASS "+counts+(walkExam?" astray=not-checked cancelled=not-checked":" astray=refused cancelled=refused"));
            QuitSelfTest(failures.Count==0?0:1);
        }
        void WalkSample(Vector2 at,bool down,bool held,bool up){replayPointer=new PointerSample(at,held,down,up);HandlePointer(replayPointer.Value);world.MoveInstrument(at,SelectedTool,held);}
        const float walkTooDeep=15;bool walkMistakesDone,walkResumed;int walkStuck,walkBackStage;readonly bool walkDetail=WalkWord("detail");bool walkExam=WalkWord("exam");
        static bool WalkWord(string word){var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-surgeryGuidedWalk");for(int i=at+1;at>=0&&i<args.Length&&!args[i].StartsWith("-");i++)if(args[i]==word)return true;return false;}
        Vector2[] WalkGuide()=>walkExam?CanAdvance?Array.Empty<Vector2>():world.ExamStitchPath(ActiveSuture.phase,CompletedActions==1?0.008f:0,StageIndex==13&&CompletedActions==0&&ActiveSuture.phase==SuturePhase.PullThrough&&walkStuck==0):world.StepGuidePath(out _,out _);
        Vector2 WalkFieldPoint(){for(int y=3;y<8;y++)for(int x=2;x<8;x++){var at=new Vector2(Screen.width*x*0.1f,Screen.height*y*0.1f);if(world.PointerInField(at)&&!world.NearTieTail(at)&&(Application.isBatchMode||!SurgeryUI.PointerOverUI(at)))return at;}return new Vector2(float.NaN,float.NaN);}
        System.Collections.IEnumerator WalkHilum(Action<string> fail)
        {
            int stage=StageIndex;GetComponent<SurgeryUI>().CloseCaseReview();if(walkDetail)world.SetView("detail");yield return null;
            while(!CanAdvance)
            {
                int action=CompletedActions;SelectTool(ExpectedTool);yield return null;
                if(!TryAction(action,ExpectedTool)){fail("action "+action+" refused");yield break;}
                yield return null;
                if(stage==8&&action<8){var first=WalkPicture("8-first-vessel-"+(action+1));while(first.MoveNext())yield return first.Current;} // the clamps and ties of one vessel
            }
            if(stage==8){var border=WalkBorder(stage,fail);while(border.MoveNext())yield return border.Current;}
        }
        // What a learner can do between two parts: a tool of neither part, a press with a tool that is not the next one, back, resume, and the next tool.
        System.Collections.IEnumerator WalkBorder(int stage,Action<string> fail)
        {
            int errors=Errors,actions=CompletedActions,held=SelectedTool;string fault=null;
            void Stays(string after){if(StageIndex!=stage||Errors!=errors||CompletedActions!=actions||assisted.Contains(stage))fault??="after "+after+": stage="+StageIndex+" errors="+(Errors-errors)+" actions="+CompletedActions;}
            if(!AtBorder){fail("the finished part is not at its border");yield break;}
            for(int f=0;f<30;f++)yield return null;Stays("waiting");
            SelectTool(Gauze);yield return null;Stays("a tool of neither part");if(SelectedTool!=held)fault??="a tool of neither part was taken";
            var field=WalkFieldPoint();if(!float.IsFinite(field.x)){fail("no field point at the border");yield break;}
            if(stage==8)
            {
                int branch=HilarBranchCount-1;var knotAt=world.KnotScreenPoint(branch,2);BeginKnot(branch,2,knotAt,knotAt+world.VesselNormalForTest(branch,knotAt)*60,world.KnotSupportTension);yield return null;
                if(knot==null){fail("the last tie did not stay open");yield break;}
                SelectTool(7);yield return null;Stays("taking the scissors for the ends of the last tie");
                if(IsPractice){WalkSample(field,true,true,false);yield return null;WalkSample(field,false,false,true);yield return null;Stays("one press beside the ends of the last tie");if(knot==null)fault??="one press beside the ends closed the tie";}
                var rules=world.KnotRules;var tail=world.KnotTailPointForTest(branch,2,(rules.tagMin+rules.tagMax)/2);
                WalkSample(tail,true,true,false);yield return null;Stays("cutting the ends with the button still down");WalkSample(tail,false,false,true);
                for(int f=0;f<30&&StageIndex==stage;f++)yield return null;
                if(StageIndex!=9||SelectedTool!=7||Errors!=errors){fail("stage 9 did not follow the cut ends by itself: "+(fault??"tool="+SelectedTool));yield break;}
                Back();for(int f=0;f<30;f++)yield return null;Stays("going back");
            }
            SelectTool(stage==8?5:7);yield return null;Stays("taking a tool of this part");
            WalkSample(field,true,true,false);yield return null;WalkSample(field,false,false,true);yield return null;
            // At a finished tie the forceps give way to the tie hands (AutoThread), so neither press may start the next part.
            if(NextStageTool!=SelectedTool)Stays("a press with another tool");
            if(StageIndex==stage)
            {
                if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(JsonUtility.ToJson(CaptureProgress())))){fail("resume at the border refused");yield break;}
                for(int f=0;f<30;f++)yield return null;Stays("resume");
            }
            if(fault!=null){fail("border "+fault);yield break;}
            int next=NextStageTool;SelectTool(next);yield return null;
            if(StageIndex!=stage+1||SelectedTool!=next||Errors!=errors||assisted.Contains(stage)){fail("the next tool did not start the next part: stage="+StageIndex+" tool="+SelectedTool);yield break;}
            Debug.Log("DCL_GUIDED_WALK border "+stage+" to "+StageIndex+" tool="+ToolNames[next]+" button=no wrong-tool=stays press=stays back=stays resume=stays");
        }
        System.Collections.IEnumerator WalkStage(Action<string> fail)
        {
            int stage=StageIndex;GetComponent<SurgeryUI>().CloseCaseReview();if(walkDetail)world.SetView("detail");yield return null; // the CT window opens by itself
            if(walkExam&&stage==13){string fault=world.ExamPointerFaultForTest(out var counts);if(fault!=null){fail("skin under the pointer: "+fault);yield break;}Debug.Log("DCL_GUIDED_WALK exam pointer "+counts);}
            int stuck=0,pullFrames=0;(float over,string where) pullOver=(float.NegativeInfinity,"none");
            while(!CanAdvance)
            {
                if(SelectedTool!=ExpectedTool)SelectTool(ExpectedTool);yield return null;
                Vector2[] guide;int waited=0;
                while((guide=WalkGuide()).Length==0&&!CanAdvance){if(++waited>walkWaitFrames){fail("no guide");yield break;}yield return null;}
                if(CanAdvance)break;
                // The close view glides to the next stitch: a user aims when the picture stands still. It slows down gradually: 1 px a frame would still leave tens of pixels to go.
                for(int still=0,f=0;still<5&&f<walkWaitFrames;f++){yield return null;var now=WalkGuide();still=now.Length==guide.Length&&Vector2.Distance(now[0],guide[0])<0.05f&&Vector2.Distance(now[now.Length-1],guide[guide.Length-1])<0.05f?still+1:0;if(now.Length>0)guide=now;}
                int actions=CompletedActions;var phase=ActiveSuture.phase;
                if(walkExam&&!walkResumed&&stage==11&&actions==3)
                {
                    walkResumed=true;string saved=JsonUtility.ToJson(CaptureProgress()),shape=world.ClosureShapeForTest;int bites=ActiveSuture.bites.Length;
                    if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(saved))||StageIndex!=stage||CompletedActions!=actions||ActiveSuture.phase!=phase||ActiveSuture.bites.Length!=bites||!FreeSutureMode||JsonUtility.ToJson(CaptureProgress())!=saved){fail("resume in the middle of the row changed it");yield break;}
                    for(int f=0;f<5;f++)yield return null;if(world.ClosureShapeForTest!=shape){fail("the wound looks different after a resume in the middle of the row");yield break;}
                    Debug.Log("DCL_GUIDED_WALK resumed stage="+stage+" actions="+actions+" bites="+bites);yield return null;continue;
                }
                if(!walkExam&&walkBackStage!=stage&&stage>11&&actions==2&&phase==SuturePhase.Contact)
                {
                    // One stage back and forward again in the middle of the row leaves the stitches and the wound as they were.
                    walkBackStage=stage;string shape=world.ClosureShapeForTest;Back();for(int f=0;f<5;f++)yield return null;Advance();for(int f=0;f<5;f++)yield return null;
                    if(StageIndex!=stage||CompletedActions!=actions||world.ClosureShapeForTest!=shape){fail("a stage back and forward again changed the row");yield break;}
                    Debug.Log("DCL_GUIDED_WALK back and forward stage="+stage+" actions="+actions+" same");if(walkDetail)world.SetView("detail");yield return null;continue;
                }
                if(walkExam&&phase<=SuturePhase.Drive)SetExamDepthMillimetres(actions==2?1:actions==1?walkTooDeep:world.ExamDepthDefault*1000);
                if(!walkMistakesDone&&!walkExam&&phase==SuturePhase.Drive)
                {
                    // Let go far from the end, then press beside the stitch: neither may count, and the stitch goes on from the same phase.
                    walkMistakesDone=true;var astray=guide[0]+(guide[0]-guide[guide.Length-1]);
                    WalkSample(guide[0],true,true,false);yield return null;WalkSample(astray,false,true,false);yield return null;WalkSample(astray,false,false,true);yield return null;
                    if(CompletedActions!=actions||ActiveSuture.phase!=phase){fail("a stitch released astray was accepted");yield break;}
                    WalkSample(guide[0],true,true,false);yield return null;CancelGesture();yield return null;WalkSample(guide[guide.Length-1],false,false,true);yield return null;
                    if(CompletedActions!=actions||ActiveSuture.phase!=phase){fail("a cancelled stitch was accepted");yield break;}
                    if(SelectedTool!=ExpectedTool)SelectTool(ExpectedTool);yield return null;guide=WalkGuide();
                }
                if(phase==SuturePhase.Cut&&sutureKnot!=null)
                {
                    // The remaining throws of the knot, from side to side, as the status line asks for them.
                    SelectTool(8);yield return null;
                    for(int side=-1;sutureKnot.Throws<world.SutureKnotRules.throws;side=-side)
                    {
                        int throws=sutureKnot.Throws;var knotAt=world.SutureKnotScreenPoint;var to=knotAt+world.SutureThrowScreenDirection*(side*(world.StrokeTravelPixels+2));
                        WalkSample(knotAt,true,true,false);yield return null;WalkSample(to,false,true,false);yield return null;WalkSample(to,false,false,true);yield return null;
                        if(sutureKnot==null||sutureKnot.Throws!=throws+1){fail("knot throw "+(throws+1)+" refused");yield break;}
                    }
                    SelectTool(ExpectedTool);yield return null;guide=WalkGuide();
                }
                WalkSample(guide[0],true,true,false);yield return null;
                int count=guide.Length>1?Mathf.Max(walkSamples,guide.Length-1):0;
                for(int i=1;i<=count;i++){float at=(guide.Length-1)*(i/(float)count);int k=Mathf.Min((int)at,guide.Length-2);WalkSample(Vector2.Lerp(guide[k],guide[k+1],at-k),false,true,false);yield return null;int nth=i-count/2;/* stage 13: three pictures in a row, to see whether the thread's shadow flickers (N712) */if(nth>=0&&nth<=(stage==13?2:0)&&actions==1&&phase==SuturePhase.Approximate){var held=WalkPicture(stage+"-pull"+(nth==0?"":"-"+(nth+1)));while(held.MoveNext())yield return held.Current;}if(stage>=12&&!frameProfile){var now=stage==12?world.FasciaOverFatForTest:world.ThreadOverSkinForTest;pullFrames++;if(now.over>pullOver.over)pullOver=now;}}
                if(walkExam&&phase==SuturePhase.Drive){SetExamDepthMillimetres(0);WalkSample(guide[guide.Length-1],false,true,false);yield return null;}
                WalkSample(guide[guide.Length-1],false,false,true);
                yield return null;
                bool moved=CompletedActions!=actions||ActiveSuture.phase!=phase;walkStuck=stuck=moved?0:stuck+1;
                if(!moved)Debug.Log("DCL_GUIDED_WALK retry stage="+stage+" actions="+actions+" phase="+phase+" tool="+SelectedTool+" from="+guide[0].ToString("F0")+" to="+guide[guide.Length-1].ToString("F0")+" over-ui="+SurgeryUI.PointerOverUI(guide[0])+"/"+SurgeryUI.PointerOverUI(guide[guide.Length-1])+" status="+StatusMessage);
                if(stuck>2){fail("no progress in three tries");yield break;}
                if(StageIndex!=stage){fail("the stage changed by itself");yield break;}
            }
            float holes=world.HolesOffEdgeForTest(walkExam?1:-1)*1000;Debug.Log($"DCL_SUTURE_HOLES stage={StageIndex} off={holes:F2} mm each{world.HolesOffEachForTest}");if(holes>1.5f){fail("the holes of the stitches lie "+holes.ToString("F1")+" mm from their place in the tissue");yield break;}
            float off=world.ThreadOffTissueForTest*1000;if(off>2){fail("the thread leaves the tissue by "+off.ToString("F1")+" mm between two turns");yield break;}if(stage<13&&ActiveSuture.method==SutureMethod.Continuous){float lifted=world.LiftedThreadOffTissueForTest*1000;Debug.Log("DCL_GUIDED_WALK thread-lifted-5mm stage="+stage+" offTissueMm="+lifted.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));if(lifted<=2){fail("a thread lifted by 5 mm is not found: "+lifted.ToString("F1")+" mm");yield break;}}
            if(stage<13)Debug.Log("DCL_GUIDED_WALK thread stage="+stage+" offTissueMm="+off.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
            // The fat closes over the fascia row while the tissue is pulled together: not one frame of that may show the thread.
            if(pullFrames>0){Debug.Log("DCL_GUIDED_WALK thread-in-the-pull stage="+stage+" frames="+pullFrames+" worstMm="+(pullOver.over*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" "+pullOver.where);if(pullOver.over>0){fail("a buried thread stands above the tissue during the pull: "+pullOver.where);yield break;}}
            {var over=world.ThreadOverSkinForTest;Debug.Log("DCL_GUIDED_WALK thread-under-skin stage="+stage+" worstMm="+(over.over*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" "+over.where);if(over.over>0){fail("a buried thread stands "+(over.over*1000).ToString("F1")+" mm above the skin: "+over.where);yield break;}}
            if(walkExam)
            {
                // Every stitch came out of the tissue, went across and was pulled together, so the row between them is filled in.
                for(int i=0;i<RequiredActions;i++){var bite=ActiveSuture.Bite(i);if(bite==null||!bite.emerged||!bite.ActualAcross||bite.approximation<0.99f){fail("exam stitch "+(i+1)+" does not hold both edges: "+(bite==null?"none":JsonUtility.ToJson(bite)));yield break;}}
                // The second stitch went deeper than any wall here: its line, and no other, says that the needle passed the inner face.
                var lines=world.FreeSutureResult(ActiveSuture,CompletedActions).Split('\n');for(int i=0;i<lines.Length;i++)if(lines[i].Contains("벽 안쪽 면을 지나감")!=(i==1)){fail("exam record names the wrong stitch as passing the wall: "+lines[i]);yield break;}
                string brief=world.FreeSutureBrief(ActiveSuture,CompletedActions);if(!brief.StartsWith(lines.Length+"땀",StringComparison.Ordinal)||!brief.Contains("벽 안쪽 면을 지나감: 2번째 땀")){fail("exam summary does not match the record: "+brief);yield break;}
                Debug.Log("DCL_GUIDED_WALK exam-summary stage="+stage+" "+brief.Replace("\n"," / "));
                if(world.StitchRowCountForTest<=RequiredActions){fail("exam row not filled in: "+world.StitchRowCountForTest+" stitches");yield break;}
                // Beside a stitch whose needle never came out nothing is added: the same row with one such stitch is shorter.
                var (whole,broken,beside)=world.RowWithoutStitchForTest(2);
                Debug.Log("DCL_GUIDED_WALK exam stage="+stage+" row="+whole+" with-one-unfinished-stitch="+broken+" filled-beside-it="+beside);
                if(beside==0||broken!=whole-beside){fail("exam row filled in beside a stitch that never came out");yield break;}
                Debug.Log("DCL_GUIDED_WALK exam stage="+stage+" method="+ActiveSuture.method+" stitches="+world.StitchRowCountForTest+"\n"+world.FreeSutureResult(ActiveSuture,CompletedActions));
            }
            // On and off once, as a learner looks into the finished wound: the picture then shows what the anatomy view leaves behind.
            if(!walkDetail){ToggleAnatomy();for(int f=0;f<5;f++)yield return null;ToggleAnatomy();}
            var finished=WalkPicture(stage.ToString());while(finished.MoveNext())yield return finished.Current;
            if(stage<13){var border=WalkBorder(stage,fail);while(border.MoveNext())yield return border.Current;var begun=WalkPicture(stage+1+"-begun");while(begun.MoveNext())yield return begun.Current;}
        }
        int walkZoom=1; // pixels of a walk picture for one of the window: 3 for a close look at the learner's own view
        System.Collections.IEnumerator WalkPicture(string name)
        {
            var args=Environment.GetCommandLineArgs();int folder=Array.IndexOf(args,"-surgeryWalkPictures");if(folder<0||folder+1>=args.Length||Application.isBatchMode)yield break;
            Directory.CreateDirectory(args[folder+1]);for(float until=UnityEngine.Time.realtimeSinceStartup+1.5f;UnityEngine.Time.realtimeSinceStartup<until;)yield return null; // the view still glides for about a second after the last stitch
            ScreenCapture.CaptureScreenshot(Path.Combine(args[folder+1],PatientChoice.Current+"-"+(IsPractice?"practice":"exam")+"-"+name+(walkDetail?"-detail":"")+".png"),walkZoom);for(int f=0;f<5;f++)yield return null;
            // With -surgeryCapturePose x,y,z,qx,qy,qz,qw,fov: the same moment once more from there, through a camera of its own, so that the walk goes on undisturbed.
            int at=Array.IndexOf(args,"-surgeryCapturePose");if(at<0||at+1>=args.Length)yield break;var p=Array.ConvertAll(args[at+1].Split(','),v=>float.Parse(v,System.Globalization.CultureInfo.InvariantCulture));
            var second=new GameObject("Walk picture camera").AddComponent<Camera>();second.CopyFrom(Camera.main);second.usePhysicalProperties=false;second.lensShift=Vector2.zero;second.fieldOfView=p[7];second.depth=Camera.main.depth+1;second.transform.SetPositionAndRotation(new Vector3(p[0],p[1],p[2]),new Quaternion(p[3],p[4],p[5],p[6]));
            for(int f=0;f<5;f++)yield return null;ScreenCapture.CaptureScreenshot(Path.Combine(args[folder+1],PatientChoice.Current+"-"+name+"-pose.png"));for(int f=0;f<5;f++)yield return null;Destroy(second.gameObject);
        }
    }
}
