using System;
using DCL.Surgery.Kernels;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
namespace DCL.Surgery
{
    // Whether a mesh still holds the kept arrays, read on the main thread at each hand-over of the organ work: 30 to 100 thousand values, so whole blocks are compared (N109).
    internal static class KeptMesh
    {
        internal static bool Same<T>(ReadOnlySpan<T> now,ReadOnlySpan<T> kept) where T:unmanaged,IEquatable<T>
        {
            if(now.Length!=kept.Length)return false;if(ContentHashKernel.SameBits(now,kept))return true;
            for(int i=0;i<now.Length;i++)if(!now[i].Equals(kept[i]))return false;return true; // equal values can differ in bits: 0 and -0
        }
        // normals null: not looked at; empty: the mesh has none.
        internal static bool Matches(Mesh mesh,Vector3[] vertices,Vector3[] normals,int[] triangles)
        {
            if(mesh.subMeshCount!=1)return false;using var all=Mesh.AcquireReadOnlyMeshData(mesh);var data=all[0];int count=data.vertexCount;if(count!=vertices.Length||data.GetSubMesh(0).indexCount!=triangles.Length)return false;
            using var values=new NativeArray<Vector3>(count,Allocator.Temp,NativeArrayOptions.UninitializedMemory);data.GetVertices(values);if(!Same<Vector3>(values.AsReadOnlySpan(),vertices))return false;
            if(normals!=null)
            {
                if(data.HasVertexAttribute(VertexAttribute.Normal)!=normals.Length>0)return false;
                if(normals.Length>0){data.GetNormals(values);if(!Same<Vector3>(values.AsReadOnlySpan(),normals))return false;}
            }
            using var indices=new NativeArray<int>(triangles.Length,Allocator.Temp,NativeArrayOptions.UninitializedMemory);data.GetIndices(indices,0);return Same<int>(indices.AsReadOnlySpan(),triangles);
        }
        // Returns the normals: the given array, or an empty one if the mesh has none.
        internal static Vector3[] Read(Mesh mesh,Vector3[] vertices,Vector3[] normals)
        {
            using var all=Mesh.AcquireReadOnlyMeshData(mesh);var data=all[0];if(data.vertexCount!=vertices.Length)throw new InvalidOperationException("Buffered mesh topology changed");
            using var values=new NativeArray<Vector3>(vertices.Length,Allocator.Temp,NativeArrayOptions.UninitializedMemory);data.GetVertices(values);values.CopyTo(vertices);
            if(!data.HasVertexAttribute(VertexAttribute.Normal))return Array.Empty<Vector3>();if(normals.Length!=vertices.Length)normals=new Vector3[vertices.Length];data.GetNormals(values);values.CopyTo(normals);return normals;
        }
        internal static void SelfTest()
        {
            var kept=new Vector3[100003];for(int i=0;i<kept.Length;i++)kept[i]=new Vector3(i,-i,.5f*i);var now=(Vector3[])kept.Clone();if(!Same<Vector3>(now,kept)||Same<Vector3>(now.AsSpan(1),kept))throw new InvalidOperationException("Kept values check: same or shorter");
            for(int k=0;k<3;k++){int i=k*(kept.Length-1)/2,axis=k;float was=now[i][axis];now[i][axis]=was+1;if(Same<Vector3>(now,kept))throw new InvalidOperationException("Kept values check: a changed value was not found at "+i+"."+axis);now[i][axis]=was;} // first bytes, middle, last bytes
            var mesh=new Mesh{vertices=new[]{Vector3.zero,Vector3.right,Vector3.up,Vector3.one},triangles=new[]{0,1,2,1,3,2}};
            try
            {
                var v=new Vector3[4];void Check(bool same,Vector3[] normals,string what){if(Matches(mesh,v,normals,mesh.triangles)!=same)throw new InvalidOperationException("Kept mesh check: "+what);}
                Check(false,null,"other vertices");if(Read(mesh,v,new Vector3[4]).Length!=0)throw new InvalidOperationException("Kept mesh check: normals of a mesh without any");Check(true,Array.Empty<Vector3>(),"no normals");
                mesh.RecalculateNormals();Check(false,Array.Empty<Vector3>(),"normals added");var n=Read(mesh,v,Array.Empty<Vector3>());Check(true,n,"unchanged");
                v[0].x=-0f;Check(true,n,"negative zero");v[3].z+=1e-6f;Check(false,n,"one vertex moved");v[3]=Vector3.one;n[2].x+=1e-6f;Check(false,n,"one normal turned");n=Read(mesh,v,n);
                if(Matches(mesh,v,n,new[]{0,1,2,1,2,3}))throw new InvalidOperationException("Kept mesh check: other triangles");
            }
            finally{UnityEngine.Object.Destroy(mesh);}
            Debug.Log("DCL_KEPT_MESH_SELF_TEST PASS");
        }
    }
    public sealed partial class TissueOrganMotion
    {
        // Buffered motion requires an unscaled, unrotated, unmasked movable-centre mesh.
        internal sealed class BufferedCandidate
        {
            readonly TissueOrganMotion owner;readonly Matrix4x4 capturedFrame;readonly TissueMotion staged,backup;readonly int chunks;readonly float[] chunkMax,chunkFrame;readonly bool[] chunkSmooth,chunkFaceInvalid;readonly Vector3[] current,controls,vertices,normals,savedCurrent,savedNextControl,savedNext,savedNormals,grabBase,savedGrabBase;readonly bool[] grabbed,savedGrabbed;readonly Vector3[] savedVertices;Vector3[] savedMeshNormals;
            LocalOrganField local,savedLocal;float localDecay,savedLocalDecay,localDt,savedTolerance,savedSoftStart;Vector3[] fieldGlobal,savedResidual;bool localCorrected,localSurfaceChanged;
            bool suspended,active,releaseAfter,savedSuspended,savedActive,savedReleaseAfter,smooth;int grabbedIndex,savedGrabbedIndex;float maximumOffset,frameOffset,savedMaximum,savedFrame;bool savedBlocked;Bounds savedBounds;
            internal Vector3[] Vertices=>vertices;
            internal bool CanRetryFirstGrab=>!savedSuspended;
            internal void ResetPrepared()
            {
                local=savedLocal;localDecay=savedLocalDecay;localSurfaceChanged=false;staged.CopyStateFrom(backup);Array.Copy(savedCurrent,current,current.Length);Array.Copy(savedNormals,normals,normals.Length);Array.Copy(savedGrabbed,grabbed,grabbed.Length);Array.Copy(savedGrabBase,grabBase,grabBase.Length);suspended=savedSuspended;active=savedActive;releaseAfter=savedReleaseAfter;grabbedIndex=savedGrabbedIndex;
            }
            internal bool CanRecover=>!suspended;
            internal void RebuildForRecovery()=>BuildGeometry();
            internal BufferedCandidate(TissueOrganMotion motion,int parallelChunks=0)
            {
                if(motion==null||!motion.OwnsCurrentMesh||!motion.movableCentre||motion.activeVertices!=null)throw new ArgumentException("Unsupported buffered motion");if(parallelChunks<0)throw new ArgumentException("Invalid buffered chunks");capturedFrame=motion.filter.transform.localToWorldMatrix;if(!IsUnitRigidFrame(capturedFrame))throw new ArgumentException("Unsupported linear transform");chunks=parallelChunks;chunkMax=new float[chunks];chunkFrame=new float[chunks];chunkSmooth=new bool[chunks];chunkFaceInvalid=new bool[chunks];owner=motion;staged=owner.solver.CloneForTransaction();backup=owner.solver.CloneForTransaction();current=new Vector3[owner.current.Length];controls=new Vector3[owner.nextControl.Length];vertices=new Vector3[owner.next.Length];normals=new Vector3[owner.nextNormals.Length];savedCurrent=new Vector3[owner.current.Length];savedNextControl=new Vector3[owner.nextControl.Length];savedNext=new Vector3[owner.next.Length];savedNormals=new Vector3[owner.nextNormals.Length];grabbed=new bool[owner.grabbedControls.Length];savedGrabbed=new bool[owner.grabbedControls.Length];grabBase=new Vector3[owner.grabBase.Length];savedGrabBase=new Vector3[owner.grabBase.Length];savedVertices=new Vector3[owner.next.Length];savedMeshNormals=new Vector3[owner.next.Length];
            }
            internal void Capture()
            {
                if(!owner.OwnsCurrentMesh||!owner.filter.transform.localToWorldMatrix.Equals(capturedFrame))throw new InvalidOperationException("Buffered owner changed");
                savedLocal=local=owner.localField;savedLocalDecay=localDecay=owner.localDecay;savedTolerance=owner.localTolerance;savedSoftStart=owner.localSoftStart;savedResidual=owner.localResidual==null?null:(Vector3[])owner.localResidual.Clone();backup.CopyStateFrom(owner.solver);staged.CopyStateFrom(owner.solver);Array.Copy(owner.current,savedCurrent,current.Length);Array.Copy(owner.current,current,current.Length);Array.Copy(owner.nextControl,savedNextControl,controls.Length);Array.Copy(owner.next,savedNext,vertices.Length);Array.Copy(owner.nextNormals,savedNormals,normals.Length);Array.Copy(owner.nextNormals,normals,normals.Length);Array.Copy(owner.grabbedControls,savedGrabbed,grabbed.Length);Array.Copy(owner.grabbedControls,grabbed,grabbed.Length);Array.Copy(owner.grabBase,savedGrabBase,grabBase.Length);Array.Copy(owner.grabBase,grabBase,grabBase.Length);
                savedSuspended=suspended=owner.suspended;savedActive=active=owner.active;savedReleaseAfter=releaseAfter=owner.releaseAfterStep;savedGrabbedIndex=grabbedIndex=owner.grabbedIndex;savedMaximum=owner.MaximumOffset;savedFrame=owner.MaximumFrameMotion;savedBlocked=owner.ContactBlocked;savedBounds=owner.mesh.bounds;savedMeshNormals=KeptMesh.Read(owner.mesh,savedVertices,savedMeshNormals);
            }
            internal bool CapturedSourceMatches()
            {
                if(!owner.OwnsCurrentMesh||!owner.filter.transform.localToWorldMatrix.Equals(capturedFrame))return false;
                if(!ReferenceEquals(owner.localField,savedLocal)||owner.localDecay!=savedLocalDecay||owner.localTolerance!=savedTolerance||owner.localSoftStart!=savedSoftStart)return false;
                if((owner.localResidual==null)!=(savedResidual==null))return false;if(savedResidual!=null&&!KeptMesh.Same<Vector3>(owner.localResidual,savedResidual))return false;
                return owner.mesh.bounds.Equals(savedBounds)&&KeptMesh.Matches(owner.mesh,savedVertices,savedMeshNormals,owner.triangles);
            }
            internal void Prepare(bool grab,Vector3 anchor,Vector3 offset,float dt,Vector3 gravity,bool releaseAfterCommand=false)
            {if(!owner.OwnsCurrentMesh)throw new InvalidOperationException("Buffered owner changed");PrepareCaptured(grab,anchor,offset,dt,gravity,releaseAfterCommand);}
            internal void PreparePassive(bool grab,Vector3 anchor,Vector3 offset,float dt,Vector3 gravity,bool releaseAfterCommand=false)
            {if(!owner.OwnsCurrentMesh)throw new InvalidOperationException("Buffered owner changed");PrepareCaptured(grab,anchor,offset,dt,gravity,releaseAfterCommand,true);}
            internal void PrepareCaptured(bool grab,Vector3 anchor,Vector3 offset,float dt,Vector3 gravity,bool releaseAfterCommand=false,bool developmentPassiveGravity=false)
            {
                if(!float.IsFinite(dt)||dt<=0)throw new ArgumentException("Invalid buffered step");localDt=dt;
                if(grab)
                {
                    if(!float.IsFinite(anchor.x)||!float.IsFinite(anchor.y)||!float.IsFinite(anchor.z)||!float.IsFinite(offset.x)||!float.IsFinite(offset.y)||!float.IsFinite(offset.z))throw new ArgumentException("Invalid buffered grab");
                    releaseAfter=false;float t=Mathf.InverseLerp(owner.control[0].z,owner.control[2].z,anchor.z);int left=t<=.5f?0:1;float rightWeight=Blend(t<=.5f?t*2:t*2-1),leftWeight=1-rightWeight,denominator=leftWeight*leftWeight+rightWeight*rightWeight;
                    for(int i=0;i<grabbed.Length;i++){float weight=i==left?leftWeight:i==left+1?rightWeight:0;if(weight>0){if(!grabbed[i])grabBase[i]=current[i]-owner.control[i];var requested=grabBase[i]+offset*(weight/denominator);float sq=requested.sqrMagnitude;if(!float.IsFinite(sq))throw new ArgumentException("Invalid buffered organ displacement");if(sq>owner.maximum*owner.maximum)requested*=owner.maximum/Mathf.Sqrt(sq);staged.Grab(i,owner.control[i]+requested,owner.grabCompliance);grabbed[i]=true;}else if(grabbed[i]){staged.Release(i);grabbed[i]=false;}}
                    suspended=true;active=true;
                }
                if(releaseAfterCommand&&suspended)releaseAfter=true;if(developmentPassiveGravity)active=true;
                staged.StepWithRecovery(dt,owner.iterations,suspended||developmentPassiveGravity?capturedFrame.inverse.MultiplyVector(gravity):Vector3.zero,TissueMotion.StepDamping(owner.damping,dt,owner.fixedStep),owner.CandidateValidator!=null||developmentPassiveGravity,owner.smoothRecovery&&!suspended&&!developmentPassiveGravity);BuildGeometry();
            }
            internal bool PrepareRecovery(float dt,float fraction)
            {
                if(suspended||!staged.RecoverTowardRest(fraction,dt,owner.iterations))return false;localDt=dt;BuildGeometry();return true;
            }
            // Partial recovery staged from the captured accepted state; nothing reaches the owner until Commit.
            internal bool PrepareRestRecovery(float dt,float fraction)
            {
                if(suspended||!staged.RecoverCurrentTowardRest(fraction,dt,owner.iterations))return false;localDt=dt;BuildGeometry();return true;
            }
            void BuildGeometry()
            {
                localSurfaceChanged=false;
                for(int i=0;i<controls.Length;i++)controls[i]=staged.Position(i);var offsetA=controls[0]-owner.control[0];var offsetB=controls[1]-owner.control[1];var offsetC=controls[2]-owner.control[2];float max=0,frameMax=0;bool normalsExpected=owner.restNormals!=null&&!owner.volumeCorrection;
                void BuildRange(int first,int last,out float localMax,out float localFrame,out bool localSmooth)
                {
                    localMax=0;localFrame=0;localSmooth=normalsExpected;
                    for(int i=first;i<last;i++)
                    {
                        float t=owner.longitudinal[i],weight=owner.interpolation[i],u=t<=.5f?t*2:t*2-1;var start=t<=.5f?offsetA:offsetB;var end=t<=.5f?offsetB:offsetC;var raw=Vector3.Lerp(start,end,weight);float sq=raw.sqrMagnitude;bool limited=sq>owner.maximum*owner.maximum;float ratio=limited?owner.maximum/Mathf.Sqrt(sq):1;var derivative=(end-start)*(12*u*(1-u)/(owner.control[2].z-owner.control[0].z));var off=owner.volumeCorrection?owner.CorrectedOffset(owner.rest[i],raw,raw,derivative,Matrix4x4.identity,true):raw*ratio;
                        var candidate=owner.rest[i]+off;if(!float.IsFinite(candidate.x)||!float.IsFinite(candidate.y)||!float.IsFinite(candidate.z))throw new ArithmeticException("Nonfinite buffered vertex");vertices[i]=candidate;localMax=Mathf.Max(localMax,owner.volumeCorrection?off.sqrMagnitude:limited?owner.maximum*owner.maximum:sq);localFrame=Mathf.Max(localFrame,(candidate-savedVertices[i]).sqrMagnitude);
                        if(localSmooth){if(limited)derivative=(derivative-raw*(Vector3.Dot(raw,derivative)/sq))*ratio;var n=owner.restNormals[i];float denominatorNormal=1+derivative.z;if(!float.IsFinite(denominatorNormal)||denominatorNormal<=0){localSmooth=false;continue;}var transformed=new Vector3(n.x,n.y,(n.z-n.x*derivative.x-n.y*derivative.y)/denominatorNormal);if(!float.IsFinite(transformed.sqrMagnitude)||transformed.sqrMagnitude==0){localSmooth=false;continue;}normals[i]=transformed.normalized;}
                    }
                }
                if(chunks>1)
                {
                    System.Threading.Tasks.Parallel.For(0,chunks,part=>{int first=(int)((long)vertices.Length*part/chunks),last=(int)((long)vertices.Length*(part+1)/chunks);BuildRange(first,last,out chunkMax[part],out chunkFrame[part],out chunkSmooth[part]);});
                    smooth=normalsExpected;for(int i=0;i<chunks;i++){max=Mathf.Max(max,chunkMax[i]);frameMax=Mathf.Max(frameMax,chunkFrame[i]);smooth&=chunkSmooth[i];}
                    if(normalsExpected&&!smooth){Array.Copy(savedNormals,normals,normals.Length);BuildRange(0,vertices.Length,out max,out frameMax,out smooth);}
                }
                else BuildRange(0,vertices.Length,out max,out frameMax,out smooth);
                if(local!=null)
                {
                    fieldGlobal=new Vector3[vertices.Length];for(int i=0;i<vertices.Length;i++)fieldGlobal[i]=vertices[i]-owner.rest[i];
                    float decay=suspended?savedLocalDecay:savedLocalDecay*Mathf.Pow(owner.damping,localDt/owner.fixedStep);
                    var offsets=suspended?local.Held(fieldGlobal):local.Released(fieldGlobal,decay);localCorrected=false;
                    if(suspended){var desired=owner.SoftOffsetIdentity(local.Anchor(offsets),owner.localTolerance,owner.localSoftStart,false);if(!local.TryCorrectRaw(offsets,desired,v=>owner.SoftOffsetIdentity(v,owner.localTolerance,owner.localSoftStart,false),Matrix4x4.identity,owner.maximum,owner.localTolerance,out localCorrected))throw new InvalidOperationException("Buffered local anchor correction failed");}
                    max=0;frameMax=0;smooth=false;for(int i=0;i<vertices.Length;i++){var off=owner.SoftOffsetIdentity(offsets[i],owner.localTolerance,owner.localSoftStart,false);vertices[i]=owner.rest[i]+off;max=Mathf.Max(max,off.sqrMagnitude);frameMax=Mathf.Max(frameMax,(vertices[i]-savedVertices[i]).sqrMagnitude);}localDecay=decay;
                }
                var triangles=owner.triangles;
                bool Inverted(int face){int i=face*3,a=triangles[i],b=triangles[i+1],c=triangles[i+2];var before=owner.restFaceNormals[face];var after=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);return before.sqrMagnitude>0&&Vector3.Dot(before,after)<=0;}
                bool invalid=false;if(chunks>1){int count=triangles.Length/3;System.Threading.Tasks.Parallel.For(0,chunks,part=>{int first=(int)((long)count*part/chunks),last=(int)((long)count*(part+1)/chunks);bool bad=false;for(int i=first;i<last;i++)if(Inverted(i)){bad=true;break;}chunkFaceInvalid[part]=bad;});for(int i=0;i<chunks;i++)invalid|=chunkFaceInvalid[i];}
                else for(int face=0;face<triangles.Length/3;face++)if(Inverted(face)){invalid=true;break;}
                if(invalid)throw new InvalidOperationException("Buffered organ inverted face");
                maximumOffset=Mathf.Sqrt(max);frameOffset=Mathf.Sqrt(frameMax);
                if(releaseAfter){releaseAfter=false;if(grabbedIndex>=0)staged.Release(grabbedIndex);grabbedIndex=-1;for(int i=0;i<grabbed.Length;i++)if(grabbed[i]){staged.Release(i);grabbed[i]=false;}suspended=false;}
            }
            internal bool PrepareCompanion(Vector3[] candidate)
            {
                if(candidate==null||candidate.Length!=vertices.Length)return false;for(int i=0;i<controls.Length;i++)controls[i]=staged.Position(i);Array.Copy(candidate,vertices,vertices.Length);active=true;suspended=false;releaseAfter=false;return ValidateLocalCorrection();
            }
            internal bool ValidateLocalCorrection()
            {
                float max=0,frameMax=0;for(int i=0;i<vertices.Length;i++){var p=vertices[i];if(!float.IsFinite(p.x)||!float.IsFinite(p.y)||!float.IsFinite(p.z))return false;float d=(p-owner.rest[i]).sqrMagnitude;if(!float.IsFinite(d)||d>owner.maximum*owner.maximum)return false;max=Mathf.Max(max,d);frameMax=Mathf.Max(frameMax,(p-savedVertices[i]).sqrMagnitude);}
                bool InvalidFace(int face){int i=face*3,a=owner.triangles[i],b=owner.triangles[i+1],c=owner.triangles[i+2];var before=owner.restFaceNormals[face];var after=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);return before.sqrMagnitude>0&&Vector3.Dot(before,after)<=0;}
                int faceCount=owner.triangles.Length/3;if(chunks>1){System.Threading.Tasks.Parallel.For(0,chunks,part=>{int first=(int)((long)faceCount*part/chunks),last=(int)((long)faceCount*(part+1)/chunks);bool bad=false;for(int face=first;face<last;face++)if(InvalidFace(face)){bad=true;break;}chunkFaceInvalid[part]=bad;});for(int i=0;i<chunks;i++)if(chunkFaceInvalid[i])return false;}
                else for(int face=0;face<faceCount;face++)if(InvalidFace(face))return false;
                maximumOffset=Mathf.Sqrt(max);frameOffset=Mathf.Sqrt(frameMax);smooth=false;if(local!=null){if(fieldGlobal==null)return false;localSurfaceChanged=true;}return true;
            }
            internal void Commit()
            {
                if(!owner.OwnsCurrentMesh)throw new InvalidOperationException("Buffered owner changed before commit");owner.solver.CopyStateFrom(staged);Array.Copy(controls,owner.current,controls.Length);Array.Copy(controls,owner.nextControl,controls.Length);Array.Copy(vertices,owner.next,vertices.Length);Array.Copy(normals,owner.nextNormals,normals.Length);Array.Copy(grabbed,owner.grabbedControls,grabbed.Length);Array.Copy(grabBase,owner.grabBase,grabBase.Length);owner.suspended=suspended;owner.active=active;owner.releaseAfterStep=releaseAfter;owner.grabbedIndex=grabbedIndex;owner.MaximumOffset=maximumOffset;owner.MaximumFrameMotion=frameOffset;owner.ContactBlocked=false;
                if(local!=null){if(localCorrected||localSurfaceChanged){var carried=new Vector3[vertices.Length];for(int i=0;i<carried.Length;i++)carried[i]=owner.SoftOffsetIdentity(vertices[i]-owner.rest[i],owner.localTolerance,owner.localSoftStart,true);local=local.Rebase(fieldGlobal,carried);localDecay=1;}owner.localDecay=localDecay;owner.localField=local;owner.localResidual=new Vector3[vertices.Length];for(int i=0;i<vertices.Length;i++)owner.localResidual[i]=vertices[i]-owner.rest[i]-fieldGlobal[i];}owner.mesh.SetVertices(vertices);if(smooth)owner.mesh.SetNormals(normals);else owner.mesh.RecalculateNormals();owner.SmoothLocalSeamNormals(vertices);owner.mesh.RecalculateBounds();
            }
            internal void Restore()
            {
                if(!owner.OwnsCurrentMesh)throw new InvalidOperationException("Buffered owner changed during rollback");owner.localField=savedLocal;owner.localDecay=savedLocalDecay;owner.localResidual=savedResidual;owner.solver.CopyStateFrom(backup);Array.Copy(savedCurrent,owner.current,savedCurrent.Length);Array.Copy(savedNextControl,owner.nextControl,savedNextControl.Length);Array.Copy(savedNext,owner.next,savedNext.Length);Array.Copy(savedNormals,owner.nextNormals,savedNormals.Length);Array.Copy(savedGrabbed,owner.grabbedControls,savedGrabbed.Length);Array.Copy(savedGrabBase,owner.grabBase,savedGrabBase.Length);owner.suspended=savedSuspended;owner.active=savedActive;owner.releaseAfterStep=savedReleaseAfter;owner.grabbedIndex=savedGrabbedIndex;owner.MaximumOffset=savedMaximum;owner.MaximumFrameMotion=savedFrame;owner.ContactBlocked=savedBlocked;owner.mesh.SetVertices(savedVertices);if(savedMeshNormals.Length==savedVertices.Length)owner.mesh.SetNormals(savedMeshNormals);owner.mesh.bounds=savedBounds;
            }
        }
    }
}
