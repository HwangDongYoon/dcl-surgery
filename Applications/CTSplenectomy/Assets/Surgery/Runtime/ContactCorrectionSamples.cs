using System;
using System.Collections.Generic;
using UnityEngine;
namespace DCL.Surgery
{
    // Experimental: parallel distance queries preserve the original witness order.
    internal static class ContactCorrectionSamples
    {
        internal static List<(int index,Vector3 delta)> Collect(SignedMeshDistance liver,Vector3[] candidate,int[] indices,BaselinePenetrationGuard baseline,int chunks)=>CollectCancelable(liver,candidate,indices,baseline,chunks,default);
        internal static List<(int index,Vector3 delta)> CollectCancelable(SignedMeshDistance liver,Vector3[] candidate,int[] indices,BaselinePenetrationGuard baseline,int chunks,System.Threading.CancellationToken cancellation,float[] cachedDistances=null,Vector3[] cachedNearest=null,bool[] cachedKnown=null,bool[] boundedSafe=null)
        {
            cancellation.ThrowIfCancellationRequested();if(boundedSafe!=null&&(cachedDistances==null||boundedSafe.Length!=indices.Length))throw new ArgumentException("Invalid bounded cache");if(cachedDistances!=null&&(cachedNearest==null||cachedKnown==null||cachedDistances.Length!=indices.Length||cachedNearest.Length!=indices.Length||cachedKnown.Length!=indices.Length))throw new ArgumentException("Invalid contact cache");foreach(int index in indices)if(index<0||index>=candidate.Length)throw new ArgumentException("Invalid contact correction index");
            var deltas=new Vector3[indices.Length];var state=new byte[indices.Length];
            float[] batchDistances=null;Vector3[] batchNearest=null;bool[] batchKnown=null;
            if(cachedDistances==null&&chunks>1)
            {
                // One batch of exact liver distances (Burst when available); the evaluation below keeps the original order of decisions.
                var points=new Vector3[indices.Length];for(int i=0;i<indices.Length;i++)points[i]=candidate[indices[i]];
                batchDistances=new float[indices.Length];batchNearest=new Vector3[indices.Length];batchKnown=new bool[indices.Length];liver.TryDistanceBatch(points,indices.Length,batchDistances,batchNearest,batchKnown,cancellation);
            }
            void Evaluate(int i)
            {
                if(boundedSafe!=null&&boundedSafe[i])return;var point=candidate[indices[i]];float d;Vector3 nearest;if(cachedDistances!=null){if(!cachedKnown[i]){state[i]=2;return;}d=cachedDistances[i];nearest=cachedNearest[i];}else if(batchKnown!=null){if(!batchKnown[i]){state[i]=2;return;}d=batchDistances[i];nearest=batchNearest[i];}else if(!liver.TryDistance(point,out d,out nearest,out _)){state[i]=2;return;}float deficit=baseline.Limit(i)-d;if(deficit<=0)return;
                // Push past float rounding while retaining the original contact guard.
                var direction=nearest-point;float length=direction.magnitude;if(d>=0||!float.IsFinite(length)||length<=0){state[i]=2;return;}float padding=4f*1.1920929e-7f*Mathf.Max(Mathf.Abs(point.x),Mathf.Max(Mathf.Abs(point.y),Mathf.Abs(point.z)));deltas[i]=direction*((deficit+padding)/length);state[i]=1;
            }
            if(chunks>1)System.Threading.Tasks.Parallel.For(0,chunks,new System.Threading.Tasks.ParallelOptions{CancellationToken=cancellation},(part,loop)=>{int first=(int)((long)indices.Length*part/chunks),last=(int)((long)indices.Length*(part+1)/chunks);for(int i=first;i<last&&!loop.IsStopped;i++){cancellation.ThrowIfCancellationRequested();Evaluate(i);if(state[i]==2){loop.Stop();break;}}});
            else for(int i=0;i<indices.Length;i++){cancellation.ThrowIfCancellationRequested();Evaluate(i);if(state[i]==2)break;}
            cancellation.ThrowIfCancellationRequested();var constraints=new List<(int index,Vector3 delta)>();for(int i=0;i<indices.Length;i++){if(state[i]==2)return null;if(state[i]==1)constraints.Add((indices[i],deltas[i]));}return constraints;
        }
    }
}
