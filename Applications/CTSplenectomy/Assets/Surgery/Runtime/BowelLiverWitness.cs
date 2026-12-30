using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // shortcut: bounded rest-pose vertex samples and one selected face cannot prove whole-surface or continuous collision safety.
    internal sealed class BowelLiverWitness
    {
        readonly SignedMeshDistance liver;
        readonly Vector3[] original, accepted;
        readonly int[] indices;
        readonly BaselinePenetrationGuard baseline;
        readonly float[] originalDistances;
        Vector3[] cachePoints,cacheNearest;float[] cacheDistances;bool[] cacheKnown;long cacheRevision;
        FaceInteriorWitnessProbe face;
        internal int ParallelChunks {get;set;}
        readonly int divisions;
        readonly float tolerance;

        // The caller owns the original liver distance object exclusively during background preparation.
        internal BowelLiverWitness(SignedMeshDistance liver, Vector3[] bowel, Bounds liverBounds, int uniformCount, int nearCount, float margin, int divisions, float tolerance, bool allNear=false)
        {
            if(liver==null||bowel==null||bowel.Length<2||uniformCount<2||nearCount<1||!float.IsFinite(margin)||margin<0||divisions<1||divisions>8||!float.IsFinite(tolerance)||tolerance<0)throw new ArgumentException("Invalid bowel contact inputs");
            this.liver=liver;this.divisions=divisions;this.tolerance=tolerance;original=(Vector3[])bowel.Clone();accepted=(Vector3[])bowel.Clone();
            float selectionMargin=allNear?margin+2*tolerance:margin;if(!float.IsFinite(selectionMargin)||!float.IsFinite(selectionMargin*selectionMargin))throw new ArgumentException("Invalid bowel witness margin");
            var near=new List<(float distance,int index,float signed,bool known)>();
            for(int i=0;i<original.Length;i++)
            {
                var p=original[i];if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z))throw new ArgumentException("Nonfinite bowel vertex");
                float sq=0;for(int axis=0;axis<3;axis++){float gap=p[axis]<liverBounds.min[axis]?liverBounds.min[axis]-p[axis]:p[axis]>liverBounds.max[axis]?p[axis]-liverBounds.max[axis]:0;sq+=gap*gap;}
                if(sq>selectionMargin*selectionMargin)continue;
                // Unknown inside/outside classification does not remove a nearby point from selection.
                bool known=liver.TryDistance(p,out float signed,out var closest,out int triangle);if(triangle<0)throw new InvalidOperationException("Unknown nearest liver point");
                float d=(p-closest).sqrMagnitude;if(!float.IsFinite(d))throw new InvalidOperationException("Invalid nearest liver point");near.Add((d,i,signed,known));
            }
            near.Sort((a,b)=>{int d=a.distance.CompareTo(b.distance);return d!=0?d:a.index.CompareTo(b.index);});
            if(near.Count==0)throw new InvalidOperationException("No nearby bowel witnesses");
            int count=Math.Min(uniformCount,original.Length);var selected=new List<int>();var seen=new HashSet<int>();
            for(int i=0;i<count;i++){int index=(int)((long)i*(original.Length-1)/(count-1));if(seen.Add(index))selected.Add(index);}
            for(int i=0;i<near.Count;i++){if(allNear?(near[i].known&&near[i].signed>margin+2*tolerance):i>=nearCount)continue;if(seen.Add(near[i].index))selected.Add(near[i].index);}
            indices=selected.ToArray();var distances=new float[indices.Length];
            for(int i=0;i<indices.Length;i++)if(!liver.TryDistance(original[indices[i]],out distances[i]))throw new InvalidOperationException("Unknown original bowel contact");
            originalDistances=(float[])distances.Clone();baseline=new BaselinePenetrationGuard(distances,tolerance);
        }
        internal BowelLiverWitness CloneFor(SignedMeshDistance clonedLiver)
        {
            if(clonedLiver==null||ReferenceEquals(clonedLiver,liver))throw new ArgumentException("Independent distance surface required");return new BowelLiverWitness(this,clonedLiver);
        }
        BowelLiverWitness(BowelLiverWitness source,SignedMeshDistance clonedLiver)
        {
            liver=clonedLiver;original=(Vector3[])source.original.Clone();accepted=(Vector3[])source.original.Clone();indices=(int[])source.indices.Clone();originalDistances=(float[])source.originalDistances.Clone();tolerance=source.tolerance;divisions=source.divisions;baseline=new BaselinePenetrationGuard(originalDistances,tolerance);ParallelChunks=source.ParallelChunks;
        }
        // Caller keeps liver at its original surface while preparing the face; commit only after accepted liver is restored and checked.
        internal FaceInteriorWitnessProbe PrepareFace(int[] triangle)=>new FaceInteriorWitnessProbe(liver,original,triangle,divisions,tolerance);
        internal bool CanSetFace(FaceInteriorWitnessProbe candidate,Vector3[] current)=>candidate!=null&&Accepts(current)&&candidate.Accepts(current);
        internal void SetFace(FaceInteriorWitnessProbe candidate){if(candidate==null)throw new ArgumentNullException(nameof(candidate));face=candidate;}
        internal bool Accepts(Vector3[] candidate)=>AcceptsCancelable(candidate,default);
        internal bool AcceptsCancelable(Vector3[] candidate,System.Threading.CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();if(candidate==null||candidate.Length!=original.Length)return false;
            if(ParallelChunks>0){var result=EvaluateCancelable(candidate,ParallelChunks,-1,cancellation);return AcceptsEvaluation(result)&&(face==null||face.Accepts(candidate));}
            var distances=new float[indices.Length];
            for(int i=0;i<indices.Length;i++){cancellation.ThrowIfCancellationRequested();if(!liver.TryDistance(candidate[indices[i]],out distances[i]))return false;}
            return baseline.Accepts(distances)&&(face==null||face.Accepts(candidate));
        }
        internal (bool[] known,float[] distances,Exception[] errors) Evaluate(Vector3[] candidate,int chunks,int faultIndex=-1)=>EvaluateCancelable(candidate,chunks,faultIndex,default);
        internal (bool[] known,float[] distances,Exception[] errors) EvaluateCancelable(Vector3[] candidate,int chunks,int faultIndex,System.Threading.CancellationToken cancellation)
        {
            var oldPoints=cachePoints;var oldNearest=cacheNearest;var oldKnown=cacheKnown;var oldDistances=cacheDistances;bool reuse=faultIndex<0&&oldPoints!=null&&cacheRevision==liver.SurfaceRevision&&oldPoints.Length==indices.Length;cachePoints=null;cancellation.ThrowIfCancellationRequested();if(candidate==null||candidate.Length!=original.Length||chunks<0)throw new ArgumentException("Invalid diagnostic candidate");
            var known=new bool[indices.Length];var distances=new float[indices.Length];var errors=new Exception[indices.Length];var points=faultIndex<0?new Vector3[indices.Length]:null;var nearest=faultIndex<0?new Vector3[indices.Length]:null;
            void Range(int first,int last){for(int i=first;i<last;i++){
                cancellation.ThrowIfCancellationRequested();try{if(i==faultIndex)throw new InvalidOperationException("Injected sample failure "+i);var p=candidate[indices[i]];if(points!=null)points[i]=p;if(reuse&&oldPoints[i].Equals(p)){known[i]=oldKnown[i];distances[i]=oldDistances[i];nearest[i]=oldNearest[i];}else{known[i]=liver.TryDistance(p,out distances[i],out var close,out _);if(nearest!=null)nearest[i]=close;}}catch(Exception e){errors[i]=e;}}}
            if(chunks>0&&faultIndex<0)
            {
                // Exact liver distances for the samples not reused from the cache run as one batch (Burst when available).
                var queryIndex=new int[indices.Length];var queryPoints=new Vector3[indices.Length];int queryCount=0;
                for(int i=0;i<indices.Length;i++){var p=candidate[indices[i]];points[i]=p;if(reuse&&oldPoints[i].Equals(p)){known[i]=oldKnown[i];distances[i]=oldDistances[i];nearest[i]=oldNearest[i];}else{queryIndex[queryCount]=i;queryPoints[queryCount]=p;queryCount++;}}
                var signed=new float[queryCount];var close=new Vector3[queryCount];var ok=new bool[queryCount];liver.TryDistanceBatch(queryPoints,queryCount,signed,close,ok,cancellation);
                for(int k=0;k<queryCount;k++){int i=queryIndex[k];known[i]=ok[k];distances[i]=signed[k];nearest[i]=close[k];}
            }
            else if(chunks==0)Range(0,indices.Length);else System.Threading.Tasks.Parallel.For(0,chunks,new System.Threading.Tasks.ParallelOptions{CancellationToken=cancellation},chunk=>Range((int)((long)indices.Length*chunk/chunks),(int)((long)indices.Length*(chunk+1)/chunks)));
            cancellation.ThrowIfCancellationRequested();if(points!=null&&Array.TrueForAll(errors,e=>e==null)){cachePoints=points;cacheNearest=nearest;cacheKnown=known;cacheDistances=distances;cacheRevision=liver.SurfaceRevision;}return (known,distances,errors);
        }
        internal bool AcceptsEvaluation((bool[] known,float[] distances,Exception[] errors) result)
        {for(int i=0;i<result.known.Length;i++){if(result.errors[i]!=null)throw result.errors[i];if(!result.known[i])return false;}return baseline.Accepts(result.distances);}
        internal bool CachedCorrectionMatches(Vector3[] candidate,System.Threading.CancellationToken cancellation)
        {
            bool same=candidate!=null&&candidate.Length==original.Length&&cachePoints!=null&&cacheRevision==liver.SurfaceRevision&&cachePoints.Length==indices.Length;for(int i=0;same&&i<indices.Length;i++){cancellation.ThrowIfCancellationRequested();same=cachePoints[i].Equals(candidate[indices[i]]);}return same;
        }
        internal bool TryLocalCorrection(Vector3[] candidate,BowelLocalCorrection local)=>LocalCorrectionStatus(candidate,local)>0;
        internal int LocalCorrectionStatus(Vector3[] candidate,BowelLocalCorrection local)=>LocalCorrectionStatusCancelable(candidate,local,default);
        internal int LocalCorrectionStatusCancelable(Vector3[] candidate,BowelLocalCorrection local,System.Threading.CancellationToken cancellation)
        {
            if(candidate==null||candidate.Length!=original.Length||local==null)return -1;bool same=CachedCorrectionMatches(candidate,cancellation);var constraints=ContactCorrectionSamples.CollectCancelable(liver,candidate,indices,baseline,ParallelChunks,cancellation,same?cacheDistances:null,same?cacheNearest:null,same?cacheKnown:null);if(constraints==null)return -1;
            if(face!=null&&!face.AppendCorrections(candidate,constraints))return -1;return constraints.Count==0?0:local.ApplyCancelable(candidate,constraints,cancellation)?1:-1;
        }
        internal bool Uses(SignedMeshDistance surface)=>ReferenceEquals(liver,surface);
        internal bool AcceptsCurrent()=>Accepts(accepted);
        internal Vector3[] SnapshotAccepted()=>(Vector3[])accepted.Clone();
        internal void CopyAcceptedTo(Vector3[] destination){if(destination==null||destination.Length!=accepted.Length)throw new ArgumentException("Bowel snapshot size");Array.Copy(accepted,destination,accepted.Length);}
        internal void Commit(Vector3[] candidate){if(candidate==null||candidate.Length!=accepted.Length)throw new ArgumentException("Bowel surface topology changed");Array.Copy(candidate,accepted,accepted.Length);}
    }
}
