using System;
using System.Collections.Generic;
using UnityEngine;
namespace DCL.Surgery
{
    internal sealed class OrganCleanupException : AggregateException
    {internal OrganCleanupException(string message,IEnumerable<Exception> errors):base(message,errors){}}
    // Experimental reusable arrays; single-threaded and only identity-frame, single reference meshes.
    internal sealed class TripleBufferedTransaction
    {
        readonly SampledOrganContact guard;readonly BowelLocalCorrection bowelLocal,stomachLocal;readonly bool allowRecovery;readonly int chunks,localAttempts;readonly float maximum,recoveryFraction;readonly Func<int,TissueOrganMotion> acquire;readonly Action<int,TissueOrganMotion> release;
        readonly TissueOrganMotion.BufferedCandidate[] buffers;readonly MeshFilter[] filters;readonly Mesh[] staticMeshes;readonly Vector3[][] stationary,staticCandidate;readonly int[][] staticTriangles;readonly List<Vector3>[] vertexChecks;readonly List<int>[] triangleChecks;readonly (Vector3[] liver,Vector3[] stomach,Vector3[] bowel) backup;
        internal TripleBufferedTransaction(SampledOrganContact guard,TissueOrganMotion[] motions,int parallelChunks=0):this(guard,motions,Array.ConvertAll(motions,m=>m?.Filter),parallelChunks){}
        internal TripleBufferedTransaction(SampledOrganContact guard,TissueOrganMotion[] motions,MeshFilter[] selected,int parallelChunks=0,BowelLocalCorrection local=null,bool allowRecovery=false,BowelLocalCorrection stomachLocal=null,float maximum=0,Func<int,TissueOrganMotion> acquire=null,Action<int,TissueOrganMotion> release=null,int localAttempts=1,float recoveryFraction=0)
        {
            if(guard==null||motions==null||motions.Length!=3||selected==null||selected.Length!=3)throw new ArgumentException("Invalid buffered transaction");this.guard=guard;guard.CorrectionParallelChunks=parallelChunks;bowelLocal=local;this.stomachLocal=stomachLocal;this.allowRecovery=allowRecovery;chunks=parallelChunks;if(localAttempts<1)throw new ArgumentException("Invalid local attempt count");this.localAttempts=localAttempts;if(allowRecovery&&(!float.IsFinite(recoveryFraction)||recoveryFraction<=0||recoveryFraction>=1))throw new ArgumentException("Invalid recovery fraction");this.recoveryFraction=recoveryFraction;this.maximum=maximum;this.acquire=acquire;this.release=release;filters=(MeshFilter[])selected.Clone();buffers=new TissueOrganMotion.BufferedCandidate[3];staticMeshes=new Mesh[3];stationary=new Vector3[3][];staticCandidate=new Vector3[3][];staticTriangles=new int[3][];vertexChecks=new List<Vector3>[3];triangleChecks=new List<int>[3];
            for(int i=0;i<3;i++)
            {
                if(filters[i]==null||filters[i].sharedMesh==null||!filters[i].transform.localToWorldMatrix.Equals(Matrix4x4.identity))throw new ArgumentException("Invalid selected organ");
                if(motions[i]!=null){if(motions[i].Filter!=filters[i])throw new ArgumentException("Organ motion ownership mismatch");buffers[i]=new TissueOrganMotion.BufferedCandidate(motions[i],parallelChunks);}
                else{var mesh=filters[i].sharedMesh;if(mesh.subMeshCount!=1)throw new ArgumentException("Unsupported static organ topology");staticMeshes[i]=mesh;stationary[i]=mesh.vertices;staticCandidate[i]=new Vector3[stationary[i].Length];staticTriangles[i]=mesh.triangles;vertexChecks[i]=new List<Vector3>(stationary[i].Length);triangleChecks[i]=new List<int>(staticTriangles[i].Length);}
            }
            backup=guard.SnapshotAll();var existing=new[]{backup.liver,backup.stomach,backup.bowel};for(int i=0;i<3;i++)if(stationary[i]!=null){if(stationary[i].Length!=existing[i].Length)throw new ArgumentException("Static contact topology mismatch");for(int j=0;j<stationary[i].Length;j++)if(!stationary[i][j].Equals(existing[i][j]))throw new ArgumentException("Static contact state mismatch");}
        }
        bool StaticMatches(int i)
        {
            var mesh=staticMeshes[i];if(mesh==null||filters[i]==null||filters[i].sharedMesh!=mesh||mesh.subMeshCount!=1||!filters[i].transform.localToWorldMatrix.Equals(Matrix4x4.identity))return false;mesh.GetVertices(vertexChecks[i]);mesh.GetTriangles(triangleChecks[i],0);
            if(vertexChecks[i].Count!=stationary[i].Length||triangleChecks[i].Count!=staticTriangles[i].Length)return false;for(int j=0;j<stationary[i].Length;j++)if(!vertexChecks[i][j].Equals(stationary[i][j]))return false;for(int j=0;j<staticTriangles[i].Length;j++)if(triangleChecks[i][j]!=staticTriangles[i][j])return false;return true;
        }
        bool ValidStaticCorrection(int i,Vector3[] candidate)
        {
            if(!float.IsFinite(maximum)||maximum<=0)return false;var rest=stationary[i];for(int j=0;j<candidate.Length;j++){var p=candidate[j];if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z)||(p-rest[j]).sqrMagnitude>maximum*maximum)return false;}
            var faces=staticTriangles[i];for(int j=0;j<faces.Length;j+=3){int a=faces[j],b=faces[j+1],c=faces[j+2];var before=Vector3.Cross(rest[b]-rest[a],rest[c]-rest[a]);var after=Vector3.Cross(candidate[b]-candidate[a],candidate[c]-candidate[a]);if(before.sqrMagnitude>0&&Vector3.Dot(before,after)<=0)return false;}return true;
        }
        internal bool Apply(bool[] grabs,Vector3[] anchors,Vector3[] offsets,bool[] releaseAfter,float dt,Vector3 gravity)
        {
            if(grabs==null||anchors==null||offsets==null||grabs.Length!=3||anchors.Length!=3||offsets.Length!=3||(releaseAfter!=null&&releaseAfter.Length!=3))throw new ArgumentException("Invalid buffered commands");
            {
                var captured=new bool[3];for(int i=0;i<3;i++){if(buffers[i]==null){if(grabs[i]||(releaseAfter!=null&&releaseAfter[i])||!StaticMatches(i))return false;}else{buffers[i].Capture();captured[i]=true;}}for(int i=0;i<3;i++)buffers[i]?.Prepare(grabs[i],anchors[i],offsets[i],dt,gravity,releaseAfter!=null&&releaseAfter[i]);
                var l=buffers[0]?.Vertices??stationary[0];var s=buffers[1]?.Vertices??stationary[1];var b=buffers[2]?.Vertices??stationary[2];var stagedStatic=new bool[3];var staticCopied=new bool[3];
                bool CorrectAndCheck()
                {
                    bool keep=false;Exception pending=null;guard.BeginCombinedCandidate(l);try
                    {
                    for(int attempt=0;attempt<localAttempts;attempt++)
                    {
                        if(guard.PreviewAll(l,s,b)){keep=true;return true;}bool changed=false;
                        if(stomachLocal!=null){if(buffers[1]==null&&!staticCopied[1]){Array.Copy(stationary[1],staticCandidate[1],stationary[1].Length);s=staticCandidate[1];staticCopied[1]=true;}int result=guard.CorrectStomachForCandidate(l,s,stomachLocal);if(result<0)return false;if(result>0){changed=true;if(buffers[1]!=null){if(!buffers[1].ValidateLocalCorrection())return false;}else{if(!ValidStaticCorrection(1,s))return false;stagedStatic[1]=true;}}}
                        if(bowelLocal!=null){if(buffers[2]==null&&!staticCopied[2]){Array.Copy(stationary[2],staticCandidate[2],stationary[2].Length);b=staticCandidate[2];staticCopied[2]=true;}int result=guard.CorrectBowelForCandidate(l,b,bowelLocal);if(result<0)return false;if(result>0){changed=true;if(buffers[2]!=null){if(!buffers[2].ValidateLocalCorrection())return false;}else{if(!ValidStaticCorrection(2,b))return false;stagedStatic[2]=true;}}}
                        if(!changed)return false;
                    }
                    bool passed=guard.PreviewAll(l,s,b);keep=passed;return passed;
                    }
                    catch(Exception error){pending=error;throw;}
                    finally{if(!keep)try{guard.EndCombinedCandidate();}catch(Exception cleanup){if(pending!=null)throw new OrganCleanupException("Candidate check and restoration failed",new[]{pending,cleanup});throw;}}
                }
                bool accepted=CorrectAndCheck();
                if(!accepted&&allowRecovery&&Array.TrueForAll(grabs,grab=>!grab)&&(releaseAfter==null||Array.TrueForAll(releaseAfter,release=>!release))&&Array.TrueForAll(buffers,buffer=>buffer==null||buffer.CanRecover))
                {
                    Array.Clear(stagedStatic,0,3);Array.Clear(staticCopied,0,3);bool recovered=false;
                    for(int i=0;i<3;i++)if(buffers[i]!=null){buffers[i].RebuildForRecovery();recovered|=buffers[i].PrepareRecovery(dt,recoveryFraction);}
                    l=buffers[0]?.Vertices??stationary[0];s=buffers[1]?.Vertices??stationary[1];b=buffers[2]?.Vertices??stationary[2];
                    accepted=recovered&&CorrectAndCheck();
                }
                if(!accepted)return false;
                Exception pendingCommit=null;try
                {
                guard.CopySnapshotTo(backup);var acquired=new TissueOrganMotion[3];
                try
                {
                    for(int i=1;i<3;i++)if(stagedStatic[i]){if(acquire==null||release==null)throw new InvalidOperationException("Companion ownership unavailable");acquired[i]=acquire(i);buffers[i]=new TissueOrganMotion.BufferedCandidate(acquired[i],chunks);buffers[i].Capture();if(!buffers[i].PrepareCompanion(i==1?s:b))throw new InvalidOperationException("Companion candidate invalid");}
                    guard.CommitAll(l,s,b);for(int i=0;i<3;i++){buffers[i]?.Commit();}for(int i=1;i<3;i++)if(acquired[i]!=null){staticMeshes[i]=null;stationary[i]=null;}return true;
                }
                catch(Exception failure)
                {
                    var cleanupErrors=new List<Exception>();
                    for(int i=0;i<3;i++)if(acquired[i]==null&&captured[i])try{buffers[i].Restore();}catch(Exception error){cleanupErrors.Add(error);}
                    try{guard.CommitAll(backup.liver,backup.stomach,backup.bowel);}catch(Exception error){cleanupErrors.Add(error);}
                    for(int i=1;i<3;i++)if(acquired[i]!=null)try{release(i,acquired[i]);buffers[i]=null;}catch(Exception error){cleanupErrors.Add(error);}
                    if(cleanupErrors.Count>0){cleanupErrors.Insert(0,failure);throw new OrganCleanupException("Organ rollback failed",cleanupErrors);}return false;
                }
                }
                catch(Exception error){pendingCommit=error;throw;}
                finally{try{guard.EndCombinedCandidate();}catch(Exception cleanup){if(pendingCommit!=null)throw new OrganCleanupException("Candidate commit and restoration failed",new[]{pendingCommit,cleanup});throw;}}
            }
        }
    }
}
