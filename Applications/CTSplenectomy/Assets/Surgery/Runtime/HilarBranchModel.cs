using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Per-branch hilar substeps. Stage 8 owns Expose..TieSecond, stage 9 owns Divide and Verify.
    public enum HilarSubstep { Expose, Identify, Dissect, Clamp, PassFirst, TieFirst, PassSecond, TieSecond, Divide, Verify }
    public enum HilarOutcome { Accepted, Rejected, Consequence }

    // Engineering teaching thresholds, not clinical measurements. Supplied from the guarded profile registry.
    [Serializable] public struct HilarRules
    {
        public float exposeTensionMin,exposeTensionMax,tissueTearTension;
        public float dissectWindowMin,dissectVesselClearance;
        public float tieTensionMin,tieTensionMax;
        public float ligatureSpacingMin,cuffLengthMin; // metres along the vessel
        public bool Valid()
        {
            foreach(var value in new[]{exposeTensionMin,exposeTensionMax,tissueTearTension,dissectWindowMin,dissectVesselClearance,tieTensionMin,tieTensionMax,ligatureSpacingMin,cuffLengthMin})if(!float.IsFinite(value)||value<0)return false;
            return exposeTensionMin<exposeTensionMax&&exposeTensionMax<=tissueTearTension&&tissueTearTension<=1&&tieTensionMin<tieTensionMax&&tieTensionMax<=1&&dissectWindowMin>0&&ligatureSpacingMin>0&&cuffLengthMin>0;
        }
    }

    // One learner gesture, measured by the world. Unused fields stay at default for a given substep.
    public struct HilarAttempt
    {
        public int tool;
        public float tension;          // 0..1 from TissueTether or the tie drag
        public float window;           // dissected window size, metres
        public float vesselClearance;  // closest tool-tip to vessel distance during dissection, metres
        public bool splenicSide;       // identification chose the splenic (not pancreatic) branch
        public float position;         // 0 patient origin .. 1 splenic hilum, along the vessel centreline
        public float vesselLength;     // metres; converts position differences into spacing and cuff lengths
        public bool encircled;         // forceps carried the ligature end behind the vessel to the far side
        public bool clampPerpendicular;
    }

    // Educational 1D vessel: centreline between the patient-side origin and the splenic hilum. Not CT-derived.
    public sealed class HilarVesselRod
    {
        public readonly Vector3[] Centreline;
        public readonly float Radius;
        public readonly float Length;
        readonly float[] cumulative;
        public HilarVesselRod(Vector3 origin,Vector3 hilum,Vector3 bow,int samples,float radius)
        {
            if(samples<2||!float.IsFinite(radius)||radius<=0)throw new ArgumentException("Invalid vessel rod");
            Centreline=new Vector3[samples];cumulative=new float[samples];Radius=radius;
            for(int i=0;i<samples;i++){float t=(float)i/(samples-1);Centreline[i]=Vector3.Lerp(origin,hilum,t)+bow*(4*t*(1-t));if(i>0)cumulative[i]=cumulative[i-1]+Vector3.Distance(Centreline[i-1],Centreline[i]);}
            Length=cumulative[samples-1];if(!float.IsFinite(Length)||Length<=0)throw new ArgumentException("Degenerate vessel rod");
        }
        public float Arc(float position)=>Mathf.Clamp01(position)*Length;
        public Vector3 Point(float position)
        {
            float target=Arc(position);int i=1;while(i<cumulative.Length-1&&cumulative[i]<target)i++;
            float span=cumulative[i]-cumulative[i-1];return Vector3.Lerp(Centreline[i-1],Centreline[i],span>0?(target-cumulative[i-1])/span:0);
        }
        // Closest distance from a tool-tip capsule (segment a-b, radius r) to the vessel surface.
        public float Clearance(Vector3 a,Vector3 b,float toolRadius)=>PolylineClearance(Centreline,Radius,a,b,toolRadius);
        // Surface clearance between a tool segment a-b (radius toolRadius) and any vessel centreline polyline of the given radius.
        public static float PolylineClearance(Vector3[] line,float radius,Vector3 a,Vector3 b,float toolRadius)
        {
            if(line==null||line.Length<2)throw new ArgumentException("Vessel line needs two points");
            float best=float.PositiveInfinity;for(int i=1;i<line.Length;i++)best=Mathf.Min(best,SegmentDistance(a,b,line[i-1],line[i]));
            return best-radius-toolRadius;
        }
        // Per-point surface radii (one per line point); each segment uses the larger of its end radii, so a local bulge is never undercut.
        public static float PolylineClearance(Vector3[] line,float[] radii,Vector3 a,Vector3 b,float toolRadius)
        {
            if(line==null||line.Length<2||radii==null||radii.Length!=line.Length)throw new ArgumentException("Vessel line needs two points and one radius per point");
            float best=float.PositiveInfinity;for(int i=1;i<line.Length;i++)best=Mathf.Min(best,SegmentDistance(a,b,line[i-1],line[i])-Mathf.Max(radii[i-1],radii[i]));
            return best-toolRadius;
        }
        static float SegmentDistance(Vector3 p1,Vector3 q1,Vector3 p2,Vector3 q2)
        {
            Vector3 d1=q1-p1,d2=q2-p2,r=p1-p2;float a=Vector3.Dot(d1,d1),e=Vector3.Dot(d2,d2),f=Vector3.Dot(d2,r),s,t;
            if(a<=1e-12f&&e<=1e-12f)return r.magnitude;
            if(a<=1e-12f){s=0;t=Mathf.Clamp01(f/e);}
            else{float c=Vector3.Dot(d1,r);if(e<=1e-12f){t=0;s=Mathf.Clamp01(-c/a);}else{float b=Vector3.Dot(d1,d2),denom=a*e-b*b;s=denom!=0?Mathf.Clamp01((b*f-c*e)/denom):0;t=(b*s+f)/e;if(t<0){t=0;s=Mathf.Clamp01(-c/a);}else if(t>1){t=1;s=Mathf.Clamp01((b-c)/a);}}}
            return Vector3.Distance(p1+d1*s,p2+d2*t);
        }
    }

    [Serializable] public class SavedHilarBranch{public int done;public float firstTie=-1,secondTie=-1,cut=-1;public bool bleeding,looseTie,damaged,religated,vesselSealed,cutEarly,secureTie;public float clampedAt=-1;}

    // Ordered per-branch state. Guided practice rejects mistakes; independent practice records them as consequences.
    public sealed class HilarBranch
    {
        public const int SubstepCount=10,ControlSubsteps=8,DivisionSubsteps=2;
        // Normalized vessel positions used when a gesture or assisted completion has no measured placement yet.
        public const float DefaultFirstTie=0.35f,DefaultSecondTie=0.5f,DefaultCut=0.75f;
        public int Done{get;private set;}
        public float FirstTie{get;private set;}=-1;
        public float SecondTie{get;private set;}=-1;
        public float Cut{get;private set;}=-1;
        public bool Bleeding{get;private set;}
        public bool LooseTie{get;private set;}
        // At least one tie was pulled within the band. One such tie holds the vessel when it is cut (user 2026-12-29: blood follows what the surgeon does).
        public bool SecureTie{get;private set;}
        // Where a hemostat was closed on the patient's side of a bleeding vessel; -1 without one. It stops the blood until it is opened or the vessel is tied.
        public float ClampedAt{get;private set;}=-1;
        public int Ties=>Sealed?0:(FirstTie>=0?1:0)+(SecondTie>=0?1:0);
        // What leaves the vessel now: nothing, a slow ooze past a loose tie, or the open vessel.
        public VesselFlow Flow=>!Bleeding||ClampedAt>=0?VesselFlow.Closed:LooseTie&&!Damaged?VesselFlow.Ooze:VesselFlow.Open;
        public bool Damaged{get;private set;}
        public bool Religated{get;private set;}
        // Vessel sealer used in place of the two passes and hand ties: FirstTie..SecondTie is the seal band.
        public bool Sealed{get;private set;}
        // Cut while the vessels were still being tied (stage 8). Going back to that stage shows this cut, and not one made in the division stage.
        public bool CutEarly{get;internal set;}
        public HilarSubstep Next=>(HilarSubstep)Mathf.Min(Done,SubstepCount-1);
        public bool Complete=>Done==SubstepCount;
        public bool Ligated=>FirstTie>=0&&SecondTie>=0;

        // Finished actions of one branch, and the next action of the branch in work. `pick` is the branch the learner took up; without it,
        // or once it is finished, the first unfinished branch is next. With branches finished in order this is the number of finished actions.
        public static int DoneIn(HashSet<int> done,int branch,int per){int n=0;for(int i=0;i<per;i++)if(done.Contains(branch*per+i))n++;return n;}
        public static int NextAction(HashSet<int> done,int branches,int per,int pick)
        {
            if(pick>=0&&pick<branches){int n=DoneIn(done,pick,per);if(n<per)return pick*per+n;}
            for(int b=0;b<branches;b++){int n=DoneIn(done,b,per);if(n<per)return b*per+n;}
            return branches*per;
        }

        // Passes use the forceps (5) through the dissected window; ties are two-hand hand ties (6, the prepared ligature held in both hands).
        public static int ToolFor(HilarSubstep step)=>step switch{HilarSubstep.Expose=>5,HilarSubstep.Identify=>0,HilarSubstep.Dissect=>5,HilarSubstep.Clamp=>5,HilarSubstep.PassFirst=>5,HilarSubstep.TieFirst=>6,HilarSubstep.PassSecond=>5,HilarSubstep.TieSecond=>6,HilarSubstep.Divide=>7,_=>0};

        public HilarOutcome Attempt(HilarSubstep step,HilarAttempt input,HilarRules rules,bool guided,out string message)
        {
            if(!rules.Valid())throw new ArgumentException("Invalid hilar rules");
            if(Complete){message="이 가지는 이미 완료되었습니다.";return HilarOutcome.Rejected;}
            // The one act independent practice does not hold back: a vessel in reach of the scissors is cut, whatever was done to it before.
            if(!guided&&step==HilarSubstep.Divide&&Cut<0&&!Ligated&&input.tool==ToolFor(step))
            {
                if(!(input.vesselLength>0)){message="혈관 길이를 알 수 없습니다.";return HilarOutcome.Rejected;}
                Cut=Mathf.Clamp01(input.position);
                // One tie on the patient's side with enough vessel left beyond it: a tight one holds, a loose one oozes.
                bool behindTie=FirstTie>=0&&!Damaged&&!Bleeding&&(Cut-FirstTie)*input.vesselLength>=rules.cuffLengthMin;
                if(behindTie&&SecureTie){Done=(int)HilarSubstep.Divide;message="한 번 묶은 혈관을 잘랐습니다. 피가 나지 않습니다.";return HilarOutcome.Accepted;}
                Bleeding=true;if(behindTie){message="묶음이 느슨해 잘린 끝에서 피가 배어 나옵니다.";return HilarOutcome.Consequence;}
                message=FirstTie>=0?"묶음이 혈관을 막지 못해 잘린 끝에서 피가 납니다.":"결찰 전에 절단해 출혈이 발생했습니다.";LooseTie=SecureTie=false;return HilarOutcome.Consequence;
            }
            if(Bleeding&&!(step==HilarSubstep.PassFirst||step==HilarSubstep.TieFirst)){message="출혈 중입니다. 환축 쪽에 다시 결찰하세요.";return HilarOutcome.Rejected;}
            if(input.tool!=ToolFor(step)){message="이 단계에는 다른 도구가 필요합니다.";return HilarOutcome.Rejected;}
            bool religation=Bleeding;
            if(!religation&&step!=Next)
            {
                message="순서가 맞지 않습니다: "+Next;return HilarOutcome.Rejected;
            }
            if(religation)return Religate(step,input,rules,out message);
            switch(step)
            {
                case HilarSubstep.Expose:
                    if(input.tension>=rules.tissueTearTension){if(guided){message="장력이 너무 큽니다. 비장을 덜 당기세요.";return HilarOutcome.Rejected;}Damaged=true;Bleeding=true;message="너무 세게 당겨 혈관이 찢어졌습니다.";return HilarOutcome.Consequence;}
                    if(input.tension<rules.exposeTensionMin||input.tension>rules.exposeTensionMax){message="혈관이 펼쳐질 만큼 비장을 알맞게 당기세요.";return HilarOutcome.Rejected;}
                    break;
                case HilarSubstep.Identify:
                    if(!input.splenicSide){message="췌장 쪽 가지입니다. 비장 쪽 가지를 고르세요.";return HilarOutcome.Rejected;}
                    break;
                case HilarSubstep.Dissect:
                    if(input.vesselClearance<rules.dissectVesselClearance){if(guided){message="혈관에 너무 가깝습니다.";return HilarOutcome.Rejected;}Damaged=true;Bleeding=true;Done++;message="박리 중 혈관이 손상되었습니다.";return HilarOutcome.Consequence;}
                    if(input.window<rules.dissectWindowMin){message="혈관 주위 창을 더 넓히세요.";return HilarOutcome.Rejected;}
                    break;
                case HilarSubstep.Clamp:
                    if(!input.clampPerpendicular){message="겸자 턱을 혈관과 수직으로 맞추세요.";return HilarOutcome.Rejected;}
                    break;
                case HilarSubstep.PassFirst:
                case HilarSubstep.PassSecond:
                    if(!input.encircled){message="실이 혈관 뒤로 통과하지 않았습니다. 겸자를 박리 창으로 넣어 실 끝을 반대편으로 빼세요.";return HilarOutcome.Rejected;}
                    break;
                case HilarSubstep.TieFirst:
                case HilarSubstep.TieSecond:
                {
                    float position=Mathf.Clamp01(input.position);
                    if(step==HilarSubstep.TieSecond&&!(input.vesselLength>0)){message="혈관 길이를 알 수 없습니다.";return HilarOutcome.Rejected;}
                    if(step==HilarSubstep.TieSecond&&Mathf.Abs(position-FirstTie)*input.vesselLength<rules.ligatureSpacingMin){message="첫 결찰과 간격을 더 두세요.";return HilarOutcome.Rejected;}
                    bool tight=input.tension>rules.tieTensionMax,slack=input.tension<rules.tieTensionMin;
                    if(guided&&(tight||slack)){message=tight?"너무 세게 조였습니다.":"매듭이 느슨합니다. 더 조이세요.";return HilarOutcome.Rejected;}
                    Damaged|=tight;LooseTie|=slack;SecureTie|=!tight&&!slack;
                    if(step==HilarSubstep.TieFirst)FirstTie=position;else SecondTie=position;
                    if(tight||slack){Done++;message="매듭 상태가 좋지 않습니다. 절단 후 확인하세요.";return HilarOutcome.Consequence;}
                    break;
                }
                case HilarSubstep.Divide:
                {
                    if(Cut>=0){Done++;message="결찰 전에 이미 절단한 가지입니다. 지혈을 확인하세요.";return HilarOutcome.Accepted;}
                    if(Sealed)
                    {
                        float at=Mathf.Clamp01(input.position);
                        if(!(input.vesselLength>0)){message="혈관 길이를 알 수 없습니다.";return HilarOutcome.Rejected;}
                        if(at<=FirstTie){message="봉합띠보다 환축 쪽입니다. 봉합띠 안에서 자르세요.";return HilarOutcome.Rejected;}
                        if(at>SecondTie){if(guided){message="봉합띠 안에서 자르세요.";return HilarOutcome.Rejected;}Cut=at;Bleeding=true;Done++;message="봉합띠 밖을 잘라 출혈이 있습니다.";return HilarOutcome.Consequence;}
                        if((at-FirstTie)*input.vesselLength<rules.cuffLengthMin){if(guided){message="봉합한 끝이 너무 짧습니다.";return HilarOutcome.Rejected;}Cut=at;Bleeding=true;Done++;message="봉합한 끝이 짧아 피가 납니다.";return HilarOutcome.Consequence;}
                        Cut=at;if(Damaged){Bleeding=true;Done++;message="자른 뒤 봉합한 끝에서 피가 납니다.";return HilarOutcome.Consequence;}
                        break;
                    }
                    float position=Mathf.Clamp01(input.position),patient=Mathf.Max(FirstTie,SecondTie);
                    if(!(input.vesselLength>0)){message="혈관 길이를 알 수 없습니다.";return HilarOutcome.Rejected;}
                    if(position<=patient){message="결찰보다 비장 쪽에서 자르세요.";return HilarOutcome.Rejected;}
                    if((position-patient)*input.vesselLength<rules.cuffLengthMin){if(guided){message="묶은 자리에서 너무 가깝게 잘랐습니다.";return HilarOutcome.Rejected;}Cut=position;Bleeding=true;LooseTie=SecureTie=false;Done++;message="커프가 짧아 결찰이 빠졌습니다.";return HilarOutcome.Consequence;}
                    Cut=position;if(LooseTie&&!SecureTie||Damaged){Bleeding=true;Done++;message=Damaged?"자른 뒤 묶은 끝에서 피가 납니다.":"묶음이 느슨해 잘린 끝에서 피가 배어 나옵니다.";return HilarOutcome.Consequence;}
                    break;
                }
                case HilarSubstep.Verify:
                    break;
            }
            Done++;message=null;return HilarOutcome.Accepted;
        }

        // Bleeding stump: pass and tie a new patient-side ligature, then the original sequence resumes.
        HilarOutcome Religate(HilarSubstep step,HilarAttempt input,HilarRules rules,out string message)
        {
            if(step==HilarSubstep.PassFirst){if(!input.encircled){message="실이 혈관 뒤로 통과하지 않았습니다. 겸자로 실 끝을 혈관 반대편으로 빼세요.";return HilarOutcome.Rejected;}message=null;Religated=false;return HilarOutcome.Accepted;}
            if(input.tension<rules.tieTensionMin||input.tension>rules.tieTensionMax){message="재결찰 장력을 범위 안으로 맞추세요.";return HilarOutcome.Rejected;}
            float position=Mathf.Clamp01(input.position);if(Cut>=0&&position>=Cut){message="자른 자리보다 몸 쪽을 묶으세요.";return HilarOutcome.Rejected;}
            Bleeding=false;LooseTie=false;SecureTie=true;ClampedAt=-1;Religated=true;if(FirstTie<0)FirstTie=position;else if(SecondTie<0)SecondTie=position;
            // After an early division the religated stump completes the control substeps; the division substep then accepts the existing cut.
            if(Cut>=0&&Done<(int)HilarSubstep.Divide)Done=(int)HilarSubstep.Divide;
            message="재결찰로 출혈이 멈췄습니다.";return HilarOutcome.Accepted;
        }

        // First aid on a bleeding vessel: a hemostat closed on it stops the blood; the same touch again opens it.
        public bool ToggleClamp(float position,out string message)
        {
            if(!Bleeding){message=null;return false;}
            if(ClampedAt>=0){ClampedAt=-1;message="겸자를 풀자 다시 피가 납니다.";return true;}
            ClampedAt=Cut>=0?Mathf.Min(Mathf.Clamp01(position),Cut):Mathf.Clamp01(position);message="겸자로 혈관을 잡아 피가 멎었습니다. 아직 묶지 않았습니다.";return true;
        }

        // Vessel sealer (user decision 2026-11-26): after the perpendicular clamp, one seal replaces both passes and ties.
        // The band runs from the sealed position toward the hilum; division must fall inside it. No device or vessel-size model.
        public HilarOutcome Seal(float position,float vesselLength,float bandLength,out string message)
        {
            if(Bleeding){message="출혈 중입니다. 환축 쪽에 다시 결찰하세요.";return HilarOutcome.Rejected;}
            if(Complete||Next!=HilarSubstep.PassFirst){message="혈관 봉합기는 겸자로 잡은 다음, 결찰 대신 씁니다.";return HilarOutcome.Rejected;}
            if(!(vesselLength>0)||!(bandLength>0)){message="혈관 길이를 알 수 없습니다.";return HilarOutcome.Rejected;}
            float start=Mathf.Clamp01(position),end=start+bandLength/vesselLength;
            if(end>=1){message="봉합띠가 비장문에 닿습니다. 환축 쪽으로 옮겨 봉합하세요.";return HilarOutcome.Rejected;}
            FirstTie=start;SecondTie=end;Sealed=true;Done=(int)HilarSubstep.Divide;
            message="혈관을 봉합했습니다. 봉합띠 안에서 가위로 자르세요.";return HilarOutcome.Accepted;
        }
        public static SavedHilarBranch Ideal(int done)=>new SavedHilarBranch{done=done,firstTie=done>(int)HilarSubstep.TieFirst?DefaultFirstTie:-1,secondTie=done>(int)HilarSubstep.TieSecond?DefaultSecondTie:-1,cut=done>(int)HilarSubstep.Divide?DefaultCut:-1};
        public SavedHilarBranch Save()=>new SavedHilarBranch{done=Done,firstTie=FirstTie,secondTie=SecondTie,cut=Cut,bleeding=Bleeding,looseTie=LooseTie,damaged=Damaged,religated=Religated,vesselSealed=Sealed,cutEarly=CutEarly,secureTie=SecureTie,clampedAt=ClampedAt};
        public static bool Valid(SavedHilarBranch s)
        {
            if(s==null||s.done<0||s.done>SubstepCount)return false;
            foreach(var t in new[]{s.firstTie,s.secondTie,s.cut,s.clampedAt})if(!float.IsFinite(t)||t<-1||t>1||t<0&&t!=-1)return false;
            if(s.done>(int)HilarSubstep.TieFirst&&s.firstTie<0&&!s.bleeding)return false;
            if(s.done>(int)HilarSubstep.TieSecond&&s.secondTie<0&&!s.bleeding&&!s.religated&&!(s.cutEarly&&s.secureTie))return false;
            if(s.clampedAt>=0&&!s.bleeding||s.secureTie&&s.firstTie<0)return false;
            if((s.done>(int)HilarSubstep.Divide||s.cutEarly)&&s.cut<0)return false;
            if(s.vesselSealed&&!(s.firstTie>=0&&s.secondTie>s.firstTie&&s.done>=(int)HilarSubstep.Divide))return false;
            return !(s.done==SubstepCount&&s.bleeding);
        }
        public static HilarBranch Load(SavedHilarBranch s){if(!Valid(s))throw new ArgumentException("Invalid saved hilar branch");return new HilarBranch{Done=s.done,FirstTie=s.firstTie,SecondTie=s.secondTie,Cut=s.cut,Bleeding=s.bleeding,LooseTie=s.looseTie,Damaged=s.damaged,Religated=s.religated,Sealed=s.vesselSealed,CutEarly=s.cutEarly,ClampedAt=s.clampedAt,
            SecureTie=s.secureTie||s.firstTie>=0&&!s.looseTie&&!s.damaged&&!s.bleeding&&!s.vesselSealed};}

        // Engine-free check of the transition table; returns failure descriptions (empty = pass).
        public static List<string> SelfTest()
        {
            var failures=new List<string>();void Expect(bool ok,string what){if(!ok)failures.Add(what);}
            var rules=new HilarRules{exposeTensionMin=0.3f,exposeTensionMax=0.7f,tissueTearTension=0.9f,dissectWindowMin=0.004f,dissectVesselClearance=0.001f,tieTensionMin=0.4f,tieTensionMax=0.8f,ligatureSpacingMin=0.004f,cuffLengthMin=0.003f};
            Expect(rules.Valid(),"rules valid");
            HilarAttempt A(HilarSubstep s,float tension=0.6f,float position=0.3f)=>new HilarAttempt{tool=ToolFor(s),tension=tension,window=0.006f,vesselClearance=0.003f,splenicSide=true,position=position,vesselLength=0.1f,encircled=true,clampPerpendicular=true};
            HilarOutcome Run(HilarBranch b,HilarSubstep s,HilarAttempt a,bool guided)=>b.Attempt(s,a,rules,guided,out _);

            // In the given order the action in work is the number of finished ones; a vessel taken up comes first until it is finished.
            {var done=new HashSet<int>();for(int n=0;n<=12;n++){Expect(NextAction(done,3,4,-1)==n&&DoneIn(done,1,4)==Mathf.Clamp(n-4,0,4),"next in order "+n);done.Add(n);}}
            Expect(NextAction(new HashSet<int>{0,8,9},3,4,2)==10&&NextAction(new HashSet<int>{0,8,9,10,11},3,4,2)==1,"next on the vessel taken up");

            // Clean guided sequence.
            var clean=new HilarBranch();
            foreach(HilarSubstep s in Enum.GetValues(typeof(HilarSubstep))){var a=A(s,0.6f,s==HilarSubstep.TieSecond?0.45f:s==HilarSubstep.Divide?0.7f:0.3f);Expect(Run(clean,s,a,true)==HilarOutcome.Accepted,"clean "+s);}
            Expect(clean.Complete&&!clean.Bleeding&&clean.Ligated,"clean complete");
            Expect(Run(clean,HilarSubstep.Verify,A(HilarSubstep.Verify),true)==HilarOutcome.Rejected,"complete rejects");

            // Wrong tool and out-of-order are rejected without state change in both modes.
            foreach(bool guided in new[]{true,false})
            {
                var b=new HilarBranch();var wrong=A(HilarSubstep.Expose);wrong.tool=7;
                Expect(Run(b,HilarSubstep.Expose,wrong,guided)==HilarOutcome.Rejected&&b.Done==0,"wrong tool "+guided);
                Expect(Run(b,HilarSubstep.Clamp,A(HilarSubstep.Clamp),guided)==HilarOutcome.Rejected&&b.Done==0,"order "+guided);
                Expect(Run(b,HilarSubstep.Expose,A(HilarSubstep.Expose,0.1f),guided)==HilarOutcome.Rejected&&b.Done==0,"low tension "+guided);
            }

            // Tension above the tear limit: guided rejects, independent damages and bleeds.
            var tearGuided=new HilarBranch();Expect(Run(tearGuided,HilarSubstep.Expose,A(HilarSubstep.Expose,0.95f),true)==HilarOutcome.Rejected&&!tearGuided.Bleeding,"tear guided");
            var tear=new HilarBranch();Expect(Run(tear,HilarSubstep.Expose,A(HilarSubstep.Expose,0.95f),false)==HilarOutcome.Consequence&&tear.Bleeding&&tear.Damaged,"tear independent");

            // Early division in independent practice bleeds, religation stops it and skips to verify.
            var early=new HilarBranch();for(int i=0;i<=(int)HilarSubstep.Clamp;i++)Run(early,(HilarSubstep)i,A((HilarSubstep)i),false);
            Expect(Run(early,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.7f),true)==HilarOutcome.Rejected,"early divide guided");
            Expect(Run(early,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.7f),false)==HilarOutcome.Consequence&&early.Bleeding,"early divide independent");
            Expect(Run(early,HilarSubstep.Verify,A(HilarSubstep.Verify),false)==HilarOutcome.Rejected,"bleeding blocks verify");
            Expect(Run(early,HilarSubstep.PassFirst,A(HilarSubstep.PassFirst),false)==HilarOutcome.Accepted,"religate pass");
            Expect(Run(early,HilarSubstep.TieFirst,A(HilarSubstep.TieFirst,0.6f,0.8f),false)==HilarOutcome.Rejected,"religate distal of cut");
            Expect(Run(early,HilarSubstep.TieFirst,A(HilarSubstep.TieFirst,0.6f,0.3f),false)==HilarOutcome.Accepted&&!early.Bleeding&&early.Next==HilarSubstep.Divide&&Valid(early.Save()),"religate tie");
            Expect(Run(early,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.1f),false)==HilarOutcome.Accepted&&early.Next==HilarSubstep.Verify,"existing cut divides");
            Expect(Run(early,HilarSubstep.Verify,A(HilarSubstep.Verify),false)==HilarOutcome.Accepted&&early.Complete,"early verify");

            // Any vessel in reach can be cut: an untouched one, and one that is torn already. A cut one is not cut again.
            foreach(bool torn in new[]{false,true})
            {
                var b=new HilarBranch();if(torn)Run(b,HilarSubstep.Expose,A(HilarSubstep.Expose,0.95f),false);
                Expect(Run(b,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.7f),true)==HilarOutcome.Rejected&&b.Cut<0,"untied cut guided "+torn);
                Expect(Run(b,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.7f),false)==HilarOutcome.Consequence&&b.Bleeding&&b.Cut==0.7f&&Valid(b.Save()),"untied cut "+torn);
                Expect(Run(b,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.6f),false)==HilarOutcome.Rejected&&b.Cut==0.7f,"cut twice "+torn);
            }
            // Loose tie in independent practice bleeds after division.
            var loose=new HilarBranch();for(int i=0;i<(int)HilarSubstep.TieFirst;i++)Run(loose,(HilarSubstep)i,A((HilarSubstep)i),false);
            Expect(Run(loose,HilarSubstep.TieFirst,A(HilarSubstep.TieFirst,0.2f),true)==HilarOutcome.Rejected,"loose guided");
            Expect(Run(loose,HilarSubstep.TieFirst,A(HilarSubstep.TieFirst,0.2f),false)==HilarOutcome.Consequence&&loose.LooseTie,"loose independent");
            Expect(Run(loose,HilarSubstep.PassSecond,A(HilarSubstep.PassSecond),false)==HilarOutcome.Accepted,"loose pass2");
            Expect(Run(loose,HilarSubstep.TieSecond,A(HilarSubstep.TieSecond,0.6f,0.32f),false)==HilarOutcome.Rejected,"spacing");
            var half=Load(loose.Save());
            Expect(Run(half,HilarSubstep.TieSecond,A(HilarSubstep.TieSecond,0.6f,0.45f),false)==HilarOutcome.Accepted&&Run(half,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.7f),false)==HilarOutcome.Accepted&&!half.Bleeding&&half.LooseTie,"one tight tie of two holds");
            Expect(Run(loose,HilarSubstep.TieSecond,A(HilarSubstep.TieSecond,0.2f,0.45f),false)==HilarOutcome.Consequence,"tie2");
            Expect(Run(loose,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.4f),false)==HilarOutcome.Rejected,"divide proximal");
            Expect(Run(loose,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.7f),false)==HilarOutcome.Consequence&&loose.Flow==VesselFlow.Ooze,"loose oozes");
            Expect(loose.ToggleClamp(0.9f,out _)&&loose.Bleeding&&loose.Flow==VesselFlow.Closed&&loose.ClampedAt==0.7f&&Load(loose.Save()).ClampedAt==0.7f,"clamp stops it");
            Expect(loose.ToggleClamp(0.3f,out _)&&loose.Flow==VesselFlow.Ooze,"clamp opened");
            // Cut behind one tie: a tight one holds, a loose one oozes, a cut on the patient's side of it or right beside it runs.
            foreach(var (pull,at,flow) in new[]{(0.6f,0.7f,VesselFlow.Closed),(0.2f,0.7f,VesselFlow.Ooze),(0.6f,0.2f,VesselFlow.Open),(0.6f,0.32f,VesselFlow.Open),(0.9f,0.7f,VesselFlow.Open)})
            {
                var one=new HilarBranch();for(int i=0;i<=(int)HilarSubstep.TieFirst;i++)Run(one,(HilarSubstep)i,A((HilarSubstep)i,i==(int)HilarSubstep.TieFirst?pull:0.6f),false);
                Run(one,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,at),false);one.CutEarly=true;
                Expect(one.Flow==flow&&one.Ties==1&&one.Cut==at&&Valid(one.Save())&&Load(one.Save()).Flow==flow,"one tie "+pull+" cut "+at+" "+one.Flow);
                if(flow==VesselFlow.Closed){Run(one,HilarSubstep.Divide,A(HilarSubstep.Divide),false);Run(one,HilarSubstep.Verify,A(HilarSubstep.Verify),false);Expect(one.Complete&&Valid(one.Save()),"one tie complete");}
                else{Run(one,HilarSubstep.PassFirst,A(HilarSubstep.PassFirst),false);Run(one,HilarSubstep.TieFirst,A(HilarSubstep.TieFirst,0.6f,0.1f),false);Expect(!one.Bleeding&&one.Flow==VesselFlow.Closed,"one tie, tied again "+at);}
            }

            // Short cuff: guided rejects, independent cuts and the ligature slips.
            foreach(bool guided in new[]{true,false})
            {
                var cuff=new HilarBranch();for(int i=0;i<(int)HilarSubstep.Divide;i++)Run(cuff,(HilarSubstep)i,A((HilarSubstep)i,0.6f,i==(int)HilarSubstep.TieSecond?0.45f:0.3f),guided);
                var outcome=Run(cuff,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.47f),guided);
                Expect(guided?outcome==HilarOutcome.Rejected&&!cuff.Bleeding:outcome==HilarOutcome.Consequence&&cuff.Bleeding,"short cuff "+guided);
            }
            // Save round trip and malformed rejection.
            var saved=loose.Save();var restored=Load(saved);Expect(restored.Done==loose.Done&&restored.Bleeding&&restored.Cut==loose.Cut,"save round trip");
            Expect(!Valid(new SavedHilarBranch{done=11}),"done range");
            Expect(!Valid(new SavedHilarBranch{done=10,firstTie=0.3f,secondTie=0.5f,cut=0.7f,bleeding=true}),"complete bleeding");
            Expect(!Valid(new SavedHilarBranch{done=9,firstTie=0.3f,secondTie=0.5f}),"verify without cut");
            Expect(!Valid(new SavedHilarBranch{done=2,firstTie=float.NaN}),"nan tie");
            for(int done=0;done<=SubstepCount;done++)Expect(Valid(Ideal(done))&&Load(Ideal(done)).Done==done,"ideal "+done);

            // Vessel sealer: only after the clamp; division inside the band; outside it bleeds when independent.
            {
                var unclamped=new HilarBranch();Expect(unclamped.Seal(0.3f,0.1f,0.008f,out _)==HilarOutcome.Rejected,"seal before clamp");
                foreach(bool guided in new[]{true,false})
                {
                    var sealedBranch=new HilarBranch();for(int i=0;i<(int)HilarSubstep.PassFirst;i++)Run(sealedBranch,(HilarSubstep)i,A((HilarSubstep)i),guided);
                    Expect(sealedBranch.Seal(0.95f,0.1f,0.008f,out _)==HilarOutcome.Rejected,"seal band past hilum");
                    Expect(sealedBranch.Seal(0.3f,0.1f,0.008f,out _)==HilarOutcome.Accepted&&sealedBranch.Sealed&&sealedBranch.Next==HilarSubstep.Divide&&sealedBranch.Ligated,"seal accepted");
                    Expect(Run(sealedBranch,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.25f),guided)==HilarOutcome.Rejected,"cut patient side of seal");
                    var outside=Run(sealedBranch,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.5f),guided);
                    Expect(guided?outside==HilarOutcome.Rejected:outside==HilarOutcome.Consequence&&sealedBranch.Bleeding,"cut outside seal "+guided);
                    if(guided){Expect(Run(sealedBranch,HilarSubstep.Divide,A(HilarSubstep.Divide,0.6f,0.36f),true)==HilarOutcome.Accepted&&!sealedBranch.Bleeding&&sealedBranch.Next==HilarSubstep.Verify,"cut inside seal");
                        var round=Load(sealedBranch.Save());Expect(round.Sealed&&round.FirstTie==sealedBranch.FirstTie,"seal save");}
                }
                Expect(!Valid(new SavedHilarBranch{done=8,firstTie=0.4f,secondTie=0.3f,vesselSealed=true}),"inverted seal band");
            }
            // Rod geometry.
            var rod=new HilarVesselRod(Vector3.zero,new Vector3(0,0,0.1f),new Vector3(0.01f,0,0),9,0.002f);
            Expect(Mathf.Abs(rod.Point(0).z)<1e-6f&&Mathf.Abs(rod.Point(1).z-0.1f)<1e-6f,"rod ends");
            Expect(rod.Length>0.1f,"rod bow length");
            float clearance=rod.Clearance(new Vector3(0.05f,0,0.05f),new Vector3(0.05f,0.01f,0.05f),0.001f);
            Expect(Mathf.Abs(clearance-(0.05f-0.01f-0.003f))<1e-3f,"rod clearance");
            return failures;
        }
    }
}
