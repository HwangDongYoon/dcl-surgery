using System;
using UnityEngine;

namespace DCL.Surgery
{
    // shortcut: sampled vertices do not prove triangle-level or continuous collision safety.
    public sealed class SampledOrganContact
    {
        readonly SignedMeshDistance liver;
        BaselinePenetrationGuard baseline;
        int[] indices;
        Vector3[] accepted;
        readonly Vector3[] acceptedLiver,initialLiver,initialStomach,acceptedStomach;
        FaceInteriorWitnessProbe selectedFace;
        BowelLiverWitness bowel;
        float[] distances,initialDistances; double[] referenceLower;
        readonly float tolerance;readonly bool nearestCorrection,boundEnabled;
        internal bool ExperimentalRigidCorrection=>boundEnabled;
        readonly int vertexCount,coreCount,faceDivisions,projectionPasses,refitDepth;
        Vector3[] rejectedLiver,rejectedBowel;
        Vector3 rejectedCorrection;
        bool liverSurfaceDirty;long acceptedSurfaceRevision;
        internal bool HasSelectedFaceForTest=>selectedFace!=null;
        internal int WitnessCountForTest=>indices.Length;
        internal bool HasWitnessForTest(int index)=>Array.IndexOf(indices,index)>=0;
        static long refitTicks,queryTicks;static int refitCount,queryCount;
        public static void ResetMeasurement(){refitTicks=queryTicks=0;refitCount=queryCount=0;}
        public static string Measurement=>" refitMs="+(refitTicks*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" refits="+refitCount+" queryMs="+(queryTicks*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" queries="+queryCount;
        void Refit(Vector3[] vertices){long start=System.Diagnostics.Stopwatch.GetTimestamp();try{liver.RefitValidatedVerticesParallel(vertices,refitDepth);if(ReferenceEquals(vertices,acceptedLiver))acceptedSurfaceRevision=liver.SurfaceRevision;}finally{refitTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-start;refitCount++;}}
        public SampledOrganContact(SignedMeshDistance liverSurface,Vector3[] liverVertices,Vector3[] stomach,int sampleCount,float tolerance,int faceDivisions,int projectionPasses,int refitDepth,float maximumRelativeMotion=0,(int[] indices,float[] distances)? preparedWitness=null,bool experimentalReferenceContact=false)
        {
            if(liverSurface==null||liverVertices==null||liverVertices.Length==0||stomach==null||stomach.Length<2||sampleCount<2||faceDivisions<1||faceDivisions>8||projectionPasses<1||refitDepth<1||refitDepth>5||!float.IsFinite(tolerance)||tolerance<0)throw new ArgumentException("Invalid organ contact inputs");
            boundEnabled=experimentalReferenceContact;nearestCorrection=maximumRelativeMotion>0||preparedWitness.HasValue;liver=liverSurface;this.tolerance=tolerance;this.faceDivisions=faceDivisions;this.projectionPasses=projectionPasses;this.refitDepth=refitDepth;acceptedLiver=(Vector3[])liverVertices.Clone();initialLiver=(Vector3[])liverVertices.Clone();initialStomach=(Vector3[])stomach.Clone();acceptedStomach=(Vector3[])stomach.Clone();liver.RefitValidatedVerticesParallel(acceptedLiver,refitDepth);acceptedSurfaceRevision=liver.SurfaceRevision;vertexCount=stomach.Length;int count=Math.Min(sampleCount,stomach.Length);indices=new int[count];accepted=new Vector3[count];distances=new float[count];
            if(preparedWitness.HasValue)
            {
                var prepared=preparedWitness.Value;if(prepared.indices==null||prepared.distances==null||prepared.indices.Length<2||prepared.indices.Length!=prepared.distances.Length)throw new ArgumentException("Invalid witness template");indices=(int[])prepared.indices.Clone();distances=(float[])prepared.distances.Clone();accepted=new Vector3[indices.Length];for(int i=0;i<indices.Length;i++){if(indices[i]<0||indices[i]>=stomach.Length||!float.IsFinite(distances[i]))throw new ArgumentException("Invalid witness template");accepted[i]=stomach[indices[i]];}
            }
            else
            {
            for(int i=0;i<count;i++){indices[i]=(int)((long)i*(stomach.Length-1)/(count-1));accepted[i]=stomach[indices[i]];if(!liver.TryDistance(accepted[i],out distances[i]))throw new InvalidOperationException("Unknown baseline organ contact");}
            if(maximumRelativeMotion>0)
            {
                var near=new System.Collections.Generic.List<int>();for(int i=0;i<count;i++)if(distances[i]<=maximumRelativeMotion+2*tolerance)near.Add(i);if(near.Count<2){for(int i=0;i<count&&near.Count<2;i++)if(!near.Contains(i))near.Add(i);near.Sort();}
                var filteredIndices=new int[near.Count];var filteredAccepted=new Vector3[near.Count];var filteredDistances=new float[near.Count];for(int i=0;i<near.Count;i++){int j=near[i];filteredIndices[i]=indices[j];filteredAccepted[i]=accepted[j];filteredDistances[i]=distances[j];}indices=filteredIndices;accepted=filteredAccepted;distances=filteredDistances;
            }
            }
            coreCount=indices.Length;initialDistances=(float[])distances.Clone();referenceLower=boundEnabled?new double[indices.Length]:null;if(boundEnabled)for(int i=0;i<indices.Length;i++)referenceLower[i]=liver.ReferenceBoxDistanceLower(initialStomach[indices[i]]);baseline=new BaselinePenetrationGuard(initialDistances,tolerance);
        }
        internal static (int[] indices,float[] distances) PrepareAllNear(SignedMeshDistance liver,Vector3[] points,float margin,float tolerance,int workers,System.Threading.CancellationToken cancellation)
        {
            // Bounded: with every pool thread taken, the hand pose on the main thread waits for its own short parallel search.
            var all=new float[points.Length];System.Threading.Tasks.Parallel.For(0,points.Length,new System.Threading.Tasks.ParallelOptions{CancellationToken=cancellation,MaxDegreeOfParallelism=workers},i=>{cancellation.ThrowIfCancellationRequested();if(!liver.TryBaselineDistance(points[i],out all[i]))throw new InvalidOperationException("Unknown original organ contact");});var selected=new System.Collections.Generic.List<int>();for(int i=0;i<all.Length;i++){cancellation.ThrowIfCancellationRequested();if(all[i]<=margin+2*tolerance)selected.Add(i);}for(int i=0;i<all.Length&&selected.Count<2;i++)if(!selected.Contains(i))selected.Add(i);selected.Sort();var indexes=selected.ToArray();var distances=new float[indexes.Length];for(int i=0;i<indexes.Length;i++)distances[i]=all[indexes[i]];return(indexes,distances);
        }
        // Add grab witnesses against the original baseline, never a later penetrated surface.
        public bool IncludeStomachVertices(int[] requested,Vector3[] current)
        {
            if(requested==null||requested.Length>3||current==null||current.Length!=vertexCount)throw new ArgumentException("Invalid stomach witnesses");
            var extra=new System.Collections.Generic.List<int>();foreach(int index in requested){if(index<0||index>=vertexCount)throw new ArgumentException("Invalid stomach witness index");if(Array.IndexOf(indices,index,0,coreCount)<0&&!extra.Contains(index))extra.Add(index);}
            if(!CheckStomach(current))return false;bool same=indices.Length==coreCount+extra.Count;for(int i=0;same&&i<extra.Count;i++)same=indices[coreCount+i]==extra[i];if(same)return true;
            var nextIndices=new int[coreCount+extra.Count];var nextBaseline=new float[nextIndices.Length];var nextPoints=new Vector3[nextIndices.Length];var nextDistances=new float[nextIndices.Length];
            Array.Copy(indices,nextIndices,coreCount);Array.Copy(initialDistances,nextBaseline,coreCount);for(int i=0;i<extra.Count;i++)nextIndices[coreCount+i]=extra[i];
            if(extra.Count>0)try
            {
                Refit(initialLiver);for(int i=coreCount;i<nextIndices.Length;i++)if(!liver.TryDistance(initialStomach[nextIndices[i]],out nextBaseline[i]))throw new InvalidOperationException("Unknown original contact witness");
            }
            finally{Refit(acceptedLiver);liverSurfaceDirty=false;}
            for(int i=0;i<nextIndices.Length;i++){nextPoints[i]=current[nextIndices[i]];if(!liver.TryDistance(nextPoints[i],out nextDistances[i]))throw new InvalidOperationException("Unknown current contact witness");}
            var nextGuard=new BaselinePenetrationGuard(nextBaseline,tolerance);if(!nextGuard.Accepts(nextDistances))return false;
            indices=nextIndices;initialDistances=nextBaseline;referenceLower=boundEnabled?new double[indices.Length]:null;if(boundEnabled)for(int i=0;i<indices.Length;i++)referenceLower[i]=liver.ReferenceBoxDistanceLower(initialStomach[indices[i]]);accepted=nextPoints;distances=nextDistances;baseline=nextGuard;return true;
        }
        // shortcut: one sampled face cannot guarantee whole-surface or continuous collision safety.
        public bool IncludeStomachFace(int[] face,Vector3[] current)
        {
            if(face==null||face.Length!=3||current==null||current.Length!=vertexCount)throw new ArgumentException("Invalid stomach face");
            if(liverSurfaceDirty){Refit(acceptedLiver);liverSurfaceDirty=false;}
            FaceInteriorWitnessProbe next;
            try{Refit(initialLiver);next=new FaceInteriorWitnessProbe(liver,initialStomach,face,faceDivisions,tolerance);}
            finally{Refit(acceptedLiver);liverSurfaceDirty=false;}
            if(!next.Accepts(current)||!IncludeStomachVertices(face,current))return false;
            selectedFace=next;return true;
        }
        bool Check(Vector3[] points,bool replace,bool commit=true,System.Threading.CancellationToken cancellation=default)
        {
            if(replace&&!commit&&scopedLiver!=null)try{if(CachedCorrectionMatches(points,cancellation)){Array.Copy(cacheDistances,distances,distances.Length);if(Array.Exists(cacheKnown,x=>!x)||!baseline.Accepts(distances)){rejectedCorrection=Vector3.zero;return false;}return true;}}catch{cachePoints=null;throw;}
            var normals=replace?null:new Vector3[indices.Length];var deficits=replace?null:new float[indices.Length];var known=new bool[indices.Length];
            bool capture=replace&&!commit&&scopedLiver!=null;var sampleExact=capture?new bool[indices.Length]:null;
            double liverMotion=0;
            if(capture&&boundEnabled)
            {
                for(int i=0;i<scopedLiver.Length;i++)liverMotion=Math.Max(liverMotion,UpperDisplacement(initialLiver[i],scopedLiver[i]));
            }
            var samplePoints=capture?new Vector3[indices.Length]:null;var sampleNearest=capture?new Vector3[indices.Length]:null;bool reuse=false;
            try{reuse=capture&&CacheSurfaceMatches(cancellation);}catch{if(capture)cachePoints=null;throw;}
            var oldPoints=cachePoints;var oldDistances=cacheDistances;var oldKnown=cacheKnown;var oldNearest=cacheNearest;if(capture)cachePoints=null;
            var queried=new bool[indices.Length];var queryPoints=new Vector3[indices.Length];var queryIndex=new int[indices.Length];
            System.Threading.Tasks.Parallel.For(0,indices.Length,new System.Threading.Tasks.ParallelOptions{CancellationToken=cancellation},i=>
            {
                cancellation.ThrowIfCancellationRequested();var point=replace?points[indices[i]]:accepted[i];if(!float.IsFinite(point.x)||!float.IsFinite(point.y)||!float.IsFinite(point.z))throw new InvalidOperationException("Invalid organ contact point");if(capture)samplePoints[i]=point;
                if(capture&&boundEnabled&&initialDistances[i]>0)
                {
                    double movement=UpperDisplacement(initialStomach[indices[i]],point);
                    double upper=NextUp(NextUp(liverMotion+movement)+2.0*tolerance);
                    if(double.IsFinite(upper)&&referenceLower[i]>upper){known[i]=true;distances[i]=0;return;}
                }
                if(capture)sampleExact[i]=true;if(reuse&&oldKnown[i]&&oldPoints[i].Equals(point)){distances[i]=oldDistances[i];known[i]=oldKnown[i];sampleNearest[i]=oldNearest[i];return;}queried[i]=true;queryPoints[i]=point;
            });
            // Exact liver distances for the remaining samples run as one batch (Burst when available).
            int queryCount=0;for(int i=0;i<indices.Length;i++)if(queried[i]){queryIndex[queryCount]=i;queryPoints[queryCount]=queryPoints[i];queryCount++;}
            var querySigned=new float[queryCount];var queryNearest=new Vector3[queryCount];var queryOk=new bool[queryCount];liver.TryDistanceBatch(queryPoints,queryCount,querySigned,queryNearest,queryOk,cancellation);
            System.Threading.Tasks.Parallel.For(0,queryCount,new System.Threading.Tasks.ParallelOptions{CancellationToken=cancellation},k=>
            {
                cancellation.ThrowIfCancellationRequested();int i=queryIndex[k];var point=queryPoints[k];distances[i]=querySigned[k];if(!queryOk[k])return;var closest=queryNearest[k];known[i]=true;if(capture)sampleNearest[i]=closest;
                if(!replace){float deficit=baseline.Limit(i)-distances[i];if(deficit>0){if(distances[i]>=0)throw new InvalidOperationException("Ambiguous contact direction");var separation=closest-point;float length=separation.magnitude;if(!float.IsFinite(length)||length<=0)throw new InvalidOperationException("Invalid contact normal");normals[i]=separation/length;deficits[i]=deficit;}}
            });
            if(capture){cacheBoundSafe=new bool[indices.Length];for(int i=0;i<indices.Length;i++){cacheBoundSafe[i]=!sampleExact[i]&&known[i];if(cacheBoundSafe[i])known[i]=false;}cachePoints=samplePoints;cacheNearest=sampleNearest;cacheKnown=known;cacheDistances=(float[])distances.Clone();cacheIndices=(int[])indices.Clone();cacheLiver=(Vector3[])scopedLiver.Clone();cacheRevision=liver.SurfaceRevision;}
            if(Array.Exists(known,x=>!x)&&(!capture||!AllKnownOrBounded(known,cacheBoundSafe))){rejectedCorrection=Vector3.zero;return false;}
            if(!baseline.Accepts(distances))
            {
                rejectedCorrection=Vector3.zero;if(!replace)for(int iteration=0;iteration<projectionPasses;iteration++)for(int i=0;i<indices.Length;i++){float violation=Vector3.Dot(rejectedCorrection,normals[i])+deficits[i];if(violation>0)rejectedCorrection-=normals[i]*violation;}
                return false;
            }
            if(replace&&commit)for(int i=0;i<indices.Length;i++)accepted[i]=points[indices[i]];return true;
        }
        // The witness was prepared using the same original liver surface before any organ moved.
        internal (Vector3[] liver,Vector3[] stomach,Vector3[] bowel) SnapshotAll()
        {if(bowel==null)throw new InvalidOperationException("Bowel contact unavailable");return ((Vector3[])acceptedLiver.Clone(),(Vector3[])acceptedStomach.Clone(),bowel.SnapshotAccepted());}
        internal void CopySnapshotTo((Vector3[] liver,Vector3[] stomach,Vector3[] bowel) target)
        {if(bowel==null||target.liver.Length!=acceptedLiver.Length||target.stomach.Length!=acceptedStomach.Length)throw new ArgumentException("Contact snapshot mismatch");Array.Copy(acceptedLiver,target.liver,acceptedLiver.Length);Array.Copy(acceptedStomach,target.stomach,acceptedStomach.Length);bowel.CopyAcceptedTo(target.bowel);}
        internal int CorrectionParallelChunks;
        bool scopedRefit;Vector3[] scopedLiver,cacheLiver,cachePoints,cacheNearest;float[] cacheDistances;bool[] cacheKnown,cacheBoundSafe;
        static double NextUp(double value)=>double.IsFinite(value)?BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(value)+1):value;
        static double UpperDisplacement(Vector3 a,Vector3 b)
        {
            double x=NextUp(Math.Abs((double)a.x-b.x)),y=NextUp(Math.Abs((double)a.y-b.y)),z=NextUp(Math.Abs((double)a.z-b.z));return 2*Math.Max(x,Math.Max(y,z));
        }
        static bool AllKnownOrBounded(bool[] known,bool[] bounded){for(int i=0;i<known.Length;i++)if(!known[i]&&!bounded[i])return false;return true;}int[] cacheIndices;long cacheRevision;
        bool MatchesAcceptedLiver(Vector3[] candidate)
        {if(candidate==null||candidate.Length!=acceptedLiver.Length)return false;for(int i=0;i<candidate.Length;i++)if(!candidate[i].Equals(acceptedLiver[i]))return false;return true;}
        internal void BeginCombinedCandidate(Vector3[] candidate)
        {
            if(scopedLiver!=null||candidate==null||candidate.Length!=acceptedLiver.Length)throw new InvalidOperationException("Invalid combined candidate scope");
            try{scopedRefit=liverSurfaceDirty||liver.SurfaceRevision!=acceptedSurfaceRevision||!MatchesAcceptedLiver(candidate);if(scopedRefit)Refit(candidate);scopedLiver=candidate;}catch(Exception failure){try{Refit(acceptedLiver);liverSurfaceDirty=false;}catch(Exception cleanup){throw new OrganCleanupException("Candidate surface restoration failed",new[]{failure,cleanup});}throw;}
        }
        internal void EndCombinedCandidate()=>EndCombinedCandidateCancelable(false,default);
        internal void EndCombinedCandidateCancelable(bool failed,System.Threading.CancellationToken cancellation)
        {
            if(scopedLiver==null)throw new InvalidOperationException("No combined candidate scope");
            try{if(scopedRefit||liver.SurfaceRevision!=acceptedSurfaceRevision)Refit(acceptedLiver);}catch(Exception error){throw new OrganCleanupException("Candidate surface restoration failed",new[]{error});}finally{scopedRefit=false;scopedLiver=null;if(failed||cancellation.IsCancellationRequested||cacheRevision!=liver.SurfaceRevision){cachePoints=cacheNearest=cacheLiver=null;cacheDistances=null;cacheKnown=null;cacheBoundSafe=null;cacheIndices=null;}liverSurfaceDirty=false;}
        }
        void RequireScopedCandidate(Vector3[] candidate){if(!ReferenceEquals(scopedLiver,candidate))throw new InvalidOperationException("Combined candidate changed during scope");}
        internal bool PreviewAll(Vector3[] nextLiver,Vector3[] nextStomach,Vector3[] nextBowel)
        {
            if(bowel==null||nextLiver==null||nextLiver.Length!=acceptedLiver.Length||nextStomach==null||nextStomach.Length!=vertexCount)throw new ArgumentException("Invalid combined candidate");
            rejectedLiver=null;rejectedBowel=null;
            if(scopedLiver!=null)
            {
                RequireScopedCandidate(nextLiver);if(selectedFace!=null&&!selectedFace.Accepts(nextStomach))return false;return Check(nextStomach,true,false)&&bowel.Accepts(nextBowel);
            }
            try{Refit(nextLiver);if(selectedFace!=null&&!selectedFace.Accepts(nextStomach))return false;return Check(nextStomach,true,false)&&bowel.Accepts(nextBowel);}
            finally{Refit(acceptedLiver);liverSurfaceDirty=false;}
        }
        // The caller invalidates stomachSafe whenever the scoped stomach changes.
        internal bool PreviewScopedWithCachedStomachCancelable(Vector3[] nextLiver,Vector3[] nextStomach,Vector3[] nextBowel,ref bool stomachSafe,System.Threading.CancellationToken cancellation)
        {
            if(bowel==null||nextLiver==null||nextLiver.Length!=acceptedLiver.Length||nextStomach==null||nextStomach.Length!=vertexCount)throw new ArgumentException("Invalid combined candidate");
            cancellation.ThrowIfCancellationRequested();RequireScopedCandidate(nextLiver);rejectedLiver=null;rejectedBowel=null;
            if(!stomachSafe)
            {
                if(selectedFace!=null&&!selectedFace.Accepts(nextStomach))return false;
                // Stomach and bowel only read the candidate liver tree, so the bowel check overlaps the stomach check. It is always joined before
                // returning because the caller restores the tree next; a bowel outcome is ignored when the stomach already rejects, as before.
                var bowelCheck=System.Threading.Tasks.Task.Run(()=>bowel.AcceptsCancelable(nextBowel,cancellation));bool stomachAccepted;
                try{stomachAccepted=Check(nextStomach,true,false,cancellation);}
                catch{try{bowelCheck.Wait();}catch(AggregateException){}throw;}
                bool bowelAccepted;try{bowelAccepted=bowelCheck.GetAwaiter().GetResult();}catch(Exception)when(!stomachAccepted){bowelAccepted=false;}
                if(!stomachAccepted)return false;stomachSafe=true;cancellation.ThrowIfCancellationRequested();return bowelAccepted;
            }
            cancellation.ThrowIfCancellationRequested();bool result=bowel.AcceptsCancelable(nextBowel,cancellation);cancellation.ThrowIfCancellationRequested();return result;
        }
        bool CacheSurfaceMatches(System.Threading.CancellationToken cancellation)
        {
            bool same=scopedLiver!=null&&cachePoints!=null&&cacheRevision==liver.SurfaceRevision&&cachePoints.Length==indices.Length&&cacheLiver.Length==scopedLiver.Length;
            for(int i=0;same&&i<cacheLiver.Length;i++){cancellation.ThrowIfCancellationRequested();same=cacheLiver[i].Equals(scopedLiver[i]);}
            for(int i=0;same&&i<indices.Length;i++){cancellation.ThrowIfCancellationRequested();same=cacheIndices[i]==indices[i];}return same;
        }
        internal bool CachedCorrectionMatches(Vector3[] points,System.Threading.CancellationToken cancellation)=>CachedBoundMatches(points,cancellation)&&Array.TrueForAll(cacheKnown,x=>x);
        bool CachedBoundMatches(Vector3[] points,System.Threading.CancellationToken cancellation)
        {
            bool same=points!=null&&points.Length==vertexCount&&CacheSurfaceMatches(cancellation);
            for(int i=0;same&&i<indices.Length;i++){cancellation.ThrowIfCancellationRequested();same=cachePoints[i].Equals(points[indices[i]]);}return same;
        }
        internal int CorrectStomachForCandidate(Vector3[] nextLiver,Vector3[] nextStomach,BowelLocalCorrection local)=>CorrectStomachForCandidateCancelable(nextLiver,nextStomach,local,default);
        internal int CorrectStomachForCandidateCancelable(Vector3[] nextLiver,Vector3[] nextStomach,BowelLocalCorrection local,System.Threading.CancellationToken cancellation)
        {
            if(local==null||nextLiver==null||nextLiver.Length!=acceptedLiver.Length||nextStomach==null||nextStomach.Length!=vertexCount)return -1;
            int CorrectCurrent()
            {
                bool same=CachedBoundMatches(nextStomach,cancellation);
                var corrections=ContactCorrectionSamples.CollectCancelable(liver,nextStomach,indices,baseline,CorrectionParallelChunks,cancellation,same?cacheDistances:null,same?cacheNearest:null,same?cacheKnown:null,same?cacheBoundSafe:null);if(corrections==null)return -1;
                if(selectedFace!=null&&!selectedFace.AppendCorrections(nextStomach,corrections))return -1;return corrections.Count==0?0:(boundEnabled?local.ApplyRigidCancelable(nextStomach,corrections,projectionPasses,cancellation):nearestCorrection?local.ApplyNearestCancelable(nextStomach,corrections,cancellation):local.ApplyCancelable(nextStomach,corrections,cancellation))?1:-1;
            }
            if(scopedLiver!=null){RequireScopedCandidate(nextLiver);return CorrectCurrent();}
            try{Refit(nextLiver);return CorrectCurrent();}finally{Refit(acceptedLiver);liverSurfaceDirty=false;}
        }
        internal int CorrectBowelForCandidate(Vector3[] nextLiver,Vector3[] nextBowel,BowelLocalCorrection local)=>CorrectBowelForCandidateCancelable(nextLiver,nextBowel,local,default);
        internal int CorrectBowelForCandidateCancelable(Vector3[] nextLiver,Vector3[] nextBowel,BowelLocalCorrection local,System.Threading.CancellationToken cancellation)
        {
            if(bowel==null||local==null||nextLiver==null||nextLiver.Length!=acceptedLiver.Length)return -1;
            if(scopedLiver!=null){RequireScopedCandidate(nextLiver);return bowel.LocalCorrectionStatusCancelable(nextBowel,local,cancellation);}
            try{Refit(nextLiver);return bowel.LocalCorrectionStatusCancelable(nextBowel,local,cancellation);}finally{Refit(acceptedLiver);liverSurfaceDirty=false;}
        }
        internal void CommitAll(Vector3[] nextLiver,Vector3[] nextStomach,Vector3[] nextBowel)
        {
            if(bowel==null||nextLiver==null||nextLiver.Length!=acceptedLiver.Length||nextStomach==null||nextStomach.Length!=vertexCount)throw new ArgumentException("Invalid combined commit");
            if(liverSurfaceDirty||liver.SurfaceRevision!=acceptedSurfaceRevision||!MatchesAcceptedLiver(nextLiver))Refit(nextLiver);Array.Copy(nextLiver,acceptedLiver,nextLiver.Length);acceptedSurfaceRevision=liver.SurfaceRevision;Array.Copy(nextStomach,acceptedStomach,vertexCount);for(int i=0;i<indices.Length;i++)accepted[i]=nextStomach[indices[i]];bowel.Commit(nextBowel);liverSurfaceDirty=false;rejectedLiver=null;rejectedBowel=null;
        }
        internal bool AttachBowel(BowelLiverWitness witness)
        {
            if(witness==null||bowel!=null||!witness.Uses(liver))throw new ArgumentException("Invalid bowel witness");
            if(liverSurfaceDirty){Refit(acceptedLiver);liverSurfaceDirty=false;}
            if(!witness.AcceptsCurrent())return false;bowel=witness;return true;
        }
        internal bool IncludeBowelFace(int[] face,Vector3[] current)
        {
            if(bowel==null)throw new InvalidOperationException("Bowel contact unavailable");
            if(liverSurfaceDirty){Refit(acceptedLiver);liverSurfaceDirty=false;}
            FaceInteriorWitnessProbe next;
            try{Refit(initialLiver);next=bowel.PrepareFace(face);}
            finally{Refit(acceptedLiver);liverSurfaceDirty=false;}
            if(!bowel.CanSetFace(next,current))return false;bowel.SetFace(next);return true;
        }
        internal bool CheckBowel(Vector3[] candidate)
        {
            rejectedLiver=null;if(bowel==null)throw new InvalidOperationException("Bowel contact unavailable");
            if(liverSurfaceDirty){Refit(acceptedLiver);liverSurfaceDirty=false;}
            rejectedBowel=null;if(!bowel.Accepts(candidate)){rejectedBowel=candidate;return false;}bowel.Commit(candidate);return true;
        }
        internal bool CorrectBowelLocally(Vector3[] candidate,BowelLocalCorrection local)
        {
            if(!ReferenceEquals(candidate,rejectedBowel))throw new InvalidOperationException("Bowel correction requires rejected candidate");rejectedBowel=null;return bowel.TryLocalCorrection(candidate,local);
        }
        public bool CheckStomach(Vector3[] candidate)
        {rejectedLiver=null;if(candidate==null||candidate.Length!=vertexCount)throw new ArgumentException("Stomach surface topology changed");if(liverSurfaceDirty){Refit(acceptedLiver);liverSurfaceDirty=false;}if(selectedFace!=null&&!selectedFace.Accepts(candidate))return false;if(bowel!=null&&!bowel.AcceptsCurrent())return false;if(!Check(candidate,true))return false;Array.Copy(candidate,acceptedStomach,vertexCount);return true;}
        public bool CheckLiver(Vector3[] candidate)
        {
            rejectedLiver=null;if(candidate==null||candidate.Length!=acceptedLiver.Length)throw new ArgumentException("Liver surface topology changed");
            try{Refit(candidate);long start=System.Diagnostics.Stopwatch.GetTimestamp();bool acceptedCandidate;try{acceptedCandidate=Check(null,false);if(acceptedCandidate&&selectedFace!=null&&!selectedFace.Accepts(acceptedStomach)){acceptedCandidate=false;rejectedCorrection=Vector3.zero;}if(acceptedCandidate&&bowel!=null&&!bowel.AcceptsCurrent()){acceptedCandidate=false;rejectedCorrection=Vector3.zero;}}finally{queryTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-start;queryCount++;}if(acceptedCandidate){Array.Copy(candidate,acceptedLiver,candidate.Length);acceptedSurfaceRevision=liver.SurfaceRevision;liverSurfaceDirty=false;return true;}}
            catch{Refit(acceptedLiver);liverSurfaceDirty=false;throw;}
            liverSurfaceDirty=true;rejectedLiver=candidate;return false;
        }
        // Experimental translation-only correction; the resulting mesh must be checked again.
        public Vector3 SuggestLiverCorrection(Vector3[] candidate)
        {
            if(!ReferenceEquals(candidate,rejectedLiver))throw new InvalidOperationException("Contact correction requires the rejected candidate");rejectedLiver=null;return rejectedCorrection;
        }
    }
}
