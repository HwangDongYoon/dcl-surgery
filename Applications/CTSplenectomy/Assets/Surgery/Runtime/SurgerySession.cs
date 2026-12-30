using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DCL.Surgery
{
    // Workflow completion records simulator actions, never clinical competence.
    public sealed partial class SurgerySession : MonoBehaviour
    {
        public static SurgerySession Instance { get; private set; }
        public event Action Changed;
        public string CaseTitle => "보리 · CT 66053 · 가상 비장 종양";
        public CTVolumeViewer CTViewer {get;private set;}
        public bool IsReviewOpen {get;set;}
        static readonly int[] ActiveStages={0,1,3,4,5,6,7,8,9,10,11,12,13};
        public int StageOrdinal=>Array.IndexOf(ActiveStages,StageIndex);
        public int AssistedStages{get{int count=0;foreach(int stage in ActiveStages)if(assisted.Contains(stage))count++;return count;}}
        public bool IsChecklistStage=>StageIndex==0||StageIndex==1||StageIndex==10&&!HemostasisActive;
        public bool HasSavedSession=>File.Exists(SnapshotPath);
        public string[] ChecklistItems=>StageIndex==0?new[]{"병력·환축 확인","CT 영상 확인","가상 병변 위치 확인"}:StageIndex==1?new[]{"체위와 수술부위 확인","모니터링 준비 확인","멸균 기구·작업영역 확인"}:new[]{"몸에 남은 혈관 끝과 배 안을 다시 확인","거즈·기구 계수 확인","검체 확인"};
        public bool ShowGuides {get;private set;}=true;
        public bool IsDrapeStage=>StageIndex==4;
        public SutureClosureState SkinSuture {get;private set;}=new SutureClosureState();
        public SutureClosureState FascialSuture {get;private set;}=SutureStandard.DeepLayer();
        public SutureClosureState SubcutaneousSuture {get;private set;}=SutureStandard.DeepLayer();
        public bool FreeSutureMode=>!IsPractice&&StageIndex>=11&&!IsHome&&!IsComplete;
        public float ExamDepthMillimetres=>ActiveSuture.depth*1000;
        public float ExamDepthMaximumMillimetres=>world.ExamDepthMaximum*1000;
        public void SetExamDepthMillimetres(float value)
        {if(BlockRenderFault())return;if(!FreeSutureMode||!float.IsFinite(value)||value<0||value>ExamDepthMaximumMillimetres)return;ActiveSuture.depth=value/1000;ActiveSuture.revision++;SaveProgress();Changed?.Invoke();}
        public string ExamResults=>ExamStopped?StopSummary:ClosureResult("배를 닫기 전 확인\n","\n\n")+"기하 결과 기록 · 임상 합격 점수 아님\n복벽\n"+world.FreeSutureResult(FascialSuture,CompletedInStage(11))+"\n피하\n"+world.FreeSutureResult(SubcutaneousSuture,CompletedInStage(12))+"\n피부\n"+world.FreeSutureResult(SkinSuture,CompletedInStage(13))+VesselResult("\n비장 혈관\n")+VitalsSummary("\n환자 상태\n");
        public string ExamSummary=>ExamStopped?StopSummary:ClosureResult("<b>배를 닫기 전 확인</b>\n","\n\n")+"<b>봉합 기록</b>\n측정한 값이며 합격 점수가 아닙니다. 땀마다의 자세한 기록은 결과 파일에 저장됩니다.\n\n<b>복벽</b>\n"+world.FreeSutureBrief(FascialSuture,CompletedInStage(11))+"\n\n<b>피하</b>\n"+world.FreeSutureBrief(SubcutaneousSuture,CompletedInStage(12))+"\n\n<b>피부</b>\n"+world.FreeSutureBrief(SkinSuture,CompletedInStage(13))+VesselResult("\n\n<b>비장 혈관</b>\n");
        public SutureClosureState ActiveSuture=>StageIndex==11?FascialSuture:StageIndex==12?SubcutaneousSuture:SkinSuture;
        public void SelectSkinSutureMethod(int method)
        {if(BlockRenderFault())return;if(StageIndex!=13||CompletedActions!=0||SkinSuture.phase!=SuturePhase.Contact||method<0||method>2)return;CancelGesture();SkinSuture.method=(SutureMethod)method;RefreshAndSave();}

        internal float FullDrapeFirstSide{get=>fullDrapeFirstSide;set=>fullDrapeFirstSide=value;}
        public int DrapeIndex=>CompletedActions;
        public string[] DrapeNames=>new[]{"우측 쿼터 드레이프","좌측 쿼터 드레이프","머리 쪽 쿼터 드레이프","꼬리 쪽 쿼터 드레이프","타월 클램프 · 우측 머리 쪽 모서리","타월 클램프 · 우측 꼬리 쪽 모서리","타월 클램프 · 좌측 머리 쪽 모서리","타월 클램프 · 좌측 꼬리 쪽 모서리","창 전체 드레이프"};
        // Actions 4-7 clamp two overlapping quarter drapes and the skin at one window corner.
        public static bool IsClampAction(int action)=>action>=4&&action<8;
        public int ExpectedTool=>StageIndex==10&&HemostasisActive?HemostasisSite.ToolFor(ActiveSite.Step):CurrentHilarBleeding?(religationPassed[CurrentHilarBranch]?6:5):StageIndex>=11&&ActiveSuture.phase>=SuturePhase.Cut?7:StageIndex==3?(CompletedActions%2==0?PovidoneSponge:AlcoholSponge):StageIndex==5?(CompletedActions<2?4:7):StageIndex==8?HilarBranch.ToolFor((HilarSubstep)(Mathf.Min(NextAction,Steps[8].count-1)%HilarBranch.ControlSubsteps)):StageIndex==9?(NextAction%2==0?7:0):Steps[StageIndex].tool;
        public float InteractionProgress=>CompletedActions>=RequiredActions?1:HemostasisActive?HemostasisProgress:StageIndex==3?world.Interaction.Prep[CompletedActions].Progress:StageIndex==5?world.Interaction.Incision[CompletedActions].Progress:StageIndex==4?world.Interaction.Drapes[CompletedActions]:StageIndex>=11?((int)ActiveSuture.phase+world.SkinSutureProgress)/(int)SuturePhase.Locked:(float)CompletedActions/RequiredActions;
        // Line part of the current prep pass: which of the LineWipes incision-line wipes is under way (Windows SCREEN-CHECK-243 note), then the spiral.
        string PrepPhaseDetail{get{var pass=world.Interaction.Prep[CompletedActions];int single=world.Interaction.SingleWipeStations;return pass.Count<world.Interaction.LineStations?" · 절개선 왕복 닦기 "+Mathf.Min(ProcedureInteraction.LineWipes,pass.Count/single+1)+" / "+ProcedureInteraction.LineWipes:" · 중앙에서 바깥으로";}}
        public string ProcedureDetail=>CompletedActions>=RequiredActions?"단계 완료":StageIndex==10&&HemostasisActive&&IsPractice?HemostasisDetail:CurrentHilarBleeding?"비장 혈관 "+(CurrentHilarBranch+1)+" · 출혈 중 · 겸자로 실을 통과시키고 손 매듭으로 조여 지혈하세요":StageIndex>=11?(CompletedActions+1)+" / "+RequiredActions+" · "+world.SkinSutureLabel:StageIndex==3?(CompletedActions+1)+" / "+ProcedureInteraction.PrepPasses+" · 세트 "+(CompletedActions/2+1)+" / 3 · "+(CompletedActions%2==0?"포비돈 소독":"알코올 린스")+PrepPhaseDetail:StageIndex==4?(CompletedActions+1)+" / "+RequiredActions+" · "+DrapeNames[CompletedActions]+(CompletedActions==DrapeNames.Length-1?" · "+FullDrapeDirectionLabel:""):StageIndex==5?new[]{"피부 절개","피하층 접근","백선·복벽 접근","복막 접근"}[CompletedActions]:StageIndex==6?new[]{"복막 가장자리 젖히기","대망 젖히기 · 위·장 확인","환축 왼쪽 비장과 병변 확인"}[CompletedActions]:StageIndex==8?"비장 혈관 "+(CurrentHilarBranch+1)+" / "+HilarBranchCount+" · "+new[]{"비장을 당겨 혈관 펼치기","혈관과 췌장 쪽 조직 확인","혈관 주변 박리","겸자로 혈관 잡기","겸자로 첫 실 통과","첫 번째 손 매듭","겸자로 둘째 실 통과","두 번째 손 매듭"}[NextAction%HilarBranch.ControlSubsteps]:StageIndex==9?"혈관 "+(CurrentHilarBranch+1)+" / "+HilarBranchCount+" · "+(NextAction%2==0?"묶은 혈관 자르기":"자른 끝에 피가 나는지 확인"):Instruction;
        public void ToggleGuides(){if(BlockRenderFault())return;ShowGuides=!ShowGuides;world.RefreshInteraction();Changed?.Invoke();}
        public void BeginPreparedDrape(){if(BlockRenderFault())return;if(!IsDrapeStage||DrapeIndex>=DrapeNames.Length||CanAdvance||Preparation.BeforeScrub!=null||Preparation.BeforeDrape!=null)return;SelectTool(3);drapeArmed=true;StatusMessage=IsClampAction(DrapeIndex)?DrapeNames[DrapeIndex]+": 쿼터 드레이프 위의 클램프를 잡아 표시된 모서리로 끌어 놓으면 두 드레이프와 피부를 함께 물립니다.":DrapeNames[DrapeIndex]+(DrapeIndex==DrapeNames.Length-1?" · "+FullDrapeDirectionLabel:"")+"를 환부 경계에 놓고 펼칠 방향으로 드래그하세요.";Changed?.Invoke();}
        public void QuickPlaceDrape(){if(BlockRenderFault())return;StatusMessage="수술포는 준비함에서 선택한 뒤 직접 펼쳐야 합니다.";Changed?.Invoke();}
        public string GestureHint=>GestureHintCore+(!IsHome&&!IsComplete&&(StageIndex==6||StageIndex==7)?"\n피부를 겸자로 당긴 채 R을 누르고 놓으면 고정됩니다. R을 다시 누르면 놓습니다.":"");
        string GestureHintCore=>FreeSutureMode?"시험 봉합: 바늘이 들어갈 곳을 누른 채 나올 곳까지 끄세요. 깊이는 mm 조절이나 바늘을 옮기는 중의 휠로 정합니다. 그 뒤로는 자유롭게 움직이고, 놓는 순간의 결과가 기록됩니다. 위치가 틀려도 고쳐 주지 않습니다.":CanAdvance?"이 단계는 완료되었습니다. 다음 단계로 진행하세요. 완료 구역은 다시 조작해도 중복 기록되지 않습니다.":IsChecklistStage?"항목을 확인한 뒤 확인 버튼을 누르세요.":StageIndex>=11?(ActiveSuture.phase==SuturePhase.Cut?"가위를 선택하고 매듭 옆 표시점을 눌러 실 끝을 자르세요.":ActiveSuture.phase==SuturePhase.Contact?"표시된 곳을 눌러 바늘 끝을 대세요.":"표시 경로를 따라 드래그하고 놓으세요. 실이 느슨할 때는 피부가 당겨지지 않습니다."):StageIndex==7?"겸자로 비장을 잡아 드레이프 위의 흰 수술포 중앙으로 옮긴 뒤 놓으세요. 이후 잘 받쳐졌는지와 비장 혈관을 확인하세요.":StageIndex==6?"겸자로 표시점을 잡고 움직인 뒤 놓으세요. 장기 자유 탐색은 점수에서 제외됩니다. 가려지면 우클릭으로 시점을 높여 보세요.":StageIndex==3?"나선 중심에서 시작해 곡선을 따라 닦으세요. 이번 회차를 마친 뒤 마우스를 놓고 새 소독솜으로 다음 회차를 시작하세요.":StageIndex==5?"정중선의 머리 쪽 끝에서 시작해 아래로 드래그하세요. 이번 층을 마친 뒤 놓고 다음 층을 시작하세요.":StageIndex==4?"왼쪽 준비함에서 드레이프를 고른 뒤 경계에 놓고 펼칠 방향으로 드래그하세요.":StageIndex==8?"현재 혈관의 소단계에 맞는 도구를 선택하세요. 확인은 클릭, 분리·잡기·결찰은 표시점에서 드래그합니다.":StageIndex==2?"도구를 선택하고 수술 부위 위에서 누른 채 움직이세요.":"도구를 선택하고 표시 부위를 조작하세요.";
        public bool IsActionComplete(int index)=>completed.Contains(index);
        public bool ConfirmChecklist(int index)=>IsChecklistStage&&TryAction(index,Steps[StageIndex].tool);
        public int CompletedInStage(int index)=>records[index].Count;
        public bool ActionInStage(int stage,int index)=>records[stage].Contains(index);
        // Observations only, not a score: time this run, errors (tool or action rejected), warnings and results noted in the stage.
        public string GetStageReport(int ordinal)
        {
            int index=ActiveStages[ordinal];int warnings=0;var lines=new System.Text.StringBuilder();
            foreach(var e in events){if(e.stage!=index)continue;if(e.kind=="경고")warnings++;lines.Append("\n  · ").Append(e.kind).Append(": ").Append(e.text);}
            int seconds=Mathf.RoundToInt(stageSeconds[index]);
            return "소요 "+(seconds/60)+":"+(seconds%60).ToString("00")+" · 오류 "+stageErrors[index]+" · 경고 "+warnings+lines;
        }
        // A stage filled by the button, with no error and no note but the filling itself (its label says that), says nothing more: its line of zeros made the result list twice as long (N134). The saved file keeps the time.
        public bool StageReportEmpty(int ordinal){int index=ActiveStages[ordinal];return assisted.Contains(index)&&stageErrors[index]==0&&!events.Exists(e=>e.stage==index&&e.kind!="자동 보정");}
        public string GetStageSummary(int ordinal){int index=ActiveStages[ordinal];return records[index].Count==Steps[index].count?(assisted.Contains(index)?"표준 상태로 완료":index==1?"확인으로 완료 · 손동작은 평가 안 함":"직접 완료"):records[index].Count+" / "+Steps[index].count;}
        string resumeTestPath,isolatedSaveFixture;
        const string ResumeFailureMessage="저장된 실습을 읽을 수 없습니다. 새 실습을 시작하세요.";
        string SnapshotPath=>selfTesting&&resumeTestPath!=null?resumeTestPath:Path.Combine(Application.persistentDataPath,"practice-progress.json");
        readonly HashSet<int> assisted=new HashSet<int>();
        public string[] StageNames => new[] { "환축 확인", "수술 준비", "피부 소독", "드레이핑", "복부 접근", "복강 탐색", "비장 노출", "혈관 결찰", "비장 절제", "지혈·계수", "복벽 봉합", "피하 봉합", "피부 봉합" };
        public string[] ToolNames => new[] { "확인", "클리퍼", "포비돈 솜", "드레이프", "메스", "겸자", "손 매듭", "가위", "니들홀더", "알코올 솜", "전기소작기", "거즈", "혈관 봉합기", "식염수 그릇", "흡인 팁" };
        // Learners pick the agent for each pass themselves: povidone and alcohol alternate.
        public const int PovidoneSponge=2,AlcoholSponge=9,Cautery=10,Gauze=11,Sealer=12,SalineBowl=13,SuctionTip=14; // 13 and 14: shown in the dock of stage 10 only
        public int StageIndex { get=>stageIndex; private set{TickStageClock();stageIndex=value;} }
        // Evaluation report: active seconds per stage for this run only (not saved, so records stay comparable), errors and noted events per stage.
        int stageIndex;float stageClock=-1;readonly float[] stageSeconds=new float[Steps.Length];int[] stageErrors=new int[Steps.Length];readonly List<SavedEvent> events=new List<SavedEvent>();
        void TickStageClock(){float now=Time.realtimeSinceStartup;if(stageClock>=0&&!IsHome&&!IsComplete&&stageIndex>=0&&stageIndex<stageSeconds.Length)stageSeconds[stageIndex]+=now-stageClock;stageClock=now;}
        void ResetStageReport(){TickStageClock();Array.Clear(stageSeconds,0,stageSeconds.Length);stageErrors=new int[Steps.Length];events.Clear();}
        void Log(string kind,string text){history.Add("["+kind+"] "+text);events.Add(new SavedEvent{stage=stageIndex,kind=kind,text=text});}
        public int StageCount => ActiveStages.Length;
        public int SelectedTool { get; private set; } = -1;
        public bool IsHome { get; private set; } = true;
        public bool IsComplete { get; private set; }
        public bool IsPractice { get; private set; } = true;
        public bool ShowAnatomy { get; private set; }
        public bool FinishedOrgansAvailable=>world!=null&&world.FinishedOrgansAvailable;
        public bool UseFinishedOrgans=>world!=null&&world.UseFinishedOrgans;
        public bool SmoothSurface=>world!=null&&world.SmoothSurface;
        public void SetSurfaceFinishing(bool value){if(BlockRenderFault())return;CancelGesture();world.SetSurfaceFinishing(value);Changed?.Invoke();}
        public string OrganDisplayStatus=>world?.OrganDisplayStatus;
        public string OrganDisplayCoverage=>world?.OrganDisplayCoverage;
        public void SetOrganDisplay(bool finished){if(BlockRenderFault())return;CancelGesture();world.SetOrganDisplay(finished);Changed?.Invoke();}
        public int CompletedActions => completed.Count;
        public int RequiredActions => Steps[StageIndex].count;
        public float Progress => IsComplete ? 1 : (StageOrdinal + (float)CompletedActions / RequiredActions) / StageCount;
        public bool CanAdvance => !IsHome && !IsComplete && CompletedActions == RequiredActions && (StageIndex!=1 || Preparation.BeforeScrub==null) && (StageIndex!=3 || Preparation.BeforeScrub==null && Preparation.BeforeDrape==null) && (StageIndex!=4 || Preparation.BeforeScrub==null && Preparation.BeforeDrape==null);
        public PreparationReadiness Preparation {get;private set;} = new PreparationReadiness();
        string FullDrapeDirectionLabel => Preparation.fullDrapeDirection>=PreparationReadiness.FullDirections.Length?"펼침 완료":PreparationReadiness.FullDirections[Preparation.fullDrapeDirection];
        public string PreparationConfirmation => StageIndex==1 ? Preparation.BeforeScrub : StageIndex==3 && CompletedActions==RequiredActions ? Preparation.BeforeDrape : null;
        public bool ConfirmPreparation(string key)
        {if(BlockRenderFault())return false;
            if(IsHome || IsReviewOpen || key!=PreparationConfirmation || !Preparation.Confirm(key,StageIndex==3))return false;
            history.Add("[확인 응답] "+Preparation.Label(key)+" · 손동작 미판정");
            SaveProgress();Changed?.Invoke();return true;
        }
        public void ChoosePreparation(string key,string value)
        {if(BlockRenderFault())return; if(IsHome || IsReviewOpen || key!=PreparationConfirmation || !Preparation.Choose(key,value))return;CancelGesture();SaveProgress();Changed?.Invoke(); }
        public void ReportPreparationContamination()
        {if(BlockRenderFault())return;
            if(IsHome || StageIndex<1 || StageIndex>4)return;
            pointerSamples.Clear();CancelGesture();Preparation.Contaminate();
            foreach(int stage in new[]{3,4}) { records[stage].Clear();assisted.Remove(stage); }
            foreach(var path in world.Interaction.Prep)path.Clear();foreach(var paint in world.Interaction.PrepPaint)Array.Clear(paint,0,paint.Length);Array.Clear(world.Interaction.Drapes,0,world.Interaction.Drapes.Length);
            history.Add("[오염 신고] 소독과 수술포 덮기를 처음부터 다시 함");StageIndex=1;SelectedTool=-1;
            StatusMessage="수술 준비로 돌아왔습니다. 더러워진 장갑과 수술포를 새것으로 바꾸고 소독부터 다시 하세요. 무엇이 닿아 더러워졌는지는 프로그램이 스스로 알아내지 못합니다.";RefreshAndSave();
        }
        public string StageTitle => StageNames[StageOrdinal];
        public string StageSubtitle => Steps[StageIndex].subtitle;
        public string Instruction => StageIndex==10&&!IsPractice?"배 안을 살피고, 배를 닫기 전에 할 일을 하세요.":!HemostasisActive?Steps[StageIndex].instruction:ActiveSite.Step==HemostasisStep.Press?"피 나는 혈관 끝을 거즈로 누르세요.":ActiveSite.Step==HemostasisStep.Clamp?"피가 멎지 않았습니다. 혈관 끝에 지혈 겸자를 거세요.":"겸자에 전기소작기를 대어 지지세요."; // the three checks are listed only after the bleeding has stopped (N855)
        public string StatusMessage { get; private set; } = "CT에서 얻은 복부와 교육용 가상 병변을 구분하여 확인하세요.";
        bool renderSaveLocked;
        public bool RenderSaveLocked=>renderSaveLocked;
        const string RenderFaultMessage="화면 갱신에 실패해 기록 저장을 중단했습니다. 홈에서 이전 실습을 복원하거나 초기화하세요.";
        internal void MarkRenderFault(){pendingFreeOrganRegrab=false;bool first=!renderSaveLocked;renderSaveLocked=true;StatusMessage=RenderFaultMessage;if(first)try{Changed?.Invoke();}catch(Exception error){Debug.LogException(error);}}
        bool BlockRenderFault(){if(!renderSaveLocked)return false;StatusMessage=RenderFaultMessage;Changed?.Invoke();return true;}
        bool forcepsMotionFailed;int organContactNotice;
        internal void ReportOrganContactBlocked(bool blocked,bool partial=false)
        {
            int notice=blocked?2:partial?1:0;if(organContactNotice==notice)return;organContactNotice=notice;
            if(!freeOrganGesture)return;
            StatusMessage=blocked?"현재 접촉 제한으로 더 이동할 수 없습니다. 반대 방향으로 움직이거나 놓으세요.":partial?"접촉을 유지하도록 요청한 이동의 일부만 적용했습니다. 천천히 움직이거나 놓으세요.":"장기를 잡았습니다. 자유 탐색은 실습 점수에 반영되지 않습니다.";Changed?.Invoke();
        }
        internal void ReportOrganRecoveryBlocked(){StatusMessage="장기 복원이 접촉 제한으로 멈췄습니다. 다시 잡거나 홈으로 이동해 주세요.";Changed?.Invoke();}
        internal void ReportSkinMotionFailure(bool restored=true)
        {
            if(renderSaveLocked){skinPullGesture=false;StatusMessage=RenderFaultMessage;Changed?.Invoke();return;}
            skinPullGesture=false;StatusMessage=restored?"피부 움직임을 표시하지 못해 원래 모습으로 복원했습니다. 드래그를 놓고 다시 시도하세요.":"피부 움직임을 복원하지 못했습니다. 현재 화면을 신뢰하지 말고 실습을 다시 시작하세요.";Changed?.Invoke();
        }
        const string SpleenLimitMessage="비장 변형 한계에 도달했습니다. 당김을 줄이거나 놓고 다시 시도하세요.";
        internal void ReportSpleenLimitBlocked(bool blocked)
        {
            if(blocked){if(StatusMessage!=SpleenLimitMessage){StatusMessage=SpleenLimitMessage;Changed?.Invoke();}}
            else if(StatusMessage==SpleenLimitMessage){StatusMessage="비장을 잡았습니다. 원하는 위치로 천천히 움직이세요.";Changed?.Invoke();}
        }
        internal void ReportSpleenMotionFailure()
        {
            if((StageIndex==7&&forcepsGesture>=0)||(StageIndex==6&&forcepsGesture==2))forcepsMotionFailed=true;
            StatusMessage="비장 움직임을 표시하지 못해 원래 위치로 복원했습니다. 드래그를 놓고 다시 시도하세요.";Changed?.Invoke();
        }
        internal void ReportExplorationMotionFailure()
        {
            if(pendingFreeOrganRegrab){pendingFreeOrganRegrab=false;capturingField=!pendingFreeOrganReleased;}
            if(StageIndex==6&&(forcepsGesture>=0||freeOrganGesture))forcepsMotionFailed=true;
            StatusMessage="장기 움직임을 표시하지 못해 원래 모습으로 복원했습니다. 드래그를 놓고 다시 시도하세요.";Changed?.Invoke();
        }
        public int Errors { get=>errors; private set{if(value>errors&&stageIndex>=0&&stageIndex<stageErrors.Length)stageErrors[stageIndex]+=value-errors;errors=value;} }
        int errors;
        public string CurrentActionLabel => Steps[StageIndex].action;
        readonly HashSet<int>[] records = NewRecords();
        // Educational pedicle count (user decision 2026-11-03: four, after Smeak's four-pedicle technique). Not this CT's anatomy.
        public const int HilarBranchCount=4;
        readonly HilarBranch[] hilar=NewHilar();
        static HilarBranch[] NewHilar(){var result=new HilarBranch[HilarBranchCount];for(int i=0;i<result.Length;i++)result[i]=new HilarBranch();return result;}
        internal HilarBranch Hilar(int branch)=>hilar[branch];
        internal bool ReligationPassed(int branch)=>religationPassed[branch];
        // Stage 10 bleeding sites (surgery lecture): derived from the hilar result on entering the stage, null before that.
        List<HemostasisSite> hemostasis;bool hemostasisGesture;float hemostasisTravel;double hemostasisStart;internal double hemostasisClockForTest=-1;
        List<HemostasisSite> Sites=>StageIndex==10?(hemostasis??=HemostasisSite.CarriedOver(hilar)):hemostasis;
        HemostasisSite ActiveSite=>StageIndex==10&&!IsHome&&!IsComplete?Sites.Find(site=>site.Bleeding):null;
        public bool HemostasisActive=>ActiveSite!=null;
        // Share of the press or of the pull that sets the clamp; the pencil only touches.
        float HemostasisProgress=>!hemostasisGesture?0:Mathf.Clamp01(SelectedTool==Gauze?(float)(HemostasisClock-hemostasisStart)/world.PressHoldSeconds:SelectedTool==5?hemostasisTravel/world.StrokeTravelPixels:0);int hemostasisShown;
        const string PressedLongEnough="충분히 눌렀습니다. 이제 거즈를 떼고 피가 멎었는지 보세요.";
        internal string HemostasisCue=>ActiveSite.Step==HemostasisStep.Press?"여기를 누르기":ActiveSite.Step==HemostasisStep.Clamp?"겸자 걸기":"겸자에 대기";
        internal int BleedingSite=>hemostasisGesture||ActiveSite==null?-1:ActiveSite.Branch; // -1 while the hand is on it
        double HemostasisClock=>hemostasisClockForTest>=0?hemostasisClockForTest:Time.realtimeSinceStartupAsDouble;
        string HemostasisDetail{get{var site=ActiveSite;int index=Sites.IndexOf(site)+1;return "출혈점 "+index+" / "+Sites.Count+" · 혈관 "+(site.Branch+1)+" 끝"+(site.Forced?" (연습)":"")+" · "+(site.Step==HemostasisStep.Press?"말아 쥔 거즈로 문지르지 말고 눌러 압박":site.Step==HemostasisStep.Clamp?"혈관에 수직으로 겸자 걸기":"전기소작기를 겸자에 대어 소작");}}
        public bool CanForceBleed=>StageIndex==10&&!IsHome&&!IsComplete&&!HemostasisActive&&!completed.Contains(0)&&Sites.Count<HilarBranchCount;
        public void ForceBleed()
        {if(BlockRenderFault()||!CanForceBleed)return;CancelGesture();var site=HemostasisSite.Force(Sites,HilarBranchCount);SelectedTool=-1;StatusMessage="연습용 출혈: 혈관 "+(site.Branch+1)+" 끝에서 피가 납니다. 먼저 거즈로 누르세요.";Log("연습","강제 출혈 · 가지 "+(site.Branch+1));RefreshAndSave();}
        // Blood loss of the patient. This side only says how each vessel stands; the volumes, the pressure and the heart rate are PatientVitals' own.
        PatientVitals vitals;internal PatientVitals Vitals=>vitals??=new PatientVitals(VitalsRules.Load(SurgeryProfile.Load()),HilarBranchCount);
        VesselFlow FlowOf(int branch)
        {
            if(StageIndex==8||StageIndex==9){var flow=hilar[branch].Flow;return pressBranch!=branch||flow==VesselFlow.Closed?flow:flow==VesselFlow.Open?VesselFlow.Pressed:VesselFlow.Closed;} // gauze slows an open vessel and holds back an ooze
            var site=SiteOf(branch);if(site==null||site.Step>=HemostasisStep.Coagulate)return VesselFlow.Closed; // held by the clamp, or stopped
            if(site.Step==HemostasisStep.Press&&hemostasisGesture&&SelectedTool==Gauze&&site==ActiveSite&&site.Persistent)return VesselFlow.Pressed; // an ooze gives less than a pressed open vessel: pressing it must not make it bleed more
            return site.Persistent?VesselFlow.Open:VesselFlow.Ooze;
        }
        readonly VesselFlow[] flows=new VesselFlow[HilarBranchCount];
        internal float GauzeBlood{get;private set;} // mL that a pressed vessel still gave into the gauze in the hand; a gauze taken up anew is clean
        internal int PressedVessel=>pressBranch>=0?pressBranch:hemostasisGesture&&SelectedTool==Gauze&&ActiveSite!=null?ActiveSite.Branch:-1; // stages 8 and 9, then stage 10
        float LostPressed(int vessel)=>vessel<0?0:Vitals.LostFrom(vessel);
        void TickVitals(float seconds){if(SelectedTool!=Gauze)GauzeBlood=0;if(IsHome||IsComplete)return;for(int b=0;b<flows.Length;b++)flows[b]=FlowOf(b);int under=PressedVessel;float had=LostPressed(under);Vitals.Tick(seconds,flows);float into=LostPressed(under)-had;GauzeBlood+=into;Vitals.Soak(into);GiveFluid(seconds);WatchPressure(seconds);}
        void ShowHemostasis(){int bleeding=0,clamped=0;if(StageIndex==10&&!IsHome&&hemostasis!=null)foreach(var site in hemostasis){if(site.Bleeding)bleeding|=1<<site.Branch;if(site.Step==HemostasisStep.Coagulate)clamped|=1<<site.Branch;}world.ShowHemostasis(bleeding,clamped);}
        void BeginHemostasis(Vector2 position)
        {
            var site=ActiveSite;
            if(SelectedTool!=ExpectedTool){Errors++;StatusMessage="현재 단계에는 "+ToolNames[ExpectedTool]+" 도구가 필요합니다.";capturingField=true;SaveProgress();Changed?.Invoke();return;}
            if(!world.NearStump(site.Branch,position))
            {
                if(SelectedTool==Cautery){site.Coagulate(false,Preparation.Has("ground-plate"),out string message);Errors++;StatusMessage=message;SaveProgress();}else StatusMessage="피가 나는 혈관 "+(site.Branch+1)+" 끝을 선택하세요.";
                capturingField=true;Changed?.Invoke();return;
            }
            hemostasisGesture=true;strokeOrigin=position;hemostasisTravel=0;hemostasisShown=0;hemostasisStart=HemostasisClock;
            StatusMessage=SelectedTool==Gauze?"거즈로 누르고 있습니다. 움직이지 말고 잠시 누른 뒤 떼세요.":SelectedTool==5?"겸자를 혈관과 수직으로 끌어 거세요.":"전기소작기를 겸자에 대고 있습니다.";Changed?.Invoke();
        }
        void ContinueHemostasis(PointerSample sample,Vector2 position)
        {
            var site=ActiveSite;if(site==null){hemostasisGesture=false;return;}
            hemostasisTravel=Mathf.Max(hemostasisTravel,Vector2.Distance(position,strokeOrigin));
            if(SelectedTool==Gauze&&hemostasisTravel>world.StrokeTravelPixels){hemostasisGesture=false;capturingField=sample.held;StatusMessage="";TechniqueWarning("거즈로 문지르지 마세요. 출혈점은 제자리에서 눌러 압박합니다.");return;}
            if(!sample.up){int shown=(int)(InteractionProgress*20);if(shown!=hemostasisShown){hemostasisShown=shown;if(shown==20&&SelectedTool==Gauze)StatusMessage=PressedLongEnough;Changed?.Invoke();}return;}hemostasisGesture=false;
            string message;bool done;var step=site.Step;
            if(SelectedTool==Gauze)done=site.Press((float)(HemostasisClock-hemostasisStart),hemostasisTravel,world.PressHoldSeconds,world.StrokeTravelPixels,out message);
            else if(SelectedTool==5){if(Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels){StatusMessage="겸자를 혈관과 수직으로 더 끌어 거세요.";Changed?.Invoke();return;}done=site.Clamp(world.StumpPerpendicular(site.Branch,strokeOrigin,position),out message);}
            else done=site.Coagulate(true,Preparation.Has("ground-plate"),out message);
            if(!done)Errors++;else Log("지혈","가지 "+(site.Branch+1)+" · "+message);
            StatusMessage=message;if(done&&!HemostasisActive){SelectedTool=-1;StatusMessage=message+" 활동성 출혈을 다시 살핀 뒤 확인 항목을 체크하세요.";}
            else if(done)SelectedTool=-1;
            SaveProgress();Changed?.Invoke();
        }
        System.Collections.IEnumerator SealerLook()
        {
            yield return null;yield return null;
            // The last branch, so the camera stays on the sealed band instead of moving to the next branch.
            int last=HilarBranchCount-1,per=HilarBranch.ControlSubsteps;for(int action=0;action<last*per+(int)HilarSubstep.PassFirst;action++)HilarSubstepForTest(action);
            var args=Environment.GetCommandLineArgs();int shot=Array.IndexOf(args,"-surgerySealerShot");
            // hilar.jpg: the hilar view before the seal, with the perivascular pads opaque (the close view turns them into the ghost).
            if(shot>=0&&shot+1<args.Length){Changed?.Invoke();yield return new WaitForSecondsRealtime(0.6f);SealerShot(Path.Combine(args[shot+1],"hilar.jpg"));}
            SelectTool(Sealer);var at=world.VesselScreenPointForTest(last,world.HilarTieFractionForTest(last,1));HandlePointer(new PointerSample(at,true,true,false));HandlePointer(new PointerSample(at,false,false,true));
            probePointer=at+new Vector2(world.AcquireRadiusPixels*2,-world.AcquireRadiusPixels*2);Changed?.Invoke();Debug.Log("DCL_SEALER_LOOK sealed="+hilar[last].Sealed+" done="+CompletedActions+" status="+StatusMessage+" at="+at.ToString("F1"));
            // -surgerySealerShot <dir>: headless review (batchmode, no window) renders the hilar view, the close view, the operative view, then the side zoom, to JPGs and quits.
            if(shot<0||shot+1>=args.Length)yield break;
            yield return new WaitForSecondsRealtime(0.6f);SealerShot(Path.Combine(args[shot+1],"close.jpg"));
            yield return new WaitForSecondsRealtime(5f);SealerShot(Path.Combine(args[shot+1],"operative.jpg"));
            // detail.jpg: the side zoom after the close view, where the opaque pads face the camera.
            SetView("detail");yield return new WaitForSecondsRealtime(2f);SealerShot(Path.Combine(args[shot+1],"detail.jpg"));Application.Quit();
        }
        // -surgeryVesselLook <order, e.g. 4,2> <dir> (with -surgeryPreviewStage 7 or 8): exam mode; the named vessels are tied or cut in that order,
        // the last one only to the clamp in stage 8; -4 cuts vessel 4 in stage 8 as it is. Headless pictures of the operative and the near view, then quits.
        System.Collections.IEnumerator VesselLook(int[] order,string directory)
        {
            yield return null;yield return null;IsPractice=ShowGuides=false;
            foreach(int entry in order)
            {
                int branch=Mathf.Abs(entry)%10-1,act=entry<0?-entry/10:0;if(knot!=null)FinishKnot();TakeVesselForTest(branch);
                // -14: cut, then a hemostat on it; -24: cut, then gauze held on it; -34: cut behind one tight tie; -44: behind one loose tie.
                if(act>=3)
                {
                    while(NextAction%HilarBranch.ControlSubsteps<(int)HilarSubstep.TieFirst)HilarSubstepForTest(NextAction);
                    if(act==3)HilarSubstepForTest(NextAction);else{SelectTool(6);var p=world.TargetScreenPoint(NextAction);PointerStrokeForTest(p,TieDragForTest(branch,p,0,world.HilarRules.tieTensionMin*.9f));}
                    FinishKnot();SelectTool(7);var past=world.VesselScreenPointForTest(branch,world.HilarDivisionFraction(branch));PointerStrokeForTest(past,past);
                }
                else if(entry<0){SelectTool(7);var at=world.VesselScreenPointForTest(branch,.7f);PointerStrokeForTest(at,at);if(act>0){at=world.VesselScreenPointForTest(branch,.6f);SelectTool(act==1?5:Gauze);if(act==1)PointerStrokeForTest(at,at);else HandlePointer(new PointerSample(at,true,true,false));}}
                else if(StageIndex==8)for(int i=0,n=entry==order[order.Length-1]?(int)HilarSubstep.PassFirst:HilarBranch.ControlSubsteps;i<n;i++)HilarSubstepForTest(NextAction);
                else{SelectTool(7);var at=world.TargetScreenPoint(NextAction);PointerStrokeForTest(at,at);}
                Debug.Log("DCL_VESSEL_LOOK stage="+StageIndex+" vessel="+(branch+1)+" done="+hilar[branch].Done+" next="+NextAction+" status="+StatusMessage);
            }
            // Pulls the spleen with the vessels open: what the blood adds to a frame, and that no old mesh is left over.
            var moves=new List<double>();var bloods=new List<double>();var watch=new System.Diagnostics.Stopwatch();
            for(int i=0;i<120;i++)
            {
                watch.Restart();world.SetExposureOffset(new Vector3(0,0,-.01f*Mathf.Abs(Mathf.Sin(i*.05f))),false);moves.Add(watch.Elapsed.TotalMilliseconds);
                watch.Restart();ShowHilarBleeding();bloods.Add(watch.Elapsed.TotalMilliseconds);yield return null;
            }
            world.SetExposureOffset(Vector3.zero,false);ShowHilarBleeding();yield return null;moves.Sort();bloods.Sort();
            Debug.Log("DCL_BLEED_PULL ends="+world.BloodPoolsForTest+" meshes="+Resources.FindObjectsOfTypeAll<Mesh>().Count(m=>m.name=="Blood run")+" moveMs="+moves[60].ToString("F2")+"/"+moves[119].ToString("F2")+" bloodMs="+bloods[60].ToString("F2")+"/"+bloods[119].ToString("F2")+" (median/max)");
            TickVitals(20);foreach(string view in new[]{"operative","detail"}){SetView(view);yield return new WaitForSecondsRealtime(2f);SealerShot(Path.Combine(directory,"stage"+StageIndex+"-"+view+".jpg"));}
            Application.Quit();
        }
        static void SealerShot(string path)
        {
            var cam=Camera.main;var target=new RenderTexture(1600,1000,24);var pixels=new Texture2D(1600,1000,TextureFormat.RGB24,false);var prior=RenderTexture.active;
            try{cam.targetTexture=target;cam.aspect=1.6f;cam.Render();RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1600,1000),0,0);pixels.Apply();File.WriteAllBytes(path,pixels.EncodeToJPG(85));Debug.Log("DCL_SEALER_SHOT "+path);}
            finally{cam.targetTexture=null;cam.ResetAspect();RenderTexture.active=prior;target.Release();Destroy(target);Destroy(pixels);}
        }
        System.Collections.IEnumerator HemostasisLook(int step)
        {
            yield return null;yield return null;ForceBleed();var site=ActiveSite;if(site==null)yield break;
            if(step>=1)site.Press(world.PressHoldSeconds,0,world.PressHoldSeconds,world.StrokeTravelPixels,out _);
            if(step>=2)site.Clamp(true,out _);
            SelectTool(ExpectedTool);Changed?.Invoke();
            var at=world.StumpScreenPoint(site.Branch);probePointer=at;Debug.Log("DCL_HEMOSTASIS_LOOK step="+site.Step+" tool="+SelectedTool+" stump-screen="+at.ToString("F1")+" screen="+Screen.width+"x"+Screen.height+" cable="+(world.HeldCableFaultForTest() is var fault&&fault==""?"clear":fault));
        }
        // Optional vessel sealer (user decision 2026-11-26): in place of both passes and hand ties of one branch.
        void SealBranch(float fraction)
        {
            int branch=CurrentHilarBranch,per=HilarBranch.ControlSubsteps;
            if(hilar[branch].Seal(fraction,world.HilarVesselLength(branch),world.SealBandLength,out string message)==HilarOutcome.Rejected){Errors++;StatusMessage=message;SaveProgress();Changed?.Invoke();return;}
            for(int i=(int)HilarSubstep.PassFirst;i<per;i++)completed.Add(branch*per+i);
            world.SetExposureOffset(Vector3.zero);Log("혈관 봉합기","가지 "+(branch+1)+" · "+message);StatusMessage=AtBorder?message+" "+BorderNotice:message;
            world.ShowAction(completed);world.ShowSealClose(branch);AutoThread();SaveProgress();Changed?.Invoke();
        }
        void AssistHemostasis(){foreach(var site in Sites)site.Assist();}
        void ShowHilarBleeding()
        {
            int mask=0,slow=0,clamped=0;
            if((StageIndex==8||StageIndex==9)&&!IsHome)for(int b=0;b<HilarBranchCount;b++)if(hilar[b].Bleeding){var flow=FlowOf(b);if(hilar[b].ClampedAt>=0)clamped|=1<<b;else if(flow!=VesselFlow.Closed)mask|=1<<b;if(flow!=VesselFlow.Open)slow|=1<<b;}
            world.ShowHilarBleeding(mask,slow,clamped);
        }
        // Stages 8 and 9: the bleeding vessel the gauze is held on, -1 without one.
        int pressBranch=-1;
        void PressVessel(PointerSample sample,Vector2 position)
        {
            if(!sample.up&&hilar[pressBranch].Bleeding&&!SurgeryUI.PointerOverUI(position)&&world.TryVesselFraction(pressBranch,position,out _))return;
            pressBranch=-1;StatusMessage="거즈를 떼자 다시 피가 납니다.";SaveProgress();Changed?.Invoke();
        }
        // A vessel cut in stage 8 that no longer bleeds needs no more ties, and its cut in stage 9 is done too.
        bool CloseEarlyCut(int branch)
        {
            const int per=HilarBranch.ControlSubsteps;var model=hilar[branch];if(StageIndex!=8||model.Bleeding||model.Done!=per||model.Cut<0)return false;
            for(int i=0;i<per;i++)completed.Add(branch*per+i);
            if(model.Attempt(HilarSubstep.Divide,world.IdealHilarAttempt(HilarSubstep.Divide,7),world.HilarRules,IsPractice,out _)==HilarOutcome.Accepted)records[9].Add(branch*HilarBranch.DivisionSubsteps);
            return true;
        }
        // Result page: what was done to each vessel, vessels treated alike in one line. Facts, no score.
        string VesselResult(string title)
        {
            if(StageIndex<8)return "";var lines=new List<(string what,string who)>();
            for(int b=0;b<HilarBranchCount;b++)
            {
                var v=hilar[b];float lost=Vitals.LostFrom(b);if(v.Done==0&&v.Cut<0&&lost<=0)continue;
                string what=(v.Sealed?"봉합기로 막음":v.Ties>0?"묶음 "+v.Ties+"개":"묶지 않음")+(v.LooseTie?" (느슨한 묶음 있음)":"")+(v.Religated?", 피가 난 뒤 다시 묶음":"")+(v.Cut<0?", 자르지 않음":"")+VesselState(b)+(lost>=5?", 흘린 피 약 "+Tens(lost)+" mL":"");
                int same=lines.FindIndex(l=>l.what==what);if(same<0)lines.Add((what,(b+1).ToString()));else lines[same]=(what,lines[same].who+"·"+(b+1));
            }
            return lines.Count==0?"":title+string.Join("\n",lines.Select(l=>"혈관 "+l.who+": "+(l.who.Contains("·")?l.what.Replace("흘린 피 약","흘린 피 혈관마다 약"):l.what)));
        }
        // Exam: the vessel the learner took up by touching it (-1: none yet). Guided practice keeps the given order.
        int hilarPick=-1;
        // A finished vessel that bleeds after its cut stays in work in stage 8 until it is tied again: its last action stands for it.
        bool CutBleeds(int branch)=>branch>=0&&hilar[branch].Bleeding&&hilar[branch].Done>=HilarBranch.ControlSubsteps;
        public int NextHilarAction(HashSet<int> done,int stage)=>stage==8&&!IsPractice&&CutBleeds(hilarPick)?(hilarPick+1)*HilarBranch.ControlSubsteps-1:HilarBranch.NextAction(done,HilarBranchCount,stage==8?HilarBranch.ControlSubsteps:HilarBranch.DivisionSubsteps,IsPractice?-1:hilarPick);
        // The action in work: in stages 8 and 9 that of the vessel in work, elsewhere the first unfinished one.
        public int NextAction=>StageIndex==8||StageIndex==9?NextHilarAction(completed,StageIndex):CompletedActions;
        // A touch on another unfinished vessel takes that one up. The vessel in work keeps a touch that is not clearly meant for the other, and
        // always the start of its own clamp or pass: these begin beside the vessel, in the Pharaoh right on the next one.
        // A bleeding vessel can be left; it goes on bleeding.
        void TakeUpVessel(Vector2 position)
        {
            if(IsPractice||IsHome||IsComplete||!(StageIndex==8||StageIndex==9)||CompletedActions>=RequiredActions||SurgeryUI.PointerOverUI(position))return;
            if(SelectedTool==5&&(HilarSubstepIs(HilarSubstep.Clamp)||HilarSubstepIs(HilarSubstep.PassFirst)||HilarSubstepIs(HilarSubstep.PassSecond))&&Vector2.Distance(position,world.TargetScreenPoint(NextAction))<=world.AcquireRadiusPixels)return;
            if(SelectedTool==5&&CurrentHilarBleeding&&!religationPassed[CurrentHilarBranch]&&world.TryVesselFraction(CurrentHilarBranch,position,out _))return;
            int per=StageIndex==8?HilarBranch.ControlSubsteps:HilarBranch.DivisionSubsteps,taken=world.VesselTouched(position,NextAction,b=>HilarBranch.DoneIn(completed,b,per)<per||CutBleeds(b));if(taken<0)return;
            hilarPick=taken;world.SetExposureOffset(Vector3.zero,false);world.KeepHilarView();world.ShowAction(completed);SaveProgress();Changed?.Invoke();
        }
        // Exam, stage 8: the scissors cut the vessel they are put on, tied or not, while the others wait. A tied vessel's cut is judged as in
        // stage 9; an untied one bleeds. Returns false when there is no vessel left to cut under the pointer.
        bool CutInStage8(Vector2 position)
        {
            if(StageIndex!=8||IsPractice||IsHome||IsComplete||SelectedTool!=7||SurgeryUI.PointerOverUI(position))return false;
            int branch=world.VesselTouched(position,CompletedActions<RequiredActions?NextAction:-1,b=>hilar[b].Cut<0);if(branch<0)branch=CompletedActions<RequiredActions?CurrentHilarBranch:-1;
            if(branch<0||hilar[branch].Cut>=0||!world.TryVesselFraction(branch,position,out float at))return false;
            var attempt=world.IdealHilarAttempt(HilarSubstep.Divide,7);attempt.position=at;attempt.vesselLength=world.HilarVesselLength(branch);
            var outcome=hilar[branch].Attempt(HilarSubstep.Divide,attempt,world.HilarRules,false,out string message);if(outcome!=HilarOutcome.Accepted)Errors++;
            if(outcome==HilarOutcome.Accepted){hilar[branch].CutEarly=true;CloseEarlyCut(branch);}
            StatusMessage=message??"비장 혈관 "+(branch+1)+"을 잘랐습니다.";
            if(outcome!=HilarOutcome.Rejected)
            {
                hilar[branch].CutEarly=true;religationPassed[branch]=false;if(hilar[branch].Bleeding)hilarPick=branch;if(hilar[branch].Done>HilarBranch.ControlSubsteps)records[9].Add(branch*HilarBranch.DivisionSubsteps);
                world.SetExposureOffset(Vector3.zero,false);world.KeepHilarView();Log("결과","가지 "+(branch+1)+" · "+StatusMessage);world.ShowAction(completed);
            }
            SaveProgress();Changed?.Invoke();return true;
        }
        int CurrentHilarBranch=>NextAction/(StageIndex==8?HilarBranch.ControlSubsteps:HilarBranch.DivisionSubsteps);
        bool CurrentHilarBleeding=>(StageIndex==8||StageIndex==9)&&!IsHome&&CompletedActions<RequiredActions&&hilar[CurrentHilarBranch].Bleeding;
        bool HilarSubstepIs(HilarSubstep step)=>StageIndex==8&&!IsHome&&!CurrentHilarBleeding&&CompletedActions<RequiredActions&&NextAction%HilarBranch.ControlSubsteps==(int)step;
        bool ExposureGesture=>HilarSubstepIs(HilarSubstep.Expose);
        // Dissection accumulates spreading strokes per branch; the partial window is not saved and restarts after resume.
        readonly float[] dissectWindow=new float[HilarBranchCount];
        // Measured exposure for the gesture being released; consumed by TryAction.
        HilarAttempt? measuredHilar;Vector3 measuredExposureOffset;
        // Religation is a pass then a tie; the pass is not saved, so a resumed bleeding branch starts again from the pass.
        readonly bool[] religationPassed=new bool[HilarBranchCount];
        // Set when a held gesture has already earned one substep and continues into the next (pass into tie, dissection into clamp).
        bool continuedHilar,liveDissect;
        bool frameProfile;double pointerMs,moveMs;
        static int HilarDone(int branch,HashSet<int> control,HashSet<int> division){int done=0;for(int i=0;i<HilarBranch.ControlSubsteps;i++)if(control.Contains(branch*HilarBranch.ControlSubsteps+i))done++;for(int i=0;i<HilarBranch.DivisionSubsteps;i++)if(division.Contains(branch*HilarBranch.DivisionSubsteps+i))done++;return done;}
        // Assisted completion, Back, Restart and legacy restore change records directly; rebuild only branches that diverged.
        void SyncHilar()
        {
            for(int b=0;b<HilarBranchCount;b++)
            {
                int done=HilarDone(b,records[8],records[9]);if(hilar[b].Done==done)continue;
                // Standard completion places ties and the cut at the displayed loops and division point.
                var ideal=HilarBranch.Ideal(done);
                if(world!=null&&world.HilarGeometryReady(b)){if(ideal.firstTie>=0)ideal.firstTie=world.HilarTieFraction(b,1);if(ideal.secondTie>=0)ideal.secondTie=world.HilarTieFraction(b,2);if(ideal.cut>=0)ideal.cut=world.HilarDivisionFraction(b);}
                hilar[b]=HilarBranch.Load(ideal);
            }
        }
        HashSet<int> completed=>records[StageIndex];
        static HashSet<int>[] NewRecords(){var result=new HashSet<int>[Steps.Length];for(int i=0;i<result.Length;i++)result[i]=new HashSet<int>();return result;}
        readonly List<string> history = new List<string>();
        SurgeryWorld world;
        bool moduleAudit, moduleFinalRecorded;
        string moduleOriginal;
        LoadedModuleAudit.Evidence firstModule;
        bool inputAudit, tissueAudit, selfTesting, isolatedRun, draggingView, previewMode,skinPullGesture,skinRetentionArmed,freeOrganGesture,pendingFreeOrganRegrab,pendingFreeOrganReleased;
        string sutureSampleDirectory;int pointerSampleId;readonly HashSet<string> capturedSutureSamples=new HashSet<string>();
        Vector2 lastDragPosition, strokeOrigin,pendingFreeOrganStart,pendingFreeOrganEnd;double pendingFreeOrganStarted;
        // A bounded queue rejects overflow explicitly; it never silently replaces an intermediate target.
        readonly Queue<Vector2> deferredOrganPath=new Queue<Vector2>();
        Vector2 deferredLast;bool replayingFreeOrgan,replayOrganReleased;ulong replayOrganStep;
        bool stroking, capturingField,drapeArmed; int continuousPass=-1,drapeGesture=-1,vascularGesture=-1;HilarKnot knot,sutureKnot;bool knotGesture,sutureThrowGesture;Vector2 lastStroke;float drapeBaseline;bool sweepInterrupted;float fullDrapeFirstSide;
        int sutureGesture=-1, forcepsGesture=-1, strokeStartZone=-1;
        InputAction pointerPosition, pointerButton;
        readonly Queue<PointerSample> pointerSamples=new Queue<PointerSample>();
        // -surgeryRecordInput <path> writes a JSON-lines trace; -surgeryReplayInput <path> replays one in an isolated run and logs frame times.
        InputTrace recorder;
        // While a trace replays, the live cursor is ignored and the per-frame hover uses the last replayed sample, so a replay does not depend on where the real mouse rests.
        PointerSample? replayPointer;bool replayingInput;
        public bool PointerPressed=>replayingInput?replayPointer is PointerSample r&&(r.held||r.down):probePointer.HasValue?probeHeld:Mouse.current!=null&&Mouse.current.leftButton.isPressed;
        System.Collections.IEnumerator ReplayInput(string path)
        {
            replayingInput=true;
            var events=InputTrace.Load(path);var frames=new FrameTimes();Debug.Log("DCL_INPUT_REPLAY start screen="+Screen.width+"x"+Screen.height+" events="+events.Count);float start=Time.realtimeSinceStartup;int index=0;
            while(index<events.Count){float now=Time.realtimeSinceStartup-start;while(index<events.Count&&events[index].time<=now)ApplyTraceEvent(events[index++]);yield return null;frames.Add(Time.unscaledDeltaTime);}
            replayingInput=false;replayPointer=null;SurgeryUI.ReplayOverUI=0;
            Debug.Log("DCL_INPUT_REPLAY PASS events="+events.Count+" stage="+StageIndex+" actions="+CompletedActions+" errors="+Errors+" "+frames.Summary());
            if(Application.isBatchMode)Application.Quit();
        }
        void ApplyTraceEvent(InputTraceEvent e)
        {
            switch(e.kind)
            {
                case "status":break;
                case "screen":if(Screen.width!=(int)e.position.x||Screen.height!=(int)e.position.y)Debug.LogWarning("DCL_INPUT_REPLAY screen mismatch recorded="+e.position+" now="+Screen.width+"x"+Screen.height);break;
                case "pointer":{long t=System.Diagnostics.Stopwatch.GetTimestamp();world.CameraOrbit=e.camera;if(e.focus!=Vector3.zero)world.CameraFocus=e.focus;SurgeryUI.ReplayOverUI=e.value;replayPointer=new PointerSample(e.position,e.held,e.down,e.up);HandlePointer(replayPointer.Value);pointerMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-t)*1000.0/System.Diagnostics.Stopwatch.Frequency;}if(e.up)Debug.Log("DCL_REPLAY_STEP t="+e.time.ToString("F1")+" stage="+StageIndex+" actions="+CompletedActions+" tool="+SelectedTool+" errors="+Errors+" status="+StatusMessage);break;
                case "tool":SelectTool(e.value);break;
                case "begin":Begin(e.value!=0);break;
                case "advance":Advance();break;
                case "back":Back();break;
                case "view":SetView(e.text);break;
                default:throw new InvalidDataException("Unknown input trace event "+e.kind);
            }
        }
        void RunInputTraceSelfTest()
        {
            string path=Path.Combine(Path.GetTempPath(),"dcl-input-trace-"+Guid.NewGuid().ToString("N")+".jsonl");
            try
            {
                // Preparation checklists are not trace events, so the trace starts from a saved stage-8 state.
                Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();var origin=CaptureProgress();
                recorder=new InputTrace(path);for(int action=0;action<=(int)HilarSubstep.Dissect;action++)HilarSubstepForTest(action);
                recorder.Dispose();recorder=null;string expected=JsonUtility.ToJson(CaptureProgress());
                if(InputTrace.Load(path).Any(e=>e.kind=="pointer"&&e.value!=1&&e.value!=2))throw new Exception("Pointer events must record whether they hit the UI");
                Restart();if(!RestoreProgress(origin))throw new Exception("Trace origin did not restore");Refresh();var events=InputTrace.Load(path);foreach(var e in events)ApplyTraceEvent(e);SurgeryUI.ReplayOverUI=0;
                if(JsonUtility.ToJson(CaptureProgress())!=expected||CompletedActions!=(int)HilarSubstep.Dissect+1)throw new Exception("Replayed input trace diverged from the recorded session");
                File.AppendAllText(path,"{\"kind\":\"pointer\",\"time\":-1}\n");bool rejected=false;try{InputTrace.Load(path);}catch(InvalidDataException){rejected=true;}
                if(!rejected)throw new Exception("Out-of-order input trace was accepted");
                Debug.Log("DCL_INPUT_TRACE_SELF_TEST PASS events="+events.Count+" replay-equal=true malformed-rejected=true OSInput=false");
            }
            finally{recorder?.Dispose();recorder=null;if(File.Exists(path))File.Delete(path);}
        }
        readonly struct PointerSample
        {public readonly Vector2 position;public readonly bool held,down,up;public PointerSample(Vector2 p,bool h,bool d,bool u){position=p;held=h;down=d;up=u;}}
        void ListenToPointer()
        {
            pointerPosition=new InputAction("Surgery pointer",InputActionType.PassThrough,"<Mouse>/position");
            pointerButton=new InputAction("Surgery press",InputActionType.Button,"<Mouse>/leftButton");
            pointerPosition.performed+=c=>{if(!replayingInput)pointerSamples.Enqueue(new PointerSample(c.ReadValue<Vector2>(),Mouse.current!=null&&Mouse.current.leftButton.isPressed,false,false));};
            pointerButton.performed+=c=>{if(!replayingInput)pointerSamples.Enqueue(new PointerSample(Mouse.current.position.ReadValue(),true,true,false));};
            pointerButton.canceled+=c=>{if(!replayingInput)pointerSamples.Enqueue(new PointerSample(Mouse.current.position.ReadValue(),false,false,true));};
            pointerPosition.Enable();pointerButton.Enable();
        }
        void OnDestroy(){pointerPosition?.Dispose();pointerButton?.Dispose();recorder?.Dispose();}
        void OnApplicationFocus(bool focused){if(!focused&&!LoadingScreen.Active){pointerSamples.Clear();if(renderSaveLocked)return;CancelGesture();if(world!=null&&world.SkinRetentionActive)world.ReleaseSkinPull();if(!IsHome)SaveProgress();}}

        public readonly struct Step
        {
            public readonly int tool, count;
            public readonly string subtitle, instruction, action;
            public Step(int t, int n, string s, string i, string a) { tool=t; count=n; subtitle=s; instruction=i; action=a; }
        }
        // Discrete target counts are UI rehearsal fixtures, not vessel counts or clinical tolerances.
        public static readonly Step[] Steps = {
            new Step(0,3,"CASE REVIEW","병력·원본 CT·가상 병변을 살펴보고 각 확인 항목을 체크하세요.","케이스 확인"),
            new Step(0,3,"PREOPERATIVE CHECK","환자 준비를 차례로 확인하세요.\n· 금식 12시간\n  (신생견·토이견 6시간)\n· 안연고 바르기\n· 방광 부드럽게 누르기\n· 자세 고정대, 가온패드, 접지판 순서로 놓기\n· 팩 안의 지시 스트립 보기\n수술팀은 마지막 소독자와 따로 준비합니다.\n· 장신구 빼기\n· 면마다 10회 스크럽\n· 팔꿈치 쪽으로 헹구기\n· 타월로 말리기\n· 가운, 폐쇄식 장갑 착용","준비 확인"),
            new Step(1,6,"CLIP & CLEAN","클리퍼를 선택해 복부 표시 구역 위로 드래그하세요. 대형견은 클리퍼를 손바닥으로 감싸 쥐고 다른 손으로 피부를 팽팽히 당긴 채, 드레이프 선보다 넉넉히 넓게 제모하세요. 가장자리의 덜 깎인 털은 젖은 거즈로 훑어냅니다.","제모"),
            new Step(2,ProcedureInteraction.PrepPasses,"ASEPTIC PREPARATION","먼저 절개선을 따라 머리↔꼬리 방향으로 10회 왕복해 닦은 뒤, 중앙에서 바깥으로 작은 원을 그리며(target pattern) 포비돈 소독 → 알코올 린스를 한 세트로 세 세트 닦으세요. 털에 닿은 솜은 버리고, 마지막 분무와 포비돈 5분 접촉은 다음 확인에서 체크합니다.","소독"),
            new Step(3,9,"STERILE FIELD","쿼터 드레이프 네 장을 절개선에서 2 cm 바깥에 놓고, 겹친 모서리 네 곳을 타월 클램프로 고정하세요. 그 위에 가운데가 뚫린 전체 드레이프를 양옆부터, 그다음 머리·꼬리 쪽으로 펼치세요.","드레이프 배치"),
            new Step(4,4,"VENTRAL MIDLINE APPROACH","No.10 날 메스로 피부·피하층을 접근한 뒤, 들어 올린 백선 아래 장기 보호를 확인하며 Mayo 가위로 복벽·복막을 확장하세요. 가위의 무딘 날을 복강 쪽에 넣으세요. 녹색 가이드는 H로 숨깁니다.","절개"),
            new Step(5,3,"ABDOMINAL EXPLORATION","겸자로 복막과 대망을 젖히고, 위·장 사이에서 환축 왼쪽의 비장과 병변을 확인하세요.","복강 탐색"),
            new Step(5,2,"EXPOSE & PROTECT","비장을 드레이프 위의 젖은 수술포에 옮겨 지지하세요. 비장으로 가는 혈관을 확인하고 옆 조직이 다치지 않게 하세요.","비장 노출·지지"),
            new Step(6,HilarBranchCount*HilarBranch.ControlSubsteps,"VASCULAR CONTROL","비장으로 가는 혈관을 하나씩 묶습니다. 비장을 당겨 혈관을 펼치고, 주변을 박리해 겸자로 잡은 뒤, 다른 겸자로 실을 통과시켜 손으로 묶기를 두 번 하세요. 겸자는 혈관과 수직으로 걸고, 췌장 쪽 조직은 건드리지 마세요.","혈관 결찰"),
            new Step(7,HilarBranchCount*HilarBranch.DivisionSubsteps,"SPLENECTOMY","묶은 자리보다 비장 쪽에서 혈관을 자르고, 몸에 남은 끝에서 피가 나지 않는지 확인하세요. 모두 확인하면 비장과 가상 종양을 쟁반으로 옮깁니다.","혈관 분리"),
            new Step(0,3,"HEMOSTASIS & COUNT","아래 세 가지를 확인하세요. 피가 나면 거즈로 누르고, 멎지 않으면 지혈 겸자를 거세요.","지혈·계수 확인"),
            new Step(8,5,"FASCIAL CLOSURE","복벽 층에 바늘을 대고 돌려 통과시킨 뒤, 실을 당겨 조직을 모으고 매듭을 묶어 가위로 자르세요. 외측 복직근초를 단순 연속 봉합으로 닫고, 장력이 오래 가는 흡수성 단사(예: PDS)를 씁니다. 직접 뜬 땀 사이는 약 1 cm 간격으로 자동으로 이어집니다.","복벽 봉합"),
            new Step(8,5,"SUBCUTANEOUS CLOSURE","피하층에 바늘을 대고 돌려 통과시킨 뒤, 실을 당겨 조직을 모으고 매듭을 묶어 가위로 자르세요. 지방만이 아니라 피하 근막을 함께 떠야 장력이 줄고, 흡수성 단사(예: 3-0 Monocryl)로 단순 연속 봉합합니다.","피하 봉합"),
            new Step(8,6,"SKIN CLOSURE","바늘을 대고 돌려 통과시킨 뒤, 실을 당겨 피부 가장자리를 모으고 매듭을 묶어 가위로 자르세요. 피부는 니들홀더가 아니라 Brown-Adson으로 잡고, 가운데부터 맞춰 간격을 반씩 나누면 끝에 dog ear가 생기지 않습니다. 절개선에서 피부 두께만큼 떨어져 뜨고 간격은 그 두 배로 잡습니다. 직접 묶은 땀 사이는 자동으로 채워집니다.","피부 봉합")
        };
        // Automated (batch) runs drive their self-tests from Awake; an uncaught exception there would leave the player idling forever instead of failing.
        void Awake(){try{AwakeCore();}catch(Exception e){if(!Application.isBatchMode)throw;Debug.LogException(e);Debug.LogError("DCL_AWAKE_FAILED "+e.GetType().Name);Application.Quit(1);}}
        void AwakeCore()
        {
            Instance=this;
            var args=Environment.GetCommandLineArgs();
            isolatedRun=Array.Exists(args,arg=>arg=="-surgerySeamAudit"||arg=="-surgeryAnimationAudit"||arg=="-surgeryNeedleHandCheck"||arg=="-surgerySutureSelfTest"||arg=="-surgeryIntegrationSelfTest"||arg=="-surgeryResumeSelfTest"||arg=="-surgerySkinProfileOnly"||arg=="-surgerySelfTest"||arg=="-surgerySkinEdgeAudit"||arg=="-surgerySaveFaultSelfTest"||arg=="-surgeryGuidedWalk"||arg=="-surgeryBleedWalk");
            moduleAudit=Array.IndexOf(args,"-surgeryModuleAudit")>=0;
            int original=Array.IndexOf(args,"-surgeryModuleOriginal");
            if(original>=0&&original==Array.LastIndexOf(args,"-surgeryModuleOriginal")&&original<args.Length-1)moduleOriginal=args[original+1];
            AuditRuntimeModule("before-input");
            StartupPhase.Mark("awake");StartCoroutine(StartupPhase.FirstFrame());
            CTViewer=gameObject.AddComponent<CTVolumeViewer>();
            StartupPhase.Mark("ct_viewer");
            world=gameObject.AddComponent<SurgeryWorld>();
            if(LoadingScreen.Wanted(args)){LoadingScreen.Run(world.InitializeSteps(this),AwakeAfterWorld);return;}
            world.Initialize(this);
            AwakeAfterWorld();
        }
        void AwakeAfterWorld()
        {
            var args=Environment.GetCommandLineArgs();
            StartupPhase.Mark("world_initialized");
            gameObject.AddComponent<SurgeryUI>();
            StartupPhase.Mark("ui");
            inputAudit=Array.IndexOf(args,"-surgeryInputAudit")>=0;
            frameProfile=Array.IndexOf(args,"-surgeryFrameProfile")>=0;SurgeryWorld.FrameProfile=frameProfile;VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.RenderHidden=frameProfile&&Array.IndexOf(args,"-surgeryHideHands")>=0;if(frameProfile){SurgeryWorld.MeasureInstrumentForTest=true;Application.SetStackTraceLogType(LogType.Log,StackTraceLogType.None);if(Array.IndexOf(args,"-surgeryNoVSync")>=0){profileEveryFrame=true;QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;}}
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            MacFramePacing.Attach(gameObject,args);
#endif
            SurgeryGpuDiag.Attach(gameObject,args);
            tissueAudit=Array.IndexOf(args,"-surgeryTissueMotionCapture")>=0;
            if(tissueAudit)Debug.Log("DCL_TISSUE_CLOCK utc="+DateTime.UtcNow.ToString("O")+" unity="+Time.realtimeSinceStartupAsDouble.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" stopwatch="+System.Diagnostics.Stopwatch.GetTimestamp()+" frequency="+System.Diagnostics.Stopwatch.Frequency+" pid="+System.Diagnostics.Process.GetCurrentProcess().Id);
            int capture=Array.IndexOf(args,"-surgerySutureSampleCapture");
            if(inputAudit&&capture>=0)try {
                if(capture!=Array.LastIndexOf(args,"-surgerySutureSampleCapture")||capture>=args.Length-1||!Path.IsPathRooted(args[capture+1]))throw new ArgumentException("One explicit absolute QA output directory required");
                string folder=Path.GetFullPath(args[capture+1]);if(Directory.Exists(folder)||File.Exists(folder))throw new IOException("QA output must be a new directory");
                Directory.CreateDirectory(folder);sutureSampleDirectory=folder;
            }catch(Exception e){Debug.LogWarning("DCL_SUTURE_SAMPLE_CAPTURE_DISABLED "+e.Message);}

            if(sutureSampleDirectory!=null&&Array.IndexOf(args,"-surgerySutureMotionCapture")>=0)StartCoroutine(SutureSeamAudit.ObserveMotion(this,world,sutureSampleDirectory));
            if(sutureSampleDirectory!=null&&tissueAudit&&Array.IndexOf(args,"-surgeryTissueFrameCapture")>=0)StartCoroutine(SutureSeamAudit.ObserveTissue(this,world,sutureSampleDirectory));
            if(Array.IndexOf(args,"-surgerySeamAudit")>=0||Array.IndexOf(args,"-surgeryAnimationAudit")>=0){selfTesting=true;gameObject.AddComponent<SutureSeamAudit>();return;}
            if(Array.IndexOf(args,"-surgeryNeedleHandCheck")>=0){QuitSelfTest();return;}
            if(Array.IndexOf(args,"-surgerySaveFaultSelfTest")>=0)
            {
                selfTesting=true;isolatedRun=true;resumeTestPath=Path.Combine(Path.GetTempPath(),"dcl-save-fault-"+Guid.NewGuid().ToString("N")+".json");isolatedSaveFixture=resumeTestPath;
                try{RunSaveFaultSelfTest();}
                catch(Exception e){Debug.LogException(e);QuitSelfTest(1);return;}
                finally{world.RenderFaultProbe=null;world.RenderStageProbe=null;isolatedSaveFixture=null;File.Delete(resumeTestPath);File.Delete(resumeTestPath+".tmp");resumeTestPath=null;selfTesting=false;}
                QuitSelfTest();return;
            }
            if(Array.IndexOf(args,"-surgerySkinEdgeAudit")>=0)
            {
                selfTesting=true;resumeTestPath=Path.Combine(Path.GetTempPath(),"dcl-edge-audit-"+Guid.NewGuid().ToString("N")+".json");
                try
                {
                    Debug.Log("DCL_CT_EDGE_DEVICE maxTextureSize="+SystemInfo.maxTextureSize+" graphics="+SystemInfo.graphicsDeviceType);
                    Begin(true);while(StageIndex<13)AdvanceSelfTest();
                    if(!TryAction(0,ExpectedTool))throw new Exception("Edge audit first stitch rejected");
                    Debug.Log("DCL_CT_SKIN_EDGE_STATIONS before-completion="+world.SkinEdgeStationAudit());
                    Debug.Log("DCL_CT_SKIN_BOUNDARY_MATCH before-completion="+world.SkinOpeningMatchesSurface());
                    SelectTool(5);string saved=JsonUtility.ToJson(CaptureProgress());
                    foreach(var direction in new[]{Vector2.up,Vector2.down,Vector2.left,Vector2.right})
                    {
                        var start=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(start,true,true,false));
                        if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Edge audit could not bind "+direction);
                        double maxMs=0;for(int i=1;i<=20;i++){var at=start+direction*world.StrokeTravelPixels*i/20f;long tick=System.Diagnostics.Stopwatch.GetTimestamp();HandlePointer(new PointerSample(at,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);maxMs=Math.Max(maxMs,(System.Diagnostics.Stopwatch.GetTimestamp()-tick)*1000.0/System.Diagnostics.Stopwatch.Frequency);if(!world.SkinPullActive)throw new Exception("Edge audit drag rejected "+direction+" step="+i);if(i==1||i%5==0){if(!world.SkinEdgeCurvesValid()||!world.SkinWallCurveMatches()||world.MovedWoundBoundaryError>SurgeryProfile.Load().Get("needle.float_tolerance","m")||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Edge audit intermediate frame diverged "+direction+" step="+i);}}
                        Debug.Log("DCL_CT_EDGE_DIRECTION_TIMING direction="+direction+" maxMs="+maxMs.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" gpu=false");
                        Debug.Log("DCL_CT_EDGE_DIRECTION_AUDIT direction="+direction+" "+world.SkinEdgeStationAudit());
                        Debug.Log("DCL_CT_WALL_CURVE_AUDIT direction="+direction+" "+world.SkinWallCurveAudit());
                        if(!world.SkinKnotShaderReferenceAudit())throw new Exception("Edge audit shader reference mismatch "+direction);
                        if(!world.SkinWallCurveMatches())throw new Exception("Edge audit wall segments diverged "+direction);
                        float boundaryError=world.MovedWoundBoundaryError;Debug.Log("DCL_CT_KNOT_TEXTURE_WALL_ERROR direction="+direction+" metres="+boundaryError.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" gpu=false");
                        if(!world.SkinEdgeCurvesValid()||boundaryError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Edge audit moved boundary diverged "+direction);
                        HandlePointer(new PointerSample(start+direction*world.StrokeTravelPixels,false,false,true));for(int i=0;i<400&&world.SkinPullActive;i++){world.TickSkinPull(Time.fixedDeltaTime);if(i==0||i%100==0){if(!world.SkinEdgeCurvesValid()||!world.SkinWallCurveMatches()||world.MovedWoundBoundaryError>SurgeryProfile.Load().Get("needle.float_tolerance","m")||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Edge audit recovery frame diverged "+direction+" step="+i);}}
                        if(world.SkinPullActive||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Edge audit release did not restore "+direction);
                    }
                    Debug.Log("DCL_CT_EDGE_DIRECTION_SELF_TEST PASS directions=4 slowSteps=20 sampledIntermediate=true sampledRecovery=true release=true historyPreserved=true OSInput=false gpu=false");
                    while(CompletedActions<RequiredActions)if(!TryAction(CompletedActions,ExpectedTool))throw new Exception("Edge audit stitch rejected");
                    Debug.Log("DCL_CT_SKIN_EDGE_STATIONS after-completion="+world.SkinEdgeStationAudit());
                    Debug.Log("DCL_CT_SKIN_BOUNDARY_MATCH after-completion="+world.SkinOpeningMatchesSurface());
                }
                catch(Exception e){if(!Application.isBatchMode)throw;Debug.LogException(e);QuitSelfTest(1);return;}
                finally{File.Delete(resumeTestPath);File.Delete(Path.ChangeExtension(resumeTestPath,"report.txt"));resumeTestPath=null;selfTesting=false;}
                if(Application.isBatchMode){QuitSelfTest();return;}
            }
            if(Array.IndexOf(args,"-surgerySutureSelfTest")>=0)
            {
                selfTesting=true;
                try{RunSutureSelfTest(args);}
                catch(Exception e){if(!Application.isBatchMode)throw;Debug.LogException(e);QuitSelfTest(1);return;}
                finally{selfTesting=false;}
                if(Application.isBatchMode){QuitSelfTest();return;}
            }
            if(Array.IndexOf(args,"-surgeryIntegrationSelfTest")>=0)
            {
                selfTesting=true;
                try{RunIntegrationSelfTest();}
                catch(Exception e){if(!Application.isBatchMode)throw;Debug.LogException(e);QuitSelfTest(1);return;}
                finally{selfTesting=false;}
                if(Application.isBatchMode){QuitSelfTest();return;}
            }
            if(Array.IndexOf(args,"-surgeryResumeSelfTest")>=0)
            {
                selfTesting=true;
                try{RunResumeSelfTest();}
                catch(Exception e){if(!Application.isBatchMode)throw;Debug.LogException(e);QuitSelfTest(1);return;}
                finally{selfTesting=false;}
                if(Application.isBatchMode){QuitSelfTest();return;}
            }
            if(Array.IndexOf(args,"-surgerySkinProfileOnly")>=0)
            {
                selfTesting=true;resumeTestPath=Path.Combine(Path.GetTempPath(),"dcl-skin-profile-"+Guid.NewGuid().ToString("N")+".json");
                try{RunSkinPullPointerSelfTest();Debug.Log("DCL_SKIN_PROFILE_ONLY PASS");}
                catch(Exception e){if(!Application.isBatchMode)throw;Debug.LogException(e);QuitSelfTest(1);return;}
                finally{File.Delete(resumeTestPath);File.Delete(Path.ChangeExtension(resumeTestPath,"report.txt"));resumeTestPath=null;selfTesting=false;}
                if(Application.isBatchMode){QuitSelfTest();return;}
            }
            if(Array.IndexOf(args,"-surgerySelfTest")>=0)
            {
                selfTesting=OperativeToolHand.ComparePoseForTest=true;resumeTestPath=Path.Combine(Path.GetTempPath(),"dcl-self-test-"+Guid.NewGuid().ToString("N")+".json");
                try{RunSelfTest();}
                catch(Exception e){if(!Application.isBatchMode)throw;Debug.LogException(e);QuitSelfTest(1);return;}
                finally{File.Delete(resumeTestPath);File.Delete(Path.ChangeExtension(resumeTestPath,"report.txt"));resumeTestPath=null;selfTesting=OperativeToolHand.ComparePoseForTest=false;}
                if(Application.isBatchMode){QuitSelfTest();return;}
            }
            ListenToPointer();
            StartupPhase.Mark("awake_tests");
            int preview=Array.IndexOf(args,"-surgeryPreviewStage");
            if(preview>=0 && preview+1<args.Length && int.TryParse(args[preview+1],out int stage))
            {
                previewMode=true;Begin(true);int ordinal=Mathf.Clamp(stage,0,StageCount-1);
                for(int previous=0;previous<ordinal;previous++){int id=ActiveStages[previous];for(int action=0;action<Steps[id].count;action++)records[id].Add(action);assisted.Add(id);world.Interaction.FillStage(id);}
                // -surgeryPreviewDone <n> (with -surgeryPreviewStage): the first n actions of the previewed stage are already done, for a half-finished screen check.
                int done=Array.IndexOf(args,"-surgeryPreviewDone");if(done>=0&&done+1<args.Length&&int.TryParse(args[done+1],out int doneCount)&&stage<StageCount)for(int action=0;action<Mathf.Clamp(doneCount,0,Steps[ActiveStages[ordinal]].count-1);action++)records[ActiveStages[ordinal]].Add(action);
                StageIndex=ActiveStages[ordinal];StatusMessage="디자인 검토 화면 · 이전 단계는 표준 완료 상태 · 수행 점수 없음";world.RefreshInteraction();Refresh();
                // -surgeryPreviewStage 13 (one past the last ordinal) opens the completion review with every stage assisted.
                if(stage>=StageCount){int last=ActiveStages[StageCount-1];for(int action=0;action<Steps[last].count;action++)records[last].Add(action);assisted.Add(last);world.Interaction.FillStage(last);TickStageClock();IsComplete=true;world.RefreshInteraction();Refresh();}
                if(Array.IndexOf(args,"-surgeryRestProbe")>=0&&StageIndex==6)StartCoroutine(RestProbe());
                // -surgeryHemostasisLook <0..2> (with -surgeryPreviewStage 9): forced stump bleed advanced to press, clamp or cautery, tool selected, for a screen check.
                // -surgerySealerLook (with -surgeryPreviewStage 7): branch 1 clamped and sealed, sealer held over the band, for a screen check.
                if(Array.IndexOf(args,"-surgerySealerLook")>=0&&StageIndex==8)StartCoroutine(SealerLook());
                int vessels=Array.IndexOf(args,"-surgeryVesselLook");if(vessels>=0&&vessels+2<args.Length&&(StageIndex==8||StageIndex==9))StartCoroutine(VesselLook(args[vessels+1].Split(',').Select(int.Parse).ToArray(),args[vessels+2]));
                int look=Array.IndexOf(args,"-surgeryHemostasisLook");if(look>=0&&look+1<args.Length&&StageIndex==10&&int.TryParse(args[look+1],out int lookStep))StartCoroutine(HemostasisLook(lookStep));
                // -surgeryToolLook <x>,<y>[,<tool>] (with -surgeryPreviewStage): the stage's tool (or the given one) held at this fraction of the screen, for a screen check.
                int toolLook=Array.IndexOf(args,"-surgeryToolLook");if(toolLook>=0&&toolLook+1<args.Length)StartCoroutine(ToolLook(args[toolLook+1].Split(',')));
            }
            StartupPhase.Mark("preview_stage");
            if(Array.IndexOf(args,"-surgerySpleenVisibilityProbe")>=0&&Debug.isDebugBuild)StartCoroutine(SpleenVisibilityProbe());
            int organLook=Array.IndexOf(args,"-surgeryOrganLook");if(organLook>=0&&organLook+1<args.Length&&Debug.isDebugBuild)StartCoroutine(OrganLook(args,organLook));
            int record=Array.IndexOf(args,"-surgeryRecordInput"),replay=Array.IndexOf(args,"-surgeryReplayInput");
            if(record>=0&&record+1<args.Length){recorder=new InputTrace(Path.GetFullPath(args[record+1]));recorder.Write(new InputTraceEvent{kind="screen",position=new Vector2(Screen.width,Screen.height),camera=world.CameraOrbit});}
            if(ShaderWarmup.TracePath(args)!=null&&Array.IndexOf(args,"-surgeryGuidedWalk")<0&&Array.IndexOf(args,"-surgeryBleedWalk")<0){isolatedRun=true;StartCoroutine(TraceShaders());} // with a walk the list records that walk, saved by QuitSelfTest when it passed
            if(Array.IndexOf(args,"-surgeryGuidedWalk")>=0)StartCoroutine(GuidedWalk());
            int bleed=Array.IndexOf(args,"-surgeryBleedWalk");if(bleed>=0)StartCoroutine(BleedWalk(bleed+1<args.Length&&args[bleed+1]=="2"?2:1,Array.IndexOf(args,"quick")>bleed,Array.IndexOf(args,"tie")>bleed,Array.IndexOf(args,"end")>bleed,Array.IndexOf(args,"practice")>bleed));
            // Replays never touch the learner's saved practice.
            if(replay>=0&&replay+1<args.Length){isolatedRun=true;StartCoroutine(ReplayInput(Path.GetFullPath(args[replay+1])));}
        }
        // -surgeryRestProbe (with -surgeryPreviewStage 5 -surgeryOrganGrabLog): forceps, both guided actions, then a fixed pointer, so frame cost can be logged without driving the mouse.
        Vector2? probePointer;bool probeHeld,probeDrags;
        System.Collections.IEnumerator ToolLook(string[] at)
        {
            // The review capture sets its view after 120 frames; the tool follows the pointer in that view.
            yield return null;yield return null;var inv=System.Globalization.CultureInfo.InvariantCulture;
            SelectTool(at.Length>2?int.Parse(at[2],inv):ExpectedTool);probePointer=new Vector2(Screen.width*float.Parse(at[0],inv),Screen.height*float.Parse(at[1],inv));Changed?.Invoke();
            Debug.Log("DCL_TOOL_LOOK tool="+SelectedTool+" pointer="+probePointer.Value.ToString("F1")+" status="+StatusMessage);
            // With -surgeryGripShot <directory>: the same grip with an opaque hand, once the pose has settled.
            for(int f=0;f<90;f++)yield return null;world.CaptureHeldGrip("held-"+SelectedTool);
            for(int f=0;f<45;f++)yield return null;Debug.Log("DCL_TOOL_LIGHT"+world.HeldToolLighting());bool fit=world.OrganClampFitForTest(false,out _,out string placed),lifted=world.OrganClampFitForTest(true,out _,out string raised);Debug.Log("DCL_ORGAN_CLAMP_FIT placed ok="+fit+placed+" | full-width-above ok="+lifted+raised);world.OrganClampRetractorGapForTest(out string gaps);Debug.Log("DCL_ORGAN_CLAMP_RETRACTOR gap"+gaps);
            // -surgeryToolDrag <x>,<y>: once the review view is set, take hold (stage 13 forceps: of the wound edge) and pull this fraction of the screen, still held in the capture. "guide[,<seconds>]" (3 s if left out): along the first 60% of the step's own guide, stage 5 logged per frame; "chord[,<seconds>]": straight between the same two points.
            var args=Environment.GetCommandLineArgs();int drag=Array.IndexOf(args,"-surgeryToolDrag");if(drag<0||drag+1>=args.Length)yield break;
            // As with a mouse: the button counts as pressed, and the tool is posed once more after the sample, in the same frame.
            void Sample(Vector2 at,bool down){probeDrags=true;HandlePointer(new PointerSample(at,true,down,false));world.MoveInstrument(at,SelectedTool,true);}
            Vector2 start,end;var by=args[drag+1].Split(',');
            if(by[0]=="guide"||by[0]=="chord")
            {
                var guide=world.StepGuidePath(out _,out _);if(guide.Length<2){Debug.Log("DCL_TOOL_DRAG no guide path at stage "+StageIndex+", action "+CompletedActions);yield break;}float last=(guide.Length-1)*0.6f,seconds=by.Length>1?float.Parse(by[1],inv):3,from=Time.time,part=0;var cut=StageIndex==5?world.Interaction.Incision[CompletedActions]:null;
                Vector2 At(float station){int i=Mathf.Min((int)station,guide.Length-2);return Vector2.Lerp(guide[i],guide[i+1],station-i);}
                start=guide[0];end=At(last);probePointer=start;probeHeld=true;Sample(start,true);
                for(int f=0;part<1;f++)
                {
                    yield return null;part=Mathf.Clamp01((Time.time-from)/seconds);var p=by[0]=="guide"?At(last*part):Vector2.Lerp(start,end,part);probePointer=p;Sample(p,false);
                    if(cut!=null)Debug.Log("DCL_CUT_FOLLOW frame="+f+" t="+(Time.time-from).ToString("F3",inv)+" blade-station="+(last*part).ToString("F1",inv)+" accepted="+cut.Count+" drawn="+world.DrawnIncisionStations+" of="+cut.Points.Length+" tip-off-pointer-px="+world.HeldTipOffset(p).ToString("F1"));
                }
            }
            else
            {
                start=StageIndex==13&&SelectedTool==5?world.SutureScreenPoint(CompletedActions,false):probePointer.Value;end=start+new Vector2(Screen.width*float.Parse(by[0],inv),Screen.height*float.Parse(by[1],inv));
                probePointer=start;probeHeld=true;Sample(start,true);
                for(int f=1;f<=30;f++){var p=Vector2.Lerp(start,end,f/30f);probePointer=p;Sample(p,false);yield return null;}
            }
            probeDrags=false;
            Debug.Log("DCL_TOOL_DRAG start="+start.ToString("F1")+" end="+end.ToString("F1")+" skin="+world.SkinPullActive+" status="+StatusMessage);world.CaptureHeldGrip("drag-"+SelectedTool);
        }
        System.Collections.IEnumerator RestProbe()
        {
            SelectTool(5);probePointer=new Vector2(Screen.width*0.5f,Screen.height*0.3f);Debug.Log("DCL_REST_PROBE phase=before pointer="+probePointer.Value);
            for(int f=0;f<600;f++)yield return null;
            Debug.Log("DCL_REST_PROBE guideReusePx="+world.GuideStartReuseErrorForTest().ToString("F3"));
            for(int a=0;a<2;a++){Debug.Log("DCL_REST_PROBE action="+a+" ok="+TryAction(a,5));for(int f=0;f<600;f++)yield return null;}
            Debug.Log("DCL_REST_PROBE phase=rest");Debug.Log("DCL_REST_PROBE guideReusePx="+world.GuideStartReuseErrorForTest().ToString("F3"));for(int f=0;f<1200;f++){SurgeryWorld.MeasureInstrumentForTest=f>=600&&f<605;yield return null;}SurgeryWorld.MeasureInstrumentForTest=false;
            probePointer=new Vector2(Screen.width*0.5f,Screen.height*0.5f);Debug.Log("DCL_REST_PROBE phase=center pointer="+probePointer.Value);
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryDragProbe")<0)yield break;
            for(int f=0;f<600;f++)yield return null;
            // Liver drag: one stroke of 2x the minimum travel over 60 frames, then release and settle.
            if(!world.FreeOrganFixturePoint("liver",out var start)){Debug.Log("DCL_REST_PROBE phase=drag-skip no liver fixture");yield break;}
            var end=start+Vector2.right*world.StrokeTravelPixels*2;
            probePointer=start;probeHeld=true;HandlePointer(new PointerSample(start,true,true,false));Debug.Log("DCL_REST_PROBE phase=drag start="+start+" end="+end+" status="+StatusMessage);
            for(int f=1;f<=60;f++){var p=Vector2.Lerp(start,end,f/60f);probePointer=p;HandlePointer(new PointerSample(p,true,false,false));yield return null;}
            probeHeld=false;HandlePointer(new PointerSample(end,false,false,true));Debug.Log("DCL_REST_PROBE phase=released status="+StatusMessage);
            for(int f=0;f<900;f++)yield return null;
            Debug.Log("DCL_REST_PROBE phase=settled status="+StatusMessage);
        }
        void QuitSelfTest(int exitCode=0){AuditRuntimeModule("before-quit");if(exitCode==0)ShaderWarmup.EndTrace();Application.Quit(exitCode);}
        internal static bool ShouldSaveOnQuit(bool home,bool preview,bool test,bool isolated)=>!home&&!preview&&!test&&!isolated;
        void SaveQuitProgress(string path){if(BlockRenderFault())return;pointerSamples.Clear();CancelGesture();if(world.SkinRetentionActive)world.ReleaseSkinPull();WriteProgress(path);}
        void OnApplicationQuit()
        {
            try{if(ShouldSaveOnQuit(IsHome,previewMode,selfTesting,isolatedRun))SaveQuitProgress(SnapshotPath);}
            catch(Exception error){Debug.LogError("DCL_QUIT_SAVE_FAILED "+error.GetType().Name+": "+error.Message);}
            finally{AuditRuntimeModule("before-quit");}
        }
        void AuditRuntimeModule(string phase)
        {
            if(!moduleAudit || phase=="before-quit"&&moduleFinalRecorded)return;
            if(phase=="before-input")Debug.Log("DCL_SURGERY_PERSISTENT_PATH "+Application.persistentDataPath);
            if(phase=="before-quit")moduleFinalRecorded=true;
            LoadedModuleAudit.Evidence evidence;
            try {
                var assembly=GetType().Assembly;
                evidence=LoadedModuleAudit.Capture(assembly,UnityEngine.AssemblyExtension.GetLoadedAssemblyPath(assembly),moduleOriginal);
                if(phase=="before-input")firstModule=evidence;
                else if(evidence.status=="MATCH"&&!LoadedModuleAudit.SameOriginal(firstModule,evidence)){
                    evidence.status="FAIL";evidence.reason="First/final loaded module and explicit physical original did not remain qualified and identical";
                }
            }
            catch(Exception e){evidence=new LoadedModuleAudit.Evidence{reason=e.GetType().Name+": "+e.Message,physicalPath=moduleOriginal};}
            evidence.phase=phase;Debug.Log("DCL_SURGERY_MODULE "+JsonUtility.ToJson(evidence));
        }
        void Update(){long updateStart=System.Diagnostics.Stopwatch.GetTimestamp();try{world.SyncBowelLoopsInUpdate();world.BeginSessionUpdate();UpdateBody();}finally{world.EndSessionUpdate();double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-updateStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;SurgeryWorld.SessionUpdateMs+=ms;updateMs+=ms;}}
        double updateMs,headMs;bool reviewCancelled;int cancelsForTest;
        void UpdateBody()
        {
            world.TickCameraFollow(Time.unscaledDeltaTime,PointerPressed);world.TickBreathing(Time.unscaledDeltaTime,!selfTesting&&!Application.isBatchMode&&!renderSaveLocked&&!UltrasoundGuide.Active&&!PointerPressed&&!knotGesture&&!sutureThrowGesture&&!world.KnotFinishing&&!world.SkinPullActive&&!world.SpleenMotionActive);{long headStart=System.Diagnostics.Stopwatch.GetTimestamp();ShowHilarBleeding();ShowHemostasis();world.ShowDissection(dissectWindow);headMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-headStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;}
            var keys=replayingInput?null:Keyboard.current;var mouse=Mouse.current; // a replay takes no live keys, orbit or scroll
            if(renderSaveLocked){pointerSamples.Clear();if(keys!=null&&keys.escapeKey.wasPressedThisFrame&&!IsHome){IsHome=true;Refresh();}return;}
            if(UltrasoundGuide.Active){pointerSamples.Clear();world.HideInstrument();return;} // the guide owns pointer, keys and camera
            if(keys!=null&&keys.f12Key.wasPressedThisFrame)
            {string path=Path.Combine(Application.persistentDataPath,"surgery-screen.png");ScreenCapture.CaptureScreenshot(path);Debug.Log("DCL_SCREENSHOT "+path);}
            if(keys!=null&&keys.hKey.wasPressedThisFrame&&!IsReviewOpen)ToggleGuides();
            // Cmd+1..9, Cmd+0 pick the toolbar tools in order (testing shortcut, no on-screen hint).
            if(keys!=null&&!IsHome&&!IsReviewOpen&&(keys.leftMetaKey.isPressed||keys.rightMetaKey.isPressed))for(int n=0;n<10;n++)if(n!=6&&keys[Key.Digit1+n].wasPressedThisFrame)SelectTool(n);
            if(keys!=null&&keys.rKey.wasPressedThisFrame&&!IsReviewOpen)ToggleSkinRetention();
            if(keys!=null&&keys.gKey.wasPressedThisFrame&&!IsReviewOpen)ToggleGrip();
            // The window ends a gesture under way once, when it opens; nothing can start a new one under it. In every frame this redrew the vessels and searched for the guide again.
            if(IsReviewOpen){pointerSamples.Clear();if(!reviewCancelled){reviewCancelled=true;CancelGesture();}return;}reviewCancelled=false;
            if(keys!=null&&keys.escapeKey.wasPressedThisFrame)ToggleHome();
            // The operation waits while another program is in front, and one long stall is not taken as blood lost all at once.
            TickFlow();if(!selfTesting&&(Application.isFocused||walking))TickVitals(Mathf.Min(Time.unscaledDeltaTime,.5f));
            // Arrow keys orbit the camera around the fixed patient (left/right yaw, up/down toward a top-down view).
            if(keys!=null&&!IsHome)
            {
                const float arrowPixelsPerSecond=240; // ponytail: fixed key speed in drag-pixel units; registry input if users want it tunable
                float step=arrowPixelsPerSecond*Time.unscaledDeltaTime,x=0,y=0;
                if(keys.leftArrowKey.isPressed)x-=step;if(keys.rightArrowKey.isPressed)x+=step;
                if(keys.upArrowKey.isPressed)y-=step;if(keys.downArrowKey.isPressed)y+=step;
                if(x!=0||y!=0)OrbitCamera(x,y);
            }
            if(probePointer.HasValue){if(pendingFreeOrganRegrab)TryPendingFreeOrganRegrab(probePointer.Value,probeHeld);if(replayingFreeOrgan)PumpDeferredOrganPath();if(!probeDrags)world.MoveInstrument(probePointer.Value,SelectedTool,probeHeld||PointerPressed);return;}
            if(mouse==null){if(skinPullGesture||forcepsGesture>=0||freeOrganGesture||pendingFreeOrganRegrab||replayingFreeOrgan)CancelGesture();pointerSamples.Clear();return;}
            // Preserve each pointer transition even when a complete drag arrives in one render frame.
            long pointerStart=System.Diagnostics.Stopwatch.GetTimestamp();
            while(pointerSamples.Count>0){var next=pointerSamples.Dequeue();HandlePointer(next);if(next.up)recorder?.Write(new InputTraceEvent{kind="status",text="stage="+StageIndex+" actions="+CompletedActions+" tool="+SelectedTool+" errors="+Errors+" "+StatusMessage,camera=world.CameraOrbit});}
            pointerMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-pointerStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            if(replayingInput&&replayPointer==null)return;
            Vector2 position=replayingInput?replayPointer.Value.position:mouse.position.ReadValue();bool pressed=replayingInput?replayPointer.Value.held||replayPointer.Value.down:mouse.leftButton.isPressed;
            if(pendingFreeOrganRegrab)TryPendingFreeOrganRegrab(position,pressed);
            if(replayingFreeOrgan)PumpDeferredOrganPath();
            if(!SurgeryUI.PointerOverUI(position))
            {
                if(!replayingInput&&mouse.rightButton.isPressed){var delta=mouse.delta.ReadValue();OrbitCamera(delta.x,delta.y);}
                float scroll=replayingInput?0:mouse.scroll.ReadValue().y;if(scroll!=0){if(FreeSutureMode&&ActiveSuture.phase==SuturePhase.Drive)SetExamDepthMillimetres(Mathf.Clamp(ActiveSuture.depth+Mathf.Sign(scroll)*world.ExamDepthStep,0,world.ExamDepthMaximum)*1000);else ZoomCamera(Mathf.Sign(scroll));}
                long moveStart=System.Diagnostics.Stopwatch.GetTimestamp();world.MoveInstrument(position,SelectedTool,pressed);moveMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-moveStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            }else world.HideInstrument();
        }
        // -surgeryFrameProfile: one line per frame over 12 ms with where the time went (pointer handling includes the render it triggers).
        // unscaledDeltaTime is the previous frame's duration, so the buckets are held one frame and logged against the interval they produced.
        readonly double[] previousProfile=new double[22];Unity.Profiling.ProfilerRecorder allocated;bool profileEveryFrame;readonly UnityEngine.FrameTiming[] frameTiming=new UnityEngine.FrameTiming[1];
        void LateUpdate()
        {
            if(!frameProfile)return;float ms=Time.unscaledDeltaTime*1000;var p=SurgeryWorld.ProfileMs;var q=previousProfile;
            UnityEngine.FrameTimingManager.CaptureFrameTimings();var timing=frameTiming;string gpu=UnityEngine.FrameTimingManager.GetLatestTimings(1,timing)==1?" mainMs="+timing[0].cpuMainThreadFrameTime.ToString("F1")+" renderThreadMs="+timing[0].cpuRenderThreadFrameTime.ToString("F1")+" gpuMs="+timing[0].gpuFrameTime.ToString("F1"):" gpuMs=na";
            if(ms>12||profileEveryFrame)Debug.Log("DCL_FRAME_PROFILE frameMs="+ms.ToString("F1")+gpu+" pointerMs="+q[0].ToString("F1")+" moveMs="+q[1].ToString("F1")+" pediclesMs="+q[2].ToString("F1")+" vascularMs="+q[3].ToString("F1")+" spleenMs="+q[4].ToString("F1")+" renderMs="+q[5].ToString("F1")+" handMs="+q[6].ToString("F1")+" handCalls="+q[7].ToString("F0")+" handSkipped="+q[8].ToString("F0")+" updateMs="+q[9].ToString("F1")+" headMs="+q[10].ToString("F1")+" uiMs="+q[11].ToString("F1")+" guideMs="+q[12].ToString("F1")+" pathMs="+q[13].ToString("F1")+" guideMeasures="+q[14].ToString("F0")+" supportTargetMs="+q[15].ToString("F1")+" supportPoseMs="+q[16].ToString("F1")+" holderPoseMs="+q[17].ToString("F1")+" sutureSelectMs="+q[18].ToString("F1")+" toolDragMs="+q[19].ToString("F1")+" followMs="+q[20].ToString("F1")+" allocatedKB="+q[21].ToString("F0")+" stage="+StageIndex+" actions="+CompletedActions);
            q[0]=pointerMs;q[1]=moveMs;q[2]=p[0];q[3]=p[1];q[4]=p[2];q[5]=p[3];q[6]=VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.EvaluateMs;q[7]=VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.Evaluations;q[8]=VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.SkippedEvaluations;q[9]=updateMs;q[10]=headMs;q[11]=SurgeryUI.UpdateMs;q[12]=SurgeryUI.GuideMs;q[13]=SurgeryUI.PathMs;q[14]=SurgeryWorld.GuideMeasures;q[15]=p[4];q[16]=p[5];q[17]=p[6];q[18]=p[7];q[19]=p[8];q[20]=p[9];if(!allocated.Valid)allocated=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,"GC Allocated In Frame");q[21]=allocated.LastValue/1024.0;
            Array.Clear(p,0,p.Length);pointerMs=moveMs=updateMs=headMs=0;SurgeryUI.UpdateMs=SurgeryUI.GuideMs=SurgeryUI.PathMs=0;SurgeryWorld.GuideMeasures=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.EvaluateMs=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.Evaluations=0;VetLabXR.Redesign.Spatial.FullInfluenceHandSkin.SkippedEvaluations=0;
        }
        void CaptureHeldSutureSample(PointerSample sample)
        {
            if(sutureSampleDirectory==null||!sample.held||sample.up||StageIndex!=13||(SkinSuture.phase!=SuturePhase.Drive&&SkinSuture.phase!=SuturePhase.PullThrough&&SkinSuture.phase!=SuturePhase.Approximate))return;
            float progress=world.SkinSutureProgress;if(!float.IsFinite(progress)||progress<0.5f||progress>=1)return;
            string key=SkinSuture.method+"-"+CompletedActions+"-"+SkinSuture.phase;if(!capturedSutureSamples.Add(key))return;
            string path=Path.Combine(sutureSampleDirectory,key+"-sample"+pointerSampleId+"-frame"+Time.frameCount+".png");
            try {
                world.CaptureSkinSutureSample(path);
                Debug.Log("DCL_SUTURE_SAMPLE_CAPTURE path="+path+" method="+SkinSuture.method+" stitch="+CompletedActions+" phase="+SkinSuture.phase+" sampleId="+pointerSampleId+" frame="+Time.frameCount+" pointer="+sample.position.ToString("R")+" inputProgress="+progress.ToString("R")+" heldPreview=true committed=false UIExcluded=true OSDisplayedFrame=false");
            }catch(Exception e){Debug.LogWarning("DCL_SUTURE_SAMPLE_CAPTURE_FAILED "+key+" "+e.GetType().Name+": "+e.Message);}
        }
        // Live judgement while a hilar drag is held (user 2026-11-28 "D"): the value the release will be judged on and its accepted band,
        // all as fractions of the gauge; null when no such drag is under way.
        public readonly struct LiveGauge{public readonly string label;public readonly float value,min,max;public readonly Vector2 pointer;public LiveGauge(string label,float value,float min,float max,Vector2 pointer){this.label=label;this.value=Mathf.Clamp01(value);this.min=min;this.max=max;this.pointer=pointer;}public bool InBand=>value>=min&&value<=max;}
        public LiveGauge? Live{get;private set;}
        // Saved amount of the full drape with the finished sides open and the side in turn open by this share.
        float FullDrapeStep(float share)=>Mathf.Min(1,(Preparation.fullDrapeDirection+share)/PreparationReadiness.FullDirections.Length);
        // Only the side in turn opens, by as much as it is pulled; a pull any other way opens nothing. The first side is the one pulled first:
        // if it was let go part way and the hand now pulls the opposite side, that one opens instead.
        float FullDrapePulled(Vector3 pull,float pulled)
        {
            if(!PreparationReadiness.AcceptFullDirection(Preparation.fullDrapeDirection,pull.x,pull.z,fullDrapeFirstSide))return FullDrapeStep(0);
            if(Preparation.fullDrapeDirection==0){float side=Mathf.Sign(pull.x);if(fullDrapeFirstSide==-side)drapeBaseline=0;fullDrapeFirstSide=side;}
            return FullDrapeStep(pulled);
        }
        void HandlePointer(PointerSample sample)
        {
            Live=null;
            recorder?.Write(new InputTraceEvent{kind="pointer",position=sample.position,held=sample.held,down=sample.down,up=sample.up,value=SurgeryUI.PointerOverUI(sample.position)?2:1,camera=world.CameraOrbit,focus=world.CameraFocus});
            if(sample.down)continuedHilar=liveDissect=false;
            if(selfTesting&&sample.down)world.AuditRetractorSight(sample.position);
            if(sutureSampleDirectory!=null)pointerSampleId++;
            Vector2 position=sample.position;
            if(inputAudit&&!selfTesting&&sample.down)Debug.Log("DCL_INPUT_SYSTEM mouse="+position+" screen="+Screen.width+"x"+Screen.height+" ui="+SurgeryUI.PointerOverUI(position));
            if(inputAudit&&tissueAudit&&!selfTesting&&(IsTissueAuditStage(StageIndex,true)||IsTissueAuditStage(StageIndex,false))&&(sample.down||sample.held||sample.up))Debug.Log("DCL_TISSUE_POINTER source=unity-input-queue frame="+Time.frameCount+" time="+Time.realtimeSinceStartupAsDouble.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" stage="+StageIndex+" down="+sample.down+" held="+sample.held+" up="+sample.up+" x="+position.x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" y="+position.y.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            if(lavaging){lavaging=!sample.up&&!HemostasisActive&&!SurgeryUI.PointerOverUI(position);world.Lavage(!lavaging?0:SelectedTool==SalineBowl?1:-1,position);if(!lavaging)capturingField=false;return;}
            if(hemostasisGesture){ContinueHemostasis(sample,position);return;}
            if(pressBranch>=0){PressVessel(sample,position);return;}
            if(drapeArmed||drapeGesture>=0)
            {
                if(drapeGesture<0 && sample.held && !SurgeryUI.PointerOverUI(position) && Vector2.Distance(position,world.TargetScreenPoint(DrapeIndex))<world.AcquireRadiusPixels)
                {drapeGesture=DrapeIndex;strokeOrigin=position;drapeBaseline=world.Interaction.Drapes[drapeGesture];drapeArmed=false;}
                bool fullDrape=drapeGesture==DrapeNames.Length-1;float pulled=0;
                if(drapeGesture>=0 && !SurgeryUI.PointerOverUI(position))
                {
                    var pull=world.ScreenFieldPoint(position)-world.ScreenFieldPoint(strokeOrigin);
                    pulled=Mathf.Clamp01(pull.magnitude/(IsClampAction(drapeGesture)?world.ClampTravel(drapeGesture):world.DrapeUnfoldDistance));
                    world.PreviewDrape(drapeGesture,Mathf.Max(drapeBaseline,fullDrape?FullDrapePulled(pull,pulled):pulled));Changed?.Invoke();
                }
                if(sample.up){int index=drapeGesture;bool valid=index>=0&&!SurgeryUI.PointerOverUI(position)&&world.PointerInField(position)&&(fullDrape?Mathf.Max(pulled,PreparationReadiness.FullDrapeSide(drapeBaseline,Preparation.fullDrapeDirection)):world.Interaction.Drapes[index])>=world.DrapeCompletionRatio;
                    if(index>=0&&IsClampAction(index))valid=!SurgeryUI.PointerOverUI(position)&&Vector2.Distance(position,world.DrapeEndScreenPoint(index))<world.AcquireRadiusPixels;
                    drapeGesture=-1;drapeArmed=false;if(valid){
                    if(index==DrapeNames.Length-1 && !selfTesting){
                        var delta=world.ScreenFieldPoint(position)-world.ScreenFieldPoint(strokeOrigin);
                        bool direction=PreparationReadiness.AcceptFullDirection(Preparation.fullDrapeDirection,delta.x,delta.z,fullDrapeFirstSide);
                        if(!direction){world.Interaction.Drapes[index]=drapeBaseline;StatusMessage="전체 드레이프는 양측을 먼저 펼친 뒤 머리·꼬리 방향으로 펼치세요.";world.RefreshInteraction();SaveProgress();Changed?.Invoke();return;}
                        if(Preparation.fullDrapeDirection==0)fullDrapeFirstSide=Mathf.Sign(delta.x);
                        Preparation.fullDrapeDirection++;
                        world.Interaction.Drapes[index]=(float)Preparation.fullDrapeDirection/PreparationReadiness.FullDirections.Length;
                        if(Preparation.fullDrapeDirection<PreparationReadiness.FullDirections.Length){StatusMessage="전체 드레이프 · 다음: "+FullDrapeDirectionLabel;world.RefreshInteraction();SaveProgress();Changed?.Invoke();return;}
                    }
                    world.Interaction.Drapes[index]=1;TryAction(index,3);
                    if(index<4&&!selfTesting&&QuarterDrapePulledInward(index,world.ScreenFieldPoint(position)-world.ScreenFieldPoint(strokeOrigin)))TechniqueWarning("쿼터 드레이프는 절개선에서 바깥쪽으로 펼치세요. 안쪽으로 끌어당기면 오염된 면이 창으로 들어옵니다.");
                }else if(index>=0&&IsClampAction(index)){world.Interaction.Drapes[index]=0;world.RefreshInteraction();StatusMessage="클램프는 표시된 모서리 위에서 놓아야 물립니다. 준비함에서 다시 선택해 집으세요.";SaveProgress();Changed?.Invoke();}
                else{if(index>=0&&world.Interaction.Drapes[index]>=(fullDrape?FullDrapeStep(1):1))world.Interaction.Drapes[index]=drapeBaseline;world.RefreshInteraction();StatusMessage="펼친 상태는 유지됩니다. 준비함에서 같은 드레이프를 선택해 끝까지 펼쳐 놓으세요.";SaveProgress();Changed?.Invoke();}}
                return;
            }
            if(continuousPass>=0)
            {
                if(!SurgeryUI.PointerOverUI(position)&&world.PointerInField(position)&&position!=lastStroke)
                {
                    // A sponge that touched hair is discarded: nothing more counts until the pointer is lifted (a fresh sponge on the next stroke).
                    if(StageIndex==3&&!prepHairWarned&&world.PrepOutsideClipped(position)){prepHairWarned=true;TechniqueWarning("솜이 삭모 범위 밖 털에 닿았습니다. 그 솜은 버리세요. 손을 떼면 새 솜으로 바뀌고, 그때까지 닦은 곳은 인정되지 않습니다.");}
                    if(!sweepInterrupted&&!(StageIndex==3&&prepHairWarned)){if(world.Sweep(lastStroke,position,StageIndex,continuousPass))Changed?.Invoke();}sweepInterrupted=false;
                    var path=StageIndex==3?world.Interaction.Prep[continuousPass]:world.Interaction.Incision[continuousPass];
                    if(path.Complete){TryAction(continuousPass,SelectedTool);continuousPass=-1;capturingField=true;}
                    lastStroke=position;
                }
                else if(SurgeryUI.PointerOverUI(position)||!world.PointerInField(position)){lastStroke=position;sweepInterrupted=true;}
                if(sample.up){continuousPass=-1;capturingField=false;world.ClearGesture();SaveProgress();Changed?.Invoke();}return;
            }
            if(sutureThrowGesture)
            {
                if(!sample.up)return;sutureThrowGesture=false;var rules=world.SutureKnotRules;
                if(sutureKnot==null||SurgeryUI.PointerOverUI(position)||Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels){StatusMessage="매듭점에서 절개선을 가로질러 짧게 끌어 던지세요.";Changed?.Invoke();return;}
                string warn=sutureKnot.AddThrow(world.SutureThrowSide(strokeOrigin,position));if(warn!=null)Log("경고",SutureKnotLabel(sutureKnot)+warn);
                StatusMessage=(warn!=null?"경고: "+warn+" ":"")+"던진 횟수 "+sutureKnot.Throws+" / "+rules.throws+(sutureKnot.Throws>=rules.throws?" · 가위로 실 꼬리를 자르세요.":"");Changed?.Invoke();return;
            }
            if(knotGesture)
            {
                // A further throw on a tied knot: a short drag from the knot across the vessel; the side alternates for a square knot.
                if(!sample.up)return;knotGesture=false;var rules=world.KnotRules;
                if(knot==null||SurgeryUI.PointerOverUI(position)||Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels){StatusMessage="매듭점에서 혈관을 가로질러 짧게 끌어 던지세요.";Changed?.Invoke();return;}
                if(!world.TryKnotPull(knot.branch,knot.loop,strokeOrigin,position,out _,out int side)){StatusMessage="매듭을 던질 수 없는 위치입니다.";Changed?.Invoke();return;}
                string warn=knot.AddThrow(side);if(warn!=null)Log("경고","비장 혈관 "+(knot.branch+1)+", "+knot.loop+"번째 결찰: "+warn);
                StatusMessage=(warn!=null?"경고: "+warn+" ":"")+"던진 횟수 "+knot.Throws+" / "+rules.throws+(knot.Throws>=rules.throws?" · 가위로 실 꼬리를 자르세요.":"");Changed?.Invoke();return;
            }
            if(vascularGesture>=0)
            {
                bool exposure=ExposureGesture;world.ShowToolDrag(strokeOrigin,position,-1,!exposure);
                if(exposure&&world.TryExposureTension(strokeOrigin,position,out float live,out var liveOffset))
                {if(!sample.up||liveOffset!=world.ExposureOffset)world.SetExposureOffset(liveOffset);var rules=world.HilarRules;if(!sample.up)Live=new LiveGauge("당기는 힘",live,rules.exposeTensionMin,rules.exposeTensionMax,position);StatusMessage="당기는 힘 "+Mathf.RoundToInt(live*100)+"% · 목표 "+Mathf.RoundToInt(rules.exposeTensionMin*100)+"~"+Mathf.RoundToInt(rules.exposeTensionMax*100)+"%";Changed?.Invoke();}
                if(sample.up&&exposure)
                {
                    int action=vascularGesture,before=CompletedActions;vascularGesture=-1;world.ClearGesture();
                    if(!SurgeryUI.PointerOverUI(position)&&Vector2.Distance(position,strokeOrigin)>=world.StrokeTravelPixels&&world.TryExposureTension(strokeOrigin,position,out float tension,out var offset))
                    {var attempt=world.IdealHilarAttempt(HilarSubstep.Expose,SelectedTool);attempt.tension=tension;measuredHilar=attempt;measuredExposureOffset=offset;TryAction(action,SelectedTool);measuredHilar=null;}
                    else{StatusMessage="당기기가 취소되었습니다. 표시된 점을 잡고 당긴 뒤 놓으세요.";Changed?.Invoke();}
                    if(CompletedActions==before)world.SetExposureOffset(Vector3.zero);return;
                }
                // Continuous ligature: once a held pass crosses the vessel it is recorded and the same drag carries on as the knot pull.
                bool passing=HilarSubstepIs(HilarSubstep.PassFirst)||HilarSubstepIs(HilarSubstep.PassSecond)||CurrentHilarBleeding&&!religationPassed[CurrentHilarBranch];
                if(!sample.up&&passing&&!SurgeryUI.PointerOverUI(position)&&world.LigatureEncircles(CurrentHilarBranch,strokeOrigin,position))
                {
                    int branch=CurrentHilarBranch,before=CompletedActions;bool bleeding=CurrentHilarBleeding;
                    var attempt=world.IdealHilarAttempt(bleeding?HilarSubstep.PassFirst:(HilarSubstep)(NextAction%HilarBranch.ControlSubsteps),SelectedTool);attempt.encircled=true;
                    measuredHilar=attempt;TryAction(NextAction,SelectedTool);measuredHilar=null;
                    if(bleeding?religationPassed[branch]:CompletedActions==before+1)
                    {
                        continuedHilar=true;vascularGesture=NextAction;strokeOrigin=bleeding?Vector2.Lerp(strokeOrigin,position,0.5f):world.TargetScreenPoint(NextAction);
                        StatusMessage="겸자로 실을 혈관 뒤로 통과시켰습니다. 그대로 양손으로 실을 당겨 매듭을 조이세요.";Changed?.Invoke();
                    }
                    return;
                }
                // Continuous dissection: safe spreading accumulates while held; once the window opens the same forceps carries on into the clamp.
                if(!sample.up&&HilarSubstepIs(HilarSubstep.Dissect)&&position!=strokeOrigin&&!SurgeryUI.PointerOverUI(position))
                {
                    int branch=CurrentHilarBranch;var rules=world.HilarRules;
                    if(!world.TryDissectStroke(branch,strokeOrigin,position,out float clearance,out float spread)||clearance<rules.dissectVesselClearance)return;
                    dissectWindow[branch]+=spread;strokeOrigin=position;liveDissect=true;
                    if(dissectWindow[branch]>=rules.dissectWindowMin)
                    {
                        var attempt=world.IdealHilarAttempt(HilarSubstep.Dissect,SelectedTool);attempt.window=dissectWindow[branch];attempt.vesselClearance=clearance;
                        measuredHilar=attempt;int before=CompletedActions;TryAction(NextAction,SelectedTool);measuredHilar=null;
                        if(CompletedActions!=before){dissectWindow[branch]=0;continuedHilar=true;liveDissect=false;vascularGesture=NextAction;StatusMessage="박리 창이 열렸습니다. 그대로 혈관과 수직으로 끌어 겸자로 잡으세요.";Changed?.Invoke();}
                        return;
                    }
                    Live=new LiveGauge("박리 창",dissectWindow[branch]/rules.dissectWindowMin,1,1,position);StatusMessage="박리 창 "+(dissectWindow[branch]*1000).ToString("F1")+" / "+(rules.dissectWindowMin*1000).ToString("F1")+" mm";Changed?.Invoke();return;
                }
                if(sample.up&&CurrentHilarBleeding)
                {
                    // Religation is measured like the original ligature: the pass must encircle, the tie sits where it was grasped.
                    int branch=CurrentHilarBranch;vascularGesture=-1;world.ClearGesture();
                    // The hemostat closed on the vessel without a stroke holds it; a stroke across it passes the thread as before.
                    if(SelectedTool==5&&!religationPassed[branch]&&!SurgeryUI.PointerOverUI(position)&&Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels&&world.TryVesselFraction(branch,position,out float grip)&&hilar[branch].ToggleClamp(grip,out string held))
                    {StatusMessage=held;Log("지혈","가지 "+(branch+1)+" · "+held);SaveProgress();Changed?.Invoke();return;}
                    if(SurgeryUI.PointerOverUI(position)||Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels){StatusMessage=continuedHilar?"실이 혈관 뒤로 통과되어 있습니다. 양손으로 실을 당겨 매듭을 조이세요.":"조작이 취소되었습니다. 혈관을 잡고 움직인 뒤 놓으세요.";Changed?.Invoke();return;}
                    var step=religationPassed[branch]?HilarSubstep.TieFirst:HilarSubstep.PassFirst;var attempt=world.IdealHilarAttempt(step,SelectedTool);
                    if(step==HilarSubstep.PassFirst)attempt.encircled=world.LigatureEncircles(branch,strokeOrigin,position);
                    else{if(!world.TryTieTension(branch,strokeOrigin,position,out float tension)){StatusMessage="매듭을 당길 수 없는 위치입니다.";Changed?.Invoke();return;}attempt.tension=tension;if(world.TryVesselFraction(branch,strokeOrigin,out float at))attempt.position=at;}
                    measuredHilar=attempt;TryAction(NextAction,SelectedTool);measuredHilar=null;return;
                }
                bool pass=HilarSubstepIs(HilarSubstep.PassFirst)||HilarSubstepIs(HilarSubstep.PassSecond),tie=HilarSubstepIs(HilarSubstep.TieFirst)||HilarSubstepIs(HilarSubstep.TieSecond);
                if(tie&&world.TryTieTension(CurrentHilarBranch,strokeOrigin,position,out float pull)){var rules=world.HilarRules;if(!sample.up)Live=new LiveGauge("매듭 장력",pull,rules.tieTensionMin,rules.tieTensionMax,position);StatusMessage="매듭 장력 "+Mathf.RoundToInt(pull*100)+"% · 목표 "+Mathf.RoundToInt(rules.tieTensionMin*100)+"~"+Mathf.RoundToInt(rules.tieTensionMax*100)+"%";if(!sample.up)world.SetTiePreview(CurrentHilarBranch,world.HilarTieFraction(CurrentHilarBranch,HilarSubstepIs(HilarSubstep.TieFirst)?1:2),pull);Changed?.Invoke();}
                // Religation knot: same live feedback while the stump is being tied off.
                if(!sample.up&&CurrentHilarBleeding&&religationPassed[CurrentHilarBranch]&&world.TryTieTension(CurrentHilarBranch,strokeOrigin,position,out float stumpPull)){var rules=world.HilarRules;Live=new LiveGauge("재결찰 장력",stumpPull,rules.tieTensionMin,rules.tieTensionMax,position);StatusMessage="재결찰 장력 "+Mathf.RoundToInt(stumpPull*100)+"% · 목표 "+Mathf.RoundToInt(rules.tieTensionMin*100)+"~"+Mathf.RoundToInt(rules.tieTensionMax*100)+"%";world.SetTiePreview(CurrentHilarBranch,world.TryVesselFraction(CurrentHilarBranch,strokeOrigin,out float at)?at:world.HilarTieFraction(CurrentHilarBranch,1),stumpPull);Changed?.Invoke();}
                if(sample.up&&(pass||tie))
                {
                    int action=vascularGesture,branch=CurrentHilarBranch;var step=(HilarSubstep)(action%HilarBranch.ControlSubsteps);vascularGesture=-1;world.ClearGesture();
                    if(SurgeryUI.PointerOverUI(position)||Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels){StatusMessage=continuedHilar?"실이 혈관 뒤로 통과되어 있습니다. 양손으로 실을 당겨 매듭을 조이세요.":"조작이 취소되었습니다. 표시점을 잡고 움직인 뒤 놓으세요.";Changed?.Invoke();return;}
                    var attempt=world.IdealHilarAttempt(step,SelectedTool);
                    if(pass)attempt.encircled=world.LigatureEncircles(branch,strokeOrigin,position);
                    else if(world.TryTieTension(branch,strokeOrigin,position,out float tension))attempt.tension=tension;else{StatusMessage="매듭을 당길 수 없는 위치입니다.";Changed?.Invoke();return;}
                    int tiedBefore=CompletedActions;measuredHilar=attempt;TryAction(action,SelectedTool);measuredHilar=null;
                    if(tie&&CompletedActions==tiedBefore+1)BeginKnot(branch,step==HilarSubstep.TieFirst?1:2,strokeOrigin,position,attempt.tension);return;
                }
                bool dissect=HilarSubstepIs(HilarSubstep.Dissect),clamp=HilarSubstepIs(HilarSubstep.Clamp);
                if(sample.up&&(dissect||clamp))
                {
                    int action=vascularGesture,branch=CurrentHilarBranch;vascularGesture=-1;world.ClearGesture();
                    // Dissection works at millimetre scale, below the on-screen stroke minimum; the accumulated window guards against click credit.
                    if(!clamp&&liveDissect&&position==strokeOrigin){StatusMessage="박리 창 "+(dissectWindow[branch]*1000).ToString("F1")+" / "+(world.HilarRules.dissectWindowMin*1000).ToString("F1")+" mm";Changed?.Invoke();return;}
                    if(SurgeryUI.PointerOverUI(position)||(clamp?Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels:position==strokeOrigin)){StatusMessage=clamp&&continuedHilar?"겸자를 혈관과 수직으로 더 끌어 잡으세요.":"조작이 취소되었습니다. 표시점을 잡고 움직인 뒤 놓으세요.";Changed?.Invoke();return;}
                    var attempt=world.IdealHilarAttempt(clamp?HilarSubstep.Clamp:HilarSubstep.Dissect,SelectedTool);
                    if(clamp){attempt.clampPerpendicular=world.ClampPerpendicular(branch,strokeOrigin,position);measuredHilar=attempt;TryAction(action,SelectedTool);measuredHilar=null;return;}
                    if(!world.TryDissectStroke(branch,strokeOrigin,position,out float clearance,out float spread)){StatusMessage="혈관 가까운 지방 조직에서 벌리세요.";Changed?.Invoke();return;}
                    var rules=world.HilarRules;dissectWindow[branch]+=spread;
                    if(clearance<rules.dissectVesselClearance||dissectWindow[branch]>=rules.dissectWindowMin)
                    {
                        attempt.window=dissectWindow[branch];attempt.vesselClearance=clearance;measuredHilar=attempt;int before=CompletedActions;TryAction(action,SelectedTool);measuredHilar=null;
                        if(CompletedActions!=before||hilar[branch].Bleeding)dissectWindow[branch]=0;else if(clearance<rules.dissectVesselClearance)dissectWindow[branch]-=spread;return;
                    }
                    StatusMessage="박리 창 "+(dissectWindow[branch]*1000).ToString("F1")+" / "+(rules.dissectWindowMin*1000).ToString("F1")+" mm";Changed?.Invoke();return;
                }
                if(sample.up){int action=vascularGesture;vascularGesture=-1;world.ClearGesture();if(!SurgeryUI.PointerOverUI(position)&&world.CanReleaseVascular(position,action)&&Vector2.Distance(position,strokeOrigin)>=world.StrokeTravelPixels)TryAction(action,SelectedTool);else{StatusMessage="조작이 취소되었습니다. 표시점을 잡고 움직인 뒤 놓으세요.";Changed?.Invoke();}}return;
            }
            if(skinPullGesture)
            {
                if(!SurgeryUI.PointerOverUI(position))world.MoveSkinPull(position);
                if(sample.up||SurgeryUI.PointerOverUI(position)){skinPullGesture=false;bool requested=skinRetentionArmed&&sample.up&&!SurgeryUI.PointerOverUI(position);bool retained=requested&&world.RetainSkinPull();skinRetentionArmed=false;if(retained){StatusMessage="피부를 보조 고정했습니다. R을 다시 누르면 놓습니다.";}else{world.ReleaseSkinPull(sample.up&&!SurgeryUI.PointerOverUI(position));StatusMessage=requested?"보조 손이 피부 접점에 닿지 않아 고정하지 못했습니다. 다시 잡으세요.":"피부를 놓았습니다.";}Changed?.Invoke();}
                return;
            }
            if(draggingView)
            {
                world.Pan(position-lastDragPosition);lastDragPosition=position;
                if(sample.up)draggingView=false;
                return;
            }
            if(replayingFreeOrgan)
            {
                if(replayOrganReleased){if(sample.down)CancelGesture();else return;}
                else
                {
                    if(SurgeryUI.PointerOverUI(position)||!sample.held&&!sample.up){CancelGesture();StatusMessage="장기 조작이 취소되었습니다. 다시 잡으세요.";Changed?.Invoke();return;}
                    if((sample.held||sample.up)&&!EnqueueDeferredOrganPoint(position,sample.held))return;
                    if(sample.up)replayOrganReleased=true;return;
                }
            }
            if(pendingFreeOrganRegrab&&pendingFreeOrganReleased)
            {
                // ponytail: one deferred released drag; a newer grab replaces it if the prior organ work is still running.
                if(!sample.down||SurgeryUI.PointerOverUI(position))return;TryPendingFreeOrganRegrab(position,true);if(replayingFreeOrgan)CancelGesture();pendingFreeOrganRegrab=false;deferredOrganPath.Clear();
            }
            else if(pendingFreeOrganRegrab)
            {
                if((sample.held||sample.up)&&!SurgeryUI.PointerOverUI(position)&&!EnqueueDeferredOrganPoint(position,sample.held))return;
                if(sample.up&&!SurgeryUI.PointerOverUI(position)){pendingFreeOrganReleased=true;pendingFreeOrganEnd=position;TryPendingFreeOrganRegrab(position,true);if(pendingFreeOrganRegrab){StatusMessage="장기 움직임을 정리한 뒤 놓은 위치까지 반영합니다.";Changed?.Invoke();}}
                else if(sample.up||!sample.held||SurgeryUI.PointerOverUI(position)){pendingFreeOrganRegrab=false;deferredOrganPath.Clear();}else TryPendingFreeOrganRegrab(position,true);return;
            }
            if(capturingField){if(sample.up)CancelGesture();return;}
            if(freeOrganGesture)
            {
                if(!SurgeryUI.PointerOverUI(position))world.MoveFreeOrgan(position);
                if(sample.up||SurgeryUI.PointerOverUI(position)){bool failed=forcepsMotionFailed;freeOrganGesture=false;world.ClearGesture(sample.up&&!SurgeryUI.PointerOverUI(position)&&!failed);forcepsMotionFailed=false;if(!failed)StatusMessage="장기를 놓았습니다. 자유 탐색은 실습 점수에 반영되지 않습니다.";Changed?.Invoke();}
                return;
            }
            if(forcepsGesture>=0)
            {
                if(SurgeryUI.PointerOverUI(position)){CancelGesture();StatusMessage="조작이 취소되었습니다. 수술창 안에서 다시 잡으세요.";Changed?.Invoke();return;}
                world.ShowToolDrag(strokeOrigin,position,forcepsGesture);
                if(sample.up){world.FinishSpleenFollowInUpdate();FinishForceps(position);}
                return;
            }
            if(sutureGesture>=0)
            {
                if(SurgeryUI.PointerOverUI(position)){CancelGesture();StatusMessage="봉합 조작이 취소되었습니다. 수술창 안에서 다시 시작하세요.";Changed?.Invoke();return;}
                // Let go where the last held frame was: that frame drew this gesture already, and the finished stitch redraws the scene.
                if(!sample.up||shownSuture!=position)world.ShowGesture(position,sutureGesture);shownSuture=position;
                CaptureHeldSutureSample(sample);
                if(sample.up)FinishSuture(position);
                return;
            }
            if(stroking)
            {
                world.ShowToolDrag(strokeOrigin,position);
                if(!SurgeryUI.PointerOverUI(position)&&Vector2.Distance(position,strokeOrigin)>=world.StrokeTravelPixels)
                {
                    if(strokeStartZone>=0&&world.InStrokeZone(position,strokeStartZone)){TryAction(strokeStartZone,SelectedTool);strokeStartZone=-1;}
                    else if(world.TryStrokeZone(position,out int zone))TryAction(zone,SelectedTool);
                }
                if(sample.up)CancelGesture();
                return;
            }
            if(!sample.down||SurgeryUI.PointerOverUI(position))return;
            AutoThread();
            if(BeginLavage(position))return;
            if(!IsHome&&!IsComplete&&!IsChecklistStage)
            {
                if(StageIndex==10){BeginHemostasis(position);return;}
                if(StageIndex>=11&&StageIndex<=13&&SelectedTool==5&&world.BeginSkinPull(position))
                {skinPullGesture=true;StatusMessage="겸자로 피부를 잡았습니다. 움직인 뒤 놓으세요.";Changed?.Invoke();return;}
                if(StageIndex>=11&&StageIndex<=13&&SelectedTool==5&&WaitForSkinPull(position))return;
                if(StageIndex>=11&&StageIndex<=13&&SelectedTool==5){StatusMessage="보이는 피부 가장자리를 선택하세요.";Changed?.Invoke();return;}
                if(StageIndex==5&&SelectedTool==5&&world.BeginSkinPull(position))
                {skinPullGesture=true;StatusMessage="겸자로 피부를 잡았습니다. 움직인 뒤 놓으세요.";Changed?.Invoke();return;}
                if(StageIndex==5&&SelectedTool==5&&WaitForSkinPull(position))return;
                if(StageIndex==3 && Preparation.BeforeScrub!=null){capturingField=true;StatusMessage="수술 준비 단계의 선행 확인을 완료하세요.";Changed?.Invoke();return;}
                if(StageIndex==3||StageIndex==5)
                {
                    if(world.PointerInField(position)){if(SelectedTool!=ExpectedTool){StatusMessage="현재 단계에는 "+ToolNames[ExpectedTool]+" 도구가 필요합니다.";Changed?.Invoke();capturingField=true;return;}
                    if(!CanAdvance&&world.CanStartSweep(position,StageIndex)){continuousPass=CompletedActions;sweepInterrupted=false;strokeOrigin=lastStroke=position;prepHairWarned=false;if(StageIndex==5&&CompletedActions>=2)TechniqueWarning("가위로 절개를 연장할 때 무딘 날을 복강 안쪽에 두어 장기를 보호하세요.");return;}capturingField=true;StatusMessage=CanAdvance?"완료되었습니다.":"가이드의 시작점에서 시작하세요.";Changed?.Invoke();return;}
                }
                if(StageIndex==4&&world.TryTarget(position,out int drapeTarget,true)){BeginPreparedDrape();if(!drapeArmed)return;drapeGesture=drapeTarget;drapeArmed=false;strokeOrigin=position;drapeBaseline=world.Interaction.Drapes[drapeTarget];return;}
                if(knot!=null&&StageIndex==8&&!SurgeryUI.PointerOverUI(position))
                {
                    if(SelectedTool==6&&Vector2.Distance(position,world.KnotScreenPoint(knot.branch,knot.loop))<=world.AcquireRadiusPixels){knotGesture=true;strokeOrigin=position;return;}
                    if(SelectedTool==7&&world.NearTieTail(position)&&world.TryTagLength(knot.branch,knot.loop,position,out float tag))
                    {
                        var rules=world.KnotRules;string warn=knot.CutTag(tag,rules.tagMin,rules.tagMax);var finished=knot;FinishKnot();
                        if(warn!=null)Log("경고","비장 혈관 "+(finished.branch+1)+", "+finished.loop+"번째 결찰: "+warn);
                        StatusMessage=(warn!=null?"경고: "+warn:"실 꼬리 "+(tag*1000).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+" mm로 잘랐습니다.")+(finished.Throws<rules.throws?" 매듭은 "+finished.Throws+"번만 던졌습니다.":"");startAfterTailCut=AtBorder;Changed?.Invoke();return;
                    }
                    // Anything else with the hand tool leaves the knot; the tool returns to the one the next substep expects.
                    if(SelectedTool==6){FinishKnot();AutoThread();}
                }
                if(PressAtBorder(position))return;
                if(CutInStage8(position))return;
                TakeUpVessel(position);
                if(CurrentHilarBleeding&&SelectedTool==Gauze&&world.TryVesselFraction(CurrentHilarBranch,position,out _)){pressBranch=CurrentHilarBranch;StatusMessage="거즈로 누르고 있습니다. "+(FlowOf(pressBranch)==VesselFlow.Closed?"누르는 동안 피가 멎습니다.":"피가 줄었습니다.");Changed?.Invoke();return;}
                if(CurrentHilarBleeding&&SelectedTool==ExpectedTool&&world.TryVesselFraction(CurrentHilarBranch,position,out _)){vascularGesture=NextAction;strokeOrigin=position;return;}
                if(StageIndex==9&&!IsHome&&!CurrentHilarBleeding&&CompletedActions<RequiredActions&&NextAction%HilarBranch.DivisionSubsteps==0&&SelectedTool==7&&world.TryVesselFraction(CurrentHilarBranch,position,out float cut))
                {
                    // The raised marker is the displayed division point; only clicks elsewhere on the vessel use the measured position.
                    var attempt=world.IdealHilarAttempt(HilarSubstep.Divide,7);if(!(world.TryTarget(position,out int marker)&&marker==NextAction))attempt.position=cut;
                    measuredHilar=attempt;TryAction(NextAction,7);measuredHilar=null;return;
                }
                if(HilarSubstepIs(HilarSubstep.Identify)&&SelectedTool==0&&world.TryVesselFraction(CurrentHilarBranch,position,out float fraction))
                {var attempt=world.IdealHilarAttempt(HilarSubstep.Identify,0);attempt.splenicSide=fraction>=0.5f;measuredHilar=attempt;TryAction(NextAction,0);measuredHilar=null;return;}
                if(HilarSubstepIs(HilarSubstep.Dissect)&&SelectedTool==5&&world.TryDissectStroke(CurrentHilarBranch,position,position,out _,out _)){vascularGesture=NextAction;strokeOrigin=position;return;}
                if(HilarSubstepIs(HilarSubstep.PassFirst)&&SelectedTool==Sealer&&world.TryVesselFraction(CurrentHilarBranch,position,out float seal)){SealBranch(seal);return;}
                if(StageIndex==8&&world.TryTarget(position,out int vascularTarget,true))
                {if(SelectedTool!=ExpectedTool){TryAction(vascularTarget,SelectedTool);return;}if(ExpectedTool==0){TryAction(vascularTarget,0);return;}vascularGesture=vascularTarget;strokeOrigin=position;return;}
                // A further throw on the current closure knot: a short needle-holder drag from the knot across the wound (surgery lecture).
                if(sutureKnot!=null&&sutureKnot.loop==StageIndex&&sutureKnot.branch==completed.Count&&SelectedTool==8&&ActiveSuture.phase==SuturePhase.Cut&&!SurgeryUI.PointerOverUI(position)&&Vector2.Distance(position,world.SutureKnotScreenPoint)<=world.AcquireRadiusPixels){sutureThrowGesture=true;strokeOrigin=position;return;}
                if(StageIndex>=11&&world.TrySutureStart(position,completed.Count)){if(!BeginSuture(position))TryAction(completed.Count,SelectedTool);return;}
                if(StageIndex==13&&SelectedTool==8&&world.PointerTouchesSkin(position)){capturingField=true;TechniqueWarning("니들홀더로 피부를 잡지 마세요. 피부는 Brown-Adson 겸자로 잡습니다.");return;}
                if(StageIndex==2&&world.TryStrokeZone(position,out int strokeZone,true))
                {if(SelectedTool!=Steps[StageIndex].tool){TryAction(strokeZone,SelectedTool);return;}stroking=true;strokeStartZone=strokeZone;strokeOrigin=position;return;}
                if((StageIndex==6||StageIndex==7)&&world.TryTarget(position,out int forcepsTarget,true))
                {if(!BeginForceps(position,forcepsTarget)&&SelectedTool!=Steps[StageIndex].tool)TryAction(forcepsTarget,SelectedTool);return;}
                if(StageIndex==6&&SelectedTool==5&&world.BeginFreeOrgan(position))
                {freeOrganGesture=true;forcepsMotionFailed=false;organContactNotice=0;StatusMessage="장기를 잡았습니다. 자유 탐색은 실습 점수에 반영되지 않습니다.";Changed?.Invoke();return;}
                if(StageIndex==6&&SelectedTool==5&&world.FreeOrganReleasePending&&world.RequestRecoveryRegrab()){pendingFreeOrganRegrab=true;pendingFreeOrganReleased=false;pendingFreeOrganStart=position;deferredOrganPath.Clear();deferredLast=position;pendingFreeOrganStarted=Time.realtimeSinceStartupAsDouble;StatusMessage="장기 움직임을 정리한 뒤 다시 잡습니다.";Changed?.Invoke();return;}
                if(StageIndex==6&&SelectedTool==5&&!string.IsNullOrEmpty(world.OrganContactStatus)){capturingField=true;StatusMessage=world.OrganContactStatus;Changed?.Invoke();return;}
                if(StageIndex==6&&SelectedTool==5&&world.FreeOrganReleasePending){capturingField=true;StatusMessage="이전 장기 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";Changed?.Invoke();return;}
                if((StageIndex==6||StageIndex==7)&&SelectedTool==5&&world.BeginSkinPull(position))
                {skinPullGesture=true;StatusMessage="피부를 당기고 R을 눌러 보조 고정을 예약할 수 있습니다.";Changed?.Invoke();return;}
                if((StageIndex==6||StageIndex==7)&&SelectedTool==5&&WaitForSkinPull(position))return;
                if(world.TryTarget(position,out int target,true)){TryAction(target,SelectedTool);return;}
                if((StageIndex==8||StageIndex==9)&&SelectedTool==5&&world.BeginSkinPull(position))
                {skinPullGesture=true;StatusMessage="겸자로 피부를 잡았습니다. 움직인 뒤 놓으세요.";Changed?.Invoke();return;}
                if((StageIndex==8||StageIndex==9)&&SelectedTool==5&&WaitForSkinPull(position))return;
                if(world.PointerInField(position))
                {
                    if(SelectedTool!=ExpectedTool){StatusMessage="현재 단계에는 "+ToolNames[ExpectedTool]+" 도구가 필요합니다.";Changed?.Invoke();capturingField=true;return;}
                    if(StageIndex==2||StageIndex==3||StageIndex==5){stroking=true;strokeOrigin=position;return;}
                    capturingField=true;string miss=MissHint(position);if(miss!=null){StatusMessage=miss;Changed?.Invoke();}return;
                }
            }
            draggingView=true;lastDragPosition=position;
        }
        bool EnqueueDeferredOrganPoint(Vector2 point,bool held)
        {
            if(!float.IsFinite(point.x)||!float.IsFinite(point.y))
            {CancelGesture();capturingField=held;StatusMessage="장기 조작 좌표를 확인하지 못했습니다. 다시 시도하세요.";Changed?.Invoke();return false;}
            if(point==deferredLast)return true;
            if(deferredOrganPath.Count>=world.DeferredOrganCapacity)
            {CancelGesture();capturingField=held;StatusMessage="장기 조작 경로가 너무 길어 취소했습니다. 천천히 다시 시도하세요.";Changed?.Invoke();return false;}
            deferredOrganPath.Enqueue(point);deferredLast=point;return true;
        }
        void PumpDeferredOrganPath()
        {
            if(!replayingFreeOrgan)return;
            if(forcepsMotionFailed||!world.FreeOrganBound)
            {CancelGesture();StatusMessage="장기 경로를 안전하게 이어가지 못했습니다. 다시 잡으세요.";Changed?.Invoke();return;}
            if(world.FreeOrganStepStamp==replayOrganStep||!world.FreeOrganReplayReady)return;
            if(world.FreeOrganReplayBlocked){CancelGesture();StatusMessage="장기 접촉 제한으로 경로를 중단했습니다. 다시 잡으세요.";Changed?.Invoke();return;}
            if(deferredOrganPath.Count>0){world.MoveFreeOrgan(deferredOrganPath.Dequeue());replayOrganStep=world.FreeOrganStepStamp;return;}
            replayingFreeOrgan=false;
            if(replayOrganReleased){replayOrganReleased=false;freeOrganGesture=false;world.ClearGesture(true);StatusMessage="장기를 놓았습니다. 자유 탐색은 실습 점수에 반영되지 않습니다.";Changed?.Invoke();}
        }
        void TryPendingFreeOrganRegrab(Vector2 position,bool held)
        {
            if(!pendingFreeOrganRegrab)return;bool released=pendingFreeOrganReleased;if(released){position=pendingFreeOrganEnd;held=true;}
            if(!held||IsHome||IsComplete||StageIndex!=6||SelectedTool!=5||!released&&SurgeryUI.PointerOverUI(position)){pendingFreeOrganRegrab=false;deferredOrganPath.Clear();return;}
            if(Time.realtimeSinceStartupAsDouble-pendingFreeOrganStarted>=world.RecoveryRegrabTimeoutSeconds){pendingFreeOrganRegrab=false;deferredOrganPath.Clear();capturingField=!released;StatusMessage=released?"놓은 장기 조작이 이전 계산 지연으로 반영되지 않았습니다. 장기를 다시 잡으세요.":"장기 재잡기 요청이 지연되어 취소됐습니다. 버튼을 놓고 다시 시도하세요. 이전 계산이 끝나야 장기를 다시 잡을 수 있습니다.";Changed?.Invoke();return;}
            if(world.RecoveryRegrabWorkPending){world.RequestRecoveryRegrab();return;}pendingFreeOrganRegrab=false;
            if(world.BeginFreeOrgan(pendingFreeOrganStart)){freeOrganGesture=true;forcepsMotionFailed=false;organContactNotice=0;replayingFreeOrgan=true;replayOrganReleased=released;replayOrganStep=world.FreeOrganStepStamp;StatusMessage="기록된 장기 움직임을 순서대로 반영합니다.";}
            else{deferredOrganPath.Clear();capturingField=!released;StatusMessage=world.OrganContactStatus??"보이는 장기 표면을 다시 잡으세요.";}Changed?.Invoke();
        }
        // Mirrors Update: finish the prior organ work, then apply a drag released while it was waiting.
        // The regrab limit (explore.regrab_wait_timeout) is wall-clock time. The tests block on the worker, which takes longer than that on a
        // busy machine, so the wait restarts once the worker is done; the limit itself is unchanged for a real drag.
        void SettleOrganWorkForTest(){world.TickStomachMotionForTest(Time.fixedDeltaTime);world.WaitForContactBuildForTest();pendingFreeOrganStarted=Time.realtimeSinceStartupAsDouble;}
        void SettleFreeOrganForTest(){SettleOrganWorkForTest();if(pendingFreeOrganRegrab)TryPendingFreeOrganRegrab(default,false);for(int i=0;i<world.DeferredOrganCapacity+2&&replayingFreeOrgan;i++){world.TickStomachMotionForTest(Time.fixedDeltaTime);PumpDeferredOrganPath();}if(pendingFreeOrganRegrab||replayingFreeOrgan||freeOrganGesture)throw new Exception("Released organ drag stayed pending after prior work settled");world.TickStomachMotionForTest(Time.fixedDeltaTime);}
        bool WaitForSkinPull(Vector2 position){if(!world.SkinPullPendingAt(position))return false;capturingField=true;StatusMessage="이전 피부 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";Changed?.Invoke();return true;}
        void ToggleHome(){pointerSamples.Clear();CancelGesture();bool entering=!IsHome;CTViewer.Pause();IsHome=entering;Refresh();if(entering)SaveProgress();}
        void ToggleSkinRetention()
        {
            if(skinPullGesture&&(StageIndex==6||StageIndex==7)){skinRetentionArmed=!skinRetentionArmed;StatusMessage=skinRetentionArmed?"놓으면 피부를 보조 고정합니다. R로 취소할 수 있습니다.":"보조 고정을 취소했습니다.";Changed?.Invoke();return;}
            if(!world.SkinRetentionActive)return;
            if(freeOrganGesture||forcepsGesture>=0||pendingFreeOrganRegrab||replayingFreeOrgan){StatusMessage="현재 조작을 마친 뒤 R로 피부 고정을 해제하세요.";Changed?.Invoke();return;}
            world.ReleaseSkinPull();StatusMessage="피부 고정을 해제했습니다.";Changed?.Invoke();
        }
        void CancelGesture(bool redraw=true){cancelsForTest++;if(lavaging){lavaging=false;world.Lavage(0,default);}sutureThrowGesture=false;if(vascularGesture>=0&&ExposureGesture)world.SetExposureOffset(Vector3.zero,redraw);skinRetentionArmed=false;forcepsMotionFailed=false;pendingFreeOrganRegrab=false;freeOrganGesture=false;replayingFreeOrgan=replayOrganReleased=false;deferredOrganPath.Clear();if(drapeGesture>=0&&!completed.Contains(drapeGesture)&&world.Interaction.Drapes[drapeGesture]>=(drapeGesture==DrapeNames.Length-1?FullDrapeStep(1):1))world.Interaction.Drapes[drapeGesture]=drapeBaseline;if(skinPullGesture)world.ReleaseSkinPull();skinPullGesture=false;drapeArmed=false;drapeGesture=-1;vascularGesture=-1;continuousPass=-1;draggingView=false;stroking=false;capturingField=false;sutureGesture=-1;forcepsGesture=-1;strokeStartZone=-1;hemostasisGesture=false;pressBranch=-1;world.ClearGesture(redraw:redraw);}
        bool BeginForceps(Vector2 position,int target)
        {
            if(IsHome||IsComplete||IsReviewOpen||(StageIndex!=6&&StageIndex!=7)||SelectedTool!=Steps[StageIndex].tool)return false;
            if(StageIndex==6){if(world.ExplorationReleasePending){StatusMessage="이전 조직 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";Changed?.Invoke();return false;}world.PrepareExplorationGesture();if(target<2&&!world.BindExplorationContact(target,position)){StatusMessage="표시된 조직 표면이 보이는 위치에서 다시 선택하세요.";Changed?.Invoke();return false;}if(target==1&&!world.PrepareOmentumContact()){world.PrepareExplorationGesture();StatusMessage=world.OrganContactStatus;Changed?.Invoke();return false;}}
            if(StageIndex==7||(StageIndex==6&&target==2)){if(world.SpleenReleasePending){StatusMessage="이전 비장 움직임을 반영 중입니다. 잠시 후 다시 잡으세요.";Changed?.Invoke();return false;}if(!world.CheckSpleenPointer(position)){StatusMessage=world.SpleenReturning?"비장이 제자리로 돌아오는 중입니다. 표면이 보이면 다시 선택하세요.":world.SpleenGuideSearching?"비장 표면 위치를 찾는 중입니다. 잠시 후 다시 선택하세요.":"보이는 비장 표면을 선택하세요.";Changed?.Invoke();return false;}world.PrepareSpleenGesture();if(!world.BindSpleenContact(position)){StatusMessage=world.SpleenContactRefusal??"보이는 비장 표면을 선택하세요.";Changed?.Invoke();return false;}}
            forcepsMotionFailed=false;forcepsGesture=target;strokeOrigin=position;StatusMessage=StageIndex==7&&target==0?"비장을 잡았습니다. 드레이프 위의 흰 수술포 중앙에 내려놓으세요.":"겸자로 잡았습니다. 수술창 또는 지지 수술포 안에서 움직인 뒤 놓으세요.";Changed?.Invoke();return true;
        }
        bool FinishForceps(Vector2 position)
        {
            int target=forcepsGesture;bool limitBlocked=world.SpleenLimitBlocked&&((StageIndex==7&&target>=0)||(StageIndex==6&&target==2));bool motionFailed=forcepsMotionFailed;bool validRelease=target>=0&&!limitBlocked&&!motionFailed&&(selfTesting||!SurgeryUI.PointerOverUI(position))&&world.CanReleaseForceps(position,target)&&(StageIndex==7&&target==0?position!=strokeOrigin:Vector2.Distance(position,strokeOrigin)>=world.StrokeTravelPixels);bool releaseOnPad=StageIndex==7&&target==0&&validRelease;bool releaseExploration=StageIndex==6&&target==2&&validRelease;int finishMembrane=StageIndex==6&&target<2&&validRelease?target:-1;forcepsMotionFailed=false;forcepsGesture=-1;world.ClearGesture(false,releaseOnPad||releaseExploration,finishMembrane);
            if(target<0)return false;
            if(limitBlocked){StatusMessage=SpleenLimitMessage;Changed?.Invoke();return false;}
            if(motionFailed){StatusMessage="장기 움직임을 표시하지 못해 조작을 완료하지 않았습니다. 다시 시도하세요.";Changed?.Invoke();return false;}
            if((!selfTesting&&SurgeryUI.PointerOverUI(position))||!world.CanReleaseForceps(position,target)||(StageIndex==7&&target==0?position==strokeOrigin:Vector2.Distance(position,strokeOrigin)<world.StrokeTravelPixels))
            {StatusMessage=StageIndex==7?"비장을 드레이프 위의 흰 수술포 중앙에 놓으세요. 잘못 놓은 조작은 기록되지 않습니다.":"겸자 조작이 취소되었습니다. 표시점을 잡고 수술창 안에서 움직인 뒤 놓으세요.";Changed?.Invoke();return false;}
            if(StageIndex==7&&target==0){world.BeginSpleenSupportSettlement();StatusMessage="비장을 지지 위치에 내려놓는 중입니다.";Changed?.Invoke();return true;}
            if(finishMembrane>=0){StatusMessage="조직 움직임을 반영 중입니다.";Changed?.Invoke();return true;}
            if(releaseExploration){StatusMessage="비장 움직임을 반영 중입니다.";Changed?.Invoke();return true;}
            return TryAction(target,SelectedTool);
        }
        internal bool CompleteExplorationSpleenRelease()=>StageIndex==6&&!IsHome&&!IsComplete&&!completed.Contains(2)&&TryAction(2,Steps[6].tool);
        internal bool CompleteExplorationMembraneRelease(int target)=>StageIndex==6&&!IsHome&&!IsComplete&&target>=0&&target<2&&!completed.Contains(target)&&TryAction(target,Steps[6].tool);
        internal bool CompleteSpleenSupportSettlement()=>StageIndex==7&&!IsHome&&!IsComplete&&!completed.Contains(0)&&TryAction(0,Steps[7].tool);
        Vector2? shownSuture;
        public bool BeginSuture(Vector2 position)
        {if(BlockRenderFault())return false;
            if(IsHome||IsComplete||IsReviewOpen||StageIndex<11||SelectedTool!=ExpectedTool)return false;
            if(!world.TrySutureStart(position,completed.Count))return false;
            if(FreeSutureMode&&!world.BeginFreeSuture(position))return false;
            sutureGesture=completed.Count;shownSuture=null;if(!FreeSutureMode)world.BeginSkinSuture();StatusMessage=StageIndex>=11?world.SkinSutureLabel:"반대편 오른쪽 점까지 연결한 뒤 놓으세요.";Changed?.Invoke();return true;
        }
        public bool FinishSuture(Vector2 position)
        {if(BlockRenderFault())return false;
            int action=sutureGesture;sutureGesture=-1;if(action<0)return false;
            if(StageIndex>=11)
            {
                FreeSutureBite freeBite=null;
                bool accepted=(!SurgeryUI.PointerOverUI(position)||selfTesting)&&(FreeSutureMode?(freeBite=world.FinishFreeSuture(position))!=null:world.FinishSkinSuture(position));
                if(accepted&&FreeSutureMode)ActiveSuture.Put(action,freeBite);
                var previousPhase=ActiveSuture.phase;
                int firstThrowSide=accepted&&previousPhase==SuturePhase.Knot?world.SutureThrowSide(world.SutureScreenPoint(action,false),world.SutureScreenPoint(action,true)):1;
                // The tag is measured on the tails before Accept moves the stitch past the Cut phase.
                float? cutTag=accepted&&previousPhase==SuturePhase.Cut&&!FreeSutureMode&&world.TryCutTag(position,out float tagMetres)?tagMetres:(float?)null;
                bool audit=StageIndex==13&&accepted&&(previousPhase==SuturePhase.Drive||ActiveSuture.method!=SutureMethod.Interrupted&&CompletedActions==0&&previousPhase==SuturePhase.Knot);
                if(audit)AuditSutureTransition("before",previousPhase,action);
                if(!ActiveSuture.Accept(accepted)){world.ClearGesture();StatusMessage=FreeSutureMode?"포인터가 조직을 벗어나 이 동작은 기록하지 않았습니다. 상처 가까이의 조직 위에서 같은 동작을 다시 하세요.":"봉합 동작이 미완료입니다. 현재 표시 경로에서 다시 시작하세요.";Changed?.Invoke();return false;}
                if(ActiveSuture.method!=SutureMethod.Interrupted&&CompletedActions+1<RequiredActions&&(ActiveSuture.phase==SuturePhase.Knot&&CompletedActions>0||ActiveSuture.phase==SuturePhase.Cut))ActiveSuture.phase=SuturePhase.Locked;
                // One finished gesture, one redraw: TryAction or ShowAction below.
                world.ClearGesture(redraw:false);
                string knotNote=previousPhase==SuturePhase.Knot&&ActiveSuture.phase==SuturePhase.Cut?BeginSutureKnot(action,firstThrowSide):previousPhase==SuturePhase.Cut?FinishSutureKnot(action,cutTag):null;
                if(ActiveSuture.phase==SuturePhase.Locked){bool earned=TryAction(action,SelectedTool);if(!earned)world.ShowAction(completed);if(SurgeryWorld.AuditActionsForTest)world.AuditGestureForTest();if(audit&&earned)AuditSutureTransition("after",previousPhase,action);if(knotNote!=null){StatusMessage+=" · "+knotNote;Changed?.Invoke();}return earned;}
                world.ShowAction(completed);if(SurgeryWorld.AuditActionsForTest)world.AuditGestureForTest();StatusMessage=world.SkinSutureLabel;SaveProgress();Changed?.Invoke();if(audit)AuditSutureTransition("after",previousPhase,action);if(knotNote!=null){StatusMessage+=" · "+knotNote;Changed?.Invoke();}
                if(StageIndex==13&&accepted&&FreeSutureMode&&RequiredActions>1){var profile=SurgeryProfile.Load();float planned=Mathf.Abs(profile.Get("suture.z_end","m")-profile.Get("suture.z_start","m"))/(RequiredActions-1);if(SkinBiteTooClose(ActiveSuture.bites,action,planned))TechniqueWarning("봉합 간격이 계획 간격의 절반보다 좁습니다. 가운데부터 반씩 나누어 고르게 놓아야 dog ear가 생기지 않습니다.");}
                return true;
            }
            world.ClearGesture();
            if((!selfTesting&&SurgeryUI.PointerOverUI(position))||!world.AtSutureEnd(position,action))
            {StatusMessage="봉합 연결이 취소되었습니다. 왼쪽 점에서 다시 시작하세요.";Changed?.Invoke();return false;}
            return TryAction(action,SelectedTool);
        }

        void AuditSutureTransition(string side,SuturePhase previous,int stitch)
        {
            if(sutureSampleDirectory==null||selfTesting)return;
            try{Debug.Log("DCL_SUTURE_TRANSITION side="+side+" previousPhase="+previous+" previousStitch="+stitch+" sampleId="+pointerSampleId+" frame="+Time.frameCount+" realtime="+Time.realtimeSinceStartupAsDouble.ToString("R")+" "+world.SkinSutureAuditState);}
            catch(Exception e){Debug.LogWarning("DCL_SUTURE_TRANSITION_AUDIT_FAILED "+e.Message);}
        }

        public void Begin(bool practice)
        {recorder?.Write(new InputTraceEvent{kind="begin",value=practice?1:0,camera=world.CameraOrbit}); knot=sutureKnot=null;knotGesture=sutureThrowGesture=false;world.SetKnotFinishing(-1,0,1);pointerSamples.Clear();Preparation=new PreparationReadiness();SkinSuture=new SutureClosureState();FascialSuture=SutureStandard.DeepLayer();SubcutaneousSuture=SutureStandard.DeepLayer();fullDrapeFirstSide=0; IsPractice=practice; IsHome=false; ShowAnatomy=false; ShowGuides=practice; if(!practice)foreach(var pair in new[]{(state:SkinSuture,index:13),(state:FascialSuture,index:11),(state:SubcutaneousSuture,index:12)}){pair.state.free=true;pair.state.depth=world.NeedleDepth(pair.index);} world.Interaction.Clear(); IsComplete=false; StageIndex=0; Errors=0;ResetStageReport(); history.Clear(); assisted.Clear(); foreach(var record in records)record.Clear();hilarPick=-1; CancelGesture(); world.EndSkinAuditSession(); SelectedTool=-1; StatusMessage="환축과 가상 병변을 먼저 확인하세요."; Refresh();bool wasLocked=renderSaveLocked;renderSaveLocked=false;SaveProgress();if(wasLocked)Changed?.Invoke(); }
        System.Collections.IEnumerator OrganLook(string[] args,int at)
        {
            for(int i=0;i<10;i++)yield return null;if(!ShowAnatomy&&args[at+1]!="spleen")ToggleAnatomy();
            float Angle(int k)=>at+k<args.Length&&float.TryParse(args[at+k],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float v)?v:float.NaN;
            world.LookAtOrgan(args[at+1],Angle(2),Angle(3));Debug.Log("DCL_ORGAN_LOOK "+args[at+1]);
        }
        System.Collections.IEnumerator SpleenVisibilityProbe()
        {
            // A windowed run is a visual check: look from the detail view and give the viewer time before the omentum is retracted.
            if(!Application.isBatchMode){SetView("detail");for(int i=0;i<180;i++)yield return null;}
            for(int i=0;i<30;i++)yield return null;Debug.Log("DCL_SPLEEN_VISIBILITY_PROBE stage="+StageIndex+" "+world.SpleenVisibilityProbe());
            // Stage 6 also reports the spleen after the peritoneum and omentum are retracted (assisted completion, not a learner record).
            if(StageIndex==6&&!completed.Contains(1)){for(int action=CompletedActions;action<2;action++){TryAction(action,Steps[6].tool);if(!Application.isBatchMode){Debug.Log("DCL_SPLEEN_VISIBILITY_PROBE paused after action "+action);for(int i=0;i<600;i++)yield return null;}}{var rise=new System.Text.StringBuilder("DCL_SPLEEN_RISE yMm=");while(world.SpleenRising){rise.Append((world.SpleenPosition.y*1000).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)).Append(' ');yield return new WaitForFixedUpdate();}Debug.Log(rise.Append("frames=fixed").ToString());}for(int i=0;i<30;i++)yield return null;Debug.Log("DCL_SPLEEN_VISIBILITY_PROBE stage="+StageIndex+" after-omentum "+world.SpleenVisibilityProbe());}
            if(Application.isBatchMode)Application.Quit();
        }
        // The ligature is prepared automatically: the forceps carry it behind the vessel, then both hands take its ends for the hand tie.
        // Only the forceps/hand-tie pair switches; any other selected tool stays the learner's choice.
        // -surgeryNoAutoHolder: keep the scissors after a closure cut instead of returning to the needle holder.
        static readonly bool autoHolder=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoAutoHolder")<0;
        // Recorded mouse sessions (stages 8-9) showed most strokes ending silently off target and about 12 s per manual tool change.
        // A press with the right tool that misses the target now says where the target is; guided practice also picks the next tool after a success.
        // Exam mode keeps manual tool choice, because choosing the tool is part of what it records.
        string MissHint(Vector2 position)
        {
            if(!(StageIndex==8||StageIndex==9)||IsHome||IsComplete||CompletedActions>=RequiredActions)return null;
            var target=world.TargetScreenPoint(NextAction);if(!float.IsFinite(target.x)||!float.IsFinite(target.y))return null;
            var d=target-position;string side=Mathf.Abs(d.x)>Mathf.Abs(d.y)*0.5f?(d.x>0?"오른쪽":"왼쪽"):"",up=Mathf.Abs(d.y)>Mathf.Abs(d.x)*0.5f?(d.y>0?"위":"아래"):"";
            return "표시된 목표점에서 시작해야 인식됩니다. 목표는 지금 위치의 "+side+(side!=""&&up!=""?" ":"")+up+"쪽에 있습니다.";
        }
        bool autoToolInTest;
        void AutoNextTool()
        {
            if(selfTesting&&!autoToolInTest||!IsPractice||IsHome||IsComplete||!(StageIndex==8||StageIndex==9)||CanAdvance||knot!=null)return;
            int want=ExpectedTool;if(want<0||want>=ToolNames.Length||want==SelectedTool)return;
            SelectedTool=want;world.SelectTool(want);StatusMessage=(string.IsNullOrEmpty(StatusMessage)?"":StatusMessage+" · ")+"다음 도구 "+ToolNames[want]+" 자동 선택(가이드 실습)";
        }
        void AutoThread(){if(autoHolder&&!AtBorder&&StageIndex>=11&&!IsHome&&!IsComplete&&SelectedTool==7&&ExpectedTool==8){SelectedTool=8;world.SelectTool(8);return;}if(!(StageIndex==8||StageIndex==9&&CurrentHilarBleeding)||IsHome||IsComplete||(SelectedTool!=5&&SelectedTool!=6))return;if(knot!=null&&StageIndex==8&&SelectedTool==6)return;int want=ExpectedTool;if((want==5||want==6)&&want!=SelectedTool){SelectedTool=want;world.SelectTool(want);}}
        // G switches the needle holder between its declared ring and palmed grips (issue #111); other tools report no alternative.
        public void ToggleGrip(){var grip=world.ToggleGrip();if(grip==null)Debug.Log("DCL_GRIP_TOGGLE ignored tool="+SelectedTool+" (one declared grip)");StatusMessage=grip==null?"이 도구는 다른 쥐는 법이 없습니다.":grip==OperativeToolHand.GripMode.Palmed?"손바닥(thenar) 그립":"링 그립";Changed?.Invoke();}
        public void SelectTool(int tool) {if(!renderSaveLocked&&(TakeToolAtBorder(tool)||TakeNeedleToClose(tool)))return;recorder?.Write(new InputTraceEvent{kind="tool",value=tool,camera=world.CameraOrbit});if(BlockRenderFault())return; CancelGesture(!crossing); SelectedTool=tool;AutoThread(); StatusMessage=StageIndex==13&&tool==5?"겸자로 피부를 잡아 당긴 뒤 놓으세요.":SelectedTool>=0&&SelectedTool<ToolNames.Length?ToolNames[SelectedTool]+" 선택됨":"도구를 선택하세요."; world.SelectTool(SelectedTool);SaveProgress(); Changed?.Invoke(); }
        public bool TryAction(int target,int tool)
        {if(BlockRenderFault())return false;FinishKnot();
            if(IsHome||IsComplete||target<0||target>=RequiredActions||completed.Contains(target)&&!(target==NextAction&&CurrentHilarBleeding)) return false;
            if(StageIndex==1 && Preparation.BeforeScrub!=null){StatusMessage="먼저 준비 확인을 순서대로 완료하세요. 확인 응답은 손동작 수행 판정이 아닙니다.";Changed?.Invoke();return false;}
            if(StageIndex==3 && Preparation.BeforeScrub!=null)return false;
            if(StageIndex==4 && (Preparation.BeforeScrub!=null||Preparation.BeforeDrape!=null))return false;
            if(tool!=ExpectedTool&&!(StageIndex>=11&&ActiveSuture.phase==SuturePhase.Locked&&ActiveSuture.method!=SutureMethod.Interrupted&&CompletedActions+1<RequiredActions&&tool==8)) { Errors++; StatusMessage="현재 단계에는 "+ToolNames[ExpectedTool]+" 도구가 필요합니다."; SaveProgress(); Changed?.Invoke(); return false; }
            if((StageIndex==3||StageIndex==4||StageIndex==5||StageIndex==6||StageIndex==8||StageIndex==9||StageIndex>=11) && target!=NextAction)
            { StatusMessage="다음 표시 지점부터 순서대로 진행하세요."; Changed?.Invoke(); return false; }
            if(StageIndex==7&&target==1&&!completed.Contains(0))
            {StatusMessage="먼저 비장을 드레이프 위 수술포에 옮겨 지지하세요.";Changed?.Invoke();return false;}
            if(StageIndex==3||StageIndex==5){var path=StageIndex==3?world.Interaction.Prep[target]:world.Interaction.Incision[target];if(selfTesting)path.Fill();if(!path.Complete)return false;}
            if(StageIndex==4){if(selfTesting){world.Interaction.Drapes[target]=1;if(target==DrapeNames.Length-1){Preparation.fullDrapeDirection=PreparationReadiness.FullDirections.Length;fullDrapeFirstSide=1;}}if(!selfTesting&&target==DrapeNames.Length-1&&Preparation.fullDrapeDirection!=PreparationReadiness.FullDirections.Length)return false;if(world.Interaction.Drapes[target]<1)return false;}
            if(StageIndex==9&&records[8].Count!=Steps[8].count){StatusMessage="비장 혈관을 묶고 확인하는 일을 먼저 끝내세요.";Changed?.Invoke();return false;}
            string hilarMessage=null;
            if(StageIndex==8||StageIndex==9)
            {
                int per=StageIndex==8?HilarBranch.ControlSubsteps:HilarBranch.DivisionSubsteps,branch=target/per;var model=hilar[branch];
                if(model.Bleeding)
                {
                    // Religation earns no action: the pending substep is retried once the bleeding stops.
                    var religate=religationPassed[branch]?HilarSubstep.TieFirst:HilarSubstep.PassFirst;
                    var input=measuredHilar??world.IdealHilarAttempt(religate,tool);measuredHilar=null;
                    if(model.Attempt(religate,input,world.HilarRules,IsPractice,out hilarMessage)==HilarOutcome.Rejected)Errors++;else religationPassed[branch]=religate==HilarSubstep.PassFirst;
                    // A religated early division completes this branch's control substeps.
                    if(CloseEarlyCut(branch))
                    {
                        Log("결과","가지 "+(branch+1)+" · 결찰 전 절단 후 재결찰로 결찰 단계를 마쳤습니다.");world.ShowAction(completed);}
                    AutoThread();StatusMessage=hilarMessage??"실을 통과시켰습니다. 손 매듭으로 조여 지혈하세요.";history.Add("[지혈] 가지 "+(branch+1)+" · "+StatusMessage);SaveProgress();Changed?.Invoke();return false;
                }
                var step=(HilarSubstep)(target%per+(StageIndex==9?(int)HilarSubstep.Divide:0));bool measured=measuredHilar.HasValue;
                var attempt=measured?measuredHilar.Value:world.IdealHilarAttempt(step,tool);measuredHilar=null;int before=model.Done;
                var outcome=model.Attempt(step,attempt,world.HilarRules,IsPractice,out hilarMessage);
                if(outcome==HilarOutcome.Rejected){Errors++;StatusMessage=hilarMessage;SaveProgress();Changed?.Invoke();return false;}
                if(model.Done==before){Errors++;StatusMessage=hilarMessage;Log("결과",""+hilarMessage);SaveProgress();Changed?.Invoke();return false;}
                if(step==HilarSubstep.Expose)world.SetExposureOffset(measured?measuredExposureOffset:Vector3.zero,false);
                if(step==HilarSubstep.TieSecond)world.SetExposureOffset(Vector3.zero,false);
            }
            if(StageIndex>=11&&!selfTesting&&ActiveSuture.phase!=SuturePhase.Locked)return false; // the record, not the closure view: that follows with the redraw below
            string detail=ProcedureDetail;if(StageIndex==3)detail+=" · 안쪽 복귀 "+Mathf.RoundToInt(world.Interaction.InwardShare(target)*100)+"%";completed.Add(target);if(StageIndex>=11){ActiveSuture.NextStitch();AutoThread();} history.Add(StageTitle+": "+detail+" · "+Steps[StageIndex].action+" "+(target+1));
            StatusMessage=AtBorder?BorderNotice:CanAdvance?"이 단계의 연습 동작을 완료했습니다.":Steps[StageIndex].action+" · "+CompletedActions+" / "+RequiredActions;
            world.ShowAction(completed);
            if(StageIndex==7&&target==0)StatusMessage="비장을 젖은 수술포에 지지했습니다. 비장 혈관과 옆 조직을 확인하세요.";
            if(hilarMessage!=null){StatusMessage=hilarMessage;Log("결과",""+hilarMessage);}
            AutoThread();AutoNextTool();SaveProgress();Changed?.Invoke(); return true;
        }
        public void Advance()
        {recorder?.Write(new InputTraceEvent{kind="advance",camera=world.CameraOrbit});if(BlockRenderFault())return;LeaveSutureKnot();FinishKnot();
            if(IsHome||IsComplete)return;
            if(FreeSutureMode&&!CanAdvance){StatusMessage="시험 봉합은 동작 기록을 마친 뒤 다음 단계로 진행합니다. 잘못 놓은 봉합도 결과에 그대로 남습니다.";Changed?.Invoke();return;}
            bool auditOrdinaryNext=StageIndex==9&&CanAdvance;
            CancelGesture(false); // every way on from here redraws
            // Unfinished preparation, skin prep or draping is assisted like any other stage: standard confirmations fill in and the stage is labelled assisted.
            if(!CanAdvance&&(StageIndex==1||StageIndex==3||StageIndex==4)){assisted.Add(StageIndex);Log("자동 보정",""+StageTitle+": 미완료 준비 확인을 교육용 표준 상태로 적용");FillStandardConfirmations(false);if(StageIndex!=1)FillStandardConfirmations(true);if(StageIndex==4){Preparation.fullDrapeDirection=PreparationReadiness.FullDirections.Length;fullDrapeFirstSide=1;}}
            if(LeavesUnfinished){if(StageIndex==10)_=Sites;/* the open vessels are listed before the abdomen is closed */Log("진행",StageTitle+": "+CompletedActions+" / "+RequiredActions+"만 하고 다음 과정으로 감");}
            else if(!CanAdvance)
            {
                assisted.Add(StageIndex);Log("자동 보정",""+StageTitle+": 미완료 동작을 교육용 표준 완료 상태로 적용");
                if(StageIndex==10)AssistHemostasis();world.Interaction.FillStage(StageIndex);for(int i=0;i<RequiredActions;i++)completed.Add(i);if(StageIndex>=11)ActiveSuture.NextStitch();
                world.ShowAction(completed);
            }
            if(StageIndex==Steps.Length-1) { TickStageClock();IsComplete=true; StatusMessage="전 과정 완료 · 임상 수행 능력 평가는 포함되지 않습니다."; Refresh();if(world.CurrentView=="detail")world.SetView("operative"); /* the near view left the head end of the wound under the result card (N191) */ SaveReport();SaveProgress();return; }
            StageIndex++;if(StageIndex==2)StageIndex++;hilarPick=-1;SelectedTool=-1;StatusMessage=IsPractice||StageIndex==10?Instruction:CurrentActionLabel+" 도구와 부위를 선택하세요.";RefreshAndSave();
            if(auditOrdinaryNext)world.AuditVisibility("next10-operative");
        }
        public void Back()
        {recorder?.Write(new InputTraceEvent{kind="back",camera=world.CameraOrbit});if(BlockRenderFault())return; if(IsHome)return;{var no=WayBack();if(no!=null){StatusMessage=no;Changed?.Invoke();return;}}LeaveSutureKnot();FinishKnot();CancelGesture(false);bool reopened=OpenFasciaAgain();IsComplete=false;StageIndex=Mathf.Max(0,StageIndex-1);if(StageIndex==2)StageIndex--;SelectedTool=-1;StatusMessage=reopened?"놓은 땀을 풀고 배 안을 다시 봅니다.":"이전에 수행한 상태로 돌아왔습니다.";RefreshAndSave(); }
        public void Restart() { vitals=null;hemostasis=null;knot=sutureKnot=null;knotGesture=sutureThrowGesture=false;world.SetKnotFinishing(-1,0,1);pointerSamples.Clear();Array.Clear(religationPassed,0,HilarBranchCount);Array.Clear(dissectWindow,0,HilarBranchCount);for(int b=0;b<HilarBranchCount;b++)hilar[b]=new HilarBranch();CancelGesture();world.InvalidateContactTemplate();world.EndSkinAuditSession();Preparation=new PreparationReadiness();SkinSuture=new SutureClosureState();FascialSuture=SutureStandard.DeepLayer();SubcutaneousSuture=SutureStandard.DeepLayer();fullDrapeFirstSide=0;CTViewer.Pause();IsReviewOpen=false;IsHome=true;IsComplete=false;ShowAnatomy=false;ShowGuides=true;world.Interaction.Clear();StageIndex=0;foreach(var record in records)record.Clear();SelectedTool=-1;Errors=0;ResetStageReport();history.Clear();assisted.Clear();Refresh();bool wasLocked=renderSaveLocked;renderSaveLocked=false;if(wasLocked)Changed?.Invoke(); }
        public void FocusLesion(){if(BlockRenderFault())return;CancelGesture();IsReviewOpen=false;CTViewer.Pause();IsHome=false;ShowAnatomy=true;Refresh();world.SetView("detail");}
        public void ToggleAnatomy() {if(BlockRenderFault())return; CancelGesture(false);ShowAnatomy=!ShowAnatomy;Refresh(); }
        void CancelCameraGrab()
        {while(pointerSamples.Count>0)HandlePointer(pointerSamples.Dequeue());if(!skinPullGesture&&!freeOrganGesture&&!pendingFreeOrganRegrab&&!(forcepsGesture>=0&&(StageIndex==7||StageIndex==6&&forcepsGesture==2)))return;CancelGesture();StatusMessage="시점이 바뀌어 잡기를 취소했습니다. 표면을 다시 잡으세요.";Changed?.Invoke();}
        void OrbitCamera(float x,float y){if(x!=0||y!=0)CancelCameraGrab();world.Orbit(x,y);}
        void ZoomCamera(float scroll){if(scroll!=0)CancelCameraGrab();world.Zoom(scroll);}
        public void SetView(string view)
        {recorder?.Write(new InputTraceEvent{kind="view",text=view,camera=world.CameraOrbit});if(BlockRenderFault())return;CancelCameraGrab();world.SetView(view);if(StageIndex==10&&(view=="overview"||view=="detail"))world.AuditVisibility("public-"+view);}
        internal SurgeryVisibilityAudit.State VisibilityState()
        {
            var stages=new SurgeryVisibilityAudit.Stage[records.Length];
            for(int i=0;i<stages.Length;i++){var actions=new int[records[i].Count];records[i].CopyTo(actions);Array.Sort(actions);stages[i]=new SurgeryVisibilityAudit.Stage{index=i,actions=actions,assisted=assisted.Contains(i)};}
            return new SurgeryVisibilityAudit.State{stage=StageIndex,done=CompletedActions,required=RequiredActions,home=IsHome,complete=IsComplete,anatomy=ShowAnatomy,errors=Errors,
                historyCount=history.Count,historySha256=SurgeryVisibilityAudit.Digest(System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(new SavedPractice{history=history.ToArray()}))),stages=stages};
        }
        public void OpenReferences() => Application.OpenURL("https://www.youtube.com/watch?v=ZCVMcnQxQno");
        void Refresh() { if(StageIndex<10)hemostasis=null;SyncHilar();world.SetStage(StageIndex,completed,IsHome,FieldCleared,ShowAnatomy);Changed?.Invoke(); }
        void RefreshAndSave(){if(StageIndex<10)hemostasis=null;SyncHilar();world.SetStage(StageIndex,completed,IsHome,FieldCleared,ShowAnatomy);SaveProgress();Changed?.Invoke();}
        [Serializable] public class SavedSweep{public int[] covered;public int[] paint;}
        [Serializable] public class SavedEvent{public int stage;public string kind,text;}
        [Serializable] public class SavedStage{public int[] actions;public bool assisted;}
        [Serializable] public class SavedPractice{public int version=10,stage,errors,hilarBranch=-1;public float wallStep;public SavedHilarBranch[] hilar;public SavedSweep[] prep,incision;public float[] drapes;public bool practice,complete;public SavedStage[] stages;public string[] history;public SavedEvent[] events;public int[] stageErrors;public PreparationReadiness preparation;public float fullDrapeFirstSide;public SutureClosureState skinSuture,fasciaSuture,subcutisSuture;public bool hemostasisDerived;public SavedHemostasisSite[] hemostasis;public SavedVitals vitals;public SavedPractice ShallowCopy()=>(SavedPractice)MemberwiseClone();}
        SavedPractice CaptureProgress()
        {
            var data=new SavedPractice{stage=StageIndex,hilarBranch=hilarPick,wallStep=world.WallStep,errors=Errors,practice=IsPractice,complete=IsComplete,stages=new SavedStage[Steps.Length],history=history.ToArray(),events=events.ToArray(),stageErrors=(int[])stageErrors.Clone(),preparation=Preparation.Copy(),fullDrapeFirstSide=fullDrapeFirstSide,skinSuture=SkinSuture.Copy(),fasciaSuture=FascialSuture.Copy(),subcutisSuture=SubcutaneousSuture.Copy()};
            data.vitals=Vitals.Save();data.hemostasisDerived=hemostasis!=null;data.hemostasis=hemostasis?.Select(site=>site.Save()).ToArray()??Array.Empty<SavedHemostasisSite>();
            SyncHilar();data.hilar=new SavedHilarBranch[HilarBranchCount];for(int b=0;b<HilarBranchCount;b++)data.hilar[b]=hilar[b].Save();
            data.prep=new SavedSweep[ProcedureInteraction.PrepPasses];data.incision=new SavedSweep[4];data.drapes=(float[])world.Interaction.Drapes.Clone();
            for(int i=0;i<data.prep.Length;i++){var pixels=new List<int>();for(int pixel=0;pixel<world.Interaction.PrepPaint[i].Length;pixel++)if(world.Interaction.PrepPaint[i][pixel])pixels.Add(pixel);data.prep[i]=new SavedSweep{covered=world.Interaction.Prep[i].Capture(),paint=pixels.ToArray()};}
            for(int i=0;i<data.incision.Length;i++)data.incision[i]=new SavedSweep{covered=world.Interaction.Incision[i].Capture()};
            for(int i=0;i<Steps.Length;i++){var actions=new int[records[i].Count];records[i].CopyTo(actions);Array.Sort(actions);data.stages[i]=new SavedStage{actions=actions,assisted=assisted.Contains(i)};}
            return data;
        }
        void SaveProgress()
        {
            if(BlockRenderFault())return;
            if(previewMode)return;
            if(selfTesting&&isolatedRun&&isolatedSaveFixture!=null){if(isolatedSaveFixture!=resumeTestPath)throw new InvalidOperationException("Invalid isolated save fixture");WriteProgress(isolatedSaveFixture);return;}
            if(selfTesting||isolatedRun)return;WriteProgress(SnapshotPath);
        }
        void WriteProgress(string path)
        {if(renderSaveLocked)throw new InvalidOperationException(RenderFaultMessage);Directory.CreateDirectory(Path.GetDirectoryName(path));string temporary=path+".tmp";File.WriteAllText(temporary,JsonUtility.ToJson(CaptureProgress()));if(File.Exists(path))File.Replace(temporary,path,null);else File.Move(temporary,path);}
        // Saves before version 6 recorded two sets (four passes) of skin prep; the lecture standard is three sets.
        static int SavedCount(SavedPractice data,int stage)=>stage==3&&LegacyPrepSave(data)?ProcedureInteraction.LegacyPrepPasses:Steps[stage].count;
        // Version 6 came from two branches: the integration build (three prep sets, five drapes, no hilar branch state)
        // and the hilar build (two prep sets, quarter drapes with towel clamps, hilar branch state). Version 7 holds all of it.
        static bool LegacyHilarSave(SavedPractice data)=>data.version<6||data.version==6&&data.hilar==null;
        static bool LegacyPrepSave(SavedPractice data)=>data.version>=2&&(data.version<6||data.version==6&&data.hilar!=null);
        // Saves before version 8 had no incision-line wipe at the front of each prep pass; version 8 saves had one head-to-tail wipe.
        // A pass that reached the spiral counts the full current line as wiped; a pass still on the line keeps its stations.
        static SavedSweep[] ShiftPrepLine(SavedSweep[] prep,int oldLine,int line,bool toCurrent)
        {
            if(prep==null)return null;var result=new SavedSweep[prep.Length];
            for(int i=0;i<prep.Length;i++){var sweep=prep[i];if(sweep?.covered==null){result[i]=sweep;continue;}
             int[] covered;
             if(toCurrent){var spiral=sweep.covered.Where(c=>c>=oldLine).Select(c=>c-oldLine+line).ToArray();covered=spiral.Length>0?Enumerable.Range(0,line).Concat(spiral).ToArray():sweep.covered;}
             else covered=sweep.covered.Where(c=>c<oldLine).Concat(sweep.covered.Where(c=>c>=line).Select(c=>c-line+oldLine)).ToArray();
             result[i]=new SavedSweep{covered=covered,paint=sweep.paint};}
            return result;
        }
        int LegacyLine(int version)=>version<8?0:world.Interaction.SingleWipeStations;
        SavedPractice AsLegacy(SavedPractice data,int version)
        {
            data.version=version;if(version<6)data.hilar=null;if(version<9)data.prep=ShiftPrepLine(data.prep,LegacyLine(version),world.Interaction.LineStations,false);
            if(version>=2&&version<6){int n=ProcedureInteraction.LegacyPrepPasses;data.prep=data.prep.Take(n).ToArray();var stage=data.stages[3];data.stages[3]=new SavedStage{actions=stage.actions.Where(a=>a<n).ToArray(),assisted=stage.assisted};}
            return data;
        }
        // Test fixture: the shape an older build would have written for the current state.
        SavedPractice CaptureLegacy(int version)
        {
            return AsLegacy(CaptureProgress(),version);
        }
        void MigrateLegacyPrep(SavedPractice data)
        {
            if(!LegacyPrepSave(data)||records[3].Count!=ProcedureInteraction.LegacyPrepPasses)return;
            for(int pass=ProcedureInteraction.LegacyPrepPasses;pass<ProcedureInteraction.PrepPasses;pass++){records[3].Add(pass);world.Interaction.Prep[pass].Fill();var paint=world.Interaction.PrepPaint[pass];for(int i=0;i<paint.Length;i++)paint[i]=true;}
            assisted.Add(3);history.Add("[저장 변환] "+Steps[3].subtitle+": 이전 2세트 기록 · 강의 기준 3세트로 표준 보정");
        }
        bool RestoreProgress(SavedPractice data)
        {
            if(data!=null&&data.version>=2&&data.version<9){data=data.ShallowCopy();data.prep=ShiftPrepLine(data.prep,LegacyLine(data.version),world.Interaction.LineStations,true);}
            if(data==null||(data.version<1||data.version>10)||data.stage<0||data.stage>=Steps.Length||data.errors<0||data.stages==null||data.stages.Length!=Steps.Length)return false;
            if(data.version<5)
            {
                // Old saves never owned free-bite fields, including fields injected into old JSON.
                SutureClosureState Legacy(SutureClosureState value)=>value==null?null:new SutureClosureState{method=value.method,phase=value.phase};
                data=data.ShallowCopy();data.skinSuture=Legacy(data.skinSuture);data.fasciaSuture=Legacy(data.fasciaSuture);data.subcutisSuture=Legacy(data.subcutisSuture);
            }
            bool migratedClamps=false;
            if(data.version>=2&&data.version<7&&data.drapes!=null&&data.drapes.Length==5&&data.stages[4]?.actions!=null)
            {
                // Version 5 saves had no towel clamp actions; a started full drape implies the clamps were already placed.
                var old=data.stages[4];foreach(int action in old.actions)if(action<0||action>4)return false;
                bool fullStarted=Array.IndexOf(old.actions,4)>=0||data.drapes[4]>0;var actions=new List<int>();
                foreach(int action in old.actions)actions.Add(action==4?8:action);if(fullStarted)actions.AddRange(new[]{4,5,6,7});
                var drapes=new float[9];Array.Copy(data.drapes,drapes,4);if(fullStarted)for(int i=4;i<8;i++)drapes[i]=1;drapes[8]=data.drapes[4];
                data=data.ShallowCopy();data.drapes=drapes;data.stages=(SavedStage[])data.stages.Clone();data.stages[4]=new SavedStage{actions=actions.ToArray(),assisted=old.assisted};migratedClamps=fullStarted;
            }
            bool migratedPlate=false;if(data.preparation!=null){var plate=data.preparation.WithGroundPlate();if(plate!=data.preparation){data=data.ShallowCopy();data.preparation=plate;migratedPlate=true;}}
            if(data.preparation!=null && (!data.preparation.Valid() || float.IsNaN(data.fullDrapeFirstSide)||float.IsInfinity(data.fullDrapeFirstSide)||(data.preparation.fullDrapeDirection>0&&Mathf.Abs(data.fullDrapeFirstSide)!=1)))return false;
            if(data.version>=3&&(data.skinSuture==null||!data.skinSuture.Valid()))return false;
            if(data.version>=4&&(data.fasciaSuture==null||data.subcutisSuture==null||!data.fasciaSuture.Valid()||!data.subcutisSuture.Valid()||data.fasciaSuture.method==SutureMethod.Intradermal||data.subcutisSuture.method==SutureMethod.Intradermal))return false;
            int[] legacyCounts={3,3,6,6,4,6,3,2,3,3,3,5,5,6};
            for(int i=0;i<Steps.Length;i++)
            {
                var record=data.stages[i];if(record==null||record.actions==null)return false;int count=data.version==1?legacyCounts[i]:LegacyHilarSave(data)&&i==8?LegacyHilarControlActions:LegacyHilarSave(data)&&i==9?LegacyHilarDivisionActions:SavedCount(data,i);
                var unique=new HashSet<int>();foreach(int action in record.actions)if(action<0||action>=count||!unique.Add(action))return false;
                if(record.assisted&&unique.Count!=count)return false;
                // Exam saves from version 10 on may hold the vessels in any order; each vessel's own actions still run without a gap.
                if((i==8||i==9)&&data.version>=10&&!data.practice){int per=i==8?HilarBranch.ControlSubsteps:HilarBranch.DivisionSubsteps;foreach(int action in unique)if(action%per>0&&!unique.Contains(action-1))return false;}
                else if(data.version>=2&&(i==3||i==4||i==5||i==6||i==8||i==9||i>=11))for(int action=0;action<unique.Count;action++)if(!unique.Contains(action))return false;
            }
            if(data.version>=3&&data.skinSuture.phase!=SuturePhase.Contact&&(data.complete||data.stages[13].actions.Length==Steps[13].count))return false;
            if(data.version>=4&&((data.fasciaSuture.phase!=SuturePhase.Contact&&(data.complete||data.stages[11].actions.Length==Steps[11].count))||(data.subcutisSuture.phase!=SuturePhase.Contact&&(data.complete||data.stages[12].actions.Length==Steps[12].count))))return false;
            if(data.version>=5)
            {
                if(!float.IsFinite(data.wallStep)||data.wallStep<0)return false;
                data=data.ShallowCopy();data.fasciaSuture=world.OntoWall(data.fasciaSuture,11,data.wallStep);data.subcutisSuture=world.OntoWall(data.subcutisSuture,12,data.wallStep);
                foreach(var pair in new[]{(state:data.fasciaSuture,index:11),(state:data.subcutisSuture,index:12),(state:data.skinSuture,index:13)})
                {
                    var state=pair.state;if(state.free==data.practice||state.depth>world.ExamDepthMaximum||state.bites.Length>Steps[pair.index].count)return false;
                    int earned=data.stages[pair.index].actions.Length;if(state.legacyBites>earned||!state.free&&(state.bites.Length!=0||state.legacyBites!=0))return false;
                    if(state.free)for(int i=state.legacyBites;i<earned;i++)if(state.Bite(i)==null)return false;
                    for(int i=0;i<state.bites.Length;i++)if(state.bites[i]!=null&&(!world.ValidFreeBite(state.bites[i])||i>earned))return false;
                    if(state.free&&state.phase!=SuturePhase.Contact&&state.Bite(earned)==null)return false;
                }
            }
            if(data.hilarBranch<-1||data.hilarBranch>=HilarBranchCount)return false;
            var savedHilar=new HilarBranch[HilarBranchCount];
            if(!LegacyHilarSave(data))
            {
                if(data.hilar==null||data.hilar.Length!=HilarBranchCount)return false;
                var control=new HashSet<int>(data.stages[8].actions);var division=new HashSet<int>(data.stages[9].actions);
                for(int b=0;b<HilarBranchCount;b++){if(!HilarBranch.Valid(data.hilar[b])||data.hilar[b].done!=HilarDone(b,control,division))return false;savedHilar[b]=HilarBranch.Load(data.hilar[b]);}
            }
            List<HemostasisSite> savedSites=null;
            if(data.hemostasisDerived)
            {
                if(data.hemostasis==null||data.stage<10)return false;savedSites=new List<HemostasisSite>();
                foreach(var site in data.hemostasis){if(!HemostasisSite.Valid(site,HilarBranchCount)||savedSites.Exists(s=>s.Branch==site.branch))return false;savedSites.Add(HemostasisSite.Load(site,HilarBranchCount));}
                if(savedSites.Exists(s=>s.Bleeding)&&(data.stage!=10&&data.practice||Array.IndexOf(data.stages[10].actions,0)>=0))return false;
            }
            if(data.complete&&!(!data.practice&&data.vitals!=null&&data.vitals.mean<Vitals.ExamStopBelow)&&(data.stage!=Steps.Length-1||data.stages[Steps.Length-1].actions.Length!=Steps[Steps.Length-1].count))return false;
            if(data.preparation!=null && (data.preparation.Has("final-application")&&data.stages[3].actions.Length!=SavedCount(data,3) || data.preparation.fullDrapeDirection>0&&data.stages[4].actions.Length<DrapeNames.Length-1))return false;
            if(data.version>=2)
            {
                if(data.prep==null||data.incision==null||data.drapes==null||data.prep.Length!=SavedCount(data,3)||data.incision.Length!=4||data.drapes.Length!=world.Interaction.Drapes.Length)return false;
                bool SweepMatches(int stage,int i,SavedSweep sweep,int length){bool earned=Array.IndexOf(data.stages[stage].actions,i)>=0;return earned==(sweep.covered.Length==length)&&!(i>data.stages[stage].actions.Length&&sweep.covered.Length>0);}
                for(int i=0;i<data.prep.Length;i++)
                {if(data.prep[i]==null||!world.Interaction.Prep[i].Valid(data.prep[i].covered)||!SweepMatches(3,i,data.prep[i],world.Interaction.Prep[i].Points.Length))return false;
                 if(data.prep[i].paint==null||i>data.stages[3].actions.Length&&data.prep[i].paint.Length>0)return false;var paintSet=new HashSet<int>();foreach(int pixel in data.prep[i].paint)if(pixel<0||pixel>=world.Interaction.PrepPaint[i].Length||!paintSet.Add(pixel))return false;}
                for(int i=0;i<data.incision.Length;i++)if(data.incision[i]==null||!world.Interaction.Incision[i].Valid(data.incision[i].covered)||!SweepMatches(5,i,data.incision[i],world.Interaction.Incision[i].Points.Length))return false;
                for(int i=0;i<data.drapes.Length;i++){float amount=data.drapes[i];if(float.IsNaN(amount)||float.IsInfinity(amount)||amount<0||amount>1||(Array.IndexOf(data.stages[4].actions,i)>=0)!=(amount==1)||i>data.stages[4].actions.Length&&amount>0)return false;}
                int full=DrapeNames.Length-1;
                if(!PreparationReadiness.ValidSavedFullDrape(data.preparation,data.drapes[full],Array.IndexOf(data.stages[4].actions,full)>=0))return false;
            }
            CancelGesture();world.EndSkinAuditSession();world.RestoreExplorationSurfaces();SkinSuture=data.version>=3?data.skinSuture.Copy():new SutureClosureState();FascialSuture=data.version>=4?data.fasciaSuture.Copy():SutureStandard.DeepLayer();SubcutaneousSuture=data.version>=4?data.subcutisSuture.Copy():SutureStandard.DeepLayer();Preparation=data.preparation?.Copy()??new PreparationReadiness();
            if(data.version<5&&!data.practice){foreach(var pair in new[]{(state:SkinSuture,index:13),(state:FascialSuture,index:11),(state:SubcutaneousSuture,index:12)}){pair.state.free=true;pair.state.depth=world.NeedleDepth(pair.index);pair.state.phase=SuturePhase.Contact;pair.state.legacyBites=data.stages[pair.index].actions.Length;pair.state.bites=Array.Empty<FreeSutureBite>();}}
            fullDrapeFirstSide=data.fullDrapeFirstSide;assisted.Clear();history.Clear();events.Clear();Array.Clear(stageSeconds,0,stageSeconds.Length);if(data.events!=null)events.AddRange(data.events);stageErrors=data.stageErrors!=null&&data.stageErrors.Length==Steps.Length?(int[])data.stageErrors.Clone():new int[Steps.Length];if(data.history!=null)history.AddRange(data.history);if(migratedPlate)Log("저장 변환","접지판 확인 항목 추가 · 기존 최종 체위 확인에 맞춰 확인 완료로 보정");if(migratedClamps)history.Add("[저장 변환] 타월 클램프 단계 추가 · 기존 큰 포 기록에 맞춰 클램프 4개를 배치 완료로 보정");if(data.version<5&&!data.practice)history.Add("[이전 시험] 기존 완료 봉합은 자유 조작 결과 미평가");
            world.Interaction.Clear();
            for(int i=0;i<Steps.Length;i++)
            {records[i].Clear();if(data.version==1&&(i==3||i==4||i==5||i==8||i==9)){if(data.stages[i].actions.Length==legacyCounts[i]){for(int action=0;action<Steps[i].count;action++)records[i].Add(action);world.Interaction.FillStage(i);if(data.stages[i].assisted)assisted.Add(i);}else if(data.stages[i].actions.Length>0)history.Add("[저장 변환] "+Steps[i].subtitle+": 기존 점 기록 대신 연속 동작부터 다시 시작");}
             else if(data.version>=2&&LegacyHilarSave(data)&&i==9){int legacy=data.stages[i].actions.Length;records[i].UnionWith(Sequence(legacy==LegacyHilarDivisionActions?Steps[9].count:legacy));if(data.stages[i].assisted)assisted.Add(i);}
             else if(data.version>=2&&LegacyHilarSave(data)&&i==8){records[i].UnionWith(MigrateHilarControl(data.stages[i].actions.Length));if(data.stages[i].assisted)assisted.Add(i);if(data.stages[i].actions.Length>0&&data.stages[i].actions.Length<LegacyHilarControlActions)history.Add("[저장 변환] 혈관 결찰: 새 소단계(견인·결찰사 통과)는 기존 기록에 맞춰 완료로 표시");}
             else{records[i].UnionWith(data.stages[i].actions);if(data.stages[i].assisted)assisted.Add(i);}}
            for(int b=0;b<HilarBranchCount;b++)hilar[b]=savedHilar[b]??new HilarBranch();hilarPick=data.practice?-1:data.hilarBranch;Array.Clear(religationPassed,0,HilarBranchCount);Array.Clear(dissectWindow,0,HilarBranchCount);world.SetExposureOffset(Vector3.zero);SyncHilar();hemostasis=savedSites;{var rules=VitalsRules.Load(SurgeryProfile.Load());vitals=PatientVitals.Valid(data.vitals,rules,HilarBranchCount)?PatientVitals.Load(data.vitals,rules,HilarBranchCount):null;} // a save without them: no blood lost
            
            if(data.preparation==null)Preparation.legacyFullDrape=records[4].Contains(DrapeNames.Length-1);
            if(data.version>=2){for(int i=0;i<data.prep.Length;i++){world.Interaction.Prep[i].Restore(data.prep[i].covered);foreach(int pixel in data.prep[i].paint)world.Interaction.PrepPaint[i][pixel]=true;}for(int i=0;i<data.incision.Length;i++)world.Interaction.Incision[i].Restore(data.incision[i].covered);
            MigrateLegacyPrep(data);Array.Copy(data.drapes,world.Interaction.Drapes,data.drapes.Length);}
            // A save from before the sides opened one at a time can hold a part-way pull as a larger amount than its finished sides allow.
            if(data.preparation!=null&&!Preparation.legacyFullDrape&&world.Interaction.Drapes[DrapeNames.Length-1]>FullDrapeStep(1))world.Interaction.Drapes[DrapeNames.Length-1]=FullDrapeStep(0);
            world.RefreshInteraction();
            StageIndex=data.stage==2?3:data.stage;if(data.preparation==null && StageIndex>=1&&StageIndex<=4){StageIndex=1;history.Add("[이전 저장] 수술 기록 보존 · 새 준비 확인 필요");}errors=data.errors;IsPractice=data.practice;IsComplete=data.complete;IsHome=false;IsReviewOpen=false;ShowAnatomy=false;ShowGuides=data.practice;SelectedTool=-1;
            return true;
        }
        // Saves before v6 used six substeps per branch (identify, isolate, clamp, tie, tie, verify) on three branches.
        const int LegacyHilarControlActions=18,LegacyHilarDivisionActions=6;
        static int[] Sequence(int count){var result=new int[count];for(int i=0;i<count;i++)result[i]=i;return result;}

        static int[] MigrateHilarControl(int legacyDone)
        {
            // A completed legacy stage completes every current branch; partial work keeps its position in the first three.
            if(legacyDone==LegacyHilarControlActions)return Sequence(HilarBranchCount*HilarBranch.ControlSubsteps);
            int[] map={0,2,3,4,6,8};return Sequence(legacyDone/6*HilarBranch.ControlSubsteps+map[legacyDone%6]);
        }
        public void Resume()
        {
            try{var data=JsonUtility.FromJson<SavedPractice>(File.ReadAllText(SnapshotPath));if(!RestoreProgress(data))throw new InvalidDataException("Invalid practice progress");StatusMessage=data.version==1?"이전 저장을 변환했습니다. 완료 단계는 유지되며, 일부 점 기록은 연속 동작으로 다시 진행합니다.":"저장된 단계와 수행 상태를 불러왔습니다.";Refresh();world.AuditVisibility("resume9complete");bool wasLocked=renderSaveLocked;renderSaveLocked=false;if(wasLocked)Changed?.Invoke();}
            catch(Exception e) when(e is InvalidDataException||e is IOException||e is ArgumentException){StatusMessage=ResumeFailureMessage;Changed?.Invoke();}
        }
        void SaveReport()
        {
            if(BlockRenderFault())return;
            Directory.CreateDirectory(Application.persistentDataPath);
            string path=selfTesting&&resumeTestPath!=null?Path.ChangeExtension(resumeTestPath,"report.txt"):Path.Combine(Application.persistentDataPath,selfTesting?"self-test-session.txt":previewMode?"design-preview-session.txt":"last-session.txt");
            File.WriteAllText(path,"DCL CT SPLENECTOMY\n"+DateTime.UtcNow.ToString("O")+"\n환축: "+(PatientChoice.IsPharaoh?"파라오 하운드":"골든 리트리버")+" · "+(IsPractice?"가이드 실습":"시험 모드")+"\n교육용 동작 기록. 임상 검증/숙련도 점수 아님.\n도구 불일치: "+Errors+"\n"+string.Join("\n",history)+(!IsPractice?"\n\n"+ExamResults:VitalsSummary("\n\n환자 상태\n"))+"\n\n단계별 상태\n"+string.Join("\n",Array.ConvertAll(StageNames,(name)=>name+": "+GetStageSummary(Array.IndexOf(StageNames,name))))
                +"\n\n단계별 관측(점수 아님, 소요 시간은 이번 실행 기준)\n"+string.Join("\n",Array.ConvertAll(StageNames,(name)=>name+": "+GetStageReport(Array.IndexOf(StageNames,name)))));
            // last-session.txt holds the latest run only; every run a learner finishes also stays in a file of its own (N195). Checks and previews leave none.
            if(!previewMode&&!isolatedRun)KeepReport(path,Path.Combine(Application.persistentDataPath,"results"));
            Debug.Log("DCL_SESSION_REPORT "+path);
        }
        static string KeepReport(string report,string folder)
        {
            Directory.CreateDirectory(folder);string stem=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture)),kept=stem+".txt";
            for(int n=2;File.Exists(kept);n++)kept=stem+"-"+n+".txt";
            File.Copy(report,kept);return kept;
        }
        // Lecture-derived technique cues (lecture notes, B group): warnings only, never block or change progress.
        bool prepHairWarned;
        internal int TechniqueWarnings{get;private set;}
        void TechniqueWarning(string text){StatusMessage=(string.IsNullOrEmpty(StatusMessage)?"":StatusMessage+" · ")+"주의: "+text;TechniqueWarnings++;Log("경고",text);Changed?.Invoke();}
        // Away from the window for each quarter drape (patient's right, left, cranial, caudal). A quarter drape may be pulled outwards,
        // never inwards (lecture notes, placement direction).
        internal static Vector3 DrapeOutward(int index)=>index switch{0=>Vector3.left,1=>Vector3.right,2=>Vector3.forward,3=>Vector3.back,_=>throw new ArgumentOutOfRangeException(nameof(index))};
        internal static bool QuarterDrapePulledInward(int index,Vector3 delta)=>Vector3.Dot(delta,DrapeOutward(index))<0;
        // Free skin bites closer than half the planned spacing to an earlier bite risk uneven closure and dog ears.
        internal static bool SkinBiteTooClose(FreeSutureBite[] bites,int index,float plannedSpacing){if(bites==null||index<0||index>=bites.Length||bites[index]==null||!(plannedSpacing>0))return false;for(int i=0;i<bites.Length;i++)if(i!=index&&bites[i]!=null&&Mathf.Abs(bites[i].entry.z-bites[index].entry.z)<0.5f*plannedSpacing)return true;return false;}
        // surgery lecture: carried-over and forced stump bleeding, press without rubbing, perpendicular clamp, cautery through the clamp.
        void RunHemostasisSelfTest()
        {
            string model=HemostasisSite.SelfTest();
            Restart();Begin(true);while(StageIndex<10)AdvanceSelfTest();
            if(HemostasisActive||!IsChecklistStage||!CanForceBleed)throw new Exception("Clean hilar run carried a bleeding site");
            ForceBleed();if(!HemostasisActive||IsChecklistStage||ExpectedTool!=Gauze||ConfirmChecklist(0))throw new Exception("Forced bleed did not open the escalation");
            Refresh();ShowHemostasis();if(world.VisibleHemostasisBleeds!=1)throw new Exception("Forced bleed not shown");
            int branch=ActiveSite.Branch;var at=world.StumpScreenPoint(branch);if(!float.IsFinite(at.x)||!world.NearStump(branch,at))throw new Exception("Stump not on screen: "+at);
            SelectTool(5);int errors=Errors;HandlePointer(new PointerSample(at,true,true,false));HandlePointer(new PointerSample(at,false,false,true));if(Errors!=errors+1||hemostasisGesture)throw new Exception("Clamp before press accepted");
            SelectTool(Gauze);errors=Errors-1;hemostasisClockForTest=100;HandlePointer(new PointerSample(at,true,true,false));hemostasisClockForTest=100+world.PressHoldSeconds/2;HandlePointer(new PointerSample(at,false,false,true));
            if(ActiveSite.Step!=HemostasisStep.Press||Errors!=errors+2)throw new Exception("Short press accepted");
            int warnings=TechniqueWarnings;var away=at+Vector2.right*(world.StrokeTravelPixels*2);HandlePointer(new PointerSample(at,true,true,false));HandlePointer(new PointerSample(away,true,false,false));HandlePointer(new PointerSample(away,false,false,true));
            if(TechniqueWarnings!=warnings+1||ActiveSite.Step!=HemostasisStep.Press)throw new Exception("Rubbing gauze was not warned");
            hemostasisClockForTest=200;HandlePointer(new PointerSample(at,true,true,false));hemostasisClockForTest=200+world.PressHoldSeconds;HandlePointer(new PointerSample(at,false,false,true));
            if(ActiveSite.Step!=HemostasisStep.Clamp||ExpectedTool!=5)throw new Exception("Persistent bleed did not escalate after the press: "+StatusMessage);
            var along=world.StumpDirectionForTest(branch);var normal=new Vector2(-along.y,along.x);float reach=world.StrokeTravelPixels+2;
            SelectTool(5);PointerStrokeForTest(at,at+along*reach);if(ActiveSite.Step!=HemostasisStep.Clamp)throw new Exception("Parallel clamp accepted");
            PointerStrokeForTest(at,at+normal*reach);if(ActiveSite.Step!=HemostasisStep.Coagulate||ExpectedTool!=Cautery)throw new Exception("Perpendicular clamp rejected: "+StatusMessage);
            ShowHemostasis();if(world.VisibleHemostasisClamps!=1)throw new Exception("Stump clamp not shown");
            var saved=CaptureProgress();if(!saved.hemostasisDerived||saved.hemostasis.Length!=1||!RestoreProgress(saved)||ActiveSite?.Step!=HemostasisStep.Coagulate)throw new Exception("Hemostasis save round trip failed");
            var fabricated=CaptureProgress();fabricated.stage=9;if(RestoreProgress(fabricated))throw new Exception("Bleeding site outside stage 10 accepted");RestoreProgress(saved);
            if(!Preparation.Has("ground-plate"))throw new Exception("Standard preparation skipped the ground plate");
            SelectTool(Cautery);errors=Errors;HandlePointer(new PointerSample(at+normal*(world.AcquireRadiusPixels*3),true,true,false));HandlePointer(new PointerSample(at+normal*(world.AcquireRadiusPixels*3),false,false,true));
            if(Errors!=errors+1||!HemostasisActive)throw new Exception("Cautery on tissue accepted");
            PointerStrokeForTest(at,at);if(HemostasisActive||!IsChecklistStage||!ConfirmChecklist(0))throw new Exception("Cautery through the clamp did not control the stump: "+StatusMessage);
            ShowHemostasis();if(world.VisibleHemostasisBleeds!=0||world.VisibleHemostasisClamps!=0)throw new Exception("Controlled stump still marked");
            // Pressing must never raise the loss, from an open end or from one that only oozes.
            foreach(bool open in new[]{true,false})
            {
                hemostasis=new List<HemostasisSite>{HemostasisSite.Load(new SavedHemostasisSite{branch=branch,persistent=open},HilarBranchCount)};SelectTool(Gauze);GauzeBlood=0;
                float Minute(){float had=Vitals.LostMl;TickVitals(60);return Vitals.LostMl-had;}
                float free=Minute();HandlePointer(new PointerSample(at,true,true,false));if(PressedVessel!=branch)throw new Exception("Gauze does not press the site");float pressed=Minute(),soaked=GauzeBlood;hemostasisClockForTest+=world.PressHoldSeconds;HandlePointer(new PointerSample(at,true,false,false));if(StatusMessage!=PressedLongEnough||InteractionProgress<1)throw new Exception("No word to lift the gauze: "+StatusMessage);hemostasisGesture=false;
                if(!(free>0)||pressed>free||open&&!(pressed<free/2)||Mathf.Abs(soaked-pressed)>1e-3f)throw new Exception("Pressing a site: open "+open+", free "+free+" mL/min, pressed "+pressed+", in the gauze "+soaked);
                Debug.Log("DCL_PRESS_LOSS_SELF_TEST PASS open="+open+" free="+free.ToString("0.00")+" pressed="+pressed.ToString("0.00")+" mL/min");
            }
            hemostasis.Clear();
            hemostasisClockForTest=-1;LavageForTest();
            Restart();Begin(true);while(StageIndex<10)AdvanceSelfTest();
            // Here, where the cautery is used: after a restart the full drape is still a folded packet.
            string cable=world.HeldCableFaultForTest();if(cable!="")throw new Exception("Held tool cable: "+cable);
            ForceBleed();Advance();if(StageIndex!=11||hemostasis==null||hemostasis.Exists(s=>s.Bleeding))throw new Exception("Assisted hemostasis left a bleeding site");
            var old=new PreparationReadiness();FillPreparationFixture(old);var legacy=old.Copy();legacy.confirmations=legacy.confirmations.Where(k=>k!="ground-plate").ToArray();
            if(legacy.Valid()||!legacy.WithGroundPlate().Valid())throw new Exception("Ground plate migration wrong");
            Restart();
            Debug.Log("DCL_HEMOSTASIS_SELF_TEST PASS model="+model+" session=carried-none,forced,clamp-before-press,short-press,rubbing-warned,escalation,parallel-clamp,perpendicular-clamp,clamp-shown,save,stage-guard,cautery-on-tissue,conductive-coagulation,assisted,ground-plate-migration clinicalValidation=false");
        }
        static void FillPreparationFixture(PreparationReadiness p)
        {
            string key;
            while((key=p.BeforeScrub)!=null){if(key=="bladder"||key=="prepuce")p.Choose(key,"not-needed");if(key=="performer")p.Choose(key,"same");if(key=="scrub")p.Choose(key,"rub");if(key=="gloves")p.Choose(key,"closed");if(!p.Confirm(key,false))throw new Exception("Preparation fixture rejected "+key);}
        }
        void FillStandardConfirmations(bool afterScrub)
        {
            string key;
            while((key=afterScrub?Preparation.BeforeDrape:Preparation.BeforeScrub)!=null){
                if(key=="bladder"||key=="prepuce")Preparation.Choose(key,"not-needed");
                if(key=="performer")Preparation.Choose(key,"same");if(key=="scrub")Preparation.Choose(key,"rub");if(key=="gloves")Preparation.Choose(key,"closed");
                if(!Preparation.Confirm(key,afterScrub))throw new Exception("Preparation fixture rejected "+key);
            }
        }
        void AdvanceSelfTest()
        {
            if(!selfTesting)throw new InvalidOperationException("Fixture only");
            // Stages 1 and 3 leave readiness unconfirmed so the learner-facing Advance must fill it (assisted preparation).
            int advanceFrom=StageIndex;bool unready=advanceFrom==1&&Preparation.BeforeScrub!=null||advanceFrom==3&&Preparation.BeforeDrape!=null;
            if(StageIndex==1||StageIndex==3||StageIndex==4){if(!CanAdvance)assisted.Add(StageIndex);if(StageIndex==4){Preparation.fullDrapeDirection=PreparationReadiness.FullDirections.Length;fullDrapeFirstSide=1;}world.Interaction.FillStage(StageIndex);for(int i=0;i<RequiredActions;i++)completed.Add(i);if(StageIndex>=11)ActiveSuture.NextStitch();}
            Advance();
            if((advanceFrom==1||advanceFrom==3)&&(StageIndex<=advanceFrom||unready&&!assisted.Contains(advanceFrom)||Preparation.BeforeScrub!=null||advanceFrom==3&&Preparation.BeforeDrape!=null||!Preparation.Valid()))throw new Exception("Assisted preparation advance did not fill readiness from="+advanceFrom+" to="+StageIndex+" unready="+unready+" assisted="+assisted.Contains(advanceFrom)+" scrub="+Preparation.BeforeScrub+" drape="+Preparation.BeforeDrape+" valid="+Preparation.Valid());
        }
        // The skin suture begins on the wound the subcutis suture left: same edges of every layer, same thread; also after a step back and after a resume.
        void WoundBorderSelfTest()
        {
            Restart();Begin(true);while(StageIndex<12)AdvanceSelfTest();for(int i=0;i<RequiredActions;i++)if(!TryAction(i,ExpectedTool))throw new Exception("Wound border fixture stitch rejected");
            var inv=System.Globalization.CultureInfo.InvariantCulture;string values="";
            void Same(string moment,(List<Vector2> levels,List<Vector3> thread) before)
            {
                var d=SurgeryWorld.WoundDifference(before,world.WoundForTest());string value=$" {moment} edges={(d.width*1000).ToString("F2",inv)} heights={(d.height*1000).ToString("F2",inv)} thread={(d.thread*1000).ToString("F2",inv)} mm";
                if(!(d.width<=0.0005f&&d.height<=0.0005f&&d.thread<=0.0005f))throw new Exception("The wound changes between stages 12 and 13:"+value);values+=value;
            }
            var end=world.WoundForTest();AdvanceSelfTest();if(StageIndex!=13)throw new Exception("Wound border fixture did not reach stage 13");Same("border",end);
            Back();Same("back",end);AdvanceSelfTest();Same("again",end);
            if(!TryAction(0,ExpectedTool))throw new Exception("Wound border fixture skin stitch rejected");var middle=world.WoundForTest();if(!RestoreProgress(CaptureProgress()))throw new Exception("Wound border fixture did not resume");Refresh();Same("resume",middle);
            Debug.Log("DCL_WOUND_BORDER_SELF_TEST PASS"+values);
        }
        void RunSutureSelfTest(string[] args)
        {
            int input=Array.IndexOf(args,"-surgerySutureFixture"),output=Array.IndexOf(args,"-surgerySutureOutput");
            if(input<0||output<0||input+1>=args.Length||output+1>=args.Length)throw new InvalidDataException("Explicit genuine fixture and new private test output required");
            string fixture=File.ReadAllText(args[input+1]);string folder=Path.GetFullPath(args[output+1]);
            if(Directory.Exists(folder))throw new IOException("Suture test output must be new");Directory.CreateDirectory(folder);resumeTestPath=Path.Combine(folder,"practice.json");
            int actions=0,cancels=0,resumes=0;
            try
            {
                Begin(true);
                foreach(int version in new[]{1,2})
                {
                    foreach(var injected in new[]{new SutureClosureState{method=(SutureMethod)999,phase=SuturePhase.Cut},new SutureClosureState{method=SutureMethod.Intradermal,phase=SuturePhase.Knot}})
                    {
                        var legacy=CaptureLegacy(version);legacy.skinSuture=injected;
                        if(!RestoreProgress(legacy)||SkinSuture.method!=SutureMethod.Interrupted||SkinSuture.phase!=SuturePhase.Contact)throw new Exception("Legacy snapshot injected unearned suture state");
                    }
                }
                var invalidCurrent=CaptureProgress();invalidCurrent.skinSuture.method=(SutureMethod)999;string unchanged=JsonUtility.ToJson(CaptureProgress());
                if(RestoreProgress(invalidCurrent)||JsonUtility.ToJson(CaptureProgress())!=unchanged)throw new Exception("Invalid current suture snapshot mutated state");
                Debug.Log("DCL_SUTURE_MIGRATION_TEST PASS legacyCases=4 currentInvalidRejected=true");
                // Rewind only closure records in this private test fixture; never label this as OS-earned preparation.
                if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(fixture)))throw new Exception("Qualified closure fixture required");
                records[11].Clear();records[12].Clear();records[13].Clear();SkinSuture=new SutureClosureState();FascialSuture=SutureStandard.DeepLayer();SubcutaneousSuture=SutureStandard.DeepLayer();StageIndex=11;Refresh();
                foreach(int layer in new[]{11,12})
                {
                    if(StageIndex!=layer)throw new Exception("Deep closure stage link");
                    selfTesting=false;bool bypass=TryAction(0,8);selfTesting=true;
                    if(bypass||CompletedActions!=0)throw new Exception("Bare target bypassed deep closure phases");
                    while(CompletedActions==0)
                    {
                        var phase=ActiveSuture.phase;SelectTool(ExpectedTool);world.VerifyStepGuide();var guide=world.StepGuidePath(out _,out _);
                        string before=JsonUtility.ToJson(CaptureProgress());BeginSuture(guide[0]);
                        if(guide.Length>1){world.ShowGesture(Vector2.Lerp(guide[0],guide[guide.Length-1],0.5f),0);if(phase==SuturePhase.Knot)world.VerifyClosureThreadContact();}
                        CancelGesture();if(JsonUtility.ToJson(CaptureProgress())!=before)throw new Exception("Deep cancel changed committed state");
                        if(!BeginSuture(guide[0]))throw new Exception("Deep retry start rejected");
                        world.ShowGesture(guide[guide.Length-1],0);
                        if(phase==SuturePhase.Knot||phase==SuturePhase.Cut)world.VerifyClosureThreadContact();
                        if(!FinishSuture(guide[guide.Length-1]))throw new Exception("Deep phase end rejected "+layer+"/"+phase);
                        string saved=JsonUtility.ToJson(CaptureProgress());
                        if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(saved)))throw new Exception("Deep phase resume rejected");Refresh();
                        if(JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Deep resume mutated record");
                    }
                    if(CompletedActions!=1||ActiveSuture.phase!=SuturePhase.Contact)throw new Exception("Deep stitch completion");
                    Advance();if(!assisted.Contains(layer))throw new Exception("Remaining deep stitches must be labelled assisted");
                }
                var badDeep=CaptureProgress();badDeep.fasciaSuture.phase=SuturePhase.Knot;string deepBefore=JsonUtility.ToJson(CaptureProgress());
                if(RestoreProgress(badDeep)||JsonUtility.ToJson(CaptureProgress())!=deepBefore)throw new Exception("Completed deep layer accepted an unearned phase");
                var legacyDeep=CaptureLegacy(3);legacyDeep.stages[8]=new SavedStage{actions=Sequence(LegacyHilarControlActions),assisted=legacyDeep.stages[8].assisted};legacyDeep.stages[9]=new SavedStage{actions=Sequence(LegacyHilarDivisionActions),assisted=legacyDeep.stages[9].assisted};legacyDeep.fasciaSuture.phase=SuturePhase.Cut;
                if(!RestoreProgress(legacyDeep)||FascialSuture.phase!=SuturePhase.Contact||SubcutaneousSuture.phase!=SuturePhase.Contact)throw new Exception("Legacy deep fields injected a phase");
                Debug.Log("DCL_DEEP_CLOSURE_SELF_TEST PASS layers=2 firstStitchPhases=true cancelResume=true legacy3=true OSInput=false");
                foreach(SutureMethod method in Enum.GetValues(typeof(SutureMethod)))
                {
                    if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(fixture))||StageIndex!=13||CompletedActions!=0)throw new Exception("Qualified skin-start fixture required");
                    SelectSkinSutureMethod((int)method);Refresh();
                    selfTesting=false;bool bypass=TryAction(0,ExpectedTool);selfTesting=true;
                    if(bypass||CompletedActions!=0)throw new Exception("Bare target bypassed skin phases");
                    while(!CanAdvance)
                    {
                        int stitch=CompletedActions;var phase=SkinSuture.phase;SelectTool(ExpectedTool);world.VerifyStepGuide();var guide=world.StepGuidePath(out _,out _);
                        string before=JsonUtility.ToJson(CaptureProgress());
                        if(!BeginSuture(guide[0]))throw new Exception("Phase start rejected "+method+"/"+stitch+"/"+phase);
                        if(guide.Length>1){world.ShowGesture(Vector2.Lerp(guide[0],guide[guide.Length-1],0.5f),stitch);if(phase==SuturePhase.Knot)world.VerifyClosureThreadContact();}
                        CancelGesture();cancels++;
                        if(JsonUtility.ToJson(CaptureProgress())!=before)throw new Exception("Cancel altered committed phase");
                        if(!BeginSuture(guide[0]))throw new Exception("Cancelled phase cannot restart");
                        world.ShowGesture(guide[guide.Length-1],stitch);
                        if(phase==SuturePhase.Knot||phase==SuturePhase.Cut)world.VerifyClosureThreadContact();
                        if(!FinishSuture(guide[guide.Length-1]))throw new Exception("Phase end rejected "+method+"/"+stitch+"/"+phase+" "+StatusMessage);
                        if(phase==SuturePhase.Cut&&CompletedActions>stitch&&!CanAdvance&&SelectedTool!=8)throw new Exception("Cut did not return to the needle holder "+method+"/"+stitch);
                        actions++;var saved=CaptureProgress();string encoded=JsonUtility.ToJson(saved);
                        if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(encoded)))throw new Exception("Committed phase cannot resume");Refresh();resumes++;
                        if(JsonUtility.ToJson(CaptureProgress())!=encoded)throw new Exception("Resume changed earned state");
                        if(CompletedActions==stitch&&SkinSuture.phase==phase)throw new Exception("Phase did not advance");
                    }
                    if(CompletedActions!=RequiredActions||SkinSuture.phase!=SuturePhase.Contact)throw new Exception("Method completion state");
                    Advance();if(!IsComplete)throw new Exception("Skin-to-results link failed");
                    Begin(true);if(IsComplete||StageIndex!=0||SkinSuture.phase!=SuturePhase.Contact||SkinSuture.method!=SutureMethod.Interrupted||FascialSuture.phase!=SuturePhase.Contact||SubcutaneousSuture.phase!=SuturePhase.Contact||CompletedInStage(11)!=0||CompletedInStage(12)!=0||CompletedInStage(13)!=0)throw new Exception("New practice retained suture state");
                    if(Array.Exists(world.Interaction.Prep,p=>p.Count!=0)||Array.Exists(world.Interaction.Incision,p=>p.Count!=0))throw new Exception("New practice retained coverage");
                    if(Array.Exists(world.Interaction.Drapes,x=>x!=0))throw new Exception("New practice retained cloth");
                }
                Debug.Log("DCL_SUTURE_SELF_TEST PASS methods=3 phaseActions="+actions+" cancels="+cancels+" resumes="+resumes+" qualifiedFixture=true OSInput=false clinicalValidation=false");
            }
            finally{resumeTestPath=null;}
        }
        void RunResumeSelfTest()
        {
            // Only this owned temporary fixture is read/written; the public entry point stays identical.
            resumeTestPath=Path.Combine(Path.GetTempPath(),"dcl-resume-"+Guid.NewGuid().ToString("N")+".json");
            try
            {
                Begin(true);ConfirmChecklist(0);AdvanceSelfTest();FillStandardConfirmations(false);ConfirmChecklist(0);SelectTool(0);ToggleAnatomy();IsReviewOpen=true;
                string before=JsonUtility.ToJson(CaptureProgress());
                bool home=IsHome,anatomy=ShowAnatomy,review=IsReviewOpen;int tool=SelectedTool;
                var camera=world.CameraPosition;
                var unsupported=CaptureProgress();unsupported.version=-1;
                var duplicate=CaptureProgress();duplicate.stages[StageIndex].actions=new[]{0,0};
                foreach(string fixture in new[]{JsonUtility.ToJson(unsupported),JsonUtility.ToJson(duplicate),"{broken",null})
                {
                    if(fixture==null)File.Delete(resumeTestPath);else File.WriteAllText(resumeTestPath,fixture);
                    int events=0;Action onChange=()=>events++;Changed+=onChange;
                    try{Resume();}finally{Changed-=onChange;}
                    if(StatusMessage!=ResumeFailureMessage||events!=1)throw new Exception("Resume failure notice/event missing");
                    if(JsonUtility.ToJson(CaptureProgress())!=before||IsHome!=home||ShowAnatomy!=anatomy||IsReviewOpen!=review||SelectedTool!=tool||world.CameraPosition!=camera)
                        throw new Exception("Resume failure partially changed practice state");
                }
                File.WriteAllText(resumeTestPath,before);Begin(false);Resume();
                if(JsonUtility.ToJson(CaptureProgress())!=before||StatusMessage==ResumeFailureMessage)throw new Exception("Public Resume valid fixture rejected");
                // Saves were indented until 2026-12-25 (four times the size, 11-23 ms per action); both forms load, and a save cut off while writing leaves the last whole one.
                string indented=JsonUtility.ToJson(CaptureProgress(),true);WriteProgress(resumeTestPath);if(File.ReadAllText(resumeTestPath)!=before)throw new Exception("Written save differs from the live state");
                File.WriteAllText(resumeTestPath+".tmp",before.Substring(0,before.Length/2));
                try{foreach(string saved in new[]{null,indented}){if(saved!=null)File.WriteAllText(resumeTestPath,saved);Begin(false);Resume();if(JsonUtility.ToJson(CaptureProgress())!=before||StatusMessage==ResumeFailureMessage)throw new Exception((saved==null?"Written":"Indented")+" save did not resume");}}
                finally{File.Delete(resumeTestPath+".tmp");}
                Debug.Log($"DCL_SAVE_FORM_SELF_TEST PASS written={before.Length} indented={indented.Length} cut-off-temporary-ignored=true");
                var old=new SavedPractice{version=1,stage=7,practice=true,stages=new SavedStage[Steps.Length],history=new string[0]};int[] oldCounts={3,3,6,6,4,6,3,2,3,3,3,5,5,6};
                for(int stage=0;stage<old.stages.Length;stage++){var actions=stage<7&&stage!=2?new int[oldCounts[stage]]:new int[0];for(int index=0;index<actions.Length;index++)actions[index]=index;old.stages[stage]=new SavedStage{actions=actions};}
                File.WriteAllText(resumeTestPath,JsonUtility.ToJson(old));Resume();if(StageIndex!=7||CompletedInStage(3)!=ProcedureInteraction.PrepPasses||CompletedInStage(4)!=Steps[4].count||CompletedInStage(5)!=4||!world.Interaction.Prep[ProcedureInteraction.PrepPasses-1].Complete||!world.Interaction.Incision[3].Complete)throw new Exception("Legacy completed points did not migrate");
                // -surgeryResumeSelfTest -surgeryOldSaves a.json;b.json: real files of earlier versions, copied and opened the way the button does it.
                var args=Environment.GetCommandLineArgs();int files=Array.IndexOf(args,"-surgeryOldSaves");
                if(files>=0){foreach(string file in args[files+1].Split(';')){var was=JsonUtility.FromJson<SavedPractice>(File.ReadAllText(file));File.WriteAllText(resumeTestPath,File.ReadAllText(file));Begin(false);Resume();if(StatusMessage==ResumeFailureMessage||StageIndex!=was.stage||IsPractice!=was.practice)throw new Exception("Old save refused: "+file);Debug.Log("DCL_OLD_SAVE PASS version="+was.version+" stage="+(StageIndex+1)+" practice="+IsPractice+" done="+CompletedActions);}File.WriteAllText(resumeTestPath,JsonUtility.ToJson(old));Resume();}
                // Saves hold no spleen pose: one written before the spleen lay turned over opens with the hilar points in front of the organ (#225).
                if(world.AuditSpleenGuide(2))throw new Exception("Restored spleen covers the dissection point");
                var malformed=CaptureProgress();malformed.drapes[0]=float.NaN;before=JsonUtility.ToJson(CaptureProgress());if(RestoreProgress(malformed)||JsonUtility.ToJson(CaptureProgress())!=before)throw new Exception("Nonfinite cloth restore not atomic");
                RunPreparationSaveSelfTest();
                RunTowelClampSelfTest();
                RunHeldSpleenFollowSelfTest();RunHeldSpleenPathSelfTest();RunKeptClothHeightSelfTest();RunUnseenMembraneSelfTest();
                Restart();
                string report=resumeTestPath+".report",results=resumeTestPath+".results";
                try
                {
                    File.WriteAllText(report,"first");string first=KeepReport(report,results);File.WriteAllText(report,"second");string second=KeepReport(report,results);
                    if(first==second||File.ReadAllText(first)!="first"||File.ReadAllText(second)!="second")throw new Exception("A later result replaced an earlier one");
                }
                finally{File.Delete(report);if(Directory.Exists(results))Directory.Delete(results,true);}
                Debug.Log("DCL_RESULT_HISTORY_SELF_TEST PASS runs=2 files=2");
                Debug.Log("DCL_RESUME_SELF_TEST PASS cases=unsupported-version,duplicate-action,malformed-json,missing-file,valid-save state-preserved=true notice-event=true isolated-fixture=true");
            }
            finally{File.Delete(resumeTestPath);resumeTestPath=null;}
        }
        void RunTowelClampSelfTest()
        {
            Restart();Begin(true);while(StageIndex<4)AdvanceSelfTest();for(int i=0;i<4;i++)if(!TryAction(i,3))throw new Exception("Quarter drape clamp fixture rejected");
            BeginPreparedDrape();var clampStart=world.TargetScreenPoint(4);var clampCorner=world.DrapeEndScreenPoint(4);var clampShort=Vector2.Lerp(clampStart,clampCorner,0.2f);
            HandlePointer(new PointerSample(clampStart,true,true,false));HandlePointer(new PointerSample(clampShort,true,false,false));HandlePointer(new PointerSample(clampShort,false,false,true));
            if(CompletedActions!=4||world.Interaction.Drapes[4]!=0)throw new Exception("Towel clamp released away from its corner was credited");
            BeginPreparedDrape();HandlePointer(new PointerSample(clampStart,true,true,false));HandlePointer(new PointerSample(clampCorner,true,false,false));HandlePointer(new PointerSample(clampCorner,false,false,true));
            if(CompletedActions!=5||world.Interaction.Drapes[4]!=1)throw new Exception("Towel clamp placed at its corner was not credited");
            RunFullDrapePullSelfTest();
            Debug.Log("DCL_TOWEL_CLAMP_SELF_TEST PASS shortReleaseRejected=true cornerReleaseCredited=true fullDrapePull=one-side-at-a-time synthetic=true clinical=false");
        }
        // The drapes reuse the patient heights taken when they were laid while the skin lies as it did then. CheckHeights compares every height in
        // use, at every point of every sheet, with a fresh lookup on each refresh below and throws on any difference.
        // Two skin changes before the drapes look once: both places must still be reported, and none after the drapes have taken them.
        static void CheckSkinChangesAddUp()
        {
            var made=new List<UnityEngine.Object>();
            try
            {
                MeshFilter At(float x){var o=new GameObject("Skin change check");made.Add(o);var mesh=new Mesh{vertices=new[]{new Vector3(x,0,0),new Vector3(x,0,1),new Vector3(x+1,0,0)},triangles=new[]{0,1,2}};made.Add(mesh);var filter=o.AddComponent<MeshFilter>();filter.sharedMesh=mesh;return filter;}
                void Lift(MeshFilter filter){var v=filter.sharedMesh.vertices;for(int i=0;i<v.Length;i++)v[i].y+=1;filter.sharedMesh.vertices=v;}
                var projection=new SurfaceProjection(1);MeshFilter near=At(0),far=At(10);projection.Add(near);projection.Add(far);
                Lift(near);projection.BeginChangeCapture();projection.Refresh(near);Lift(far);projection.BeginChangeCapture();projection.Refresh(far);var area=projection.CapturedChanges.area;
                try{projection.CapturedBinChanged(0.2f,0.2f);throw new Exception("Skin bins are answered before they are gathered");}catch(InvalidOperationException){}
                projection.GatherChangedBins();if(!projection.CapturedBinChanged(0.2f,0.2f)||!projection.CapturedBinChanged(10.2f,0.2f)||!area.HasValue||area.Value.xMin>0||area.Value.xMax<11)throw new Exception("A skin change before the last one is forgotten");
                projection.TakeChanges();if(projection.CapturedBinChanged(0.2f,0.2f)||projection.CapturedChanges.area.HasValue)throw new Exception("Taken skin changes are reported again");
                // Skin that leaves its bins, first for empty ones beside them, then for a place outside the table.
                foreach(float step in new[]{2f,50f}){var v=far.sharedMesh.vertices;for(int i=0;i<v.Length;i++)v[i].x+=step;far.sharedMesh.vertices=v;projection.Refresh(far);if(!projection.FollowsMeshes())throw new Exception("The bin table differs from the bins after skin moved by "+step);}
            }
            finally{foreach(var o in made)DestroyImmediate(o);}
        }
        // The same pull of the spleen, once with the ray code of before (managed, mesh copies) and once with the kernel: the organ takes the same path.
        void RunHeldSpleenPathSelfTest()
        {
            var paths=new List<List<Vector3>>[2];string travel="";var pulls=new List<(Vector2,Vector2)>();float moved=0;
            float Apart(List<Vector3> a,List<Vector3> b){if(a.Count!=b.Count)throw new Exception("Held spleen mesh differs between the two pulls");float far=0;for(int v=0;v<a.Count;v++)far=Mathf.Max(far,Vector3.Distance(a[v],b[v]));return far;}
            try
            {
                for(int turn=0;turn<2;turn++)
                {
                    SurgeryWorld.ManagedRaysForTest=turn==0;var path=paths[turn]=new List<List<Vector3>>();
                    foreach(int stage in new[]{6,7})
                    {
                        Restart();Begin(true);while(StageIndex<stage)AdvanceSelfTest();SelectTool(Steps[stage].tool);
                        if(stage==6){world.WaitExplorationGuideForTest(0);for(int action=0;action<2;action++)if(!TryAction(action,Steps[6].tool))throw new Exception("Held spleen path: action "+action+" rejected, "+StatusMessage);world.FinishSpleenRiseForTest();}
                        for(int i=0;i<400;i++)world.FixedStepForTest(); // the membranes come to rest and the guide search ends, as in a running case
                        int target=stage==6?2:0;var start=world.TargetScreenPoint(target);var guide=world.StepGuidePath(out _,out _);if(guide.Length<2)throw new Exception("Held spleen path: no guide in stage "+stage);var end=guide[guide.Length-1];
                        if(turn==0)pulls.Add((start,end));else (start,end)=pulls[stage-6]; // the same pull, even if the search for its start ended elsewhere
                        HandlePointer(new PointerSample(start,true,true,false));if(forcepsGesture!=target)throw new Exception("Held spleen path: nothing grabbed in stage "+stage+", "+StatusMessage);
                        float strain=world.SpleenTetherStrainForTest();if(!(strain<world.SpleenTetherSlack/2))throw new Exception("Vessels of the resting spleen count as stretched by "+strain.ToString("R")+" in stage "+stage);
                        int first=path.Count;float reach=stage==6?10:50; // the whole guide (stage 6) or a fifth of it forth, then as far to the other side
                        for(int i=1;i<=30;i++){float at=(i<=10?i:20-i)/reach;path.Add(world.HeldSpleenFrameForTest(()=>HandlePointer(new PointerSample(Vector2.LerpUnclamped(start,end,at),true,false,false))));}
                        if(forcepsGesture!=target)throw new Exception("Held spleen path: let go in stage "+stage+", "+StatusMessage);
                        float far=0;for(int i=first+1;i<first+10;i++)far=Mathf.Max(far,Apart(path[first],path[i])); // along the guide only
                        if(turn==0)travel+=" stage"+stage+"-mm="+(far*1000).ToString("F2")+" stage"+stage+"-rest-strain="+strain.ToString("F3");moved=stage==6?far:Mathf.Min(moved,far);CancelGesture();
                    }
                }
            }
            finally{SurgeryWorld.ManagedRaysForTest=false;}
            float apart=0;for(int i=0;i<paths[0].Count;i++)apart=Mathf.Max(apart,Apart(paths[0][i],paths[1][i]));
            if(!(moved>0)||apart!=0)throw new Exception("Held spleen path: moved="+moved.ToString("R")+" m, apart="+apart.ToString("R")+" m");
            Debug.Log("DCL_HELD_SPLEEN_PATH_SELF_TEST PASS frames="+paths[0].Count+" vertices="+paths[0][0].Count+" apart-m="+apart+" along-the-guide:"+travel);
        }
        void RunHeldSpleenFollowSelfTest()
        {
            Restart();Begin(true);while(StageIndex<7)AdvanceSelfTest();SelectTool(5);
            var start=world.TargetScreenPoint(0);var end=world.SupportScreenPoint;HandlePointer(new PointerSample(start,true,true,false));if(forcepsGesture!=0)throw new Exception("Held spleen fixture failed to grab");
            for(int i=1;i<=10;i++){int from=i;world.AuditHeldFollowForTest(()=>{for(int k=1;k<=3;k++)HandlePointer(new PointerSample(Vector2.Lerp(start,end,(from-1+k/3f)/20),true,false,false));});}
            if(world.GuideStartsReusedForTest==0)throw new Exception("No held frame took the guide start over from the follow");CancelGesture();Debug.Log("DCL_HELD_SPLEEN_FOLLOW_SELF_TEST PASS guide-starts-reused="+world.GuideStartsReusedForTest+" frames=10 samples-per-frame=3 fixed-steps-per-frame=2 follows-per-frame=1 vessels-equal-fresh-rebuild=true");
        }
        // The start page draws the patient tied and without a drape, after a launch and after leaving a case at any point, and the case comes back as it was.
        void RunStartPageSelfTest()
        {
            void Same(string what,Vector3[] a,Vector3[] b){if(a.Length!=b.Length)throw new Exception("Drape points differ in number "+what);for(int i=0;i<a.Length;i++)if(!a[i].Equals(b[i]))throw new Exception($"Drape point {i} differs {what}: {a[i]:F6} {b[i]:F6}");}
            int visits=0;
            void Page(string what)
            {
                if(!IsHome)throw new Exception("Start page fixture is not on the start page "+what);
                if(world.LegacyClothVisible)throw new Exception("The start page draws the cloth of the imported scene over the present patient "+what);
                if(world.FullDrapeVisible||!world.LimbTiesShownForTest)throw new Exception("The start page does not draw the bare patient "+what+": drape="+world.FullDrapeVisible+" ties="+world.LimbTiesShownForTest);
                visits++;
            }
            Restart();Page("after a restart");
            foreach(int stage in new[]{1,4,5,8,12})
            {
                Begin(true);while(StageIndex<stage)AdvanceSelfTest();if(stage==4){BeginPreparedDrape();world.Interaction.Drapes[0]=1;world.Interaction.Drapes[1]=0.5f;Refresh();}
                if(stage==5)world.CheckDrawnDrapeForTest();
                var before=world.DrapeVerticesForTest;bool drape=world.FullDrapeVisible,ties=world.LimbTiesShownForTest;ulong vessels=world.VesselHashForTest();
                ToggleHome();Page("after leaving stage "+stage);ToggleHome();
                if(world.FullDrapeVisible!=drape||world.LimbTiesShownForTest!=ties||world.VesselHashForTest()!=vessels)throw new Exception("Stage "+stage+" does not come back from the start page as it was");Same("back at stage "+stage,world.DrapeVerticesForTest,before);Restart();
            }
            Debug.Log("DCL_START_PAGE_SELF_TEST PASS visits="+visits+" drapes=none imported-cloth=false limb-ties=shown case-comes-back=true");
        }
        // Ultrasound guide, patient on its side: it rests on the table and its bead bag, and the start page has it back on its back.
        void RunUltrasoundRestSelfTest()
        {
            Restart();if(!IsHome)ToggleHome();string presets=UltrasoundGuide.PresetAudit(this);Debug.Log("DCL_ULTRASOUND_PRESET_SELF_TEST PASS "+presets);Restart();if(!world.UltrasoundCanPosition){Debug.Log("DCL_ULTRASOUND_REST_SELF_TEST SKIPPED no side position in this build");return;}
            string before=world.UltrasoundExteriorDigest(),report="";
            try{foreach(int position in new[]{2,3}){world.UltrasoundPosition(position);report+=" position-"+position+": "+world.UltrasoundRestAudit();}}
            finally{world.UltrasoundPosition(0);}
            if(world.UltrasoundExteriorDigest()!=before)throw new Exception("The patient does not come back from the side positions as it was");
            Debug.Log("DCL_ULTRASOUND_REST_SELF_TEST PASS"+report);
        }
        // The CT window lies over the field: while it is open nothing under it is searched or redrawn, frame after frame, and what it hid is back when it closes.
        // Stages are reached with the assisted next step, as in the recorded walk that showed the fault.
        void RunReviewWindowSelfTest()
        {
            int lists=0,updates=0,pedicles=0,clears=0,covered=SurgeryUI.ReplayOverUI,stages=0;string counted="";
            void Count(){lists=world.GuideListsForTest;updates=world.GuideUpdatesForTest;pedicles=world.PedicleUpdatesForTest;clears=cancelsForTest;}
            void Fixed(int steps){for(int i=0;i<steps;i++)world.FixedStepForTest();}
            void Frames(int frames){for(int i=0;i<frames;i++){Fixed(1);Update();}}
            // Both ways into the searches, one after the other: the fixed step and the session's update.
            void Idle(string what)
            {
                Count();Fixed(8);int fixedLists=world.GuideListsForTest-lists,fixedUpdates=world.GuideUpdatesForTest-updates,fixedPedicles=world.PedicleUpdatesForTest-pedicles;Count();Frames(8);
                int l=world.GuideListsForTest-lists,u=world.GuideUpdatesForTest-updates,v=world.PedicleUpdatesForTest-pedicles,c=cancelsForTest-clears;
                counted="fixed steps lists="+fixedLists+" guides="+fixedUpdates+" vessels="+fixedPedicles+", frames lists="+l+" guides="+u+" vessels="+v+" cancels="+c;if(fixedLists+fixedUpdates+fixedPedicles+l+u+v+c!=0)throw new Exception(what+" at stage "+StageIndex+" keeps working in 8 steps and 8 frames: "+counted);
            }
            void Open(){IsReviewOpen=true;SurgeryUI.ReplayOverUI=2;Frames(1);}
            void Close(){IsReviewOpen=false;SurgeryUI.ReplayOverUI=1;Fixed(400);if(StageIndex==7&&world.SpleenGuideSearching)throw new Exception("Guide search does not end after the CT window at stage "+StageIndex);}
            try
            {
                SurgeryUI.ReplayOverUI=1;Restart();Begin(true);
                while(true)
                {
                    Close();Frames(2);bool spleen=StageIndex==7;var at=world.TargetScreenPoint(0);ulong drawn=world.VesselHashForTest();
                    if(spleen&&!world.SpleenGuideFoundForTest)throw new Exception("No guide on the spleen after skipping to its stage");
                    Open();Idle("The CT window");Close();stages++;
                    if(world.VesselHashForTest()!=drawn)throw new Exception("Vessels differ after the CT window at stage "+StageIndex);
                    if(spleen&&(!world.SpleenGuideFoundForTest||world.TargetScreenPoint(0)!=at))throw new Exception("Guide on the spleen moved by the CT window: "+at.ToString("R")+" "+world.TargetScreenPoint(0).ToString("R"));
                    if(spleen)
                    {
                        // A card over the whole organ, without the CT window: one search fails, and it is not repeated.
                        SurgeryUI.ReplayOverUI=2;Fixed(400);Idle("A card over the spleen");SurgeryUI.ReplayOverUI=1;Fixed(400);
                        if(!world.SpleenGuideFoundForTest||world.TargetScreenPoint(0)!=at)throw new Exception("Guide on the spleen is not back after the card");
                        // Opened in the middle of a pull: the pull is given up, the spleen goes back and the guide with it.
                        SelectTool(5);HandlePointer(new PointerSample(at,true,true,false));if(forcepsGesture!=0)throw new Exception("CT window fixture failed to grab the spleen");
                        var end=world.SupportScreenPoint;for(int i=1;i<=6;i++){HandlePointer(new PointerSample(Vector2.Lerp(at,end,i/20f),true,false,false));Fixed(1);}
                        if(world.TargetScreenPoint(0)==at)throw new Exception("CT window fixture did not move the spleen");
                        Open();if(forcepsGesture>=0||cancelsForTest==clears)throw new Exception("Opening the CT window did not end the pull");
                        int steps=0;while(world.SpleenReturning||world.SpleenMotionActive){if(++steps>5000)throw new Exception("Spleen does not return under the CT window");Frames(1);}
                        Idle("The CT window over an ended pull");Close();if(CompletedActions!=0||!world.SpleenGuideFoundForTest||Vector2.Distance(world.TargetScreenPoint(0),at)>1)throw new Exception("Guide on the spleen after an ended pull: "+at.ToString("R")+" "+world.TargetScreenPoint(0).ToString("R"));
                    }
                    if(StageIndex>=Steps.Length-1)break;AdvanceSelfTest();
                }
                // The spleen's stage entered under the open window, with a search of the stage before left half done, as in the recorded walk.
                foreach(bool review in new[]{true,false})
                {
                    SurgeryUI.ReplayOverUI=1;Restart();Begin(true);while(StageIndex<6)AdvanceSelfTest();SurgeryUI.ReplayOverUI=2;Fixed(1);
                    if(!world.ExplorationSearchLeftForTest)throw new Exception("CT window fixture has no search left over from stage 6");
                    IsReviewOpen=review;if(!review)SurgeryUI.ReplayOverUI=1;AdvanceSelfTest();if(StageIndex!=7)throw new Exception("CT window fixture did not reach the spleen's stage");
                    if(review){Frames(1);Idle("The spleen's stage entered under the CT window");Close();}else Fixed(400);
                    if(!world.SpleenGuideFoundForTest)throw new Exception("No guide on the spleen after entering its stage, CT window open="+review);Idle("The spleen's stage at rest after a search left over");
                }
            }
            finally{IsReviewOpen=false;SurgeryUI.ReplayOverUI=covered;}
            Restart();Debug.Log("DCL_REVIEW_WINDOW_SELF_TEST PASS stages="+stages+" steps=8 frames=8 guide-lists=0 vessel-updates=0 cancels=0 guide-back=true pull-ended=true card-over-spleen=one-search");
        }
        // The exploration membranes are drawn in stage 6 only and are not kept up in the other stages. Every way back must show them as laid anew.
        void RunUnseenMembraneSelfTest()
        {
            int Different(Vector3[] a,Vector3[] b){if(a.Length!=b.Length)throw new Exception("Membrane points differ in number");int n=0;for(int i=0;i<a.Length;i++)if(!a[i].Equals(b[i]))n++;return n;}
            int stale=0;string ways="";
            void Seen(string way,int explored,Vector3[] unseen,Vector3[] first)
            {
                if(StageIndex!=6||IsHome||CompletedActions!=explored)throw new Exception("Membrane fixture is not back in stage 6 "+way+": stage "+StageIndex+", "+CompletedActions+" actions");
                var seen=world.MembranesForTest;int wrong=Different(seen,world.MembranesLaidAnewForTest(explored));if(wrong>0)throw new Exception(wrong+" membrane values differ from membranes laid anew "+way);
                if(first!=null&&Different(seen,first)>0)throw new Exception("The membranes are not as they were in stage 6 "+way);int behind=Different(unseen,seen);stale+=behind;ways+=" "+way+":"+behind;
            }
            // Stage 13 with one stitch and the skin held in a pull.
            void PullSkin()
            {
                while(StageIndex<13)AdvanceSelfTest();if(!TryAction(0,ExpectedTool))throw new Exception("Membrane fixture stitch rejected");
                SelectTool(5);var start=world.SkinPullTestScreenPoint;var end=start+Vector2.up*world.StrokeTravelPixels*Mathf.Max(1,Screen.height/480f);
                HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);Refresh();if(!world.SkinPullActive)throw new Exception("Membrane fixture pull did not bind");
                HandlePointer(new PointerSample(end,false,false,true));
            }
            void ResumeFrom(string save){File.WriteAllText(resumeTestPath,save);Resume();if(StatusMessage==ResumeFailureMessage)throw new Exception("Membrane fixture resume rejected");}
            Restart();Begin(true);while(StageIndex<6)AdvanceSelfTest();var untouched=world.MembranesForTest;
            for(int action=0;action<2;action++)if(!TryAction(action,ExpectedTool))throw new Exception("Membrane fixture exploration rejected");
            var save=JsonUtility.ToJson(CaptureProgress());ResumeFrom(save);var retracted=world.MembranesForTest;
            PullSkin();var unseen=world.MembranesForTest;ResumeFrom(save);Seen("save-after-skin-pull",2,unseen,retracted);
            ToggleHome();unseen=world.MembranesForTest;ToggleHome();Seen("start-page",2,unseen,retracted);
            AdvanceSelfTest();unseen=world.MembranesForTest;Back();Seen("back-from-7",RequiredActions,unseen,null);
            // From stage 7 the folds stay laid back through the restart, and stage 6 has to open them again.
            AdvanceSelfTest();Restart();Begin(true);unseen=world.MembranesForTest;while(StageIndex<6)AdvanceSelfTest();Seen("restart",0,unseen,untouched);
            if(stale==0)throw new Exception("No way back to stage 6 found the membranes behind");Restart();
            Debug.Log("DCL_UNSEEN_MEMBRANES_SELF_TEST PASS different-from-laid-anew=0 behind-before:"+ways);
        }
        void RunKeptClothHeightSelfTest()
        {
            void Same(string what,Vector3[] a,Vector3[] b){if(a.Length!=b.Length)throw new Exception("Drape points differ in number after "+what);for(int i=0;i<a.Length;i++)if(!a[i].Equals(b[i]))throw new Exception($"Drape point {i} differs after {what}: {a[i]:F6} {b[i]:F6}");}
            void Expect(string what,bool kept){int k=ClothUnfold.HeightsKept,l=ClothUnfold.HeightsLookedUp;ClothUnfold.HeightsKept=ClothUnfold.HeightsLookedUp=0;if(kept?k==0||l!=0:l==0)throw new Exception($"Drape heights after {what}: {k} sheets kept, {l} looked up");}
            void Reset(){ClothUnfold.HeightsKept=ClothUnfold.HeightsLookedUp=0;}
            // The public resume, from a file: it restores the records and then redraws the skin and the drapes.
            void ResumeFrom(string save){File.WriteAllText(resumeTestPath,save);Resume();if(StatusMessage==ResumeFailureMessage)throw new Exception("Kept height fixture resume rejected");}
            CheckSkinChangesAddUp();SutureSkinBridge.CheckMovedFacesForTest();SutureSkinBridge.SolveQueue.CheckForTest();
            bool comparing=OperativeToolHand.ComparePoseForTest;ClothUnfold.CheckHeights=OperativeToolHand.ComparePoseForTest=ProcedureVisuals.CheckWallsForTest=SutureSkinBridge.CompareReuseForTest=SutureSkinBridge.CompareFieldsForTest=true;SutureSkinBridge.FieldsTakenOverForTest=0;
            try
            {
                Restart();Begin(true);while(StageIndex<4)AdvanceSelfTest();Reset();AdvanceSelfTest();Expect("the first opening",true);var laid=world.DrapeVerticesForTest;var before=JsonUtility.ToJson(CaptureProgress());
                // Leave the stage while a skin field is being solved: what waits is given up, the running one ends and serves the next attempt.
                // The solve is held until the stage is left, so that the speed of the machine does not decide which one runs: the first
                // that draws the edges together, which the first stitch below needs.
                SutureSkinBridge skin;int waited;var begun=new System.Threading.ManualResetEventSlim();var go=new System.Threading.ManualResetEventSlim();
                try
                {
                    SutureSkinBridge.SolvingForTest=offset=>{if(offset.x!=0){begun.Set();go.Wait(60000);}};
                    while(StageIndex<12)AdvanceSelfTest();for(int i=CompletedInStage(12);i<Steps[12].count;i++)if(!TryAction(i,ExpectedTool))throw new Exception("Deep stitch fixture rejected "+i);if(StageIndex!=12||!begun.Wait(20000))throw new Exception("No skin field is solved before the skin stage begins");while(StageIndex<13)AdvanceSelfTest();
                    skin=world.SutureSkinForTest;waited=skin.SolvesForTest.waiting;Restart();int left=skin.SolvesForTest.waiting;if(waited==0||left!=0)throw new Exception($"Leaving the stage keeps skin fields waiting: {waited} before, {left} after");
                }
                finally{SutureSkinBridge.SolvingForTest=null;go.Set();}
                Begin(true);while(StageIndex<13)AdvanceSelfTest();skin.CheckStoreLimitForTest();
                // The needle hand over the first stitch: on the golden the holder lies so low there that the hand must be pitched off the skin.
                OperativeToolHand.NeedleLiftsComparedForTest=0;SelectTool(ExpectedTool);world.MoveInstrument(world.StepGuidePath(out _,out _)[0],SelectedTool,false);
                if(OperativeToolHand.NeedleLiftsComparedForTest==0&&!PatientChoice.IsPharaoh)throw new Exception("The first stitch never lifted the needle hand off the skin");
                Reset();if(!TryAction(0,ExpectedTool))throw new Exception("Kept height fixture stitch rejected");Expect("a stitch",false);if(SutureSkinBridge.FieldsTakenOverForTest==0)throw new Exception("The skin field that ran while the stage was left was not used afterwards");var stitched=world.DrapeVerticesForTest;var after=JsonUtility.ToJson(CaptureProgress());
                Reset();ResumeFrom(before);Expect("resuming before the stitch",true);Same("resuming before the stitch",world.DrapeVerticesForTest,laid);
                ResumeFrom(after);Same("resuming after the stitch",world.DrapeVerticesForTest,stitched);
                // The anatomy view closes the wound and hides the sheet. Leaving it opens the wound again, and the sheet must be on the skin when it is shown.
                var shown=world.FullDrapeAsDrawnForTest;ToggleAnatomy();ToggleAnatomy();if(!world.FullDrapeVisible)throw new Exception("The full drape stays hidden after the anatomy view");Same("leaving the anatomy view",world.FullDrapeAsDrawnForTest,shown);
                Reset();Restart();Begin(true);while(StageIndex<5)AdvanceSelfTest();Expect("a restart",true);Same("a restart",world.DrapeVerticesForTest,laid);
                Restart();Begin(true);Reset();ResumeFrom(after);Expect("resuming after the stitch with folded drapes",false);Same("resuming after the stitch with folded drapes",world.DrapeVerticesForTest,stitched);
                // The same pull on the wound at every window size: the stroke's pixels as they are at the 480 of a batch run. The field of view is vertical, so they grow with the height.
                SelectTool(5);var start=world.SkinPullTestScreenPoint;var end=start+Vector2.up*world.StrokeTravelPixels*Mathf.Max(1,Screen.height/480f);Reset();
                HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);Refresh();if(!world.SkinPullActive)throw new Exception("Kept height fixture pull did not bind");Expect("a pull",false);
                // The left hand on the skin: a stitch shows it only on a thread tail (N553), so its lifts are compared here, on the pulled skin.
                int supportLifts=world.SupportLiftsOnPulledSkinForTest();if(supportLifts==0)throw new Exception("The supporting hand was never lifted off the pulled skin");
                // A pull raises skin under the drapes of the golden, but not of Pharaoh, and the stitches raise it on neither. One refresh with nearly no displacement allowed, then a normal one that must give the same drapes.
                // The quarter drapes lie unseen under the full sheet and do not follow the pull until they are drawn again.
                int behind=world.DrawQuartersForTest(out double catchUp);if(behind==0&&!PatientChoice.IsPharaoh)throw new Exception("The pull left no quarter drape behind");Debug.Log($"DCL_QUARTER_DRAPES_SELF_TEST PASS behind={behind} after-drawing-again=0 ms={catchUp:F1}");
                var pulled=world.DrapeVerticesForTest;int jumped=world.JumpDrapePointsForTest();if(jumped==0&&!PatientChoice.IsPharaoh)throw new Exception("No cloth point jumped with nearly no displacement allowed");Same("a refresh with nearly no displacement allowed",world.DrapeVerticesForTest,pulled);
                HandlePointer(new PointerSample(end,false,false,true));ResumeFrom(before);Same("a pull and resuming before the stitch",world.DrapeVerticesForTest,laid);
                // A save from before the full sheet, opened after a stitch: the way back on which a learner sees the quarter drapes again.
                Restart();Begin(true);while(StageIndex<4)AdvanceSelfTest();FillStandardConfirmations(true);for(int quarter=0;quarter<4;quarter++)if(!TryAction(quarter,ExpectedTool))throw new Exception("Quarter drape fixture rejected");
                var quarters=world.DrapeVerticesForTest;var quarterSave=JsonUtility.ToJson(CaptureProgress());ResumeFrom(after);var opening=ProcedureVisuals.DrawQuartersClockForTest=new System.Diagnostics.Stopwatch();ClothUnfold.CheckHeights=false;Reset();
                try{ResumeFrom(quarterSave);}finally{ProcedureVisuals.DrawQuartersClockForTest=null;ClothUnfold.CheckHeights=true;}
                Debug.Log($"DCL_QUARTER_DRAPES_RESUME stage={StageIndex} ms={opening.Elapsed.TotalMilliseconds:F1} sheets-copied={ClothUnfold.HeightsKept} sheets-looked-up={ClothUnfold.HeightsLookedUp}");
                if(StageIndex!=4)throw new Exception("The quarter drape save opened stage "+StageIndex);Same("opening a save from before the full sheet",world.DrapeVerticesForTest,quarters);
                // A stitch by hand: the skin moves at the middle and at the end of the drag, where it keeps what did not move, and once more on letting go.
                // CheckHeights compares every height at each step.
                // It cannot show a forgotten first change: the second one covers nearly the same places. CheckSkinChangesAddUp does.
                ResumeFrom(after);int sewn=CompletedActions;(int rays,int hits,int moved) graze=default;void Graze(){var g=world.CompareGrazingRays(600);graze=(graze.rays+g.rays,graze.hits+g.hits,graze.moved+g.moved);}OperativeToolHand.PadsComparedForTest=ProcedureVisuals.WallsKeptForTest=SutureSkinBridge.ReusesComparedForTest=SutureSkinBridge.NearComparedForTest=SurfaceProjection.MovedTakenForTest=0;
                for(int guard=0;CompletedActions==sewn;guard++)
                {
                    var phase=ActiveSuture.phase;SelectTool(ExpectedTool);var guide=world.StepGuidePath(out _,out _);if(guard>8||guide.Length==0)throw new Exception("Kept height fixture hand stitch stuck at "+phase);var last=guide[guide.Length-1];
                    HandlePointer(new PointerSample(guide[0],true,true,false));if(guide.Length>1){HandlePointer(new PointerSample(Vector2.Lerp(guide[0],last,0.5f),true,false,false));HandlePointer(new PointerSample(last,true,false,false));}if(!world.PatientProjectionFollowsMeshes)throw new Exception("Skin heights lag behind the skin while held at "+phase);Graze();HandlePointer(new PointerSample(last,false,false,true));Refresh();if(!world.PatientProjectionFollowsMeshes)throw new Exception("Skin heights lag behind the skin after "+phase);Graze();
                    if(CompletedActions==sewn&&ActiveSuture.phase==phase)throw new Exception("Kept height fixture hand stitch rejected at "+phase+": "+StatusMessage);
                }
                if(graze.hits==0||graze.moved==0)throw new Exception("No ray along moved skin was compared");Debug.Log($"DCL_GRAZING_RAY_SELF_TEST PASS state=hand-stitch rays={graze.rays} hits={graze.hits} moved-skin={graze.moved}");
                if(OperativeToolHand.PadsComparedForTest==0)throw new Exception("The hand stitch never compared the finger pads of the thread pinch");if(ProcedureVisuals.WallsKeptForTest==0)throw new Exception("The hand stitch never kept the wound walls");if(SutureSkinBridge.ReusesComparedForTest==0)throw new Exception("The hand stitch never reused the skin at rest");if(SutureSkinBridge.NearComparedForTest==0)throw new Exception("The hand stitch never compared the skin normals near the moved points");if(SurfaceProjection.MovedTakenForTest==0)throw new Exception("The hand stitch never took only the moved skin into the heights");
                Debug.Log($"DCL_KEPT_CLOTH_HEIGHT_SELF_TEST PASS screen={Screen.width}x{Screen.height} points={laid.Length} states=first-opening,stitch,resume-before,resume-after,restart,resume-after-with-folded-drapes,pull,hand-stitch every-height-equals-fresh-lookup=true support-lifts-compared={supportLifts} needle-lifts-compared={OperativeToolHand.NeedleLiftsComparedForTest} pads-compared={OperativeToolHand.PadsComparedForTest} walls-kept={ProcedureVisuals.WallsKeptForTest} skin-reuses-compared={SutureSkinBridge.ReusesComparedForTest} near-normals-compared={SutureSkinBridge.NearComparedForTest} moved-only-heights={SurfaceProjection.MovedTakenForTest} cloth-points-jumped={ClothUnfold.PointsJumped-jumped} jumped-under-test-limit={jumped} fields-given-up={waited} fields-taken-over={SutureSkinBridge.FieldsTakenOverForTest} fields-stored={skin.StoredFieldsForTest.fields} moved-points-stored={skin.StoredFieldsForTest.points}");
            }
            finally{ClothUnfold.CheckHeights=ProcedureVisuals.CheckWallsForTest=SutureSkinBridge.CompareReuseForTest=SutureSkinBridge.CompareFieldsForTest=false;OperativeToolHand.ComparePoseForTest=comparing;}
        }
        // The full drape pulled by pointer as a user does it: the release branch only runs with selfTesting off.
        // isolatedRun stays on meanwhile, so that no pull writes the user's own progress file.
        void RunFullDrapePullSelfTest()
        {
            int full=DrapeNames.Length-1,sides=PreparationReadiness.FullDirections.Length;for(int i=5;i<full;i++)if(!TryAction(i,3))throw new Exception("Full drape pull fixture rejected");
            var start=world.TargetScreenPoint(full);var ends=new Vector2[sides];fullDrapeFirstSide=1;
            for(int i=0;i<sides;i++){Preparation.fullDrapeDirection=i;ends[i]=world.DrapeEndScreenPoint(full);}
            Preparation.fullDrapeDirection=0;fullDrapeFirstSide=0; // ends: right (+x), left, cranial, caudal
            void Pull(string what,Vector2 end,bool opens,float amount,int direction)
            {
                BeginPreparedDrape();HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,true,false,false));
                float held=world.Interaction.Drapes[full];HandlePointer(new PointerSample(end,false,false,true));float after=world.Interaction.Drapes[full];
                if(!opens&&held!=amount||after!=amount||Preparation.fullDrapeDirection!=direction)throw new Exception($"Full drape pull '{what}': held {held}, released {after}, direction {Preparation.fullDrapeDirection}; expected {amount}, direction {direction}");
            }
            bool testing=selfTesting,isolated=isolatedRun;selfTesting=false;isolatedRun=true;
            try
            {
                BeginPreparedDrape();var half=Vector2.Lerp(start,ends[0],0.5f);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(half,true,false,false));HandlePointer(new PointerSample(half,false,false,true));
                float part=world.Interaction.Drapes[full];if(!(part>0&&part<FullDrapeStep(1))||Preparation.fullDrapeDirection!=0)throw new Exception($"Half-pulled full drape holds {part}, direction {Preparation.fullDrapeDirection}");
                Pull("opposite side after a part-way pull",ends[1],true,0.25f,1);if(fullDrapeFirstSide!=-1)throw new Exception("Full drape did not take the side pulled last as its first side");
                var saved=CaptureProgress();
                Pull("same side again",ends[1],false,0.25f,1);Pull("cranial too early",ends[2],false,0.25f,1);
                Pull("opposite side",ends[0],true,0.5f,2);Pull("cranial",ends[2],true,0.75f,3);Pull("caudal",ends[3],true,1,4);
                if(!IsActionComplete(full))throw new Exception("Fully pulled full drape was not credited");
                saved.drapes[full]=0.9f;if(!RestoreProgress(saved)||world.Interaction.Drapes[full]!=0.25f||Preparation.fullDrapeDirection!=1)throw new Exception($"Old part-way full drape save came back as {world.Interaction.Drapes[full]}, direction {Preparation.fullDrapeDirection}");
            }
            finally{selfTesting=testing;isolatedRun=isolated;}
        }
        void RunPreparationSaveSelfTest()
        {
            Begin(true);AdvanceSelfTest();AdvanceSelfTest();AdvanceSelfTest();
            for(int i=0;i<DrapeNames.Length-1;i++)if(!TryAction(i,3))throw new Exception("Quarter drape save fixture rejected");
            string live=JsonUtility.ToJson(CaptureProgress());
            var bad=CaptureProgress();bad.preparation.fullDrapeDirection=PreparationReadiness.FullDirections.Length;bad.fullDrapeFirstSide=1;
            if(RestoreProgress(bad)||JsonUtility.ToJson(CaptureProgress())!=live)throw new Exception("Finished direction with absent full drape accepted or mutated live state");
            bad=CaptureProgress();bad.drapes[DrapeNames.Length-1]=1;bad.stages[4].actions=Enumerable.Range(0,DrapeNames.Length).ToArray();
            if(RestoreProgress(bad)||JsonUtility.ToJson(CaptureProgress())!=live)throw new Exception("Full drape with absent directions accepted or mutated live state");
            for(int direction=0;direction<=PreparationReadiness.FullDirections.Length;direction++){
                var valid=CaptureProgress();valid.preparation.fullDrapeDirection=direction;valid.fullDrapeFirstSide=direction==0?0:1;
                valid.drapes[DrapeNames.Length-1]=(float)direction/PreparationReadiness.FullDirections.Length;
                valid.stages[4].actions=Enumerable.Range(0,direction==PreparationReadiness.FullDirections.Length?DrapeNames.Length:DrapeNames.Length-1).ToArray();
                if(!RestoreProgress(valid)||Preparation.fullDrapeDirection!=direction)throw new Exception("Valid directional drape save rejected");
            }
            var legacy=CaptureProgress();legacy.preparation=null;
            if(!RestoreProgress(legacy)||!Preparation.legacyFullDrape||!RestoreProgress(CaptureProgress()))throw new Exception("Legacy full drape resave rejected");
            // Version 7 prep passes have no incision-line stations; a begun pass gains the wiped line on resume.
            var version7=AsLegacy(JsonUtility.FromJson<SavedPractice>(live),7);
            if(!RestoreProgress(version7))throw new Exception("Version 7 save rejected");
            for(int i=0;i<version7.prep.Length;i++){int expect=version7.prep[i].covered.Length>0?version7.prep[i].covered.Length+world.Interaction.LineStations:0;if(world.Interaction.Prep[i].Count!=expect)throw new Exception("Version 7 prep save did not gain the incision-line wipe pass="+i+" count="+world.Interaction.Prep[i].Count+" expected="+expect);}
            // Version 8 passes had one head-to-tail wipe; a pass that reached the spiral gains the remaining wipes, one still on the line keeps its stations.
            var version8=AsLegacy(JsonUtility.FromJson<SavedPractice>(live),8);int single=world.Interaction.SingleWipeStations,line=world.Interaction.LineStations;
            if(!RestoreProgress(version8)||!Array.TrueForAll(world.Interaction.Prep,p=>p.Complete))throw new Exception("Version 8 finished prep save did not gain the ten line wipes");
            var reached=ShiftPrepLine(new[]{new SavedSweep{covered=Enumerable.Range(0,single+2).ToArray()},new SavedSweep{covered=Enumerable.Range(0,single-1).ToArray()}},single,line,true);
            if(!reached[0].covered.SequenceEqual(Enumerable.Range(0,line+2))||!reached[1].covered.SequenceEqual(Enumerable.Range(0,single-1)))throw new Exception("Version 8 prep pass migrated wrongly reached="+reached[0].covered.Length+" partial="+reached[1].covered.Length);
            var version5=AsLegacy(JsonUtility.FromJson<SavedPractice>(live),5);version5.drapes=new float[]{1,1,1,1,1};version5.stages[4].actions=new[]{0,1,2,3,4};version5.preparation.fullDrapeDirection=PreparationReadiness.FullDirections.Length;version5.fullDrapeFirstSide=1;
            if(!RestoreProgress(version5)||records[4].Count!=Steps[4].count||Array.Exists(world.Interaction.Drapes,x=>x!=1))throw new Exception("Version 5 full drape save did not migrate towel clamps");
            version5=AsLegacy(JsonUtility.FromJson<SavedPractice>(live),5);version5.drapes=new float[]{1,1,1,1,0};version5.stages[4].actions=new[]{0,1,2,3};version5.preparation.fullDrapeDirection=0;version5.fullDrapeFirstSide=0;
            if(!RestoreProgress(version5)||records[4].Count!=4||world.Interaction.Drapes[4]!=0)throw new Exception("Version 5 quarter-only save gained towel clamps");
            Debug.Log("DCL_PREPARATION_SAVE_SELF_TEST PASS mismatches-rejected=true atomic-state=true valid-partial-full=true legacy-resave=true version5-clamp-migration=true version7-prep-line=true version8-ten-wipes=true");
        }
        void RunIntegrationSelfTest()
        {
            DerivedOrganDisplaySelfTest.Run();
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryExpectFinishedOrgans")>=0&&!FinishedOrgansAvailable)throw new Exception("Packaged derived fixture failed to load");
            Begin(true);ConfirmChecklist(0);SelectTool(0);
            for(int ordinal=0;ordinal<StageCount;ordinal++)
            {
                string before=JsonUtility.ToJson(CaptureProgress());var camera=world.CameraPosition;int tool=SelectedTool;
                SetOrganDisplay(false);SetOrganDisplay(true);SetOrganDisplay(false);
                if(JsonUtility.ToJson(CaptureProgress())!=before||world.CameraPosition!=camera||SelectedTool!=tool)throw new Exception("Display switch changed surgical state");
                if(!FinishedOrgansAvailable&&UseFinishedOrgans)throw new Exception("Missing delivery activated");
                ToggleAnatomy();if(!world.AnatomyShown)throw new Exception("Anatomy not shown");
                ToggleAnatomy();if(world.AnatomyShown)throw new Exception("Anatomy not hidden");
                if(JsonUtility.ToJson(CaptureProgress())!=before)throw new Exception("Anatomy switch changed records");
                if(ordinal<StageCount-1)AdvanceSelfTest();
            }
            Restart();SetOrganDisplay(true);if(world.AnatomyShown)throw new Exception("Home anatomy leaked");
            SetOrganDisplay(false);
            SurgeryHaptics.SelfTest();Debug.Log("DCL_INTEGRATION_SELF_TEST PASS stages="+StageCount+" display-record-camera-tool-preserved=true anatomy-toggle=true unavailable-guard=true finished-assets="+FinishedOrgansAvailable);
        }
        // surgery lecture B6 (warnings only): after an accepted hand tie the knot takes further throws and the tails can be cut; leaving it
        // with too few throws, an off-axis or unequal first pull, a granny throw or a tag outside the study-deck range only warns.
        // Closure knots (surgery lecture, user 2026-12-04): the guided knot stroke is the first throw; further alternating needle-holder throws
        // and the tag the scissors leave only warn, as for the hilar tie. Not saved: a resumed knot is not judged.
        static string Millimetres(float metres)=>(metres*1000).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture);
        static string SutureKnotLabel(HilarKnot k)=>"봉합 "+(k.branch+1)+"번째 매듭: ";
        string BeginSutureKnot(int stitch,int side)
        {
            var rules=world.SutureKnotRules;sutureKnot=new HilarKnot(stitch,StageIndex,side);sutureThrowGesture=false;
            return "매듭을 더 던지려면 니들홀더를 골라 매듭점에서 절개선을 가로질러 좌우 번갈아 "+(rules.throws-1)+"번 끌고, 가위로 실 꼬리를 "+Millimetres(rules.tagMin)+"~"+Millimetres(rules.tagMax)+" mm 남기고 자르세요.";
        }
        string FinishSutureKnot(int stitch,float? cutTag)
        {
            if(sutureKnot==null)return null;if(sutureKnot.branch!=stitch||sutureKnot.loop!=StageIndex){sutureKnot=null;return null;}var finished=sutureKnot;sutureKnot=null;sutureThrowGesture=false;var rules=world.SutureKnotRules;var notes=new List<string>();
            if(cutTag is float tag){string warn=finished.CutTag(tag,rules.tagMin,rules.tagMax);if(warn!=null){notes.Add("경고: "+warn);Log("경고",SutureKnotLabel(finished)+warn);}else notes.Add("실 꼬리 "+(tag*1000).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+" mm");}
            string throws=finished.FinishWarning(rules.throws);if(throws!=null){notes.Add("경고: "+throws);Log("경고",SutureKnotLabel(finished)+throws);}
            return notes.Count>0?string.Join(" · ",notes):null;
        }
        internal HilarKnot SutureKnotForTest=>sutureKnot;
        void BeginKnot(int branch,int loop,Vector2 from,Vector2 to,float tension)
        {
            FinishKnot();if(!world.TryKnotPull(branch,loop,from,to,out float off,out int side))return;var rules=world.KnotRules;
            knot=new HilarKnot(branch,loop,side);world.SetKnotFinishing(branch,loop,side);
            string warn=HilarKnot.PullWarning(off,rules.opposite,tension,world.KnotSupportTension,rules.balance);
            if(warn!=null)Log("경고","비장 혈관 "+(branch+1)+", "+loop+"번째 결찰: "+warn);
            StatusMessage=(warn!=null?"경고: "+warn+" ":"")+"매듭을 더 던지려면 손 매듭 도구를 다시 골라 매듭점에서 혈관을 가로질러 좌우 번갈아 "+(rules.throws-1)+"번 끌고, 가위로 실 꼬리를 "+(rules.tagMin*1000).ToString("0.#")+"~"+(rules.tagMax*1000).ToString("0.#")+" mm 남기고 자르세요.";Changed?.Invoke();
        }
        // Leaving the closure stage with a knot still uncut: only the throw count can be judged.
        void LeaveSutureKnot(){if(sutureKnot==null)return;var left=sutureKnot;sutureKnot=null;sutureThrowGesture=false;string throws=left.FinishWarning(world.SutureKnotRules.throws);if(throws!=null)Log("경고",SutureKnotLabel(left)+throws);}
        void FinishKnot()
        {
            if(knot==null)return;var finished=knot;knot=null;knotGesture=false;world.SetKnotFinishing(-1,0,1);
            string warn=finished.FinishWarning(world.KnotRules.throws);if(warn!=null)Log("경고","비장 혈관 "+(finished.branch+1)+", "+finished.loop+"번째 결찰: "+warn);
        }
        void RunSelfTest()
        {
            SurgeryWorld.CheckFatForTest=SurgeryWorld.ContactWaitsForTest=true;
            HilarKnot.SelfTest();SutureClosure.OrderSelfTest();
            // Display bowel loops replace the CT bowel blob on screen only; the CT mesh stays enabled for contact and judgments, and the loops follow the organ bed.
            if(world.BowelLoopsForTest==null||!world.BowelLoopsForTest.SourceHidden||!(world.BowelLoopsForTest.MaximumOffsetForTest>0)&&Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryNoSpleenBed")<0)throw new Exception("Display bowel loops missing, CT bowel drawn, or loops not following the organ bed");
            {var clock=System.Diagnostics.Stopwatch.StartNew();for(int i=0;i<20;i++)world.BowelLoopsForTest.Sync(true,true);Debug.Log("DCL_BOWEL_LOOP_SYNC_MS mean="+(clock.Elapsed.TotalMilliseconds/20).ToString("F2",System.Globalization.CultureInfo.InvariantCulture));}
            if(CTViewer==null||CTViewer.SliceCount<=0||CTViewer.SliceTexture==null)throw new Exception("CT viewer was not initialized");
            CTViewer.CheckSidesForTest();world.CheckOrganSidesForTest();
            int originalSlice=CTViewer.SliceIndex;
            for(int slice=0;slice<CTViewer.SliceCount;slice++)CTViewer.SetSlice(slice);
            CTViewer.SetSlice(originalSlice);
            Debug.Log("DCL_CT_VOLUME_SELF_TEST PASS slices="+CTViewer.SliceCount);
            Begin(true);AdvanceSelfTest();if(StageIndex!=1||AssistedStages!=1)throw new Exception("Assisted advance failed");Begin(true);
            if(TryAction(0,8))throw new Exception("Incorrect tool accepted");
            int total=0;SurgeryWorld.AuditActionsForTest=true;int audited=world.ActionsAuditedForTest;double auditStart=Time.realtimeSinceStartupAsDouble;
            for(int stage=0;stage<StageCount;stage++)
            { if(StageIndex==1)FillStandardConfirmations(false);
              if(StageIndex==6)world.WaitExplorationGuideForTest(0);
              for(int action=0;action<RequiredActions;action++) { world.VerifyStepGuide();int expected=ExpectedTool;if(!TryAction(action,expected))throw new Exception("Action rejected stage="+StageIndex+" action="+action+" tool="+expected+" status="+StatusMessage); total++;if(TryAction(action,expected))throw new Exception("Duplicate counted");if(StageIndex==6&&action<2)for(int frame=0;frame<400;frame++)world.TickExplorationGuideForTest(Time.fixedDeltaTime); } if(StageIndex==3)FillStandardConfirmations(true);if(!CanAdvance)throw new Exception("Completion gate");world.VerifyStepGuide();AdvanceSelfTest(); }
            if(!IsComplete)throw new Exception("Final state missing");
            Back();if(IsComplete||CompletedActions!=Steps[StageIndex].count)throw new Exception("Back did not preserve work");
            Restart();if(!IsHome||StageIndex!=0||CompletedActions!=0)throw new Exception("Restart failed");
            Begin(true);for(int i=0;i<StageCount;i++)AdvanceSelfTest();if(!IsComplete||AssistedStages!=StageCount)throw new Exception("Assisted full flow");
            // Here the whole skin row comes at once, over a subcutis row drawn in the same redraw (N85); stitch by stitch the thread was lowered in time.
            {var under=world.ThreadOverSkinForTest;if(!(under.over<=0))throw new Exception($"A buried thread stands {under.over*1000:F1} mm above the skin of the assisted closure: {under.where}");}
            {
                var crossing=world.CrossingUnderSkinForTest;if(crossing.stitches<RequiredActions||!(crossing.under<=0))throw new Exception($"A skin stitch lies {crossing.under*1000:F2} mm in the skin where it crosses the seam: {crossing.where}, stitches={crossing.stitches}");
                Debug.Log($"DCL_SKIN_CROSSING_SELF_TEST PASS stitches={crossing.stitches} lowest={-crossing.under*1000:F2}mm {crossing.where}");
            }
            // The close view follows the active branch and stitch, so these stages are repeated there.
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();
            while(!IsComplete){world.SetView("detail");for(int action=0;action<RequiredActions;action++)if(!TryAction(action,ExpectedTool))throw new Exception("Close view action rejected stage="+StageIndex+" action="+action+" status="+StatusMessage);AdvanceSelfTest();}
            SurgeryWorld.AuditActionsForTest=false;if(world.ActionsAuditedForTest-audited<total)throw new Exception("Only "+(world.ActionsAuditedForTest-audited)+" of "+total+" actions were compared with a second redraw");
            Debug.Log("DCL_ONE_REDRAW_SELF_TEST PASS actions="+(world.ActionsAuditedForTest-audited)+" stages="+string.Join(",",world.StagesAuditedForTest)+" secondRedrawChangesNothing=true seconds="+(Time.realtimeSinceStartupAsDouble-auditStart).ToString("F0"));Restart();
            // Every gesture of the closure stages, with each skin suture method, as a user makes them: the actions above skip the phases of a stitch.
            // After each one the release is repeated with its own redraw, as every release did before (#236): that must change nothing.
            {
                int gestures=0,compared=world.GesturesAuditedForTest;var clock=System.Diagnostics.Stopwatch.StartNew();SurgeryWorld.AuditActionsForTest=true;
                foreach(SutureMethod method in Enum.GetValues(typeof(SutureMethod)))
                {
                    Restart();Begin(true);while(StageIndex<(method==SutureMethod.Interrupted?11:13))AdvanceSelfTest();
                    while(!IsComplete)
                    {
                        if(StageIndex==13)SelectSkinSutureMethod((int)method);world.SetView("detail");
                        while(!CanAdvance)
                        {
                            // A case saved before the pull-through goes on from there.
                            if(ActiveSuture.phase==SuturePhase.PullThrough){var kept=JsonUtility.ToJson(CaptureProgress());if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(kept)))throw new Exception("Stitch did not resume "+StageIndex+"/"+CompletedActions);Refresh();world.SetView("detail");}
                            SelectTool(ExpectedTool);var phase=ActiveSuture.phase;int stitch=CompletedActions;string at=method+"/"+StageIndex+"/"+stitch+"/"+phase;var guide=world.StepGuidePath(out _,out _);
                            if(guide.Length==0||!BeginSuture(guide[0]))throw new Exception("Stitch gesture start "+at);
                            try
                            {
                                world.ShowGesture(guide[0],stitch);var hand=world.SupportPlaceForTest;world.ShowGesture(guide[guide.Length-1],stitch);
                                // The hand stays beside its stitch while the thread is pulled; the two sides lie twice hand.support_path_offset apart.
                                // It neither appears nor goes in the middle of the pull.
                                if(phase==SuturePhase.PullThrough||phase==SuturePhase.Approximate)
                                {
                                    var handAfter=world.SupportPlaceForTest;if(hand.HasValue!=handAfter.HasValue)throw new Exception("Support hand "+(handAfter.HasValue?"appeared":"went")+" during the pull");
                                    if(hand.HasValue&&Mathf.Abs(hand.Value-handAfter.Value)>world.SupportPathOffsetForTest)throw new Exception("Support hand changed sides");
                                }
                            }
                            catch(Exception e){throw new Exception("Stitch gesture held "+at,e);}
                            // Let go as a user does: with selfTesting on, TryAction accepts a stitch that a user could not finish. isolatedRun keeps the user's own save out of it.
                            bool finished,testing=selfTesting,isolated=isolatedRun;int over=SurgeryUI.ReplayOverUI;selfTesting=false;isolatedRun=true;SurgeryUI.ReplayOverUI=1;
                            try{finished=FinishSuture(guide[guide.Length-1]);}finally{selfTesting=testing;isolatedRun=isolated;SurgeryUI.ReplayOverUI=over;}
                            if(!finished||CompletedActions==stitch&&ActiveSuture.phase==phase)throw new Exception("Stitch gesture end "+at+" "+StatusMessage);gestures++;
                        }
                        if(StageIndex>=11&&ActiveSuture.method!=SutureMethod.Intradermal)Debug.Log("DCL_STITCH_ROW PASS "+world.CheckStitchRowForTest());
                        AdvanceSelfTest();
                    }
                }
                SurgeryWorld.AuditActionsForTest=false;if(world.GesturesAuditedForTest-compared!=gestures)throw new Exception((world.GesturesAuditedForTest-compared)+" of "+gestures+" stitch gestures were compared with a second release");
                Debug.Log("DCL_STITCH_GESTURES_SELF_TEST PASS gestures="+gestures+" secondReleaseChangesNothing=true seconds="+clock.Elapsed.TotalSeconds.ToString("F0"));Restart();
            }
            {// Evaluation report: an error and a warning land on the stage they happened in, survive save/restore, and reach the stage report.
                Begin(false);while(StageIndex<5)AdvanceSelfTest();int at=StageIndex,ordinal=StageOrdinal,wrong=(ExpectedTool+1)%ToolNames.Length;SelectTool(wrong);TryAction(0,wrong);TechniqueWarning("평가 리포트 검사");
                bool Has(){return stageErrors[at]==1&&events.Exists(e=>e.stage==at&&e.kind=="경고")&&GetStageReport(ordinal).Contains("오류 1")&&GetStageReport(ordinal).Contains("경고 1");}
                if(!Has())throw new Exception("Stage report did not record the error and warning: "+GetStageReport(ordinal));
                var reportSave=CaptureProgress();Restart();Begin(false);if(stageErrors[at]!=0||events.Count!=0)throw new Exception("New exam kept the previous stage report");
                if(!RestoreProgress(reportSave)||!Has())throw new Exception("Stage report lost across save/restore: "+GetStageReport(ordinal));
                Debug.Log("DCL_EXAM_REPORT_SELF_TEST PASS stage="+at+" errors=1 warnings=1 restored=true");Restart();
                // Stage 8 flow: a miss names the target's side, and guided practice picks the next tool after each success.
                Begin(true);while(StageIndex<8)AdvanceSelfTest();var aim=world.TargetScreenPoint(CompletedActions);
                string left=MissHint(aim+Vector2.left*200),below=MissHint(aim+Vector2.up*200);
                if(left==null||!left.Contains("오른쪽")||below==null||!below.Contains("아래"))throw new Exception("Miss hint direction: "+left+" | "+below);
                autoToolInTest=true;int switched=0;try{SelectTool(ExpectedTool);for(int i=0;i<HilarBranch.ControlSubsteps&&!CanAdvance;i++){int before=ExpectedTool;if(!TryAction(CompletedActions,SelectedTool))throw new Exception("Guided hilar step rejected at "+CompletedActions);if(knot!=null){FinishKnot();AutoThread();AutoNextTool();}if(ExpectedTool!=before&&!CanAdvance){if(SelectedTool!=ExpectedTool)throw new Exception("Next tool not selected after step "+CompletedActions+": selected="+SelectedTool+" expected="+ExpectedTool);switched++;}}}finally{autoToolInTest=false;}
                if(switched==0)throw new Exception("Stage 8 fixture never changed tool");
                Debug.Log("DCL_FLOW_FEEDBACK_SELF_TEST PASS miss-direction=true auto-next-tool="+switched);Restart();
            }
            Begin(true);ConfirmChecklist(0);var saved=CaptureProgress();Begin(false);if(!RestoreProgress(saved)||CompletedActions!=1||!IsPractice)throw new Exception("Progress restore failed");
            saved.stages[0].actions=new[]{0,0};if(RestoreProgress(saved))throw new Exception("Corrupt progress accepted");
            Begin(true);for(int i=0;i<10;i++)AdvanceSelfTest();SelectTool(8);
            {int width=Screen.width,height=Screen.height;world.SetView("detail");float x=world.SutureScreenPoint(0,true).x;var pullEnd=world.ClosurePullEndScreen(0);var contact=world.SutureScreenPoint(0,false);
             Debug.Log("DCL_CLOSURE_DETAIL_FOCUS x="+x.ToString("F0")+" width="+width+" contactY="+contact.y.ToString("F0")+" pullEndY="+pullEnd.y.ToString("F0")+" height="+height);
             if(x<width*0.1f||x>width*0.7f)throw new Exception("Closure close-up leaves the active stitch under the side panels x="+x+" width="+width);
             if(contact.y<height*0.15f||pullEnd.y>height*0.75f)throw new Exception("Closure close-up leaves the stitch gesture under the top panel or off the bottom contactY="+contact.y+" pullEndY="+pullEnd.y+" height="+height);
             world.Orbit(world.StrokeTravelPixels,0);var orbit=world.CameraOrbit;var focusStart=world.CameraFocus;int last=RequiredActions-1;var sewn=new HashSet<int>();for(int k=0;k<last;k++)sewn.Add(k);var spacing=world.ClosureFocus(last)-world.ClosureFocus(0);
             world.ApplyProgress(StageIndex,last,RequiredActions,sewn);for(int i=0;i<60;i++)world.TickCameraFollow(1/30f);
             if(world.CameraOrbit!=orbit||Vector3.Distance(world.CameraFocus-focusStart,spacing)>1e-4f)throw new Exception("Closure close-up did not slide only its focus to the last stitch moved="+(world.CameraFocus-focusStart)+" spacing="+spacing);
             world.ApplyProgress(StageIndex,0,RequiredActions,completed);for(int i=0;i<60;i++)world.TickCameraFollow(1/30f);if(Vector3.Distance(world.CameraFocus,focusStart)>1e-4f)throw new Exception("Closure close-up did not follow the stitch back");
             // Every stitch of the row stays between the left bound and the side panel, and the view never moves on by more than the row needs (#225, INTEG-432).
             {string row="";for(int i=0;i<RequiredActions;i++){var earlier=new HashSet<int>();for(int k=0;k<i;k++)earlier.Add(k);world.ApplyProgress(StageIndex,i,RequiredActions,earlier);world.SetView("detail");float sx=world.ClosureGestureScreen(i).x/width;row+=" "+sx.ToString("F3");
              if(sx<world.ClosureFollowLeft-0.02f||sx>0.7f)throw new Exception("Closure close-up leaves stitch "+i+" out of the frame x="+sx);
              if(i==RequiredActions-1&&sx>world.ClosureGestureScreen(0).x/width-0.1f)throw new Exception("Closure close-up still centres the last stitch x="+sx);}
              world.ApplyProgress(StageIndex,0,RequiredActions,completed);world.SetView("detail");Debug.Log("DCL_CLOSURE_ROW_FRAMING_SELF_TEST PASS x="+row);}
             // Zooming in on the last stitch brings it back into the frame, and zooming out again returns the view (PR #320 review).
             {int final=RequiredActions-1;var earlier=new HashSet<int>();for(int k=0;k<final;k++)earlier.Add(k);world.ApplyProgress(StageIndex,final,RequiredActions,earlier);world.SetView("detail");var wideFocus=world.CameraFocus;
              float far=world.CameraOrbit.z;world.Zoom(1000);float near=world.CameraOrbit.z;float before=world.ClosureGestureScreen(final).x/width;for(int i=0;i<60;i++)world.TickCameraFollow(1/30f);float after=world.ClosureGestureScreen(final).x/width;
              if(after<world.ClosureFollowLeft-0.02f||after>0.7f)throw new Exception("Zoomed closure close-up leaves the last stitch out of the frame x="+after+" beforeFollow="+before);
              world.Zoom(-1);world.Zoom(1-(far-near)/(world.CameraOrbit.z-near));for(int i=0;i<60;i++)world.TickCameraFollow(1/30f);if(Vector3.Distance(world.CameraFocus,wideFocus)>1e-4f)throw new Exception("Closure close-up did not return after zooming out moved="+(world.CameraFocus-wideFocus));
              world.ApplyProgress(StageIndex,0,RequiredActions,completed);world.SetView("detail");Debug.Log("DCL_CLOSURE_ZOOM_SELF_TEST PASS distance="+near.ToString("F2")+" beforeFollow="+before.ToString("F3")+" afterFollow="+after.ToString("F3"));}
             world.SetStage(12,new HashSet<int>(),false,false,false);bool keptDetail=world.CurrentView=="detail";world.SetStage(StageIndex,completed,IsHome,IsComplete,ShowAnatomy);if(!keptDetail||world.CurrentView!="detail")throw new Exception("Closure stage change dropped the close-up view="+world.CurrentView);
             world.SetView("operative");Debug.Log("DCL_CLOSURE_FOLLOW_SELF_TEST PASS spacing="+spacing.magnitude.ToString("F4")+" orbitKept=true");}
            if(!BeginSuture(world.SutureScreenPoint(0,false)))throw new Exception("Suture start rejected");
            if(!FinishSuture(world.SutureScreenPoint(0,false))||ActiveSuture.phase!=SuturePhase.Drive||CompletedActions!=0)throw new Exception("Suture contact did not enter needle drive");
#if DCL_UI_INPUT_PROBE
            var uiSutureStart=world.SutureScreenPoint(0,false);var uiSutureEnd=world.SutureScreenPoint(0,true);var uiSuturePoint=new Vector2(-1,-1);string uiSutureRecord=JsonUtility.ToJson(CaptureProgress());SurgeryUI.PointerOverUIProbe=p=>p==uiSuturePoint;
            try{if(!BeginSuture(uiSutureStart))throw new Exception("Suture UI fixture failed to start");world.ShowGesture(Vector2.Lerp(uiSutureStart,uiSutureEnd,0.5f),0);HandlePointer(new PointerSample(uiSuturePoint,true,false,false));if(sutureGesture>=0||ActiveSuture.phase!=SuturePhase.Drive||JsonUtility.ToJson(CaptureProgress())!=uiSutureRecord)throw new Exception("Suture continued through UI surface");HandlePointer(new PointerSample(uiSutureStart,true,false,false));HandlePointer(new PointerSample(uiSutureStart,false,false,true));if(sutureGesture>=0||ActiveSuture.phase!=SuturePhase.Drive||JsonUtility.ToJson(CaptureProgress())!=uiSutureRecord)throw new Exception("Suture UI cancel restarted or earned progress");}
            finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();}
            Debug.Log("DCL_SUTURE_UI_CANCEL_SELF_TEST PASS phasePreserved=true heldNoRestart=true recordPreserved=true syntheticUI=true");
#endif
            if(!BeginSuture(world.SutureScreenPoint(0,false)))throw new Exception("Needle drive start rejected");
            if(FinishSuture(world.SutureScreenPoint(0,false))||ActiveSuture.phase!=SuturePhase.Drive||CompletedActions!=0)throw new Exception("Incomplete needle drive accepted");
            while(CompletedActions==0){SelectTool(ExpectedTool);var guide=world.StepGuidePath(out _,out _);if(!BeginSuture(guide[0]))throw new Exception("Closure phase start");world.ShowGesture(guide[guide.Length-1],0);if(!FinishSuture(guide[guide.Length-1]))throw new Exception("Closure phase end");}
            if(CompletedActions!=1)throw new Exception("Suture phase chain failed");
            // surgery lecture closure knots (user 2026-12-04): alternating needle-holder throws and the cut tag only warn; progress is unchanged.
            {
                Restart();Begin(true);while(StageIndex<13)AdvanceSelfTest();SkinSuture.method=SutureMethod.Interrupted;Refresh();var rules=world.SutureKnotRules;
                if(!(rules.tagMin>world.KnotRules.tagMax)||rules.throws<2)throw new Exception("Skin knot rules not separate from soft tissue: "+rules);
                void ToCut(){for(int guard=0;ActiveSuture.phase!=SuturePhase.Cut;guard++){if(guard>8)throw new Exception("Closure knot fixture did not reach the cut");SelectTool(ExpectedTool);var g=world.StepGuidePath(out _,out _);if(!BeginSuture(g[0]))throw new Exception("Closure knot fixture start "+ActiveSuture.phase);world.ShowGesture(g[g.Length-1],0);if(!FinishSuture(g[g.Length-1]))throw new Exception("Closure knot fixture phase "+ActiveSuture.phase+": "+StatusMessage);}}
                ToCut();if(SutureKnotForTest==null||SutureKnotForTest.Throws!=1)throw new Exception("Closure knot judgement did not start with the guided throw");
                int first=SutureKnotForTest.LastSide;SelectTool(8);var knotAt=world.SutureKnotScreenPoint;var across=world.SutureThrowScreenDirection*(world.StrokeTravelPixels+2);
                for(int t=0;t<rules.throws-1;t++)PointerStrokeForTest(knotAt,knotAt+across*(t%2==0?-first:first));
                if(SutureKnotForTest==null||SutureKnotForTest.Throws!=rules.throws||SutureKnotForTest.Granny||ActiveSuture.phase!=SuturePhase.Cut||CompletedActions!=0)throw new Exception("Alternating closure throws misjudged or changed progress: "+StatusMessage);
                SelectTool(7);var tagAt=world.SutureCutTailScreenForTest((rules.tagMin+rules.tagMax)/2);
                if(!BeginSuture(tagAt)||!FinishSuture(tagAt)||CompletedActions!=1||SutureKnotForTest!=null||StatusMessage.Contains("경고")||!StatusMessage.Contains("실 꼬리"))throw new Exception("In-range closure tag cut rejected, warned or not measured: "+StatusMessage);
                ToCut();SelectTool(7);var atKnot=world.SutureKnotScreenPoint;
                if(!BeginSuture(atKnot)||!FinishSuture(atKnot)||CompletedActions!=2||!StatusMessage.Contains("권장")||!StatusMessage.Contains("1번만"))throw new Exception("Short tag and single throw not warned: "+StatusMessage);
                Debug.Log("DCL_CLOSURE_KNOT_SELF_TEST PASS warningsOnly=true throws="+rules.throws+" tag="+Millimetres(rules.tagMin)+"-"+Millimetres(rules.tagMax)+"mm granny=true progressKept=true");
            }
            // surgery lecture (user 2026-12-04): guided interrupted skin stitches run centre first; the row order along the wound follows the slot order.
            {
                Restart();Begin(true);while(StageIndex<13)AdvanceSelfTest();SkinSuture.method=SutureMethod.Interrupted;Refresh();var order=SutureClosure.CentreFirstOrder(RequiredActions);
                var z=new float[RequiredActions];for(int i=0;i<z.Length;i++)z[i]=world.ClosureGestureCentre(i).z;float sense=Mathf.Sign(z[Array.IndexOf(order,order.Length-1)]-z[Array.IndexOf(order,0)]);
                for(int i=0;i<z.Length;i++)for(int j=0;j<z.Length;j++)if(i!=j&&(z[i]-z[j])*sense*(order[i]-order[j])<=0)throw new Exception("Interrupted skin stitch "+i+" not at slot "+order[i]+" z="+string.Join(",",z));
                Debug.Log("DCL_SKIN_CENTRE_FIRST_SELF_TEST PASS order="+string.Join(",",order));
            }
#if DCL_UI_INPUT_PROBE
            Begin(true);StageIndex=13;Refresh();SelectTool(8);var skinStart=world.SutureScreenPoint(0,false);var skinEnd=world.SutureScreenPoint(0,true);
            if(!BeginSuture(skinStart)||!FinishSuture(skinStart)||ActiveSuture.phase!=SuturePhase.Drive)throw new Exception("Guided skin UI fixture contact failed");string skinUIRecord=JsonUtility.ToJson(CaptureProgress());SurgeryUI.PointerOverUIProbe=p=>p==uiSuturePoint;
            try{if(!BeginSuture(skinStart))throw new Exception("Guided skin UI fixture start failed");world.ShowGesture(Vector2.Lerp(skinStart,skinEnd,0.5f),0);HandlePointer(new PointerSample(uiSuturePoint,true,false,false));HandlePointer(new PointerSample(skinStart,true,false,false));HandlePointer(new PointerSample(skinStart,false,false,true));if(sutureGesture>=0||ActiveSuture.phase!=SuturePhase.Drive||JsonUtility.ToJson(CaptureProgress())!=skinUIRecord)throw new Exception("Guided skin UI cancel changed phase or record");}
            finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();}
            var retrySkinGuide=world.StepGuidePath(out _,out _);if(retrySkinGuide.Length==0||!BeginSuture(retrySkinGuide[0]))throw new Exception("Guided skin UI retry failed");world.ShowGesture(retrySkinGuide[retrySkinGuide.Length-1],0);bool retrySkinAccepted=FinishSuture(retrySkinGuide[retrySkinGuide.Length-1]);if(!retrySkinAccepted||CompletedActions!=0||ActiveSuture.phase==SuturePhase.Drive)throw new Exception("Guided skin UI retry did not advance only its phase: "+StatusMessage);Debug.Log("DCL_GUIDED_SKIN_UI_RETRY_SELF_TEST PASS retry=true phasePreserved=true recordsPreserved=true syntheticUI=true");
            Begin(false);StageIndex=13;Refresh();SelectTool(8);var examStart=world.SutureScreenPoint(0,false);var examEnd=world.SutureScreenPoint(0,true);
            if(!BeginSuture(examStart)||!FinishSuture(examStart)||ActiveSuture.phase!=SuturePhase.Drive||ActiveSuture.Bite(0)==null)throw new Exception("Free exam UI fixture contact failed");SetExamDepthMillimetres(world.ExamDepthDefault*1000);string examUIRecord=JsonUtility.ToJson(CaptureProgress());var entryBefore=ActiveSuture.Bite(0).entry;float depthBefore=ActiveSuture.depth;SurgeryUI.PointerOverUIProbe=p=>p==uiSuturePoint;
            try{if(!BeginSuture(examStart))throw new Exception("Free exam UI fixture start failed");world.ShowGesture(Vector2.Lerp(examStart,examEnd,0.5f),0);HandlePointer(new PointerSample(uiSuturePoint,true,false,false));HandlePointer(new PointerSample(examStart,true,false,false));HandlePointer(new PointerSample(examStart,false,false,true));if(sutureGesture>=0||ActiveSuture.phase!=SuturePhase.Drive||ActiveSuture.depth!=depthBefore||!ActiveSuture.Bite(0).entry.Equals(entryBefore)||CompletedActions!=0||JsonUtility.ToJson(CaptureProgress())!=examUIRecord)throw new Exception("Free exam UI cancel changed entry, depth, phase or record");}
            finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();}
            selfTesting=false;bool examBypass=TryAction(0,8);selfTesting=true;if(examBypass||CompletedActions!=0)throw new Exception("Free exam UI cancel allowed score bypass");if(!BeginSuture(examStart))throw new Exception("Free exam UI retry failed");world.ShowGesture(examEnd,0);if(!FinishSuture(examEnd)||CompletedActions!=0||ActiveSuture.phase==SuturePhase.Drive)throw new Exception("Free exam UI retry did not record only its phase");Debug.Log("DCL_FREE_EXAM_UI_RETRY_SELF_TEST PASS entry=true depth=true phase=true retry=true noBypass=true syntheticUI=true");
#endif
            Restart();Begin(true);while(StageIndex<11)AdvanceSelfTest();
            while(!IsComplete)
            {
                for(int action=0;action<RequiredActions;action++)
                {
                    if(!TryAction(action,ExpectedTool))throw new Exception("Closure fixture rejected");
                    string record=JsonUtility.ToJson(CaptureProgress());float width=world.WoundWidth;
                    SelectTool(8);OnApplicationFocus(false);
                    if(world.WoundWidth!=width||JsonUtility.ToJson(CaptureProgress())!=record)throw new Exception("Tool/focus cancellation reopened closure or changed history");
                }
                AdvanceSelfTest();
            }
            Debug.Log("DCL_CLOSURE_CANCEL_SELF_TEST PASS partial-and-complete=fascia,subcutis,skin tool-switch,focus-loss geometry-history-preserved=true");
            Restart();
            Begin(true);
            for(int stage=0;stage<StageCount;stage++)
            {
                ToggleAnatomy();if(!world.AnatomyShown)throw new Exception("Anatomy bones did not appear at stage "+stage);
                ToggleAnatomy();if(world.AnatomyShown)throw new Exception("Anatomy bones stuck at stage "+stage);
                AdvanceSelfTest();
            }
            Restart();Begin(true);AdvanceSelfTest();AdvanceSelfTest();
            if(StageIndex!=3||StageOrdinal!=2||StageCount!=13)throw new Exception("Removed clipping step still active");
            Back();if(StageIndex!=1)throw new Exception("Back entered removed clipping step");AdvanceSelfTest();
            var legacy=CaptureProgress();legacy.stage=2;if(!RestoreProgress(legacy)||StageIndex!=3)throw new Exception("Legacy clipping save did not skip");
            Refresh();SelectTool(2);RunContinuousSelfTest();
            var start=world.SweepScreenPoint(true,0);var end=start;var camera=world.CameraPosition;
            RunExplorationRaySelfTest();while(StageIndex<6)AdvanceSelfTest();SelectTool(5);
            // The drawn abdominal wall is thicker than the wall in the CT: a liver that follows the CT surface comes through the cut face. An organ may press into the peritoneum, not into the muscle.
            {var numbers=SurgeryProfile.Load();float above=world.OrganAboveWallForTest(out var organ)*1000,peritoneum=(1-numbers.Get("layer.muscle_end","ratio"))*numbers.Get("layer.depth_step","m")*1000;var inv=System.Globalization.CultureInfo.InvariantCulture;string value=above.ToString("F2",inv)+" mm of "+peritoneum.ToString("F2",inv)+" mm";if(!(above<=peritoneum))throw new Exception("An organ comes through the cut abdominal wall: "+organ+" "+value);Debug.Log("DCL_ORGAN_WALL_SELF_TEST PASS highest="+organ+" above-wall-border="+value);}
            {var wall=world.DrawnWallForTest();string value=PatientChoice.Current+" mm="+string.Join(",",Array.ConvertAll(wall,d=>(d*1000).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)));foreach(float d in wall)if(!(d>=0.009f&&d<=0.0115f))throw new Exception("The drawn abdominal wall is not about 10 mm thick: "+value);Debug.Log("DCL_WALL_DEPTH_SELF_TEST PASS "+value+" (quarter, middle, quarter; both sides)");}
            {float above=world.OrganAboveFilmForTest(out var organ)*1000;string value=above.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" mm";if(!(above<=0))throw new Exception("An organ comes through the peritoneal film: "+organ+" "+value);float edge=world.FilmAboveWallForTest()*1000;string rim=edge.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" mm";if(!(edge>=0&&float.IsFinite(edge)))throw new Exception("The peritoneal film leaves a slit under the cut abdominal wall: "+rim);Debug.Log("DCL_ORGAN_FILM_SELF_TEST PASS highest="+organ+" above-film="+value+" film-above-wall-border="+rim);}
            world.WaitExplorationGuideForTest(0);if(!world.AuditExplorationGuide(0))throw new Exception("Peritoneum guide does not reach its surface through the skin opening");
            world.AuditExplorationOcclusion();
            ToggleGuides();world.AuditExplorationSearchRecovery();ToggleGuides();
            world.Orbit(world.StrokeTravelPixels,0);world.WaitExplorationGuideForTest(0);var rotatedGuide=world.StepGuidePath(out _,out _);
            if(rotatedGuide.Length<2||!world.TryTarget(rotatedGuide[0],out int rotatedTarget)||rotatedTarget!=0||!world.BindExplorationContact(0,rotatedGuide[0]))throw new Exception("Rotated exploration guide does not match selectable surface");
            world.ClearGesture();world.SetView("operative");world.WaitExplorationGuideForTest(0);if(!world.AuditExplorationGuide(0))throw new Exception("Peritoneum guide did not recover after camera reset");start=world.TargetScreenPoint(0);end=world.TargetScreenPoint(1);
            if(world.BindExplorationContact(0,new Vector2(float.NaN,0)))throw new Exception("Nonfinite exploration pointer was accepted");
#if DCL_UI_INPUT_PROBE
            string uiMembraneRecord=JsonUtility.ToJson(CaptureProgress());SurgeryUI.PointerOverUIProbe=p=>p==end;
            try{HandlePointer(new PointerSample(start,true,true,false));if(forcepsGesture!=0||!world.ExplorationContactBound)throw new Exception("UI crossing probe failed to grab membrane");HandlePointer(new PointerSample(Vector2.Lerp(start,end,0.5f),true,false,false));world.TickExplorationMotion(Time.fixedDeltaTime);float beforeUIOffset=world.ExplorationMotionOffset(0);if(beforeUIOffset<=0)throw new Exception("Membrane UI probe did not deform tissue");HandlePointer(new PointerSample(end,true,false,false));if(forcepsGesture>=0||world.ExplorationContactBound||world.ExplorationMotionOffset(0)!=beforeUIOffset||JsonUtility.ToJson(CaptureProgress())!=uiMembraneRecord)throw new Exception("Membrane drag continued through UI surface");HandlePointer(new PointerSample(start,true,false,false));HandlePointer(new PointerSample(start,false,false,true));if(forcepsGesture>=0||world.ExplorationContactBound||JsonUtility.ToJson(CaptureProgress())!=uiMembraneRecord)throw new Exception("Membrane UI cancel restarted or earned progress");}
            finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();world.RestoreExplorationSurfaces();Refresh();SelectTool(5);}
            Debug.Log("DCL_MEMBRANE_UI_CANCEL_SELF_TEST PASS contactReleased=true recordsPreserved=true syntheticUI=true");
#endif
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,0);
            world.TickExplorationMotion(Time.fixedDeltaTime);world.ShowToolDrag(start,end,0);
            float explorationContact=world.ExplorationToolContactError;if(!float.IsFinite(explorationContact)||explorationContact>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Peritoneum forceps detached from selected surface");
            Debug.Log("DCL_EXPECTED_MEMBRANE_FAILURE_SELF_TEST invalid timestep follows");world.TickExplorationMotion(float.NaN);
            if(world.ExplorationMotionOffset(0)!=0||world.ExplorationContactBound||!StatusMessage.Contains("다시 시도"))throw new Exception("Failed membrane motion did not restore and explain retry");
            world.ShowToolDrag(start,end,0);world.TickExplorationMotion(Time.fixedDeltaTime);
            if(world.ExplorationMotionOffset(0)!=0)throw new Exception("Failed membrane retried within gesture");
            HandlePointer(new PointerSample(end,false,false,true));if(CompletedActions!=0||!StatusMessage.Contains("완료하지 않았습니다"))throw new Exception("Failed membrane drag was counted");
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,0);world.TickExplorationMotion(Time.fixedDeltaTime);
            float explorationHeld=world.ExplorationMotionOffset(0);if(explorationHeld<=0||world.ExplorationMotionOffset(1)!=0)throw new Exception("Exploration membrane did not deform independently");
            SelectTool(7);for(int i=0;i<400;i++)world.TickExplorationMotion(Time.fixedDeltaTime);
            if(world.ExplorationMotionOffset(0)>=explorationHeld||CompletedActions!=0)throw new Exception("Cancelled exploration did not recover");SelectTool(5);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(start,false,false,true));
            if(CompletedActions!=0)throw new Exception("Stationary forceps counted");
            camera=world.CameraPosition;
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,false,false,true));world.TickExplorationMotion(Time.fixedDeltaTime);
            if(CompletedActions!=1||world.CameraPosition!=camera)throw new Exception("Forceps drag rejected or panned");
            if(!world.RetractedMembraneVisible(0)||world.BindExplorationContact(0,start))throw new Exception("Completed peritoneum disappeared or was selectable");
            float RetractionTarget(string key){var profile=SurgeryProfile.Load();float requested=profile.Get(key,"m");return Mathf.Sign(requested)*Mathf.Min(Mathf.Abs(requested),profile.Get("cut.half_width","m")*profile.Get("cut.retraction","ratio")*(1-profile.Get("explore.retained_membrane_width","ratio")));}
            float beforeRetraction=world.RetractedMembraneX(0);world.TickExplorationMotion(Time.fixedDeltaTime);float duringRetraction=world.RetractedMembraneX(0);float retractionTarget=RetractionTarget("explore.peritoneum_retract_x");
            float retainedWidth=world.RetainedMembraneWidth(0);if(duringRetraction==beforeRetraction||Mathf.Abs(duringRetraction)>=Mathf.Abs(retractionTarget)||world.RetractedMembraneWidth(0)<=retainedWidth||world.RetractedMembraneWidth(0)>=1)throw new Exception("Peritoneum did not move continuously after completion");
            for(int i=0;i<400;i++)world.TickExplorationMotion(Time.fixedDeltaTime);
            if(Mathf.Abs(world.RetractedMembraneX(0)-retractionTarget)>SurgeryProfile.Load().Get("needle.float_tolerance","m")||world.RetractedMembraneWidth(0)!=retainedWidth)throw new Exception("Peritoneum did not reach its registered display position");
            var retractionSave=CaptureProgress();string retractionRecord=JsonUtility.ToJson(retractionSave);var invalidRetraction=CaptureProgress();invalidRetraction.stage=-1;
            if(RestoreProgress(invalidRetraction)||world.RetractedMembraneX(0)!=retractionTarget||JsonUtility.ToJson(CaptureProgress())!=retractionRecord)throw new Exception("Invalid restore changed retracted membrane");
            if(!RestoreProgress(retractionSave)||!world.RetractedMembraneVisible(0)||world.RetractedMembraneX(0)!=retractionTarget||JsonUtility.ToJson(CaptureProgress())!=retractionRecord)throw new Exception("Completed membrane did not survive valid restore");Refresh();
            world.SetStage(7,completed,false,false,false);if(world.RetractedMembraneVisible(0))throw new Exception("Retracted membrane leaked to another stage");world.SetStage(StageIndex,completed,IsHome,IsComplete,ShowAnatomy);
            if(!world.RetractedMembraneVisible(0)||world.RetractedMembraneX(0)!=retractionTarget)throw new Exception("Retracted membrane did not restore on stage reentry");SelectTool(5);
            world.WaitExplorationGuideForTest(1);if(!world.AuditExplorationGuide(1))throw new Exception("Omentum guide does not reach its surface through the skin opening");world.AuditRetractedMembraneOcclusion();start=world.TargetScreenPoint(1);end=world.TargetScreenPoint(2);
            world.WaitForOrganContactForTest();string beforeOmentumFailure=JsonUtility.ToJson(CaptureProgress());world.FailOmentumContactPreparationForTest();
            HandlePointer(new PointerSample(start,true,true,false));if(world.ExplorationContactBound)throw new Exception("Omentum preparation failure retained mesh contact");if(forcepsGesture>=0||world.StomachMotionActive||world.BowelMotionActive||JsonUtility.ToJson(CaptureProgress())!=beforeOmentumFailure)throw new Exception("Omentum preparation failure changed gesture, organs or records");
            HandlePointer(new PointerSample(start,false,false,true));if(world.ExplorationContactBound||JsonUtility.ToJson(CaptureProgress())!=beforeOmentumFailure)throw new Exception("Omentum failure release retained contact or changed records");world.WaitForOrganContactForTest();
#if DCL_UI_INPUT_PROBE
            SurgeryUI.PointerOverUIProbe=p=>p==end;
            try{HandlePointer(new PointerSample(start,true,true,false));if(forcepsGesture!=1||!world.ExplorationContactBound)throw new Exception("UI crossing probe failed to grab omentum");HandlePointer(new PointerSample(Vector2.Lerp(start,end,0.5f),true,false,false));world.TickExplorationMotion(Time.fixedDeltaTime);world.TickStomachMotionForTest(Time.fixedDeltaTime);float beforeUIOffset=world.ExplorationMotionOffset(1);if(beforeUIOffset<=0||!world.StomachMotionActive||!world.BowelMotionActive)throw new Exception("Omentum UI probe did not deform tissues");HandlePointer(new PointerSample(end,true,false,false));if(forcepsGesture>=0||world.ExplorationContactBound||world.ExplorationMotionOffset(1)!=beforeUIOffset||JsonUtility.ToJson(CaptureProgress())!=beforeOmentumFailure)throw new Exception("Omentum drag continued through UI surface");HandlePointer(new PointerSample(start,true,false,false));HandlePointer(new PointerSample(start,false,false,true));if(forcepsGesture>=0||world.ExplorationContactBound||JsonUtility.ToJson(CaptureProgress())!=beforeOmentumFailure)throw new Exception("Omentum UI cancel restarted or earned progress");}
            finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();world.RestoreExplorationSurfaces();Refresh();SelectTool(5);world.WaitForOrganContactForTest();}Debug.Log("DCL_OMENTUM_UI_CANCEL_SELF_TEST PASS contactReleased=true heldNoRestart=true recordsPreserved=true syntheticUI=true");
#endif
            HandlePointer(new PointerSample(start,true,true,false));if(!world.ExplorationContactBound)throw new Exception("Omentum retry did not bind surface contact");var organAnchors=world.AuditExplorationOrganAnchor(start);world.ShowToolDrag(start,end,1);
            if(!world.OmentumContactValidatorForTest)throw new Exception("Omentum movement lacks stomach contact validation");Debug.Log("DCL_OMENTUM_CONTACT_SELF_TEST PASS prepareFailureBlocked=true retry=true validatorAttached=true recordsPreserved=true gpu=false OSInput=false");
            if(world.StomachGrabAnchor!=organAnchors.stomach||world.BowelGrabAnchor!=organAnchors.bowel)throw new Exception("Adjacent organ anchor did not use the selected omentum contact");
            if(!world.StomachVolumeCorrectionActive||!world.BowelVolumeCorrectionActive)throw new Exception("Reference stomach and bowel correction missing in omentum pull");
            world.TickStomachMotionForTest(Time.fixedDeltaTime);
            world.TickExplorationMotion(Time.fixedDeltaTime);world.ShowToolDrag(start,end,1);
            explorationContact=world.ExplorationToolContactError;if(!float.IsFinite(explorationContact)||explorationContact>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Omentum forceps detached from selected surface");
            Debug.Log("DCL_EXPECTED_OMENTUM_FAILURE_SELF_TEST invalid timestep follows");world.TickExplorationMotion(float.NaN);
            if(world.ExplorationMotionOffset(1)!=0||world.StomachMotionActive||world.BowelMotionActive)throw new Exception("Failed omentum did not restore related organs");
            world.ShowToolDrag(start,end,1);world.TickExplorationMotion(Time.fixedDeltaTime);
            if(world.ExplorationMotionOffset(1)!=0||world.StomachMotionActive||world.BowelMotionActive)throw new Exception("Failed omentum retried within gesture");
            HandlePointer(new PointerSample(end,false,false,true));if(CompletedActions!=1||!StatusMessage.Contains("완료하지 않았습니다"))throw new Exception("Failed omentum drag was counted");
            Debug.Log("DCL_MEMBRANE_FAILURE_SELF_TEST PASS failed-drag-not-counted=true related-organs-restored=true retry-after-release=true");
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,1);world.TickStomachMotionForTest(Time.fixedDeltaTime);
            var stomachHeld=world.StomachMeshAudit;var bowelHeld=world.BowelMeshAudit;
            if(!world.StomachMotionActive||!stomachHeld.finite||stomachHeld.maximum<=0||!world.BowelMotionActive||!bowelHeld.finite||bowelHeld.maximum<=0)throw new Exception("Exploration did not deform the displayed CT stomach and bowel meshes");
            if(stomachHeld.maximum>SurgeryProfile.Load().Get("explore.organ_contact_max_displacement","m")+SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Omentum stomach exceeded the displacement bound");
            var firstAnchor=world.StomachGrabAnchor;world.ClearGesture();world.ShowToolDrag(end,start,1);world.TickStomachMotionForTest(Time.fixedDeltaTime);
            if(!world.StomachMotionActive||world.StomachGrabAnchor==firstAnchor)throw new Exception("New exploration gesture reused a stale stomach anchor");
            stomachHeld=world.StomachMeshAudit;bowelHeld=world.BowelMeshAudit;
            SelectTool(7);world.AuditBowelLoopsForTest(3);
            for(int i=0;i<100&&(world.StomachMotionActive||world.BowelMotionActive);i++)world.TickStomachMotionForTest(Time.fixedDeltaTime);
            var stomachReleased=world.StomachMeshAudit;var bowelReleased=world.BowelMeshAudit;
            if(!stomachReleased.finite||stomachReleased.maximum>=stomachHeld.maximum||!bowelReleased.finite||bowelReleased.maximum>=bowelHeld.maximum||CompletedActions!=1)throw new Exception("Cancelled organ motion did not relax or changed actions");
            Debug.Log("DCL_ORGAN_RECOVERY_SELF_TEST heldStomach="+stomachHeld.maximum.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" releasedStomach="+stomachReleased.maximum.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" heldBowel="+bowelHeld.maximum.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" releasedBowel="+bowelReleased.maximum.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            world.SetSurfaceFinishing(world.SmoothSurface);
            if(world.StomachMotionActive||world.BowelMotionActive||!world.StomachUsesSelectedSurface||!world.BowelUsesSelectedSurface)throw new Exception("Organ display switch did not restore its selected source meshes");
            HandlePointer(new PointerSample(end,false,false,true));if(CompletedActions!=1||forcepsGesture>=0)throw new Exception("Tool change did not cancel forceps");
            SelectTool(5);HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,1);world.TickExplorationMotion(Time.fixedDeltaTime);world.TickStomachMotionForTest(Time.fixedDeltaTime);
            if(world.ExplorationMotionOffset(1)<=0||!world.StomachMotionActive||!world.BowelMotionActive)throw new Exception("Organ failure fixture did not activate related tissues");
            Debug.Log("DCL_EXPECTED_ORGAN_FAILURE_SELF_TEST invalid stomach timestep follows");world.TickOneStomachMotionForTest(float.NaN);
            if(world.ExplorationMotionOffset(1)!=0||world.StomachMotionActive||world.BowelMotionActive||!world.StomachUsesSelectedSurface||!world.BowelUsesSelectedSurface)throw new Exception("One failed organ did not restore its whole tissue group");
            world.ShowToolDrag(start,end,1);if(world.StomachMotionActive||world.BowelMotionActive)throw new Exception("Failed organ retried within the same gesture");
            HandlePointer(new PointerSample(end,false,false,true));if(CompletedActions!=1||!StatusMessage.Contains("완료하지 않았습니다"))throw new Exception("Failed organ drag was completed or not explained");
            SelectTool(7);SelectTool(5);HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,1);world.TickStomachMotionForTest(Time.fixedDeltaTime);
            if(!world.StomachMotionActive||!world.BowelMotionActive)throw new Exception("Organ retry after release failed");
            SelectTool(7);world.SetSurfaceFinishing(world.SmoothSurface);
            Debug.Log("DCL_ORGAN_FAILURE_SELF_TEST PASS expected-invalid-step=true source-restored=true retry-after-release=true");
            KeptMesh.SelfTest();
            SelectTool(5);string beforeOrganTransitions=JsonUtility.ToJson(CaptureProgress());
            for(int transition=0;transition<4;transition++)
            {
                world.PrepareExplorationGesture();world.ShowToolDrag(start,end,1);world.TickStomachMotionForTest(Time.fixedDeltaTime);
                if(!world.StomachMotionActive||!world.BowelMotionActive||world.StomachMeshAudit.maximum<=0||world.BowelMeshAudit.maximum<=0)throw new Exception("Organ transition fixture did not deform both organs: transition="+transition+" stomach="+world.StomachMotionActive+"/"+world.StomachMeshAudit.maximum+" bowel="+world.BowelMotionActive+"/"+world.BowelMeshAudit.maximum);
                world.SetStage(transition==0?7:6,completed,transition==1,transition==2,transition==3);
                if(world.StomachMotionActive||world.BowelMotionActive||!world.StomachUsesSelectedSurface||!world.BowelUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=beforeOrganTransitions)throw new Exception("Organ transition did not immediately restore selected meshes or preserve records: "+transition);
                world.SetStage(StageIndex,completed,IsHome,IsComplete,ShowAnatomy);world.ClearGesture();
            }
            Debug.Log("DCL_ORGAN_TRANSITION_SELF_TEST PASS stage=true home=true complete=true anatomy=true source-restored-immediately=true reentry=true history-preserved=true");
            world.PrepareExplorationGesture();world.ShowToolDrag(start,end,1);world.TickExplorationMotion(Time.fixedDeltaTime);world.TickStomachMotionForTest(Time.fixedDeltaTime);
            var validExplorationSave=CaptureProgress();var invalidExplorationSave=CaptureProgress();invalidExplorationSave.stage=-1;string explorationRecord=JsonUtility.ToJson(validExplorationSave);
            var membraneBefore=world.ExplorationMotionOffset(1);var stomachBefore=world.StomachMeshAudit.maximum;var bowelBefore=world.BowelMeshAudit.maximum;
            if(membraneBefore<=0||stomachBefore<=0||bowelBefore<=0||RestoreProgress(invalidExplorationSave)||world.ExplorationMotionOffset(1)!=membraneBefore||world.StomachMeshAudit.maximum!=stomachBefore||world.BowelMeshAudit.maximum!=bowelBefore||JsonUtility.ToJson(CaptureProgress())!=explorationRecord)throw new Exception("Invalid exploration restore changed active surfaces or record");
            if(!RestoreProgress(validExplorationSave)||world.ExplorationMotionOffset(1)!=0||world.StomachMotionActive||world.BowelMotionActive||!world.StomachUsesSelectedSurface||!world.BowelUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=explorationRecord)throw new Exception("Same-stage exploration restore retained temporary surfaces or changed record");
            Refresh();SelectTool(5);Debug.Log("DCL_EXPLORATION_RESTORE_SELF_TEST PASS invalidUntouched=true membrane=true stomach=true bowel=true sameStage=true recordsUnchanged=true");
            SelectTool(5);if(!TryAction(1,5))throw new Exception("Omentum completion fixture rejected");
            if(!world.RetractedMembraneVisible(1)||world.BindExplorationContact(1,start))throw new Exception("Completed omentum disappeared or was selectable");
            float omentumStart=world.RetractedMembraneX(1),omentumTarget=RetractionTarget("explore.omentum_retract_x")*SurgeryProfile.Load().Get("explore.retained_omentum_inset","ratio");world.TickExplorationMotion(Time.fixedDeltaTime);float omentumDuring=world.RetractedMembraneX(1);
            if(omentumDuring==omentumStart||Mathf.Abs(omentumDuring)>=Mathf.Abs(omentumTarget))throw new Exception("Omentum did not move continuously after completion");for(int i=0;i<400;i++)world.TickExplorationMotion(Time.fixedDeltaTime);
            if(Mathf.Abs(world.RetractedMembraneX(1)-omentumTarget)>SurgeryProfile.Load().Get("needle.float_tolerance","m")||world.RetractedMembraneWidth(1)!=world.RetainedMembraneWidth(1))throw new Exception("Omentum did not reach its registered display position");
            world.AuditRetainedOmentum();
#if DCL_PARTIAL_ORGAN_PROBE
            var beforePartial=JsonUtility.ToJson(CaptureProgress());world.AuditPartialReferenceOrganMotion();if(JsonUtility.ToJson(CaptureProgress())!=beforePartial)throw new Exception("Partial organ probe changed surgery records");
#endif
            Debug.Log("DCL_RETRACTED_MEMBRANE_SELF_TEST PASS bothVisible=true nonselectable=true continuous=true restored=true stageExit=true recordsUnchanged=true gpu=false");
            Debug.Log("DCL_EXPECTED_CONTACT_BUILD_FAILURE_SELF_TEST one background failure follows");world.AuditContactAheadForTest();
            world.WaitForOrganContactForTest();
            if(!world.FreeOrganFixturePoint("liver",out var contactSurfaceFixture))throw new Exception("No liver contact for surface change fixture");
            world.SetSurfaceFinishing(world.SmoothSurface);var contactSurfaceRecord=JsonUtility.ToJson(CaptureProgress());world.AuditOrganContactSurfaceChanges(contactSurfaceFixture);
            if(JsonUtility.ToJson(CaptureProgress())!=contactSurfaceRecord)throw new Exception("Contact surface change modified records");Refresh();SelectTool(5);
            var beforeVesselFixture=JsonUtility.ToJson(CaptureProgress());world.AuditClippedVesselOcclusion();if(JsonUtility.ToJson(CaptureProgress())!=beforeVesselFixture)throw new Exception("Clipped vessel fixture changed records");
            // The spleen rises into the opening once the omentum is retracted, so the incremental guide search restarts; give it the frames a learner would.
            SpleenGuideForTest(2);
            if(world.BindSpleenContact(new Vector2(float.NaN,0))||world.BindSpleenContact(new Vector2(-1,-1)))throw new Exception("Invalid spleen pointer was accepted");
            string freeOrganRecord=JsonUtility.ToJson(CaptureProgress());
            world.AuditKidneyComponents();bool kidneyPointerTested=false;var organsHidden=new List<string>();
            foreach(var id in new[]{"stomach","bowel","liver","kidneys"})
            {
                bool closeUp=false;bool found=world.FreeOrganFixturePoint(id,out var freeStart);
                // Any organ the operative view hides under the skin edge (the taller V59 body narrows the opening) is retried from the close-up, as a learner would zoom in.
                if(!found){world.SetView("detail");closeUp=true;found=world.FreeOrganFixturePoint(id,out freeStart);}
                if(!found){world.SetView("operative");if(id=="kidneys"){Debug.Log("DCL_KIDNEY_POINTER_SELF_TEST SKIP no sampled visible contact in operative or detail views gpu=false");continue;}
                    // A digestive organ can lie wholly under the skin edge on a taller patient (V59: the stomach at stage 6); record it, but at least one of them must still be tested.
                    Debug.Log("DCL_FREE_ORGAN_SELF_TEST SKIP id="+id+" no visible contact through the opening in operative or detail views gpu=false");organsHidden.Add(id);continue;}
                if(id=="kidneys")kidneyPointerTested=true;
                var freeEnd=freeStart+Vector2.right*world.StrokeTravelPixels;
                if(id=="liver")
                {
                    foreach(var direction in new[]{Vector2.right,Vector2.left,Vector2.up,Vector2.down,new Vector2(1,1).normalized,new Vector2(1,-1).normalized,new Vector2(-1,1).normalized,new Vector2(-1,-1).normalized})
                    {
                        world.SetSurfaceFinishing(world.SmoothSurface);
                        if(!world.BeginFreeOrgan(freeStart))throw new Exception("Contact direction probe failed to bind");
                        world.MoveFreeOrgan(freeStart+direction*world.StrokeTravelPixels);world.ClearGesture(true);SampledOrganContact.ResetMeasurement();var elapsed=System.Diagnostics.Stopwatch.StartNew();world.TickStomachMotionForTest(Time.fixedDeltaTime);elapsed.Stop();
                        Debug.Log("DCL_CONTACT_DIRECTION_PROBE direction="+direction.ToString("R")+" blocked="+world.LastOrganContactBlocked+" displacement="+world.LiverMeshAudit.maximum.ToString("R")+" tickMs="+elapsed.Elapsed.TotalMilliseconds.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+SampledOrganContact.Measurement);
                    }
                    world.SetSurfaceFinishing(world.SmoothSurface);
                    foreach(var direction in new[]{Vector2.zero,Vector2.right,Vector2.left,new Vector2(1,-1).normalized})
                    {
                        if(!world.BeginFreeOrgan(freeStart))throw new Exception("Contact held probe failed to bind");world.MoveFreeOrgan(freeStart+direction*world.StrokeTravelPixels);
                        SurgeryWorld.MeasureInstrumentForTest=true;var elapsed=System.Diagnostics.Stopwatch.StartNew();try{world.TickStomachMotionForTest(Time.fixedDeltaTime);}finally{SurgeryWorld.MeasureInstrumentForTest=false;}elapsed.Stop();float error=world.FreeOrganContactError;
                        Debug.Log("DCL_CONTACT_HELD_PROBE direction="+direction.ToString("R")+" blocked="+world.LastOrganContactBlocked+" displacement="+world.LiverMeshAudit.maximum.ToString("R")+" contactError="+error.ToString("R")+" tickMs="+elapsed.Elapsed.TotalMilliseconds.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
                        if(!float.IsFinite(error)||error>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Projected contact lost tool attachment");world.ClearGesture();world.SetSurfaceFinishing(world.SmoothSurface);
                    }
                    foreach(var direction in new[]{Vector2.right,Vector2.left})
                    {
                        Vector3[] serialVertices=null,serialNormals=null;bool serialBlocked=false;
                        try
                        {
                            for(int run=0;run<2;run++)
                            {
                                TissueOrganMotion.DisableParallelVertexForTest=run==0;if(!world.BeginFreeOrgan(freeStart))throw new Exception("CT deformation comparison failed to bind");world.MoveFreeOrgan(freeStart+direction*world.StrokeTravelPixels);world.TickStomachMotionForTest(Time.fixedDeltaTime);
                                var actualVertices=world.LiverMotionVerticesForTest;var actualNormals=world.LiverMotionNormalsForTest;if(actualVertices==null||actualNormals==null)throw new Exception("CT deformation comparison missing mesh");
                                if(run==0){serialVertices=actualVertices;serialNormals=actualNormals;serialBlocked=world.LastOrganContactBlocked;}
                                else if(!actualVertices.SequenceEqual(serialVertices)||!actualNormals.SequenceEqual(serialNormals)||world.LastOrganContactBlocked!=serialBlocked)throw new Exception("CT parallel deformation differs from serial");
                                world.ClearGesture();world.SetSurfaceFinishing(world.SmoothSurface);
                            }
                        }
                        finally{TissueOrganMotion.DisableParallelVertexForTest=false;}
                    }
                    Debug.Log("DCL_CONTACT_CT_PARALLEL_DEFORMATION_SELF_TEST PASS directions=2 vertices=true normals=true blocking=true gpu=false");
                    world.AuditFixedSupportRepeatability();if(!world.BeginFreeOrgan(freeStart))throw new Exception("Continuous contact fixture failed to bind");
                    float maximumFrame=0,projectedResidual=0,freeResidual=0;var stableFrameMax=new float[2];int blockedFrames=0;Vector3[] firstHold=null;
                    for(int phase=0;phase<2;phase++)
                    {
                        var direction=phase==0?Vector2.right:Vector2.left;world.MoveFreeOrgan(freeStart+direction*world.StrokeTravelPixels);
                        for(int frame=0;frame<20;frame++)
                        {
                            world.TickStomachMotionForTest(Time.fixedDeltaTime);var error=world.FreeOrganContactError;var liverAudit=world.LiverMeshAudit;
                            if(!world.FreeOrganBound||!liverAudit.finite||!float.IsFinite(error)||error>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Continuous contact lost its attached tool or finite surface");
                            if(world.LastOrganContactBlocked){blockedFrames++;projectedResidual=Mathf.Max(projectedResidual,world.LiverEdgeResidualForTest);}else freeResidual=Mathf.Max(freeResidual,world.LiverEdgeResidualForTest);maximumFrame=Mathf.Max(maximumFrame,world.LiverFrameMotionForTest);
                            if(frame>0)stableFrameMax[phase]=Mathf.Max(stableFrameMax[phase],world.LiverFrameMotionForTest);
                        }
                        var currentVertices=world.LiverMotionVerticesForTest;if(currentVertices==null)throw new Exception("Continuous contact lost its surface");
                        if(phase==0)firstHold=currentVertices;else if(currentVertices.SequenceEqual(firstHold))throw new Exception("Continuous reverse drag could not move the liver");
                    }
                    world.ClearGesture();int relaxFrames=0;while(world.LiverMotionActive&&relaxFrames<240){world.TickStomachMotionForTest(Time.fixedDeltaTime);relaxFrames++;}
                    Debug.Log("DCL_CONTACT_CONTINUOUS_PROBE heldFrames=40 blockedFrames="+blockedFrames+" maxFrame="+maximumFrame.ToString("R")+" stableRight="+stableFrameMax[0].ToString("R")+" stableLeft="+stableFrameMax[1].ToString("R")+" projectedEdgeResidual="+projectedResidual.ToString("R")+" freeEdgeResidual="+freeResidual.ToString("R")+" relaxFrames="+relaxFrames+" activeAfter="+world.LiverMotionActive+" sourceRestored="+world.LiverUsesSelectedSurface+" gpu=false OSInput=false");
                    if(world.LiverMotionActive||!world.LiverUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Continuous release did not restore source and records");
                }
                if(id=="liver")
                {
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,true,false,false));HandlePointer(new PointerSample(freeEnd,false,false,true));
                    var valid=CaptureProgress();var invalid=CaptureProgress();invalid.stage=-1;if(RestoreProgress(invalid)||world.FreeOrganBound||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Invalid restore changed pending organ release");
                    var cameraBeforeRegrab=world.CameraPosition;HandlePointer(new PointerSample(freeStart,true,true,false));if(!pendingFreeOrganRegrab||capturingField||freeOrganGesture||!StatusMessage.Contains("정리한 뒤"))throw new Exception("Pending organ regrab was not queued or explained");HandlePointer(new PointerSample(freeEnd,false,false,true));if(!pendingFreeOrganRegrab||!pendingFreeOrganReleased||capturingField||freeOrganGesture||!StatusMessage.Contains("놓은 위치")||world.CameraPosition!=cameraBeforeRegrab)throw new Exception("Released pending organ regrab was dropped, panned or remained held");
                    SettleFreeOrganForTest();var quick=world.LiverMeshAudit;
                    if(!quick.finite||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord||(!world.LastOrganContactBlocked&&(!world.LiverMotionActive||quick.maximum<=0))||(world.LastOrganContactBlocked&&(world.FreeOrganBound||!world.LiverUsesSelectedSurface&&quick.maximum==0)))throw new Exception("Quick organ release did not retain a safe result");
                    world.SetSurfaceFinishing(world.SmoothSurface);
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,true,false,false));HandlePointer(new PointerSample(freeEnd,false,false,true));
                    SelectTool(7);world.TickStomachMotionForTest(Time.fixedDeltaTime);if(JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord||(!world.LastOrganContactBlocked&&(!world.LiverMotionActive||world.LiverMeshAudit.maximum<=0))||(world.LastOrganContactBlocked&&world.FreeOrganBound))throw new Exception("Tool switch discarded completed organ target or retained a blocked grip");world.SetSurfaceFinishing(world.SmoothSurface);SelectTool(5);
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,true,false,false));SelectTool(7);world.TickStomachMotionForTest(Time.fixedDeltaTime);
                    if(world.LiverMotionActive||!world.LiverUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Tool switch applied a cancelled organ target");SelectTool(5);
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,true,false,false));HandlePointer(new PointerSample(freeEnd,false,false,true));
                    if(!RestoreProgress(valid)||world.LiverMotionActive||!world.LiverUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Valid restore retained pending organ target");Refresh();SelectTool(5);
                    // Re-sample the visible liver point: the restore and the surface-finishing switches reshape the displayed liver, and through
                    // a narrow window (V59 patient with the CT fit) the first sample lands about 6 px off the liver.
                    if(world.FreeOrganFixturePoint(id,out var refreshed)){freeStart=refreshed;freeEnd=freeStart+Vector2.right*world.StrokeTravelPixels;}
                    var compareEnd=freeStart-(freeEnd-freeStart);
                    foreach(var comparisonEnd in new[]{freeEnd,compareEnd})
                    {
                        // Both runs start from the same reset organs. The restore above leaves the liver and stomach motions alive; where the
                        // held liver pushes the stomach (the retracted wound exposes such a contact point) that leftover state alone moved the
                        // held result 9 um from the released one.
                        SelectTool(7);world.SetSurfaceFinishing(world.SmoothSurface);SelectTool(5);
                        HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(Vector2.Lerp(freeStart,comparisonEnd,0.5f),true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);
                        HandlePointer(new PointerSample(comparisonEnd,true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);var heldOrgan=world.LiverDisplayedVerticesForTest;bool heldBlocked=world.LastOrganContactBlocked;
                        if(!heldBlocked&&world.LiverMeshAudit.maximum<=SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Held organ did not move or report a blocked contact: status="+world.OrganContactStatus+" liverActive="+world.LiverMotionActive+" start="+freeStart+" end="+comparisonEnd+" message="+StatusMessage);
                        SelectTool(7);world.SetSurfaceFinishing(world.SmoothSurface);SelectTool(5);
                        HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(Vector2.Lerp(freeStart,comparisonEnd,0.5f),true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);
                        HandlePointer(new PointerSample(comparisonEnd,false,false,true));world.TickStomachMotionForTest(Time.fixedDeltaTime);var releasedOrgan=world.LiverDisplayedVerticesForTest;
                        if(releasedOrgan.Length!=heldOrgan.Length||world.LastOrganContactBlocked!=heldBlocked||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Released organ changed contact state or record");for(int i=0;i<heldOrgan.Length;i++)if(!heldOrgan[i].Equals(releasedOrgan[i]))throw new Exception("Released organ target differs from held target at vertex "+i);world.SetSurfaceFinishing(world.SmoothSurface);
                    }
                    // The second organ is the stomach unless the opening hides it (see the free organ SKIP); the bowel then stands in. It must be
                    // selectable in the liver's current view: on V59 with the draped omentum (cavity depth review) the stomach shows only in the close-up.
                    string second=organsHidden.Contains("stomach")||!world.FreeOrganFixturePoint("stomach",out _)?"bowel":"stomach";bool SecondUsesSelected()=>second=="stomach"?world.StomachUsesSelectedSurface:world.BowelUsesSelectedSurface;(float maximum,bool finite) SecondAudit()=>second=="stomach"?world.StomachMeshAudit:world.BowelMeshAudit;
                    if(!world.FreeOrganFixturePoint(second,out var stomachStart))throw new Exception("No "+second+" contact for consecutive releases");world.SetSurfaceFinishing(world.SmoothSurface);var stomachEnd=stomachStart+Vector2.right*world.StrokeTravelPixels;
                    HandlePointer(new PointerSample(stomachStart,true,true,false));HandlePointer(new PointerSample(stomachEnd,false,false,true));HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,false,false,true));SettleFreeOrganForTest();
                    // A blocked transaction keeps the last accepted frame rather than resetting to the selected surface: with the 0.006 m contact bound the
                    // stomach release can be accepted (about 5.95 mm) before the liver step is refused. Safe = still selected, or finite within that bound.
                    float heldLimit=SurgeryProfile.Load().Get("explore.organ_contact_max_displacement","m")+SurgeryProfile.Load().Get("needle.float_tolerance","m");bool Kept(bool selected,(float maximum,bool finite) audit)=>selected||audit.finite&&audit.maximum<=heldLimit;
                    if(JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord||(world.LastOrganContactBlocked&&(!Kept(SecondUsesSelected(),SecondAudit())||!Kept(world.LiverUsesSelectedSurface,world.LiverMeshAudit)))||(!world.LastOrganContactBlocked&&(!SecondAudit().finite||!world.LiverMeshAudit.finite||SecondAudit().maximum<=0||world.LiverMeshAudit.maximum<=0)))throw new Exception("Consecutive releases did not preserve a safe result and record: recordSame="+(JsonUtility.ToJson(CaptureProgress())==freeOrganRecord)+" blocked="+world.LastOrganContactBlocked+" stomachSel="+world.StomachUsesSelectedSurface+" liverSel="+world.LiverUsesSelectedSurface+" stomach="+world.StomachMeshAudit.finite+"/"+world.StomachMeshAudit.maximum+" liver="+world.LiverMeshAudit.finite+"/"+world.LiverMeshAudit.maximum+" status="+world.OrganContactStatus);
                    world.SetSurfaceFinishing(world.SmoothSurface);
                    HandlePointer(new PointerSample(stomachStart,true,true,false));HandlePointer(new PointerSample(stomachEnd,false,false,true));HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(compareEnd,false,false,true));SettleFreeOrganForTest();
                    if(world.LastOrganContactBlocked||SecondAudit().maximum<=0||world.LiverMeshAudit.maximum<=0||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Consecutive organ releases lost a pending target");world.SetSurfaceFinishing(world.SmoothSurface);
                    // Waiting regrab: held until settled grabs; tool change and release over UI drop it; a new field press replaces a released one.
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,false,false,true));HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,true,false,false));
                    if(!pendingFreeOrganRegrab||pendingFreeOrganReleased)throw new Exception("Held organ regrab was not queued");SettleOrganWorkForTest();TryPendingFreeOrganRegrab(freeEnd,true);
                    if(pendingFreeOrganRegrab||!freeOrganGesture||!world.FreeOrganBound)throw new Exception("Held organ regrab did not start after settling");HandlePointer(new PointerSample(freeEnd,false,false,true));SettleFreeOrganForTest();world.SetSurfaceFinishing(world.SmoothSurface);
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,false,false,true));HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,false,false,true));SelectTool(7);SelectTool(5);
                    if(pendingFreeOrganRegrab)throw new Exception("Tool switch kept a released organ regrab");world.SetSurfaceFinishing(world.SmoothSurface);
#if DCL_UI_INPUT_PROBE
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,false,false,true));HandlePointer(new PointerSample(freeStart,true,true,false));var uiRelease=freeEnd;SurgeryUI.PointerOverUIProbe=p=>p==uiRelease;
                    try{HandlePointer(new PointerSample(uiRelease,false,false,true));}finally{SurgeryUI.PointerOverUIProbe=null;}if(pendingFreeOrganRegrab||capturingField||freeOrganGesture)throw new Exception("Release over UI kept a waiting organ regrab");world.SetSurfaceFinishing(world.SmoothSurface);
                    Debug.Log("DCL_FREE_ORGAN_REGRAB_UI_CANCEL_SELF_TEST PASS gpu=false OSInput=false");
#endif
                    HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,false,false,true));HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,false,false,true));HandlePointer(new PointerSample(freeStart,true,true,false));
                    if(!pendingFreeOrganRegrab||pendingFreeOrganReleased||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("New organ press did not replace a released regrab");HandlePointer(new PointerSample(freeStart,false,false,true));SettleFreeOrganForTest();world.SetSurfaceFinishing(world.SmoothSurface);
                    Debug.Log("DCL_FREE_ORGAN_QUICK_RELEASE_SELF_TEST PASS noIntermediateFixedStep=true intermediateFixedStep=true consecutiveOrgans=true releasedRegrabApplied=true heldRegrab=true releasedRegrabToolCancel=true releasedRegrabReplaced=true pendingRegrabExplained=true invalidRestorePreserved=true validRestore=true toolCancel=true toolSwitchAfterRelease=true historyPreserved=true gpu=false OSInput=false");
                }
                if(id=="liver")freeEnd=freeStart-Vector2.right*world.StrokeTravelPixels;
                HandlePointer(new PointerSample(freeStart,true,true,false));if(!freeOrganGesture||!world.FreeOrganBound)throw new Exception("Free organ pointer did not bind: "+id);
                if(id=="stomach"){if(!world.GrabbedStomachWitnessesForTest)throw new Exception("Actual grabbed triangle was not included in contact samples");Debug.Log("DCL_CT_GRABBED_STOMACH_WITNESSES_SELF_TEST PASS triangleVertices=3 gpu=false OSInput=false");}
                world.TickStomachMotionForTest(Time.fixedDeltaTime);
                bool held=id=="stomach"?world.StomachMotionActive:id=="bowel"?world.BowelMotionActive:id=="liver"?world.LiverMotionActive:world.KidneyMotionActive;
                if(!held||!world.FreeOrganBound||world.FreeOrganContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Stationary organ hold lost its contact before movement: "+id);
                if(id=="stomach"&&!world.StomachVolumeCorrectionActive||id=="bowel"&&!world.BowelVolumeCorrectionActive||id!="bowel"&&world.BowelVolumeCorrectionActive)throw new Exception("Free organ correction selection failed: "+id);
                HandlePointer(new PointerSample(freeEnd,true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);
                if(world.organOmentumPrototype&&(id=="stomach"||id=="bowel"))
                {
                    if(!world.OmentumFollowBoundForTest)throw new Exception("Omentum follow did not bind to "+id);
                    world.TickExplorationMotion(Time.fixedDeltaTime);float follow=world.ExplorationMotionOffset(1);
                    if(!float.IsFinite(follow)||follow<=0||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Omentum follow did not move safely: "+id);
                    Debug.Log("DCL_OMENTUM_FOLLOW_PLAYER_SELF_TEST PASS organ="+id+" offsetM="+follow.ToString("R")+" recordsUnchanged=true gpu=false OSInput=false");
                }
                var audit=id=="stomach"?world.StomachMeshAudit:id=="bowel"?world.BowelMeshAudit:id=="liver"?world.LiverMeshAudit:world.KidneyMeshAudit;
                if(!audit.finite||audit.maximum<=0||world.FreeOrganContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Free organ did not move with its contact: "+id);
                if(audit.maximum>SurgeryProfile.Load().Get("spleen.scale.y","m")*SurgeryProfile.Load().Get("spleen.motion.max_fraction","ratio")+SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Free organ exceeded displacement bound: "+id);
                if(id=="liver"){var stomach=world.StomachMeshAudit;var bowel=world.BowelMeshAudit;float limit=SurgeryProfile.Load().Get("needle.float_tolerance","m");Debug.Log("DCL_CONTACT_COMPANION stomach="+world.StomachMotionActive+" stomachMax="+stomach.maximum+" bowel="+world.BowelMotionActive+" bowelMax="+bowel.maximum);if(world.KidneyMotionActive||world.StomachMotionActive&&(!stomach.finite||stomach.maximum>limit)||world.BowelMotionActive&&(!bowel.finite||bowel.maximum>limit))throw new Exception("Invalid liver companion surface");}else if((id!="stomach"&&world.StomachMotionActive)||(id!="bowel"&&world.BowelMotionActive)||(id!="liver"&&world.LiverMotionActive)||(id!="kidneys"&&world.KidneyMotionActive))throw new Exception("Free organ moved an unselected organ: "+id+" stomach="+world.StomachMotionActive+" bowel="+world.BowelMotionActive+" bowelMax="+world.BowelMeshAudit.maximum+" liver="+world.LiverMotionActive+" kidneys="+world.KidneyMotionActive);
                if(id=="kidneys"&&!world.KidneyOtherComponentUnchanged)throw new Exception("Opposite kidney moved");
                if(id=="liver")
                {
                    var liverSave=CaptureProgress();var badLiverSave=CaptureProgress();badLiverSave.stage=-1;float before=world.LiverMeshAudit.maximum;
                    if(RestoreProgress(badLiverSave)||!world.LiverMotionActive||world.LiverMeshAudit.maximum!=before||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Invalid liver restore changed active surface or record");
                    if(!RestoreProgress(liverSave)||world.LiverMotionActive||world.FreeOrganBound||!world.LiverUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Same-stage liver restore retained temporary surface or changed record");
                    Refresh();SelectTool(5);HandlePointer(new PointerSample(freeStart,true,true,false));HandlePointer(new PointerSample(freeEnd,true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);
                    Debug.Log("DCL_LIVER_RESTORE_SELF_TEST PASS invalidUntouched=true sameStage=true sourceRestored=true recordsUnchanged=true gpu=false");
                }
                if(id=="liver"||id=="kidneys")
                {
                    world.SetStage(7,completed,false,false,false);if(world.LiverMotionActive||world.KidneyMotionActive||!world.LiverUsesSelectedSurface||!world.KidneyUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Organ stage transition did not restore source and records");
                    world.SetStage(StageIndex,completed,IsHome,IsComplete,ShowAnatomy);if(closeUp)world.SetView("detail");HandlePointer(new PointerSample(freeEnd,false,false,true));
                    // Re-sample: returning to stage 6 redraws the omental veil from the records, and through the retracted wound it can
                    // cover the kidney point sampled before (occluder "Curved omental veil"); the rebind is tested at a point visible now.
                    if(world.FreeOrganFixturePoint(id,out var rebindStart)){freeStart=rebindStart;freeEnd=freeStart+Vector2.right*world.StrokeTravelPixels;}
                    HandlePointer(new PointerSample(freeStart,true,true,false));
                    if(!freeOrganGesture||!world.FreeOrganBound)throw new Exception("Organ did not rebind after stage transition: "+id);
                }
                if(id=="stomach"||id=="liver"||id=="kidneys")
                {
                    Debug.Log("DCL_EXPECTED_FREE_ORGAN_FAILURE invalid timestep follows");if(id=="stomach")world.TickOneStomachMotionForTest(float.NaN);else if(id=="liver")world.TickOneLiverMotionForTest(float.NaN);else world.TickOneKidneyMotionForTest(float.NaN);
                    if(world.FreeOrganBound||world.StomachMotionActive||world.BowelMotionActive||world.LiverMotionActive||world.KidneyMotionActive||!forcepsMotionFailed)throw new Exception("Free organ failure did not restore source");
                    HandlePointer(new PointerSample(freeEnd,false,false,true));
                    // Re-sample as after the stage transition: the failure restore redraws the omental veil, which through the retracted wound
                    // can cover the kidney point found before it.
                    if(world.FreeOrganFixturePoint(id,out var retryStart)){freeStart=retryStart;freeEnd=freeStart+Vector2.right*world.StrokeTravelPixels;}
                    HandlePointer(new PointerSample(freeStart,true,true,false));
                    if(!freeOrganGesture||!world.FreeOrganBound)throw new Exception("Free organ retry failed");
                }
                HandlePointer(new PointerSample(freeEnd,false,false,true));if(freeOrganGesture||world.FreeOrganBound||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Free organ release changed records: "+id);
                world.TickStomachMotionForTest(Time.fixedDeltaTime);if(!world.FreeOrganFixturePoint(id,out freeStart))throw new Exception("No selectable recovering organ fixture: "+id);
                HandlePointer(new PointerSample(freeStart,true,true,false));if(!freeOrganGesture)throw new Exception("Free organ cancellation fixture did not bind");
                SelectTool(7);if(freeOrganGesture||world.FreeOrganBound)throw new Exception("Tool switch did not cancel free organ gesture");SelectTool(5);
                world.SetSurfaceFinishing(world.SmoothSurface);
                if(world.StomachMotionActive||world.BowelMotionActive||world.LiverMotionActive||world.KidneyMotionActive||!world.StomachUsesSelectedSurface||!world.BowelUsesSelectedSurface||!world.LiverUsesSelectedSurface||!world.KidneyUsesSelectedSurface)throw new Exception("Free organ did not restore source: "+id);
                if(closeUp)world.SetView("operative");
            }
            if(organsHidden.Count>=3)throw new Exception("No digestive organ is reachable through the opening");
            Debug.Log("DCL_FREE_ORGAN_SELF_TEST PASS stomach="+!organsHidden.Contains("stomach")+" bowel="+!organsHidden.Contains("bowel")+" liver="+!organsHidden.Contains("liver")+" kidneyPointer="+kidneyPointerTested+" contact=true source-restored=true records-unchanged=true gpu=false");
            if(!world.FreeOrganFixturePoint("liver",out var kidneyStart))throw new Exception("No liver contact for isolated kidney fixture");world.SetSurfaceFinishing(world.SmoothSurface);
            var kidneyPosition=world.PlaceKidneyForPointerTest(kidneyStart,out var kidneyDestination);var hiddenOrgans=new List<Renderer>();
            try
            {
                world.HideOtherOrgansForKidneyTest(hiddenOrgans);
                var kidneyEnd=kidneyStart+Vector2.right*world.StrokeTravelPixels;SelectTool(5);HandlePointer(new PointerSample(kidneyStart,true,true,false));
                if(!freeOrganGesture||!world.KidneyMotionActive)throw new Exception("Isolated kidney pointer did not bind");
                world.TickStomachMotionForTest(Time.fixedDeltaTime);if(!world.KidneyMotionActive||!world.FreeOrganBound||world.FreeOrganContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Isolated kidney lost contact while held before movement");
                HandlePointer(new PointerSample(kidneyEnd,true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);
                if(world.KidneyMeshAudit.maximum<=0||!world.KidneyOtherComponentUnchanged||world.FreeOrganContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Isolated kidney contact or opposite component failed");
                world.TickOneKidneyMotionForTest(float.NaN);if(world.KidneyMotionActive||world.FreeOrganBound||!forcepsMotionFailed)throw new Exception("Isolated kidney failure did not restore");
                HandlePointer(new PointerSample(kidneyEnd,false,false,true));HandlePointer(new PointerSample(kidneyStart,true,true,false));if(!freeOrganGesture)throw new Exception("Isolated kidney retry did not bind");
                bool firstComponent=world.KidneyFirstVertexSelected;
                SelectTool(7);if(world.FreeOrganBound||freeOrganGesture)throw new Exception("Isolated kidney cancellation failed");
                world.PlaceOppositeKidneyForPointerTest(kidneyStart,kidneyDestination);SelectTool(5);HandlePointer(new PointerSample(kidneyStart,true,true,false));
                if(!freeOrganGesture||!world.KidneyMotionActive||world.KidneyFirstVertexSelected==firstComponent)throw new Exception("Opposite kidney did not bind after switching");
                HandlePointer(new PointerSample(kidneyEnd,true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);
                if(world.KidneyMeshAudit.maximum<=0||!world.KidneyOtherComponentUnchanged)throw new Exception("Opposite kidney switch did not preserve first component");
                var kidneySave=CaptureProgress();var badKidneySave=CaptureProgress();badKidneySave.stage=-1;float kidneyBefore=world.KidneyMeshAudit.maximum;
                if(RestoreProgress(badKidneySave)||!world.KidneyMotionActive||world.KidneyMeshAudit.maximum!=kidneyBefore||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Invalid kidney restore changed active surface or record");
                if(!RestoreProgress(kidneySave)||world.KidneyMotionActive||world.FreeOrganBound||!world.KidneyUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Same-stage kidney restore retained temporary surface or changed record");
                // Re-sample the visible kidney point after the restore (it moved about 9 px through the narrow V59 + CT-fit window).
                // The restore refresh re-enables the organs hidden for this fixture; hide them again so the re-sample sees the kidney alone (H99:
                // the re-extracted CT liver covers the V59 kidney point once it is visible again).
                Refresh();world.HideOtherOrgansForKidneyTest(hiddenOrgans);SelectTool(5);if(world.FreeOrganFixturePoint("kidneys",out var restoredKidney)){kidneyStart=restoredKidney;kidneyEnd=kidneyStart+Vector2.right*world.StrokeTravelPixels;}
                HandlePointer(new PointerSample(kidneyStart,true,true,false));HandlePointer(new PointerSample(kidneyEnd,true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);
                Debug.Log("DCL_KIDNEY_RESTORE_SELF_TEST PASS movedForTest=true otherOrgansHidden=true invalidUntouched=true sameStage=true sourceRestored=true recordsUnchanged=true gpu=false");
                for(int transition=0;transition<4;transition++)
                {
                    if(transition>0){HandlePointer(new PointerSample(kidneyStart,true,true,false));HandlePointer(new PointerSample(kidneyEnd,true,false,false));world.TickStomachMotionForTest(Time.fixedDeltaTime);}
                    if(!world.KidneyMotionActive||world.KidneyMeshAudit.maximum<=0)throw new Exception("Kidney transition fixture did not deform: "+transition+" active="+world.KidneyMotionActive+" audit="+world.KidneyMeshAudit.maximum+" gesture="+freeOrganGesture+" bound="+world.FreeOrganBound+" status="+StatusMessage+" contact="+world.OrganContactStatus+" start="+kidneyStart+" again="+(world.FreeOrganFixturePoint("kidneys",out var kAgain)?kAgain.ToString():"none"));
                    world.SetStage(transition==0?7:6,completed,transition==1,transition==2,transition==3);
                    if(world.KidneyMotionActive||world.FreeOrganBound||!world.KidneyUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Kidney transition did not restore source and records: "+transition);
                    world.SetStage(StageIndex,completed,IsHome,IsComplete,ShowAnatomy);HandlePointer(new PointerSample(kidneyEnd,false,false,true));
                }
                SelectTool(7);Debug.Log("DCL_KIDNEY_TRANSITION_SELF_TEST PASS movedForTest=true otherOrgansHidden=true stage=true home=true complete=true anatomy=true sourceRestored=true recordsUnchanged=true gpu=false");
                world.SetSurfaceFinishing(world.SmoothSurface);if(!world.KidneyUsesSelectedSurface||JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Isolated kidney source or record was not restored");
                Debug.Log("DCL_KIDNEY_ISOLATED_POINTER_SELF_TEST PASS kidneyMovedForTest=true otherOrgansHidden=true contact=true oppositeFixed=true sideSwitch=true failureRetry=true cancelled=true restored=true gpu=false");
            }
            finally{world.RestoreKidneyPointerTest(kidneyPosition);foreach(var renderer in hiddenOrgans)if(renderer!=null)renderer.enabled=true;SelectTool(5);world.SetSurfaceFinishing(world.SmoothSurface);world.SetView("operative");}
            bool previousSmooth=world.SmoothSurface;world.SetSurfaceFinishing(!previousSmooth);world.WaitForOrganContactForTest();world.PrepareExplorationGesture();world.ShowToolDrag(start,end,1);
            if(!world.StomachVolumeCorrectionActive||!world.BowelVolumeCorrectionActive)throw new Exception("Alternate reference stomach or bowel correction missing");
            world.ClearGesture();world.SetSurfaceFinishing(previousSmooth);if(JsonUtility.ToJson(CaptureProgress())!=freeOrganRecord)throw new Exception("Stomach surface mode test changed records");
            start=SpleenGuideForTest(2);end=world.TargetScreenPoint(1);HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,2);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);
            var explorationSpleen=world.SpleenMeshAudit;if(!world.SpleenMotionActive||!explorationSpleen.finite||explorationSpleen.maximum<=0||CompletedActions!=2)throw new Exception("Exploration spleen drag did not deform the teaching mesh");
            world.ShowToolDrag(start,end,2);if(world.SpleenToolContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Exploration forceps tip detached from its spleen anchor");
            var spleenSave=CaptureProgress();var badSpleenSave=CaptureProgress();badSpleenSave.stage=-1;var spleenRecord=JsonUtility.ToJson(spleenSave);float spleenBefore=world.SpleenMeshAudit.maximum;
            if(RestoreProgress(badSpleenSave)||world.SpleenMeshAudit.maximum!=spleenBefore||JsonUtility.ToJson(CaptureProgress())!=spleenRecord)throw new Exception("Invalid exploration spleen restore changed active surface or record");
            if(!RestoreProgress(spleenSave)||world.SpleenMeshAudit.maximum!=0||world.SpleenMotionActive||JsonUtility.ToJson(CaptureProgress())!=spleenRecord)throw new Exception("Same-stage exploration restore retained spleen motion or changed record");
            Refresh();SelectTool(5);start=SpleenGuideForTest(2);end=world.TargetScreenPoint(1);HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,2);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);
            Debug.Log("DCL_EXPLORE_SPLEEN_RESTORE_SELF_TEST PASS invalidUntouched=true sameStage=true sourceRestored=true recordsUnchanged=true");
            world.WaitForOrganContactForTest();world.ShowToolDrag(start,end,1);world.TickExplorationMotion(Time.fixedDeltaTime);world.TickStomachMotionForTest(Time.fixedDeltaTime);
            if(world.ExplorationMotionOffset(1)<=0||!world.StomachMotionActive||!world.BowelMotionActive)throw new Exception("Related exploration tissues did not activate before spleen failure");
            world.TickSpleenMotion(float.NaN);if(world.SpleenMotionActive||world.ExplorationMotionOffset(0)!=0||world.ExplorationMotionOffset(1)!=0||world.StomachMotionActive||world.BowelMotionActive)throw new Exception("Failed exploration spleen did not restore related tissues");HandlePointer(new PointerSample(end,false,false,true));if(CompletedActions!=2||!StatusMessage.Contains("완료하지 않았습니다"))throw new Exception("Failed exploration spleen drag was counted");
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,2);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);SelectTool(7);
            for(int i=0;i<400&&world.SpleenMotionActive;i++)world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);
            if(world.SpleenMotionActive||CompletedActions!=2||world.SpleenMeshAudit.maximum>=explorationSpleen.maximum)throw new Exception("Cancelled exploration spleen drag did not recover");
            SelectTool(5);var spleenGuide=world.StepGuidePath(out _,out _);if(spleenGuide.Length<2)throw new Exception("Exploration spleen guide is missing");start=spleenGuide[0];end=spleenGuide[1];
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,2);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);HandlePointer(new PointerSample(end,false,false,true));
            for(int i=0;i<400&&world.SpleenReleasePending;i++)world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);
            if(CompletedActions!=3)throw new Exception("Successful exploration spleen drag did not complete its action: status="+StatusMessage+" target="+forcepsGesture+" start="+start+" end="+end+" valid="+world.CanReleaseForceps(end,2)+" distance="+Vector2.Distance(start,end)+" required="+world.StrokeTravelPixels);
            Debug.Log("DCL_EXPLORE_SPLEEN_SELF_TEST PASS drag=true failed-drag-not-counted=true retry=true cancel-recovery=true completed=true");
            AdvanceSelfTest();SelectTool(5);if(!world.AuditSpleenGuide(0))throw new Exception("Spleen guide does not reach a selectable surface: 0");start=world.TargetScreenPoint(0);end=world.SupportScreenPoint;
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,false,false,true));
            for(int i=0;i<400&&CompletedActions==0;i++)world.TickSpleenMotion(Time.fixedDeltaTime);
            if(CompletedActions!=1)throw new Exception("Exposure drag rejected: status="+StatusMessage+" start="+start+" end="+end+" travel="+Vector2.Distance(start,end)+" required="+world.StrokeTravelPixels+" release="+world.CanReleaseForceps(end,0));
            if(!world.AuditSpleenGuide(1))throw new Exception("Spleen guide does not reach a selectable surface: 1");
            Debug.Log("DCL_SPLEEN_TRIANGLE_GUIDE_SELF_TEST PASS stage6=true stage7=true supported=true invalid-pointer-rejected=true gpu=false");
            // Here, with the drapes laid and the pad in use: after a restart the drapes are folded and nothing lies under the pad.
            {float padMargin=world.SupportPadDrapeMargin;if(!(padMargin>0))throw new Exception($"Drape shows through the support pad (margin {padMargin*1000:F2} mm)");}
            RunReviewWindowSelfTest();RunStartPageSelfTest();RunUltrasoundRestSelfTest();RunSurgeonSupportSelfTest();RunVascularPointerSelfTest();RunExposureSelfTest();RunHilarDissectionSelfTest();RunAnyVesselSelfTest();RunEarlyCutSelfTest();RunExamStopSelfTest();RunExamClosureSelfTest();RunLigatureSelfTest();RunContinuousHilarSelfTest();RunTissueResponseSelfTest();RunDivisionSelfTest();RunInputTraceSelfTest();
            Restart();
            RunSkinPullPointerSelfTest();
            RunQuitSaveSelfTest();
            {var extent=world.Interaction.PrepExtent;float hair=SurgeryProfile.Load().Get("sweep.hair_contact_ratio","ratio");foreach(var point in world.Interaction.Prep[0].Points)if(SurgeryWorld.OutsideClipped(new Vector3(point.x,0,point.y),extent,hair))throw new Exception("Guided prep spiral reads as hair contact");
             if(!SurgeryWorld.OutsideClipped(new Vector3(extent.x*1.3f,0,0),extent,hair)||QuarterDrapePulledInward(0,new Vector3(-0.1f,0,0))||!QuarterDrapePulledInward(1,new Vector3(-0.1f,0,0))||!QuarterDrapePulledInward(0,new Vector3(0.1f,0,0))||!QuarterDrapePulledInward(2,new Vector3(0,0,-0.1f))||!QuarterDrapePulledInward(3,new Vector3(0,0,0.1f)))throw new Exception("Technique warning geometry wrong");
             var bites=new[]{new FreeSutureBite{entry=new Vector3(0,0,0)},new FreeSutureBite{entry=new Vector3(0,0,0.004f)},new FreeSutureBite{entry=new Vector3(0,0,0.02f)}};
             if(!SkinBiteTooClose(bites,1,0.01f)||SkinBiteTooClose(bites,2,0.01f))throw new Exception("Skin bite spacing warning wrong");
             Debug.Log("DCL_TECHNIQUE_WARNING_SELF_TEST PASS hair=true drape=true bite=true blocking=hair-sponge-only");}
            {float spongeMargin=world.SpongeSkinMargin();if(!(spongeMargin>0))throw new Exception($"Skin shows through a wound sponge (margin {spongeMargin*1000:F2} mm)");}
            if(world.LigamentNonFiniteSeen)throw new Exception("Gastrosplenic ligament mesh had non-finite vertices");
            RunHemostasisSelfTest();
            SurgeryWorld.CheckFatForTest=false;if(world.PlainFatKeptForTest==0||world.FinishedFatKeptForTest==0||world.FatRunsKeptForTest==0)throw new Exception("The fat sheet was never kept");
            Debug.Log("DCL_KEPT_FAT_SELF_TEST PASS plain-kept="+world.PlainFatKeptForTest+" finished-kept="+world.FinishedFatKeptForTest+" runs-kept="+world.FatRunsKeptForTest+" compared="+world.FatChecksForTest+" every-kept-sheet-equals-fresh=true");
            if(world.RetractorSightsForTest==0)throw new Exception("No target was pressed with the retractor in place");Debug.Log("DCL_RETRACTOR_SELF_TEST PASS targets-pressed="+world.RetractorSightsForTest+" hidden=0");
            Debug.Log("DCL_SELF_TEST PASS stages="+StageCount+" actions="+total+" guards=assisted-advance,tool,hemostasis-carried,hemostasis-forced,hemostasis-escalation,hemostasis-save,ground-plate-migration,duplicate,back-preserve,restart,save-restore,corrupt-save,suture-pair,anatomy-all-stages,preclipped-skip,legacy-save-skip,swab-pointer,prep-agent,prep-centre-out,prep-line-first,prep-hair-sponge-discard,prep-inward-record,completed-no-pan,forceps-pointer,cancel-tool-change,side-view,drape-support,connected-pedicle,support-restore");
        }
        void RunQuitSaveSelfTest()
        {
            if(!selfTesting||!isolatedRun||string.IsNullOrEmpty(resumeTestPath))throw new Exception("Quit save fixture requires isolated test path");
            if(!ShouldSaveOnQuit(false,false,false,false)||ShouldSaveOnQuit(true,false,false,false)||ShouldSaveOnQuit(false,true,false,false)||ShouldSaveOnQuit(false,false,true,false)||ShouldSaveOnQuit(false,false,false,true))throw new Exception("Quit save mode guard failed");
            foreach(int target in new[]{3,5})
            {
                Restart();Begin(true);while(StageIndex<target)AdvanceSelfTest();SelectTool(ExpectedTool);bool prep=target==3;
                var path=prep?world.Interaction.Prep[0]:world.Interaction.Incision[0];var start=world.SweepScreenPoint(prep,0);var middle=world.SweepScreenPoint(prep,path.Points.Length/2);
                HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(middle,true,false,false));int count=path.Count;
                if(count<=0||count>=path.Points.Length||CompletedActions!=0)throw new Exception("Quit partial sweep fixture failed: "+target);
                const string sentinel="isolated home save sentinel";File.WriteAllText(resumeTestPath,sentinel);isolatedSaveFixture=resumeTestPath;
                try
                {
                    ToggleHome();if(!IsHome)throw new Exception("Home fixture did not enter home");var homeSave=JsonUtility.FromJson<SavedPractice>(File.ReadAllText(resumeTestPath));
                    if(homeSave.stage!=target||(prep?homeSave.prep[0].covered.Length:homeSave.incision[0].covered.Length)!=count)throw new Exception("Home did not save partial sweep: "+target);
                    File.WriteAllText(resumeTestPath,sentinel);ToggleHome();if(IsHome||File.ReadAllText(resumeTestPath)!=sentinel)throw new Exception("Returning from home overwrote saved fixture");
                    var invalidHome=CaptureProgress();invalidHome.stage=-1;string current=JsonUtility.ToJson(CaptureProgress());if(RestoreProgress(invalidHome)||JsonUtility.ToJson(CaptureProgress())!=current)throw new Exception("Invalid home restore changed state");
                    if(!RestoreProgress(homeSave)||(prep?world.Interaction.Prep[0].Count:world.Interaction.Incision[0].Count)!=count)throw new Exception("Home partial save did not restore");Refresh();
                    previewMode=true;ToggleHome();if(File.ReadAllText(resumeTestPath)!=sentinel)throw new Exception("Preview home overwrote saved fixture");ToggleHome();previewMode=false;
                }
                finally{isolatedSaveFixture=null;previewMode=false;}
                SelectTool(ExpectedTool);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(middle,true,false,false));
                SaveQuitProgress(resumeTestPath);var stored=JsonUtility.FromJson<SavedPractice>(File.ReadAllText(resumeTestPath));
                if(!RestoreProgress(stored)||(prep?world.Interaction.Prep[0].Count:world.Interaction.Incision[0].Count)!=count||CompletedActions!=0)throw new Exception("Quit did not preserve partial sweep: "+target);
            }
            Restart();Begin(true);while(StageIndex<4)AdvanceSelfTest();BeginPreparedDrape();var drapeStart=world.TargetScreenPoint(0);var drapeEnd=world.DrapeEndScreenPoint(0);
            HandlePointer(new PointerSample(drapeStart,true,true,false));HandlePointer(new PointerSample(drapeEnd,true,false,false));if(drapeGesture<0||world.Interaction.Drapes[0]<1)throw new Exception("Quit drape fixture failed");
            SaveQuitProgress(resumeTestPath);var cloth=JsonUtility.FromJson<SavedPractice>(File.ReadAllText(resumeTestPath));if(cloth.drapes[0]!=0||!RestoreProgress(cloth)||CompletedActions!=0)throw new Exception("Quit credited unfinished drape");
            Restart();Begin(true);while(StageIndex<11)AdvanceSelfTest();SelectTool(ExpectedTool);var guide=world.StepGuidePath(out _,out _);string sutureBefore=JsonUtility.ToJson(CaptureProgress());
            if(guide.Length==0||!BeginSuture(guide[0]))throw new Exception("Quit suture fixture did not begin");if(guide.Length>1)world.ShowGesture(guide[guide.Length-1],0);
            SaveQuitProgress(resumeTestPath);var suture=JsonUtility.FromJson<SavedPractice>(File.ReadAllText(resumeTestPath));if(!RestoreProgress(suture)||JsonUtility.ToJson(CaptureProgress())!=sutureBefore)throw new Exception("Quit credited unfinished suture");
            string original=File.ReadAllText(resumeTestPath),temporary=resumeTestPath+".tmp";Directory.CreateDirectory(temporary);bool failed=false;
            try{SaveQuitProgress(resumeTestPath);}catch(Exception){failed=true;}finally{Directory.Delete(temporary);}
            if(!failed||File.ReadAllText(resumeTestPath)!=original)throw new Exception("Quit save failure changed prior snapshot");
            Restart();Debug.Log("DCL_QUIT_SAVE_SELF_TEST PASS partialPrep=true partialIncision=true homeEntrySaved=true homeReturnUntouched=true invalidRestoreUntouched=true unfinishedDrape=true unfinishedSuture=true homePreviewTestsGuarded=true failurePreservesSnapshot=true isolatedPath=true OSQuit=false");
        }
        internal static bool IsTissueAuditStage(int stage,bool skin)=>skin?stage>=5&&stage<=9||stage>=11&&stage<=13:stage==6||stage==7;
        void RunSaveFaultSelfTest()
        {
            Begin(true);while(StageIndex<13)AdvanceSelfTest();WriteProgress(resumeTestPath);
            string Hash(){using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(resumeTestPath)));}
            int faultNotifications=0;Changed+=()=>{if(renderSaveLocked)faultNotifications++;};
            void Fault(string label,Action action,int failAt=1,string failStage=null)
            {
                string snapshot=File.ReadAllText(resumeTestPath);string hash=Hash();var visual=world.SaveFaultVisualForTest();int attempts=0,notified=faultNotifications;bool rejected=false;
                if(failStage==null)world.RenderFaultProbe=()=>{if(++attempts==failAt){world.RenderFaultProbe=null;throw new InvalidOperationException("injected render failure "+label);}};
                else world.RenderStageProbe=stage=>{if(stage==failStage){world.RenderStageProbe=null;throw new InvalidOperationException("injected partial render failure "+label);}};
                try{action();}catch(InvalidOperationException){rejected=true;}finally{world.RenderFaultProbe=null;world.RenderStageProbe=null;}
                if(!rejected||!renderSaveLocked||faultNotifications<=notified||File.ReadAllText(resumeTestPath)!=snapshot)throw new Exception(label+" did not preserve the saved snapshot or notify");
                world.RefreshInteraction();if(!renderSaveLocked)throw new Exception(label+" automatic render unlocked saving");
                OnApplicationFocus(false);SaveQuitProgress(resumeTestPath);string afterHash=Hash();if(File.ReadAllText(resumeTestPath)!=snapshot||afterHash!=hash)throw new Exception(label+" focus/quit overwrote snapshot");
                if(TryAction(0,ExpectedTool))throw new Exception(label+" accepted action while locked");
                Resume();if(renderSaveLocked||File.ReadAllText(resumeTestPath)!=snapshot)throw new Exception(label+" explicit restore failed");
                if(failStage!=null){var restored=world.SaveFaultVisualForTest();if(restored.mode!=visual.mode||restored.meshes.Count!=visual.meshes.Count||restored.pixels.Length!=visual.pixels.Length)throw new Exception(label+" restored visual shape differs");
                for(int i=0;i<visual.meshes.Count;i++){if(restored.meshes[i].Length!=visual.meshes[i].Length)throw new Exception(label+" restored mesh size differs");for(int j=0;j<visual.meshes[i].Length;j++)if(!restored.meshes[i][j].Equals(visual.meshes[i][j]))throw new Exception(label+" restored mesh differs");}
                for(int i=0;i<visual.pixels.Length;i++)if(!restored.pixels[i].Equals(visual.pixels[i]))throw new Exception(label+" restored texture differs");}
            }
            Fault("try-action",()=>TryAction(0,ExpectedTool));
            Fault("after-skin",()=>TryAction(0,ExpectedTool),failStage:"after-skin");
            Fault("after-texture",()=>TryAction(0,ExpectedTool),failStage:"after-texture");
            Fault("advance",()=>Advance(),2);
            Fault("home",()=>ToggleHome(),2);
            SelectTool(ExpectedTool);var guide=world.StepGuidePath(out _,out _);if(!BeginSuture(guide[0]))throw new Exception("Finish fixture did not start");if(guide.Length>1)world.ShowGesture(guide[guide.Length-1],0);WriteProgress(resumeTestPath);
            Fault("finish-suture",()=>FinishSuture(guide[guide.Length-1]));
            Fault("resume",()=>Resume());
            string previous=File.ReadAllText(resumeTestPath);world.RenderFaultProbe=()=>{world.RenderFaultProbe=null;throw new InvalidOperationException("injected restart");};
            try{Restart();throw new Exception("Restart unexpectedly succeeded");}catch(InvalidOperationException){}finally{world.RenderFaultProbe=null;}
            if(!renderSaveLocked||File.ReadAllText(resumeTestPath)!=previous)throw new Exception("Failed reset changed saved snapshot");
            Restart();if(renderSaveLocked||!IsHome||File.ReadAllText(resumeTestPath)!=previous)throw new Exception("Successful explicit reset did not unlock safely");
            Begin(true);if(renderSaveLocked||IsHome)throw new Exception("New session did not start after reset");
            var ui=GetComponent<SurgeryUI>();if(ui==null)throw new Exception("Missing recovery UI");ui.BindFaultUiForTest(this);string safeHash=Hash();
            MarkRenderFault();if(!ui.FaultOverlayForTest)throw new Exception("Fault recovery overlay is not accessible");
            world.RenderFaultProbe=()=>throw new InvalidOperationException("persistent restore fault");ui.RestoreFromFaultForTest();world.RenderFaultProbe=null;
            if(!renderSaveLocked||!ui.FaultOverlayForTest||Hash()!=safeHash)throw new Exception("Repeated restore failure lost overlay or snapshot");
            ui.RestoreFromFaultForTest();if(renderSaveLocked||!ui.FaultHiddenForTest||Hash()!=safeHash)throw new Exception("Recovery UI restore failed");
            MarkRenderFault();world.RenderFaultProbe=()=>throw new InvalidOperationException("persistent reset fault");ui.ResetFromFaultForTest();world.RenderFaultProbe=null;
            if(!renderSaveLocked||!ui.FaultOverlayForTest||Hash()!=safeHash)throw new Exception("Repeated reset failure lost overlay or snapshot");
            ui.ResetFromFaultForTest();if(renderSaveLocked||!ui.FaultHiddenForTest||!IsHome||Hash()!=safeHash)throw new Exception("Recovery UI reset failed");
            Debug.Log("DCL_SAVE_RENDER_FAULT_SELF_TEST PASS tryAction=true advance=true finishSuture=true resume=true failedReset=true explicitReset=true home=true focus=true quit=true sha256=true afterSkin=true afterTexture=true restoredCpuMeshes=true restoredCpuPixels=true faultNotified=true overlayCallbacks=true repeatedFailure=true autoRenderLocked=true isolated=true memoryAtomic=false gpu=false OSQuit=false");
        }
        void RunSkinCutawaySelectionSelfTest()
        {
            var profile=SurgeryProfile.Load();float half=profile.Get("cut.half_length","m"),width=profile.Get("cut.half_width","m"),field=half/2;
            var limits=new Vector4(profile.Get("cut.anatomy_y","m"),profile.Get("cut.surface_y","m"),width,half);float opening=profile.Get("closure.skin_initial","ratio");
            var incision=new Texture2D(1,2,TextureFormat.RGBAFloat,false,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            var closure=new Texture2D(1,2,TextureFormat.RGBAFloat,false,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            var moved=new Texture2D(1,2,TextureFormat.RGBAFloat,false,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
            try
            {
                void Fill(Texture2D tex,Color color){tex.SetPixel(0,0,color);tex.SetPixel(0,1,color);tex.Apply(false);}
                var range=new Vector4(-half,half,2,0);float edge=width*opening;var centre=new Vector3(0,limits.y+half,field);
                bool Clip(Vector3 p,float open,bool moving)=>SurgeryWorld.SkinPointClipped(p,field,open,limits,incision,closure,moved,range,moving);
                Fill(incision,Color.white);Fill(closure,Color.white);Fill(moved,new Color(-edge,edge,0,1));
                void Check(bool actual,bool expected,string label){if(actual!=expected)throw new Exception("Skin cutaway selection "+label+" expected="+expected+" actual="+actual+" edge="+edge.ToString("R"));}
                // The end probe sits a millionth past cut.half_length: (field+half)-field can round just inside the ellipse for some fitted half lengths (Pharaoh 0.1389 m, issue #178).
                Check(Clip(centre,0,false),false,"opening-zero");Check(Clip(centre,opening,false),true,"analytic-centre");
                Check(Clip(new Vector3(-edge,centre.y,field),opening,false),false,"analytic-left-edge");Check(Clip(new Vector3(edge,centre.y,field),opening,false),false,"analytic-right-edge");
                Check(Clip(new Vector3(0,limits.y,field),opening,false),false,"surface-height");Check(Clip(new Vector3(0,centre.y,field+half*(1+1e-6f)),opening,false),false,"analytic-end");
                Fill(incision,Color.black);if(Clip(centre,opening,false))throw new Exception("Uncut skin was rejected");Fill(incision,Color.white);
                Fill(closure,Color.black);if(Clip(centre,opening,false))throw new Exception("Closed skin was rejected");Fill(closure,Color.white);
                if(!Clip(centre,opening,true)||Clip(new Vector3(-edge,centre.y,field),opening,true)||Clip(new Vector3(edge,centre.y,field),opening,true)||Clip(new Vector3(0,centre.y,field+half*2),opening,true))throw new Exception("Moved skin cutaway selection mismatch");
                if(!SurgeryWorld.SkinPointClipped(new Vector3(float.NaN,centre.y,field),field,opening,limits,incision,closure,moved,range,false)||!SurgeryWorld.SkinPointClipped(centre,field,opening,limits,null,closure,moved,range,false))throw new Exception("Invalid skin selection input was accepted");
                Fill(moved,new Color(float.NaN,edge,0,1));if(!Clip(centre,opening,true))throw new Exception("Invalid moved skin mask was accepted");
                var gradient=new Texture2D(1,4,TextureFormat.RGBAFloat,false,true){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
                try
                {
                    gradient.SetPixels(new[]{Color.black,Color.black,Color.white,Color.white});gradient.Apply(false);
                    foreach(var sample in new[]{(0f,0f),(0.375f,0f),(0.5f,0.5f),(0.625f,1f),(1f,1f)})
                        if(!Mathf.Approximately(SurgeryWorld.SampleShaderMask(gradient,sample.Item1),sample.Item2))throw new Exception("Shader mask CPU sample mismatch uv="+sample.Item1);
                    Fill(closure,Color.white);float y=centre.y;var a=new Vector3(0,y,field-half*0.25f);var b=new Vector3(0,y,field);var c=new Vector3(0,y,field+half*0.25f);
                    bool GradClip(Vector3 p)=>SurgeryWorld.SkinPointClipped(p,field,opening,limits,gradient,closure,moved,range,false);
                    Check(GradClip(a),false,"gradient-uncut");Check(GradClip(b),true,"gradient-half");Check(GradClip(c),true,"gradient-cut");
                    Check(GradClip(new Vector3(edge*0.7f,y,field)),false,"gradient-half-width");
                }
                finally{Destroy(gradient);}
                Debug.Log("DCL_SKIN_CUTAWAY_SELECTION_SELF_TEST PASS uncut=true closed=true analytic=true moved=true edges=true invalid=true gpu=false");
            }
            finally{Destroy(incision);Destroy(closure);Destroy(moved);}
        }
        void RunExplorationRaySelfTest()
        {
            var host=new GameObject("Exploration ray fixture");var filter=host.AddComponent<MeshFilter>();var mesh=new Mesh();filter.sharedMesh=mesh;
            try
            {
                mesh.vertices=new[]{new Vector3(-1,-1,1),new Vector3(1,-1,1),new Vector3(0,1,1)};mesh.triangles=new[]{0,1,2};
                if(!SurgeryWorld.TrySurfaceRay(filter,new Ray(Vector3.zero,Vector3.forward),out var point,out int triangle,out var weights)||triangle!=0||Vector3.Distance(point,Vector3.forward)>SurgeryProfile.Load().Get("needle.float_tolerance","m")||Mathf.Abs(weights.x+weights.y+weights.z-1)>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Exploration triangle ray fixture failed");
                if(!SurgeryWorld.SurfaceBefore(filter,new Ray(Vector3.zero,Vector3.forward),2)||SurgeryWorld.SurfaceBefore(filter,new Ray(Vector3.zero,Vector3.forward),1)||SurgeryWorld.TrySurfaceRay(filter,new Ray(Vector3.zero,Vector3.forward),out _,out _,out _,_=>false))throw new Exception("Occluded or clipped surface ray was accepted");
                if(SurgeryWorld.TrySurfaceRay(filter,new Ray(Vector3.zero,Vector3.left),out _,out _,out _))throw new Exception("Exploration ray accepted a missed triangle");
                var renderer=host.AddComponent<MeshRenderer>();host.transform.position=new Vector3(2,1,3);host.transform.rotation=Quaternion.Euler(12,23,7);host.transform.localScale=new Vector3(2,1,3);
                mesh.vertices=new[]{new Vector3(-1,-1,1),new Vector3(1,-1,1),new Vector3(0,1,1),new Vector3(0,0,-1)};mesh.RecalculateBounds();
                void CompareBoundsRay(Vector3 from,Vector3 direction,bool expected)
                {
                    var ray=new Ray(host.transform.TransformPoint(from),host.transform.TransformDirection(direction));
                    foreach(bool front in new[]{false,true})
                    {
                        renderer.enabled=false;bool baseline=SurgeryWorld.TrySurfaceRay(filter,ray,out var before,out int faceBefore,out var weightBefore,null,front);
                        renderer.enabled=true;bool guarded=SurgeryWorld.TrySurfaceRay(filter,ray,out var after,out int faceAfter,out var weightAfter,null,front);
                        if(baseline!=guarded||baseline&&(faceBefore!=faceAfter||before!=after||weightBefore!=weightAfter))throw new Exception("Bounds ray changed triangle result");
                        if(!front&&baseline!=expected)throw new Exception("Bounds ray fixture did not exercise expected hit");
                    }
                }
                CompareBoundsRay(Vector3.zero,Vector3.forward,true);CompareBoundsRay(new Vector3(3,0,0),Vector3.forward,false);
                renderer.bounds=new Bounds(host.transform.TransformPoint(new Vector3(10,10,10)),Vector3.one);CompareBoundsRay(Vector3.zero,Vector3.forward,true);renderer.ResetBounds();
                mesh.vertices=new[]{new Vector3(-1,-1,2),new Vector3(1,-1,2),new Vector3(0,1,2),new Vector3(0,0,-1)};mesh.RecalculateBounds();CompareBoundsRay(Vector3.zero,Vector3.forward,true);
                host.transform.position=Vector3.zero;host.transform.rotation=Quaternion.identity;host.transform.localScale=Vector3.one;renderer.enabled=false;
                // The kernel gives the managed result bit for bit, on the patient's own meshes too; a mesh of the scene that it cannot read is not skipped silently.
                int compared=0,crossed=0;var random=new System.Random(6);
                foreach(var f in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
                {
                    if(f.sharedMesh==null||!f.sharedMesh.isReadable||f.sharedMesh.vertexCount==0||f.sharedMesh.triangles.Length==0)continue;var box=f.sharedMesh.bounds;
                    for(int n=0;n<12;n++)
                    {
                        Vector3 Inside(float size)=>f.transform.TransformPoint(box.center+Vector3.Scale(box.extents*size,new Vector3((float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1)));
                        var from=Inside(3);var ray=new Ray(from,Inside(1)-from);bool front=n%2==1;Func<Vector3,bool> half=n%3==0?p=>Mathf.Sin(p.x*900)>0:(Func<Vector3,bool>)null;
                        bool drawn=f.TryGetComponent<MeshRenderer>(out var r)&&r.enabled;if(drawn)r.enabled=false; // the box test before the kernel is compared above
                        bool a=SurgeryWorld.TrySurfaceRay(f,ray,out var pa,out int ta,out var wa,half,front),b=SurgeryWorld.TrySurfaceRayManaged(f,ray,out var pb,out int tb,out var wb,half,front);if(drawn)r.enabled=true;
                        if(a!=b||ta!=tb||pa!=pb||!wa.Equals(wb))throw new Exception("Ray kernel differs from the managed ray on "+f.name+": "+a+"/"+b+" triangle "+ta+"/"+tb+" point "+pa.ToString("R")+"/"+pb.ToString("R")+" weights "+wa.ToString("R")+"/"+wb.ToString("R"));
                        compared++;if(a)crossed++;
                    }
                }
                if(compared==0||crossed==0)throw new Exception("Ray kernel was compared with nothing: rays="+compared+" hits="+crossed);
                Debug.Log("DCL_RAY_KERNEL_SELF_TEST PASS rays="+compared+" hits="+crossed);
                mesh.vertices=new[]{Vector3.forward,Vector3.forward,Vector3.forward};if(SurgeryWorld.TrySurfaceRay(filter,new Ray(Vector3.zero,Vector3.forward),out _,out _,out _))throw new Exception("Exploration ray accepted a degenerate triangle");
                var screen=new Vector3(Screen.width/2f,Screen.height/2f,1);
                if(!SurgeryWorld.ExplorationScreenUsable(screen,Screen.width,Screen.height,false)||SurgeryWorld.ExplorationScreenUsable(screen,Screen.width,Screen.height,true)||SurgeryWorld.ExplorationScreenUsable(new Vector3(Screen.width+1,screen.y,1),Screen.width,Screen.height,false)||SurgeryWorld.ExplorationScreenUsable(new Vector3(float.NaN,screen.y,1),Screen.width,Screen.height,false)||SurgeryWorld.ExplorationScreenUsable(Vector3.forward,0,Screen.height,false))throw new Exception("Exploration cached guide screen guard failed");
                var window=new Vector4(1,1,0,0);if(!SurgeryWorld.SpleenWindowDisjoint(new Bounds(new Vector3(3,0,0),Vector3.one),0,window)||SurgeryWorld.SpleenWindowDisjoint(new Bounds(Vector3.zero,Vector3.one*2),0,window)||SurgeryWorld.SpleenWindowDisjoint(new Bounds(new Vector3(0,0,2),Vector3.one*2),0,window)||SurgeryWorld.SpleenWindowDisjoint(new Bounds(Vector3.zero,Vector3.one),0,new Vector4(float.NaN,1,0,0)))throw new Exception("Spleen window cull rejected an intersecting or unknown bound");
                Debug.Log("DCL_EXPLORATION_RAY_SELF_TEST PASS hit=true barycentric=true miss=true degenerate=true transformedBounds=true movedBounds=true insideBounds=true customRendererBounds=true gpu=false");
            }
            finally{Destroy(host);Destroy(mesh);}
        }
        void RunSkinPullPointerSelfTest()
        {
            RunSkinCutawaySelectionSelfTest();
            for(int stage=0;stage<Steps.Length;stage++)if(IsTissueAuditStage(stage,true)!=(stage>=5&&stage<=9||stage>=11&&stage<=13)||IsTissueAuditStage(stage,false)!=(stage==6||stage==7))throw new Exception("Tissue audit stage selection mismatch");
            // A one-piece skin (golden after #244, Pharaoh) has no duplicate mesh to link; assert that instead of skipping, so a split skin
            // whose copies stopped linking fails here rather than reading as "no matching surface" (POSTF13 F1).
            void CheckSingleSkinSurface(string name)
            {
                if(world.LinkedSkinPullCount!=1||world.SkinPullMatchingCount!=1)throw new Exception(name+" split skin copies not linked: linked="+world.LinkedSkinPullCount+" matching="+world.SkinPullMatchingCount);
                Debug.Log(name+" PASS linked=1 single-surface=true gpu=false");
            }
            void CheckSkinViews(int stage)
            {
                foreach(var view in new[]{"overview","operative","detail"})
                {world.SetView(view);var point=world.SkinPullTestScreenPoint;float error=world.SkinPointerScreenError(point);if(error>SurgeryProfile.Load().Get("camera.axis_tolerance","px"))throw new Exception("Skin contact projection failed stage="+stage+" view="+view+" error="+error);}
                world.SetView("operative");
            }
            Restart();Begin(true);while(StageIndex<5)AdvanceSelfTest();SelectTool(4);
            int incisionLength=world.Interaction.Incision[0].Points.Length;var incisionStart=world.SweepScreenPoint(false,0);var incisionMiddle=world.SweepScreenPoint(false,incisionLength/2);
            HandlePointer(new PointerSample(incisionStart,true,true,false));HandlePointer(new PointerSample(incisionMiddle,true,false,false));HandlePointer(new PointerSample(incisionMiddle,false,false,true));
            int partialIncision=world.Interaction.Incision[0].Count;if(partialIncision<=0||partialIncision>=incisionLength||CompletedActions!=0)throw new Exception("Partial incision fixture failed");
            SelectTool(5);if(!world.TryExplorationSkinTestScreen(out var accessSkin))throw new Exception("No selectable incision skin sample");world.AuditSkinDrape(accessSkin);string partialRecord=JsonUtility.ToJson(CaptureProgress());
            HandlePointer(new PointerSample(accessSkin,true,true,false));var accessEnd=accessSkin+Vector2.up*world.StrokeTravelPixels;HandlePointer(new PointerSample(accessEnd,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            if(!skinPullGesture||world.SkinPullMeshAudit.maximum<=0||world.SkinToolContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m")||world.Interaction.Incision[0].Count!=partialIncision||JsonUtility.ToJson(CaptureProgress())!=partialRecord)throw new Exception("Incision skin pull changed partial incision or lost contact: gesture="+skinPullGesture+" displacement="+world.SkinPullMeshAudit.maximum+" contactError="+world.SkinToolContactError+" incision="+world.Interaction.Incision[0].Count+"/"+partialIncision+" recordUnchanged="+(JsonUtility.ToJson(CaptureProgress())==partialRecord)+" status="+StatusMessage);
            if(world.LinkedSkinPullCount>1){if(!world.LinkedSkinPullVerticesMatch())throw new Exception("CT split skin meshes diverged during pull");Debug.Log("DCL_CT_SHARED_SKIN_PULL_SELF_TEST PASS linked="+world.LinkedSkinPullCount+" gpu=false");}else CheckSingleSkinSurface("DCL_CT_SHARED_SKIN_PULL_SELF_TEST");
            if(!world.FreshPatientProjectionMatches()||world.WoundSurfaceMaxError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Partial incision wound detached from moved skin: projection="+world.FreshPatientProjectionMatches()+" woundError="+world.WoundSurfaceMaxError.ToString("R"));
            float accessBoundary=world.MovedWoundBoundaryError;if(!float.IsFinite(accessBoundary)||accessBoundary>SurgeryProfile.Load().Get("projection.bin_size","m"))throw new Exception("Partial incision mask did not follow moved skin");
            HandlePointer(new PointerSample(accessEnd,false,false,true));for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
            if(world.SkinPullActive||world.Interaction.Incision[0].Count!=partialIncision||JsonUtility.ToJson(CaptureProgress())!=partialRecord)throw new Exception("Incision skin release changed partial record");
            HandlePointer(new PointerSample(accessSkin,true,true,false));HandlePointer(new PointerSample(accessEnd,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            var incisionSave=CaptureProgress();var badIncisionSave=CaptureProgress();badIncisionSave.stage=-1;float incisionBefore=world.SkinPullMeshAudit.maximum;
            if(incisionBefore<=0||RestoreProgress(badIncisionSave)||!world.SkinPullActive||world.SkinPullMeshAudit.maximum!=incisionBefore||JsonUtility.ToJson(CaptureProgress())!=partialRecord)throw new Exception("Invalid incision restore changed active skin or record");
            if(!RestoreProgress(incisionSave)||world.SkinPullActive||world.SkinPullAuditValid||world.Interaction.Incision[0].Count!=partialIncision||JsonUtility.ToJson(CaptureProgress())!=partialRecord)throw new Exception("Incision restore changed skin or partial record");
            Refresh();SelectTool(4);HandlePointer(new PointerSample(incisionMiddle,true,true,false));var stoppedIncisionEnd=world.SweepScreenPoint(false,incisionLength-1);HandlePointer(new PointerSample(stoppedIncisionEnd,true,false,false));HandlePointer(new PointerSample(stoppedIncisionEnd,false,false,true));
            if(CompletedActions!=1||!RestoreProgress(incisionSave)||JsonUtility.ToJson(CaptureProgress())!=partialRecord)throw new Exception("Settled scalpel resume or fixture restore failed");
            Refresh();SelectTool(5);HandlePointer(new PointerSample(accessSkin,true,true,false));HandlePointer(new PointerSample(accessEnd,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            if(!skinPullGesture||world.SkinPullMeshAudit.maximum<=0)throw new Exception("Immediate scalpel fixture did not pull skin");
            HandlePointer(new PointerSample(accessEnd,false,false,true));if(!world.SkinPullActive)throw new Exception("Immediate scalpel fixture lost recovering skin");
            SelectTool(4);if(!world.SkinPullActive||world.Interaction.Incision[0].Count!=partialIncision)throw new Exception("Tool switch changed recovering skin or incision");
            HandlePointer(new PointerSample(incisionMiddle,true,true,false));world.TickSkinPull(Time.fixedDeltaTime);
            if(world.WoundSurfaceMaxError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Recovering skin detached wound during scalpel use: woundError="+world.WoundSurfaceMaxError.ToString("R"));
            var incisionEnd=world.SweepScreenPoint(false,incisionLength-1);HandlePointer(new PointerSample(incisionEnd,true,false,false));HandlePointer(new PointerSample(incisionEnd,false,false,true));
            if(CompletedActions!=1)throw new Exception("Scalpel could not resume after skin pull and restore");
            Debug.Log("DCL_INCISION_SKIN_PULL_SELF_TEST PASS partialIncision=true drapeBlock=true woundMask=true invalidRestoreUntouched=true validRestore=true scalpelResumeSettled=true scalpelResumeDuringRecovery=true recordsUnchanged=true gpu=false");
            AdvanceSelfTest();
            for(int stage=6;stage<=9;stage++)
            {
                SelectTool(5);if(!world.TryExplorationSkinTestScreen(out var origin))throw new Exception("No selectable exploration skin sample stage "+stage);var saved=JsonUtility.ToJson(CaptureProgress());world.AuditSkinDrape(origin);if(stage==7)world.AuditSkinSupportPad(origin);
                HandlePointer(new PointerSample(origin,true,true,false));if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Exploration skin pull did not bind visible skin stage "+stage);
                var moved=origin+Vector2.up*world.StrokeTravelPixels;HandlePointer(new PointerSample(moved,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
                if(world.SkinPullMeshAudit.maximum<=0||world.SkinToolContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m")||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Exploration skin contact or records failed stage "+stage);
                if(!world.FreshPatientProjectionMatches()||world.WoundSurfaceMaxError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Exploration wound did not follow skin stage "+stage+": projection="+world.FreshPatientProjectionMatches()+" woundError="+world.WoundSurfaceMaxError.ToString("R")+" "+world.WoundSurfaceWorst);
                if(stage==8||stage==9)world.CheckPedicleConnectionAudit();
                var boundary=world.MovedWoundBoundaryError;if(!float.IsFinite(boundary)||boundary>SurgeryProfile.Load().Get("projection.bin_size","m"))throw new Exception("Exploration wound mask did not follow skin stage "+stage);
                HandlePointer(new PointerSample(moved,false,false,true));for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
                if(world.SkinPullActive||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Exploration skin did not recover stage "+stage);
                HandlePointer(new PointerSample(origin,true,true,false));HandlePointer(new PointerSample(moved,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
                var valid=CaptureProgress();var invalid=CaptureProgress();invalid.stage=-1;float explorationBefore=world.SkinPullMeshAudit.maximum;
                if(explorationBefore<=0||RestoreProgress(invalid)||!world.SkinPullActive||world.SkinPullMeshAudit.maximum!=explorationBefore||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Invalid exploration skin restore changed active state stage "+stage);
                if(!RestoreProgress(valid)||world.SkinPullActive||world.SkinPullAuditValid||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Exploration skin restore leaked state stage "+stage);
                Refresh();
                if(stage==8)
                {
                    for(int action=0;action<=(int)HilarSubstep.Identify;action++){SelectTool(ExpectedTool);if(!TryAction(action,ExpectedTool))throw new Exception("Vascular priority fixture did not advance");}SelectTool(5);int beforeActions=CompletedActions;
                    var vascular=world.TargetScreenPoint(beforeActions);HandlePointer(new PointerSample(vascular,true,true,false));if(vascularGesture!=beforeActions||skinPullGesture)throw new Exception("Vascular forceps target lost priority to skin");
                    HandlePointer(new PointerSample(vascular,false,false,true));if(CompletedActions!=beforeActions)throw new Exception("Stationary vascular priority fixture earned credit");
                }
                if(stage==9)
                {
                    var beforeWrongTool=CaptureProgress();int beforeErrors=Errors;SelectTool(5);var cutTarget=world.TargetScreenPoint(0);HandlePointer(new PointerSample(cutTarget,true,true,false));
                    if(skinPullGesture||Errors!=beforeErrors+1||CompletedActions!=0)throw new Exception("Cut target lost wrong-tool priority to skin");
                    if(!RestoreProgress(beforeWrongTool))throw new Exception("Cut priority fixture failed to restore record");Refresh();
                }
                AdvanceSelfTest();if(world.SkinPullActive||world.SkinPullAuditValid)throw new Exception("Exploration skin state leaked to next stage");
            }
            Debug.Log("DCL_EXPLORE_SKIN_PULL_SELF_TEST PASS stage6=true stage7=true stage8=true stage9=true drapeBlock=true supportPadBlock=true woundMask=true pedicleConnection=true invalidRestoreUntouched=true validRestore=true recordsUnchanged=true recovery=true gpu=false");
            while(StageIndex<11)AdvanceSelfTest();
            for(int stage=11;stage<=12;stage++)
            {
                CheckSkinViews(stage);
                SelectTool(5);var origin=world.SkinPullTestScreenPoint;var beforeAnchor=world.SkinPullTestAnchor;int beforeCount=CompletedActions;
                if(world.SkinPointerScreenError(origin)>SurgeryProfile.Load().Get("camera.axis_tolerance","px"))throw new Exception("Skin contact did not project to cursor stage "+stage);
                HandlePointer(new PointerSample(origin,true,true,false));if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Deep closure skin pull did not bind stage "+stage);
                var moved=origin+Vector2.up*world.StrokeTravelPixels;HandlePointer(new PointerSample(moved,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
                if(world.SkinPullTestAnchor==beforeAnchor||CompletedActions!=beforeCount)throw new Exception("Deep closure skin pull failed or changed history stage "+stage);
                float deepContact=world.SkinToolContactError;if(!float.IsFinite(deepContact)||deepContact>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Skin forceps detached from the uploaded contact stage "+stage);
                var uploads=world.SkinUploadAudit;if(uploads.uploaded!=world.LinkedSkinPullCount||uploads.uploaded<1||uploads.total<uploads.uploaded)throw new Exception("Skin pull uploaded unexpected parts stage "+stage+" uploaded="+uploads.uploaded+" linked="+world.LinkedSkinPullCount+" total="+uploads.total);
                Debug.Log("DCL_SKIN_UPLOAD_SELF_TEST stage="+stage+" uploaded="+uploads.uploaded+" total="+uploads.total);
                if(!world.FreshPatientProjectionMatches())throw new Exception("Selective patient projection differs from a fresh projection stage "+stage);
                if(world.WoundSurfaceMaxError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Deep closure wound detached from moving skin stage "+stage);
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryTissueMotionCapture")>=0&&world.SkinPullNormalsMaxError!=0)throw new Exception("Pulled skin normals do not match the deformed mesh stage "+stage);
                var wall=world.PulledWallAudit;if(wall.sampled==0||wall.error>SurgeryProfile.Load().Get("needle.float_tolerance","m")||wall.planar<=SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Wound edge did not follow planar skin displacement stage "+stage+" sampled="+wall.sampled+" error="+wall.error+" planar="+wall.planar);
                if(!world.WoundBindingGuardSelfTest())throw new Exception("Missing wound triangle did not reject the moving boundary");
                float boundaryError=world.MovedWoundBoundaryError;if(!float.IsFinite(boundaryError)||boundaryError>SurgeryProfile.Load().Get("projection.bin_size","m"))throw new Exception("Moved wound mask failed stage "+stage+" error="+boundaryError);
                Debug.Log("DCL_MOVED_WOUND_BOUNDARY_SELF_TEST stage="+stage+" maxStationError="+boundaryError.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" unit=m gpu=false");
                Debug.Log("DCL_WOUND_SHADER_BOUNDARY_DIAGNOSTIC stage="+stage+" sampled="+wall.sampled+" maxPlanar="+wall.planar.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" maxLateralGap="+wall.shaderGap.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" unit=m gpu=false");
                HandlePointer(new PointerSample(moved,false,false,true));for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
                if(world.SkinPullActive||CompletedActions!=beforeCount)throw new Exception("Deep closure skin pull did not recover stage "+stage);
                if(world.WoundSurfaceMaxError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Deep closure wound detached from recovered skin stage "+stage);
                for(int i=0;i<RequiredActions;i++)if(!TryAction(i,ExpectedTool))throw new Exception("Deep closure completion fixture rejected");
                world.CheckEdgeHeightForTest();var buried=world.ThreadOverSkinForTest;if(!(buried.over<=0))throw new Exception($"A buried thread stands {buried.over*1000:F1} mm above the skin in stage {stage}: {buried.where}");Debug.Log($"DCL_BURIED_THREAD_SELF_TEST PASS stage={stage} worst={buried.over*1000:F2}mm {buried.where}");
                SelectTool(5);origin=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(origin,true,true,false));
                moved=origin+Vector2.up*world.StrokeTravelPixels;HandlePointer(new PointerSample(moved,true,false,false));
                if(!skinPullGesture||!world.SkinPullHandVisible||!CanAdvance)throw new Exception("Completed closure skin pull hid the forceps or changed progress stage "+stage);
                HandlePointer(new PointerSample(moved,false,false,true));
                AdvanceSelfTest();if(StageIndex!=stage+1)throw new Exception("Skin pull blocked closure stage advance");
                if(tissueAudit&&world.SkinPullAuditValid)throw new Exception("Skin audit survived closure stage change");
            }
            Debug.Log("DCL_DEEP_CLOSURE_SKIN_PULL_SELF_TEST PASS fascia=true subcutis=true recovery=true history-preserved=true stage-advance=true");
            WoundBorderSelfTest();
            // The stitched skin lies over the subcutis row, and each stitch moves that skin (N85).
            Restart();Begin(true);while(StageIndex<13)AdvanceSelfTest();while(CompletedActions<RequiredActions)if(!TryAction(CompletedActions,ExpectedTool))throw new Exception("Skin closure fixture rejected at "+CompletedActions);
            {var under=world.ThreadOverSkinForTest;if(!(under.over<=0))throw new Exception($"A buried thread stands {under.over*1000:F1} mm above the closed skin: {under.where}");Debug.Log($"DCL_BURIED_THREAD_SELF_TEST PASS stage=13 worst={under.over*1000:F2}mm {under.where}");}
            Restart();Begin(true);while(StageIndex<13)AdvanceSelfTest();SelectTool(5);
            if(world.TryClippedSkinTestScreen(out var clippedScreen)&&!SurgeryUI.PointerOverUI(clippedScreen))
            {
                var saved=JsonUtility.ToJson(CaptureProgress());int errors=Errors;
                HandlePointer(new PointerSample(clippedScreen,true,true,false));
                if(skinPullGesture||world.SkinPullActive||Errors!=errors||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Clipped patient surface started a pull or changed the record");
                Debug.Log("DCL_SKIN_CLIPPED_INPUT_SELF_TEST PASS actual-patient-projection=true record-preserved=true gpu=false");
            }
            else Debug.Log("DCL_SKIN_CLIPPED_INPUT_SELF_TEST SKIP reason=centre-unavailable-or-ui-overlap gpu=false");
            CheckSkinViews(13);
            var start=world.SkinPullTestScreenPoint;var before=world.SkinPullTestAnchor;int completedBefore=CompletedActions;
            var quickSkinSave=CaptureProgress();string quickSkinRecord=JsonUtility.ToJson(quickSkinSave);var quickSkinEnd=start+Vector2.up*world.StrokeTravelPixels;
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(quickSkinEnd,true,false,false));HandlePointer(new PointerSample(quickSkinEnd,false,false,true));
            var invalidSkin=CaptureProgress();invalidSkin.stage=-1;if(RestoreProgress(invalidSkin)||JsonUtility.ToJson(CaptureProgress())!=quickSkinRecord)throw new Exception("Invalid restore changed pending skin release");
            var skinCamera=world.CameraPosition;HandlePointer(new PointerSample(start,true,true,false));if(!capturingField||skinPullGesture||!StatusMessage.Contains("반영 중"))throw new Exception("Pending skin regrab was not explained");HandlePointer(new PointerSample(quickSkinEnd,false,false,true));if(capturingField||world.CameraPosition!=skinCamera)throw new Exception("Pending skin regrab panned or remained active");
            world.TickSkinPull(Time.fixedDeltaTime);if(tissueAudit&&(!world.SkinPullAuditValid||world.SkinPullMeshAudit.maximum<=0))throw new Exception("Quick skin release lost final target");
            if(!RestoreProgress(quickSkinSave)||world.SkinPullActive||JsonUtility.ToJson(CaptureProgress())!=quickSkinRecord)throw new Exception("Skin quick-release fixture restore failed");Refresh();SelectTool(5);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(quickSkinEnd,false,false,true));SelectTool(4);world.TickSkinPull(Time.fixedDeltaTime);
            if(tissueAudit&&world.SkinPullMeshAudit.maximum<=0||JsonUtility.ToJson(CaptureProgress())!=quickSkinRecord)throw new Exception("Tool change discarded completed skin pull");
            if(!RestoreProgress(quickSkinSave))throw new Exception("Skin fixture restore failed");Refresh();SelectTool(5);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(quickSkinEnd,true,false,false));SelectTool(4);world.TickSkinPull(Time.fixedDeltaTime);
            if(world.SkinPullActive||tissueAudit&&world.SkinPullMeshAudit.maximum>0||JsonUtility.ToJson(CaptureProgress())!=quickSkinRecord)throw new Exception("Tool change applied cancelled skin target");SelectTool(5);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(quickSkinEnd,false,false,true));if(!RestoreProgress(quickSkinSave)||world.SkinPullActive)throw new Exception("Valid restore retained pending skin target");Refresh();SelectTool(5);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(Vector2.Lerp(start,quickSkinEnd,0.5f),true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            HandlePointer(new PointerSample(quickSkinEnd,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);var heldFinal=world.SkinPullVerticesForTest;
            if(heldFinal==null||!RestoreProgress(quickSkinSave))throw new Exception("Held skin comparison setup failed");Refresh();SelectTool(5);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(Vector2.Lerp(start,quickSkinEnd,0.5f),true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            HandlePointer(new PointerSample(quickSkinEnd,false,false,true));world.TickSkinPull(Time.fixedDeltaTime);var releasedFinal=world.SkinPullVerticesForTest;
            if(releasedFinal==null||heldFinal.Length!=releasedFinal.Length)throw new Exception("Skin release comparison missing mesh");for(int i=0;i<heldFinal.Length;i++)if(!heldFinal[i].Equals(releasedFinal[i]))throw new Exception("Released skin target differs from held target at vertex "+i);
            if(!RestoreProgress(quickSkinSave)||world.SkinPullActive||JsonUtility.ToJson(CaptureProgress())!=quickSkinRecord)throw new Exception("Skin quick-release fixture did not restore");Refresh();SelectTool(5);start=world.SkinPullTestScreenPoint;before=world.SkinPullTestAnchor;
            Debug.Log("DCL_SKIN_QUICK_RELEASE_SELF_TEST PASS noIntermediateFixedStep=true intermediateFixedStep=true pendingRegrabExplained=true invalidRestorePreserved=true validRestore=true toolCancel=true toolSwitchAfterRelease=true historyPreserved=true gpu=false OSInput=false");
            if(world.SkinPointerScreenError(start)>SurgeryProfile.Load().Get("camera.axis_tolerance","px"))throw new Exception("Skin closure contact did not project to cursor");
            HandlePointer(new PointerSample(start,true,true,false));
            if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Skin pull did not bind pointer to patient");
            var end=start+Vector2.up*world.StrokeTravelPixels;HandlePointer(new PointerSample(end,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            if(world.SkinPullTestAnchor==before||CompletedActions!=completedBefore)throw new Exception("Skin pull did not deform patient or changed records");
            float skinBoundary=world.MovedWoundBoundaryError;if(!float.IsFinite(skinBoundary)||skinBoundary>SurgeryProfile.Load().Get("projection.bin_size","m"))throw new Exception("Skin closure wound boundary failed before stitches error="+skinBoundary);
            Debug.Log("DCL_SKIN_WOUND_BOUNDARY_SELF_TEST fixture=before-stitch maxStationError="+skinBoundary.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" unit=m gpu=false");
            var initialPoint=world.SkinPointerTestPoint(end);for(int i=0;i<20;i++){HandlePointer(new PointerSample(end,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);}var finalPoint=world.SkinPointerTestPoint(end);
            if(!float.IsFinite(initialPoint.x)||!float.IsFinite(finalPoint.x)||Vector3.Distance(initialPoint,finalPoint)>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Stationary skin pointer drifted during deformation");
            float stationaryContact=world.SkinToolContactError;if(!float.IsFinite(stationaryContact)||stationaryContact>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Skin forceps detached from the uploaded contact during stationary input");
            Debug.Log("DCL_SKIN_STABLE_POINTER_SELF_TEST PASS stationary-target=true repeated-steps=20");
            HandlePointer(new PointerSample(end,false,false,true));if(skinPullGesture||CompletedActions!=completedBefore)throw new Exception("Skin pull release changed records");
            if(tissueAudit&&!world.SkinPullAuditValid)throw new Exception("Release prematurely cleared skin audit");
            Restart();if(world.SkinPullActive||tissueAudit&&world.SkinPullAuditValid)throw new Exception("Skin pull or its audit leaked to home");
            Begin(true);while(StageIndex<13)AdvanceSelfTest();
            if(!TryAction(0,ExpectedTool))throw new Exception("Sutured skin fixture rejected");
            if(world.DrapeWindowEdgeStandoff>world.DrapeWindowEdgeLimit+1e-4f)throw new Exception($"Drape window edge stands {world.DrapeWindowEdgeStandoff:F4} m off the stitched skin");if(world.DrapeFollowStep>world.DrapeFollowStepLimit)throw new Exception($"Drape steps {world.DrapeFollowStep:F4} m between neighbouring points after a stitch");Debug.Log($"DCL_DRAPE_STITCHED_EDGE_SELF_TEST PASS standoff={world.DrapeWindowEdgeStandoff:F4} step={world.DrapeFollowStep:F4}");
            SelectTool(5);start=world.SkinPullTestScreenPoint;completedBefore=CompletedActions;
            HandlePointer(new PointerSample(start,true,true,false));
            if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Sutured skin pull did not bind");
            for(int i=1;i<=60;i++)
            {
                var point=start+Vector2.up*world.StrokeTravelPixels*i/60f;
                HandlePointer(new PointerSample(point,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
                if(!world.SkinPullActive||CompletedActions!=completedBefore)throw new Exception("Sutured skin pull failed during continuous motion at "+i);
            }
            if(world.LinkedSkinPullCount>1){if(!world.LinkedSkinPullVerticesMatch())throw new Exception("CT split skin meshes diverged during sutured pull");Debug.Log("DCL_CT_SHARED_SKIN_SUTURED_PULL_SELF_TEST PASS linked="+world.LinkedSkinPullCount+" gpu=false");}else CheckSingleSkinSurface("DCL_CT_SHARED_SKIN_SUTURED_PULL_SELF_TEST");
            if(!world.SkinEdgeCurvesValid())throw new Exception("Sutured pull produced invalid skin edge curves");
            skinBoundary=world.MovedWoundBoundaryError;if(!float.IsFinite(skinBoundary)||skinBoundary>SurgeryProfile.Load().Get("projection.bin_size","m"))throw new Exception("Skin closure wound boundary failed after stitch error="+skinBoundary);
            Debug.Log("DCL_SKIN_WOUND_BOUNDARY_SELF_TEST fixture=after-stitch maxStationError="+skinBoundary.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" unit=m gpu=false");
            var heldAudit=world.SkinPullMeshAudit;
            if(tissueAudit&&(!world.SkinPullAuditValid||!heldAudit.finite||heldAudit.maximum<=0))throw new Exception("Sutured skin pull did not visibly deform the uploaded mesh");
            end=start+Vector2.up*world.StrokeTravelPixels;
            HandlePointer(new PointerSample(end,false,false,true));
            for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
            if(world.SkinPullActive||CompletedActions!=completedBefore)throw new Exception("Sutured skin pull did not recover or changed history");
            if(!world.SkinEdgeCurvesValid())throw new Exception("Recovered skin edge curves invalid");
            var releaseAudit=world.SkinPullMeshAudit;
            if(tissueAudit&&(!world.SkinPullAuditValid||!releaseAudit.finite||releaseAudit.maximum>=heldAudit.maximum))throw new Exception("Sutured skin upload did not recover toward its prior shape");
            if(tissueAudit)
            {
                var sameStage=CaptureProgress();if(!RestoreProgress(sameStage)||world.SkinPullActive||world.SkinPullAuditValid)throw new Exception("Same-stage restore retained completed pull audit");
                SelectTool(5);start=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(start,true,true,false));
                if(!world.SkinPullAuditValid||world.SkinPullMeshAudit.maximum>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Restore did not establish a fresh audit");
                HandlePointer(new PointerSample(start,false,false,true));for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
                if(world.SkinPullActive||!world.SkinPullAuditValid)throw new Exception("Completed pull audit missing before home");
                ToggleHome();if(world.SkinPullAuditValid)throw new Exception("Home retained completed pull audit");ToggleHome();
            }
            start=world.SkinPullTestScreenPoint;end=start+Vector2.up*world.StrokeTravelPixels;
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            HandlePointer(new PointerSample(end,false,false,true));world.TickSkinPull(Time.fixedDeltaTime);
            // Pull far past the displacement bound: the held skin reports AtLimit and the real hook publishes Tension.
            for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
            int tensionBefore=SurgeryHaptics.Count(DigitalCadeva.Haptics.HapticEventKind.Tension);start=world.SkinPullTestScreenPoint;
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(start+Vector2.up*world.StrokeTravelPixels*20,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
            if(!world.SkinPullAtLimit||SurgeryHaptics.Hub!=null&&SurgeryHaptics.Count(DigitalCadeva.Haptics.HapticEventKind.Tension)<=tensionBefore)throw new Exception("Skin pull past its bound did not report the limit or publish Tension");
            HandlePointer(new PointerSample(start,false,false,true));if(world.SkinPullAtLimit)throw new Exception("Skin pull release kept the limit flag");
            for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
            start=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(start,true,true,false));
            if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Skin re-grab did not bind");world.TickSkinPull(Time.fixedDeltaTime);
            var regrabAudit=world.SkinPullMeshAudit;if(tissueAudit&&(!world.SkinPullAuditValid||!regrabAudit.finite||regrabAudit.maximum>SurgeryProfile.Load().Get("needle.float_tolerance","m")))throw new Exception("Skin re-grab snapped the displayed mesh");
            HandlePointer(new PointerSample(start,false,false,true));for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
            if(world.SkinPullActive||CompletedActions!=completedBefore)throw new Exception("Skin re-grab did not recover or changed history");
            HandlePointer(new PointerSample(start,true,true,false));if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Skin failure fixture did not bind");
            Debug.Log("DCL_EXPECTED_SKIN_FAILURE_SELF_TEST invalid timestep follows");world.TickSkinPull(float.NaN);
            if(skinPullGesture||world.SkinPullActive||CompletedActions!=completedBefore||!StatusMessage.Contains("다시 시도"))throw new Exception("Skin failure did not restore state and explain retry");
            var failedAudit=world.SkinPullMeshAudit;if(tissueAudit&&(!world.SkinPullAuditValid||!failedAudit.finite||failedAudit.maximum>SurgeryProfile.Load().Get("needle.float_tolerance","m")))throw new Exception("Skin failure did not restore uploaded mesh");
            HandlePointer(new PointerSample(start,false,false,true));HandlePointer(new PointerSample(start,true,true,false));
            if(!skinPullGesture||!world.SkinPullActive)throw new Exception("Skin retry after release failed");
            HandlePointer(new PointerSample(start,false,false,true));
            Debug.Log("DCL_SKIN_FAILURE_SELF_TEST PASS expected-invalid-step=true retry-after-release=true history-preserved=true");
            if(tissueAudit&&!world.SkinPullAuditValid)throw new Exception("Failure or release prematurely cleared skin audit");
            for(int i=0;i<400&&world.SkinPullActive;i++)world.TickSkinPull(Time.fixedDeltaTime);
            Debug.Log("DCL_CT_SKIN_OPENING_AUDIT before-completion="+world.SkinOpeningAudit());
            Debug.Log("DCL_CT_SKIN_EDGE_STATIONS before-completion="+world.SkinEdgeStationAudit());
            if(!world.SkinOpeningMatchesSurface())throw new Exception("Partial skin mask does not match the uploaded surface");
            while(CompletedActions<RequiredActions)if(!TryAction(CompletedActions,ExpectedTool))throw new Exception("Skin opening completion fixture rejected");
            Debug.Log("DCL_CT_SKIN_OPENING_AUDIT after-completion="+world.SkinOpeningAudit()+" clinicalValidation=false");
            Debug.Log("DCL_CT_SKIN_EDGE_STATIONS after-completion="+world.SkinEdgeStationAudit());
            if(!world.SkinOpeningMatchesSurface())throw new Exception("Completed skin mask does not match the uploaded surface");
            long openingStarted=System.Diagnostics.Stopwatch.GetTimestamp();Refresh();
            Debug.Log("DCL_CT_SKIN_COMPLETED_REFRESH elapsedMs="+((System.Diagnostics.Stopwatch.GetTimestamp()-openingStarted)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" gpu=false");
            Advance();if(!IsComplete||!world.SkinOpeningMatchesSurface())throw new Exception("Results changed completed skin boundary");
            Restart();if(world.SkinPullActive||tissueAudit&&world.SkinPullAuditValid)throw new Exception("Restart left a skin audit");
            if(tissueAudit)
            {
                Begin(false);if(world.SkinPullAuditValid)throw new Exception("New exam inherited skin audit");Begin(true);if(world.SkinPullAuditValid)throw new Exception("New practice inherited skin audit");
                while(StageIndex<11)AdvanceSelfTest();SelectTool(5);var activeStart=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(activeStart,true,true,false));
                if(!world.SkinPullActive||!world.SkinPullAuditValid)throw new Exception("Active audit fixture did not bind");
                HandlePointer(new PointerSample(activeStart+Vector2.up*world.StrokeTravelPixels,true,false,false));world.TickSkinPull(Time.fixedDeltaTime);
                var liveAnchor=world.SkinPullTestAnchor;var liveAudit=world.SkinPullMeshAudit;string liveRecord=JsonUtility.ToJson(CaptureProgress());var invalid=CaptureProgress();invalid.version=-1;
                if(liveAudit.maximum<=0||RestoreProgress(invalid)||!world.SkinPullActive||!world.SkinPullAuditValid||world.SkinPullTestAnchor!=liveAnchor||world.SkinPullMeshAudit.maximum!=liveAudit.maximum||JsonUtility.ToJson(CaptureProgress())!=liveRecord)throw new Exception("Invalid restore changed active pull or audit");
                Restart();
                if(world.SkinPullActive||world.SkinPullAuditValid)throw new Exception("Active pull survived restart");
                Begin(true);while(StageIndex<11)AdvanceSelfTest();SelectTool(5);activeStart=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(activeStart,true,true,false));
                if(!world.SkinPullAuditValid)throw new Exception("New pull did not establish an audit");ToggleAnatomy();if(world.SkinPullActive||world.SkinPullAuditValid)throw new Exception("Anatomy switch retained skin audit");ToggleAnatomy();
                activeStart=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(activeStart,true,true,false));ToggleHome();
                if(world.SkinPullActive||world.SkinPullAuditValid)throw new Exception("Home retained active skin audit");ToggleHome();
                activeStart=world.SkinPullTestScreenPoint;HandlePointer(new PointerSample(activeStart,true,true,false));
                if(!world.SkinPullActive||!world.SkinPullAuditValid||world.SkinPullMeshAudit.maximum>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Fresh pull inherited previous audit");
                Begin(false);if(world.SkinPullActive||world.SkinPullAuditValid)throw new Exception("New session retained active skin audit");
                Debug.Log("DCL_SKIN_AUDIT_LIFECYCLE_SELF_TEST PASS normal-release=true failure=true invalid-restore=true restart-active=true new-session=true home=true fresh-baseline=true anatomy=true stage=true");
            }
            Restart();
            Debug.Log("DCL_SKIN_PULL_POINTER_SELF_TEST PASS patient=true pointer=true suture-preserved=true sutured-continuous-release=true reset=true OSInput=false clinicalValidation=false");
        }
        void RunContinuousSelfTest()
        {
            var start=world.SweepScreenPoint(true,0);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(start,false,false,true));
            if(CompletedActions!=0||InteractionProgress!=0)throw new Exception("Stationary swab earned coverage");
            var end=world.SweepScreenPoint(true,world.Interaction.Prep[0].Points.Length-1);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,false,false,true));
            if(CompletedActions!=0||world.Interaction.Prep[0].Progress>=1)throw new Exception("Straight shortcut completed spiral");
            int stations=world.Interaction.Prep[0].Points.Length;
            int coveredBefore=world.Interaction.Prep[0].Count;SelectTool(AlcoholSponge);start=world.SweepScreenPoint(true,0);HandlePointer(new PointerSample(start,true,true,false));for(int i=1;i<stations;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(true,i),true,false,false));HandlePointer(new PointerSample(world.SweepScreenPoint(true,stations-1),false,false,true));
            if(world.Interaction.Prep[0].Count!=coveredBefore||CompletedActions!=0)throw new Exception("Alcohol accepted for the first povidone pass");
            SelectTool(PovidoneSponge);start=world.SweepScreenPoint(true,0);HandlePointer(new PointerSample(start,true,true,false));
            world.Interaction.CheckPaintForTest();world.CheckPreparedSkinForTest(()=>{for(int i=stations/2;i<stations;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(true,i),true,false,false));});
            HandlePointer(new PointerSample(world.SweepScreenPoint(true,stations-1),false,false,true));
            if(world.Interaction.Prep[0].Count>=stations/2)throw new Exception("Outer spiral counted without centre-out progression covered="+world.Interaction.Prep[0].Count);
            // The incision-line wipe comes first: a spiral that skips the line's tail earns no spiral station.
            int line=world.Interaction.LineStations;world.Interaction.Prep[0].Clear();
            // The collapsed guide shows which line wipe is under way, then the spiral.
            {int single=world.Interaction.SingleWipeStations;string first=ProcedureDetail;world.Interaction.Prep[0].Restore(Enumerable.Range(0,single).ToArray());string second=ProcedureDetail;world.Interaction.Prep[0].Restore(Enumerable.Range(0,line).ToArray());string spiral=ProcedureDetail;world.Interaction.Prep[0].Clear();
            if(!first.EndsWith("절개선 왕복 닦기 1 / 10")||!second.EndsWith("절개선 왕복 닦기 2 / 10")||!spiral.EndsWith("중앙에서 바깥으로"))throw new Exception("Prep line wipe count wrong: "+first+" | "+second+" | "+spiral);}
            HandlePointer(new PointerSample(world.SweepScreenPoint(true,0),true,true,false));for(int i=line;i<stations;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(true,i),true,false,false));HandlePointer(new PointerSample(world.SweepScreenPoint(true,stations-1),false,false,true));
            if(world.Interaction.Prep[0].Covered[stations-1]||CompletedActions!=0)throw new Exception("Spiral counted before the incision-line wipe covered="+world.Interaction.Prep[0].Count);
            {int leaks=world.SkinRayLeaks(20,out int rays);if(rays==0||leaks!=0)throw new Exception($"Pointer rays pass through the midline skin: {leaks} of {rays}");Debug.Log($"DCL_SKIN_RAY_SELF_TEST PASS rays={rays}");var g=world.CompareGrazingRays(4000);if(g.hits==0)throw new Exception("No ray along the skin hit it");Debug.Log($"DCL_GRAZING_RAY_SELF_TEST PASS state=still rays={g.rays} hits={g.hits} moved-skin={g.moved}");}
            // A sponge that touches hair earns nothing more until it is lifted; the next stroke continues with a fresh sponge.
            world.Interaction.Prep[0].Clear();int warnings=TechniqueWarnings;var hairField=new Vector2(world.Interaction.PrepExtent.x*1.3f,0);var hairPoint=world.FieldScreenPoint(hairField);
            // On a deep keel (Pharaoh, issue #178) that flank can sit behind the midline from the camera; then the hair touch uses the near flank.
            if(Mathf.Abs(world.ScreenFieldPoint(hairPoint).x-hairField.x)>world.Interaction.PrepExtent.x*0.15f){hairField.x=-hairField.x;hairPoint=world.FieldScreenPoint(hairField);}
            HandlePointer(new PointerSample(world.SweepScreenPoint(true,0),true,true,false));for(int i=1;i<line/2;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(true,i),true,false,false));
            int beforeHair=world.Interaction.Prep[0].Count;HandlePointer(new PointerSample(hairPoint,true,false,false));
            for(int i=line/2;i<stations;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(true,i),true,false,false));HandlePointer(new PointerSample(world.SweepScreenPoint(true,stations-1),false,false,true));
            if(TechniqueWarnings!=warnings+1||world.Interaction.Prep[0].Count!=beforeHair||CompletedActions!=0)throw new Exception("Hair-contaminated sponge kept earning: warnings="+(TechniqueWarnings-warnings)+" before="+beforeHair+" after="+world.Interaction.Prep[0].Count+" inField="+world.PointerInField(hairPoint));
            HandlePointer(new PointerSample(world.SweepScreenPoint(true,line/2-1),true,true,false));for(int i=line/2;i<line;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(true,i),true,false,false));HandlePointer(new PointerSample(world.SweepScreenPoint(true,line-1),false,false,true));
            if(world.Interaction.Prep[0].Count<=beforeHair)throw new Exception("Fresh sponge after discard did not continue the line");
            world.Interaction.Prep[0].Clear();
            for(int pass=0;pass<ProcedureInteraction.PrepPasses;pass++)
            {
                SelectTool(ExpectedTool);start=world.SweepScreenPoint(true,0);HandlePointer(new PointerSample(start,true,true,false));
                for(int i=1;i<world.Interaction.Prep[pass].Points.Length;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(true,i),true,false,false));
                HandlePointer(new PointerSample(world.SweepScreenPoint(true,world.Interaction.Prep[pass].Points.Length-1),false,false,true));
                if(CompletedActions!=pass+1)throw new Exception("Spiral traversal pass="+pass+" completed="+CompletedActions+" covered="+world.Interaction.Prep[pass].Count+" / "+world.Interaction.Prep[pass].Covered.Length+" screen="+Screen.width+"x"+Screen.height+" status="+StatusMessage+" missed="+string.Join(";",Enumerable.Range(0,world.Interaction.Prep[pass].Covered.Length).Where(k=>!world.Interaction.Prep[pass].Covered[k]).Take(12).Select(k=>{var q=world.Interaction.Prep[pass].Points[k];var r=world.ScreenFieldPoint(world.FieldScreenPoint(q));return k+":"+q.x.ToString("F3")+","+q.y.ToString("F3")+">"+r.x.ToString("F3")+","+r.z.ToString("F3")+"@"+world.FieldScreenPoint(q).ToString("F0");})));
            }
            if(!history.Exists(h=>h.Contains("안쪽 복귀")))throw new Exception("Inward return not recorded");
            // A version 5 save holds two completed sets; resume upgrades it to three sets as an assisted standard state.
            string beforeLegacyPrep=JsonUtility.ToJson(CaptureProgress());var legacyPrep=CaptureLegacy(5);
            if(legacyPrep.stages[3].actions.Length!=ProcedureInteraction.LegacyPrepPasses||!RestoreProgress(legacyPrep)||CompletedInStage(3)!=ProcedureInteraction.PrepPasses||!assisted.Contains(3)||!world.Interaction.Prep[ProcedureInteraction.PrepPasses-1].Complete||!history.Exists(h=>h.Contains("3세트로 표준 보정")))throw new Exception("Legacy two-set prep did not migrate to three sets");
            if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(beforeLegacyPrep))||JsonUtility.ToJson(CaptureProgress())!=beforeLegacyPrep)throw new Exception("Prep state did not return after legacy check");Refresh();
            ToggleHome();if(ProcedureDetail!="단계 완료"||InteractionProgress!=1||!IsHome)throw new Exception("Completed stage home UI guard failed");ToggleHome();
            var saved=CaptureProgress();string before=JsonUtility.ToJson(saved);ToggleGuides();world.VerifyStepGuide();ToggleGuides();world.VerifyStepGuide();if(JsonUtility.ToJson(CaptureProgress())!=before)throw new Exception("H changed procedure state");
            if(!RestoreProgress(saved))throw new Exception("Coverage save rejected");Refresh();AdvanceSelfTest();SelectTool(3);
            BeginPreparedDrape();start=world.TargetScreenPoint(0);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(start,false,false,true));if(CompletedActions!=0)throw new Exception("Drape stationary click completed");
            string packetFault=world.PacketArrivalFault();if(packetFault!=null)throw new Exception("The folded full drape does not come down as it should: "+packetFault);Debug.Log("DCL_DRAPE_PACKET_SELF_TEST PASS last-clamp=down pull=lies undo=lies back=lies");
            BeginPreparedDrape();start=world.TargetScreenPoint(0);end=world.DrapeEndScreenPoint(0);var camera=world.CameraPosition;HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,false,false,true));if(CompletedActions!=1||world.CameraPosition!=camera)throw new Exception("Drape unfolding drag rejected or panned");QuickPlaceDrape();if(CompletedActions!=1)throw new Exception("Quick placement bypassed direct unfolding");AdvanceSelfTest();SelectTool(4);
            if(world.Interaction.Incision[0].Count!=0)throw new Exception("Incision arrived pre-opened");
            for(int layer=0;layer<4;layer++)
            {
                int expected=layer<2?4:7;if(ExpectedTool!=expected)throw new Exception("Access layer tool does not match skin/scissors sequence");
                if(layer==0||layer==2){SelectTool(expected==4?7:4);start=world.SweepScreenPoint(false,0);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(world.SweepScreenPoint(false,world.Interaction.Incision[layer].Points.Length-1),false,false,true));if(world.Interaction.Incision[layer].Count!=0||CompletedActions!=layer)throw new Exception("Wrong access tool earned coverage");}
                SelectTool(expected);start=world.SweepScreenPoint(false,0);HandlePointer(new PointerSample(start,true,true,false));for(int i=1;i<world.Interaction.Incision[layer].Points.Length;i++)HandlePointer(new PointerSample(world.SweepScreenPoint(false,i),true,false,false));HandlePointer(new PointerSample(world.SweepScreenPoint(false,world.Interaction.Incision[layer].Points.Length-1),false,false,true));if(CompletedActions!=layer+1)throw new Exception("Progressive incision layer rejected");
            }
            var malformed=CaptureProgress();malformed.prep[0].covered=new[]{-1};before=JsonUtility.ToJson(CaptureProgress());if(RestoreProgress(malformed)||JsonUtility.ToJson(CaptureProgress())!=before)throw new Exception("Invalid sweep restore was not atomic");
            Back();Back();AdvanceSelfTest();AdvanceSelfTest();if(CompletedActions!=4)throw new Exception("Back lost incision work");
            world.VerifyVisualGeometry();if(!world.DrapesClearSupport||world.VisibleWoundWalls!=4)throw new Exception("Drape clearance or connected access layer missing");
            if(world.DrapeWindowEdgeStandoff>world.DrapeWindowEdgeLimit+1e-4f)throw new Exception($"Drape window edge stands {world.DrapeWindowEdgeStandoff:F4} m off the skin");Debug.Log($"DCL_DRAPE_WINDOW_EDGE_SELF_TEST PASS standoff={world.DrapeWindowEdgeStandoff:F4}");
            float unfoldRise=world.DrapeUnfoldRise(20);if(!(unfoldRise<=0.05f))throw new Exception($"Half-unfolded drape stands {unfoldRise:F4} m above the laid drapes");string sideFault=world.FullDrapeSideFault();if(sideFault!=null)throw new Exception("Full drape does not open one side at a time: "+sideFault);Debug.Log($"DCL_DRAPE_UNFOLD_SELF_TEST PASS rise={unfoldRise:F4} sides=one-at-a-time");
            world.MoveInstrument(world.SweepScreenPoint(false,30),4);if(!world.HoldingTool||!world.ForearmVisible||world.HandClearance<=0||!world.SupportingHandVisible||world.HandContactSeparation<=0)throw new Exception("Working/supporting hand, tool or original forearm missing");world.HideInstrument();if(world.HoldingTool||world.SupportingHandVisible)throw new Exception("Hand remains over UI");
            world.VerifyHandPresentation();
            Debug.Log("DCL_CONTINUOUS_SELF_TEST PASS stationary,spiral-shortcut,four-fresh-passes,H-state,coverage-save,drape-stationary,quick-drape,closed-entry,four-local-layers,atomic-corrupt,back-preserve,completed-home-UI,fixed-left,moving-right,pressed-fade,release-opaque,UI-opaque");
        }
        float ExposureBandForTest(float fraction){var rules=world.HilarRules;return Mathf.Lerp(rules.exposeTensionMin,rules.exposeTensionMax,fraction);}
        // Searches eight screen directions for the shortest drag whose exposure tension falls in [low, high].
        Vector2 ExposureDragForTest(Vector2 start,float low,float high)
        {
            return world.ExposureDrag(start,low,high)??throw new Exception("No exposure drag reaches tension "+low+"-"+high);
        }
        void PointerStrokeForTest(Vector2 start,Vector2 end){HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,false,false,true));}
        // Shortest sideways offset whose measured stroke stays in reach and clear of the vessel.
        (Vector2 start,Vector2 end) SafeDissectForTest(int branch)
        {
            if(world.SafeDissectStroke(branch,out var start,out var end))return(start,end);
            throw new Exception("No safe dissection stroke for branch "+branch);
        }
        Vector2 VesselDirectionForTest(int branch)=>(world.VesselScreenPointForTest(branch,1)-world.VesselScreenPointForTest(branch,0.9f)).normalized;
        void HilarSubstepForTest(int action)
        {
            var step=(HilarSubstep)(action%HilarBranch.ControlSubsteps);int branch=action/HilarBranch.ControlSubsteps,before=CompletedActions;SelectTool(ExpectedTool);var at=world.TargetScreenPoint(action);
            if(step==HilarSubstep.Expose)PointerStrokeForTest(at,ExposureDragForTest(at,ExposureBandForTest(0.25f),ExposureBandForTest(0.75f)));
            else if(step==HilarSubstep.Identify)PointerStrokeForTest(at,at);
            else if(step==HilarSubstep.Dissect)for(int stroke=0;stroke<12&&CompletedActions==before;stroke++){var safe=SafeDissectForTest(branch);PointerStrokeForTest(safe.start,safe.end);}
            else if(step==HilarSubstep.Clamp){var along=VesselDirectionForTest(branch);PointerStrokeForTest(at,at+new Vector2(-along.y,along.x)*(world.StrokeTravelPixels+1));}
            else if(step==HilarSubstep.PassFirst||step==HilarSubstep.PassSecond){var normal=world.VesselNormalForTest(branch,at)*(world.StrokeTravelPixels/2+2);PointerStrokeForTest(at-normal,at+normal);}
            else if(step==HilarSubstep.TieFirst||step==HilarSubstep.TieSecond)PointerStrokeForTest(at,TieDragForTest(branch,at,TieBandForTest(0.25f),TieBandForTest(0.75f)));
            else PointerStrokeForTest(at,at+Vector2.up*(world.StrokeTravelPixels+1));
            if(CompletedActions!=before+1||!completed.Contains(action))throw new Exception("Hilar substep pointer failed action="+action+" step="+step+" tool="+SelectedTool+" status="+StatusMessage);
        }
        // Touches a vessel where the touch is clearly meant for it, with a tool that does nothing there.
        void TakeVesselForTest(int branch)
        {
            if(CurrentHilarBranch==branch)return;SelectTool(4);
            for(float at=0.95f;at>0.05f;at-=0.05f){var p=world.VesselScreenPointForTest(branch,at);if(world.VesselTouched(p,NextAction,_=>true)==branch){PointerStrokeForTest(p,p);return;}}
            throw new Exception("Vessel "+(branch+1)+" cannot be told from vessel "+(CurrentHilarBranch+1)+" in stage "+StageIndex);
        }
        // Exam: vessels cut in stage 8 while others wait: untied and untouched, tied, and badly tied; work on others while they bleed.
        void RunEarlyCutSelfTest()
        {
            int per=HilarBranch.ControlSubsteps;
            void Need(bool ok,string what){if(!ok)throw new Exception("Early cut: "+what+" next="+NextAction+" pick="+hilarPick+" status="+StatusMessage);}
            void CutAt(int branch,float at){if(knot!=null)FinishKnot();SelectTool(7);var p=world.VesselScreenPointForTest(branch,at);PointerStrokeForTest(p,p);ShowHilarBleeding();}
            void Tie(int branch){TakeVesselForTest(branch);while(HilarBranch.DoneIn(completed,branch,per)<per)HilarSubstepForTest(NextAction);}
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();CutAt(0,.7f);Need(hilar[0].Cut<0&&!hilar[0].Bleeding,"practice cut an untied vessel");
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();
            TakeVesselForTest(3);CutAt(3,.7f);Need(hilar[3].Bleeding&&hilar[3].Cut>=0&&CompletedActions==0&&world.VisibleBleedCount==1&&world.BloodPoolsForTest==2&&world.VisiblePatientStumpCount==1,"untouched vessel cut");
            Tie(0);Need(hilar[3].Bleeding&&hilar[0].Ligated&&world.VisibleBleedCount==1,"another vessel tied while one bleeds");
            CutAt(0,world.HilarDivisionFraction(0));Need(!hilar[0].Bleeding&&hilar[0].Done==per+1&&records[9].Contains(0)&&world.VisiblePatientStumpCount==2&&StageIndex==8,"tied vessel cut while others wait");
            TakeVesselForTest(1);CutAt(1,.7f);Need(hilar[1].Bleeding&&world.VisibleBleedCount==2,"two vessels open");
            float start=Vitals.Now.mean;TickVitals(10);world.TickBloodForTest();float level=world.BloodLevelForTest;TickVitals(50);world.TickBloodForTest();Need(world.BloodLevelForTest>level,"blood rises between the loops");Need(world.PoolMatchesForTest(out var pool),"the pool holds the blood that was lost: "+pool);Need(Vitals.Now.mean<start&&Vitals.LostFrom(1)>0&&Vitals.LostFrom(3)==Vitals.LostFrom(1)&&Vitals.LostFrom(0)==0&&Vitals.LostFrom(2)==0,"pressure falls with two vessels open");Need(VesselResult("").Contains("혈관 2·4: ")&&VesselResult("").Contains("흘린 피 혈관마다 약 "),"blood of each of two vessels: "+VesselResult(""));float lost=Vitals.LostMl;
            {var kept=JsonUtility.ToJson(CaptureProgress());Need(RestoreProgress(JsonUtility.FromJson<SavedPractice>(kept)),"save with two open vessels");Refresh();ShowHilarBleeding();Need(JsonUtility.ToJson(CaptureProgress())==kept&&world.VisibleBleedCount==2&&world.VisiblePatientStumpCount==3&&Vitals.LostMl==lost,"resume with two open vessels");
             // A save from before the hemostat and the tight tie were kept has neither field: it loads, and reads the same.
             var old=System.Text.RegularExpressions.Regex.Replace(kept,",\"secureTie\":(true|false),\"clampedAt\":[^,}]+","");Need(!old.Contains("clampedAt")&&!old.Contains("secureTie")&&old!=kept&&RestoreProgress(JsonUtility.FromJson<SavedPractice>(old)),"save without the new fields");Refresh();ShowHilarBleeding();Need(JsonUtility.ToJson(CaptureProgress())==kept&&FlowOf(1)==VesselFlow.Open&&FlowOf(3)==VesselFlow.Open&&FlowOf(0)==VesselFlow.Closed,"resume without the new fields");}
            TakeVesselForTest(3);ReligateForTest(3,.3f);ShowHilarBleeding();Need(!hilar[3].Bleeding&&hilar[1].Bleeding&&records[9].Contains(6)&&world.VisibleBleedCount==1,"first open vessel tied");
            TakeVesselForTest(1);ReligateForTest(1,.3f);Need(!hilar[1].Bleeding&&records[9].Contains(2),"second open vessel tied");TickVitals(60);Need(Vitals.LostMl==lost,"no blood lost with every vessel tied");world.TickBloodForTest();Need(world.BloodLevelForTest>level,"the blood stays when the vessels are tied");
            TakeVesselForTest(2);while(NextAction<2*per+(int)HilarSubstep.TieFirst)HilarSubstepForTest(NextAction);
            {SelectTool(6);var p=world.TargetScreenPoint(NextAction);PointerStrokeForTest(p,TieDragForTest(2,p,0,world.HilarRules.tieTensionMin*.9f));Need(hilar[2].LooseTie,"loose tie");}
            FinishKnot();while(HilarBranch.DoneIn(completed,2,per)<per-1)HilarSubstepForTest(NextAction);
            {SelectTool(6);var p=world.TargetScreenPoint(NextAction);PointerStrokeForTest(p,TieDragForTest(2,p,0,world.HilarRules.tieTensionMin*.9f));}Need(CanAdvance&&!hilar[2].SecureTie,"all vessels tied");
            CutAt(2,world.HilarDivisionFraction(2));Need(hilar[2].Bleeding&&hilar[2].Done==per+1&&FlowOf(2)==VesselFlow.Ooze,"loosely tied vessel cut");
            AdvanceSelfTest();Need(StageIndex==9&&CompletedActions==4,"every cut counts in stage 9");
            TakeVesselForTest(2);ReligateForTest(2,.3f);Need(!hilar[2].Bleeding,"loosely tied vessel tied again");
            for(int branch=0;branch<4;branch++){TakeVesselForTest(branch);SelectTool(0);var p=world.TargetScreenPoint(NextAction);PointerStrokeForTest(p,p);}
            Need(world.SpleenRemoved,"spleen out after four cuts and checks");
            // Blood follows what is done: an untied cut runs, gauze slows it while it is held, a hemostat stops it until it is opened, one tight tie holds.
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();
            float Bled(int branch,float seconds){float had=Vitals.LostFrom(branch);TickVitals(seconds);return Vitals.LostFrom(branch)-had;}
            TakeVesselForTest(3);CutAt(3,.7f);float free=Bled(3,1);var press=world.VesselScreenPointForTest(3,.6f);
            SelectTool(Gauze);HandlePointer(new PointerSample(press,true,true,false));ShowHilarBleeding();float pressed=Bled(3,1);Need(FlowOf(3)==VesselFlow.Pressed&&pressed>0&&pressed<free/2&&world.VisibleBleedCount==1,"gauze slows the blood");
            HandlePointer(new PointerSample(press,false,false,true));Need(FlowOf(3)==VesselFlow.Open&&Bled(3,1)>pressed*2,"gauze lifted");
            SelectTool(5);PointerStrokeForTest(press,press);ShowHilarBleeding();Need(hilar[3].Bleeding&&FlowOf(3)==VesselFlow.Closed&&Bled(3,10)==0&&world.VisibleBleedCount==0&&world.VesselClampsForTest==1,"hemostat stops the blood");
            {var kept=JsonUtility.ToJson(CaptureProgress());Need(RestoreProgress(JsonUtility.FromJson<SavedPractice>(kept)),"save with a hemostat on");Refresh();ShowHilarBleeding();Need(JsonUtility.ToJson(CaptureProgress())==kept&&world.VesselClampsForTest==1,"resume with a hemostat on");}
            TakeVesselForTest(3);SelectTool(5);PointerStrokeForTest(press,press);ShowHilarBleeding();Need(FlowOf(3)==VesselFlow.Open&&world.VesselClampsForTest==0,"hemostat opened");PointerStrokeForTest(press,press);
            ReligateForTest(3,.3f);ShowHilarBleeding();Need(!hilar[3].Bleeding&&hilar[3].ClampedAt<0&&world.VesselClampsForTest==0&&records[9].Contains(6),"tied behind the hemostat");
            TakeVesselForTest(0);while(NextAction<=(int)HilarSubstep.TieFirst)HilarSubstepForTest(NextAction);
            CutAt(0,world.HilarDivisionFraction(0));Need(!hilar[0].Bleeding&&hilar[0].Ties==1&&records[9].Contains(0)&&HilarBranch.DoneIn(completed,0,per)==per&&world.VisibleBleedCount==0&&Bled(0,10)==0,"one tight tie holds");
            {var kept=JsonUtility.ToJson(CaptureProgress());Need(RestoreProgress(JsonUtility.FromJson<SavedPractice>(kept))&&JsonUtility.ToJson(CaptureProgress())==kept,"resume after one tie");}
            Need(VesselResult("").Contains("혈관 1: 묶음 1개\n")&&VesselResult("").Contains("혈관 4: 묶음 1개, 피가 난 뒤 다시 묶음"),"result names the ties: "+VesselResult(""));
            Debug.Log("DCL_BLEED_BY_ACTION_SELF_TEST PASS untied-runs,gauze-slows,gauze-lifted-runs,hemostat-stops,hemostat-kept-in-save,hemostat-opened-runs,tied-behind-hemostat,one-tight-tie-holds,loose-tie-oozes,result-names-ties");
            Debug.Log("DCL_EARLY_CUT_SELF_TEST PASS practice-refused,untouched-vessel-cut-bleeds-at-both-ends,work-goes-on-while-it-bleeds,tied-vessel-cut-in-stage-8,two-open-vessels,pressure-falls,blood-rises-between-the-loops,resume-with-two-open,older-save-loads,loss-of-each-vessel-named,loss-stops-with-the-ties,tied-again,loose-tie-cut-bleeds,cuts-count-in-stage-9");
        }
        // Exam: the vessels in any order, one left half done and taken up again, with a save and resume between; practice keeps the given order.
        void RunAnyVesselSelfTest()
        {
            int per=HilarBranch.ControlSubsteps,last=HilarBranchCount-1;
            void Take(int branch)=>TakeVesselForTest(branch);
            void Expect(int action,string when){if(NextAction!=action)throw new Exception("Action in work "+when+": "+NextAction+" instead of "+action+" status="+StatusMessage);}
            void Resume(int action){var kept=JsonUtility.ToJson(CaptureProgress());if(!RestoreProgress(JsonUtility.FromJson<SavedPractice>(kept)))throw new Exception("Any-order save rejected in stage "+StageIndex);Refresh();Expect(action,"after a resume");if(JsonUtility.ToJson(CaptureProgress())!=kept)throw new Exception("Any-order save changed in stage "+StageIndex);}
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();Take(last);Expect(0,"in practice after a touch on another vessel");
            // A pass begins beside its vessel, on either side: with all others open, that press must not take up the next one, however close it lies.
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();int close=0;
            for(int branch=0;branch<=last;branch++)
            {
                Take(branch);for(int i=0;i<(int)HilarSubstep.PassFirst;i++)HilarSubstepForTest(branch*per+i);
                SelectTool(ExpectedTool);int action=NextAction;var at=world.TargetScreenPoint(action);var aside=world.VesselNormalForTest(branch,at)*(world.StrokeTravelPixels/2+2);
                foreach(var p in new[]{at-aside,at+aside}){if(world.VesselTouched(p,action,_=>true)>=0)close++;PointerStrokeForTest(p,p);Expect(action,"after a press beside vessel "+(branch+1));}
            }
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();
            Take(last);Expect(last*per,"after the touch");for(int i=0;i<3;i++)HilarSubstepForTest(last*per+i);
            // The same record is refused in a practice save.
            {var foreign=CaptureProgress();foreign.practice=true;foreach(var state in new[]{foreign.skinSuture,foreign.fasciaSuture,foreign.subcutisSuture})state.free=false;if(RestoreProgress(foreign))throw new Exception("A practice save out of order was accepted");}
            Take(0);Expect(0,"on the second vessel");HilarSubstepForTest(0);Resume(1);Take(last);Expect(last*per+3,"back on the half-done vessel");Resume(last*per+3);
            for(int branch=last;branch>=0;branch--){Take(branch);while(!completed.Contains(branch*per+per-1))HilarSubstepForTest(NextAction);if(!hilar[branch].Ligated||world.VisibleTieCount<2*(last-branch+1))throw new Exception("Vessel "+(branch+1)+" shows no ties when tied out of order: "+world.VisibleTieCount);}
            AdvanceSelfTest();if(StageIndex!=9)throw new Exception("Stage 9 not reached after the vessels in reverse order");
            for(int branch=last,cut=0;branch>=0;branch--)
            {
                Take(branch);Expect(branch*2,"before the cut");SelectTool(7);var at=world.TargetScreenPoint(NextAction);PointerStrokeForTest(at,at);cut++;
                if(!completed.Contains(branch*2)||hilar[branch].Bleeding||world.VisiblePatientStumpCount!=cut||world.SpleenRemoved)throw new Exception("Cut of vessel "+(branch+1)+" out of order: stumps="+world.VisiblePatientStumpCount+" status="+StatusMessage);
            }
            Resume(1);
            for(int branch=0;branch<=last;branch++){Take(branch);Expect(branch*2+1,"before the check");SelectTool(0);var at=world.TargetScreenPoint(NextAction);PointerStrokeForTest(at,at);if(world.SpleenRemoved!=(branch==last))throw new Exception("Spleen removed after "+(branch+1)+" checks: "+StatusMessage);}
            Debug.Log("DCL_ANY_VESSEL_SELF_TEST PASS close-presses="+close+" practice-order-kept,pass-beside-a-close-vessel-kept,half-done-left-and-resumed,reverse-order-ties,practice-save-out-of-order-refused,reverse-order-cuts,spleen-only-after-last");
        }
        void RunTissueResponseSelfTest()
        {
            var rules=world.HilarRules;float nominal=SurgeryProfile.Load().Get("pedicle.width","m")/2,pinch=SurgeryProfile.Load().Get("hilar.pinch_ratio","ratio");
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();
            // Traction: the held offset straightens and thins the branches while the assist hand holds.
            if(!world.FatShaderReady)throw new Exception("Wet tissue shader not bound to the fat material");
            // Branch sections differ: the even (artery) branch is rounder than the odd (vein) branch and the calibres are not equal.
            var artery=world.VesselSectionAt(0,0.5f);var vein=world.VesselSectionAt(1,0.5f);if(!(vein.y/vein.x<artery.y/artery.x)||Mathf.Abs(artery.x-vein.x)<nominal*0.05f)throw new Exception("Branch sections are uniform: artery="+artery+" vein="+vein);
            float relaxed=world.VesselRadiusAt(0,0.5f);HilarSubstepForTest(0);if(!(world.ShownExposureTension>0)||!(world.VesselRadiusAt(0,0.5f)<relaxed*0.999f))throw new Exception("Traction did not tauten the vessel: tension="+world.ShownExposureTension+" radius="+world.VesselRadiusAt(0,0.5f));
            HilarSubstepForTest(1);
            // Dissection: the fat lobes part with the accumulated window, then stay open.
            SelectTool(5);var safe=SafeDissectForTest(0);PointerStrokeForTest(safe.start,safe.end);world.ShowDissection(dissectWindow);
            if(CompletedActions==2&&!(world.DissectionGap(0)>0&&world.DissectionGap(0)<rules.dissectWindowMin))throw new Exception("Partial dissection did not part the fat: gap="+world.DissectionGap(0));
            if(CompletedActions==2)HilarSubstepForTest(2);world.ShowDissection(dissectWindow);if(world.DissectionGap(0)!=rules.dissectWindowMin)throw new Exception("Completed dissection did not keep the window open");
            HilarSubstepForTest(3);HilarSubstepForTest(4);
            // A pull redraws only its own waist on kept meshes; at any point the picture must equal a full rebuild (throws only, no PASS line).
            void SamePicture(string when){string fault=world.HilarPictureDifferenceForTest();if(fault!="")throw new Exception("Hilar picture differs from a full rebuild "+when+": "+fault);}
            void PullsMatch(int branch,int loop)
            {
                float where=world.HilarTieFractionForTest(branch,loop);foreach(float pull in new[]{0.2f,0.7f,1f,0.4f})world.SetTiePreview(branch,where,pull);SamePicture("after steps up and down");
                world.SetTiePreview(branch,where,0.9f);world.SetTiePreview(branch,where,0.5f);world.ClearTiePreview();SamePicture("after a release at half tension");
                var held=world.ExposureOffset;world.SetTiePreview(branch,where,0.5f);world.SetExposureOffset(held+Vector3.right*0.005f);world.SetTiePreview(branch,where,0.6f);SamePicture("after the exposure moved during a pull");
                world.ClearTiePreview();world.SetExposureOffset(held);world.SetTiePreview(branch,where,0.3f);SamePicture("after the exposure moved between pulls");world.ClearTiePreview();SamePicture("after the release");
            }
            PullsMatch(0,1);
            // The exposure drag: at every step the vessels, the fat, the ligatures, the clamps and the pads must equal a full redraw (throws only).
            void DragMatches()
            {
                var held=world.ExposureOffset;var from=world.TargetScreenPoint(CompletedActions);
                for(int step=0;step<=8;step++)
                {
                    var to=from+new Vector2(-6*step,9*step);world.ShowToolDrag(from,to);if(!world.TryExposureTension(from,to,out _,out var offset))throw new Exception("Exposure drag unmeasured at step "+step);
                    world.SetExposureOffset(offset);SamePicture("at exposure drag step "+step);
                }
                world.ClearGesture();world.SetExposureOffset(held);
            }
            DragMatches();
            // Knot: pulling constricts the tube live; the tied vessel stays constricted at the recorded tie.
            SelectTool(6);var at=world.TargetScreenPoint(5);float tie=world.HilarTieFractionForTest(0,1);float before=world.VesselRadiusAt(0,tie);
            HandlePointer(new PointerSample(at,true,true,false));HandlePointer(new PointerSample(TieDragForTest(0,at,TieBandForTest(0.25f),TieBandForTest(0.75f)),true,false,false));
            float live=world.VesselRadiusAt(0,tie);if(!(live<before))throw new Exception("Live knot pull did not constrict the vessel: "+before+" -> "+live+" preview="+world.TiePreviewForTest+" gesture="+vascularGesture+" actions="+CompletedActions+" status="+StatusMessage);
            HandlePointer(new PointerSample(TieDragForTest(0,at,TieBandForTest(0.25f),TieBandForTest(0.75f)),false,false,true));
            if(CompletedActions!=6||hilar[0].FirstTie<0)throw new Exception("Tie after preview failed: "+StatusMessage);
            SamePicture("after a finished tie");
            float tied=world.VesselRadiusAt(0,hilar[0].FirstTie);if(!(tied<before*0.9f)||!(tied>before*(pinch-0.1f)))throw new Exception("Tied vessel is not cinched: ratio="+tied/before);
            if(world.VisibleTieCount!=1)throw new Exception("Tie loop count after first tie: "+world.VisibleTieCount);
            // Knot judgement (H118, warnings only): throws from the knot alternate sides, a repeat is a granny, scissors cut the tag.
            {
                if(knot==null||knot.Throws!=1)throw new Exception("Accepted tie did not open knot judgement");int historyBefore=history.Count;var knotPoint=world.KnotScreenPoint(0,1);var across=world.VesselNormalForTest(0,knotPoint)*(world.StrokeTravelPixels+2);
                SelectTool(6);if(SelectedTool!=6)throw new Exception("Hand tool not kept for throws");SamePicture("with the hands on an open knot");if(!world.TryKnotPull(0,1,knotPoint,knotPoint+across,out _,out int plusSide))throw new Exception("Throw direction unmeasurable");if(plusSide==knot.LastSide)across=-across;PointerStrokeForTest(knotPoint,knotPoint+across);PointerStrokeForTest(knotPoint,knotPoint-across);if(knot==null||knot.Throws!=3||knot.Granny)throw new Exception("Alternating throws miscounted: "+StatusMessage);
                PointerStrokeForTest(knotPoint,knotPoint-across);if(knot==null||knot.Throws!=4||!knot.Granny)throw new Exception("Granny throw not warned: "+StatusMessage);
                var knotRules=world.KnotRules;SelectTool(7);SamePicture("with the scissors at an open knot");var tag=world.KnotTailPointForTest(0,1,(knotRules.tagMin+knotRules.tagMax)/2);HandlePointer(new PointerSample(tag,true,true,false));HandlePointer(new PointerSample(tag,false,false,true));SamePicture("after the threads are cut");
                if(knot!=null||CompletedActions!=6||!history.GetRange(historyBefore,history.Count-historyBefore).Exists(h=>h.Contains("그래니")))throw new Exception("Tag cut or knot warning record failed: "+StatusMessage);
                if(!StatusMessage.Contains("mm"))throw new Exception("Tag length not reported: "+StatusMessage);
                Debug.Log("DCL_KNOT_POINTER_SELF_TEST PASS throws=4 granny=warned tag=cut actionsUnchanged=true");
            }
            // Division: both cut faces appear on the first divided branch.
            for(int action=6;action<Steps[8].count;action++){if(action==7)PullsMatch(0,2);if(action==13){PullsMatch(1,1);DragMatches();}HilarSubstepForTest(action);}AdvanceSelfTest();
            SelectTool(7);var mark=world.TargetScreenPoint(0);PointerStrokeForTest(mark,mark);if(CompletedActions!=1||world.VisibleCutFaceCount!=2)throw new Exception("Division did not show two cut faces: "+world.VisibleCutFaceCount+" "+StatusMessage);
            if(!world.OrganStubOutsideForTest(0))throw new Exception("Organ-side stub hidden inside the spleen");
            world.AuditKeptFatForTest();
            Debug.Log("DCL_HILAR_TISSUE_SELF_TEST PASS traction-tautens,fat-parts,window-stays-open,live-knot-pinch,tied-cinch,cut-faces");
        }
        void RunContinuousHilarSelfTest()
        {
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();HilarSubstepForTest(0);HilarSubstepForTest(1);
            if(!world.SupportHandHoldingSpleen)throw new Exception("Assist hand does not hold the retracted spleen");
            // One held forceps drag: spread back and forth inside the band until the window opens, then sweep across the vessel to clamp.
            SelectTool(5);var safe=SafeDissectForTest(0);HandlePointer(new PointerSample(safe.start,true,true,false));
            for(int pass=0;pass<8&&CompletedActions==2;pass++)HandlePointer(new PointerSample(pass%2==0?safe.end:safe.start,true,false,false));
            if(CompletedActions!=3)throw new Exception("Held spreading did not open the window: "+StatusMessage);
            var from=strokeOrigin;var across=world.VesselNormalForTest(0,from)*(world.StrokeTravelPixels+1);HandlePointer(new PointerSample(from+across,true,false,false));HandlePointer(new PointerSample(from+across,false,false,true));
            if(CompletedActions!=4)throw new Exception("Continued clamp failed: "+StatusMessage);
            // One held ligature drag: under the vessel, then pull the knot without releasing.
            if(SelectedTool!=5)throw new Exception("Clamp did not keep the forceps for the pass");var at=world.TargetScreenPoint(4);var n=world.VesselNormalForTest(0,at)*(world.StrokeTravelPixels/2+2);
            HandlePointer(new PointerSample(at-n,true,true,false));HandlePointer(new PointerSample(at+n,true,false,false));
            if(CompletedActions!=5||vascularGesture!=5)throw new Exception("Held pass did not continue into the tie: "+StatusMessage);
            if(SelectedTool!=6)throw new Exception("Forceps pass did not hand the ligature to the hand tie: tool="+SelectedTool);
            world.MoveInstrument(world.TargetScreenPoint(5),SelectedTool,true);if(!world.HandTieHeldForTest||world.VisibleTieTailCount!=2||world.SupportHandHoldingSpleen)throw new Exception("Two-hand tie not shown: held="+world.HandTieHeldForTest+" tails="+world.VisibleTieTailCount);
            var pull=TieDragForTest(0,world.TargetScreenPoint(5),TieBandForTest(0.25f),TieBandForTest(0.75f));HandlePointer(new PointerSample(pull,true,false,false));HandlePointer(new PointerSample(pull,false,false,true));
            if(CompletedActions!=6||hilar[0].FirstTie<0)throw new Exception("Continued tie failed: "+StatusMessage);
            if(SelectedTool!=5||ExpectedTool!=5||ToolNames[6]!="손 매듭")throw new Exception("Hand tie did not return to the forceps for the second pass: tool="+SelectedTool);
            Debug.Log("DCL_HILAR_CONTINUOUS_SELF_TEST PASS assist-hand-holds,held-dissection-into-clamp,held-pass-into-tie,forceps-pass-hand-tie-auto-thread,two-hand-tie-tails");
        }
        void ReligateForTest(int branch,float fraction)
        {
            SelectTool(6);var at=world.VesselScreenPointForTest(branch,fraction);var normal=world.VesselNormalForTest(branch,at)*(world.StrokeTravelPixels/2+2);PointerStrokeForTest(at-normal,at+normal);
            if(!religationPassed[branch])throw new Exception("Religation pass failed: "+StatusMessage+" fraction="+fraction+" stage="+StageIndex+" done="+hilar[branch].Done+" cut="+hilar[branch].Cut+" at="+at+" normal="+normal+" encircles="+world.LigatureEncircles(branch,at-normal,at+normal)+" mmPerPx="+world.ActiveHilarMetresPerPixel*1000);PointerStrokeForTest(at,TieDragForTest(branch,at,TieBandForTest(0.25f),TieBandForTest(0.75f)));
        }
        float TieBandForTest(float fraction){var rules=world.HilarRules;return Mathf.Lerp(rules.tieTensionMin,rules.tieTensionMax,fraction);}
        Vector2 TieDragForTest(int branch,Vector2 start,float low,float high)
        {
            return world.TieDrag(branch,start,low,high)??throw new Exception("No tie drag reaches tension "+low+"-"+high);
        }
        void RunDivisionSelfTest()
        {
            var rules=world.HilarRules;
            Restart();Begin(true);while(StageIndex<9)AdvanceSelfTest();float length=world.HilarVesselLength(0),tie=world.HilarTieFractionForTest(0,1);
            // At the default view one pixel is about a millimetre, so the 24 px marker covers both ligatures and the cuff;
            // a proximal cut is tested away from the marker and the short cuff is covered by the model self-test.
            SelectTool(7);Vector2 proximal=default;bool found=false;for(float fraction=world.HilarTieFractionForTest(0,2)-0.05f;fraction>0.05f&&!found;fraction-=0.05f){proximal=world.VesselScreenPointForTest(0,fraction);found=!(world.TryTarget(proximal,out int marker)&&marker==0)&&world.TryVesselFraction(0,proximal,out float measured)&&measured<world.HilarTieFractionForTest(0,2);}
            if(!found)throw new Exception("No proximal vessel point outside the division marker");
            PointerStrokeForTest(proximal,proximal);if(CompletedActions!=0)throw new Exception("Division on the patient side of the ligatures was accepted: "+StatusMessage);
            var at=world.TargetScreenPoint(0);PointerStrokeForTest(at,at);if(CompletedActions!=1||hilar[0].Bleeding||hilar[0].Cut<=tie)throw new Exception("Division at the marked point failed: "+StatusMessage);
            SelectTool(0);at=world.TargetScreenPoint(1);PointerStrokeForTest(at,at);if(CompletedActions!=2||!hilar[0].Complete)throw new Exception("Haemostasis check failed");
            // Independent practice: a vessel with loose knots only holds until division, then the stump bleeds and must be religated before the check.
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();for(int action=0;action<(int)HilarSubstep.TieFirst;action++)HilarSubstepForTest(action);
            SelectTool(6);at=world.TargetScreenPoint(5);PointerStrokeForTest(at,TieDragForTest(0,at,0,rules.tieTensionMin*0.9f));HilarSubstepForTest(6);
            SelectTool(6);at=world.TargetScreenPoint(7);PointerStrokeForTest(at,TieDragForTest(0,at,0,rules.tieTensionMin*0.9f)); // both loose: one tight tie of the two would hold
            AdvanceSelfTest();if(StageIndex!=9||!hilar[0].LooseTie||hilar[0].SecureTie)throw new Exception("Loose knot lost at division stage");
            SelectTool(7);at=world.TargetScreenPoint(0);PointerStrokeForTest(at,at);if(CompletedActions!=1||!hilar[0].Bleeding||ExpectedTool!=5)throw new Exception("Loose knot did not bleed after division: "+StatusMessage);
            SelectTool(0);at=world.TargetScreenPoint(1);PointerStrokeForTest(at,at);if(CompletedActions!=1)throw new Exception("Bleeding stump passed the check");
            ReligateForTest(0,world.HilarTieFractionForTest(0,1));if(hilar[0].Bleeding||CompletedActions!=1)throw new Exception("Stump religation failed: "+StatusMessage);
            SelectTool(0);at=world.TargetScreenPoint(1);PointerStrokeForTest(at,at);if(CompletedActions!=2||!hilar[0].Complete||!hilar[0].Religated)throw new Exception("Check after religation failed");
            // Optional vessel sealer: one seal after the clamp replaces both passes and ties; division inside the band holds.
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();SelectTool(Sealer);var unclamped=world.VesselScreenPointForTest(0,world.HilarTieFractionForTest(0,1));PointerStrokeForTest(unclamped,unclamped);
            if(hilar[0].Sealed)throw new Exception("Seal before the clamp was accepted");
            for(int action=0;action<(int)HilarSubstep.PassFirst;action++)HilarSubstepForTest(action);
            // Headless runs lay out no console: stand in a wide one so the ghost must slide (and maybe back off) to clear it.
            float consoleLeft=Screen.width*0.6f;SurgeryUI.ConsoleScreenLeftForTest=consoleLeft;
            var orbitBeforeSeal=world.CameraOrbit;var focusBeforeSeal=world.CameraFocus;SelectTool(Sealer);var sealAt=world.VesselScreenPointForTest(0,world.HilarTieFractionForTest(0,1));PointerStrokeForTest(sealAt,sealAt);
            // Post-seal close view: band on screen and the whole translucent spleen left of the console, then the previous view returns.
            var bandAt=world.SealBandScreenForTest(0);
            if(!world.SealCloseActive||!world.SpleenGhostShownForTest||!world.FatGhostShownForTest||world.PerivascularFatPadsForTest==0||!(bandAt.z>0&&bandAt.x>=0&&bandAt.x<=consoleLeft&&bandAt.y>=0&&bandAt.y<=Screen.height))throw new Exception("Seal close view lost the band or the translucent spleen/fat: band="+bandAt+" fatGhost="+world.FatGhostShownForTest+" pads="+world.PerivascularFatPadsForTest);
            if(world.GhostScreenRightForTest>consoleLeft+0.5f||world.GhostScreenLeftForTest< -0.5f)throw new Exception("Translucent spleen not clear of the console: x="+world.GhostScreenLeftForTest+".."+world.GhostScreenRightForTest+" console="+consoleLeft);
            SurgeryUI.ConsoleScreenLeftForTest=null;
            world.TickCameraFollow(SurgeryProfile.Load().Get("camera.seal_close_seconds","s"));if(!world.SealCloseActive)throw new Exception("One long frame used up the seal close view");for(int i=0;i<1000&&world.SealCloseActive;i++)world.TickCameraFollow(1/30f);
            if(world.SealCloseActive||world.SpleenGhostShownForTest||world.FatGhostShownForTest||world.CameraOrbit!=orbitBeforeSeal||Vector3.Distance(world.CameraFocus,focusBeforeSeal)>1e-4f)throw new Exception("Seal close view did not return to the previous view");
            if(!hilar[0].Sealed||CompletedActions!=HilarBranch.ControlSubsteps||hilar[0].Next!=HilarSubstep.Divide)throw new Exception("Vessel seal did not replace the passes and ties: "+StatusMessage);
            {var saved=CaptureProgress();if(!RestoreProgress(saved)||!hilar[0].Sealed)throw new Exception("Sealed branch lost on resume");}
            AdvanceSelfTest();if(StageIndex!=9||!hilar[0].Sealed)throw new Exception("Sealed branch lost at division stage");
            SelectTool(7);at=world.TargetScreenPoint(0);PointerStrokeForTest(at,at);if(CompletedActions!=1||hilar[0].Bleeding||hilar[0].Cut<=hilar[0].FirstTie||hilar[0].Cut>hilar[0].SecondTie)throw new Exception("Division inside the seal band failed: "+StatusMessage+" cut="+hilar[0].Cut+" band="+hilar[0].FirstTie+".."+hilar[0].SecondTie);
            Debug.Log("DCL_VESSEL_SEALER_SELF_TEST PASS seal-before-clamp-rejected,seal-replaces-ties,close-view-returns,resume,division-inside-band clinicalValidation=false");
            Debug.Log("DCL_HILAR_DIVISION_SELF_TEST PASS proximal-cut-rejected,short-cuff=model,marked-division,haemostasis-check,independent-loose-bleeds-after-division,bleeding-blocks-check,stump-religation thresholds=engineering early-division=session(dissection-test)");
        }
        void RunLigatureSelfTest()
        {
            var rules=world.HilarRules;
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();for(int action=0;action<(int)HilarSubstep.PassFirst;action++)HilarSubstepForTest(action);
            SelectTool(6);var at=world.TargetScreenPoint(4);var normal=world.VesselNormalForTest(0,at)*(world.StrokeTravelPixels/2+2);int errorsBefore=Errors;
            PointerStrokeForTest(at+normal*0.2f,at+normal*2);if(CompletedActions!=4||Errors!=errorsBefore+1)throw new Exception("Same-side ligature pass was accepted: "+StatusMessage);
            HilarSubstepForTest(4);if(hilar[0].Done!=5)throw new Exception("Ligature pass failed");
            SelectTool(6);at=world.TargetScreenPoint(5);PointerStrokeForTest(at,TieDragForTest(0,at,0,rules.tieTensionMin*0.9f));if(CompletedActions!=5)throw new Exception("Guided loose knot was accepted");
            PointerStrokeForTest(at,TieDragForTest(0,at,Mathf.Min(1,rules.tieTensionMax+0.05f),1));if(CompletedActions!=5)throw new Exception("Guided tight knot was accepted");
            HilarSubstepForTest(5);if(hilar[0].Done!=6||hilar[0].LooseTie||hilar[0].Damaged||hilar[0].FirstTie<0)throw new Exception("Knot in band failed");
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();for(int action=0;action<(int)HilarSubstep.TieFirst;action++)HilarSubstepForTest(action);
            SelectTool(6);at=world.TargetScreenPoint(5);PointerStrokeForTest(at,TieDragForTest(0,at,0,rules.tieTensionMin*0.9f));if(CompletedActions!=6||!hilar[0].LooseTie||hilar[0].Bleeding)throw new Exception("Independent loose knot was not recorded: "+StatusMessage);
            HilarSubstepForTest(6);HilarSubstepForTest(7);if(!hilar[0].Ligated||!hilar[0].LooseTie)throw new Exception("Loose knot lost before division");
            Debug.Log("DCL_HILAR_LIGATURE_SELF_TEST PASS same-side-pass-rejected,encircling-pass,guided-loose-rejected,guided-tight-rejected,knot-in-band,independent-loose-recorded thresholds=engineering");
        }
        void RunHilarDissectionSelfTest()
        {
            var rules=world.HilarRules;
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();HilarSubstepForTest(0);
            // Dissection runs in the hilar close-up so the gestures are checked at the millimetre scale learners use.
            float wide=world.ActiveHilarMetresPerPixel;SetView("detail");float close=world.ActiveHilarMetresPerPixel;
            // The stage 6-10 operative view already stands near (camera.exploration_distance), so the close-up must still be nearer
            // than it and reach the millimetre scale; it no longer halves the operative scale (0.67 -> 0.42 mm/px).
            if(!(close<wide)||!(close*1000<0.6f))throw new Exception("Hilar close-up does not magnify the pedicle: mmPerPx "+wide*1000+" -> "+close*1000);
            // The close-up follows the active branch: finishing branch 1's control steps slides the focus to branch 2, and back.
            {var completed=new HashSet<int>(records[StageIndex]);var all=new HashSet<int>(completed);all.UnionWith(Enumerable.Range(0,HilarBranch.ControlSubsteps));
             world.ApplyProgress(StageIndex,all.Count,RequiredActions,all);for(int i=0;i<60;i++)world.TickCameraFollow(1/30f);float next=Vector3.Distance(world.CameraFocus,world.HilarBranchCentreForTest(1));
             world.ApplyProgress(StageIndex,completed.Count,RequiredActions,completed);for(int i=0;i<60;i++)world.TickCameraFollow(1/30f);float back=Vector3.Distance(world.CameraFocus,world.HilarBranchCentreForTest(0));
             if(next>0.001f||back>0.001f)throw new Exception("Hilar close-up did not follow the active branch next="+next+" back="+back);}
            Debug.Log("DCL_HILAR_ZOOM mmPerPxOperative="+(wide*1000).ToString("F2")+" mmPerPxDetail="+(close*1000).ToString("F2"));
            SelectTool(0);var pancreatic=world.VesselScreenPointForTest(0,0.2f);PointerStrokeForTest(pancreatic,pancreatic);if(CompletedActions!=1||hilar[0].Done!=1)throw new Exception("Pancreatic-side identification was accepted");
            HilarSubstepForTest(1);
            SelectTool(5);var cross=world.VesselScreenPointForTest(0,0.95f);var along=VesselDirectionForTest(0);var normal=new Vector2(-along.y,along.x)*4;
            int errorsBefore=Errors;PointerStrokeForTest(cross-normal/2,cross+normal/2);if(CompletedActions!=2||hilar[0].Bleeding||dissectWindow[0]!=0||Errors!=errorsBefore+1)throw new Exception("Guided dissection across the vessel was not rejected: errors="+(Errors-errorsBefore)+" status="+StatusMessage);
            var safe=SafeDissectForTest(0);PointerStrokeForTest(safe.start,safe.end);bool partial=CompletedActions==2;
            if(partial&&(dissectWindow[0]<=0||dissectWindow[0]>=rules.dissectWindowMin))throw new Exception("Partial spreading stroke did not accumulate: "+dissectWindow[0]);
            if(partial)HilarSubstepForTest(2);if(hilar[0].Done!=3||dissectWindow[0]!=0)throw new Exception("Dissection window did not complete");
            SelectTool(5);var at=world.TargetScreenPoint(3);PointerStrokeForTest(at,at+VesselDirectionForTest(0)*(world.StrokeTravelPixels+1));if(CompletedActions!=3)throw new Exception("Clamp along the vessel was accepted");
            HilarSubstepForTest(3);if(hilar[0].Done!=4)throw new Exception("Perpendicular clamp failed");
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();HilarSubstepForTest(0);HilarSubstepForTest(1);
            SelectTool(5);cross=world.VesselScreenPointForTest(0,0.95f);along=VesselDirectionForTest(0);normal=new Vector2(-along.y,along.x)*4;
            PointerStrokeForTest(cross-normal/2,cross+normal/2);if(CompletedActions!=3||!hilar[0].Bleeding||!hilar[0].Damaged||ExpectedTool!=5)throw new Exception("Independent vessel injury did not bleed: actions="+CompletedActions+" done="+hilar[0].Done+" bleeding="+hilar[0].Bleeding+" damaged="+hilar[0].Damaged+" tool="+ExpectedTool+" window="+dissectWindow[0]+" status="+StatusMessage+" reach="+world.TryDissectStroke(0,cross-normal/2,cross+normal/2,out float diagClear,out _)+" clear="+diagClear);
            // Along the vessel tangent that the pass judgement itself uses at the stroke start (nearest vessel point): on the V59 side view the
            // branch projects as a hairpin, and the whole-branch or the 0.3-point direction crosses the judged line of the nearer leg.
            SelectTool(6);var slackOn=world.VesselScreenPointForTest(0,0.3f);var slackNormal=world.VesselNormalForTest(0,slackOn);var slack=slackOn+slackNormal*(world.StrokeTravelPixels/2+2);var slackFrame=world.VesselNormalForTest(0,slack);var slackAlong=new Vector2(slackFrame.y,-slackFrame.x);if(Vector2.Dot(slackAlong,VesselDirectionForTest(0))<0)slackAlong=-slackAlong;PointerStrokeForTest(slack,slack+slackAlong*(world.StrokeTravelPixels+1));if(!hilar[0].Bleeding||religationPassed[0])throw new Exception("Religation pass along the vessel was accepted");
            ReligateForTest(0,0.3f);if(hilar[0].Bleeding||CompletedActions!=3)throw new Exception("Religation after dissection injury failed: "+StatusMessage);
            HilarSubstepForTest(3);
            // Early division before ligation bleeds; the religated stump completes the control substeps and stage 9 accepts the existing cut.
            int errors=Errors;SelectTool(7);var early=world.VesselScreenPointForTest(0,0.7f);PointerStrokeForTest(early,early);
            if(!hilar[0].Bleeding||hilar[0].Cut<0||CompletedActions!=4||Errors!=errors+1)throw new Exception("Early division did not bleed: "+StatusMessage);
            ShowHilarBleeding();if(world.VisibleBleedCount!=1)throw new Exception("Bleeding stump not shown");
            ReligateForTest(0,0.3f);ShowHilarBleeding();if(world.VisibleBleedCount!=0)throw new Exception("Bleeding marker stayed after religation");if(hilar[0].Bleeding||CompletedActions!=HilarBranch.ControlSubsteps||hilar[0].Done!=HilarBranch.ControlSubsteps+1||!records[9].Contains(0))throw new Exception("Early division religation did not complete control: actions="+CompletedActions+" status="+StatusMessage);
            var earlySave=CaptureProgress();if(!RestoreProgress(earlySave)||hilar[0].Cut<0||!hilar[0].Religated)throw new Exception("Early division resume lost state");
            for(int action=HilarBranch.ControlSubsteps;action<Steps[8].count;action++)HilarSubstepForTest(action);AdvanceSelfTest();
            if(CompletedActions!=1||hilar[0].Bleeding)throw new Exception("Existing early cut was not accepted as division: "+StatusMessage);
            Debug.Log("DCL_HILAR_DISSECTION_SELF_TEST PASS pancreatic-identify-rejected,guided-crossing-rejected,window-accumulation,window-complete,parallel-clamp-rejected,perpendicular-clamp,independent-injury-bleeds,measured-religation,early-division-bleeds,early-division-completes-control,early-division-resume thresholds=engineering");
        }
        // The incremental spleen guide search restarts whenever the spleen moves (it rises once the omentum is retracted); give it the frames a learner would.
        Vector2 SpleenGuideForTest(int target){world.FinishSpleenRiseForTest();for(int i=0;i<400;i++)if(world.AuditSpleenGuide(target))return world.TargetScreenPoint(target);throw new Exception("Spleen guide does not reach a selectable surface: "+target);}
        void ExposureStroke(Vector2 start,Vector2 end){SelectTool(ExpectedTool);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,false,false,true));}
        void RunExposureSelfTest()
        {
            var rules=world.HilarRules;
            // Guided practice: too little and too much traction are both rejected without credit or a held offset.
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();var start=world.TargetScreenPoint(0);
            ExposureStroke(start,ExposureDragForTest(start,0,rules.exposeTensionMin*0.5f));if(CompletedActions!=0||hilar[0].Done!=0||world.ExposureOffset!=Vector3.zero)throw new Exception("Slack exposure earned credit");
            ExposureStroke(start,ExposureDragForTest(start,rules.tissueTearTension+0.01f,1));if(CompletedActions!=0||hilar[0].Bleeding||world.ExposureOffset!=Vector3.zero)throw new Exception("Guided tearing traction was not rejected");
            // The in-band drag is held once before release: the live gauge shows the traction inside its band, then clears on release.
            {var end=ExposureDragForTest(start,ExposureBandForTest(0.25f),ExposureBandForTest(0.75f));SelectTool(ExpectedTool);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,true,false,false));var heldGauge=Live;HandlePointer(new PointerSample(end,false,false,true));
             if(!heldGauge.HasValue||heldGauge.Value.label!="당기는 힘"||!heldGauge.Value.InBand||Live.HasValue)throw new Exception("Live traction gauge missing, out of band or kept after release");}
            if(CompletedActions!=1||hilar[0].Done!=1||world.ExposureOffset.sqrMagnitude<=0)throw new Exception("Exposure in band did not hold the spleen");
            var held=world.ExposureOffset;var saved=CaptureProgress();if(saved.hilar[0].done!=1)throw new Exception("Exposure not saved");
            for(int action=1;action<HilarBranch.ControlSubsteps;action++){SelectTool(ExpectedTool);if(!TryAction(action,ExpectedTool))throw new Exception("Branch control after exposure failed at "+action);if(action<HilarBranch.ControlSubsteps-1&&world.ExposureOffset!=held)throw new Exception("Assist hand released early");}
            if(world.ExposureOffset!=Vector3.zero)throw new Exception("Assist hand kept traction after both ligatures");
            // Independent practice: tearing traction bleeds, religation stops it without credit, then exposure is retried.
            Restart();Begin(false);while(StageIndex<8)AdvanceSelfTest();start=world.TargetScreenPoint(0);
            ExposureStroke(start,ExposureDragForTest(start,rules.tissueTearTension+0.01f,1));if(CompletedActions!=0||!hilar[0].Bleeding||!hilar[0].Damaged||ExpectedTool!=5||world.ExposureOffset!=Vector3.zero)throw new Exception("Independent tearing traction did not bleed");
            var bleedingSave=CaptureProgress();if(!bleedingSave.hilar[0].bleeding)throw new Exception("Bleeding not saved");
            ReligateForTest(0,0.3f);
            if(hilar[0].Bleeding||CompletedActions!=0||ExpectedTool!=5)throw new Exception("Religation did not stop bleeding: "+StatusMessage);
            ExposureStroke(start,ExposureDragForTest(start,ExposureBandForTest(0.25f),ExposureBandForTest(0.75f)));if(CompletedActions!=1)throw new Exception("Exposure after religation failed");
            if(!RestoreProgress(bleedingSave)||!hilar[0].Bleeding||ExpectedTool!=5)throw new Exception("Bleeding resume lost state");
            Restart();if(hilar[0].Bleeding||hilar[0].Done!=0)throw new Exception("Restart kept hilar state");
            Debug.Log("DCL_HILAR_EXPOSURE_SELF_TEST PASS slack-rejected,guided-tear-rejected,band-held,assist-hold-until-ligation,independent-tear-bleeds,religation-no-credit,retry,bleeding-resume,restart-reset tension=engineering");
        }
        void RunVascularPointerSelfTest()
        {
            Restart();Begin(true);while(StageIndex<8)AdvanceSelfTest();SelectTool(7);var start=world.TargetScreenPoint(0);HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(start,false,false,true));if(CompletedActions!=0)throw new Exception("Scissors accepted before ligation");
            void VascularStep(int action)=>HilarSubstepForTest(action);
            VascularStep(0);VascularStep(1);if(hilar[0].Done!=2)throw new Exception("Hilar model missed exposure/identification");
            SelectTool(5);start=world.TargetScreenPoint(2);if(world.AuditSpleenGuide(2))throw new Exception("Dissection point lies behind the supported spleen");
            HandlePointer(new PointerSample(start,true,true,false));if(vascularGesture!=2)throw new Exception("Dissection point is not selectable on the supported spleen");SelectTool(6);HandlePointer(new PointerSample(start+Vector2.right*world.StrokeTravelPixels,false,false,true));if(CompletedActions!=2||hilar[0].Done!=2)throw new Exception("Cancelled dissection earned ligation credit");
            for(int action=2;action<Steps[8].count;action++)VascularStep(action);
            foreach(var branch in hilar)if(branch.Done!=HilarBranch.ControlSubsteps||!branch.Ligated)throw new Exception("Hilar model did not record both ligatures");
            if(world.VisibleTieCount!=2*HilarBranchCount||!world.SpleenSupported)throw new Exception("Double ligature display missing");AdvanceSelfTest();
            for(int action=0;action<Steps[9].count;action++)
            {
                SelectTool(ExpectedTool);start=world.TargetScreenPoint(action);var targetWorldBefore=world.TargetWorldPointForTest(action);var focusBefore=world.CameraFocus;var orbitBefore=world.CameraOrbit;HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(start,false,false,true));
                if(CompletedActions!=action+1){int b=CurrentHilarBranch;throw new Exception("Division/haemostasis pointer failed action="+action+" status="+StatusMessage+" branch="+b+(b>=0&&b<HilarBranchCount?" tie1="+world.HilarTieFraction(b,1)+" tie2="+world.HilarTieFraction(b,2)+" cut="+world.HilarDivisionFraction(b)+" length="+world.HilarVesselLength(b)+" stored="+hilar[b].FirstTie+"/"+hilar[b].SecondTie+" target="+world.TryTarget(start,out int mk)+":"+mk+" measured="+(world.TryVesselFraction(b,start,out float mf)?mf:-1)+" start="+start:""));}if(action<Steps[9].count-1&&world.SpleenRemoved)throw new Exception("Removed specimen before final haemostasis check");
                if(world.VisiblePatientStumpCount!=(action/2+1)||world.VisibleTieCount!=2*HilarBranchCount||world.PediclesConnected)throw new Exception("Divided branch lost patient-side stump/ligatures");
                if(action==Steps[9].count-1&&world.TargetScreenPoint(action)!=start)throw new Exception("Patient-side target followed removed specimen: before "+start+" after "+world.TargetScreenPoint(action)+" world "+targetWorldBefore.ToString("F5")+" -> "+world.TargetWorldPointForTest(action).ToString("F5")+" focus "+focusBefore.ToString("F5")+" -> "+world.CameraFocus.ToString("F5")+" orbitSame="+(orbitBefore.Equals(world.CameraOrbit)));
            }
            if(!world.SpleenRemoved)throw new Exception("Final specimen transfer missing");foreach(var branch in hilar)if(!branch.Complete||branch.Bleeding)throw new Exception("Hilar model did not complete division");
            AdvanceSelfTest();if(StageIndex!=10||world.VisiblePatientStumpCount!=HilarBranchCount||world.VisibleTieCount!=2*HilarBranchCount)throw new Exception("Hemostasis stage lost retained patient stumps");
            var saved=CaptureProgress();Restart();if(world.VisiblePatientStumpCount!=0||world.VisibleTieCount!=0)throw new Exception("Patient stumps leaked to home");
            if(!RestoreProgress(saved))throw new Exception("Retained-stump save rejected");Refresh();if(world.VisiblePatientStumpCount!=HilarBranchCount||world.VisibleTieCount!=2*HilarBranchCount)throw new Exception("Resume lost patient stumps");
            Back();if(StageIndex!=9||!world.SpleenRemoved||world.VisiblePatientStumpCount!=HilarBranchCount)throw new Exception("Back lost completed division state");
            Back();if(StageIndex!=8||world.VisiblePatientStumpCount!=0||!world.PediclesConnected)throw new Exception("Earlier ligation view inherited later division");AdvanceSelfTest();
            AdvanceSelfTest();AdvanceSelfTest();if(world.VisiblePatientStumpCount!=0||world.VisibleTieCount!=0)throw new Exception("Patient stumps remained over fascial closure");
            Debug.Log("DCL_HILAR_POINTER_SELF_TEST PASS wrong-tool,identify,cancel-isolation,four-individual-eight-substeps,model-state,double-ties,supported-state,division-hemostasis-order,final-transfer,retained-patient-stumps,stump-resume,stump-back,closure-hide");
        }
        void RunSurgeonSupportSelfTest()
        {
            void WaitForVisibleSpleen()
            {
                for(int i=0;i<400;i++)
                {
                    if(i%10==0&&world.AuditSpleenGuide(0)&&!world.SpleenReturning)return;
                    // A rejected release sends the spleen back to its operative pose; that return is ticked by the same motion step.
                    if(!world.SpleenMotionActive&&!world.SpleenReturning){if(world.SpleenGuideSearching)continue;break;}world.TickSpleenMotion(Time.fixedDeltaTime);
                }
                if(!world.AuditSpleenGuide(0))throw new Exception("Returning spleen never regained a selectable guide");
            }
            Restart();Begin(true);
            foreach(string view in new[]{"overview","operative","detail"}){world.SetView(view);if(!world.CameraBesidePatient)throw new Exception("Default view remains between patient legs: "+view);}
            while(StageIndex<7)AdvanceSelfTest();SelectTool(5);
            world.VerifyVisualGeometry();
            if(world.PadStainWrong||!world.SupportVisible||world.SpleenSupported)throw new Exception("Initial support state incorrect");
            world.CheckPedicleConnectionAudit();
            if(TryAction(1,5))throw new Exception("Protection accepted before drape deposit");
            var start=world.TargetScreenPoint(0);var end=world.SupportScreenPoint;var initialSpleenPosition=world.SpleenPosition;
#if DCL_UI_INPUT_PROBE
            var uiProbeSave=CaptureProgress();string uiProbeRecord=JsonUtility.ToJson(uiProbeSave);SurgeryUI.PointerOverUIProbe=p=>p==end;
            try{HandlePointer(new PointerSample(start,true,true,false));if(forcepsGesture!=0)throw new Exception("UI crossing probe failed to grab spleen");HandlePointer(new PointerSample(Vector2.Lerp(start,end,0.5f),true,false,false));world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);var beforeUIPosition=world.SpleenPosition;if(beforeUIPosition==initialSpleenPosition||world.SpleenMeshAudit.maximum<=0)throw new Exception("Spleen UI probe did not deform tissue");HandlePointer(new PointerSample(end,true,false,false));if(forcepsGesture>=0||world.SpleenPosition!=beforeUIPosition||!world.PediclesConnected||JsonUtility.ToJson(CaptureProgress())!=uiProbeRecord)throw new Exception("Spleen drag continued through UI surface");HandlePointer(new PointerSample(start,true,false,false));HandlePointer(new PointerSample(start,false,false,true));if(forcepsGesture>=0||!world.PediclesConnected||JsonUtility.ToJson(CaptureProgress())!=uiProbeRecord)throw new Exception("Spleen UI cancel restarted or earned progress");}
            finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();if(!RestoreProgress(uiProbeSave))throw new Exception("Spleen UI probe restore failed");Refresh();SelectTool(5);}
            Debug.Log("DCL_SPLEEN_UI_CANCEL_SELF_TEST PASS heldAtUIEntry=true recordsPreserved=true syntheticUI=true");
#endif
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,0);
            Debug.Log("DCL_EXPECTED_SPLEEN_FAILURE_SELF_TEST invalid timestep follows");world.TickSpleenMotion(float.NaN);
            if(world.SpleenMotionActive||world.SpleenPosition!=initialSpleenPosition||!world.PediclesConnected||!StatusMessage.Contains("다시 시도"))throw new Exception("Failed spleen motion did not restore its pose and explain retry");
            world.ShowToolDrag(start,end,0);if(world.SpleenMotionActive||world.SpleenPosition!=initialSpleenPosition)throw new Exception("Failed spleen retried within the same gesture");
            HandlePointer(new PointerSample(end,false,false,true));if(CompletedActions!=0||world.SpleenSupported||!StatusMessage.Contains("완료하지 않았습니다"))throw new Exception("Failed spleen drag was completed or not explained");
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,0);HandlePointer(new PointerSample(start,false,false,true));
            Debug.Log("DCL_EXPECTED_SPLEEN_FAILURE_SELF_TEST released invalid timestep follows");world.TickSpleenMotion(float.NaN);
            HandlePointer(new PointerSample(start,true,true,false));world.ShowToolDrag(start,end,0);world.TickSpleenMotion(Time.fixedDeltaTime);
            if(!world.SpleenMotionActive||!world.PediclesConnected||CompletedActions!=0)throw new Exception("Spleen retry after a release-time failure did not start");
            SelectTool(7);SelectTool(5);
            Debug.Log("DCL_SPLEEN_FAILURE_SELF_TEST PASS expected-invalid-step=true pose-vessels-restored=true action-preserved=true release-retry=true");
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(start,false,false,true));
            if(CompletedActions!=0||world.SpleenSupported)throw new Exception("Stationary deposit earned support");
            if(world.SpleenReturning&&!world.CheckSpleenPointer(start))
            {if(BeginForceps(start,0)||!world.SpleenReturning||CompletedActions!=0)throw new Exception("Hidden returning spleen was accepted or its recovery stopped");}
            WaitForVisibleSpleen();
            start=world.TargetScreenPoint(0);
            HandlePointer(new PointerSample(start,true,true,false));
            if(forcepsGesture!=0)throw new Exception("Exposure guide did not start a new surface gesture: "+StatusMessage);
            for(int i=1;i<=60;i++)
            {
                world.ShowToolDrag(start,Vector2.Lerp(start,end,i/60f),0);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);
                if(!world.SpleenMotionActive||!world.PediclesConnected)throw new Exception("Spleen drag lost its connected deformation at "+i);
                world.ShowToolDrag(start,Vector2.Lerp(start,end,i/60f),0);if(world.SpleenToolContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Exposure forceps tip detached from its spleen anchor at "+i);
                if(i%20==0)world.CheckPedicleSurfaceAnchors();
            }
            var heldOrgan=world.SpleenMeshAudit;
            if(world.SpleenMotionDisplacement<=0||!heldOrgan.finite||heldOrgan.maximum<=0)throw new Exception("Spleen mesh did not deform from drag without gravity");
            var restoreSpleen=CaptureProgress();string restoreSpleenRecord=JsonUtility.ToJson(restoreSpleen);var invalidSpleen=CaptureProgress();invalidSpleen.stage=-1;var beforeRestorePosition=world.SpleenPosition;var beforeRestoreOffset=world.SpleenMeshAudit.maximum;
            if(RestoreProgress(invalidSpleen)||world.SpleenPosition!=beforeRestorePosition||world.SpleenMeshAudit.maximum!=beforeRestoreOffset||JsonUtility.ToJson(CaptureProgress())!=restoreSpleenRecord)throw new Exception("Invalid exposure restore changed active spleen or record");
            if(!RestoreProgress(restoreSpleen)||world.SpleenMeshAudit.maximum!=0||world.SpleenMotionActive||world.SpleenPosition!=initialSpleenPosition||!world.PediclesConnected||JsonUtility.ToJson(CaptureProgress())!=restoreSpleenRecord)throw new Exception("Exposure restore retained transient spleen deformation or pose");
            Refresh();SelectTool(5);start=world.TargetScreenPoint(0);HandlePointer(new PointerSample(start,true,true,false));for(int i=1;i<=60;i++){world.ShowToolDrag(start,Vector2.Lerp(start,end,i/60f),0);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);}
            heldOrgan=world.SpleenMeshAudit;if(heldOrgan.maximum<=0||!world.PediclesConnected)throw new Exception("Exposure retry after restore failed");
            Debug.Log("DCL_EXPOSURE_RESTORE_SELF_TEST PASS invalidPreserved=true validCleared=true retry=true vesselsConnected=true recordPreserved=true gpu=false");
            var heldPosition=world.SpleenPosition;SelectTool(7);
            if(world.SpleenPosition!=heldPosition)throw new Exception("Cancelled spleen pose snapped on release");
            world.TickSpleenMotion(Time.fixedDeltaTime);SelectTool(5);WaitForVisibleSpleen();var regrabPosition=world.SpleenPosition;
            var regrab=world.TargetScreenPoint(0);HandlePointer(new PointerSample(regrab,true,true,false));world.ShowToolDrag(regrab,regrab,0);
            if(world.SpleenPosition!=regrabPosition)throw new Exception("Spleen regrab snapped its position before="+regrabPosition.ToString("R")+" after="+world.SpleenPosition.ToString("R")+" target="+forcepsGesture+" status="+StatusMessage);
            if(world.SpleenGrabSurfaceError>SurgeryProfile.Load().Get("needle.float_tolerance","m")||world.SpleenToolContactError>SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Re-grab forceps did not follow the already-deformed spleen vertex");
            SelectTool(7);
            float previousDistance=Vector3.Distance(world.SpleenPosition,initialSpleenPosition),returnTolerance=SurgeryProfile.Load().Get("needle.float_tolerance","m");
            for(int i=0;i<400&&world.SpleenMotionActive;i++)
            {
                world.TickSpleenMotion(Time.fixedDeltaTime);float distance=Vector3.Distance(world.SpleenPosition,initialSpleenPosition);
                if(distance>previousDistance+returnTolerance||!world.PediclesConnected)throw new Exception("Spleen return moved away or disconnected vessels");previousDistance=distance;
            }
            var releasedOrgan=world.SpleenMeshAudit;
            if(world.SpleenMotionActive||!releasedOrgan.finite||releasedOrgan.maximum>=heldOrgan.maximum||!world.PediclesConnected)throw new Exception("Cancelled spleen drag did not recover with connected vessels");
            if(CompletedActions!=0||world.SpleenSupported)throw new Exception("Cancelled deposit earned support");
            SelectTool(5);start=world.TargetScreenPoint(0);
            end=world.SupportScreenPoint+Vector2.up*(SurgeryProfile.Load().Get("target.acquire_radius","px")+world.StrokeTravelPixels);
            HandlePointer(new PointerSample(start,true,true,false));HandlePointer(new PointerSample(end,false,false,true));
            if(CompletedActions!=0||world.SpleenSupported)throw new Exception("Off-centre release earned support");
            WaitForVisibleSpleen();
            start=world.TargetScreenPoint(0);end=world.SupportScreenPoint;var camera=world.CameraPosition;
            HandlePointer(new PointerSample(start,true,true,false));
            if(forcepsGesture!=0)throw new Exception("Deposit guide did not start a surface gesture: "+StatusMessage);
            for(int i=1;i<=20;i++){world.ShowToolDrag(start,Vector2.Lerp(start,end,i/20f),0);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);}
            if(world.SpleenMeshAudit.maximum<=0)throw new Exception("Deposit did not begin with a deformed spleen");
            HandlePointer(new PointerSample(end,false,false,true));
            for(int i=0;i<400&&CompletedActions==0;i++)world.TickSpleenMotion(Time.fixedDeltaTime);
            if(world.PadStainWrong||CompletedActions!=1||!world.SpleenSupported||world.SpleenPosition!=world.SupportedSpleenPosition||world.CameraPosition!=camera||!world.PediclesConnected)throw new Exception("Supported deposit or vessel connection failed");world.VerifySupportedSpleenClearance();world.CheckPedicleSurfaceAnchors();
            for(int i=0;i<400&&world.SpleenMotionActive;i++){world.TickSpleenMotion(Time.fixedDeltaTime);if(i%10==0||!world.SpleenMotionActive)world.VerifySupportedSpleenClearance();}
            if(world.SpleenMotionActive||!world.PediclesConnected)throw new Exception("Supported spleen failed to settle with connected vessels");
            var supportedSag=world.SpleenMeshAudit;if(!supportedSag.finite||supportedSag.maximum<=SurgeryProfile.Load().Get("needle.float_tolerance","m"))throw new Exception("Supported spleen lost its gravity response");
            Debug.Log("DCL_SUPPORTED_MOTION_SELF_TEST PASS deformed-deposit=true sampled-clearance=true vessels-connected=true settled=true");
            var supportedSave=CaptureProgress();string supportedRestoreRecord=JsonUtility.ToJson(supportedSave);var invalidSupported=CaptureProgress();invalidSupported.stage=-1;var supportedPosition=world.SpleenPosition;var supportedOffset=world.SpleenMeshAudit.maximum;
            if(RestoreProgress(invalidSupported)||world.SpleenPosition!=supportedPosition||world.SpleenMeshAudit.maximum!=supportedOffset||!world.PediclesConnected||JsonUtility.ToJson(CaptureProgress())!=supportedRestoreRecord)throw new Exception("Invalid supported restore changed spleen or record");
            if(!RestoreProgress(supportedSave))throw new Exception("Valid supported restore rejected");Refresh();SelectTool(5);
            if(!world.SpleenSupported||world.SpleenPosition!=world.SupportedSpleenPosition||!world.PediclesConnected||JsonUtility.ToJson(CaptureProgress())!=supportedRestoreRecord)throw new Exception("Supported restore lost pose, vessels or record");world.VerifySupportedSpleenClearance();
            Debug.Log("DCL_SUPPORTED_RESTORE_SELF_TEST PASS invalidPreserved=true supportedPose=true vesselsConnected=true recordPreserved=true gpu=false");
            if(string.IsNullOrEmpty(resumeTestPath))throw new Exception("Cross-state spleen resume fixture path missing");
            File.WriteAllText(resumeTestPath,restoreSpleenRecord);Resume();
            if(world.PadStainWrong||StatusMessage==ResumeFailureMessage||world.SpleenSupported||world.SpleenPosition!=initialSpleenPosition||world.SpleenMeshAudit.maximum!=0||!world.PediclesConnected||JsonUtility.ToJson(CaptureProgress())!=restoreSpleenRecord)throw new Exception("Supported-to-unsupported resume retained pose, deformation or record");
            File.WriteAllText(resumeTestPath,supportedRestoreRecord);Resume();
            if(world.PadStainWrong||StatusMessage==ResumeFailureMessage||!world.SpleenSupported||world.SpleenPosition!=world.SupportedSpleenPosition||!world.PediclesConnected||!world.SpleenMotionActive||JsonUtility.ToJson(CaptureProgress())!=supportedRestoreRecord)throw new Exception("Unsupported-to-supported resume lost pose, vessels or record");world.VerifySupportedSpleenClearance();SelectTool(5);
            Debug.Log("DCL_CROSS_STATE_SPLEEN_RESUME_SELF_TEST PASS supportedToUnsupported=true unsupportedToSupported=true refresh=true vesselsConnected=true recordPreserved=true gpu=false");
            var failureRecord=JsonUtility.ToJson(CaptureProgress());var failureStart=world.TargetScreenPoint(1);var failureEnd=world.SupportScreenPoint;
#if DCL_UI_INPUT_PROBE
            SurgeryUI.PointerOverUIProbe=p=>p==failureEnd;
            try{HandlePointer(new PointerSample(failureStart,true,true,false));if(forcepsGesture!=1)throw new Exception("UI crossing probe failed to grab supported spleen");HandlePointer(new PointerSample(Vector2.Lerp(failureStart,failureEnd,0.5f),true,false,false));world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);var beforeUI=world.SpleenPosition;var beforeUIVertices=world.SpleenVerticesForTest;HandlePointer(new PointerSample(failureEnd,true,false,false));var afterUIVertices=world.SpleenVerticesForTest;if(beforeUIVertices.Length!=afterUIVertices.Length)throw new Exception("Supported spleen changed mesh size on UI entry");for(int vertex=0;vertex<beforeUIVertices.Length;vertex++)if(!beforeUIVertices[vertex].Equals(afterUIVertices[vertex]))throw new Exception("Supported spleen changed mesh on UI entry");if(forcepsGesture>=0||world.SpleenPosition!=beforeUI||!world.PediclesConnected||!float.IsPositiveInfinity(world.SpleenGrabSurfaceError)||JsonUtility.ToJson(CaptureProgress())!=failureRecord)throw new Exception("Supported spleen drag continued through UI surface");HandlePointer(new PointerSample(failureStart,true,false,false));HandlePointer(new PointerSample(failureStart,false,false,true));if(forcepsGesture>=0||!world.PediclesConnected||JsonUtility.ToJson(CaptureProgress())!=failureRecord)throw new Exception("Supported spleen UI cancel restarted or earned progress");}
            finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();}Debug.Log("DCL_SUPPORTED_SPLEEN_UI_CANCEL_SELF_TEST PASS contactReleased=true heldNoRestart=true vesselsConnected=true recordsPreserved=true syntheticUI=true");
            var postCancelGuide=world.StepGuidePath(out _,out _);if(postCancelGuide.Length!=2)throw new Exception("No supported guide after UI cancel");HandlePointer(new PointerSample(postCancelGuide[0],true,true,false));if(forcepsGesture!=1)throw new Exception("Post-UI normal regrab failed: "+StatusMessage);for(int i=1;i<=20;i++){world.ShowToolDrag(postCancelGuide[0],Vector2.Lerp(postCancelGuide[0],postCancelGuide[1],i/20f),1);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);}HandlePointer(new PointerSample(postCancelGuide[1],false,false,true));if(CompletedActions!=2||!world.SpleenSupported||!world.PediclesConnected)throw new Exception("Post-UI normal completion failed: "+StatusMessage);
            Debug.Log("DCL_SUPPORTED_UI_RETRY_COMPLETE_SELF_TEST PASS noRestore=true completed=true vesselsConnected=true syntheticUI=true");
            if(!RestoreProgress(supportedSave))throw new Exception("Supported UI failure fixture restore failed");Refresh();SelectTool(5);failureStart=world.TargetScreenPoint(1);failureEnd=world.SupportScreenPoint;SurgeryUI.PointerOverUIProbe=p=>p==failureEnd;
            try{HandlePointer(new PointerSample(failureStart,true,true,false));if(forcepsGesture!=1)throw new Exception("UI failure fixture failed to grab");HandlePointer(new PointerSample(Vector2.Lerp(failureStart,failureEnd,0.5f),true,false,false));world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);HandlePointer(new PointerSample(failureEnd,true,false,false));HandlePointer(new PointerSample(failureStart,false,false,true));if(forcepsGesture>=0||JsonUtility.ToJson(CaptureProgress())!=failureRecord||!world.PediclesConnected)throw new Exception("UI failure fixture changed progress");}finally{SurgeryUI.PointerOverUIProbe=null;CancelGesture();}
#endif
            failureStart=world.TargetScreenPoint(1);failureEnd=world.SupportScreenPoint;
            HandlePointer(new PointerSample(failureStart,true,true,false));if(forcepsGesture!=1)throw new Exception("Supported regrab after UI cancel failed: "+StatusMessage);world.ShowToolDrag(failureStart,failureEnd,1);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);
            Debug.Log("DCL_EXPECTED_SUPPORTED_HILUM_FAILURE_SELF_TEST invalid timestep follows");world.TickSpleenMotion(float.NaN);
            if(!world.SpleenMotionActive||!world.SpleenSupported||!world.PediclesConnected||!float.IsPositiveInfinity(world.SpleenGrabSurfaceError)||!StatusMessage.Contains("다시 시도")||JsonUtility.ToJson(CaptureProgress())!=failureRecord)throw new Exception("Supported spleen failure did not preserve state and restart recovery");
            world.ShowToolDrag(failureStart,failureEnd,1);if(!float.IsPositiveInfinity(world.SpleenGrabSurfaceError))throw new Exception("Failed supported grab reattached before release");
            HandlePointer(new PointerSample(failureEnd,false,false,true));if(CompletedActions!=1||!StatusMessage.Contains("완료하지 않았습니다"))throw new Exception("Failed supported grab earned progress");
            for(int i=0;i<400&&world.SpleenMotionActive;i++){world.TickSpleenMotion(Time.fixedDeltaTime);if(i%10==0||!world.SpleenMotionActive)world.VerifySupportedSpleenClearance();}
            if(world.SpleenMotionActive||!world.PediclesConnected||world.SpleenMeshAudit.maximum<=returnTolerance||JsonUtility.ToJson(CaptureProgress())!=failureRecord)throw new Exception("Supported spleen failure did not recover gravity response and record");
            Debug.Log("DCL_SUPPORTED_HILUM_FAILURE_SELF_TEST PASS failed-input-blocked=true gravity-recomputed=true clearance=true vessels=true record-preserved=true");
            var supportedRecord=JsonUtility.ToJson(CaptureProgress());var beforeHilum=world.SpleenVerticesForTest;var hilumStart=world.TargetScreenPoint(1);var hilumEnd=world.SupportScreenPoint;
            HandlePointer(new PointerSample(hilumStart,true,true,false));world.ShowToolDrag(hilumStart,hilumStart,1);
            float hilumOffset=world.SpleenSelectionScreenError(hilumStart);if(!float.IsFinite(hilumOffset)||world.SpleenGrabSurfaceError>returnTolerance||world.SpleenToolContactError>returnTolerance)throw new Exception("Supported spleen grab lost its initial selected surface");
            if(!world.SupportedSpleenDragPoint(hilumEnd,out var dragBefore))throw new Exception("Supported spleen drag plane unavailable");
            world.ShowToolDrag(hilumStart,hilumEnd,1);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);world.ShowToolDrag(hilumStart,hilumEnd,1);
            if(!world.SupportedSpleenDragPoint(hilumEnd,out var dragAfter)||Vector3.Distance(dragBefore,dragAfter)>returnTolerance)throw new Exception("Supported spleen drag target shifted with its deformation");
            if(world.SpleenGrabSurfaceError>returnTolerance||world.SpleenToolContactError>returnTolerance||!world.PediclesConnected)throw new Exception("Supported spleen grab lost its selected surface or vessel connection");
            var duringHilum=world.SpleenVerticesForTest;bool hilumMoved=false;for(int i=0;i<beforeHilum.Length;i++)if(Vector3.Distance(beforeHilum[i],duringHilum[i])>returnTolerance){hilumMoved=true;break;}
            if(!hilumMoved)throw new Exception("Supported spleen did not respond to the hilum drag");world.VerifySupportedSpleenClearance();
            int spleenTensionBefore=SurgeryHaptics.Count(DigitalCadeva.Haptics.HapticEventKind.Tension);world.SetSpleenLimitBlockedForTest(true);HandlePointer(new PointerSample(hilumEnd,true,false,false));
            bool spleenTension=SurgeryHaptics.Hub==null||SurgeryHaptics.Count(DigitalCadeva.Haptics.HapticEventKind.Tension)>spleenTensionBefore;world.SetSpleenLimitBlockedForTest(false);
            if(!spleenTension)throw new Exception("Blocked spleen hold did not publish Tension");Debug.Log("DCL_SPLEEN_TENSION_SELF_TEST PASS forcedBlock=true tension=true solverLimit=false");
            SelectTool(7);if(CompletedActions!=1||!world.SpleenSupported||JsonUtility.ToJson(CaptureProgress())!=supportedRecord)throw new Exception("Cancelled supported grab changed progress");
            for(int i=0;i<400&&world.SpleenMotionActive;i++){world.TickSpleenMotion(Time.fixedDeltaTime);if(i%10==0||!world.SpleenMotionActive)world.VerifySupportedSpleenClearance();}
            if(world.SpleenMotionActive||!world.PediclesConnected)throw new Exception("Cancelled supported grab did not settle with connected vessels");
            Debug.Log("DCL_SUPPORTED_HILUM_CANCEL_SELF_TEST PASS surface-contact=true motion=true clearance=true vessels=true record-preserved=true selectionScreenOffsetPx="+hilumOffset.ToString("R")+" physical-validation=false");
            ToggleAnatomy();ToggleAnatomy();if(!world.SpleenSupported||world.SpleenPosition!=world.SupportedSpleenPosition)throw new Exception("Anatomy toggle released supported spleen");
            var saved=CaptureProgress();if(string.IsNullOrEmpty(resumeTestPath))throw new Exception("Supported resume fixture path missing");File.WriteAllText(resumeTestPath,JsonUtility.ToJson(saved));
            Restart();if(world.SupportVisible||world.SpleenSupported)throw new Exception("Support leaked to home");
            Resume();if(StatusMessage==ResumeFailureMessage)throw new Exception("Supported practice file rejected");
            if(world.PadStainWrong||!world.SpleenSupported||CompletedActions!=1||!world.PediclesConnected)throw new Exception("Restore lost support");
            if(!world.SpleenMotionActive)throw new Exception("Restored supported spleen did not restart gravity response");
            world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);if(!world.SpleenMotionActive)throw new Exception("Supported spleen froze after only one still frame");
            for(int i=0;i<400&&world.SpleenMotionActive;i++){world.TickSpleenMotion(Time.fixedDeltaTime);if(i%10==0||!world.SpleenMotionActive)world.VerifySupportedSpleenClearance();}
            if(world.SpleenMotionActive||!world.PediclesConnected||world.SpleenMeshAudit.maximum<=returnTolerance)throw new Exception("Restored supported gravity response did not settle");
            Debug.Log("DCL_SUPPORTED_RESUME_SELF_TEST PASS temporary-file=true public-resume=true gravity-recomputed=true sampled-clearance=true vessels-connected=true");
            SelectTool(5);var hilumGuide=world.StepGuidePath(out _,out _);if(hilumGuide.Length!=2)throw new Exception("Supported hilum guide missing");hilumStart=hilumGuide[0];hilumEnd=hilumGuide[1];beforeHilum=world.SpleenVerticesForTest;
            HandlePointer(new PointerSample(hilumStart,true,true,false));for(int i=1;i<=20;i++){world.ShowToolDrag(hilumStart,Vector2.Lerp(hilumStart,hilumEnd,i/20f),1);world.TickSpleenMotion(Time.fixedDeltaTime,Vector3.zero);if(i%5==0)world.VerifySupportedSpleenClearance();}
            duringHilum=world.SpleenVerticesForTest;hilumMoved=false;for(int i=0;i<beforeHilum.Length;i++)if(Vector3.Distance(beforeHilum[i],duringHilum[i])>returnTolerance){hilumMoved=true;break;}
            if(!hilumMoved||!world.PediclesConnected)throw new Exception("Supported hilum retry did not deform with connected vessels");
            HandlePointer(new PointerSample(hilumEnd,false,false,true));if(CompletedActions!=2||!world.SpleenSupported||!world.PediclesConnected)throw new Exception("Supported hilum pointer completion failed: "+StatusMessage);
            Debug.Log("DCL_SUPPORTED_HILUM_POINTER_SELF_TEST PASS retry=true mesh-motion=true supported=true vessels=true completed=true physical-validation=false");
            AdvanceSelfTest();if(world.PadStainWrong||StageIndex!=8||!world.SpleenSupported||!world.SupportVisible||!world.PediclesConnected)throw new Exception("Advance lost supported exposure");
            Back();if(StageIndex!=7||!world.SpleenSupported||CompletedActions!=RequiredActions)throw new Exception("Back lost supported exposure");
            AdvanceSelfTest();AdvanceSelfTest();if(StageIndex!=9||!world.SpleenSupported||!world.PediclesConnected)throw new Exception("Division started without support");
            // The placed organ-side clamps hold their vessels: the jaws' centre line passes within the vessel's half width at the hilum and stays out of the spleen.
            bool clampFits=world.OrganClampFitForTest(false,out int clampCount,out string clampReport),liftedFits=world.OrganClampFitForTest(true,out _,out string liftedReport);
            Debug.Log("DCL_ORGAN_CLAMP_FIT placed"+clampReport+" | full-width-above"+liftedReport);
            if(clampCount!=HilarBranchCount||!clampFits)throw new Exception("Organ clamps do not hold their vessels");
            if(liftedFits)throw new Exception("Organ clamp check accepted clamps above their vessels");
            float retractorGap=world.OrganClampRetractorGapForTest(out string gapReport);Debug.Log("DCL_ORGAN_CLAMP_RETRACTOR gap"+gapReport);
            if(!(retractorGap>0))throw new Exception("An organ clamp lies across the retractor");
            Debug.Log("DCL_ORGAN_CLAMP_SELF_TEST PASS all-placed,vessel-between-jaws,clear-of-spleen,raised-placement-rejected clinicalValidation=false");
            for(int i=0;i<RequiredActions;i++){TryAction(i,ExpectedTool);if(i+1<RequiredActions&&!world.SpleenSupported)throw new Exception("Specimen removed before final division");}
            if(!world.SpleenRemoved||world.SpleenSupported||world.SupportVisible)throw new Exception("Final specimen transfer failed");
            Debug.Log("DCL_SURGEON_SUPPORT_SELF_TEST PASS side-presets,deposit-order,cancel,off-centre,real-pointer,no-pan,anatomy,restore,back,assisted-next,pedicle-connection,final-division");
        }
    }
}
