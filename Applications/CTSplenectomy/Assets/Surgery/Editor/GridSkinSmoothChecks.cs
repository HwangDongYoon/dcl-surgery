using System;
using System.Linq;
using DCL.Surgery;
using UnityEngine;

public static class GridSkinSmoothChecks
{
    static void Need(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
    public static void Check()
    {
        const int side=5;const float rx=.12f,rz=.16f,h=.00001f;var rest=new Vector3[side*side];var current=new Vector3[rest.Length];
        for(int z=0;z<side;z++)for(int x=0;x<side;x++){int i=z*side+x;rest[i]=new Vector3(Mathf.Lerp(-rx,rx,(float)x/(side-1)),0,Mathf.Lerp(-rz,rz,(float)z/(side-1)));current[i]=rest[i];if(x>0&&x<side-1&&z>0&&z<side-1)current[i]+=new Vector3(.001f*(x-z),.003f*(x+2*z),.002f*(2*x-z));}
        var points=new[]{new Vector3(-2*h,0,.031f),new Vector3(-h,0,.031f),new Vector3(0,0,.031f),new Vector3(h,0,.031f),new Vector3(2*h,0,.031f),new Vector3(rx+h,0,.031f),Vector3.zero};
        var e=new TissueSkinGridEmbedding(rest.Length,points,Vector3.zero,rx,rz,side);var one=e.Offsets(rest,current,1);var eight=e.Offsets(rest,current,8);
        Need(one.SequenceEqual(eight),"Parallel grid offsets differ");float left=(one[2].y-one[1].y)/h,right=(one[3].y-one[2].y)/h;
        Need(Mathf.Abs(left-right)<.005f,"Grid-cell boundary has a slope jump");Need(one[5]==Vector3.zero,"Outside fixed boundary did not remain fixed");Need(one[6]==current[12]-rest[12],"Grid node contact was not preserved");
        foreach(bool xAxis in new[]{true,false})foreach(float fraction in new[]{-1f,-.5f,0f,.5f,1f})
        {
            float seam=fraction*(xAxis?rx:rz);
            Vector3 Point(float coordinate)=>xAxis?new Vector3(coordinate,0,.031f):new Vector3(.023f,0,coordinate);
            var near=new[]{Point(seam-h),Point(seam),Point(seam+h)};
            var sample=new TissueSkinGridEmbedding(rest.Length,near,Vector3.zero,rx,rz,side).Offsets(rest,current,1);
            var a=(sample[1]-sample[0])/h;var b=(sample[2]-sample[1])/h;Need((a-b).magnitude<.005f,"Boundary slope discontinuity");
        }
        var corners=new[]{new Vector3(-rx-h,0,-rz-h),new Vector3(-rx-h,0,rz+h),new Vector3(rx+h,0,-rz-h),new Vector3(rx+h,0,rz+h)};
        Need(new TissueSkinGridEmbedding(rest.Length,corners,Vector3.zero,rx,rz,side).Offsets(rest,current,8).All(v=>v==Vector3.zero),"Outside corner moved");
        foreach(int chunks in new[]{1,8}){var huge=(Vector3[])current.Clone();huge[12]=new Vector3(float.MaxValue,0,0);var opposite=(Vector3[])rest.Clone();opposite[12]=new Vector3(-float.MaxValue,0,0);bool rejected=false;try{e.Offsets(opposite,huge,chunks);}catch(ArithmeticException){rejected=true;}Need(rejected,"Nonfinite lattice offset accepted");}
        bool invalid=false;try{e.Offsets(rest,current,0);}catch(ArgumentException){invalid=true;}Need(invalid&&e.Offsets(rest,current,8).SequenceEqual(one),"Invalid input did not reject or recover");
        Debug.Log("DCL_GRID_SKIN_SMOOTH_PROBE PASS serialParallelExact=true cellSlopeLeft="+left.ToString("R")+" cellSlopeRight="+right.ToString("R")+" bothAxesAllComponents=true cornersPinned=true outsidePinned=true gridNodeExact=true invalidRetry=true synthetic=true patient=false measured=false gpu=false");
    }
}
