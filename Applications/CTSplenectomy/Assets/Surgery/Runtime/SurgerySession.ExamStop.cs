using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace DCL.Surgery
{
    // Exam mode ends when the mean pressure falls below vitals.exam_stop_below (user decision 2026-12-27, a design choice) and shows how far the operation came.
    // One reading, not rounded. No score. Practice goes on whatever the pressure. A stopped exam needs no field of its own in a save:
    // it is an exam that is complete with a pressure below the limit, in the last stage too: a vessel left open bleeds on under the closure.
    public sealed partial class SurgerySession
    {
        public bool ExamStopped=>IsComplete&&!IsPractice&&(StageIndex<Steps.Length-1||Vitals.Now.mean<Vitals.ExamStopBelow);
        // The patient stays as he was when the exam ended; only a finished operation clears the field.
        bool FieldCleared=>IsComplete&&!ExamStopped;
        public int StagesDoneByHand{get{int count=0;foreach(int stage in ActiveStages)if(!assisted.Contains(stage)&&records[stage].Count==Steps[stage].count)count++;return count;}}
        public string StopSummary{get{var now=Vitals.Now;return "평균 혈압이 "+Vitals.ExamStopBelow.ToString("0")+" mmHg 아래로 떨어져 시험을 끝냈습니다.\n단계: "+StageTitle+"\n흘린 피: 약 "+(Mathf.Round(now.lostMl/10)*10).ToString("0")+" mL (전체 혈액의 "+(now.lostFraction*100).ToString("0")+"%)\n피가 나는 혈관: "+OpenVessels+"개"+VesselResult("\n")+ClosureResult("\n\n배를 닫기 전 확인\n")+"\n\n교육용 모형이 계산한 값이며 점수가 아닙니다.";}}
        int OpenVessels{get{int count=0;for(int b=0;b<flows.Length;b++)if(FlowOf(b)!=VesselFlow.Closed)count++;return count;}}

        // For the end page, in practice too. Empty when no blood was lost, and for a stopped exam, whose own summary tells it.
        public string PatientResult=>ExamStopped?"":VitalsSummary("<b>환자 상태</b>\n");
        string VitalsSummary(string title)
        {
            if(Vitals.LostMl<=0)return "";var now=Vitals.Now;int danger=Mathf.RoundToInt(Vitals.DangerSeconds);
            return title+"흘린 피 약 "+Tens(now.lostMl)+" mL (전체 혈액의 "+(now.lostFraction*100).ToString("0")+"%) · 받은 수액 약 "+Tens(Vitals.FluidGivenMl)+" mL\n가장 낮은 평균 혈압 "+Vitals.LowestMean.ToString("0")+" mmHg · 위험했던 시간 "+danger/60+"분 "+danger%60+"초\n교육용 모형이 계산한 값입니다.";
        }
        static string Tens(float ml)=>(Mathf.Round(ml/10)*10).ToString("0");
        void GiveFluid(float seconds)
        {
            bool ran=Vitals.FluidRunning;Vitals.Anaesthetist(seconds,OpenVessels>0);if(Vitals.FluidRunning==ran)return;
            if(!ran)Log("마취","마취 담당이 수액을 줍니다 · 평균 혈압 "+Vitals.Now.mean.ToString("0")+" mmHg");
            Debug.Log("DCL_VITALS_FLUID "+(ran?"stop":"start")+" given="+Vitals.FluidGivenMl.ToString("0")+"mL mean="+Vitals.Now.mean.ToString("0.00")+" open="+OpenVessels);
        }

        float bledFor;VitalsLevel toldLevel;
        // After every step of the vital signs. bledFor: seconds since the first blood was lost, for the log only.
        void WatchPressure(float seconds)
        {
            if(Vitals.LostMl<=0){bledFor=0;toldLevel=VitalsLevel.Stable;return;}
            bledFor+=seconds;var now=Vitals.Now;
            if(now.level!=toldLevel){toldLevel=now.level;Debug.Log("DCL_VITALS_LEVEL "+now.level+" bled="+bledFor.ToString("0.0")+"s mean="+now.mean.ToString("0.00")+" lost="+now.lostMl.ToString("0")+"mL open="+OpenVessels);}
            if(!IsPractice&&now.mean<Vitals.ExamStopBelow)StopExam(now);
        }
        void StopExam(VitalsReading now)
        {
            LeaveSutureKnot();FinishKnot();CancelGesture(false);TickStageClock();CTViewer.Pause();IsReviewOpen=false;ShowAnatomy=false;SelectedTool=-1;
            Log("시험 중단","환자 위험으로 중단 · 평균 혈압 "+Vitals.ExamStopBelow.ToString("0")+" mmHg 미만 · 흘린 피 약 "+(Mathf.Round(now.lostMl/10)*10).ToString("0")+" mL");
            Debug.Log("DCL_EXAM_STOPPED bled="+bledFor.ToString("0.0")+"s mean="+now.mean.ToString("0.00")+" lost="+now.lostMl.ToString("0")+"mL open="+OpenVessels+" stage="+StageIndex);
            IsComplete=true;StatusMessage="환자 위험으로 중단";Refresh();SaveReport();SaveProgress();
        }

        void RunExamStopSelfTest()
        {
            void Need(bool ok,string what){if(!ok)throw new Exception("Exam stop: "+what+" mean="+Vitals.Now.mean+" stage="+StageIndex+" status="+StatusMessage);}
            void CutAt(int branch){if(knot!=null)FinishKnot();SelectTool(7);var p=world.VesselScreenPointForTest(branch,.7f);PointerStrokeForTest(p,p);ShowHilarBleeding();}
            float Until(){float t=0;while(!IsComplete&&t<3600){TickVitals(.5f);t+=.5f;}return t;}
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();TickVitals(3600);Need(!IsComplete,"an exam without bleeding goes on");
            TakeVesselForTest(3);CutAt(3);Need(hilar[3].Bleeding,"one vessel open");float one=Until();
            Need(ExamStopped&&StageIndex==8&&Vitals.Now.mean<Vitals.ExamStopBelow&&Vitals.Now.mean>Vitals.ExamStopBelow-1&&!world.SpleenRemoved&&world.VisibleBleedCount==1,"one open vessel ends the exam, and the field stays as it was");
            float lost=Vitals.LostMl;TickVitals(60);Advance();SelectTool(5);Need(Vitals.LostMl==lost&&StageIndex==8&&IsComplete&&StopSummary.Contains("1개"),"nothing goes on after the end");
            var kept=JsonUtility.ToJson(CaptureProgress());Need(RestoreProgress(JsonUtility.FromJson<SavedPractice>(kept))&&ExamStopped,"a stopped exam is kept");Refresh();
            {var foreign=JsonUtility.FromJson<SavedPractice>(kept);foreign.vitals.mean=Vitals.ExamStopBelow+5;Need(!RestoreProgress(foreign),"a save that ends early without the low pressure is refused");}
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();TakeVesselForTest(3);CutAt(3);TakeVesselForTest(1);CutAt(1);Need(hilar[1].Bleeding&&hilar[3].Bleeding,"two vessels open");float two=Until();Need(ExamStopped&&two<one,"two open vessels end it sooner");
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();TakeVesselForTest(3);CutAt(3);while(Vitals.Now.level!=VitalsLevel.Danger)TickVitals(.5f);TakeVesselForTest(3);ReligateForTest(3,.3f);Need(Vitals.FluidGivenMl==0,"no fluid while it bled");float tied=Vitals.Now.mean;for(int i=0;i<1800;i++)TickVitals(1);Need(!IsComplete&&!hilar[3].Bleeding,"tied in time, the exam goes on");Need(Vitals.FluidGivenMl>100&&!Vitals.FluidRunning&&Vitals.Now.mean>tied&&VitalsSummary("").Contains("위험했던 시간"),"the anaesthetist gives one dose and the pressure comes back in part");
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();Need(!IsComplete,"practice starts");
            Debug.Log("DCL_EXAM_STOP_SELF_TEST PASS no-bleeding-goes-on,one-vessel-ends="+one.ToString("0")+"s,two-vessels-end="+two.ToString("0")+"s,field-kept,nothing-after-the-end,save-kept,false-save-refused,tied-in-time-goes-on,fluid");
        }

        // -surgeryBleedWalk <1|2>: an exam in which this many vessels are cut untied and nothing is done about it, in real time to the end. For the times on the log.
        // -surgeryBleedWalk <1|2> quick: ten more half seconds of bleeding in every frame, for a picture of the result page.
        // -surgeryBleedWalk 1 tie: the vessel is tied again once the pressure is in danger, for a picture of the fluid.
        // -surgeryBleedWalk 1 tie end [practice]: then every stage is passed to the end, for a picture of the results after blood loss, and of the blood mark in stage 10.
        // -surgeryBleedWalk 1 tie pace: GPU time of the pooled blood, ten pairs with and without the pool in one run.
        // -surgeryBleedWalk 1 loss: only the test of stage 10, with the loss of a pressed and of a free vessel end; the whole self-test holds it too.
        // -surgeryBleedWalk 1 early: only the test of vessels cut before their turn, with the height of the pool.
        // -surgeryBleedWalk 1 closure: only the tests of the exam that is stopped, and of the closure without the checks of stage 10.
        // -surgeryBleedWalk 1 open: an exam in which one vessel is left untied and the abdomen is closed over it without a check, stitch by stitch, to the end (OpenWalk). With finish: the last layers are passed at once, before the pressure ends the exam.
        // With practice: a guided operation, where a vessel bleeds only when the learner asks for the bleeding exercise of the haemostasis stage.
        System.Collections.IEnumerator BleedWalk(int vessels,bool quick,bool tie,bool end,bool practice)
        {
            replayingInput=walking=true;if(Application.isBatchMode)SurgeryUI.ReplayOverUI=1;for(int f=0;f<30;f++)yield return null;
            bool Asked(string word)=>Array.IndexOf(Environment.GetCommandLineArgs(),word)>=0;if(Asked("open")){var open=OpenWalk();while(open.MoveNext())yield return open.Current;yield break;}
            bool early=Asked("early"),closure=Asked("closure");if(early||closure||Asked("loss")){int code=0;selfTesting=true;try{if(early)RunEarlyCutSelfTest();else if(closure){RunExamStopSelfTest();RunExamClosureSelfTest();}else RunHemostasisSelfTest();}catch(Exception e){code=1;Debug.LogException(e);}Debug.Log("DCL_BLEED_WALK "+(code==0?"PASS":"FAIL")+(early?" early cut test":closure?" exam closure test":" stage 10 test"));QuitSelfTest(code);yield break;}
            Begin(practice);yield return null;while(StageIndex<8&&!IsComplete){Advance();yield return null;}GetComponent<SurgeryUI>().CloseCaseReview();yield return null;
            int[] order={3,1};if(practice){while(StageIndex<10&&!IsComplete){Advance();yield return null;}ForceBleed();if(!HemostasisActive){Debug.LogError("DCL_BLEED_WALK FAIL the exercise did not start: "+StatusMessage);QuitSelfTest(1);yield break;}}
            for(int i=0;!practice&&i<Mathf.Clamp(vessels,1,2);i++)
            {
                TakeVesselForTest(order[i]);SelectTool(7);yield return null;var at=world.VesselScreenPointForTest(order[i],.7f);WalkSample(at,true,true,false);yield return null;WalkSample(at,false,false,true);yield return null;
                if(!hilar[order[i]].Bleeding){Debug.LogError("DCL_BLEED_WALK FAIL vessel "+order[i]+" was not cut: "+StatusMessage);QuitSelfTest(1);yield break;}
            }
            if(tie&&Array.IndexOf(Environment.GetCommandLineArgs(),"close")>=0)
            {
                // -surgeryBleedWalk 1 tie close: the vessel just cut, after half a minute, under the gauze and with the gauze taken off, in three times the pixels.
                // With practice: the same at the vessel end of stage 10.
                walkZoom=3;System.Collections.IEnumerator Look(string name){world.MoveInstrument(new Vector2(Screen.width*.3f,Screen.height*.1f),SelectedTool,false);return WalkPicture(name);}
                var look=Look("close-cut");while(look.MoveNext())yield return look.Current;for(int i=0;i<60;i++)TickVitals(.5f);look=Look("close-half-minute");while(look.MoveNext())yield return look.Current;
                if(!practice){world.TickBloodForTest();/* the half minute passed within one frame: without pictures, which let frames go by, the pool still stood where it was at the cut */bool fits=world.PoolMatchesForTest(out var pool);float shift=world.HollowShiftForTest();fits&=Mathf.Abs(shift)<=.001f;Debug.Log("DCL_BLEED_WALK "+(fits?"PASS":"FAIL")+" pool "+pool+" moves by "+(shift*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" mm if measured after the cut");if(!fits){QuitSelfTest(1);yield break;}}
                int vessel=practice?ActiveSite.Branch:order[0],held=0;SelectTool(Gauze);var on=practice?world.StumpScreenPoint(vessel):world.VesselScreenPointForTest(vessel,.6f);WalkSample(on,true,true,false);for(int f=0;f<30;f++){yield return null;WalkSample(on,false,true,false);}
                Debug.Log("DCL_BLEED_WALK pressed="+(PressedVessel==vessel)+" flow="+FlowOf(vessel));foreach(var (name,seconds) in practice?new[]{("close-pressed",1),("close-soaked",12)}:new[]{("close-pressed",3),("close-soaked",30)})
                {
                    for(int i=0;i<seconds;i++)TickVitals(1);held+=seconds;if(practice)hemostasisClockForTest=hemostasisStart+held;Debug.Log("DCL_BLEED_WALK "+name+" gauzeMl="+GauzeBlood.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
                    look=WalkPicture(name);while(look.MoveNext()){WalkSample(on,false,true,false);yield return look.Current;}
                }
                WalkSample(on,false,false,true);hemostasisClockForTest=-1;look=Look("close-released");while(look.MoveNext())yield return look.Current;walkZoom=1;
            }
            if(tie)
            {
                for(int i=0;i<7200&&Vitals.Now.level!=VitalsLevel.Danger;i++)TickVitals(.5f);if(practice)AssistHemostasis();else{TakeVesselForTest(order[0]);ReligateForTest(order[0],.3f);}float low=Vitals.Now.mean;for(int i=0;i<400;i++)TickVitals(1);Refresh();
                bool running=Vitals.FluidRunning;var shot=WalkPicture("fluid");while(shot.MoveNext())yield return shot.Current;
                Debug.Log("DCL_BLEED_WALK "+(running&&!IsComplete&&Vitals.Now.mean>low?"PASS":"FAIL")+" fluid given="+Vitals.FluidGivenMl.ToString("0")+" mean="+low.ToString("0.0")+">"+Vitals.Now.mean.ToString("0.0")+VitalsSummary(" ").Replace("\n"," / "));
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"pace")>=0)
                {
                    // On and off change every 20 frames: the clock of the GPU wanders by several ms within seconds, so longer blocks measured the clock.
                    // The pool is clear and writes no depth, so ten of them in one place cost ten times as much; the difference divided by ten is steadier than that of one.
                    // A release build counts no draw calls: the number of sheets the camera saw is logged and both states are pictured, to show that all ten are drawn.
                    const int Copies=10;var sheets=new List<Renderer>{world.BloodSheetForTest};while(sheets.Count<Copies)sheets.Add(Instantiate(sheets[0].gameObject,sheets[0].transform.parent).GetComponent<Renderer>());var seen=new int[2];
                    var pairs=new List<float>();var all=new List<float>();var timing=new FrameTiming[1];float Middle(List<float> v){v.Sort();return v.Count==0?-1:(v[(v.Count-1)/2]+v[v.Count/2])/2;}
                    for(int pair=0;pair<10;pair++)
                    {
                        var ms=new[]{new List<float>(),new List<float>()};
                        for(int block=0;block<16;block++)
                        {
                            int off=(block+block/2+pair)%2;foreach(var sheet in sheets)sheet.forceRenderingOff=off==1;
                            for(int f=0;f<20;f++){yield return null;FrameTimingManager.CaptureFrameTimings();if(f>=8&&FrameTimingManager.GetLatestTimings(1,timing)==1)ms[off].Add((float)timing[0].gpuFrameTime);}
                            seen[off]=sheets.Count(x=>x.isVisible&&!x.forceRenderingOff);
                        }
                        float on=Middle(ms[0]);all.Add(on);pairs.Add(on-Middle(ms[1]));
                    }
                    foreach(var (name,shown) in new[]{("pool-none",0),("pool-one",1),("pool-ten",Copies)}){for(int i=0;i<Copies;i++)sheets[i].forceRenderingOff=i>=shown;for(int f=0;f<3;f++)yield return null;shot=WalkPicture(name);while(shot.MoveNext())yield return shot.Current;}
                    for(int i=1;i<Copies;i++)Destroy(sheets[i].gameObject);sheets[0].forceRenderingOff=false;string each=string.Join(" ",pairs.Select(x=>x.ToString("+0.00;-0.00")));
                    Debug.Log("DCL_BLOOD_PACE drawn="+Middle(all).ToString("0.00")+" ten pools="+Middle(pairs).ToString("+0.00;-0.00")+" ms, sheets seen "+seen[0]+" and "+seen[1]+", pairs "+each);
                }
                if(end)
                {
                    for(int guard=0;!IsComplete&&guard<StageCount;guard++){if(FreeSutureMode)for(int i=0;i<RequiredActions;i++)completed.Add(i);Advance();for(int f=0;f<5;f++)yield return null;
                        if(StageIndex==10)foreach(var (name,fill) in new[]{("mark",0f),("wash-1",.25f),("wash-2",.5f),("wash-3",.75f),("wash-4",1f),("wash-5",.5f),("mark-washed",0f)}) // the mark that blood left on the organs: before, while the saline rises and falls, and after
                        {world.WashForTest(fill);
                            // The water line from frame to frame while the saline rises: does it flicker?
                            var given=Environment.GetCommandLineArgs();int at=Array.IndexOf(given,"-surgeryWalkPictures")+1;
                            for(int q=0;name=="wash-3"&&at>0&&at<given.Length&&q<10;q++)
                            {
                                world.WashForTest(.5f+.0055f*q);yield return null;
                                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(given[at],"flow-"+q+".png"));yield return null;
                            }
                            world.WashForTest(fill);
                            for(int f=0;f<(name=="mark"?90:20);f++)yield return null;shot=WalkPicture(name);while(shot.MoveNext())yield return shot.Current;}}
                    for(int f=0;f<30;f++)yield return null;shot=WalkPicture("result-after-bleeding");while(shot.MoveNext())yield return shot.Current;
                    running&=IsComplete&&!ExamStopped&&PatientResult.Length>0;Debug.Log("DCL_BLEED_WALK "+(running?"PASS":"FAIL")+" result practice="+practice+" complete="+IsComplete+" stage="+StageIndex+PatientResult.Replace("\n"," / "));
                }
                replayingInput=walking=false;replayPointer=null;QuitSelfTest(running?0:1);yield break;
            }
            float start=Time.realtimeSinceStartup;Debug.Log("DCL_BLEED_WALK cut vessels="+vessels);while(!IsComplete&&Time.realtimeSinceStartup-start<1500){for(int i=0;quick&&i<10;i++)TickVitals(.5f);yield return null;}
            float took=Time.realtimeSinceStartup-start;for(int f=0;f<30;f++)yield return null;var picture=WalkPicture("exam-stopped-"+vessels);while(picture.MoveNext())yield return picture.Current;
            Debug.Log("DCL_BLEED_WALK "+(ExamStopped?"PASS":"FAIL")+" vessels="+vessels+(quick?" quick":"")+" seconds="+took.ToString("0.0")+" patient="+(PatientChoice.IsPharaoh?"pharaoh":"golden"));replayingInput=walking=false;replayPointer=null;QuitSelfTest(ExamStopped?0:1);
        }
    }
}
