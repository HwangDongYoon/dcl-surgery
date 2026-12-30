using System;

namespace DCL.Surgery
{
    // shortcut: sampled signed distances cannot prove triangle-level or continuous collision safety.
    public sealed class BaselinePenetrationGuard
    {
        readonly float[] baseline;
        readonly float tolerance;

        public BaselinePenetrationGuard(float[] signedDistances,float distanceTolerance)
        {
            if(signedDistances==null||signedDistances.Length==0||!float.IsFinite(distanceTolerance)||distanceTolerance<0)throw new ArgumentException("Invalid penetration baseline");
            foreach(var distance in signedDistances)if(!float.IsFinite(distance))throw new ArgumentException("Nonfinite penetration baseline");
            baseline=(float[])signedDistances.Clone();tolerance=distanceTolerance;
        }

        public bool Accepts(float[] signedDistances)
        {
            if(signedDistances==null||signedDistances.Length!=baseline.Length)return false;
            for(int i=0;i<baseline.Length;i++)
                if(!float.IsFinite(signedDistances[i])||(double)signedDistances[i]<Math.Min(0,baseline[i])-(double)tolerance)return false;
            return true;
        }
        internal float Limit(int i)=>(float)(Math.Min(0,baseline[i])-(double)tolerance);
    }
}
