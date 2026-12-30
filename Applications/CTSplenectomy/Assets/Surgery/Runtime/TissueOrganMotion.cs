using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Local-space visual proxy; no organ-specific material or collision calibration.
    public sealed partial class TissueOrganMotion : IDisposable
    {
        readonly MeshFilter filter;readonly Mesh original,mesh;readonly Vector3[] rest,control,current,nextControl,next,nextNormals,restFaceNormals,restNormals;readonly int[] triangles;readonly float[] longitudinal;
        readonly TissueMotion solver;readonly float[] interpolation;
        readonly float maximum,damping,fixedStep,grabCompliance;readonly int iterations;readonly bool movableCentre,volumeCorrection,smoothRecovery;readonly Vector2 volumeCentre;
        readonly bool[] activeVertices;
        // shortcut: bound recovery work per call; backlog delays recovery under sustained overload.
        const int MaxRecoveryStepsPerCall=4;double recoveryElapsed;
        // shortcut: only proper unit rigid frames are supported; scaled or sheared assets require a world-space contact solver.
        internal static bool IsUnitRigidFrame(Matrix4x4 frame)
        {
            for(int row=0;row<4;row++)for(int col=0;col<4;col++)if(!float.IsFinite(frame[row,col]))return false;
            const float tolerance=1e-5f;if(frame.m30!=0||frame.m31!=0||frame.m32!=0||frame.m33!=1)return false;
            var x=new Vector3(frame.m00,frame.m10,frame.m20);var y=new Vector3(frame.m01,frame.m11,frame.m21);var z=new Vector3(frame.m02,frame.m12,frame.m22);
            return Mathf.Abs(x.sqrMagnitude-1)<=tolerance&&Mathf.Abs(y.sqrMagnitude-1)<=tolerance&&Mathf.Abs(z.sqrMagnitude-1)<=tolerance&&Mathf.Abs(Vector3.Dot(x,y))<=tolerance&&Mathf.Abs(Vector3.Dot(x,z))<=tolerance&&Mathf.Abs(Vector3.Dot(y,z))<=tolerance&&Mathf.Abs(Vector3.Dot(Vector3.Cross(x,y),z)-1)<=tolerance;
        }
        LocalOrganField localField;WeldedSkinTopology localTopology;(int[] offsets,int[] neighbours)? localAdjacency;Vector3[] localResidual;SignedMeshDistance guideSurface;readonly Dictionary<Vector3,(int a,int b,int c,Vector3 weights)> guideBindings=new Dictionary<Vector3,(int,int,int,Vector3)>();float localDecay=1,localTolerance,localSoftStart;bool suspended,active,releaseAfterStep;int grabbedIndex=-1;readonly bool[] grabbedControls=new bool[3];readonly Vector3[] grabBase=new Vector3[3];
        // shortcut: visual interpolation is not a calibrated volumetric tissue solve.
        static float Blend(float t)=>t*t*(3-2*t);
        public MeshFilter Filter=>filter;
        internal bool OwnsCurrentMesh=>filter!=null&&filter.sharedMesh==mesh;
        public static Action<long,long,long,long> StepProfile;
        internal Func<Vector3[],bool> CandidateValidator {get;set;}
        internal Func<Vector3[],bool> CandidateLocalCorrection {get;set;}
        internal Func<Vector3[],Vector3> CandidateCorrection {get;set;}
        internal int CandidateCorrectionAttempts {get;set;}
        internal int CandidateParallelChunks {get;set;}
        internal static bool DisableParallelVertexForTest;
        internal bool ContactBlocked {get;private set;}
        internal Vector3 LastSoftDesired {get;private set;} internal bool LastSoftCorrected {get;private set;}
        internal float EdgeResidualForTest=>solver.MaximumEdgeResidualForTest;
        internal bool VolumeCorrection=>volumeCorrection;
        internal Vector3 RestVertex(int index)=>rest[index];
        internal bool TryCurrentVertex(int index,out Vector3 value)
        {value=default;if(filter==null||filter.sharedMesh!=mesh||index<0||index>=next.Length)return false;value=next[index];return true;}
        internal void MarkTransactionBlocked(){ContactBlocked=true;MaximumFrameMotion=0;}
        internal void ClearTransactionBlockedForTest()=>ContactBlocked=false;
        public bool Active=>active;
        public bool Suspended=>suspended;
        internal bool ReleasePending=>releaseAfterStep;
        public float MaximumOffset {get;private set;}
        public float MaximumFrameMotion {get;private set;}
        internal float RecoveryAdvanced {get;private set;}
        public (float maximum,bool finite) MeshAudit()
        {
            var vertices=mesh.vertices;float max=0;bool finite=vertices.Length==rest.Length;
            for(int i=0;i<vertices.Length&&i<rest.Length;i++){var p=vertices[i];finite&=float.IsFinite(p.x)&&float.IsFinite(p.y)&&float.IsFinite(p.z);max=Mathf.Max(max,filter.transform.TransformVector(p-rest[i]).magnitude);}
            return (max,finite);
        }
        public TissueOrganMotion(MeshFilter target,float compliance,float inverseMass,float damping,int iterations,float maximumDisplacement,float fixedStep,Bounds? sharedBounds=null,bool movableCentre=false,bool volumeCorrection=false,bool[] activeVertices=null,bool smoothRecovery=false,float strainStiffening=0,bool compliantGrab=false,float endSupportScale=1,float supportScale=1)
        {
            if(target==null||target.sharedMesh==null||!float.IsFinite(compliance)||compliance<0||!float.IsFinite(inverseMass)||inverseMass<=0||!float.IsFinite(damping)||damping<0||damping>1||iterations<=0||!float.IsFinite(maximumDisplacement)||maximumDisplacement<=0||!float.IsFinite(fixedStep)||fixedStep<=0||!float.IsFinite(strainStiffening)||strainStiffening<0||!float.IsFinite(endSupportScale)||endSupportScale<=0||!float.IsFinite(supportScale)||supportScale<=0)throw new ArgumentException("Invalid organ motion inputs");
            filter=target;original=target.sharedMesh;rest=original.vertices;triangles=original.triangles;if(rest.Length==0)throw new ArgumentException("Empty organ mesh");
            foreach(var vertex in rest)if(!float.IsFinite(vertex.x)||!float.IsFinite(vertex.y)||!float.IsFinite(vertex.z))throw new ArgumentException("Nonfinite organ source vertex");
            if(activeVertices!=null){if(activeVertices.Length!=rest.Length)throw new ArgumentException("Organ component mask length");for(int i=0;i<triangles.Length;i+=3)if(activeVertices[triangles[i]]!=activeVertices[triangles[i+1]]||activeVertices[triangles[i]]!=activeVertices[triangles[i+2]])throw new ArgumentException("Organ component mask crosses a face");this.activeVertices=(bool[])activeVertices.Clone();}
            var normals=original.normals;bool validNormals=normals.Length==rest.Length;foreach(var n in normals)if(!float.IsFinite(n.x)||!float.IsFinite(n.y)||!float.IsFinite(n.z)||!float.IsFinite(n.sqrMagnitude)||n.sqrMagnitude==0){validNormals=false;break;}restNormals=validNormals?normals:null;
            restFaceNormals=new Vector3[triangles.Length/3];for(int i=0;i<triangles.Length;i+=3){var normal=Vector3.Cross(rest[triangles[i+1]]-rest[triangles[i]],rest[triangles[i+2]]-rest[triangles[i]]);if(!float.IsFinite(normal.sqrMagnitude))throw new ArgumentException("Nonfinite organ source face");restFaceNormals[i/3]=normal;}
            var bounds=sharedBounds??original.bounds;float lo=bounds.min.z,hi=bounds.max.z,mid=(lo+hi)/2;
            // Bounds.Encapsulate rebuilds centre/extents, so a shared box can miss its own mesh by float rounding; allow 1 micrometre, then clamp.
            if(lo>original.bounds.min.z+1e-6f||hi<original.bounds.max.z-1e-6f)throw new ArgumentException("Shared organ bounds do not contain the mesh");
            lo=Mathf.Min(lo,original.bounds.min.z);hi=Mathf.Max(hi,original.bounds.max.z);mid=(lo+hi)/2;
            if(!float.IsFinite(lo)||!float.IsFinite(hi)||hi<=lo)throw new ArgumentException("Organ mesh has no longitudinal extent");
            maximum=maximumDisplacement;this.damping=damping;this.fixedStep=fixedStep;this.iterations=iterations;this.movableCentre=movableCentre;this.volumeCorrection=volumeCorrection;this.smoothRecovery=smoothRecovery;volumeCentre=new Vector2(bounds.center.x,bounds.center.y);
            // shortcut: grip compliance is an uncalibrated visual proxy, not a measured force model.
            float reach=mid-lo,softness=compliance*fixedStep*fixedStep;grabCompliance=compliantGrab?softness:0;var first=new Vector3(0,0,lo);var last=new Vector3(0,0,hi);
            var centre=new Vector3(0,0,mid);
            control=new[]{first,centre,last,first+Vector3.up*reach,first+Vector3.down*reach,last+Vector3.up*reach,last+Vector3.down*reach,centre+Vector3.up*reach,centre+Vector3.down*reach,first+Vector3.right*reach,first+Vector3.left*reach,last+Vector3.right*reach,last+Vector3.left*reach,centre+Vector3.right*reach,centre+Vector3.left*reach,first+Vector3.forward*reach,first+Vector3.back*reach,centre+Vector3.forward*reach,centre+Vector3.back*reach,last+Vector3.forward*reach,last+Vector3.back*reach};current=(Vector3[])control.Clone();nextControl=new Vector3[control.Length];next=(Vector3[])rest.Clone();nextNormals=new Vector3[rest.Length];
            // Optional end support is an uncalibrated display constraint, not an anatomical attachment.
            float support=softness*supportScale,endSoftness=support*endSupportScale;if(!float.IsFinite(endSoftness))throw new ArgumentException("Invalid organ end support");
            var edges=new System.Collections.Generic.List<TissueMotion.Edge>{new TissueMotion.Edge(0,1,reach,softness,strainStiffening),new TissueMotion.Edge(1,2,hi-mid,softness,strainStiffening),new TissueMotion.Edge(0,3,reach,support,strainStiffening),new TissueMotion.Edge(0,4,reach,support,strainStiffening),new TissueMotion.Edge(2,5,reach,endSoftness,strainStiffening),new TissueMotion.Edge(2,6,reach,endSoftness,strainStiffening)};
            edges.Add(new TissueMotion.Edge(0,9,reach,support,strainStiffening));edges.Add(new TissueMotion.Edge(0,10,reach,support,strainStiffening));edges.Add(new TissueMotion.Edge(2,11,reach,endSoftness,strainStiffening));edges.Add(new TissueMotion.Edge(2,12,reach,endSoftness,strainStiffening));
            if(movableCentre){edges.Add(new TissueMotion.Edge(1,7,reach,support,strainStiffening));edges.Add(new TissueMotion.Edge(1,8,reach,support,strainStiffening));edges.Add(new TissueMotion.Edge(1,13,reach,support,strainStiffening));edges.Add(new TissueMotion.Edge(1,14,reach,support,strainStiffening));
                // shortcut: axial support is an unmeasured display constraint, not anatomical attachment.
                for(int i=0;i<3;i++){edges.Add(new TissueMotion.Edge(i,15+i*2,reach,i==2?endSoftness:support,strainStiffening));edges.Add(new TissueMotion.Edge(i,16+i*2,reach,i==2?endSoftness:support,strainStiffening));}}
            var masses=new float[control.Length];masses[0]=masses[2]=inverseMass;masses[1]=movableCentre?inverseMass:0;
            solver=new TissueMotion(control,masses,edges.ToArray());
            longitudinal=new float[rest.Length];interpolation=new float[rest.Length];for(int i=0;i<rest.Length;i++){float t=Mathf.InverseLerp(lo,hi,rest[i].z);longitudinal[i]=t;interpolation[i]=Blend(t<=0.5f?t*2:t*2-1);}
            mesh=UnityEngine.Object.Instantiate(original);
            try{mesh.name=original.name+" transient organ motion";mesh.MarkDynamic();filter.sharedMesh=mesh;}
            catch(Exception failure)
            {
                var errors=new System.Collections.Generic.List<Exception>();try{if(filter!=null&&filter.sharedMesh==mesh)filter.sharedMesh=original;}catch(Exception error){errors.Add(error);}
                try{if(Application.isPlaying)UnityEngine.Object.Destroy(mesh);else UnityEngine.Object.DestroyImmediate(mesh);}catch(Exception error){errors.Add(error);}
                if(errors.Count>0){errors.Insert(0,failure);throw new OrganCleanupException("Organ construction cleanup failed",errors);}throw;
            }
        }
        Vector3 LimitWorldOffset(Vector3 local)
        {var matrix=filter.transform.localToWorldMatrix;float determinant=matrix.determinant;if(!float.IsFinite(determinant)||determinant==0)throw new InvalidOperationException("Invalid organ transform");float square=matrix.MultiplyVector(local).sqrMagnitude;if(!float.IsFinite(square))throw new ArgumentException("Invalid organ displacement");return square>maximum*maximum?local*(maximum/Mathf.Sqrt(square)):local;}
        public void Suspend(){if(!suspended)recoveryElapsed=0;suspended=true;active=true;}
        public void Grab(Vector3 localAnchor,Vector3 localOffset)
        {
            if(filter==null||filter.sharedMesh!=mesh)throw new InvalidOperationException("Organ motion no longer owns the visible mesh");
            if(!float.IsFinite(localAnchor.x)||!float.IsFinite(localAnchor.y)||!float.IsFinite(localAnchor.z)||!float.IsFinite(localOffset.x)||!float.IsFinite(localOffset.y)||!float.IsFinite(localOffset.z))throw new ArgumentException("Nonfinite organ grab");
            if(movableCentre)
            {
                float t=Mathf.InverseLerp(control[0].z,control[2].z,localAnchor.z);int left=t<=0.5f?0:1;
                float rightWeight=Blend(t<=0.5f?t*2:t*2-1),leftWeight=1-rightWeight,denominator=leftWeight*leftWeight+rightWeight*rightWeight;Vector3 leftTarget=default,rightTarget=default;
                for(int i=0;i<grabbedControls.Length;i++)
                {
                    float weight=i==left?leftWeight:i==left+1?rightWeight:0;if(weight<=0)continue;var origin=grabbedControls[i]?grabBase[i]:current[i]-control[i];var target=control[i]+LimitWorldOffset(origin+localOffset*(weight/denominator));
                    if(!float.IsFinite(target.x)||!float.IsFinite(target.y)||!float.IsFinite(target.z))throw new ArgumentException("Invalid organ grab target");if(i==left)leftTarget=target;else rightTarget=target;
                }
                releaseAfterStep=false;
                for(int i=0;i<grabbedControls.Length;i++)
                {
                    float weight=i==left?leftWeight:i==left+1?rightWeight:0;
                    if(weight>0){if(!grabbedControls[i])grabBase[i]=current[i]-control[i];solver.Grab(i,i==left?leftTarget:rightTarget,grabCompliance);grabbedControls[i]=true;}
                    else if(grabbedControls[i]){solver.Release(i);grabbedControls[i]=false;}
                }
            }
            else
            {
                int index=Mathf.Abs(localAnchor.z-control[0].z)<=Mathf.Abs(localAnchor.z-control[2].z)?0:2;var origin=grabbedIndex==index?grabBase[index]:current[index]-control[index];var target=control[index]+LimitWorldOffset(origin+localOffset);
                if(!float.IsFinite(target.x)||!float.IsFinite(target.y)||!float.IsFinite(target.z))throw new ArgumentException("Invalid organ grab target");releaseAfterStep=false;
                if(grabbedIndex>=0&&grabbedIndex!=index)solver.Release(grabbedIndex);
                if(grabbedIndex!=index)grabBase[index]=origin;
                grabbedIndex=index;solver.Grab(index,target,grabCompliance);
            }
            if(!suspended)recoveryElapsed=0;suspended=true;active=true;
        }
        public void ReleaseAfterStep(){if(suspended)releaseAfterStep=true;}
        public void Release(){if(suspended)recoveryElapsed=0;releaseAfterStep=false;if(grabbedIndex>=0)solver.Release(grabbedIndex);grabbedIndex=-1;for(int i=0;i<grabbedControls.Length;i++)if(grabbedControls[i]){solver.Release(i);grabbedControls[i]=false;}suspended=false;}
        public void BeginSupportedRelaxation(){Release();recoveryElapsed=0;RecoveryAdvanced=0;active=true;}
        public void FreezeSupported(){if(suspended)throw new InvalidOperationException("Cannot freeze grabbed organ");recoveryElapsed=0;RecoveryAdvanced=0;active=false;}
        public void Reset(){localField=null;localResidual=null;localDecay=1;recoveryElapsed=0;RecoveryAdvanced=0;releaseAfterStep=false;ContactBlocked=false;grabbedIndex=-1;Array.Clear(grabbedControls,0,grabbedControls.Length);suspended=false;active=false;MaximumOffset=0;MaximumFrameMotion=0;solver.Reset();Array.Copy(control,current,control.Length);Array.Copy(rest,next,rest.Length);mesh.vertices=rest;if(restNormals!=null)mesh.normals=restNormals;else mesh.RecalculateNormals();mesh.RecalculateBounds();}
        public Vector3 OffsetAt(float z)
        {
            float t=Mathf.InverseLerp(control[0].z,control[2].z,z);
            var a=current[0]-control[0];var b=current[1]-control[1];var c=current[2]-control[2];
            return LimitWorldOffset(t<=0.5f?Vector3.Lerp(a,b,Blend(t*2)):Vector3.Lerp(b,c,Blend(t*2-1)));
        }
        Vector3 CorrectedOffset(Vector3 point,Vector3 raw,Vector3 rawWorld,Vector3 derivative,Matrix4x4 frame,bool identity)
        {
            float squared=rawWorld.sqrMagnitude;
            if(squared>maximum*maximum){float ratio=maximum/Mathf.Sqrt(squared);var worldDerivative=identity?derivative:frame.MultiplyVector(derivative);derivative=(derivative-raw*(Vector3.Dot(rawWorld,worldDerivative)/squared))*ratio;raw*=ratio;}
            float jacobian=1+derivative.z;if(!float.IsFinite(jacobian)||jacobian<=0)throw new InvalidOperationException("Invalid organ volume correction");
            float scale=1/Mathf.Sqrt(jacobian);var offset=raw+new Vector3((point.x-volumeCentre.x)*(scale-1),(point.y-volumeCentre.y)*(scale-1),0);
            if(!float.IsFinite(offset.x)||!float.IsFinite(offset.y)||!float.IsFinite(offset.z))throw new InvalidOperationException("Nonfinite organ volume correction");
            float worldSquared=(identity?offset:frame.MultiplyVector(offset)).sqrMagnitude;if(!float.IsFinite(worldSquared))throw new InvalidOperationException("Invalid organ volume displacement");
            return worldSquared>maximum*maximum?offset*(maximum/Mathf.Sqrt(worldSquared)):offset;
        }
        Vector3 GlobalDeformPoint(Vector3 point)
        {
            if(!volumeCorrection)return point+OffsetAt(point.z);var frame=filter.transform.localToWorldMatrix;
            if(!float.IsFinite(frame.determinant)||frame.determinant==0)throw new InvalidOperationException("Invalid organ transform");return GlobalDeformPointFramed(point,frame);
        }
        Vector3 GlobalDeformPointFramed(Vector3 point,Matrix4x4 frame)
        {
            if(!volumeCorrection)return point+OffsetAt(point.z);
            float t=Mathf.InverseLerp(control[0].z,control[2].z,point.z),u=t<=0.5f?t*2:t*2-1;int left=t<=0.5f?0:1;
            var start=current[left]-control[left];var end=current[left+1]-control[left+1];var raw=Vector3.Lerp(start,end,Blend(u));var derivative=(end-start)*(12*u*(1-u)/(control[2].z-control[0].z));
            return point+CorrectedOffset(point,raw,frame.MultiplyVector(raw),derivative,frame,false);
        }
        public Vector3 DeformPoint(Vector3 point)
        {
            var global=GlobalDeformPoint(point);if(localField==null)return global;
            if(!guideBindings.TryGetValue(point,out var binding))
            {
                for(int i=0;i<rest.Length;i++)if(rest[i].Equals(point))return global+localResidual[i];
                if(guideSurface==null)guideSurface=new SignedMeshDistance(rest,triangles,float.Epsilon);
                if(!guideSurface.TryNearestSurface(point,out var closest,out int face))throw new InvalidOperationException("Cannot bind organ guide");
                int a=triangles[face*3],b=triangles[face*3+1],c=triangles[face*3+2];var v0=rest[b]-rest[a];var v1=rest[c]-rest[a];var v2=closest-rest[a];
                double d00=Vector3.Dot(v0,v0),d01=Vector3.Dot(v0,v1),d11=Vector3.Dot(v1,v1),d20=Vector3.Dot(v2,v0),d21=Vector3.Dot(v2,v1),denominator=d00*d11-d01*d01;
                if(!double.IsFinite(denominator)||denominator<=0)throw new InvalidOperationException("Degenerate organ guide face");
                float v=Mathf.Clamp01((float)((d11*d20-d01*d21)/denominator)),w=Mathf.Clamp01((float)((d00*d21-d01*d20)/denominator)),u=Mathf.Clamp01(1-v-w);float sum=u+v+w;
                if(!float.IsFinite(sum)||sum<=0)throw new InvalidOperationException("Invalid organ guide weights");binding=(a,b,c,new Vector3(u,v,w)/sum);guideBindings.Add(point,binding);
            }
            Vector3 Displacement(int i)=>GlobalDeformPoint(rest[i])-rest[i]+localResidual[i];
            return point+Displacement(binding.a)*binding.weights.x+Displacement(binding.b)*binding.weights.y+Displacement(binding.c)*binding.weights.z;
        }
        // shortcut: this smooth radial bound is a visual approximation, not measured material behaviour.
        Vector3 SoftOffset(Vector3 value,Matrix4x4 frame,Matrix4x4 inverse,float tolerance,float softStart,bool decode)
        {return SoftOffsetCore(value,frame.MultiplyVector(value),inverse,tolerance,softStart,decode,false);}
        Vector3 SoftOffsetIdentity(Vector3 value,float tolerance,float softStart,bool decode)
        {return SoftOffsetCore(value,value,default,tolerance,softStart,decode,true);}
        Vector3 SoftOffsetCore(Vector3 value,Vector3 world,Matrix4x4 inverse,float tolerance,float softStart,bool decode,bool identityFrame)
        {
            float length=world.magnitude,limit=maximum-tolerance,start=limit*softStart,width=limit-start;
            if(!float.IsFinite(length)||!float.IsFinite(limit)||width<=tolerance)throw new InvalidOperationException("Invalid soft organ limit");
            if(length<=start)return value;
            float result;if(decode){if(length>=limit)throw new InvalidOperationException("Soft organ offset reached inverse limit");result=start-width*Mathf.Log((limit-length)/width);}
            else result=Mathf.Min(limit-tolerance,limit-width*Mathf.Exp(-(length-start)/width));
            if(!float.IsFinite(result))throw new InvalidOperationException("Invalid soft organ mapping");var scaled=world*(result/length);return identityFrame?scaled:inverse.MultiplyVector(scaled);
        }
        internal void BindLocalContact(int a,int b,int c,Vector3 weights,float tolerance,float radiusFraction,float strength,float softStart,int solveIterations)=>BindLocalContactCore(a,b,c,weights,tolerance,radiusFraction,strength,softStart,solveIterations,false);
        internal void BindBufferedLocalContact(int a,int b,int c,Vector3 weights,float tolerance,float radiusFraction,float strength,float softStart,int solveIterations)=>BindLocalContactCore(a,b,c,weights,tolerance,radiusFraction,strength,softStart,solveIterations,true);
        void BindLocalContactCore(int a,int b,int c,Vector3 weights,float tolerance,float radiusFraction,float strength,float softStart,int solveIterations,bool bufferedContact)
        {
            if(!OwnsCurrentMesh||(CandidateValidator!=null&&!bufferedContact)||!float.IsFinite(tolerance)||tolerance<=0||!float.IsFinite(radiusFraction)||radiusFraction<=0||!float.IsFinite(strength)||strength<0||strength>1||!float.IsFinite(softStart)||softStart<=0||softStart>=1||solveIterations<=0)throw new InvalidOperationException("Unsupported local organ field");if(activeVertices!=null&&(a<0||b<0||c<0||a>=activeVertices.Length||b>=activeVertices.Length||c>=activeVertices.Length||!activeVertices[a]||!activeVertices[b]||!activeVertices[c]))throw new ArgumentException("Local contact crosses inactive component");var global=new Vector3[rest.Length];var actual=mesh.vertices;var carried=new Vector3[rest.Length];var frame=filter.transform.localToWorldMatrix;if(!float.IsFinite(frame.determinant)||frame.determinant==0)throw new InvalidOperationException("Invalid organ transform");var inverse=frame.inverse;for(int i=0;i<rest.Length;i++){global[i]=GlobalDeformPointFramed(rest[i],frame)-rest[i];carried[i]=SoftOffset(actual[i]-rest[i],frame,inverse,tolerance,softStart,true);}var centre=Vector3.zero;for(int i=0;i<rest.Length;i++)centre+=frame.MultiplyVector(rest[i])/rest.Length;float radius=0;for(int i=0;i<rest.Length;i++)radius=Mathf.Max(radius,(frame.MultiplyVector(rest[i])-centre).magnitude);var adjacency=localAdjacency??LocalOrganField.BuildSeamAdjacencyWithTopology(rest,triangles,out localTopology);var field=new LocalOrganField(rest,a,b,c,weights,2*radius*radiusFraction,strength,solveIterations,global,carried,frame,triangles,adjacency);localAdjacency=adjacency;localField=field;localTolerance=tolerance;localSoftStart=softStart;ContactBlocked=false;localResidual=new Vector3[rest.Length];for(int i=0;i<rest.Length;i++)localResidual[i]=actual[i]-rest[i]-global[i];localDecay=1;
        }
        public void Step(float dt,Vector3 worldGravity,bool gravityWhileReleased=false)
        {
            if(filter==null||filter.sharedMesh!=mesh)throw new InvalidOperationException("Organ motion no longer owns the visible mesh");
            var localPrevious=localField!=null?mesh.vertices:null;Vector3[] fieldGlobal=null;float nextLocalDecay=localDecay,localFraction=1;bool localCorrected=false;
            var profile=StepProfile;long profileStart=profile!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
            var frame=filter.transform.localToWorldMatrix;float determinant=frame.determinant;if(!float.IsFinite(determinant)||determinant==0)throw new InvalidOperationException("Invalid organ transform");
            var localGravity=suspended||gravityWhileReleased?frame.inverse.MultiplyVector(worldGravity):Vector3.zero;
            if(smoothRecovery&&!suspended&&CandidateValidator==null)
            {
                if(!float.IsFinite(dt)||dt<=0||!float.IsFinite(localGravity.x)||!float.IsFinite(localGravity.y)||!float.IsFinite(localGravity.z))throw new ArgumentException("Invalid organ step");double elapsed=recoveryElapsed+dt;int steps=(int)Math.Min(MaxRecoveryStepsPerCall,Math.Floor(elapsed/fixedStep));for(int i=0;i<steps;i++)solver.StepWithRecovery(fixedStep,iterations,localGravity,damping,false,!gravityWhileReleased);recoveryElapsed=elapsed-steps*(double)fixedStep;RecoveryAdvanced=steps*fixedStep;
            }
            else{recoveryElapsed=0;solver.StepWithRecovery(dt,iterations,localGravity,TissueMotion.StepDamping(damping,dt,fixedStep),CandidateValidator!=null||(localField!=null&&suspended),smoothRecovery&&!suspended&&!gravityWhileReleased);RecoveryAdvanced=dt;}
            for(int i=0;i<nextControl.Length;i++)nextControl[i]=solver.Position(i);
            long solverEnd=profile!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
            int correctionAttempts=0;bool projected=false,deferNormals=false,normalsOnly=false,localAttempted=false;var previousVertices=CandidateCorrection!=null||CandidateLocalCorrection!=null?mesh.vertices:null;
        retryCandidate:
            var offsetA=nextControl[0]-control[0];var offsetB=nextControl[1]-control[1];var offsetC=nextControl[2]-control[2];var localToWorld=frame;bool identity=frame.m00==1&&frame.m11==1&&frame.m22==1&&frame.m01==0&&frame.m02==0&&frame.m10==0&&frame.m12==0&&frame.m20==0&&frame.m21==0;float max=0,frameMax=0;
            void BuildRange(int first,int last,out float rangeMax,out float rangeFrameMax,out bool rangeSmooth)
            {
                float localMax=0,localFrameMax=0;bool localSmooth=localField==null&&!deferNormals&&restNormals!=null;
            for(int i=first;i<last;i++)
            {
                if(activeVertices!=null&&!activeVertices[i]){next[i]=rest[i];if(localSmooth)nextNormals[i]=restNormals[i];continue;}
                float t=longitudinal[i],weight=interpolation[i],u=t<=0.5f?t*2:t*2-1;var start=t<=0.5f?offsetA:offsetB;var end=t<=0.5f?offsetB:offsetC;var raw=Vector3.Lerp(start,end,weight);var rawWorld=identity?raw:localToWorld.MultiplyVector(raw);float squared=rawWorld.sqrMagnitude;bool limited=squared>maximum*maximum;float ratio=limited?maximum/Mathf.Sqrt(squared):1;var offset=volumeCorrection?CorrectedOffset(rest[i],raw,rawWorld,(end-start)*(12*u*(1-u)/(control[2].z-control[0].z)),frame,identity):raw*ratio;
                if(!normalsOnly){var worldOffset=volumeCorrection?(identity?offset:localToWorld.MultiplyVector(offset)):default;localMax=Mathf.Max(localMax,volumeCorrection?worldOffset.sqrMagnitude:limited?maximum*maximum:squared);var candidate=rest[i]+offset;var frameDelta=candidate-(previousVertices!=null?previousVertices[i]:next[i]);localFrameMax=Mathf.Max(localFrameMax,(identity?frameDelta:localToWorld.MultiplyVector(frameDelta)).sqrMagnitude);next[i]=candidate;if(!float.IsFinite(next[i].x)||!float.IsFinite(next[i].y)||!float.IsFinite(next[i].z))throw new ArithmeticException("Nonfinite organ upload");}
                if(volumeCorrection){localSmooth=false;continue;}
                if(localSmooth)
                {
                    var derivative=(end-start)*(12*u*(1-u)/(control[2].z-control[0].z));
                    if(limited){var worldDerivative=identity?derivative:localToWorld.MultiplyVector(derivative);derivative=(derivative-raw*(Vector3.Dot(rawWorld,worldDerivative)/squared))*ratio;}
                    var n=restNormals[i];float denominator=1+derivative.z;
                    if(!float.IsFinite(denominator)||denominator<=0){localSmooth=false;continue;}
                    var transformed=new Vector3(n.x,n.y,(n.z-n.x*derivative.x-n.y*derivative.y)/denominator);
                    if(!float.IsFinite(transformed.sqrMagnitude)||transformed.sqrMagnitude==0){localSmooth=false;continue;}nextNormals[i]=transformed.normalized;
                }
            }
                rangeMax=localMax;rangeFrameMax=localFrameMax;rangeSmooth=localSmooth;
            }
            bool smoothNormals=false;
            void BuildCandidate()
            {
            if(!normalsOnly){max=0;frameMax=0;}
            if(CandidateCorrection!=null&&activeVertices==null&&!DisableParallelVertexForTest)
            {
                int chunks=CandidateParallelChunks;if(chunks<=0)throw new InvalidOperationException("Invalid contact parallel work budget");var maxima=new float[chunks];var frameMaxima=new float[chunks];var smooth=new bool[chunks];
                System.Threading.Tasks.Parallel.For(0,chunks,chunk=>{int first=(int)((long)next.Length*chunk/chunks),last=(int)((long)next.Length*(chunk+1)/chunks);BuildRange(first,last,out maxima[chunk],out frameMaxima[chunk],out smooth[chunk]);});
                smoothNormals=true;for(int i=0;i<chunks;i++){if(!normalsOnly){max=Mathf.Max(max,maxima[i]);frameMax=Mathf.Max(frameMax,frameMaxima[i]);}smoothNormals&=smooth[i];}
            }
            else if(normalsOnly)BuildRange(0,next.Length,out _,out _,out smoothNormals);
            else BuildRange(0,next.Length,out max,out frameMax,out smoothNormals);
            }
            BuildCandidate();
            if(localField!=null)
            {
                var global=new Vector3[next.Length];for(int i=0;i<global.Length;i++)global[i]=next[i]-rest[i];fieldGlobal=global;if(!suspended)nextLocalDecay*=Mathf.Pow(damping,RecoveryAdvanced/fixedStep);var local=suspended?localField.Held(global):localField.Released(global,nextLocalDecay);
                max=0;frameMax=0;smoothNormals=false;var inverse=frame.inverse;
                if(suspended){var desired=SoftOffset(localField.Anchor(local),frame,inverse,localTolerance,localSoftStart,false);LastSoftDesired=desired;if(!localField.TryCorrectRaw(local,desired,value=>SoftOffset(value,frame,inverse,localTolerance,localSoftStart,false),frame,maximum,localTolerance,out localCorrected)){solver.RollbackLastStep();Array.Copy(localPrevious,next,next.Length);MaximumFrameMotion=0;ContactBlocked=true;if(releaseAfterStep)Release();return;}}
                for(int i=0;i<next.Length;i++)
                {
                    if(activeVertices!=null&&!activeVertices[i]){next[i]=rest[i];continue;}var offset=SoftOffset(local[i],frame,inverse,localTolerance,localSoftStart,false);var candidate=rest[i]+offset;next[i]=candidate;var worldOffset=frame.MultiplyVector(offset);var movement=frame.MultiplyVector(candidate-localPrevious[i]);max=Mathf.Max(max,worldOffset.sqrMagnitude);frameMax=Mathf.Max(frameMax,movement.sqrMagnitude);
                }
            }
            long verticesEnd=profile!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
        validateCandidate:
            bool Inverted(int face){int i=face*3,a=triangles[i],b=triangles[i+1],c=triangles[i+2];var before=restFaceNormals[face];var after=Vector3.Cross(next[b]-next[a],next[c]-next[a]);return before.sqrMagnitude>0&&Vector3.Dot(before,after)<=0;}
            bool inverted=false;
            if(CandidateCorrection==null&&(localField==null||CandidateParallelChunks<=1)){for(int i=0;i<triangles.Length/3;i++)if(Inverted(i)){inverted=true;break;}}
            else
            {
                int chunks=CandidateParallelChunks;if(chunks<=0)throw new InvalidOperationException("Invalid contact parallel work budget");var invalid=new bool[chunks];int count=triangles.Length/3;
                System.Threading.Tasks.Parallel.For(0,chunks,chunk=>{int first=(int)((long)count*chunk/chunks),last=(int)((long)count*(chunk+1)/chunks);for(int i=first;i<last;i++)if(Inverted(i)){invalid[chunk]=true;break;}});
                for(int i=0;i<chunks;i++)inverted|=invalid[i];
            }
            if(inverted)
            {
                if(localField!=null&&suspended&&!projected){solver.RollbackLastStep();Array.Copy(localPrevious,next,next.Length);MaximumFrameMotion=0;ContactBlocked=true;if(releaseAfterStep)Release();return;}
                if(!projected)throw new InvalidOperationException("Organ motion inverted a face");
                solver.RollbackLastStep();Array.Copy(mesh.vertices,next,next.Length);MaximumFrameMotion=0;ContactBlocked=true;if(releaseAfterStep)Release();return;
            }
            ContactBlocked=false;
            if(CandidateValidator!=null)try
            {
                if(!CandidateValidator(next))
                {
                    if(!localAttempted&&CandidateLocalCorrection!=null)
                    {
                        localAttempted=true;if(CandidateLocalCorrection(next))
                        {
                            max=0;frameMax=0;for(int i=0;i<next.Length;i++){var offset=frame.MultiplyVector(next[i]-rest[i]);var difference=frame.MultiplyVector(next[i]-(previousVertices!=null?previousVertices[i]:mesh.vertices[i]));float length=offset.sqrMagnitude;if(!float.IsFinite(length)||length>maximum*maximum){solver.RollbackLastStep();Array.Copy(mesh.vertices,next,next.Length);MaximumFrameMotion=0;ContactBlocked=true;if(releaseAfterStep)Release();return;}max=Mathf.Max(max,length);frameMax=Mathf.Max(frameMax,difference.sqrMagnitude);}projected=true;goto validateCandidate;
                        }
                    }
                    if(CandidateCorrection!=null&&correctionAttempts<CandidateCorrectionAttempts)
                    {
                        var correction=CandidateCorrection(next);if(!float.IsFinite(correction.x)||!float.IsFinite(correction.y)||!float.IsFinite(correction.z))throw new InvalidOperationException("Invalid contact correction");
                        if(correction.sqrMagnitude>0){solver.ProjectContactCorrection(correction,dt,iterations);for(int i=0;i<nextControl.Length;i++)nextControl[i]=solver.Position(i);correctionAttempts++;projected=true;deferNormals=!volumeCorrection&&activeVertices==null;goto retryCandidate;}
                    }
                    solver.RollbackLastStep();Array.Copy(mesh.vertices,next,next.Length);MaximumFrameMotion=0;ContactBlocked=true;if(releaseAfterStep)Release();return;
                }
            }
            catch{Reset();throw;}
            if(deferNormals){deferNormals=false;normalsOnly=true;try{BuildCandidate();}catch{Reset();throw;}}
            LastSoftCorrected=localCorrected;
            if(localField!=null&&suspended&&localCorrected)
            {
                Array.Copy(nextControl,current,current.Length);var carried=new Vector3[next.Length];var inverse=frame.inverse;
                for(int i=0;i<next.Length;i++){fieldGlobal[i]=GlobalDeformPointFramed(rest[i],frame)-rest[i];carried[i]=SoftOffset(next[i]-rest[i],frame,inverse,localTolerance,localSoftStart,true);}localField=localField.Rebase(fieldGlobal,carried);
            }
            ContactBlocked=projected;
            long facesEnd=profile!=null?System.Diagnostics.Stopwatch.GetTimestamp():0;
            mesh.vertices=next;if(fieldGlobal!=null)for(int i=0;i<next.Length;i++)localResidual[i]=next[i]-rest[i]-fieldGlobal[i];localDecay=nextLocalDecay;if(smoothNormals)mesh.normals=nextNormals;else{mesh.RecalculateNormals();if(activeVertices!=null&&restNormals!=null){var normals=mesh.normals;for(int i=0;i<normals.Length;i++)if(!activeVertices[i])normals[i]=restNormals[i];mesh.normals=normals;}}SmoothLocalSeamNormals(next);mesh.RecalculateBounds();Array.Copy(nextControl,current,current.Length);MaximumOffset=Mathf.Sqrt(max);MaximumFrameMotion=Mathf.Sqrt(frameMax);
            if(releaseAfterStep)Release();
            if(profile!=null){long end=System.Diagnostics.Stopwatch.GetTimestamp();profile(solverEnd-profileStart,verticesEnd-solverEnd,facesEnd-verticesEnd,end-facesEnd);}
        }
        // shortcut: only inferred exact seams are smoothed; inspect separate or near-coincident surfaces in the final asset.
        void SmoothLocalSeamNormals(Vector3[] points)
        {
            if(localTopology==null||localField==null)return;
            var ids=localTopology.map[0];var seam=localTopology.seamVertices[0];var faces=localTopology.seamFaces[0];var positions=new Dictionary<int,Vector3>();var blocked=new HashSet<int>();var sums=new Dictionary<int,Vector3>();
            foreach(int v in seam){int id=ids[v];if(activeVertices!=null&&!activeVertices[v])blocked.Add(id);if(positions.TryGetValue(id,out var previous)){if(!previous.Equals(points[v]))blocked.Add(id);}else positions[id]=points[v];}
            foreach(int i in faces){int a=triangles[i],b=triangles[i+1],c=triangles[i+2];var normal=Vector3.Cross(points[b]-points[a],points[c]-points[a]);void Add(int v){int id=ids[v];if(!positions.ContainsKey(id)||blocked.Contains(id))return;sums.TryGetValue(id,out var sum);sums[id]=sum+normal;}Add(a);Add(b);Add(c);}
            var normals=mesh.normals;bool changed=false;foreach(int v in seam){int id=ids[v];if(blocked.Contains(id)||!sums.TryGetValue(id,out var sum)||!float.IsFinite(sum.sqrMagnitude)||sum.sqrMagnitude==0)continue;normals[v]=sum/Mathf.Sqrt(sum.sqrMagnitude);changed=true;}if(changed)mesh.normals=normals;
        }
        public void Dispose(){if(OwnsCurrentMesh)filter.sharedMesh=original;if(Application.isPlaying)UnityEngine.Object.Destroy(mesh);else UnityEngine.Object.DestroyImmediate(mesh);}
    }
}
