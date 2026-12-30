using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DCL.Surgery
{
    // Exam mode lets the learner close the abdomen without the checks of stage 10, and take the spleen out while a cut vessel is still open
    // (plan A5, user 2026-12-27: any anatomically possible order, with its consequence shown). Nothing warns before it; the vessels go on bleeding
    // and the result page says what was left out. Until the fascia is closed the way back is open. Practice fills in what is missing, as before.
    public sealed partial class SurgerySession
    {
        bool EveryVesselCut{get{foreach(var v in hilar)if(v.Cut<0)return false;return true;}}
        /// <summary>A vessel was still open when the spleen came out.</summary>
        internal bool LeftOpen=>!IsPractice&&StageIndex>=10&&Array.Exists(hilar,v=>v.Bleeding);
        /// <summary>The next stage opens with this one unfinished, and nothing is filled in.</summary>
        public bool LeavesUnfinished=>!IsPractice&&!IsHome&&!IsComplete&&!CanAdvance&&(StageIndex==10||(StageIndex==8||StageIndex==9)&&EveryVesselCut);
        // The needle holder taken up in stage 10 starts the closure, checked or not.
        bool TakeNeedleToClose(int tool)
        {
            if(IsPractice||IsHome||IsComplete||StageIndex!=10||tool!=8||!Flows)return false;
            StartNextStage(tool);return true;
        }
        // Back from an unfinished fascia into the abdomen: the stitches are taken out again. Returns why there is no way back, or null.
        string WayBack()
        {
            if(IsPractice)return null;
            if(ExamStopped)return "환자 위험으로 중단한 시험은 되돌릴 수 없습니다.";
            if(StageIndex==11&&records[11].Count==Steps[11].count)return "복벽을 모두 닫아 배 안을 다시 볼 수 없습니다.";
            if(StageIndex==10&&hilar.Any(v=>v.Bleeding))return "비장을 이미 들어내 앞 과정으로 돌아갈 수 없습니다.";
            return null;
        }
        // True when there were stitches to take out.
        bool OpenFasciaAgain()
        {
            if(IsPractice||StageIndex!=11||records[11].Count==0&&FascialSuture.phase==SuturePhase.Contact)return false;
            Log("진행","놓은 땀 "+records[11].Count+"개를 풀고 배 안을 다시 봄");records[11].Clear();assisted.Remove(11);
            FascialSuture=SutureStandard.DeepLayer();FascialSuture.free=true;FascialSuture.depth=world.NeedleDepth(11);return true;
        }
        HemostasisSite SiteOf(int branch)=>StageIndex>=10?Sites?.Find(s=>s.Branch==branch):null;
        // From stage 10 on the site tells how the vessel stands, before that the vessel itself.
        string VesselState(int branch)
        {
            var site=SiteOf(branch);var v=hilar[branch];
            if(site==null)return v.ClampedAt>=0?", 겸자로 잡아 둠":v.Bleeding?", 피가 나는 상태":"";
            return !site.Bleeding?v.Bleeding?", 비장을 들어낸 뒤 지혈함":"":site.Step==HemostasisStep.Coagulate?", 겸자로 잡아 둠":", 피가 나는 상태";
        }
        // What was left out before the closure and what came of it. Facts of this run only; no score and no clinical number.
        string ClosureResult(string title,string after="")
        {
            if(IsPractice||StageIndex<11)return "";var lines=new List<string>();
            string Vessels(Func<HemostasisSite,bool> which)=>Sites==null?"":string.Join("·",Sites.Where(which).OrderBy(s=>s.Branch).Select(s=>(s.Branch+1).ToString()));
            string open=Vessels(s=>s.Bleeding&&s.Step!=HemostasisStep.Coagulate),held=Vessels(s=>s.Step==HemostasisStep.Coagulate);
            if(open!="")lines.Add("혈관 "+open+": 피가 나는 채로 봉합함");
            if(held!="")lines.Add("혈관 "+held+": 지혈 겸자를 배 안에 둔 채 봉합함");
            if(!records[10].Contains(0))lines.Add("혈관 끝과 배 안을 다시 확인하지 않음"+(open==""&&held==""?" (피 나는 혈관은 없었음)":""));
            if(!records[10].Contains(1))lines.Add("거즈·기구 계수를 하지 않음: 배 안에 남은 것이 없는지 알 수 없음");
            if(!records[10].Contains(2))lines.Add("검체를 확인하지 않음: 비장이 모두 나왔는지 알 수 없음");
            return lines.Count==0?"":title+string.Join("\n",lines)+after;
        }

        // One stitch of the exam as the walk makes it, along the planned places; for the self-test only.
        void FreeStitchForTest(int action)
        {
            for(int step=0;step<8&&CompletedActions==action;step++)
            {
                if(ActiveSuture.phase<=SuturePhase.Drive)SetExamDepthMillimetres(world.ExamDepthDefault*1000);SelectTool(ExpectedTool);bool drive=ActiveSuture.phase==SuturePhase.Drive;
                var path=world.ExamStitchPath(ActiveSuture.phase,0,false);if(path.Length==0||!BeginSuture(path[0]))throw new Exception("Exam stitch "+(action+1)+" did not begin: phase="+ActiveSuture.phase+" "+StatusMessage);
                foreach(var p in path)world.ShowGesture(p,0);var end=path[path.Length-1];if(drive){SetExamDepthMillimetres(0);world.ShowGesture(end,0);}
                if(!FinishSuture(end))throw new Exception("Exam stitch "+(action+1)+" was refused: phase="+ActiveSuture.phase+" "+StatusMessage);
            }
        }
        // -surgeryBleedWalk 1 open: three vessels tied and one left untied, all cut, the needle holder taken up without a check, the fascia closed stitch by
        // stitch over the open vessel with a resume in between (WalkStage), and the subcutis, until the pressure ends the exam. Each step through the pointer.
        System.Collections.IEnumerator OpenWalk()
        {
            string fault=null;void Check(bool ok,string what){if(!ok&&fault==null)fault=what+" stage="+StageIndex+" actions="+CompletedActions+" status="+StatusMessage;}
            walkExam=true;Begin(false);yield return null;while(StageIndex<8){Advance();yield return null;}GetComponent<SurgeryUI>().CloseCaseReview();yield return null;
            int per=HilarBranch.ControlSubsteps;foreach(int b in new[]{0,1,2}){TakeVesselForTest(b);while(fault==null&&HilarBranch.DoneIn(completed,b,per)<per){SelectTool(ExpectedTool);Check(TryAction(NextAction,ExpectedTool),"tie refused");yield return null;}}
            foreach(int b in new[]{0,1,2,3}){if(knot!=null)FinishKnot();SelectTool(7);yield return null;var at=world.VesselScreenPointForTest(b,b==3?.7f:world.HilarDivisionFraction(b));WalkSample(at,true,true,false);yield return null;WalkSample(at,false,false,true);yield return null;}
            Check(EveryVesselCut&&hilar[3].Bleeding,"four vessels cut, one untied");Advance();yield return null;Advance();for(int f=0;f<30;f++)yield return null;Check(StageIndex==10&&HemostasisActive,"stage 10 with an open vessel");
            var shot=WalkPicture("open-10");while(shot.MoveNext())yield return shot.Current;
            float mean=Vitals.Now.mean,lost=Vitals.LostMl;for(int i=0;i<240;i++)TickVitals(.5f);for(int f=0;f<30;f++)yield return null;shot=WalkPicture("open-10-later");while(shot.MoveNext())yield return shot.Current;SelectTool(8);yield return null;Check(StageIndex==11&&!assisted.Contains(10)&&SelectedTool==8,"the needle holder starts the closure");for(int f=0;f<60;f++)yield return null;
            shot=WalkPicture("open-11");while(shot.MoveNext())yield return shot.Current;
            var row=WalkStage(f=>Check(false,f));while(fault==null&&row.MoveNext())yield return row.Current;
            // The walk through the fascia ends with the needle taken up for the next layer.
            Check(StageIndex==12&&records[11].Count==Steps[11].count&&Vitals.LostMl>lost,"fascia closed over the open vessel");for(int f=0;f<60;f++)yield return null;
            shot=WalkPicture("open-12");while(shot.MoveNext())yield return shot.Current;float before=Vitals.LostMl,at11=Vitals.Now.mean;
            bool finish=Array.IndexOf(Environment.GetCommandLineArgs(),"finish")>=0;
            for(float t=0;!finish&&!IsComplete&&t<3600;t+=.5f){TickVitals(.5f);if((int)(t*2)%20==0)yield return null;}
            while(finish&&fault==null&&!IsComplete){while(!CanAdvance&&fault==null){int at=CompletedActions;FreeStitchForTest(at);Check(CompletedActions==at+1,"stitch");}Advance();yield return null;}
            for(int f=0;f<30;f++)yield return null;if(finish)Check(IsComplete&&!ExamStopped&&Vitals.Now.mean>40&&ExamSummary.IndexOf("혈관 4: 피가 나는 채로 봉합함",StringComparison.Ordinal)==ExamSummary.IndexOf('\n')+1,"finished with the vessel open, and the result says so first");
            else Check(ExamStopped&&StageIndex==12&&at11<mean&&Vitals.LostMl>before,"the pressure ends the exam during the closure");
            Check(ExamSummary.Contains("혈관 4: 피가 나는 채로 봉합함")&&ExamSummary.Contains("계수를 하지 않음"),"the result names what was left out");shot=WalkPicture("open-result");while(shot.MoveNext())yield return shot.Current;
            Debug.Log("DCL_OPEN_WALK "+(fault==null?"PASS":"FAIL "+fault)+" mean="+mean.ToString("0.0")+">"+at11.ToString("0.0")+">"+Vitals.Now.mean.ToString("0.0")+" lost="+lost.ToString("0")+">"+before.ToString("0")+">"+Vitals.LostMl.ToString("0")+" result="+ExamSummary.Replace("\n"," / "));
            replayingInput=walking=walkExam=false;replayPointer=null;QuitSelfTest(fault==null?0:1);
        }
        // Exam: one vessel cut untied, spleen out, closed without a check; and the same with the way back taken. Practice stays closed to all of it.
        void RunExamClosureSelfTest()
        {
            void Need(bool ok,string what){if(!ok)throw new Exception("Exam closure: "+what+" stage="+StageIndex+" actions="+CompletedActions+" mean="+Vitals.Now.mean+" lost="+Vitals.LostMl+" status="+StatusMessage+" result="+ClosureResult(""));}
            void Kept(string when){var kept=JsonUtility.ToJson(CaptureProgress());float had=Vitals.LostMl;Need(RestoreProgress(JsonUtility.FromJson<SavedPractice>(kept)),"save refused "+when);Refresh();Need(JsonUtility.ToJson(CaptureProgress())==kept&&Vitals.LostMl==had,"save changed "+when);}
            void Stitches(int count){for(int i=0;i<count;i++){int at=CompletedActions;FreeStitchForTest(at);Need(CompletedActions==at+1,"stitch "+(at+1));}}
            void OpenOne()
            {
                Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();int per=HilarBranch.ControlSubsteps;
                foreach(int b in new[]{0,1,2}){TakeVesselForTest(b);while(HilarBranch.DoneIn(completed,b,per)<per)HilarSubstepForTest(NextAction);}
                foreach(int b in new[]{0,1,2,3}){if(knot!=null)FinishKnot();SelectTool(7);var p=world.VesselScreenPointForTest(b,b==3?.7f:world.HilarDivisionFraction(b));PointerStrokeForTest(p,p);}
                Need(EveryVesselCut&&hilar[3].Bleeding&&!hilar[0].Bleeding&&StageIndex==8,"three tied vessels and an untied one cut");
            }
            OpenOne();Kept("in stage 8");Need(LeavesUnfinished,"way on with an open vessel");Advance();Need(StageIndex==9&&!assisted.Contains(8)&&hilar[3].Bleeding,"stage 8 left as it is");Kept("in stage 9");
            float mean=Vitals.Now.mean;TickVitals(20);Advance();Need(StageIndex==10&&!assisted.Contains(9)&&world.SpleenRemoved&&HemostasisActive&&ActiveSite.Branch==3&&FlowOf(3)==VesselFlow.Open,"spleen out while a vessel bleeds");ShowHemostasis();world.TickBloodForTest();Need(world.VisibleHemostasisBleeds==1&&world.BloodLevelForTest>-1&&world.PoolMatchesForTest(out _),"open end and pool shown");Kept("in stage 10");
            string words=Instruction+ProcedureDetail;Need(!words.Contains("거즈로")&&!words.Contains("겸자"),"no answer given away: "+words);
            Back();Need(StageIndex==10,"back past the taken-out spleen");TickVitals(20);float lost=Vitals.LostMl;Advance();Need(StageIndex==11&&!assisted.Contains(10)&&records[10].Count==0,"closure without a check");
            TickVitals(20);Need(Vitals.LostMl>lost&&Vitals.Now.mean<mean&&FlowOf(3)==VesselFlow.Open,"blood goes on during the closure");world.TickBloodForTest();Need(world.PoolMatchesForTest(out var pool),"the pool under the closure: "+pool);Kept("in the fascia");
            Stitches(2);Kept("with two stitches");lost=Vitals.LostMl;Back();Need(StageIndex==10&&records[11].Count==0&&FascialSuture.bites.Length==0&&HemostasisActive&&StatusMessage.StartsWith("놓은 땀을 풀고",StringComparison.Ordinal),"back into the abdomen");
            Advance();Stitches(RequiredActions);Need(CanAdvance,"fascia closed");Back();Need(StageIndex==11&&CompletedActions==RequiredActions,"no way back once the fascia is closed");
            Advance();TickVitals(5);Need(StageIndex==12&&Vitals.LostMl>lost,"blood goes on under the closed fascia");Kept("in the subcutis with a vessel open");
            {var foreign=CaptureProgress();foreign.practice=true;foreach(var state in new[]{foreign.skinSuture,foreign.fasciaSuture,foreign.subcutisSuture}){state.free=false;state.bites=Array.Empty<FreeSutureBite>();}Need(!RestoreProgress(foreign),"a practice save with an open vessel in the closure was accepted");}
            string result=ClosureResult("");Need(result.Contains("혈관 4: 피가 나는 채로 봉합함")&&result.Contains("계수를 하지 않음")&&result.Contains("검체를 확인하지 않음")&&!result.Contains("없었음"),"result names what was left out");
            Need(VesselResult("").Contains("혈관 4: 묶지 않음, 피가 나는 상태"),"result of the open vessel: "+VesselResult(""));
            Stitches(RequiredActions);Advance();Stitches(2);Need(StageIndex==13,"skin");float t=0;while(!IsComplete&&t<3600){TickVitals(.5f);t+=.5f;}
            Need(ExamStopped&&StageIndex==13&&ExamSummary.Contains("혈관 4: 피가 나는 채로 봉합함")&&ExamSummary.StartsWith("평균 혈압이",StringComparison.Ordinal),"the exam ends in the last stage too");Kept("after the end");Need(ExamStopped,"a stopped exam is kept");
            // The same operation, the vessel stopped on the way back, and only the count made.
            OpenOne();Advance();Advance();Advance();Need(StageIndex==11,"closure begun");Back();while(HemostasisActive){if(ActiveSite.Step==HemostasisStep.Press)ActiveSite.Press(world.PressHoldSeconds,0,world.PressHoldSeconds,world.StrokeTravelPixels,out _);else if(ActiveSite.Step==HemostasisStep.Clamp)ActiveSite.Clamp(true,out _);else ActiveSite.Coagulate(true,true,out _);}
            Need(IsChecklistStage&&ConfirmChecklist(1)&&LeavesUnfinished,"count made, two checks left");Kept("with one check");lost=Vitals.LostMl;Advance();for(int s=11;s<=13;s++){Stitches(RequiredActions);TickVitals(20);Advance();}
            Need(IsComplete&&!ExamStopped&&Vitals.LostMl==lost,"operation finished without more blood");result=ExamSummary;Need(result.Contains("피 나는 혈관은 없었음")&&!result.Contains("계수를")&&result.Contains("검체를 확인하지 않음")&&result.Contains("비장을 들어낸 뒤 지혈함")&&!result.Contains("피가 나는 채로")&&StagesDoneByHand<StageCount-AssistedStages,"result of a stopped vessel: "+result);Kept("of the finished exam");
            // Practice: the next stage fills in what is missing.
            Restart();Begin(true);while(StageIndex<10)AdvanceSelfTest();Need(!LeavesUnfinished,"practice leaves nothing unfinished");Advance();Need(StageIndex==11&&assisted.Contains(10)&&ClosureResult("")=="","practice fills in the checks");Back();Need(StageIndex==10,"practice goes back");
            Debug.Log("DCL_EXAM_CLOSURE_SELF_TEST PASS spleen-out-with-an-open-vessel,closed-without-a-check,blood-goes-on,back-takes-the-stitches-out,no-way-back-after-the-fascia,saves-kept,practice-save-refused,ends-in-the-last-stage,stopped-on-the-way-back,left-out-named,practice-unchanged");
        }
    }
}
