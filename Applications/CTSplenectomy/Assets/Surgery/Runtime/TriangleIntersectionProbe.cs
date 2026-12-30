using System;
using UnityEngine;
namespace DCL.Surgery
{
    // Experimental discrete surface test; this is not a continuous collision or penetration-depth solver.
    public static class TriangleIntersectionProbe
    {
        struct D
        {
            public double x,y,z;
            public D(Vector3 v){x=v.x;y=v.y;z=v.z;}
            public static D operator -(D a,D b)=>new D{x=a.x-b.x,y=a.y-b.y,z=a.z-b.z};
            public static D Cross(D a,D b)=>new D{x=a.y*b.z-a.z*b.y,y=a.z*b.x-a.x*b.z,z=a.x*b.y-a.y*b.x};
            public static double Dot(D a,D b)=>a.x*b.x+a.y*b.y+a.z*b.z;
            public double Length=>Math.Sqrt(Dot(this,this));
        }
        static bool Finite(Vector3 p)=>float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);
        public static bool TryIntersect(Vector3 a0,Vector3 a1,Vector3 a2,Vector3 b0,Vector3 b1,Vector3 b2,float tolerance,out bool intersects)
        {
            intersects=false;if(!Finite(a0)||!Finite(a1)||!Finite(a2)||!Finite(b0)||!Finite(b1)||!Finite(b2)||!float.IsFinite(tolerance)||tolerance<0)return false;
            var a=new[]{new D(a0),new D(a1),new D(a2)};var b=new[]{new D(b0),new D(b1),new D(b2)};
            var ae=new[]{a[1]-a[0],a[2]-a[1],a[0]-a[2]};var be=new[]{b[1]-b[0],b[2]-b[1],b[0]-b[2]};
            var na=D.Cross(ae[0],ae[1]);var nb=D.Cross(be[0],be[1]);
            double maxA=Math.Max(ae[0].Length,Math.Max(ae[1].Length,ae[2].Length)),maxB=Math.Max(be[0].Length,Math.Max(be[1].Length,be[2].Length));
            if(maxA==0||maxB==0||na.Length<=tolerance*maxA||nb.Length<=tolerance*maxB)return false;
            bool Separated(D axis)
            {
                double length=axis.Length;if(length==0)return false;
                double amin=D.Dot(a[0],axis),amax=amin,bmin=D.Dot(b[0],axis),bmax=bmin;
                for(int i=1;i<3;i++){double av=D.Dot(a[i],axis),bv=D.Dot(b[i],axis);amin=Math.Min(amin,av);amax=Math.Max(amax,av);bmin=Math.Min(bmin,bv);bmax=Math.Max(bmax,bv);}
                return amin>bmax+tolerance*length||bmin>amax+tolerance*length;
            }
            if(Separated(na)||Separated(nb))return true;
            for(int i=0;i<3;i++)for(int j=0;j<3;j++)if(Separated(D.Cross(ae[i],be[j])))return true;
            for(int i=0;i<3;i++)if(Separated(D.Cross(na,ae[i]))||Separated(D.Cross(nb,be[i])))return true;
            intersects=true;return true;
        }
    }
}
