using UnityEngine;

namespace DCL.Surgery
{
    // Stages that follow each other without a button (user 2026-12-26 "끊김 없는 진행"): 8 to 9 and 11 to 12 to 13. When a part is finished, the
    // tool of the next part taken from the dock starts it. Practice lights that tool; the exam only says that the part is finished.
    // "다음 단계" stays in the stage guide foldout as the way out. Stage numbers, saves and the report do not change.
    public sealed partial class SurgerySession
    {
        public bool FlowStage=>StageIndex==8||StageIndex==11||StageIndex==12;
        public bool AtBorder=>FlowStage&&!IsHome&&CanAdvance&&!CurrentHilarBleeding;
        public int NextStageTool=>StageIndex==8?7:(StageIndex==11?SubcutaneousSuture:SkinSuture).phase>=SuturePhase.Cut?7:8;
        string BorderNotice=>IsPractice?"이 과정을 마쳤습니다. 다음 도구: "+ToolNames[NextStageTool]+". 도구를 집으면 다음 과정이 시작됩니다.":"이 과정을 마쳤습니다. 다음 과정에 쓸 도구를 집으면 이어집니다.";
        // A replay takes the recorded "advance" instead, so traces from before this change replay as they were made.
        bool walking,startAfterTailCut,crossing;HilarKnot missedTie;
        bool Flows=>!selfTesting&&!crossing&&(!replayingInput||walking);
        void StartNextStage(int tool)
        {
            startAfterTailCut=false;Vector3 orbit=world.CameraOrbit,focus=world.CameraFocus;string view=world.CurrentView;
            // One border at a time: after going back, the next part can be finished too.
            crossing=true;try{Advance();SelectTool(tool);}finally{crossing=false;}world.EaseViewFrom(orbit,focus,view);
            StatusMessage="다음 과정: "+StageTitle+(IsPractice?" · "+CurrentActionLabel:"");Changed?.Invoke();
        }
        // True when the tool was dealt with here. The last tie of stage 8 is still open while its ends are uncut: the scissors are then for them.
        bool TakeToolAtBorder(int tool)
        {
            if(!AtBorder||!Flows)return false;
            if(tool==NextStageTool&&!(StageIndex==8&&knot!=null)){StartNextStage(tool);return true;}
            bool own=StageIndex==8?tool==0||tool>=5&&tool<=7||tool==Sealer:tool==5||tool==7||tool==8;
            if(own||tool<0)return false;
            CancelGesture();StatusMessage=BorderNotice;Changed?.Invoke();return true;
        }
        // A press in the field after the last act of a part: with the next tool in hand it starts the next part, with another one it says what to do.
        // Neither counts as an error.
        bool PressAtBorder(Vector2 position)
        {
            if(!AtBorder||!Flows||!world.PointerInField(position))return false;
            // One press beside the ends of the open last tie does not cost the learner that cut; in practice the second one leaves them uncut.
            if(knot!=null&&IsPractice&&SelectedTool==7&&missedTie!=knot){missedTie=knot;StatusMessage="실 꼬리를 자르지 않았습니다. 꼬리를 자르세요. 한 번 더 누르면 자르지 않고 다음 과정으로 넘어갑니다.";Changed?.Invoke();}
            else if(SelectedTool==NextStageTool)StartNextStage(SelectedTool);else{StatusMessage=BorderNotice;Changed?.Invoke();}
            capturingField=true;return true;
        }
        // The scissors that cut the ends of the last tie are also the tool of stage 9: it follows by itself once the button is up.
        void TickFlow()
        {
            if(!startAfterTailCut)return;
            if(!AtBorder||StageIndex!=8||knot!=null||!Flows){startAfterTailCut=false;return;}
            if(!PointerPressed&&!world.SealCloseActive&&!world.SpleenMotionActive)StartNextStage(NextStageTool);
        }
    }
}
