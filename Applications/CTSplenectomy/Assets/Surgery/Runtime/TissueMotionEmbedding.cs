using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Computes local-space offsets only; the existing skin bridge remains the mesh writer.
    public sealed class TissueMotionEmbedding
    {
        public readonly struct Binding
        {
            public readonly int A,B,C;
            public readonly Vector3 Weights;
            public Binding(int a,int b,int c,Vector3 weights){A=a;B=b;C=c;Weights=weights;}
        }
        readonly Binding[] bindings;
        readonly int controlCount;
        static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        public TissueMotionEmbedding(int count,Binding[] values)
        {
            if(count<=0||values==null)throw new ArgumentException("Invalid embedding input");
            controlCount=count;bindings=(Binding[])values.Clone();
            foreach(var b in bindings)
            {
                var w=b.Weights;
                if(b.A<0||b.B<0||b.C<0||b.A>=count||b.B>=count||b.C>=count||!Finite(w)||w.x<0||w.y<0||w.z<0||!Mathf.Approximately(w.x+w.y+w.z,1))throw new ArgumentException("Invalid embedding binding");
            }
        }
        public Vector3[] Offsets(Vector3[] rest,Vector3[] current)=>Offsets(rest,current,1);
        public Vector3[] Offsets(Vector3[] rest,Vector3[] current,int chunks)
        {
            if(chunks<1||chunks>32)throw new ArgumentOutOfRangeException(nameof(chunks));
            if(rest==null||current==null||rest.Length!=controlCount||current.Length!=controlCount)throw new ArgumentException("Control mesh mismatch");
            var delta=new Vector3[controlCount];
            for(int i=0;i<controlCount;i++){if(!Finite(rest[i])||!Finite(current[i]))throw new ArgumentException("Nonfinite control position");delta[i]=current[i]-rest[i];}
            var result=new Vector3[bindings.Length];
            void EvaluateRange(int first,int last)
            {
                for(int i=first;i<last;i++)
                {
                    var b=bindings[i];var w=b.Weights;float sum=w.x+w.y+w.z;
                    result[i]=(delta[b.A]*w.x+delta[b.B]*w.y+delta[b.C]*w.z)/sum;
                    if(!Finite(result[i]))throw new ArithmeticException("Nonfinite embedded offset");
                }
            }
            if(chunks==1)EvaluateRange(0,result.Length);
            else try{System.Threading.Tasks.Parallel.For(0,chunks,chunk=>EvaluateRange((int)((long)result.Length*chunk/chunks),(int)((long)result.Length*(chunk+1)/chunks)));}
            catch(AggregateException error){foreach(var failure in error.Flatten().InnerExceptions)if(!(failure is ArithmeticException))throw;throw new ArithmeticException("Nonfinite embedded offset");}
            return result;
        }
    }
}
