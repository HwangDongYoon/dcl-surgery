using System;
using System.IO;
using UnityEngine;

namespace DCL.Surgery
{
    // The suture rules of docs/ct-splenectomy/SUTURE_STANDARD.md. Every build runs Check() and stops when the program leaves them.
    public static class SutureStandard
    {
        // Abdominal wall and subcutis are closed with a running line, the skin with single stitches.
        public static SutureClosureState DeepLayer()=>new SutureClosureState{method=SutureMethod.Continuous};
        // One number for all layers: a stitch is as wide across the wound as it is far from the next one (user rule of 2026-12-26, a cube).
        public static float Spacing(SurgeryProfile p)=>p.Get("suture.spacing","m");
        // From the open skin edge to the needle hole. The skin gathers while the wound closes, so the hole starts further out than half the width.
        public static float Bite(SurgeryProfile p)=>Spacing(p)/2*p.Get("suture.skin_gather","ratio");
        // How deep the needle goes under its holes. It stays inside the wall, whose inner face lies four layer steps under the skin. Under the
        // fascia line less tissue is left than needle.bite_depth: from the deepest the wavy underside of the fat can reach to that face, less half a needle.
        // An engineering value that follows from the drawn wall, not a clinical depth. step is the layer step of the patient on screen.
        public static float NeedleDepth(SurgeryProfile p,int stage,float step)=>stage==11?Mathf.Min(p.Get("needle.bite_depth","m"),(4-p.Get("layer.fat_level","ratio")-p.Get("layer.wave","ratio"))*step-p.Get("needle.diameter","m")/2):p.Get("needle.bite_depth","m");
        public static (float min,float max) TagRange(SurgeryProfile p,bool skin)=>skin?(p.Get("suture.skin_tag_min","m"),p.Get("suture.skin_tag_max","m")):(p.Get("hilar.knot_tag_min","m"),p.Get("hilar.knot_tag_max","m"));
        public static float Tag(SurgeryProfile p,bool skin){var (min,max)=TagRange(p,skin);return (min+max)/2;}
        // Where the filled-in stitches lie between two guided ones that are this length of tissue apart.
        public static float[] Between(float from,float to,float length,float spacing)
        {
            int parts=Mathf.Max(1,Mathf.RoundToInt(length/spacing));var z=new float[parts-1];
            for(int i=0;i<z.Length;i++)z[i]=Mathf.Lerp(from,to,(i+1f)/parts);return z;
        }
        // The finished row as it lies in the tissue: one stitch out of range fails the self-test.
        internal static string CheckRow(System.Collections.Generic.List<(Vector3 entry,Vector3 exit)> row,SurgeryProfile p,string where)
        {
            float wanted=Spacing(p)*1000,gapMin=1e9f,gapMax=0,biteMin=1e9f,biteMax=0;
            for(int i=0;i<row.Count;i++)
            {
                float bite=Vector3.Distance(row[i].entry,row[i].exit)*500;biteMin=Mathf.Min(biteMin,bite);biteMax=Mathf.Max(biteMax,bite);
                if(i>0){float gap=Vector3.Distance((row[i].entry+row[i].exit)/2,(row[i-1].entry+row[i-1].exit)/2)*1000;gapMin=Mathf.Min(gapMin,gap);gapMax=Mathf.Max(gapMax,gap);}
            }
            string found=where+" stitches="+row.Count+FormattableString.Invariant($" spacingMm={gapMin:F1}-{gapMax:F1} halfWidthMm={biteMin:F1}-{biteMax:F1}");
            if(gapMin<wanted*0.75f||gapMax>wanted*1.25f||biteMin<wanted*0.4f||biteMax>wanted*0.6f)throw new InvalidDataException("DCL_STITCH_ROW FAIL "+found);
            return found;
        }
        public static void Check()
        {
            var p=SurgeryProfile.Load();
            void Need(bool ok,string rule){if(!ok)throw new InvalidDataException("DCL_SUTURE_STANDARD FAIL "+rule);}
            float margin=Bite(p),spacing=Spacing(p);
            Need(spacing>=0.006f&&spacing<=0.012f,"spacing "+spacing*1000+" mm, 6-12 mm wanted");
            Need(margin>=spacing/2&&margin<=spacing*0.75f,"skin bite "+margin*1000+" mm from the open edge, half the spacing and up to a half more wanted");
            Need(p.Get("hilar.knot_min_throws","count")>=4,"at least 4 throws");
            Need(Mathf.Abs(Tag(p,true)-0.01f)<0.0011f&&Tag(p,false)>=0.003f&&Tag(p,false)<=0.004f,"tails 1 cm on skin, 3-4 mm inside");
            Need(DeepLayer().method==SutureMethod.Continuous&&new SutureClosureState().method==SutureMethod.Interrupted,"running line inside, single stitches on skin");
            foreach(string who in new[]{"golden","pharaoh"})
            {
                // The profile may already hold one patient's size; the ratio of the two is what is left to apply.
                float scale=p.Get("ct.fit."+who+"_scale","ratio")/p.FitScale,z0=p.Get("suture.z_start","m")*scale,z1=p.Get("suture.z_end","m")*scale,wanted=Spacing(p),tip=p.Get("cut.half_length","m")*scale-z1;
                float wall=(3+p.Get("layer.muscle_end","ratio"))*p.Get("layer.depth_step","m")*scale;Need(wall>=0.009f&&wall<=0.011f,who+" wall "+wall*1000+" mm from skin to the inside of the muscle, 9-11 mm wanted");
                float step=p.Get("layer.depth_step","m")*scale;
                foreach(int stage in new[]{11,12,13})
                {
                    // Holes: under the fat (11), under the dermis (12), on the skin (13), each at the deepest its wavy border can lie.
                    float hole=(stage==11?p.Get("layer.fat_level","ratio")+p.Get("layer.wave","ratio"):stage==12?p.Get("layer.dermis_level","ratio")+p.Get("layer.wave","ratio"):0)*step,left=4*step-hole-NeedleDepth(p,stage,step)-p.Get("needle.diameter","m")/2;
                    Need(NeedleDepth(p,stage,step)>0&&left>=-1e-6f,who+" stage "+stage+" needle leaves the wall by "+-left*1000+" mm");
                }
                Need(tip>=0&&tip<=0.0125f,who+" last stitch "+tip*1000+" mm from the end of the wound");
                foreach(int stage in new[]{11,12,13})
                {
                    int slots=SurgerySession.Steps[stage].count;float gap=(z1-z0)/(slots-1),real=gap/(Between(z0,z0+gap,gap,wanted).Length+1);
                    Need(Mathf.Abs(real/wanted-1)<=0.15f,who+" stage "+stage+" spacing "+real*1000+" mm, "+wanted*1000+" mm wanted");
                    Debug.Log("DCL_SUTURE_STANDARD PASS patient="+who+" stage="+stage+" spacingMm="+(real*1000).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+" stitches="+(Mathf.RoundToInt((z1-z0)/real)+1)+" guided="+slots);
                }
            }
        }
    }
}
