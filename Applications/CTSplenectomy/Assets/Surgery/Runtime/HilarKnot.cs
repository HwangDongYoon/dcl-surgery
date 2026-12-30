using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Knot judgement for one hilar hand tie (surgery lecture B6, user 2026-11-23 option A). Warnings only: nothing here rejects an action.
    // Throw count and tag length come from the study deck only (engineering/provisional profile values).
    public sealed class HilarKnot
    {
        public readonly int branch,loop;
        public int Throws{get;private set;}
        public bool Granny{get;private set;}
        public bool TagCut{get;private set;}
        int lastSide;
        public int LastSide=>lastSide;

        public HilarKnot(int branch,int loop,int firstSide){if(firstSide!=1&&firstSide!=-1)throw new ArgumentException("Knot side");this.branch=branch;this.loop=loop;Throws=1;lastSide=firstSide;}

        // First pull: offOpposite is the angle between the pull and the direction straight away from the support end.
        public static string PullWarning(float offOpposite,float tolerance,float pull,float support,float balance)
        {
            string a=offOpposite>tolerance?"실을 보조 손과 반대 방향으로 당기세요(어긋남 "+Mathf.RoundToInt(offOpposite)+"°).":null;
            string b=Mathf.Abs(pull-support)>balance?"양쪽 실을 같은 힘으로 당기세요(보조 "+Mathf.RoundToInt(support*100)+"% · 당김 "+Mathf.RoundToInt(pull*100)+"%).":null;
            return a==null?b:b==null?a:a+" "+b;
        }

        // A further throw; the same side twice in a row makes a granny knot instead of a square knot.
        public string AddThrow(int side)
        {
            if(side!=1&&side!=-1)throw new ArgumentException("Knot side");
            Throws++;bool same=side==lastSide;lastSide=side;if(!same)return null;Granny=true;
            return "같은 방향으로 연달아 던졌습니다(그래니 매듭). 방향을 번갈아 던지세요.";
        }

        public string CutTag(float metres,float min,float max)
        {
            TagCut=true;string length=(metres*1000).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+" mm";
            return metres<min||metres>max?"실 꼬리 "+length+" · 권장 "+(min*1000).ToString("0.#")+"~"+(max*1000).ToString("0.#")+" mm.":null;
        }

        // When the knot is left (next action or stage change): too few throws warns.
        public string FinishWarning(int minimum)=>Throws<minimum?"매듭을 "+Throws+"번만 던졌습니다. 최소 "+minimum+"번 교대로 던지세요.":null;

        internal static void SelfTest()
        {
            void Check(bool ok,string what){if(!ok)throw new Exception("Knot judgement self-test: "+what);}
            Check(PullWarning(10,30,0.6f,0.6f,0.15f)==null,"aligned equal pull warns");
            Check(PullWarning(40,30,0.6f,0.6f,0.15f)!=null,"off-axis pull silent");
            Check(PullWarning(10,30,0.8f,0.6f,0.15f)!=null,"unequal pull silent");
            var k=new HilarKnot(0,1,1);Check(k.AddThrow(-1)==null&&k.AddThrow(1)==null&&!k.Granny,"alternating throws flagged");
            Check(k.FinishWarning(4)!=null,"three throws accepted as enough");Check(k.AddThrow(1)!=null&&k.Granny,"granny not flagged");
            Check(k.Throws==4&&k.FinishWarning(4)==null,"four throws still warn");
            Check(k.CutTag(0.0035f,0.003f,0.004f)==null&&k.TagCut,"in-range tag warns");Check(k.CutTag(0.008f,0.003f,0.004f)!=null,"long tag silent");
            Debug.Log("DCL_KNOT_JUDGEMENT_SELF_TEST PASS warningsOnly=true opposite=true balance=true granny=true throws=true tag=true");
        }
    }
}
