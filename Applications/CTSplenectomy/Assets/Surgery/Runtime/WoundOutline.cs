using UnityEngine;

// Laparotomy outline shared by every consumer of the cut shape (#225, user decision 2026-12-15 "방추형으로"): a retracted ventral midline
// celiotomy is spindle-shaped, its sides held nearly straight across the middle and tapering to sharp commissures at the incision ends,
// not the round-ended ellipse used before. Half-width at z from the cut centre: W*(1-|z/L|^p), p = cut.spindle_power. It never exceeds W,
// so every rectangle bound built from W stays valid, and it is 0 at |z| >= L with a commissure slope of p*W/L.
// WoundOutline.cginc is the GPU copy; ConfigureSkin sets its _WoundSpindle global from Power.
namespace DCL.Surgery
{
    public static class WoundOutline
    {
        static float power;
        public static float Power{get{if(power==0)power=SurgeryProfile.Load().Get("cut.spindle_power","ratio");return power;}}
        // N308: while the retractor is in, its side blades pull the edge outward where they lie. x: share of the width there, y: place of the
        // blades (z from the cut centre), z: how far along the edge the pull reaches. Zero without the retractor. A display choice, no force model.
        static Vector3 blades;public static Vector3 Blades{get{if(blades.x==0){var p=SurgeryProfile.Load();blades=new Vector3(0.16f,p.Get("retractor.blade_z","m"),1.5f*p.Get("retractor.blade_half_width","m"));}return blades;}}
        // N799: the cut runs out to a point. Share of the wall depth at z: whole up to 7 mm before each end, outside the stitches, none at the end.
        public static float TipDepth(float z,float length)=>Mathf.SmoothStep(0,1,(length-Mathf.Abs(z))/0.007f);
        static float Pulled(float z,Vector3 pull){if(pull.x<=0)return 0;float along=(z-pull.y)/pull.z;along*=along;return pull.x/(1+along*along);}
        public static Vector3 Pull;
        public static float HalfWidth(float z,float width,float length)=>HalfWidth(z,width,length,Pull);
        public static float HalfWidth(float z,float width,float length,Vector3 pull)=>width*Mathf.Min(1,(1-Mathf.Pow(Mathf.Clamp01(Mathf.Abs(z)/length),Power))*(1+Pulled(z,pull)));
    }
}
