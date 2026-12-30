using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Straight-line attachment limit for a displaced organ. Organ-agnostic: callers supply fixed origins,
    // current attachment points and rest lengths. Engineering teaching constraint, not measured tissue tension.
    public static class TissueTether
    {
        static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
        // Largest safe fraction; an already overstretched attachment may only shorten.
        static float Reach(Vector3 origin,Vector3 attachment,double limit,Vector3 offset)
        {
            double x=(double)attachment.x-origin.x,y=(double)attachment.y-origin.y,z=(double)attachment.z-origin.z;
            double dx=offset.x,dy=offset.y,dz=offset.z,dd=dx*dx+dy*dy+dz*dz,pd=x*dx+y*dy+z*dz,pp=x*x+y*y+z*z,ll=limit*limit;
            if(dd<=0)return 1;
            if(pp>ll)return pd<0?(float)Math.Max(0,Math.Min(1,-pd/dd)):0;
            double root=(-pd+Math.Sqrt(Math.Max(0,pd*pd-dd*(pp-ll))))/dd;
            return (float)Math.Max(0,Math.Min(1,root));
        }
        // Scales the requested offset: unchanged until any attachment exceeds rest*(1+slack); then the remaining
        // travel saturates exponentially toward rest*(1+maximum), which is never exceeded.
        public static Vector3 Limit(Vector3[] origins,Vector3[] attachments,float[] rest,Vector3 offset,float slack,float maximum,out float tension)
        {
            if(origins==null||attachments==null||rest==null||origins.Length!=attachments.Length||origins.Length!=rest.Length)throw new ArgumentException("Tether arrays differ");
            if(!float.IsFinite(slack)||!float.IsFinite(maximum)||slack<0||maximum<slack)throw new ArgumentException("Invalid tether strain range");
            if(!float.IsFinite(offset.x)||!float.IsFinite(offset.y)||!float.IsFinite(offset.z))throw new ArgumentException("Nonfinite tether offset");
            float soft=1,hard=1;
            for(int i=0;i<origins.Length;i++)
            {
                if(!Finite(origins[i])||!Finite(attachments[i])||!float.IsFinite(rest[i])||rest[i]<=0)throw new ArgumentException("Invalid tether anchor or rest length");
                soft=Mathf.Min(soft,Reach(origins[i],attachments[i],(double)rest[i]*(1d+slack),offset));hard=Mathf.Min(hard,Reach(origins[i],attachments[i],(double)rest[i]*(1d+maximum),offset));
            }
            float t=soft>=1||hard<=soft?Mathf.Min(soft,hard):soft+(hard-soft)*(1-Mathf.Exp(-(1-soft)/(hard-soft)));
            var limited=offset*t;tension=0;
            for(int i=0;i<origins.Length;i++)
            {
                double x=(double)attachments[i].x+limited.x-origins[i].x,y=(double)attachments[i].y+limited.y-origins[i].y,z=(double)attachments[i].z+limited.z-origins[i].z;
                double strain=Math.Sqrt(x*x+y*y+z*z)/rest[i]-1;
                tension=Mathf.Max(tension,maximum>slack?(float)Math.Max(0,Math.Min(1,(strain-slack)/(maximum-slack))):strain>=maximum?1:0);
            }
            return limited;
        }
    }
}
