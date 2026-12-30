using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Lavage of the abdomen in stage 10 (SurgeryWorld.Lavage): optional, not judged, not saved. A press never counts as an error.
    public sealed partial class SurgerySession
    {
        bool lavaging;
        bool BeginLavage(Vector2 position)
        {
            if(StageIndex!=10||IsHome||IsComplete||SelectedTool!=SalineBowl&&SelectedTool!=SuctionTip)return false;
            if(HemostasisActive){StatusMessage=IsPractice?"피가 나는 동안에는 씻지 않습니다. 먼저 지혈하세요.":"";Changed?.Invoke();return true;}
            lavaging=world.LavageReaches(position);if(lavaging)world.Lavage(SelectedTool==SalineBowl?1:-1,position);return true;
        }
        // Pour, level up; draw off, dry again; the actions, the errors and the save do not change. A new bleed sends the fluid away.
        void LavageForTest()
        {
            int errors=Errors,actions=CompletedActions;string saved=JsonUtility.ToJson(CaptureProgress());var at=world.StumpScreenPoint(0);
            void Hold(int tool,float seconds){SelectTool(tool);HandlePointer(new PointerSample(at,true,true,false));for(float t=0;t<seconds;t+=.1f)world.TickLavage(.1f);}
            void Release()=>HandlePointer(new PointerSample(at,false,false,true));
            Hold(SalineBowl,1);float some=world.LavageFill;Release();world.TickLavage(1);float still=world.LavageFill;Hold(SalineBowl,30);float full=world.LavageFill;Release();
            Hold(SuctionTip,1);float less=world.LavageFill;Hold(SuctionTip,30);float dry=world.LavageFill;Release();SelectTool(0);
            if(!(some>0&&some<1&&still==some&&full==1&&less<1&&less>0&&dry==0))throw new Exception("Lavage level wrong: "+some+" "+still+" "+full+" "+less+" "+dry);
            if(Errors!=errors||CompletedActions!=actions||JsonUtility.ToJson(CaptureProgress())!=saved)throw new Exception("Lavage changed the record");
            Debug.Log("DCL_LAVAGE_SELF_TEST PASS pour=up suction=dry actions="+actions+" errors="+errors+" save=identical");
        }
    }
}
