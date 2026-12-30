using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
namespace DCL.Surgery
{
    // Experimental: main-thread snapshots and commits; background computation only uses copied arrays.
    internal sealed class AsyncTripleBufferedTransaction
    {
#if UNITY_EDITOR
        internal static int RejectChecksForTest,RecoveryTrialsForTest,RejectReleaseChecksForTest;
#endif
        readonly SampledOrganContact guard;readonly BowelLocalCorrection bowelLocal,stomachLocal;readonly bool allowRecovery;readonly int chunks,localAttempts;readonly float maximum,recoveryFraction;readonly Func<int,TissueOrganMotion> acquire;readonly Action<int,TissueOrganMotion> release;
        // Last held-drag retry search that rejected every fraction; an unchanged anchor, committed offset and target repeat it, so only the full-target check runs again.
        bool blockedValid;Vector3 blockedAnchor,blockedPrior,blockedRequested;
        readonly bool[] acceptedGrab=new bool[3];readonly Vector3[] acceptedAnchors=new Vector3[3],acceptedOffsets=new Vector3[3];
        readonly Matrix4x4 capturedFrame;readonly TissueOrganMotion.BufferedCandidate[] buffers;readonly MeshFilter[] filters;readonly Mesh[] staticMeshes;readonly Vector3[][] stationary,staticCandidate;readonly int[][] staticTriangles;readonly (Vector3[] liver,Vector3[] stomach,Vector3[] bowel) backup;
        internal AsyncTripleBufferedTransaction(SampledOrganContact guard,TissueOrganMotion[] motions,int parallelChunks=0):this(guard,motions,Array.ConvertAll(motions,m=>m?.Filter),parallelChunks){}
        internal AsyncTripleBufferedTransaction(SampledOrganContact guard,TissueOrganMotion[] motions,MeshFilter[] selected,int parallelChunks=0,BowelLocalCorrection local=null,bool allowRecovery=false,BowelLocalCorrection stomachLocal=null,float maximum=0,Func<int,TissueOrganMotion> acquire=null,Action<int,TissueOrganMotion> release=null,int localAttempts=1,float recoveryFraction=0)
        {
            if(guard==null||motions==null||motions.Length!=3||selected==null||selected.Length!=3)throw new ArgumentException("Invalid buffered transaction");this.guard=guard;guard.CorrectionParallelChunks=parallelChunks;bowelLocal=local;this.stomachLocal=stomachLocal;this.allowRecovery=allowRecovery;chunks=parallelChunks;if(localAttempts<1)throw new ArgumentException("Invalid local attempt count");this.localAttempts=localAttempts;if(allowRecovery&&(!float.IsFinite(recoveryFraction)||recoveryFraction<=0||recoveryFraction>=1))throw new ArgumentException("Invalid recovery fraction");this.recoveryFraction=recoveryFraction;this.maximum=maximum;this.acquire=acquire;this.release=release;filters=(MeshFilter[])selected.Clone();if(filters[0]==null)throw new ArgumentException("Invalid selected organ");capturedFrame=filters[0].transform.localToWorldMatrix;if(!TissueOrganMotion.IsUnitRigidFrame(capturedFrame))throw new ArgumentException("Unsupported organ frame");buffers=new TissueOrganMotion.BufferedCandidate[3];staticMeshes=new Mesh[3];stationary=new Vector3[3][];staticCandidate=new Vector3[3][];staticTriangles=new int[3][];
            for(int i=0;i<3;i++)
            {
                if(filters[i]==null||filters[i].sharedMesh==null||!filters[i].transform.localToWorldMatrix.Equals(capturedFrame))throw new ArgumentException("Invalid selected organ");
                if(motions[i]!=null){if(motions[i].Filter!=filters[i])throw new ArgumentException("Organ motion ownership mismatch");buffers[i]=new TissueOrganMotion.BufferedCandidate(motions[i],parallelChunks);}
                else{var mesh=filters[i].sharedMesh;if(mesh.subMeshCount!=1)throw new ArgumentException("Unsupported static organ topology");staticMeshes[i]=mesh;stationary[i]=mesh.vertices;staticCandidate[i]=new Vector3[stationary[i].Length];staticTriangles[i]=mesh.triangles;}
            }
            backup=guard.SnapshotAll();var existing=new[]{backup.liver,backup.stomach,backup.bowel};for(int i=0;i<3;i++)if(stationary[i]!=null){if(stationary[i].Length!=existing[i].Length)throw new ArgumentException("Static contact topology mismatch");for(int j=0;j<stationary[i].Length;j++)if(!stationary[i][j].Equals(existing[i][j]))throw new ArgumentException("Static contact state mismatch");}
        }
        // Companion acquisition rebuilds the transaction; keep a held organ's committed target so the next blocked pull still continues from it.
        internal void InheritAccepted(AsyncTripleBufferedTransaction previous,bool[] keep)
        {if(previous==null||keep==null||keep.Length!=3)return;for(int i=0;i<3;i++)if(keep[i]&&previous.acceptedGrab[i]){acceptedGrab[i]=true;acceptedAnchors[i]=previous.acceptedAnchors[i];acceptedOffsets[i]=previous.acceptedOffsets[i];}}
        bool StaticMatches(int i)
        {
            var mesh=staticMeshes[i];if(mesh==null||filters[i]==null||filters[i].sharedMesh!=mesh||mesh.subMeshCount!=1||!filters[i].transform.localToWorldMatrix.Equals(capturedFrame))return false;return KeptMesh.Matches(mesh,stationary[i],null,staticTriangles[i]);
        }
        bool ValidStaticCorrection(int i,Vector3[] candidate)=>ValidateStaticCorrection(stationary[i],candidate,staticTriangles[i],maximum,chunks);
        internal static bool ValidateStaticCorrection(Vector3[] rest,Vector3[] candidate,int[] faces,float maximum,int chunks)
        {
            if(!float.IsFinite(maximum)||maximum<=0)return false;
            bool InvalidVertex(int j){var p=candidate[j];var baseline=rest[j];var squared=(p-baseline).sqrMagnitude;return !float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z)||!float.IsFinite(baseline.x)||!float.IsFinite(baseline.y)||!float.IsFinite(baseline.z)||!float.IsFinite(squared)||squared>maximum*maximum;}
            bool InvalidFace(int j){int f=j*3,a=faces[f],b=faces[f+1],c=faces[f+2];var before=Vector3.Cross(rest[b]-rest[a],rest[c]-rest[a]);var after=Vector3.Cross(candidate[b]-candidate[a],candidate[c]-candidate[a]);float area=before.sqrMagnitude,orientation=Vector3.Dot(before,after);return !float.IsFinite(area)||!float.IsFinite(after.sqrMagnitude)||!float.IsFinite(orientation)||area>0&&orientation<=0;}
            if(chunks<=1){for(int j=0;j<candidate.Length;j++)if(InvalidVertex(j))return false;for(int j=0;j<faces.Length/3;j++)if(InvalidFace(j))return false;return true;}
            var invalid=new bool[chunks];System.Threading.Tasks.Parallel.For(0,chunks,part=>{bool bad=false;int first=(int)((long)candidate.Length*part/chunks),last=(int)((long)candidate.Length*(part+1)/chunks);for(int j=first;j<last&&!bad;j++)bad=InvalidVertex(j);int count=faces.Length/3;first=(int)((long)count*part/chunks);last=(int)((long)count*(part+1)/chunks);for(int j=first;j<last&&!bad;j++)bad=InvalidFace(j);invalid[part]=bad;});
            for(int j=0;j<chunks;j++)if(invalid[j])return false;return true;
        }
        internal sealed class Result
        {internal bool accepted,invalid,partial;internal Vector3[] liver,stomach,bowel,anchors,offsets;internal bool[] corrected,captured,grabs,releases;}
        internal Task<Result> Begin(bool[] grabs,Vector3[] anchors,Vector3[] offsets,bool[] releaseAfter,float dt,Vector3 gravity,CancellationToken token)
        {return BeginCore(grabs,anchors,offsets,releaseAfter,dt,gravity,token,new bool[3]);}
        internal Task<Result> BeginPassive(bool[] grabs,Vector3[] anchors,Vector3[] offsets,bool[] releaseAfter,float dt,Vector3 gravity,CancellationToken token,bool[] passive)
        {if(passive==null||passive.Length!=3)throw new ArgumentException("Invalid passive organs");return BeginCore(grabs,anchors,offsets,releaseAfter,dt,gravity,token,(bool[])passive.Clone());}
        Task<Result> BeginCore(bool[] grabs,Vector3[] anchors,Vector3[] offsets,bool[] releaseAfter,float dt,Vector3 gravity,CancellationToken token,bool[] passive)
        {
            if(grabs==null||anchors==null||offsets==null||releaseAfter==null||grabs.Length!=3||anchors.Length!=3||offsets.Length!=3||releaseAfter.Length!=3)throw new ArgumentException("Invalid async commands");
            var g=(bool[])grabs.Clone();var a=(Vector3[])anchors.Clone();var o=(Vector3[])offsets.Clone();var r=(bool[])releaseAfter.Clone();var captured=new bool[3];var priorGrab=(bool[])acceptedGrab.Clone();var priorAnchors=(Vector3[])acceptedAnchors.Clone();var priorOffsets=(Vector3[])acceptedOffsets.Clone();
            for(int i=0;i<3;i++){if(buffers[i]==null){if(g[i]||r[i]||passive[i]||!StaticMatches(i))return Task.FromResult(new Result{accepted=false,invalid=true,captured=captured});}else{buffers[i].Capture();captured[i]=true;}}
            return Task.Run(()=>{return Compute(g,a,o,r,dt,gravity,captured,priorGrab,priorAnchors,priorOffsets,token,passive);},token);
        }
        Result Compute(bool[] grabs,Vector3[] anchors,Vector3[] offsets,bool[] releases,float dt,Vector3 gravity,bool[] captured,bool[] priorGrab,Vector3[] priorAnchors,Vector3[] priorOffsets,CancellationToken token,bool[] passive)
        {
            token.ThrowIfCancellationRequested();
            // Each organ buffer owns its staged state, so the three solver steps run concurrently; the lowest-index failure is rethrown as in the serial order.
            var prepareErrors=new Exception[3];
            Parallel.For(0,3,i=>{try{buffers[i]?.PrepareCaptured(grabs[i],anchors[i],offsets[i],dt,gravity,releases[i],passive[i]);}catch(Exception error){prepareErrors[i]=error;}});
            foreach(var error in prepareErrors)if(error!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
            token.ThrowIfCancellationRequested();
            var l=buffers[0]?.Vertices??stationary[0];var s=buffers[1]?.Vertices??stationary[1];var b=buffers[2]?.Vertices??stationary[2];var stagedStatic=new bool[3];var copied=new bool[3];
            bool Check()
            {
#if UNITY_EDITOR
                if(Array.Exists(releases,x=>x)&&RejectReleaseChecksForTest>0){Interlocked.Decrement(ref RejectReleaseChecksForTest);return false;}
                if(Array.TrueForAll(grabs,x=>!x)&&Array.TrueForAll(releases,x=>!x)&&RejectChecksForTest>0){Interlocked.Decrement(ref RejectChecksForTest);return false;}
#endif
                // Bowel correction cannot change the scoped liver or a settled stomach.
                guard.BeginCombinedCandidate(l);Exception pending=null;bool stomachSettled=false,stomachPreviewSafe=false;
                try
                {
                    for(int attempt=0;attempt<localAttempts;attempt++)
                    {
                        token.ThrowIfCancellationRequested();if(guard.PreviewScopedWithCachedStomachCancelable(l,s,b,ref stomachPreviewSafe,token))return true;bool changed=false;
                        if(stomachLocal!=null&&!stomachSettled){if(buffers[1]==null&&!copied[1]){Array.Copy(stationary[1],staticCandidate[1],stationary[1].Length);s=staticCandidate[1];copied[1]=true;}var beforeCorrection=guard.ExperimentalRigidCorrection?(Vector3[])s.Clone():null;int result=guard.CorrectStomachForCandidateCancelable(l,s,stomachLocal,token);if(result==0)stomachSettled=true;if(result<0)return false;if(result>0){stomachPreviewSafe=false;changed=true;if(buffers[1]!=null){if(!buffers[1].ValidateLocalCorrection()){
                                if(!guard.ExperimentalRigidCorrection||!allowRecovery)return false;var corrected=(Vector3[])s.Clone();bool valid=false;float fraction=recoveryFraction;
                                for(int trial=0;trial<localAttempts;trial++,fraction*=recoveryFraction){token.ThrowIfCancellationRequested();for(int i=0;i<s.Length;i++)s[i]=Vector3.LerpUnclamped(beforeCorrection[i],corrected[i],fraction);if(buffers[1].ValidateLocalCorrection()){valid=true;break;}}
                                if(!valid)return false;
                            }}else{if(!ValidStaticCorrection(1,s))return false;stagedStatic[1]=true;}}}
                        token.ThrowIfCancellationRequested();
                        if(bowelLocal!=null){if(buffers[2]==null&&!copied[2]){Array.Copy(stationary[2],staticCandidate[2],stationary[2].Length);b=staticCandidate[2];copied[2]=true;}int result=guard.CorrectBowelForCandidateCancelable(l,b,bowelLocal,token);if(result<0)return false;if(result>0){changed=true;if(buffers[2]!=null){if(!buffers[2].ValidateLocalCorrection())return false;}else{if(!ValidStaticCorrection(2,b))return false;stagedStatic[2]=true;}}}
                        if(!changed)return false;
                    }
                    token.ThrowIfCancellationRequested();return guard.PreviewScopedWithCachedStomachCancelable(l,s,b,ref stomachPreviewSafe,token);
                }
                catch(Exception error){pending=error;throw;}
                finally{try{guard.EndCombinedCandidateCancelable(pending!=null,token);}catch(Exception cleanup){if(pending!=null)throw new OrganCleanupException("Async candidate and restoration failed",new[]{pending,cleanup});throw;}}
            }
            bool accepted=Check(),partial=false;
            int firstGrab=-1;for(int i=0;i<3;i++)if(grabs[i]){if(firstGrab>=0){firstGrab=-2;break;}firstGrab=i;}
            // Retry between the last committed target and the new target; never rewind a held drag toward its original anchor.
            if(!accepted&&allowRecovery&&firstGrab>=0&&buffers[firstGrab]!=null&&!releases[firstGrab])
            {
                bool fresh=buffers[firstGrab].CanRetryFirstGrab;bool continuation=priorGrab[firstGrab]&&priorAnchors[firstGrab].Equals(anchors[firstGrab]);
                if(fresh||continuation)
                {
                    var prior=fresh?Vector3.zero:priorOffsets[firstGrab];var requested=offsets[firstGrab];float fraction=recoveryFraction;
                    // A held drag searches at most one bound length toward the request and stops once a step falls below bound/attempts; a fresh grab keeps the full search.
                    bool bounded=!fresh&&maximum>0;var searchEnd=requested;float searchLength=(requested-prior).magnitude;if(bounded&&searchLength>maximum){searchEnd=prior+(requested-prior)*(maximum/searchLength);searchLength=maximum;}
                    bool repeat=continuation&&blockedValid&&blockedAnchor.Equals(anchors[firstGrab])&&blockedPrior.Equals(prior)&&blockedRequested.Equals(requested);
                    for(int attempt=0;!repeat&&attempt<localAttempts&&!accepted&&!requested.Equals(prior)&&(!bounded||searchLength*fraction>=maximum/localAttempts);attempt++,fraction*=recoveryFraction)
                    {
                        token.ThrowIfCancellationRequested();Array.Clear(stagedStatic,0,3);Array.Clear(copied,0,3);
                        var target=Vector3.LerpUnclamped(prior,searchEnd,fraction);
                        for(int i=0;i<3;i++)if(buffers[i]!=null){buffers[i].ResetPrepared();buffers[i].PrepareCaptured(grabs[i],anchors[i],i==firstGrab?target:offsets[i],dt,gravity,releases[i],passive[i]);}
                        l=buffers[0]?.Vertices??stationary[0];s=buffers[1]?.Vertices??stationary[1];b=buffers[2]?.Vertices??stationary[2];accepted=Check();partial=accepted;if(accepted)offsets[firstGrab]=target;
                    }
                    blockedValid=!accepted&&!requested.Equals(prior);if(blockedValid){blockedAnchor=anchors[firstGrab];blockedPrior=prior;blockedRequested=requested;}
                }
            }
            if(!accepted&&allowRecovery&&Array.TrueForAll(grabs,x=>!x)&&Array.TrueForAll(releases,x=>!x)&&Array.TrueForAll(buffers,x=>x==null||x.CanRecover))
            {
                float fraction=recoveryFraction;
                for(int attempt=0;attempt<localAttempts&&!accepted;attempt++)
                {
                    token.ThrowIfCancellationRequested();
#if UNITY_EDITOR
                    Interlocked.Increment(ref RecoveryTrialsForTest);
#endif
                    Array.Clear(stagedStatic,0,3);Array.Clear(copied,0,3);bool recovered=false;
                    for(int i=0;i<3;i++)if(buffers[i]!=null){buffers[i].RebuildForRecovery();recovered|=buffers[i].PrepareRecovery(dt,fraction);}
                    l=buffers[0]?.Vertices??stationary[0];s=buffers[1]?.Vertices??stationary[1];b=buffers[2]?.Vertices??stationary[2];accepted=recovered&&Check();fraction*=recoveryFraction;
                }
            }
            token.ThrowIfCancellationRequested();return new Result{accepted=accepted,partial=partial,liver=l,stomach=s,bowel=b,corrected=stagedStatic,captured=captured,grabs=grabs,releases=releases,anchors=anchors,offsets=offsets};
        }
        internal bool Commit(Result result)
        {
            if(result==null)throw new ArgumentNullException(nameof(result));if(result.invalid)throw new InvalidOperationException("Invalid async source or command");
            for(int i=0;i<3;i++)if(buffers[i]==null?!StaticMatches(i):!buffers[i].CapturedSourceMatches())throw new InvalidOperationException("Organ source changed while computing");if(!result.accepted)return false;
            var l=result.liver;var s=result.stomach;var b=result.bowel;guard.CopySnapshotTo(backup);var acquired=new TissueOrganMotion[3];
            try
            {
                for(int i=1;i<3;i++)if(result.corrected[i]){if(acquire==null||release==null)throw new InvalidOperationException("Companion ownership unavailable");acquired[i]=acquire(i);buffers[i]=new TissueOrganMotion.BufferedCandidate(acquired[i],chunks);buffers[i].Capture();if(!buffers[i].PrepareCompanion(i==1?s:b))throw new InvalidOperationException("Companion candidate invalid");}
                guard.CommitAll(l,s,b);for(int i=0;i<3;i++){buffers[i]?.Commit();}for(int i=1;i<3;i++)if(acquired[i]!=null){staticMeshes[i]=null;stationary[i]=null;}for(int i=0;i<3;i++){if(result.releases[i])acceptedGrab[i]=false;else if(result.grabs[i]){acceptedGrab[i]=true;acceptedAnchors[i]=result.anchors[i];acceptedOffsets[i]=result.offsets[i];}}return true;
            }
            catch(Exception failure)
            {
                var errors=new List<Exception>();for(int i=0;i<3;i++)if(acquired[i]==null&&result.captured[i])try{buffers[i].Restore();}catch(Exception error){errors.Add(error);}
                try{guard.CommitAll(backup.liver,backup.stomach,backup.bowel);}catch(Exception error){errors.Add(error);}
                for(int i=1;i<3;i++)if(acquired[i]!=null)try{release(i,acquired[i]);buffers[i]=null;}catch(Exception error){errors.Add(error);}
                if(errors.Count>0){errors.Insert(0,failure);throw new OrganCleanupException("Async organ rollback failed",errors);}return false;
            }
        }
    }
}
