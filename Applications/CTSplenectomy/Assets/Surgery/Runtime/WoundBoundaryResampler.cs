using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Experimental: CPU preparation only; the caller owns texture publication.
    public static class WoundBoundaryResampler
    {
        static bool Valid(Vector3[] curve)
        {
            if(curve==null||curve.Length<2)return false;
            for(int i=0;i<curve.Length;i++)
            {
                var p=curve[i];if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z)||(i>0&&p.z<=curve[i-1].z))return false;
            }
            return true;
        }
        static double X(Vector3[] curve,double z)
        {
            int low=0,high=curve.Length-1;
            if(z<=curve[low].z)return curve[low].x;if(z>=curve[high].z)return curve[high].x;
            while(high-low>1){int middle=(low+high)/2;if(curve[middle].z<z)low=middle;else high=middle;}
            double fraction=(z-curve[low].z)/((double)curve[high].z-curve[low].z);
            return curve[low].x+((double)curve[high].x-curve[low].x)*fraction;
        }
        internal static double ReferenceCurveX(Vector3[] validatedCurve,double z)=>X(validatedCurve,z);
        public static bool TryDeviation(Vector3[] original,Vector3[] displayed,out float maximumError,out Vector2 uncovered)
        {
            maximumError=0;uncovered=default;if(!Valid(original)||!Valid(displayed))return false;
            float lo=Mathf.Max(original[0].z,displayed[0].z),hi=Mathf.Min(original[original.Length-1].z,displayed[displayed.Length-1].z);if(!(hi>lo))return false;
            double maximum=0;
            void Check(double z){maximum=Math.Max(maximum,Math.Abs(X(original,z)-X(displayed,z)));}
            Check(lo);Check(hi);
            foreach(var p in original)if(p.z>lo&&p.z<hi)Check(p.z);
            foreach(var p in displayed)if(p.z>lo&&p.z<hi)Check(p.z);
            float error=(float)maximum,start=(float)((double)lo-Math.Min(original[0].z,displayed[0].z)),end=(float)(Math.Max(original[original.Length-1].z,displayed[displayed.Length-1].z)-(double)hi);
            if(!float.IsFinite(error)||!float.IsFinite(start)||!float.IsFinite(end))return false;
            maximumError=error;uncovered=new Vector2(start,end);return true;
        }
        public static bool TryPrepareKnots(Vector3[] left,Vector3[] right,out Vector2 range,out Color[] knots)
        {
            range=default;knots=null;
            if(left==null||right==null||left.Length!=right.Length||!TryPrepare(left,right,2,out var common,out _,out _,out var uncovered)||!uncovered.Equals(Vector2.zero))return false;
            var result=new Color[left.Length];for(int i=0;i<result.Length;i++)result[i]=new Color(left[i].x,left[i].z,right[i].x,right[i].z);
            range=common;knots=result;return true;
        }
        public static bool TrySampleKnots(Color[] knots,float z,out Vector2 edges)
        {
            edges=default;if(knots==null||knots.Length<2||!float.IsFinite(z))return false;
            var first=knots[0];var last=knots[knots.Length-1];
            if(!float.IsFinite(first.g)||!float.IsFinite(first.a)||!float.IsFinite(last.g)||!float.IsFinite(last.a)||z<Mathf.Max(first.g,first.a)||z>Mathf.Min(last.g,last.a))return false;
            float Sample(bool right)
            {
                int low=0,high=knots.Length-1;
                while(high-low>1){int middle=(low+high)/2;float mz=right?knots[middle].a:knots[middle].g;if(mz<z)low=middle;else high=middle;}
                var a=knots[low];var b=knots[high];float az=right?a.a:a.g,bz=right?b.a:b.g;
                if(!float.IsFinite(az)||!float.IsFinite(bz)||bz<=az)return float.NaN;
                return Mathf.Lerp(right?a.b:a.r,right?b.b:b.r,Mathf.Clamp01((z-az)/(bz-az)));
            }
            float l=Sample(false),r=Sample(true);if(!float.IsFinite(l)||!float.IsFinite(r)||l>r)return false;
            edges=new Vector2(l,r);return true;
        }
        internal static bool TryEmulateKnotShader(Color[] knots,float z,out Vector2 edges)
        {
            edges=default;if(knots==null||knots.Length<2||knots.Length>2049||!float.IsFinite(z))return false;
            var first=knots[0];var last=knots[knots.Length-1];
            if(z<Mathf.Max(first.g,first.a)||z>Mathf.Min(last.g,last.a))return false;
            float Sample(bool right)
            {
                int low=0,high=knots.Length-1;for(int i=0;i<11;i++){if(high-low<=1)break;int middle=(low+high)/2;var knot=knots[middle];if((right?knot.a:knot.g)<z)low=middle;else high=middle;}
                if(high-low>1)return float.NaN;var a=knots[low];var b=knots[high];float az=right?a.a:a.g,bz=right?b.a:b.g;
                if(!float.IsFinite(az)||!float.IsFinite(bz)||bz<=az)return float.NaN;
                return Mathf.Lerp(right?a.b:a.r,right?b.b:b.r,Mathf.Clamp01((z-az)/(bz-az)));
            }
            float l=Sample(false),r=Sample(true);if(!float.IsFinite(l)||!float.IsFinite(r)||l>r)return false;edges=new Vector2(l,r);return true;
        }
        internal static bool TrySampleKnotTexture(Texture2D texture,float z,out Vector2 edges)
        {
            edges=default;if(texture==null||!texture.isReadable||texture.width!=1||texture.height<2||texture.filterMode!=FilterMode.Point||!float.IsFinite(z))return false;
            Color first=texture.GetPixel(0,0),last=texture.GetPixel(0,texture.height-1);
            if(z<Mathf.Max(first.g,first.a)||z>Mathf.Min(last.g,last.a))return false;
            float Sample(bool right)
            {
                int low=0,high=texture.height-1;while(high-low>1){int middle=(low+high)/2;var p=texture.GetPixel(0,middle);if((right?p.a:p.g)<z)low=middle;else high=middle;}
                var a=texture.GetPixel(0,low);var b=texture.GetPixel(0,high);float az=right?a.a:a.g,bz=right?b.a:b.g;
                if(!float.IsFinite(az)||!float.IsFinite(bz)||bz<=az)return float.NaN;
                return Mathf.Lerp(right?a.b:a.r,right?b.b:b.r,Mathf.Clamp01((z-az)/(bz-az)));
            }
            float l=Sample(false),r=Sample(true);if(!float.IsFinite(l)||!float.IsFinite(r)||l>r)return false;edges=new Vector2(l,r);return true;
        }
        public static bool TryPrepare(Vector3[] left,Vector3[] right,int count,out Vector2 range,out Vector2[] edges)
        {return TryPrepare(left,right,count,out range,out edges,out _,out _);}
        public static bool TryPrepare(Vector3[] left,Vector3[] right,int count,out Vector2 range,out Vector2[] edges,out float maximumError,out Vector2 uncovered)
        {
            range=default;edges=null;maximumError=0;uncovered=default;if(!Valid(left)||!Valid(right)||count<2)return false;
            float lo=Mathf.Max(left[0].z,right[0].z),hi=Mathf.Min(left[left.Length-1].z,right[right.Length-1].z);if(!(hi>lo))return false;
            bool Ordered(double z){double a=X(left,z),b=X(right,z);return double.IsFinite(a)&&double.IsFinite(b)&&a<=b;}
            if(!Ordered(lo)||!Ordered(hi))return false;
            // The difference is linear between successive knots; test knots from both curves.
            foreach(var point in left)if(point.z>lo&&point.z<hi&&!Ordered(point.z))return false;
            foreach(var point in right)if(point.z>lo&&point.z<hi&&!Ordered(point.z))return false;
            var prepared=new Vector2[count];for(int i=0;i<count;i++)
            {
                double z=lo+((double)hi-lo)*i/(count-1),a=X(left,z),b=X(right,z);float x=(float)a,y=(float)b;
                if(!float.IsFinite(x)||!float.IsFinite(y)||x>y)return false;prepared[i]=new Vector2(x,y);
            }
            double maxError=0;
            void CheckKnots(Vector3[] curve,bool isLeft)
            {
                foreach(var point in curve)
                {
                    if(point.z<lo||point.z>hi)continue;double scaled=((double)point.z-lo)/((double)hi-lo)*(count-1);int a=Math.Min(count-2,Math.Max(0,(int)Math.Floor(scaled)));double fraction=scaled-a;
                    double one=isLeft?prepared[a].x:prepared[a].y,two=isLeft?prepared[a+1].x:prepared[a+1].y;
                    maxError=Math.Max(maxError,Math.Abs(point.x-(one+(two-one)*fraction)));
                }
            }
            CheckKnots(left,true);CheckKnots(right,false);
            for(int i=0;i<count;i++){double z=lo+((double)hi-lo)*i/(count-1);maxError=Math.Max(maxError,Math.Abs(prepared[i].x-X(left,z)));maxError=Math.Max(maxError,Math.Abs(prepared[i].y-X(right,z)));}
            float error=(float)maxError;float startGap=(float)((double)lo-Math.Min(left[0].z,right[0].z)),endGap=(float)(Math.Max(left[left.Length-1].z,right[right.Length-1].z)-(double)hi);
            if(!float.IsFinite(error)||!float.IsFinite(startGap)||!float.IsFinite(endGap))return false;
            range=new Vector2(lo,hi);edges=prepared;maximumError=error;uncovered=new Vector2(startGap,endGap);return true;
        }
    }
}
