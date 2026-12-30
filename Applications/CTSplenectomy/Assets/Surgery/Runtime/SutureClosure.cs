using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Mouse-driven presentation state; no force, tissue mechanics or clinical competence inference.
    public enum SuturePhase { Contact, Drive, PullThrough, Approximate, Knot, Cut, Locked }
    public enum SutureMethod { Interrupted, Continuous, Intradermal }
    [Serializable] public sealed class FreeSutureBite
    {
        public Vector3 entry,exit,tip,direction,tail,actualExit;
        public float depth,maximumDepth,exitError,pull,approximation,cutError,residualGap;
        public float entryAside=-1,exitAside=-1; // from the cut edge of a deep layer to each needle hole, along the tissue; below 0: not known (older saves)
        public bool driven,cut,exitObserved,emerged,pastWall;
        public bool Across=>entry.x*exit.x<0;
        public bool ActualAcross=>entry.x*actualExit.x<0;
        public FreeSutureBite Copy()=>(FreeSutureBite)MemberwiseClone();
        static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        public bool Valid()=>Finite(entry)&&Finite(exit)&&Finite(tip)&&Finite(direction)&&float.IsFinite(direction.sqrMagnitude)&&Finite(tail)&&Finite(actualExit)&&(!emerged||exitObserved)&&
            float.IsFinite(depth)&&depth>=0&&float.IsFinite(maximumDepth)&&maximumDepth>=0&&
            float.IsFinite(exitError)&&exitError>=0&&float.IsFinite(cutError)&&cutError>=0&&
            float.IsFinite(residualGap)&&residualGap>=0&&float.IsFinite(pull)&&pull>=0&&pull<=1&&float.IsFinite(approximation)&&approximation>=0&&approximation<=1;
    }
    [Serializable] public sealed class SutureClosureState
    {
        public SutureMethod method;
        public SuturePhase phase;
        public bool free;
        public float depth;
        public FreeSutureBite[] bites=Array.Empty<FreeSutureBite>();
        public int revision,legacyBites;
        public SutureClosureState Copy()
        {var copy=new SutureClosureState{method=method,phase=phase,free=free,depth=depth,revision=revision,legacyBites=legacyBites,bites=new FreeSutureBite[bites?.Length??0]};for(int i=0;i<copy.bites.Length;i++)copy.bites[i]=bites[i]?.Copy();return copy;}
        public FreeSutureBite Bite(int index)=>bites!=null&&index>=0&&index<bites.Length?bites[index]:null;
        public void Put(int index,FreeSutureBite bite)
        {if(index<0||!free||bite==null||!bite.Valid())throw new ArgumentException("Invalid free bite");if(bites.Length<=index)Array.Resize(ref bites,index+1);bites[index]=bite.Copy();revision++;}
        public bool Valid()=>Enum.IsDefined(typeof(SutureMethod),method)&&phase>=SuturePhase.Contact&&phase<=SuturePhase.Cut&&revision>=0&&legacyBites>=0&&float.IsFinite(depth)&&depth>=0&&bites!=null&&Array.TrueForAll(bites,b=>b==null||b.Valid());
        public bool Accept(bool atEnd)
        {
            if(!atEnd||!Valid())return false;
            phase++;return true;
        }
        public void NextStitch()=>phase=SuturePhase.Contact;
    }
    public sealed class SutureClosure
    {
        readonly SurgeryProfile p;
        readonly float depth;public SutureClosure(SurgeryProfile profile,float needleDepth=0){p=profile;depth=needleDepth>0?needleDepth:F("needle.bite_depth","m");}
        float F(string id,string unit)=>p.Get(id,unit);
        public int Samples=>(int)F("needle.samples","count");
        public float SupportPathOffset=>F("hand.support_path_offset","m");
        public float SupportOffset=>F("hand.support_offset","m");
        // Half width of the oval window in the full drape at z from the cut centre; 0 past its ends.
        public float DrapeWindowHalf(float z){float along=z/F("drape.aperture_z","m");return F("drape.aperture_x","m")*Mathf.Sqrt(Mathf.Max(0,1-along*along));}
        public bool InDrapeWindow(float z)=>DrapeWindowHalf(z)>F("drape.aperture_x","m")/3;
        public float TieLift=>F("hand.tie_lift","m");
        public float TieSpan=>F("hand.tie_span","m");
        public float ThreadLift=>F("needle.thread_lift","m");
        public float PullDistance=>F("needle.pull_travel","m");
        public float PullRise=>F("needle.pull_rise","ratio");
        public float Slack=>F("needle.slack_height","m");
        public float Bite=>SutureStandard.Bite(p);
        public float Depth=>depth;
        public float NeedleWidth=>F("needle.diameter","m");
        public float Arc=>F("needle.arc","deg")*Mathf.Deg2Rad;
        public float GripFraction=>F("needle.grip_fraction","ratio");
        public float RadiusZ=>F("needle.influence_z","m");
        public float RadiusX=>F("needle.influence_x","m");
        public float Dimple=>F("needle.contact_indent","m");
        public float Approximation=>F("needle.approximation","ratio");
        public float Completion=>F("needle.completion","ratio");
        public float StrokeProgress(float projectedFraction)=>Mathf.Clamp01(projectedFraction/Completion);
        public float ContactAmount(SuturePhase phase,float amount)=>phase==SuturePhase.Contact?amount:phase==SuturePhase.Drive?1:phase==SuturePhase.PullThrough?1-amount:0;
        void Circle(Vector3 entry,Vector3 exit,out Vector3 centre,out Vector3 across,out Vector3 up,out float radius,out float start,out float sweep)
        {
            var chord=exit-entry;float half=chord.magnitude/2;
            if(half<=0)throw new ArgumentException("Distinct needle anchors required");
            across=chord.normalized;up=Vector3.ProjectOnPlane(Vector3.up,across).normalized;
            if(up==Vector3.zero)throw new ArgumentException("Needle anchors cannot form a vertical chord");
            float centreY=(half*half-Depth*Depth)/(2*Depth);
            centre=(entry+exit)/2+up*centreY;radius=Mathf.Sqrt(half*half+centreY*centreY);
            start=Mathf.Atan2(-centreY,-half);float end=Mathf.Atan2(-centreY,half);
            sweep=Mathf.Repeat(end-start,2*Mathf.PI);
        }
        public float EyeEntryDrive(Vector3 entry,Vector3 exit)
        {Circle(entry,exit,out _,out _,out _,out _,out _,out var sweep);return Arc/(sweep+Arc);}
        // The driven arc grows with the open gap. A needle has one size: that of the examination needle, two bites across.
        public float NeedleScale(Vector3 entry,Vector3 exit)
        {Circle(Vector3.zero,Vector3.right*(Bite*2),out _,out _,out _,out var real,out _,out _);Circle(entry,exit,out _,out _,out _,out var drawn,out _,out _);return Mathf.Min(1,real/drawn);}
        public Vector3 NeedlePoint(Vector3 entry,Vector3 exit,float drive,float fraction)
        {
            Circle(entry,exit,out var centre,out var across,out var up,out var radius,out var start,out var sweep);
            float angle=start+(sweep+Arc)*Mathf.Clamp01(drive)-Arc*fraction;
            return centre+radius*(across*Mathf.Cos(angle)+up*Mathf.Sin(angle));
        }
        public Vector3 NeedleTangent(Vector3 entry,Vector3 exit,float drive,float fraction)
        {
            Circle(entry,exit,out _,out var across,out var up,out _,out var start,out var sweep);
            float angle=start+(sweep+Arc)*Mathf.Clamp01(drive)-Arc*fraction;
            return -across*Mathf.Sin(angle)+up*Mathf.Cos(angle);
        }
        // Centre-first halving order over count evenly spaced slots (surgery lecture): the slot nearest the middle of the row first, then the slot
        // nearest the middle of the longest gap still holding an open slot (the row ends sit half a slot beyond the end slots); ties take
        // the earlier gap and the lower slot. Six slots give 2,4,1,3,0,5.
        public static int[] CentreFirstOrder(int count)
        {
            if(count<1)throw new ArgumentException("Stitch count");
            var order=new int[count];var placed=new bool[count];var edges=new System.Collections.Generic.List<float>{-0.5f,count-0.5f};
            for(int n=0;n<count;n++)
            {
                int best=-1;float bestGap=-1;
                for(int g=0;g+1<edges.Count;g++)
                {
                    float lo=edges[g],hi=edges[g+1],mid=(lo+hi)/2;int slot=-1;float distance=float.PositiveInfinity;
                    for(int k=0;k<count;k++)if(!placed[k]&&k>lo&&k<hi&&Mathf.Abs(k-mid)<distance-1e-4f){slot=k;distance=Mathf.Abs(k-mid);}
                    if(slot<0)continue;float gap=hi-lo;
                    if(gap>bestGap+1e-4f){best=slot;bestGap=gap;}
                }
                order[n]=best;placed[best]=true;edges.Add(best);edges.Sort();
            }
            return order;
        }
        internal static void OrderSelfTest()
        {
            string Text(int[] o)=>string.Join(",",o);
            if(Text(CentreFirstOrder(6))!="2,4,1,3,0,5"||Text(CentreFirstOrder(5))!="2,1,3,0,4"||Text(CentreFirstOrder(1))!="0")throw new Exception("Centre-first order: 6="+Text(CentreFirstOrder(6))+" 5="+Text(CentreFirstOrder(5)));
            for(int n=1;n<12;n++){var o=CentreFirstOrder(n);var seen=new bool[n];foreach(int k in o){if(k<0||k>=n||seen[k])throw new Exception("Centre-first order not a permutation n="+n);seen[k]=true;}}
            Debug.Log("DCL_CENTRE_FIRST_ORDER_SELF_TEST PASS six="+Text(CentreFirstOrder(6)));
        }
        public string Label(SuturePhase phase)=>new[]{"바늘 끝 대기","바늘을 돌려 통과시키기","느슨한 실 빼기","실을 당겨 피부 가장자리 모으기","매듭 묶기","가위로 실 끝 자르기","한 땀 완료"}[(int)phase];
    }
}
