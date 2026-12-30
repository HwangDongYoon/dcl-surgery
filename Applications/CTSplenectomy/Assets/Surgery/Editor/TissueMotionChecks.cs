using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Security.Cryptography;
using System.Collections.Generic;
using DCL.Surgery;
using UnityEditor;
using UnityEngine;

public static class TissueMotionChecks
{
    static void Need(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    // Closed oriented surface diagnostic, not a tissue-volume or collision model.
    sealed class VolumeTopology
    {
        readonly int[] triangles,components,origins;readonly int vertexCount;
        public VolumeTopology(Vector3[] vertices,int[] indices)
        {
            if(vertices==null||vertices.Length==0||indices==null||indices.Length==0||indices.Length%3!=0)throw new ArgumentException("Invalid volume mesh");
            vertexCount=vertices.Length;triangles=(int[])indices.Clone();int faces=indices.Length/3;var parents=Enumerable.Range(0,faces).ToArray();
            int Root(int i){while(parents[i]!=i){parents[i]=parents[parents[i]];i=parents[i];}return i;}
            var edges=new Dictionary<(int,int),(int face,int count,int direction)>();
            for(int face=0;face<faces;face++)
            {
                int a=indices[face*3],b=indices[face*3+1],c=indices[face*3+2];
                if(a<0||b<0||c<0||a>=vertexCount||b>=vertexCount||c>=vertexCount||a==b||b==c||c==a)throw new ArgumentException("Invalid volume triangle");
                var cross=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);if(!float.IsFinite(cross.sqrMagnitude)||cross.sqrMagnitude==0)throw new ArgumentException("Degenerate volume triangle");
                void Add(int x,int y)
                {
                    var key=(Math.Min(x,y),Math.Max(x,y));int direction=x<y?1:-1;
                    if(edges.TryGetValue(key,out var previous)){edges[key]=(previous.face,previous.count+1,previous.direction+direction);parents[Root(face)]=Root(previous.face);}
                    else edges.Add(key,(face,1,direction));
                }
                Add(a,b);Add(b,c);Add(c,a);
            }
            if(edges.Values.Any(e=>e.count!=2||e.direction!=0))throw new ArgumentException("Volume surface is open, nonmanifold or inconsistently oriented");
            var componentMap=new Dictionary<int,int>();components=new int[faces];var componentOrigins=new List<int>();
            for(int face=0;face<faces;face++){int root=Root(face);if(!componentMap.TryGetValue(root,out int component)){component=componentOrigins.Count;componentMap.Add(root,component);componentOrigins.Add(indices[face*3]);}components[face]=component;}
            origins=componentOrigins.ToArray();
        }
        public int[] FaceComponents=>(int[])components.Clone();
        public double[] SignedVolumes(Vector3[] vertices,Matrix4x4 transform)
        {
            if(vertices==null||vertices.Length!=vertexCount||!float.IsFinite(transform.determinant)||transform.determinant==0)throw new ArgumentException("Invalid volume frame");
            var volumes=new double[origins.Length];
            for(int face=0;face<components.Length;face++)
            {
                int component=components[face],i=face*3;var origin=vertices[origins[component]];var a=vertices[triangles[i]]-origin;var b=vertices[triangles[i+1]]-origin;var c=vertices[triangles[i+2]]-origin;
                if(!float.IsFinite(a.x)||!float.IsFinite(a.y)||!float.IsFinite(a.z)||!float.IsFinite(b.x)||!float.IsFinite(b.y)||!float.IsFinite(b.z)||!float.IsFinite(c.x)||!float.IsFinite(c.y)||!float.IsFinite(c.z))throw new ArgumentException("Nonfinite volume vertex");
                volumes[component]+=((double)a.x*((double)b.y*c.z-(double)b.z*c.y)+(double)a.y*((double)b.z*c.x-(double)b.x*c.z)+(double)a.z*((double)b.x*c.y-(double)b.y*c.x))/6;
            }
            for(int i=0;i<volumes.Length;i++){volumes[i]*=transform.determinant;if(double.IsNaN(volumes[i])||double.IsInfinity(volumes[i])||volumes[i]==0)throw new ArgumentException("Invalid component volume");}
            return volumes;
        }
        public float[] MaxDisplacements(Vector3[] before,Vector3[] after,Matrix4x4 transform)
        {
            if(before==null||after==null||before.Length!=vertexCount||after.Length!=vertexCount)throw new ArgumentException("Invalid displacement meshes");
            var maximum=new float[origins.Length];for(int face=0;face<components.Length;face++)for(int j=0;j<3;j++)
            {int v=triangles[face*3+j];float distance=transform.MultiplyVector(after[v]-before[v]).magnitude;if(!float.IsFinite(distance))throw new ArgumentException("Nonfinite displacement");maximum[components[face]]=Mathf.Max(maximum[components[face]],distance);}
            return maximum;
        }
    }
    public static void Check()
    {
        var path=Path.GetFullPath("Library/ScriptAssemblies/Assembly-CSharp.dll");
        var module=LoadedModuleAudit.Capture(typeof(TissueMotion).Assembly,AssemblyExtension.GetLoadedAssemblyPath(typeof(TissueMotion).Assembly),path);
        Need(module.status=="MATCH","Loaded assembly does not match physical assembly");
        using(var stream=File.OpenRead(Path.ChangeExtension(path,"pdb")))using(var provider=MetadataReaderProvider.FromPortablePdbStream(stream))
        {
            var reader=provider.GetMetadataReader();
            foreach(var file in new[]{"FullInfluenceHandSkin.cs","OperativeToolHand.cs","SampledOrganContact.cs","AsyncTripleBufferedTransaction.cs","SignedMeshDistance.cs","BowelLiverWitness.cs","ContactCorrectionSamples.cs","FaceInteriorWitnessProbe.cs","BaselinePenetrationGuard.cs","TriangleIntersectionProbe.cs","TissueSkinGridEmbedding.cs","TissueMotion.cs","KidneyPairMotion.cs","SurfaceProjection.cs","ExistingSurgicalScene.cs","TissueMotionEmbedding.cs","TissueSkinPull.cs","TissueOrganMotion.cs","LocalOrganField.cs","TissueOrganMotion.Buffered.cs","SutureSkinBridge.cs","WeldedSkinTopology.cs","SutureClosureView.cs","SutureSeamAudit.cs","DerivedOrganDisplay.cs","DerivedOrganDisplaySelfTest.cs","SpleenCapsule.cs","SurgeryWorld.cs","SurgerySession.cs","SurgeryUI.cs","ProcedureVisuals.cs","WoundBoundaryResampler.cs"})
            {
                var docs=reader.Documents.Select(h=>reader.GetDocument(h)).Where(d=>Path.GetFileName(reader.GetString(d.Name))==file).ToArray();
                Need(docs.Length==1&&reader.GetGuid(docs[0].HashAlgorithm)==new Guid("8829d00f-11b8-4213-878b-770e8597ac16"),"Missing source checksum");
                using(var sha=SHA256.Create())Need(sha.ComputeHash(File.ReadAllBytes(Path.GetFullPath(reader.GetString(docs[0].Name)))).SequenceEqual(reader.GetBlobBytes(docs[0].Hash)),"Compiled tissue source differs");
            }
        }
        var vertices=new[]{Vector3.zero,Vector3.right};var masses=new[]{0f,1f};
        const float referenceStep=0.02f, damping=0.85f;float half=referenceStep/2;
        Need(TissueMotion.StepDamping(damping,referenceStep,referenceStep)==damping,"Nominal damping changed");
        Need(TissueMotion.StepDamping(0,half,referenceStep)==0&&TissueMotion.StepDamping(1,half,referenceStep)==1,"Damping endpoints changed");
        var fullMotion=new TissueMotion(new[]{Vector3.zero},new[]{1f},Array.Empty<TissueMotion.Edge>());var halfMotion=new TissueMotion(new[]{Vector3.zero},new[]{1f},Array.Empty<TissueMotion.Edge>());var oldHalfMotion=new TissueMotion(new[]{Vector3.zero},new[]{1f},Array.Empty<TissueMotion.Edge>());
        fullMotion.Step(referenceStep,1,Vector3.right,damping);halfMotion.Step(referenceStep,1,Vector3.right,damping);oldHalfMotion.Step(referenceStep,1,Vector3.right,damping);
        var beforeFull=fullMotion.Position(0);fullMotion.Step(referenceStep,1,Vector3.zero,TissueMotion.StepDamping(damping,referenceStep,referenceStep));
        halfMotion.Step(half,1,Vector3.zero,TissueMotion.StepDamping(damping,half,referenceStep));var beforeHalf=halfMotion.Position(0);halfMotion.Step(half,1,Vector3.zero,TissueMotion.StepDamping(damping,half,referenceStep));
        float fullVelocity=(fullMotion.Position(0).x-beforeFull.x)/referenceStep,halfVelocity=(halfMotion.Position(0).x-beforeHalf.x)/half;
        oldHalfMotion.Step(half,1,Vector3.zero,damping);var beforeOldHalf=oldHalfMotion.Position(0);oldHalfMotion.Step(half,1,Vector3.zero,damping);float oldHalfVelocity=(oldHalfMotion.Position(0).x-beforeOldHalf.x)/half;
        Need(Mathf.Abs(fullVelocity-halfVelocity)<0.00001f,"Equal-time damping changed with subdivision");
        Need(Mathf.Abs(fullVelocity-halfVelocity)<Mathf.Abs(fullVelocity-oldHalfVelocity),"Subdivision did not improve isolated damping consistency");
        Debug.Log("DCL_TIMESTEP_DAMPING_SELF_TEST PASS nominal="+fullVelocity.ToString("R")+" half="+halfVelocity.ToString("R")+" oldHalf="+oldHalfVelocity.ToString("R")+" constraints=false");
        var edges=new[]{new TissueMotion.Edge(0,1,1f,0f)};
        var a=new TissueMotion(vertices,masses,edges);var b=new TissueMotion(vertices,masses,edges);
        a.Grab(1,Vector3.right*2);a.Step(0.02f,4,Vector3.zero,0.8f);
        Need(a.Position(1)==Vector3.right*2,"Grabbed vertex did not follow target");a.Release(1);
        b.Move(1,Vector3.right*2);
        a.Step(0.02f,4,Vector3.zero,0.8f);b.Step(0.02f,4,Vector3.zero,0.8f);
        Need(a.Position(0)==Vector3.zero,"Pinned vertex moved");
        Need(Vector3.Distance(a.Position(1),Vector3.right)<0.00001f,"Released edge failed to recover rest length");
        Need(a.Position(1)==b.Position(1),"Same input was not reproducible");
        var soft=new TissueMotion(vertices,masses,new[]{new TissueMotion.Edge(0,1,1f,0.001f)});soft.Move(1,Vector3.right*2);soft.Step(0.02f,4,Vector3.zero,0.8f);
        Need(soft.Position(1).x>1&&soft.Position(1).x<2,"Compliance did not allow bounded stretch");
        var linearStretch=new TissueMotion(vertices,masses,new[]{new TissueMotion.Edge(0,1,1f,0.001f)});
        var stiffStretch=new TissueMotion(vertices,masses,new[]{new TissueMotion.Edge(0,1,1f,0.001f,2f)});
        linearStretch.Move(1,Vector3.right*2);stiffStretch.Move(1,Vector3.right*2);
        linearStretch.Step(0.02f,1,Vector3.zero,0.8f);stiffStretch.Step(0.02f,1,Vector3.zero,0.8f);
        Need(stiffStretch.Position(1).x<linearStretch.Position(1).x&&stiffStretch.Position(1).x>1,"Tension did not increase restoring response");
        bool invalidStiffening=false;try{new TissueMotion(vertices,masses,new[]{new TissueMotion.Edge(0,1,1f,0.001f,float.NaN)});}catch(ArgumentException){invalidStiffening=true;}
        Need(invalidStiffening,"Invalid strain stiffness accepted");
        var collapsed=new TissueMotion(vertices,masses,edges);collapsed.Move(1,Vector3.zero);collapsed.Step(0.02f,4,Vector3.zero,0.8f);
        Need(Vector3.Distance(collapsed.Position(1),Vector3.right)<0.00001f,"Collapsed edge did not recover");
        var before=a.Position(1);bool rejected=false;
        try{a.Step(float.NaN,1,Vector3.zero,1);}catch(ArgumentException){rejected=true;}
        Need(rejected&&a.Position(1)==before,"Invalid step changed state");
        before=soft.Position(1);rejected=false;
        try{soft.Step(float.Epsilon,1,Vector3.zero,1);}catch(ArithmeticException){rejected=true;}
        Need(rejected&&soft.Position(1)==before,"Nonfinite step was not rolled back");
        a.Move(1,Vector3.right*2);a.Reset();Need(a.Position(1)==vertices[1],"Reset did not restore rest shape");
        var contactPoints=new[]{Vector3.zero,Vector3.right,Vector3.right*2};var contactMasses=new[]{1f,1f,1f};var contactEdges=new[]{new TissueMotion.Edge(0,1,1,0),new TissueMotion.Edge(1,2,1,0)};var retried=new TissueMotion(contactPoints,contactMasses,contactEdges);var reference=new TissueMotion(contactPoints,contactMasses,contactEdges);
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        retried.Grab(0,Vector3.up*0.2f);reference.Grab(0,Vector3.up*0.2f);typeof(TissueMotion).GetMethod("Step",flags).Invoke(retried,new object[]{referenceStep,4,Vector3.down,damping,true});
        typeof(TissueMotion).GetMethod("ProjectContactCorrection",flags).Invoke(retried,new object[]{Vector3.right*0.1f,referenceStep,4});typeof(TissueMotion).GetMethod("RollbackLastStep",flags).Invoke(retried,null);
        retried.Step(referenceStep,4,Vector3.down,damping);reference.Step(referenceStep,4,Vector3.down,damping);
        bool absentCheckpoint=false;try{typeof(TissueMotion).GetMethod("RollbackLastStep",flags).Invoke(retried,null);}catch(System.Reflection.TargetInvocationException error)when(error.InnerException is InvalidOperationException){absentCheckpoint=true;}
        Need(absentCheckpoint,"Regular step retained an unnecessary contact checkpoint");Debug.Log("DCL_CONTACT_ROLLBACK_SCOPE PASS regularNoCheckpoint=true contactRollback=true synthetic=true");for(int i=0;i<3;i++)Need(retried.Position(i).Equals(reference.Position(i)),"Contact rollback failed to restore solver or grab target");
        var bind=new TissueMotionEmbedding(3,new[]{new TissueMotionEmbedding.Binding(0,1,2,new Vector3(0.25f,0.25f,0.5f))});
        var control=new[]{Vector3.zero,Vector3.right,Vector3.up};var moved=(Vector3[])control.Clone();moved[2]+=Vector3.forward;
        Need(bind.Offsets(control,moved)[0]==Vector3.forward*0.5f,"Embedding failed to interpolate control displacement");
        Need(bind.Offsets(control,control)[0]==Vector3.zero,"Rest embedding introduced displacement");
        var parallelBindings=new TissueMotionEmbedding.Binding[1024];
        for(int i=0;i<parallelBindings.Length;i++){float weight=(i%101)/100f;parallelBindings[i]=new TissueMotionEmbedding.Binding(0,1,2,new Vector3((1-weight)/2,weight,(1-weight)/2));}
        var parallelEmbedding=new TissueMotionEmbedding(3,parallelBindings);var serialOffsets=parallelEmbedding.Offsets(control,moved,1);var parallelOffsets=parallelEmbedding.Offsets(control,moved,8);
        Need(serialOffsets.Length==parallelOffsets.Length&&serialOffsets.SequenceEqual(parallelOffsets),"Parallel skin embedding changed offsets");
        var hugeRest=new[]{new Vector3(-float.MaxValue,0,0),Vector3.zero,Vector3.zero};var hugeCurrent=new[]{new Vector3(float.MaxValue,0,0),Vector3.zero,Vector3.zero};
        foreach(int chunks in new[]{1,8}){bool overflow=false;try{parallelEmbedding.Offsets(hugeRest,hugeCurrent,chunks);}catch(ArithmeticException){overflow=true;}Need(overflow,"Parallel embedding accepted nonfinite output");}
        bool badChunks=false;try{parallelEmbedding.Offsets(control,moved,0);}catch(ArgumentOutOfRangeException){badChunks=true;}Need(badChunks&&parallelEmbedding.Offsets(control,moved,8).SequenceEqual(serialOffsets),"Parallel embedding failed to reject or recover invalid input");
        Debug.Log("DCL_SKIN_PARALLEL_EMBEDDING_SELF_TEST PASS exact=true nonfinite=true invalidChunks=true retry=true gpu=false");
        rejected=false;try{new TissueMotionEmbedding(3,new[]{new TissueMotionEmbedding.Binding(0,1,2,new Vector3(-1,1,1))});}catch(ArgumentException){rejected=true;}
        Need(rejected,"Invalid embedding weights were accepted");
        CheckSkinComposition();CheckSharedSkinPull();SharedNormalAreaChecks.Check();CheckWoundBoundaryResampler();
        CheckSharedSkinProjection();
        CheckCrossPartRegrab();
        CheckFaceGuardCache();
        CheckPullTransform();
        CheckProjectionRefresh();
        CheckProjectionBinCleanup();
        CheckProjectionStableTie();
        CheckOrganMotion();
        CheckOrganResetNormals();
        CheckSpleenMotion();
        CheckOrganFaceGuard();
        CheckVolumeAudit();
        CheckWorldMaskDisposal();
        CheckSignedMeshDistance();
        CheckPatientCandidateFallback();
        DerivedOrganDisplaySelfTest.Run();
        Debug.Log("DCL_TISSUE_MOTION_CHECK PASS pinned=true grab-release=true recovery=true compliance=true repeatable=true invalid-input-preserved=true reset=true embedding=true clinicalValidation=false");
    }
    static void CheckSignedMeshDistance()
    {
        var points=new[]{Vector3.zero,Vector3.right,Vector3.up,Vector3.forward};var triangles=new[]{0,2,1,0,1,3,0,3,2,1,2,3};float tolerance=0.000001f;
        var bounds=new Bounds(Vector3.zero,Vector3.one*2);foreach(var origin in new[]{Vector3.zero,new Vector3(-2,0,0),new Vector3(-2,1,0),new Vector3(-2,2,0),new Vector3(2,0,0),new Vector3(1,1,1)})foreach(var direction in new[]{Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back,new Vector3(1,1,1).normalized}){var ray=new Ray(origin,direction);Need(SignedMeshDistance.IntersectsBounds(bounds,origin,direction)==bounds.IntersectRay(ray),"Managed bounds ray mismatch");}
        Need(!SignedMeshDistance.IntersectsBounds(bounds,Vector3.zero,Vector3.zero)&&!SignedMeshDistance.IntersectsBounds(bounds,new Vector3(float.NaN,0,0),Vector3.right),"Invalid bounds ray accepted");
        var surface=new SignedMeshDistance(points,triangles,tolerance);
        Need(surface.TryDistance(new Vector3(0.1f,0.1f,0.1f),out float inside)&&Mathf.Abs(inside+0.1f)<tolerance,"Interior distance mismatch");
        Need(surface.TryDistance(new Vector3(-0.2f,0.1f,0.1f),out float outside)&&Mathf.Abs(outside-0.2f)<tolerance,"Exterior distance mismatch");
        foreach(var boundQuery in new[]{new Vector3(-1,0,0),new Vector3(2,0,0),new Vector3(0,-1,0),new Vector3(0,2,0),new Vector3(0,0,-1),new Vector3(0,0,2)})Need(surface.TryDistance(boundQuery,out float d)&&Mathf.Abs(d-1)<tolerance,"Exterior bound direction mismatch");
        Need(surface.TryDistance(new Vector3(-tolerance,0.1f,0.1f),out float nearBoundary)&&nearBoundary==0,"Exterior bound bypassed tolerance");
        var parallel=new float[256];System.Threading.Tasks.Parallel.For(0,parallel.Length,i=>{var query=i%2==0?new Vector3(-0.2f,0.1f,0.1f):new Vector3(0.1f,0.1f,0.1f);if(!surface.TryDistance(query,out parallel[i]))throw new InvalidOperationException("Parallel distance unknown");});for(int i=0;i<parallel.Length;i++)Need(parallel[i]==(i%2==0?outside:inside),"Parallel signed distance differs from serial");
        var exterior=new Vector3(-0.2f,0.1f,0.1f);Need(surface.TryDistance(exterior,out float nearestDistance,out var nearest,out int face)&&Mathf.Abs(nearestDistance-0.2f)<tolerance&&Vector3.Distance(nearest,new Vector3(0,0.1f,0.1f))<tolerance,"Nearest face mismatch");surface.Triangle(face,out var faceA,out var faceB,out var faceC);Need(Vector3.Cross(faceB-faceA,faceC-faceA).sqrMagnitude>0,"Nearest face degenerate");
        Need(surface.TryDistance(new Vector3(0,0.1f,0.1f),out float boundary)&&boundary==0&&!surface.TryDistance(new Vector3(float.NaN,0,0),out _),"Boundary or invalid point mishandled");
        var translated=Array.ConvertAll(points,p=>p+Vector3.right);surface.UpdateVertices(translated);Need(surface.TryDistance(new Vector3(1.1f,0.1f,0.1f),out float movedInside)&&Mathf.Abs(movedInside-inside)<tolerance,"Refit changed translated distance");
        Need(surface.TryDistance(new Vector3(-0.2f,0.1f,0.1f),out float movedOutside)&&Mathf.Abs(movedOutside-1.2f)<tolerance,"Refit kept stale exterior bounds");
        var invalid=(Vector3[])translated.Clone();invalid[0]=invalid[1];bool refitRejected=false;try{surface.UpdateVertices(invalid);}catch(ArgumentException){refitRejected=true;}Need(refitRejected&&surface.TryDistance(new Vector3(1.1f,0.1f,0.1f),out float afterRejected)&&afterRejected==movedInside,"Invalid refit changed previous surface");
        bool rejected=false;try{new SignedMeshDistance(points,new[]{0,2,1},tolerance);}catch(ArgumentException){rejected=true;}Need(rejected,"Open surface accepted for signed distance");
        var baseline=new[]{inside,outside};var guard=new BaselinePenetrationGuard(baseline,tolerance);baseline[0]=1;
        Need(guard.Accepts(new[]{inside,outside})&&guard.Accepts(new[]{inside/2,0f}),"Existing overlap or recovery rejected");
        Need(!guard.Accepts(new[]{inside-tolerance*2,outside})&&!guard.Accepts(new[]{inside,-tolerance*2})&&!guard.Accepts(new[]{float.NaN,0f})&&!guard.Accepts(new[]{inside}),"New or worsened penetration accepted");
        var moving=new[]{new Vector3(-0.2f,0.1f,0.1f),new Vector3(-0.3f,0.1f,0.1f)};var pairSurface=new SignedMeshDistance(points,triangles,tolerance);var pair=new SampledOrganContact(pairSurface,points,moving,moving.Length,tolerance,4,8,3);
        Need(pair.CheckStomach(moving),"Baseline pair rejected");var entered=(Vector3[])moving.Clone();entered[0]=new Vector3(0.1f,0.1f,0.1f);Need(!pair.CheckStomach(entered)&&pair.CheckStomach(moving),"New stomach penetration accepted or changed baseline");
        var approaching=Array.ConvertAll(points,p=>p-Vector3.right*0.3f);Need(!pair.CheckLiver(approaching),"Moving liver penetration accepted");
        var correction=pair.SuggestLiverCorrection(approaching);Need(pair.CheckStomach(moving),"Moving liver rejection changed the target surface");var corrected=Array.ConvertAll(approaching,p=>p+correction);Need(correction.sqrMagnitude>0&&pair.CheckLiver(corrected),"Contact correction failed to preserve the original baseline");
        Need(!pair.CheckLiver(approaching)&&!pair.CheckLiver(approaching)&&pair.CheckStomach(moving),"Consecutive rejected liver candidates contaminated stomach check");
        var unknownCandidate=(Vector3[])moving.Clone();unknownCandidate[0]=new Vector3(float.MaxValue,0,0);Need(!pair.CheckStomach(unknownCandidate)&&pair.CheckStomach(moving),"Unknown finite distance did not reject without changing accepted contact");
        var nonfinite=(Vector3[])moving.Clone();nonfinite[0]=new Vector3(float.NaN,0,0);bool invalidPointRejected=false;try{pair.CheckStomach(nonfinite);}catch(AggregateException){invalidPointRejected=true;}Need(invalidPointRejected&&pair.CheckStomach(moving),"Nonfinite contact input was not rejected");
        var nearPair=new SampledOrganContact(new SignedMeshDistance(points,triangles,tolerance),points,moving,moving.Length,tolerance,4,8,3);var nearSurface=Array.ConvertAll(points,p=>p-Vector3.right*0.200004f);Need(!nearPair.CheckLiver(nearSurface),"Near-surface intrusion fixture did not penetrate");var nearCorrection=nearPair.SuggestLiverCorrection(nearSurface);Need(nearCorrection.x>0&&nearPair.CheckLiver(Array.ConvertAll(nearSurface,p=>p+nearCorrection)),"Micrometre-scale contact normal was lost");
        var faultySurface=(Vector3[])points.Clone();faultySurface[0]=new Vector3(float.NaN,0,0);bool faultyRejected=false;try{nearPair.CheckLiver(faultySurface);}catch(ArgumentException){faultyRejected=true;}Need(faultyRejected&&nearPair.CheckStomach(moving),"Failed liver update did not restore accepted surface");
        bool topologyRejected=false;try{pair.CheckStomach(new Vector3[1]);}catch(ArgumentException){topologyRejected=true;}Need(topologyRejected&&pair.CheckStomach(moving),"Invalid stomach topology was treated as contact or altered state");
        var overlapping=new[]{new Vector3(0.1f,0.1f,0.1f),new Vector3(-0.3f,0.1f,0.1f)};var overlapPair=new SampledOrganContact(new SignedMeshDistance(points,triangles,tolerance),points,overlapping,overlapping.Length,tolerance,4,8,3);
        var worse=(Vector3[])overlapping.Clone();worse[0]=new Vector3(0.2f,0.2f,0.2f);Need(overlapPair.CheckStomach(overlapping)&&!overlapPair.CheckStomach(worse),"Existing overlap was pushed out or worsened");
        var witnesses=new[]{new Vector3(-0.2f,0.1f,0.1f),new Vector3(-0.3f,0.1f,0.1f),new Vector3(-0.4f,0.1f,0.1f)};var witnessPair=new SampledOrganContact(new SignedMeshDistance(points,triangles,tolerance),points,witnesses,2,tolerance,4,8,3);
        var hidden=(Vector3[])witnesses.Clone();hidden[1]=new Vector3(0.1f,0.1f,0.1f);Need(witnessPair.CheckStomach(hidden)&&!witnessPair.IncludeStomachVertices(new[]{1},hidden),"New witness adopted already penetrating geometry");
        Need(witnessPair.IncludeStomachVertices(new[]{0,1,2},witnesses)&&!witnessPair.CheckStomach(hidden),"Grabbed vertex did not join contact checks");
        var extended=new[]{new Vector3(-0.2f,0.1f,0.1f),new Vector3(-0.3f,0.1f,0.1f),new Vector3(-0.4f,0.1f,0.1f),new Vector3(-0.5f,0.1f,0.1f),new Vector3(-0.6f,0.1f,0.1f),new Vector3(-0.7f,0.1f,0.1f)};var boundedPair=new SampledOrganContact(new SignedMeshDistance(points,triangles,tolerance),points,extended,2,tolerance,4,8,3);
        Need(boundedPair.IncludeStomachVertices(new[]{1,2,3},extended)&&boundedPair.IncludeStomachVertices(new[]{2,3,4},extended),"Repeated grab witness update failed");var witnessFlags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var witnessCount=(int)typeof(SampledOrganContact).GetProperty("WitnessCountForTest",witnessFlags).GetValue(boundedPair);Need(witnessCount==5,"Old grab witnesses accumulated beyond the three-vertex bound");
        var baselineWitnesses=new[]{new Vector3(-0.2f,0.1f,0.1f),new Vector3(0.05f,0.2f,0.2f),new Vector3(-0.4f,0.1f,0.1f)};var baselinePair=new SampledOrganContact(new SignedMeshDistance(points,triangles,tolerance),points,baselineWitnesses,2,tolerance,4,8,3);var improved=Array.ConvertAll(points,p=>p+Vector3.right*0.03f);
        Need(baselinePair.CheckLiver(improved)&&baselinePair.IncludeStomachVertices(new[]{1},baselineWitnesses)&&baselinePair.CheckLiver(points),"New witness replaced its original contact baseline with a later surface");
        var faceBefore=new[]{new Vector3(-0.2f,0.1f,0.1f),new Vector3(-0.2f,0.3f,0.1f),new Vector3(-0.2f,0.1f,0.3f)};
        var faceAfter=new[]{faceBefore[0],new Vector3(0.8f,0.3f,0.1f),new Vector3(0.8f,0.1f,0.3f)};
        var faceDistance=new SignedMeshDistance(points,triangles,tolerance);var facePair=new SampledOrganContact(faceDistance,points,faceBefore,3,tolerance,4,8,3);
        foreach(var vertex in faceAfter)Need(faceDistance.TryDistance(vertex,out float d)&&d>0,"Face counterexample vertex is not outside");
        var faceCentre=(faceAfter[0]+faceAfter[1]+faceAfter[2])/3;Need(faceDistance.TryDistance(faceCentre,out float centreDistance)&&centreDistance<0,"Face counterexample interior is not inside");
        Need(facePair.CheckStomach(faceAfter),"Vertex-only counterexample unexpectedly rejected");
        Debug.Log("DCL_CONTACT_TRIANGLE_INTERIOR_GAP EXHIBITED allVerticesSampled=true interiorInside=true accepted=true synthetic=true fullCollision=false");
        Debug.Log("DCL_CONTACT_GRAB_WITNESS_SELF_TEST PASS originalBaseline=true preexistingPenetrationRejected=true selectedVertex=true synthetic=true");
        Debug.Log("DCL_SIGNED_MESH_DISTANCE_SELF_TEST PASS closed=true inside=true outside=true boundary=true invalid=true baselinePreserved=true noNewOrWorse=true synthetic=true");
        (Vector3[] vertices,int[] indices) ReadCT(string name)
        {
            var source=Resources.Load<TextAsset>("CT/"+name);if(source==null)throw new InvalidOperationException("Missing CT mesh");
            using(var reader=new BinaryReader(new MemoryStream(source.bytes))){int nv=reader.ReadInt32(),ni=reader.ReadInt32();var vertices=new Vector3[nv];var indices=new int[ni];for(int i=0;i<nv;i++)vertices[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());for(int i=0;i<ni;i++)indices[i]=reader.ReadInt32();return(vertices,indices);}
        }
        var liver=ReadCT("liver");var stomach=ReadCT("stomach");var watch=System.Diagnostics.Stopwatch.StartNew();var ct=new SignedMeshDistance(liver.vertices,liver.indices,tolerance);long build=watch.ElapsedMilliseconds;int internalCount=0,unknown=0,zero=0;float maximum=0;const int samples=128;
        var beforeDistances=new float[samples];var beforeKnown=new bool[samples];for(int i=0;i<samples;i++){int index=(int)((long)i*(stomach.vertices.Length-1)/(samples-1));beforeKnown[i]=ct.TryDistance(stomach.vertices[index],out float distance);beforeDistances[i]=distance;if(!beforeKnown[i])unknown++;else{if(distance<0)internalCount++;if(distance==0)zero++;maximum=Mathf.Max(maximum,Mathf.Abs(distance));}}
        var parallelDistances=new float[samples];var parallelKnown=new bool[samples];System.Threading.Tasks.Parallel.For(0,samples,i=>{int index=(int)((long)i*(stomach.vertices.Length-1)/(samples-1));parallelKnown[i]=ct.TryDistance(stomach.vertices[index],out parallelDistances[i]);});for(int i=0;i<samples;i++)Need(parallelKnown[i]==beforeKnown[i]&&(!beforeKnown[i]||parallelDistances[i]==beforeDistances[i]),"Parallel CT distance disagrees with serial");
        Debug.Log("DCL_SIGNED_CT_SAMPLE inside="+internalCount+" unknown="+unknown+" zero="+zero+" maxDistance="+maximum.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" samples="+samples+" buildMs="+build+" queryMs="+(watch.ElapsedMilliseconds-build)+" gpu=false clinicalValidation=false");Need(zero>0,"CT shared boundary sample was not classified");
        var shift=Vector3.right*0.001f;var shifted=Array.ConvertAll(liver.vertices,p=>p+shift);long beforeRefit=watch.ElapsedMilliseconds;ct.UpdateVertices(shifted);long refit=watch.ElapsedMilliseconds-beforeRefit;int mismatched=0;
        for(int i=0;i<samples;i++){int index=(int)((long)i*(stomach.vertices.Length-1)/(samples-1));bool known=ct.TryDistance(stomach.vertices[index]+shift,out float distance);if(known!=beforeKnown[i]||known&&Mathf.Abs(distance-beforeDistances[i])>tolerance)mismatched++;}
        Debug.Log("DCL_SIGNED_CT_REFIT samples="+samples+" mismatch="+mismatched+" refitMs="+refit+" gpu=false");Need(mismatched==0,"CT refit changed translated distances");
        beforeRefit=watch.ElapsedMilliseconds;ct.RefitValidatedVertices(liver.vertices);long trustedRefit=watch.ElapsedMilliseconds-beforeRefit;mismatched=0;beforeRefit=watch.ElapsedMilliseconds;
        for(int i=0;i<samples;i++){int index=(int)((long)i*(stomach.vertices.Length-1)/(samples-1));bool known=ct.TryDistance(stomach.vertices[index],out float distance);if(known!=beforeKnown[i]||known&&Mathf.Abs(distance-beforeDistances[i])>tolerance)mismatched++;}
        Debug.Log("DCL_SIGNED_CT_VALIDATED_REFIT samples="+samples+" mismatch="+mismatched+" refitMs="+trustedRefit+" queryMs="+(watch.ElapsedMilliseconds-beforeRefit)+" gpu=false");Need(mismatched==0,"Validated CT refit changed distances");
        beforeRefit=watch.ElapsedMilliseconds;ct.RefitValidatedVerticesParallel(shifted,3);long parallelRefit=watch.ElapsedMilliseconds-beforeRefit;mismatched=0;beforeRefit=watch.ElapsedMilliseconds;
        for(int i=0;i<samples;i++){int index=(int)((long)i*(stomach.vertices.Length-1)/(samples-1));bool known=ct.TryDistance(stomach.vertices[index]+shift,out float distance);if(known!=beforeKnown[i]||known&&Mathf.Abs(distance-beforeDistances[i])>tolerance)mismatched++;}
        Debug.Log("DCL_SIGNED_CT_PARALLEL_REFIT samples="+samples+" mismatch="+mismatched+" refitMs="+parallelRefit+" queryMs="+(watch.ElapsedMilliseconds-beforeRefit)+" gpu=false");Need(mismatched==0,"Parallel CT refit changed distances");
        float bound=SurgeryProfile.Load().Get("spleen.scale.y","m")*SurgeryProfile.Load().Get("spleen.motion.max_fraction","ratio");var bounded=new SignedMeshDistance(liver.vertices,liver.indices,tolerance,bound);long beforeUpdate=watch.ElapsedMilliseconds;bounded.UpdateValidatedVerticesWithinBound(shifted);long update=watch.ElapsedMilliseconds-beforeUpdate;beforeUpdate=watch.ElapsedMilliseconds;mismatched=0;
        for(int i=0;i<samples;i++){int index=(int)((long)i*(stomach.vertices.Length-1)/(samples-1));bool known=bounded.TryDistance(stomach.vertices[index]+shift,out float distance);if(known!=beforeKnown[i]||known&&Mathf.Abs(distance-beforeDistances[i])>tolerance)mismatched++;}
        long query=watch.ElapsedMilliseconds-beforeUpdate;var escaped=Array.ConvertAll(liver.vertices,p=>p+Vector3.right*(bound*2));bool escapedRejected=false;try{bounded.UpdateValidatedVerticesWithinBound(escaped);}catch(ArgumentException){escapedRejected=true;}
        Need(mismatched==0&&escapedRejected,"Bounded surface update was inaccurate or accepted escape");Debug.Log("DCL_SIGNED_CT_BOUNDED_UPDATE samples="+samples+" mismatch="+mismatched+" updateMs="+update+" queryMs="+query+" escapedRejected=true gpu=false");
    }
    static void CheckPatientCandidateFallback()
    {
        var host=new GameObject("Candidate fallback fixture");var world=host.AddComponent<SurgeryWorld>();var existing=host.AddComponent<ExistingSurgicalScene>();var body=new GameObject("Fallback body");body.transform.SetParent(host.transform);var source=new Material(Shader.Find("DCL/StandardLit"));var template=new Material(Shader.Find("DCL/PatientCutaway"));
        var mesh=new Mesh();mesh.vertices=new[]{Vector3.zero,Vector3.right,Vector3.forward};mesh.triangles=new[]{0,1,2};mesh.normals=new[]{Vector3.up,Vector3.up,Vector3.up};mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up};
        var missingBridge=new GameObject("Missing bridge");var missingSkin=new GameObject("Missing skin");missingSkin.AddComponent<PatientVisualBridge>();var missingMaterial=new GameObject("Missing material");var missing=missingMaterial.AddComponent<PatientVisualBridge>();missing.preparedSkin=missingMaterial;missingMaterial.AddComponent<MeshFilter>().sharedMesh=mesh;missingMaterial.AddComponent<MeshRenderer>();
        var furMesh=UnityEngine.Object.Instantiate(mesh);furMesh.name="Fur";var noSurface=new GameObject("No projected surface");noSurface.AddComponent<PatientVisualBridge>().preparedSkin=noSurface;noSurface.AddComponent<MeshFilter>().sharedMesh=furMesh;noSurface.AddComponent<MeshRenderer>().sharedMaterial=source;
        var valid=new GameObject("Valid candidate");var bridge=valid.AddComponent<PatientVisualBridge>();bridge.preparedSkin=valid;valid.AddComponent<MeshFilter>().sharedMesh=mesh;valid.AddComponent<MeshRenderer>().sharedMaterial=source;
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var type=typeof(SurgeryWorld);type.GetField("existing",flags).SetValue(world,existing);type.GetField("body",flags).SetValue(world,body);type.GetField("skin",flags).SetValue(world,template);type.GetField("profile",flags).SetValue(world,SurgeryProfile.Load());
        var install=type.GetMethod("TryInstallPatient",flags);existing.BuildProjection(1);var original=existing.PatientProjection;
        bool Install(GameObject candidate,float bin)=>(bool)install.Invoke(world,new object[]{candidate,1f,bin});
        try
        {
            foreach(var candidate in new[]{missingBridge,missingSkin,missingMaterial,noSurface})Need(!Install(candidate,1)&&body.activeSelf&&existing.PatientProjection==original&&type.GetField("patientAsset",flags).GetValue(world)==null,"Invalid patient replaced fallback");
            Need(!Install(valid,0)&&body.activeSelf&&existing.PatientProjection==original&&valid.GetComponent<Renderer>().sharedMaterial==source,"Failed projection changed fallback or source");
            Need(Install(valid,1)&&!body.activeSelf&&existing.PatientProjection!=original,"Valid patient was not installed");
            var installed=(GameObject)type.GetField("patientAsset",flags).GetValue(world);var owned=installed.GetComponent<Renderer>().sharedMaterial;Need(owned!=source&&owned!=template,"Operative material was not cloned");
            installed.GetComponent<PatientVisualBridge>().ApplyMask(null,null);Need(installed.GetComponent<Renderer>().sharedMaterial==owned,"Mask replaced owned material");
            typeof(PatientVisualBridge).GetMethod("OnDestroy",flags).Invoke(installed.GetComponent<PatientVisualBridge>(),null);
            Need(owned==null,"Candidate material survived cleanup");Need(source!=null&&template!=null&&valid.GetComponent<Renderer>().sharedMaterial==source,"Candidate material cleanup damaged source");UnityEngine.Object.DestroyImmediate(host);
            Debug.Log("DCL_PATIENT_CANDIDATE_FALLBACK_SELF_TEST PASS missingBridge=true missingSkin=true missingMaterial=true noSurface=true projectionFailure=true sourcePreserved=true valid=true ownedMaterialDisposed=true editor=true");
        }
        finally{if(host!=null)UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(missingBridge);UnityEngine.Object.DestroyImmediate(missingSkin);UnityEngine.Object.DestroyImmediate(missingMaterial);UnityEngine.Object.DestroyImmediate(noSurface);UnityEngine.Object.DestroyImmediate(valid);UnityEngine.Object.DestroyImmediate(furMesh);UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(source);UnityEngine.Object.DestroyImmediate(template);}
    }
    static void CheckWorldMaskDisposal()
    {
        var host=new GameObject("Owned mask disposal fixture");var world=host.AddComponent<SurgeryWorld>();var owned=new[]{new Texture2D(1,1),new Texture2D(1,1),new Texture2D(1,1),new Texture2D(1,1)};var unrelated=new Texture2D(1,1);
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var names=new[]{"incisionMask","prepMask","closureMask","movedWoundMask"};
        try
        {
            for(int i=0;i<names.Length;i++)typeof(SurgeryWorld).GetField(names[i],flags).SetValue(world,owned[i]);
            typeof(SurgeryWorld).GetMethod("OnDestroy",flags).Invoke(world,null);
            foreach(var texture in owned)Need(texture==null,"Owned world mask survived disposal");Need(unrelated!=null,"Unowned texture was destroyed");
            for(int i=0;i<names.Length;i++)Need(typeof(SurgeryWorld).GetField(names[i],flags).GetValue(world)==null,"Disposed mask reference retained");
            Debug.Log("DCL_WORLD_MASK_DISPOSAL_SELF_TEST PASS owned=4 unrelatedPreserved=true editor=true");
        }
        finally{UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(unrelated);foreach(var texture in owned)if(texture!=null)UnityEngine.Object.DestroyImmediate(texture);}
    }
    static void CheckOrganFaceGuard()
    {
        var host=new GameObject("Organ face guard fixture");var filter=host.AddComponent<MeshFilter>();var source=new Mesh();source.vertices=new[]{new Vector3(-1,0,-1),new Vector3(1,0,-1),new Vector3(0,0,1),new Vector3(0,0,-1),Vector3.zero,new Vector3(0,0,1)};source.triangles=new[]{0,1,2,3,4,5};source.RecalculateBounds();filter.sharedMesh=source;
        try
        {
            foreach(bool parallelFaceGuard in new[]{false,true})using(var motion=new TissueOrganMotion(filter,0.1f,1,0.85f,4,5,0.02f))
            {
                if(parallelFaceGuard){typeof(TissueOrganMotion).GetProperty("CandidateCorrection",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(motion,new Func<Vector3[],Vector3>(_=>Vector3.zero));typeof(TissueOrganMotion).GetProperty("CandidateCorrectionAttempts",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(motion,12);}
                if(parallelFaceGuard)typeof(TissueOrganMotion).GetProperty("CandidateParallelChunks",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(motion,8);
                motion.Grab(source.vertices[0],Vector3.right*0.1f);motion.Step(0.02f,Vector3.zero);var before=filter.sharedMesh.vertices;
                motion.Grab(source.vertices[0],Vector3.forward*4);bool rejected=false;try{motion.Step(0.02f,Vector3.zero);}catch(InvalidOperationException){rejected=true;}
                Need(rejected&&filter.sharedMesh.vertices.SequenceEqual(before),"Inverted organ face was accepted or uploaded");
                motion.Reset();Need(filter.sharedMesh.vertices.SequenceEqual(source.vertices),"Face-guard failure reset failed");
            }
            Need(filter.sharedMesh==source,"Face-guard source was not restored");
            Debug.Log("DCL_ORGAN_FACE_GUARD_SELF_TEST PASS normal=true degenerate=true inverted-rejected=true reset=true");
        }
        finally{UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(source);}
    }
    static void CheckVolumeAudit()
    {
        var vertices=new[]{Vector3.zero,Vector3.right,Vector3.up,Vector3.forward,Vector3.right*2,Vector3.right*3,Vector3.right*2+Vector3.up,Vector3.right*2+Vector3.forward};
        var tetra=new[]{0,2,1,0,1,3,0,3,2,1,2,3};var indices=tetra.Concat(tetra.Select(i=>i+4)).ToArray();var topology=new VolumeTopology(vertices,indices);
        var local=topology.SignedVolumes(vertices,Matrix4x4.identity);var frame=Matrix4x4.TRS(new Vector3(5,6,7),Quaternion.Euler(20,30,40),new Vector3(-2,3,4));var world=topology.SignedVolumes(vertices,frame);
        Need(local.Length==2&&local.All(v=>Math.Abs(Math.Abs(v)-1.0/6)<0.000001),"Component volume fixture failed");
        for(int i=0;i<local.Length;i++)Need(Math.Abs(world[i]-local[i]*frame.determinant)<0.000001&&Math.Sign(world[i])==-Math.Sign(local[i]),"Volume frame determinant failed");
        bool rejected=false;try{new VolumeTopology(vertices,tetra.Take(tetra.Length-3).ToArray());}catch(ArgumentException){rejected=true;}Need(rejected,"Open volume surface accepted");
        var flipped=(int[])tetra.Clone();for(int i=0;i<flipped.Length;i+=3){int swap=flipped[i+1];flipped[i+1]=flipped[i+2];flipped[i+2]=swap;}
        var original=new VolumeTopology(vertices,tetra).SignedVolumes(vertices,Matrix4x4.identity);var reversed=new VolumeTopology(vertices,flipped).SignedVolumes(vertices,Matrix4x4.identity);
        Need(Math.Abs(original[0]+reversed[0])<0.000001,"Reversed orientation was not preserved");
        Debug.Log("DCL_VOLUME_TOPOLOGY_SELF_TEST PASS components=true open-rejected=true orientation=true transformed=true clinical=false");
    }
    public static void AuditTissueVolume()
    {
        CheckVolumeAudit();var profile=SurgeryProfile.Load();float F(string id,string unit)=>profile.Get(id,unit);
        void Measure(string name,Mesh mesh,bool centre)
        {
            var host=new GameObject("Volume-only diagnostic "+name);var filter=host.AddComponent<MeshFilter>();filter.sharedMesh=mesh;
            try
            {
                var topology=new VolumeTopology(mesh.vertices,mesh.triangles);var baseline=topology.SignedVolumes(mesh.vertices,host.transform.localToWorldMatrix);
                foreach(var direction in new[]{Vector3.right,Vector3.forward,Vector3.back})using(var motion=new TissueOrganMotion(filter,F("spleen.motion.compliance","ratio"),F("spleen.motion.inverse_mass","ratio"),F("spleen.motion.damping","ratio"),(int)F("spleen.motion.iterations","count"),F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"),Time.fixedDeltaTime,null,centre,name=="synthetic-spleen"||name.StartsWith("CT-stomach")))
                {
                    var anchor=centre?mesh.bounds.center:new Vector3(0,0,mesh.bounds.min.z);motion.Grab(anchor,direction*F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"));motion.Step(Time.fixedDeltaTime,Vector3.zero);
                    var held=topology.SignedVolumes(filter.sharedMesh.vertices,host.transform.localToWorldMatrix);motion.Release();for(int i=0;i<100;i++)motion.Step(Time.fixedDeltaTime,Vector3.zero);
                    var released=topology.SignedVolumes(filter.sharedMesh.vertices,host.transform.localToWorldMatrix);var culture=System.Globalization.CultureInfo.InvariantCulture;
                    for(int i=0;i<baseline.Length;i++)Debug.Log("DCL_SURFACE_VOLUME_AUDIT name="+name+" direction="+(direction==Vector3.right?"lateral":direction==Vector3.forward?"forward":"back")+" component="+i+" restSignedM3="+baseline[i].ToString("R",culture)+" heldSignedM3="+held[i].ToString("R",culture)+" releasedSignedM3="+released[i].ToString("R",culture)+" heldAbsRatio="+(Math.Abs(held[i])/Math.Abs(baseline[i])).ToString("R",culture)+" releasedAbsRatio="+(Math.Abs(released[i])/Math.Abs(baseline[i])).ToString("R",culture)+" closedEdgeCheck=true intersectionsChecked=false biological=false");
                }
            }
            finally{UnityEngine.Object.DestroyImmediate(host);}
        }
                var spleen=SpleenCapsule.Create(profile);
        try{Measure("synthetic-spleen",spleen,false);}finally{UnityEngine.Object.DestroyImmediate(spleen);}
        var asset=Resources.Load<TextAsset>("CT/stomach");if(asset==null)throw new InvalidOperationException("Missing CT stomach");Mesh stomach=null;
        try
        {
            using(var reader=new BinaryReader(new MemoryStream(asset.bytes)))
            {
                int nv=reader.ReadInt32(),ni=reader.ReadInt32();if(nv<=0||ni<=0||ni%3!=0||asset.bytes.Length!=8L+nv*12L+ni*4L)throw new InvalidOperationException("Invalid CT dimensions");
                var vertices=new Vector3[nv];for(int i=0;i<nv;i++)vertices[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());var indices=new int[ni];for(int i=0;i<ni;i++)indices[i]=reader.ReadInt32();
                stomach=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};stomach.vertices=vertices;stomach.triangles=indices;stomach.RecalculateBounds();stomach.RecalculateNormals();
            }
            Measure("CT-stomach",stomach,true);
            var smooth=SurfaceFinish.Create(stomach,(int)F("finish.iterations","count"),F("finish.lambda","ratio"),F("finish.mu","ratio"),F("finish.maximum_displacement","m"));
            try{Measure("CT-stomach-smooth",smooth,true);}finally{UnityEngine.Object.DestroyImmediate(smooth);}
        }
        finally{if(stomach!=null)UnityEngine.Object.DestroyImmediate(stomach);}
        Debug.Log("DCL_SURFACE_VOLUME_AUDIT PASS cases=synthetic-spleen,CT-stomach finalAssets=false gpu=false clinical=false");
    }
    public static void AuditBowelComponentIntersections()
    {
        var profile=SurgeryProfile.Load();float F(string id,string unit)=>profile.Get(id,unit);var asset=Resources.Load<TextAsset>("CT/bowel");if(asset==null)throw new InvalidOperationException("Missing CT bowel");
        Mesh mesh=null,smooth=null;GameObject host=null;
        try
        {
            using(var reader=new BinaryReader(new MemoryStream(asset.bytes)))
            {
                int nv=reader.ReadInt32(),ni=reader.ReadInt32();if(nv<=0||ni<=0||ni%3!=0||asset.bytes.Length!=8L+nv*12L+ni*4L)throw new InvalidOperationException("Invalid CT dimensions");
                var vertices=new Vector3[nv];for(int i=0;i<nv;i++)vertices[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());var indices=new int[ni];for(int i=0;i<ni;i++)indices[i]=reader.ReadInt32();mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.vertices=vertices;mesh.triangles=indices;mesh.RecalculateBounds();mesh.RecalculateNormals();
            }
            smooth=SurfaceFinish.Create(mesh,(int)F("finish.iterations","count"),F("finish.lambda","ratio"),F("finish.mu","ratio"),F("finish.maximum_displacement","m"));host=new GameObject("Bowel component intersection diagnostic");var filter=host.AddComponent<MeshFilter>();float limit=F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio");
            foreach(var source in new[]{smooth})
            {
                string surface=source==mesh?"original":"smooth";filter.sharedMesh=source;var rest=source.vertices;var indices2=source.triangles;var components=new VolumeTopology(rest,indices2).FaceComponents;int count=components.Max()+1;
                var reference=new SignedMeshDistance(rest,indices2,.000001f);Func<int,int,bool> different=(a,b)=>a<b&&components[a]!=components[b];
                (HashSet<long> ids,HashSet<long> unknownIds,bool truncated) Scan(string label,Vector3[] points)
                {
                    reference.RefitValidatedVerticesParallel(points,3);var ids=new HashSet<long>();var unknownIds=new HashSet<long>();var watch=System.Diagnostics.Stopwatch.StartNew();var result=reference.ProbeTrianglePairs(points,indices2,3000000,ids,different,unknownIds);watch.Stop();
                    Debug.Log("DCL_BOWEL_COMPONENT_PAIRS surface="+surface+" state="+label+" components="+count+" pairs="+result.pairs+" unknown="+result.unknown+" candidates="+result.candidates+" truncated="+result.truncated+" scanMs="+watch.Elapsed.TotalMilliseconds.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" epsilonM=0.000001 intersectionOrTouch=true containmentUnchecked=true temporalUnchecked=true gpu=false");return(ids,unknownIds,result.truncated);
                }
                var baseline=Scan("rest",rest);
                foreach(var direction in new[]{Vector3.forward,Vector3.back,Vector3.left,Vector3.right})foreach(bool corrected in new[]{false,true})
                {
                    Need(filter.sharedMesh==source,"Bowel source was not restored");
                    using(var motion=new TissueOrganMotion(filter,F("spleen.motion.compliance","ratio"),F("spleen.motion.inverse_mass","ratio"),F("spleen.motion.damping","ratio"),(int)F("spleen.motion.iterations","count"),limit,Time.fixedDeltaTime,null,true,corrected))
                    {
                        motion.Grab(rest[0],direction*limit);for(int step=0;step<8;step++)motion.Step(Time.fixedDeltaTime,Vector3.zero);var held=filter.sharedMesh.vertices;Need(motion.MaximumOffset>0,"No bowel deformation");string label="direction="+direction.ToString("R")+" correction="+corrected;var changed=Scan(label,held);
                        if(!baseline.truncated&&!changed.truncated){int unknownAdded=0,unknownRemoved=0;foreach(var pair in changed.unknownIds)if(!baseline.unknownIds.Contains(pair))unknownAdded++;foreach(var pair in baseline.unknownIds)if(!changed.unknownIds.Contains(pair))unknownRemoved++;Debug.Log("DCL_BOWEL_UNKNOWN_PAIR_CHANGE surface="+surface+" "+label+" baseline="+baseline.unknownIds.Count+" current="+changed.unknownIds.Count+" added="+unknownAdded+" removed="+unknownRemoved+" unknownIsNotSafe=true");}
                        if(!baseline.truncated&&!changed.truncated&&baseline.unknownIds.Count==0&&changed.unknownIds.Count==0){int added=0,removed=0;foreach(var pair in changed.ids)if(!baseline.ids.Contains(pair))added++;foreach(var pair in baseline.ids)if(!changed.ids.Contains(pair))removed++;
                            Debug.Log("DCL_BOWEL_COMPONENT_PAIR_CHANGE surface="+surface+" "+label+" addedIds="+added+" removedIds="+removed+" pairChangesDoNotProveWorse=true containmentUnchecked=true temporalUnchecked=true actualInput=false clinical=false");}
                    }
                }
            }
            Debug.Log("DCL_BOWEL_COMPONENT_PAIR_AUDIT DONE surfaces=1 smoothOnly=true directions=4 modes=2 staticFramesOnly=true actualInput=false gpu=false clinical=false");
        }
        finally{if(host!=null)UnityEngine.Object.DestroyImmediate(host);if(smooth!=null)UnityEngine.Object.DestroyImmediate(smooth);if(mesh!=null)UnityEngine.Object.DestroyImmediate(mesh);}
    }
    public static void AuditBowelComponents()
    {
        var profile=SurgeryProfile.Load();float F(string id,string unit)=>profile.Get(id,unit);var asset=Resources.Load<TextAsset>("CT/bowel");if(asset==null)throw new InvalidOperationException("Missing CT bowel");Mesh mesh=null;GameObject host=null;
        try
        {
            using(var reader=new BinaryReader(new MemoryStream(asset.bytes)))
            {
                int nv=reader.ReadInt32(),ni=reader.ReadInt32();if(nv<=0||ni<=0||ni%3!=0||asset.bytes.Length!=8L+nv*12L+ni*4L)throw new InvalidOperationException("Invalid CT dimensions");
                var vertices=new Vector3[nv];for(int i=0;i<nv;i++)vertices[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());var indices=new int[ni];for(int i=0;i<ni;i++)indices[i]=reader.ReadInt32();
                mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.vertices=vertices;mesh.triangles=indices;mesh.RecalculateBounds();mesh.RecalculateNormals();
            }
            host=new GameObject("Bowel component diagnostic");var filter=host.AddComponent<MeshFilter>();filter.sharedMesh=mesh;var rest=mesh.vertices;var topology=new VolumeTopology(rest,mesh.triangles);var frame=host.transform.localToWorldMatrix;var baseline=topology.SignedVolumes(rest,frame);int largest=0;for(int i=1;i<baseline.Length;i++)if(Math.Abs(baseline[i])>Math.Abs(baseline[largest]))largest=i;
            float limit=F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio");
            foreach(var corrected in new[]{false,true})
            {
                Need(filter.sharedMesh==mesh,"Previous bowel proxy did not restore its source");
                using(var motion=new TissueOrganMotion(filter,F("spleen.motion.compliance","ratio"),F("spleen.motion.inverse_mass","ratio"),F("spleen.motion.damping","ratio"),(int)F("spleen.motion.iterations","count"),limit,Time.fixedDeltaTime,null,true,corrected))
                {
                var anchor=rest[0];motion.Grab(anchor,Vector3.forward*limit);motion.Step(Time.fixedDeltaTime,Vector3.zero);var held=filter.sharedMesh.vertices;
                float contact=Vector3.Distance(motion.DeformPoint(anchor),held[0]);var heldVolumes=topology.SignedVolumes(held,frame);var heldDisplacement=topology.MaxDisplacements(rest,held,frame);
                var samples=new double[20];var solverTimes=new double[samples.Length];var vertexTimes=new double[samples.Length];var faceTimes=new double[samples.Length];var uploadTimes=new double[samples.Length];int sampleIndex=0;var previousProfile=TissueOrganMotion.StepProfile;
                try
                {
                    TissueOrganMotion.StepProfile=(solver,vertex,face,upload)=>{double ms=1000.0/System.Diagnostics.Stopwatch.Frequency;solverTimes[sampleIndex]=solver*ms;vertexTimes[sampleIndex]=vertex*ms;faceTimes[sampleIndex]=face*ms;uploadTimes[sampleIndex]=upload*ms;sampleIndex++;};
                    for(int i=0;i<samples.Length;i++){var watch=System.Diagnostics.Stopwatch.StartNew();motion.Step(Time.fixedDeltaTime,Vector3.zero);watch.Stop();samples[i]=watch.Elapsed.TotalMilliseconds;}
                }
                finally{TissueOrganMotion.StepProfile=previousProfile;}
                Array.Sort(samples);Array.Sort(solverTimes);Array.Sort(vertexTimes);Array.Sort(faceTimes);Array.Sort(uploadTimes);
                float continuedContact=Vector3.Distance(motion.DeformPoint(anchor),filter.sharedMesh.vertices[0]);Need(float.IsFinite(continuedContact)&&continuedContact<=F("needle.float_tolerance","m")&&motion.MaximumOffset<=limit+F("needle.float_tolerance","m"),"Continued bowel contact or displacement guard failed");
                motion.Release();for(int i=0;i<100;i++)motion.Step(Time.fixedDeltaTime,Vector3.zero);var released=filter.sharedMesh.vertices;var releasedVolumes=topology.SignedVolumes(released,frame);var releasedDisplacement=topology.MaxDisplacements(rest,released,frame);var culture=System.Globalization.CultureInfo.InvariantCulture;
                Need(float.IsFinite(contact)&&contact<=F("needle.float_tolerance","m")&&heldDisplacement.Max()<=limit+F("needle.float_tolerance","m"),"Bowel proxy contact or displacement guard failed");
                for(int i=0;i<baseline.Length;i++)Debug.Log("DCL_BOWEL_COMPONENT_AUDIT correction="+corrected+" component="+i+" largest="+(i==largest)+" restSignedM3="+baseline[i].ToString("R",culture)+" heldSignedRatio="+(heldVolumes[i]/baseline[i]).ToString("R",culture)+" releasedSignedRatio="+(releasedVolumes[i]/baseline[i]).ToString("R",culture)+" heldMaxM="+heldDisplacement[i].ToString("R",culture)+" releasedMaxM="+releasedDisplacement[i].ToString("R",culture));
                Debug.Log("DCL_BOWEL_COMPONENT_CONTACT correction="+corrected+" errorM="+contact.ToString("R",culture)+" continuedErrorM="+continuedContact.ToString("R",culture)+" medianMs="+samples[samples.Length/2].ToString("F3",culture)+" maxMs="+samples[samples.Length-1].ToString("F3",culture)+" editorOnly=true");
                Debug.Log("DCL_BOWEL_STEP_PROFILE correction="+corrected+" solverMedianMs="+solverTimes[solverTimes.Length/2].ToString("F3",culture)+" vertexMedianMs="+vertexTimes[vertexTimes.Length/2].ToString("F3",culture)+" faceMedianMs="+faceTimes[faceTimes.Length/2].ToString("F3",culture)+" uploadMedianMs="+uploadTimes[uploadTimes.Length/2].ToString("F3",culture)+" instrumented=true editorOnly=true");
                }
            }
            Need(filter.sharedMesh==mesh,"Bowel source mesh not restored after disposal");
            Debug.Log("DCL_BOWEL_COMPONENT_AUDIT PASS components="+baseline.Length+" restoredAfterDispose=true intersectionsChecked=false physicalInput=false clinical=false");
        }
        finally{if(host!=null)UnityEngine.Object.DestroyImmediate(host);if(mesh!=null)UnityEngine.Object.DestroyImmediate(mesh);}
    }
    public static void BenchmarkCt()=>BenchmarkCtCore(false);
    public static void BenchmarkCtCorrection()=>BenchmarkCtCore(true);
    static void BenchmarkCtCore(bool compareCorrection)
    {
        Check();
        var profile=SurgeryProfile.Load();float F(string id,string unit)=>profile.Get(id,unit);
        foreach(var name in compareCorrection?new[]{"stomach"}:new[]{"stomach","bowel"})
        {
            var asset=Resources.Load<TextAsset>("CT/"+name);if(asset==null)throw new InvalidOperationException("Missing CT "+name);
            Mesh mesh=null;GameObject obj=null;
            try
            {
                using(var reader=new BinaryReader(new MemoryStream(asset.bytes)))
                {
                    int nv=reader.ReadInt32(),ni=reader.ReadInt32();if(nv<=0||ni<=0||ni%3!=0||asset.bytes.Length!=8L+nv*12L+ni*4L)throw new InvalidOperationException("Invalid CT dimensions");
                    var vertices=new Vector3[nv];for(int i=0;i<nv;i++)vertices[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    var indices=new int[ni];for(int i=0;i<ni;i++)indices[i]=reader.ReadInt32();
                    mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.vertices=vertices;mesh.triangles=indices;mesh.RecalculateBounds();mesh.RecalculateNormals();
                }
                obj=new GameObject("CT motion CPU diagnostic "+name);var filter=obj.AddComponent<MeshFilter>();filter.sharedMesh=mesh;
                foreach(var corrected in compareCorrection?new[]{false,true}:new[]{false})using(var motion=new TissueOrganMotion(filter,F("spleen.motion.compliance","ratio"),F("spleen.motion.inverse_mass","ratio"),F("spleen.motion.damping","ratio"),(int)F("spleen.motion.iterations","count"),F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"),Time.fixedDeltaTime,null,true,corrected))
                {
                    motion.Grab(mesh.bounds.center,(compareCorrection?Vector3.forward:Vector3.right)*F("spleen.scale.y","m")*F("spleen.motion.max_fraction","ratio"));motion.Step(Time.fixedDeltaTime,Physics.gravity);
                    var samples=new double[20];for(int i=0;i<samples.Length;i++){var watch=System.Diagnostics.Stopwatch.StartNew();motion.Step(Time.fixedDeltaTime,Physics.gravity);watch.Stop();samples[i]=watch.Elapsed.TotalMilliseconds;}
                    Array.Sort(samples);var audit=motion.MeshAudit();Need(audit.finite&&audit.maximum>0,"CT motion diagnostic did not deform "+name);
                    using(var hash=SHA256.Create())Debug.Log("DCL_CT_ORGAN_CPU region="+name+" correction="+corrected+" sha256="+BitConverter.ToString(hash.ComputeHash(asset.bytes)).Replace("-","").ToLowerInvariant()+" vertices="+mesh.vertexCount+" triangles="+mesh.triangles.Length/3+" samples="+samples.Length+" medianMs="+samples[samples.Length/2].ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" maxMs="+samples[samples.Length-1].ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+" editorOnly=true performanceAcceptance=false");
                }
            }
            finally{if(obj!=null)UnityEngine.Object.DestroyImmediate(obj);if(mesh!=null)UnityEngine.Object.DestroyImmediate(mesh);}
        }
    }
    static void CheckWoundBoundaryResampler()
    {
        var left=new[]{new Vector3(-1,0,0),new Vector3(-0.5f,0,1),new Vector3(-1,0,2)};var right=new[]{new Vector3(2,0,0.5f),new Vector3(1,0,1.5f),new Vector3(2,0,2.5f)};
        var leftBefore=(Vector3[])left.Clone();var rightBefore=(Vector3[])right.Clone();
        Need(WoundBoundaryResampler.TryPrepare(left,right,4,out var range,out var edges)&&range==new Vector2(0.5f,2)&&edges.Length==4,"Valid asymmetric boundary failed");
        Need(edges[0]==new Vector2(-0.75f,2)&&edges[1]==new Vector2(-0.5f,1.5f)&&edges[3]==new Vector2(-1,1.5f),"Common-range interpolation mismatch");
        Need(WoundBoundaryResampler.TryPrepare(left,right,4,out _,out _,out _,out var uncovered)&&uncovered==new Vector2(0.5f,0.5f),"Boundary outside common range was not reported");
        var simpleRight=new[]{new Vector3(1,0,0),new Vector3(1,0,2)};Need(WoundBoundaryResampler.TryPrepare(left,simpleRight,2,out _,out _,out float error,out var noGap)&&Mathf.Abs(error-0.5f)<0.000001f&&noGap==Vector2.zero,"Interpolation error or coverage was not reported");
        var coarse=new[]{left[0],left[2]};Need(WoundBoundaryResampler.TryDeviation(left,coarse,out float wallError,out var wallGap)&&Mathf.Abs(wallError-0.5f)<0.000001f&&wallGap==Vector2.zero,"Wall segment interior error was not reported");
        var truncated=new[]{left[1],left[2]};Need(WoundBoundaryResampler.TryDeviation(left,truncated,out _,out var missing)&&missing.x==1&&missing.y==0,"Wall segment uncovered range was not reported");
        var knotRight=new[]{new Vector3(1,0,0),new Vector3(1,0,0.8f),new Vector3(1,0,2)};
        Need(WoundBoundaryResampler.TryPrepareKnots(left,knotRight,out var knotRange,out var knots)&&knotRange==new Vector2(0,2)&&knots[1]==new Color(-0.5f,1,1,0.8f),"Nonuniform wound knots do not preserve both original curves");
        Need(WoundBoundaryResampler.TrySampleKnots(knots,0.5f,out var knotSample)&&Mathf.Approximately(knotSample.x,-0.75f)&&Mathf.Approximately(knotSample.y,1),"Nonuniform wound sample lost an edge");
        Need(WoundBoundaryResampler.TryEmulateKnotShader(knots,0.5f,out var shaderSample)&&shaderSample==knotSample,"Shader knot search disagrees with reference");
        Need(!WoundBoundaryResampler.TrySampleKnots(knots,-0.01f,out _),"Out-of-range wound sample accepted");
        var knotTexture=new Texture2D(1,knots.Length,TextureFormat.RGBAFloat,false,true){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
        try{knotTexture.SetPixels(knots);knotTexture.Apply(false);Need(WoundBoundaryResampler.TrySampleKnotTexture(knotTexture,0.5f,out var actualKnot)&&actualKnot==knotSample,"Knot texture sample differs from prepared curves");Need(!WoundBoundaryResampler.TrySampleKnotTexture(knotTexture,-0.01f,out _),"Out-of-range knot texture sample accepted");}finally{UnityEngine.Object.DestroyImmediate(knotTexture);}
        Need(!WoundBoundaryResampler.TryPrepareKnots(left,right,out _,out var uncoveredKnots)&&uncoveredKnots==null,"Incomplete nonuniform wound range accepted");
        Need(left.SequenceEqual(leftBefore)&&right.SequenceEqual(rightBefore),"Boundary preparation changed input");
        var crossing=new[]{new Vector3(-1,0,0),new Vector3(2,0,1),new Vector3(-1,0,2)};var fixedRight=new[]{new Vector3(1,0,0),new Vector3(1,0,2)};
        Need(!WoundBoundaryResampler.TryPrepare(crossing,fixedRight,2,out _,out var crossingOutput)&&crossingOutput==null,"Between-sample crossing accepted");
        var nonfinite=(Vector3[])left.Clone();nonfinite[1].y=float.NaN;Need(!WoundBoundaryResampler.TryPrepare(nonfinite,right,4,out _,out var bad)&&bad==null,"Nonfinite boundary accepted");
        var nonmonotonic=(Vector3[])left.Clone();nonmonotonic[1].z=nonmonotonic[0].z;Need(!WoundBoundaryResampler.TryPrepare(nonmonotonic,right,4,out _,out _),"Nonmonotonic boundary accepted");
        var separate=new[]{new Vector3(1,0,3),new Vector3(1,0,4)};Need(!WoundBoundaryResampler.TryPrepare(left,separate,4,out _,out _),"Nonoverlapping boundary accepted");
        var texture=new Texture2D(1,3,TextureFormat.RGBAFloat,false,true){filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};try{texture.SetPixels(new[]{new Color(0,0,0,1),new Color(0.5f,0,0,1),Color.red});texture.Apply(false);var before=texture.GetPixels();if(WoundBoundaryResampler.TryPrepare(crossing,fixedRight,3,out _,out var output)){texture.SetPixels(Array.ConvertAll(output,p=>new Color(p.x,p.y,0,1)));texture.Apply(false);}Need(texture.GetPixels().SequenceEqual(before),"Rejected boundary changed texture");foreach(float t in new[]{0f,0.25f,0.5f,0.75f,1f})Need(Mathf.Approximately(texture.GetPixelBilinear(0.5f,t*(texture.height-1)/texture.height).r,t),"CPU boundary samples disagree with shader texel-centre interpolation");}finally{UnityEngine.Object.DestroyImmediate(texture);}
        Debug.Log("DCL_WOUND_RESAMPLER_SELF_TEST PASS commonRange=true asymmetric=true crossingAtKnots=true invalid=true textureUntouched=true synthetic=true");
    }
    static void CheckSharedSkinProjection()
    {
        var profile=SurgeryProfile.Load();float radius=profile.Get("needle.influence_x","m"),y=profile.Get("cut.anatomy_y","m")+radius,limit=profile.Get("needle.max_displacement","m");
        var a=new GameObject("Shared projection skin");var b=new GameObject("Fresh projection skin");var first=a.AddComponent<MeshFilter>();var second=b.AddComponent<MeshFilter>();var meshA=new Mesh();var meshB=new Mesh();
        var vertices=new[]{new Vector3(-radius/2,y,-radius/2),new Vector3(radius/2,y,-radius/2),new Vector3(0,y,radius/2)};
        meshA.vertices=vertices;meshA.triangles=new[]{0,1,2};meshA.RecalculateNormals();first.sharedMesh=meshA;meshB.vertices=vertices;meshB.triangles=new[]{0,1,2};meshB.RecalculateNormals();second.sharedMesh=meshB;
        try
        {
            var projection=new SurfaceProjection(profile.Get("projection.bin_size","m"));projection.Add(first);
            using(var shared=new SutureSkinBridge(new[]{first},profile,0,2,projection))using(var fresh=new SutureSkinBridge(new[]{second},profile,0,2))
            {
                var start=new Vector3(0,y,0);
                for(int round=0;round<2;round++)
                {
                    Need(shared.BeginPull(start,0.02f)&&fresh.BeginPull(start,0.02f),"Shared or fresh projection did not bind");
                    shared.MovePull(start+Vector3.up*limit/10);fresh.MovePull(start+Vector3.up*limit/10);
                    shared.StepPull(0.02f);fresh.StepPull(0.02f);shared.Apply(Array.Empty<SutureSkinBridge.Driver>());fresh.Apply(Array.Empty<SutureSkinBridge.Driver>());projection.Refresh(first);
                    var aa=first.sharedMesh.vertices;var bb=second.sharedMesh.vertices;for(int i=0;i<aa.Length;i++)Need(Vector3.Distance(aa[i],bb[i])<limit/1000,"Shared and fresh projection selected different skin behavior");
                    shared.ReleasePull();fresh.ReleasePull();shared.StepPull(0.02f);fresh.StepPull(0.02f);shared.Apply(Array.Empty<SutureSkinBridge.Driver>());fresh.Apply(Array.Empty<SutureSkinBridge.Driver>());projection.Refresh(first);
                }
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);UnityEngine.Object.DestroyImmediate(meshA);UnityEngine.Object.DestroyImmediate(meshB);}
    }
    static void CheckCrossPartRegrab()
    {
        var profile=SurgeryProfile.Load();float radius=profile.Get("needle.influence_x","m"),size=radius/5,y=profile.Get("cut.anatomy_y","m")+radius,limit=profile.Get("needle.max_displacement","m");
        var a=new GameObject("First skin part");var b=new GameObject("Second skin part");var first=a.AddComponent<MeshFilter>();var second=b.AddComponent<MeshFilter>();b.transform.localScale=new Vector3(1,2,1);var meshA=new Mesh();var meshB=new Mesh();
        meshA.vertices=new[]{new Vector3(-2*size,y,-size),new Vector3(-size,y,-size),new Vector3(-size,y,size)};meshA.triangles=new[]{0,1,2};meshA.RecalculateNormals();first.sharedMesh=meshA;
        meshB.vertices=new[]{new Vector3(size,y,-size),new Vector3(2*size,y,-size),new Vector3(size,y,size)};meshB.triangles=new[]{0,1,2};meshB.RecalculateNormals();second.sharedMesh=meshB;
        try
        {
            var projection=new SurfaceProjection(profile.Get("projection.bin_size","m"));projection.Add(first);projection.Add(second);
            using(var skin=new SutureSkinBridge(new[]{first,second},profile,0,2,projection))
            {
                var start=new Vector3(-size*1.25f,y,0);var next=new Vector3(size*1.25f,y*2,0);var attachment=skin.Bind(start.x,start.z);
                var dirtyProperty=typeof(SutureSkinBridge).GetProperty("ProjectionDirty",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                var clearMethod=typeof(SutureSkinBridge).GetMethod("ProjectionRefreshed",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                Need(dirtyProperty!=null&&clearMethod!=null,"Projection update audit unavailable");
                void RefreshProjection()
                {
                    var dirty=((IEnumerable<MeshFilter>)dirtyProperty.GetValue(skin)).ToArray();foreach(var filter in dirty)projection.Refresh(filter);
                    clearMethod.Invoke(skin,null);Need(!((IEnumerable<MeshFilter>)dirtyProperty.GetValue(skin)).Any(),"Projection pending list did not clear");
                    var fresh=new SurfaceProjection(profile.Get("projection.bin_size","m"));fresh.Add(first);fresh.Add(second);
                    foreach(var p in new[]{start,next}){bool found=projection.TryHit(p.x,p.z,out var actual),expected=fresh.TryHit(p.x,p.z,out var reference);Need(found==expected&&(!found||actual.Filter==reference.Filter&&Vector3.Distance(actual.Point,reference.Point)<limit/1000),"Selective cross-part projection differs from full rebuild");}
                }
                var drivers=new[]{new SutureSkinBridge.Driver("cross-part-stitch",attachment,attachment,Vector3.down*limit/20,Vector3.zero,profile.Get("needle.influence_z","m"),1,true)};
                skin.Apply(drivers);RefreshProjection();var initialA=first.sharedMesh.vertices;var initialB=second.sharedMesh.vertices;
                Vector3 Contact(SurfaceProjection.Hit hit){var vertices=hit.Filter.sharedMesh.vertices;var indices=hit.Filter.sharedMesh.triangles;int t=hit.TriangleIndex*3;var w=hit.Barycentric;return hit.Filter.transform.TransformPoint(vertices[indices[t]]*w.x+vertices[indices[t+1]]*w.y+vertices[indices[t+2]]*w.z);}
                Need(projection.TryHit(start.x,start.z,out var firstHit),"First contact fixture missing");
                Need(skin.BeginPull(start,0.02f),"First part pull did not bind");skin.MovePull(start+Vector3.up*limit/10);skin.StepPull(0.02f);skin.Apply(drivers);RefreshProjection();
                Need(Vector3.Distance(skin.PullContact,Contact(firstHit))<limit/1000,"First pull contact detached from uploaded triangle");
                skin.ReleasePull();skin.StepPull(0.02f);skin.Apply(drivers);RefreshProjection();var beforeA=first.sharedMesh.vertices;var beforeB=second.sharedMesh.vertices;
                Need(Vector3.Distance(beforeA[0],initialA[0])>0,"First part did not deform");
                Need(projection.TryHit(next.x,next.z,out var secondHit)&&secondHit.Filter==second,"Second contact fixture missing");
                Need(skin.BeginPull(next,0.02f),"Second part re-grab did not bind");skin.StepPull(0.02f);skin.Apply(drivers);RefreshProjection();
                var afterA=first.sharedMesh.vertices;var afterB=second.sharedMesh.vertices;
                for(int i=0;i<beforeA.Length;i++)Need(Vector3.Distance(beforeA[i],afterA[i])<limit/1000,"Cross-part re-grab snapped first part");
                for(int i=0;i<beforeB.Length;i++)Need(Vector3.Distance(beforeB[i],afterB[i])<limit/1000,"Cross-part re-grab snapped second part");
                skin.MovePull(next+Vector3.up*limit/10);skin.StepPull(0.02f);skin.Apply(drivers);RefreshProjection();
                Need(Vector3.Distance(second.sharedMesh.vertices[0],initialB[0])>0,"Second part did not deform");
                Need(Vector3.Distance(skin.PullContact,Contact(secondHit))<limit/1000,"Re-grab contact detached from uploaded triangle");
                var acceptedA=first.sharedMesh.vertices;var acceptedB=second.sharedMesh.vertices;bool invalid=false;
                try{skin.StepPull(float.NaN);}catch(ArgumentException){invalid=true;}
                Need(invalid&&first.sharedMesh.vertices.SequenceEqual(acceptedA)&&second.sharedMesh.vertices.SequenceEqual(acceptedB),"Invalid step changed accepted skin meshes");
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryTissueMotionCapture")>=0)
                {
                    float expectedA=0,expectedB=0;var movedA=first.sharedMesh.vertices;var movedB=second.sharedMesh.vertices;
                    for(int i=0;i<movedA.Length;i++)expectedA=Mathf.Max(expectedA,a.transform.TransformVector(movedA[i]-initialA[i]).magnitude);
                    for(int i=0;i<movedB.Length;i++)expectedB=Mathf.Max(expectedB,b.transform.TransformVector(movedB[i]-initialB[i]).magnitude);
                    var overall=skin.PullAllMeshAudit();var current=skin.PullMeshAudit();
                    Need(overall.finite&&Mathf.Abs(overall.maximum-Mathf.Max(expectedA,expectedB))<limit/10000,"Cross-part audit missed a world-space deformation");
                    Need(current.finite&&Mathf.Abs(current.maximum-expectedB)<limit/10000,"Re-grab audit did not use world-space displacement");
                }
                skin.ReleasePull();skin.StepPull(0.02f);skin.Apply(drivers);RefreshProjection();beforeA=first.sharedMesh.vertices;beforeB=second.sharedMesh.vertices;
                Need(skin.BeginPull(skin.Position(attachment),0.02f),"Returning to first part did not bind");skin.StepPull(0.02f);skin.Apply(drivers);RefreshProjection();
                afterA=first.sharedMesh.vertices;afterB=second.sharedMesh.vertices;
                for(int i=0;i<beforeA.Length;i++)Need(Vector3.Distance(beforeA[i],afterA[i])<limit/1000,"Repeated re-grab snapped first part");
                for(int i=0;i<beforeB.Length;i++)Need(Vector3.Distance(beforeB[i],afterB[i])<limit/1000,"Repeated re-grab snapped second part");
                skin.ReleasePull();for(int i=0;i<400&&skin.HasPull;i++)skin.StepPull(0.02f);skin.Apply(drivers);RefreshProjection();
                Need(!skin.HasPull,"Cross-part pull did not finish recovering");
                bool noContact=false;try{var unused=skin.PullContact;}catch(InvalidOperationException){noContact=true;}Need(noContact,"Released contact remained active");
                afterA=first.sharedMesh.vertices;afterB=second.sharedMesh.vertices;
                for(int i=0;i<initialA.Length;i++)Need(Vector3.Distance(afterA[i],initialA[i])<limit/1000,"First part did not recover");
                for(int i=0;i<initialB.Length;i++)Need(Vector3.Distance(afterB[i],initialB[i])<limit/1000,"Second part did not recover");
                if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryTissueMotionCapture")>=0)Need(skin.PullAllMeshAudit().maximum<limit/1000,"Whole-session audit did not recover");
            }
            Need(first.sharedMesh==meshA&&second.sharedMesh==meshB,"Cross-part sources not restored");
        }
        finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);UnityEngine.Object.DestroyImmediate(meshA);UnityEngine.Object.DestroyImmediate(meshB);}
    }
    static void CheckFaceGuardCache()
    {
        var profile=SurgeryProfile.Load();float size=profile.Get("needle.max_displacement","m")/4, y=profile.Get("cut.anatomy_y","m")+profile.Get("needle.influence_x","m");
        var obj=new GameObject("Skin inverted face fixture");var filter=obj.AddComponent<MeshFilter>();var mesh=new Mesh();
        mesh.vertices=new[]{new Vector3(-size,y,0),new Vector3(size,y,0),new Vector3(0,y,size)};mesh.triangles=new[]{0,1,2};mesh.RecalculateNormals();filter.sharedMesh=mesh;
        try
        {
            using(var bridge=new SutureSkinBridge(new[]{filter},profile,0,2))
            {
                var before=filter.sharedMesh.vertices;var offsets=new[]{Vector3.zero,Vector3.zero,Vector3.back*(size*2)};
                bool rejected=false;try{bridge.Apply(Array.Empty<SutureSkinBridge.Driver>(),new Dictionary<MeshFilter,Vector3[]>{{filter,offsets}});}catch(InvalidOperationException){rejected=true;}
                Need(rejected&&filter.sharedMesh.vertices.SequenceEqual(before),"Inverted skin face was not rejected atomically");
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);UnityEngine.Object.DestroyImmediate(mesh);}
    }
    static void CheckPullTransform()
    {
        var obj=new GameObject("Skin pull transform fixture");
        try
        {
            obj.transform.position=new Vector3(2,-3,4);obj.transform.rotation=Quaternion.Euler(23,47,11);obj.transform.localScale=new Vector3(0.7f,1.3f,2.1f);
            var matrix=obj.transform.worldToLocalMatrix;
            foreach(var offset in new[]{Vector3.zero,new Vector3(0.01f,-0.03f,0.02f),new Vector3(-2,3,1)})
                Need(Vector3.Distance(matrix.MultiplyVector(offset),obj.transform.InverseTransformVector(offset))<0.00001f,"Cached pull transform disagrees with Unity transform");
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);}
    }
    static void CheckProjectionRefresh()
    {
        var obj=new GameObject("Projection refresh fixture");var filter=obj.AddComponent<MeshFilter>();var mesh=new Mesh();
        var stationary=new[]{new Vector3(0,0.3f,0),new Vector3(0.8f,0.3f,0),new Vector3(0,0.3f,0.8f)};
        mesh.vertices=new[]{new Vector3(0,0,0),new Vector3(0.8f,0,0),new Vector3(0,0,0.8f)}.Concat(stationary).ToArray();mesh.triangles=new[]{0,1,2,3,4,5};filter.sharedMesh=mesh;
        try
        {
            var projection=new SurfaceProjection(0.5f);projection.Add(filter);
            foreach(var vertices in new[]{
                new[]{new Vector3(0,0.2f,0),new Vector3(0.8f,0.2f,0),new Vector3(0,0.2f,0.8f)},
                new[]{new Vector3(-1,0.4f,0),new Vector3(-0.2f,0.4f,0),new Vector3(-1,0.4f,0.8f)},
                new[]{new Vector3(-1,0.4f,0),new Vector3(-0.5f,0.4f,0),new Vector3(-0.2f,0.4f,0)},
                new[]{new Vector3(-1,0.6f,0),new Vector3(-0.2f,0.6f,0),new Vector3(-1,0.6f,0.8f)}})
            {
                mesh.vertices=vertices.Concat(stationary).ToArray();projection.Refresh(filter);var fresh=new SurfaceProjection(0.5f);fresh.Add(filter);
                for(int x=-12;x<=10;x++)for(int z=-2;z<=10;z++)
                {
                    float px=x*0.1f,pz=z*0.1f;bool actual=projection.TryHit(px,pz,out var hit),expected=fresh.TryHit(px,pz,out var reference);
                    Need(actual==expected&&(!actual||(hit.Filter==reference.Filter&&hit.TriangleIndex==reference.TriangleIndex&&Vector3.Distance(hit.Point,reference.Point)<0.00001f)),"Refreshed projection differs from a fresh build");
                }
            }
            obj.transform.position=new Vector3(0.4f,0.2f,-0.3f);obj.transform.rotation=Quaternion.Euler(12,27,5);obj.transform.localScale=new Vector3(1.2f,0.7f,1.6f);projection.Refresh(filter);
            var current=mesh.vertices;var a=obj.transform.TransformPoint(current[3]);var b=obj.transform.TransformPoint(current[4]);var c=obj.transform.TransformPoint(current[5]);var centre=(a+b+c)/3;
            Need(projection.TryHit(centre.x,centre.z,out var transformed)&&Mathf.Abs(transformed.Point.y-centre.y)<0.00001f,"Projection cache differs from directly transformed triangle");
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);UnityEngine.Object.DestroyImmediate(mesh);}
    }
    static void CheckProjectionBinCleanup()
    {
        var first=new GameObject("Projection moving fixture");var second=new GameObject("Projection stationary fixture");var mesh=new Mesh();
        try
        {
            mesh.vertices=new[]{new Vector3(0,0,0),new Vector3(.008f,0,0),new Vector3(0,0,.008f)};mesh.triangles=new[]{0,1,2};var moving=first.AddComponent<MeshFilter>();moving.sharedMesh=mesh;var stationary=second.AddComponent<MeshFilter>();stationary.sharedMesh=mesh;second.transform.position=new Vector3(0,.1f,0);
            var projection=new SurfaceProjection(.01f);projection.Add(moving);projection.Add(stationary);var bins=(System.Collections.IDictionary)typeof(SurfaceProjection).GetField("bins",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(projection);int initial=bins.Count;
            for(int i=1;i<=40;i++)
            {
                first.transform.position=new Vector3(i*.1f,0,0);projection.Refresh(moving);
                Need(projection.TryHit(.002f,.002f,out var kept)&&kept.Filter==stationary,"Moving one surface removed a shared stationary bucket");
                Need(projection.TryHit(i*.1f+.002f,.002f,out var moved)&&moved.Filter==moving,"Moving projection missed its current surface");
                Need(bins.Count==initial+1,"Empty projection bins accumulated during repeated movement");
            }
            first.transform.position=Vector3.zero;projection.Refresh(moving);Need(bins.Count==initial&&projection.TryHit(.002f,.002f,out var highest)&&highest.Filter==stationary,"Projection did not restore shared bucket");
            Debug.Log("DCL_PROJECTION_BIN_CLEANUP PASS moving=40 sharedBucket=true memoryBounded=true synthetic=true GPU=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(first);UnityEngine.Object.DestroyImmediate(second);UnityEngine.Object.DestroyImmediate(mesh);}
    }
    static void CheckProjectionStableTie()
    {
        var first=new GameObject("Projection first fixture");var second=new GameObject("Projection second fixture");var mesh=new Mesh();
        try
        {
            mesh.vertices=new[]{new Vector3(0,0,0),new Vector3(.008f,0,0),new Vector3(0,0,.008f)};mesh.triangles=new[]{0,1,2};var a=first.AddComponent<MeshFilter>();var b=second.AddComponent<MeshFilter>();a.sharedMesh=mesh;b.sharedMesh=mesh;
            var projection=new SurfaceProjection(.01f);projection.Add(a);projection.Add(b);Need(projection.TryHit(.002f,.002f,out var initial)&&initial.Filter==a,"Projection did not select first equal-height surface");
            first.transform.position=Vector3.right*.1f;projection.Refresh(a);Need(projection.TryHit(.002f,.002f,out var away)&&away.Filter==b,"Projection lost the remaining surface");
            first.transform.position=Vector3.zero;projection.Refresh(a);Need(projection.TryHit(.002f,.002f,out var returned)&&returned.Filter==a,"Equal-height selection changed after refresh");
            second.transform.position=Vector3.up*.001f;projection.Refresh(b);Need(projection.TryHit(.002f,.002f,out var higher)&&higher.Filter==b,"Registration order overrode a higher surface");
            second.transform.position=Vector3.zero;projection.Refresh(b);Need(projection.TryHit(.002f,.002f,out var tied)&&tied.Filter==a,"Equal-height selection changed after height transition");
            Debug.Log("DCL_PROJECTION_STABLE_TIE PASS moved=true heightPriority=true return=true synthetic=true GPU=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(first);UnityEngine.Object.DestroyImmediate(second);UnityEngine.Object.DestroyImmediate(mesh);}
    }
    static void CheckSpleenMotion()
    {
        var p=SurgeryProfile.Load();float F(string id,string unit)=>p.Get(id,unit);
        var dimensions=p.Vector("spleen.scale","m");
        var original=SpleenCapsule.Create(p);
        var obj=new GameObject("Synthetic splenic capsule deformation fixture");var filter=obj.AddComponent<MeshFilter>();filter.sharedMesh=original;var rest=original.vertices;
        try
        {
            using(var organ=new TissueOrganMotion(filter,0.1f,1,0.85f,4,dimensions.y/4,0.02f))
            {
                organ.Suspend();for(int i=0;i<50;i++)organ.Step(0.02f,Vector3.down);
                Need(!filter.sharedMesh.vertices.SequenceEqual(rest),"Original synthetic spleen did not deform");
                Need(Vector3.Distance(filter.sharedMesh.vertices[0]-rest[0],organ.OffsetAt(rest[0].z))<0.00001f,"Spleen attachment did not follow its surface");
                float held=organ.MaximumOffset;organ.Release();for(int i=0;i<400;i++)organ.Step(0.02f,Vector3.down);
                Need(organ.MaximumOffset<held,"Released synthetic spleen did not relax");organ.Reset();
                Need(filter.sharedMesh.vertices.SequenceEqual(rest),"Synthetic spleen reset failed");
                organ.BeginSupportedRelaxation();organ.Step(0.02f,Vector3.zero,true);Need(organ.MaximumOffset==0,"Supported zero-gravity fixture deformed");
                for(int i=0;i<50;i++)organ.Step(0.02f,Vector3.down,true);
                Need(organ.MaximumOffset>0&&organ.MaximumOffset<=dimensions.y/4+0.00001f,"Supported gravity did not create bounded deformation");
                var settled=filter.sharedMesh.vertices;organ.FreezeSupported();Need(!organ.Active&&filter.sharedMesh.vertices.SequenceEqual(settled),"Freezing supported response changed its shape");organ.Reset();Need(filter.sharedMesh.vertices.SequenceEqual(rest),"Supported response did not reset");
            }
            Need(filter.sharedMesh==original,"Synthetic spleen original mesh was not restored");
            foreach(var direction in new[]{Vector3.forward,Vector3.back})using(var corrected=new TissueOrganMotion(filter,0.1f,1,0.85f,4,dimensions.y/4,0.02f,null,false,true))
            {
                corrected.Grab(rest[0],direction*dimensions.y/4);corrected.Step(0.02f,Vector3.zero);var surface=filter.sharedMesh.vertices;var normals=filter.sharedMesh.normals;
                Need(normals.Length==surface.Length&&normals.All(n=>float.IsFinite(n.x)&&float.IsFinite(n.y)&&float.IsFinite(n.z)&&n.sqrMagnitude>0),"Corrected spleen normals invalid");
                for(int i=0;i<surface.Length;i++)Need(Vector3.Distance(surface[i],corrected.DeformPoint(rest[i]))<0.00001f,"Corrected spleen contact diverged from uploaded surface");
                Need(corrected.MaximumOffset<=dimensions.y/4+0.00001f,"Corrected spleen exceeded displacement bound");
                corrected.Release();corrected.Step(0.02f,Vector3.zero);var before=corrected.DeformPoint(rest[0]);corrected.Grab(rest[0],Vector3.zero);corrected.Step(0.02f,Vector3.zero);
                Need(Vector3.Distance(before,corrected.DeformPoint(rest[0]))<0.00001f,"Corrected spleen regrab snapped");
                corrected.Release();for(int i=0;i<100;i++)corrected.Step(0.02f,Vector3.zero);Need(corrected.MaximumOffset<dimensions.y/4,"Corrected spleen did not recover");
            }
            Debug.Log("DCL_SPLEEN_VOLUME_RUNTIME_SELF_TEST PASS both-directions=true uploaded-contact=true regrab=true normals=true bounded=true gpu=false clinical=false");
            float Sag(float dt,int steps)
            {
                using(var organ=new TissueOrganMotion(filter,0.1f,1,0.85f,4,dimensions.y/4,0.02f))
                {organ.BeginSupportedRelaxation();for(int i=0;i<steps;i++)organ.Step(dt,Vector3.down,true);return organ.MaximumOffset;}
            }
            float nominalSag=Sag(0.02f,50),halfSag=Sag(0.01f,100);
            Need(float.IsFinite(nominalSag)&&float.IsFinite(halfSag)&&nominalSag>0&&halfSag>0,"Spleen timestep comparison failed");
            Debug.Log("DCL_SPLEEN_TIMESTEP_AUDIT nominal="+nominalSag.ToString("R")+" half="+halfSag.ToString("R")+" measuredMaterial=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);UnityEngine.Object.DestroyImmediate(original);}
    }
    static void CheckOrganMotion()
    {
        var obj=GameObject.CreatePrimitive(PrimitiveType.Sphere);var filter=obj.GetComponent<MeshFilter>();var original=filter.sharedMesh;var baseline=original.vertices;
        try
        {
            using(var organ=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f))
            {
                organ.Grab(new Vector3(0,0,original.bounds.min.z),Vector3.right*0.05f);organ.Step(0.02f,Vector3.zero);
                var originalNormals=original.normals;var actualNormals=filter.sharedMesh.normals;var aOffset=organ.OffsetAt(original.bounds.min.z);var bOffset=organ.OffsetAt(original.bounds.center.z);var cOffset=organ.OffsetAt(original.bounds.max.z);
                for(int i=0;i<baseline.Length;i++)
                {
                    float t=Mathf.InverseLerp(original.bounds.min.z,original.bounds.max.z,baseline[i].z),u=t<=0.5f?t*2:t*2-1;
                    var start=t<=0.5f?aOffset:bOffset;var finish=t<=0.5f?bOffset:cOffset;var derivative=(finish-start)*(12*u*(1-u)/(original.bounds.max.z-original.bounds.min.z));var n=originalNormals[i];
                    var expected=new Vector3(n.x,n.y,(n.z-n.x*derivative.x-n.y*derivative.y)/(1+derivative.z)).normalized;
                    Need(Vector3.Distance(expected,actualNormals[i])<0.00001f,"Transported normal differs from displacement derivative");
                }
                float middle=original.bounds.center.z,near=(original.bounds.max.z-original.bounds.min.z)/1000;
                Need(Vector3.Distance(organ.OffsetAt(middle-near),organ.OffsetAt(middle))<0.00001f&&Vector3.Distance(organ.OffsetAt(middle+near),organ.OffsetAt(middle))<0.00001f,"Organ interpolation kinked at midpoint");
                Need(organ.MaximumOffset>0&&organ.MeshAudit().finite&&organ.MeshAudit().maximum>0,"Grab did not deform mesh");organ.Release();organ.Step(0.02f,Vector3.zero);
                var beforeRegrab=organ.OffsetAt(original.bounds.min.z);organ.Grab(new Vector3(0,0,original.bounds.min.z),Vector3.zero);organ.Step(0.02f,Vector3.zero);
                Need(Vector3.Distance(organ.OffsetAt(original.bounds.min.z),beforeRegrab)<0.00001f,"Regrab snapped spleen control back to rest");organ.Release();for(int i=0;i<400;i++)organ.Step(0.02f,Vector3.zero);
                Need(organ.MaximumOffset<0.05f,"Released grab did not relax");organ.Reset();
                organ.Suspend();for(int i=0;i<50;i++)organ.Step(0.02f,Vector3.down);
                var sagged=filter.sharedMesh.vertices;float max=0;for(int i=0;i<baseline.Length;i++){max=Mathf.Max(max,Vector3.Distance(baseline[i],sagged[i]));Need(Vector3.Distance(sagged[i]-baseline[i],organ.OffsetAt(baseline[i].z))<0.00001f,"Organ vertex disagrees with attachment interpolation");}
                Need(max>0&&max<=0.1f+0.00001f,"Suspended organ did not sag within its bound");
                organ.Release();for(int i=0;i<400;i++)organ.Step(0.02f,Vector3.down);
                var released=filter.sharedMesh.vertices;float residual=0;for(int i=0;i<baseline.Length;i++)residual=Mathf.Max(residual,Vector3.Distance(baseline[i],released[i]));
                Need(residual<max,"Released organ did not relax");organ.Reset();Need(filter.sharedMesh.vertices.SequenceEqual(baseline),"Organ reset did not restore original geometry");
            }
            Need(filter.sharedMesh==original,"Organ original mesh was not restored");
            using(var guarded=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f))
            {
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;var property=typeof(TissueOrganMotion).GetProperty("CandidateValidator",flags);var blocked=typeof(TissueOrganMotion).GetProperty("ContactBlocked",flags);bool allow=true;
                property.SetValue(guarded,new Func<Vector3[],bool>(candidate=>allow));var anchor=new Vector3(0,0,original.bounds.min.z);guarded.Grab(anchor,Vector3.right*0.02f);guarded.Step(0.02f,Vector3.zero);
                var safe=filter.sharedMesh.vertices;var safeOffset=guarded.OffsetAt(anchor.z);allow=false;guarded.Grab(anchor,Vector3.right*0.05f);guarded.Step(0.02f,Vector3.zero);
                Need((bool)blocked.GetValue(guarded)&&filter.sharedMesh.vertices.SequenceEqual(safe)&&guarded.OffsetAt(anchor.z)==safeOffset&&guarded.Suspended,"Rejected contact changed the last safe surface or controls");
                allow=true;guarded.Grab(anchor,Vector3.right*0.01f);guarded.Step(0.02f,Vector3.zero);Need(!(bool)blocked.GetValue(guarded)&&guarded.OffsetAt(anchor.z).x<safeOffset.x,"Contact retry did not move away from the block");
                allow=false;guarded.ReleaseAfterStep();guarded.Step(0.02f,Vector3.zero);Need((bool)blocked.GetValue(guarded)&&!guarded.Suspended,"Blocked quick release stayed grabbed");
                property.SetValue(guarded,new Func<Vector3[],bool>(candidate=>throw new InvalidOperationException("Unknown contact")));bool failed=false;try{guarded.Step(0.02f,Vector3.zero);}catch(InvalidOperationException){failed=true;}
                Need(failed&&filter.sharedMesh.vertices.SequenceEqual(baseline)&&!guarded.Active,"Unknown contact did not fail and restore the surface");
            }
            Need(filter.sharedMesh==original,"Guarded organ did not restore source mesh");
            var serialVertices=new System.Collections.Generic.List<Vector3[]>();var serialNormals=new System.Collections.Generic.List<Vector3[]>();var serialMaximum=new System.Collections.Generic.List<float>();
            for(int run=0;run<2;run++)using(var comparison=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f,null,true))
            {
                if(run==1){typeof(TissueOrganMotion).GetProperty("CandidateCorrection",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(comparison,new Func<Vector3[],Vector3>(_=>Vector3.zero));typeof(TissueOrganMotion).GetProperty("CandidateCorrectionAttempts",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(comparison,12);}
                if(run==1)typeof(TissueOrganMotion).GetProperty("CandidateParallelChunks",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(comparison,8);
                foreach(var movement in new[]{new Vector3(0.03f,0.01f,0),new Vector3(0.2f,-0.05f,0.03f)})
                {
                    comparison.Grab(new Vector3(0,0,original.bounds.min.z),movement);comparison.Step(0.02f,Vector3.zero);var vertices=filter.sharedMesh.vertices;var normals=filter.sharedMesh.normals;
                    if(run==0){serialVertices.Add(vertices);serialNormals.Add(normals);serialMaximum.Add(comparison.MaximumOffset);}
                    else{int i=movement.x<0.1f?0:1;Need(vertices.SequenceEqual(serialVertices[i])&&normals.SequenceEqual(serialNormals[i])&&comparison.MaximumOffset==serialMaximum[i],"Parallel organ deformation differs from serial");}
                }
            }
            Need(filter.sharedMesh==original,"Comparison organ did not restore source mesh");
            using(var projected=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f,null,true))
            {
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;typeof(TissueOrganMotion).GetProperty("CandidateValidator",flags).SetValue(projected,new Func<Vector3[],bool>(v=>{Debug.Log("DCL_CONSTRAINT_CANDIDATE "+(v[0]-baseline[0]).ToString("R"));return v[0].x<=baseline[0].x+0.020001f;}));
                typeof(TissueOrganMotion).GetProperty("CandidateCorrection",flags).SetValue(projected,new Func<Vector3[],Vector3>(v=>Vector3.left*(v[0].x-baseline[0].x-0.02f)));typeof(TissueOrganMotion).GetProperty("CandidateCorrectionAttempts",flags).SetValue(projected,12);
                typeof(TissueOrganMotion).GetProperty("CandidateParallelChunks",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(projected,8);
                projected.Grab(new Vector3(0,0,original.bounds.min.z),new Vector3(0.05f,0.01f,0));projected.Step(0.02f,Vector3.zero);var moved=filter.sharedMesh.vertices;
                Debug.Log("DCL_SYNTHETIC_CONSTRAINT_PROBE movement="+(moved[0]-baseline[0]).ToString("R")+" maximum="+projected.MaximumOffset.ToString("R"));Need(moved[0].x<=baseline[0].x+0.020001f&&moved[0].y>baseline[0].y&&projected.MaximumOffset>0,"Projected contact lost tangential movement or exceeded constraint");
            }
            Need(filter.sharedMesh==original,"Projected organ did not restore source mesh");
            var replacement=UnityEngine.Object.Instantiate(original);
            using(var replaced=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f)){filter.sharedMesh=replacement;}
            Need(filter.sharedMesh==replacement,"Disposing organ motion overwrote a replacement surface");filter.sharedMesh=original;UnityEngine.Object.DestroyImmediate(replacement);
            using(var centreMotion=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f,null,true))
            {
                for(int i=0;i<=8;i++)
                {
                    centreMotion.Reset();float z=Mathf.Lerp(original.bounds.min.z,original.bounds.max.z,i/8f);var requested=Vector3.right*0.025f;
                    centreMotion.Grab(new Vector3(0,0,z),requested);centreMotion.Step(0.02f,Vector3.zero);
                    Need(Vector3.Distance(centreMotion.OffsetAt(z),requested)<0.00001f,"Interpolated organ grab did not follow its requested position");
                    var moved=filter.sharedMesh.vertices;for(int vertex=0;vertex<moved.Length;vertex++)Need(Vector3.Distance(moved[vertex]-baseline[vertex],centreMotion.OffsetAt(baseline[vertex].z))<0.00001f,"Cached organ interpolation differs from attachment");
                    Need(Mathf.Abs(centreMotion.MeshAudit().maximum-centreMotion.MaximumOffset)<0.00001f,"Maximum organ displacement disagrees with mesh readback");
                }
                centreMotion.Reset();float quarter=Mathf.Lerp(original.bounds.min.z,original.bounds.max.z,0.25f);
                centreMotion.Grab(new Vector3(0,0,quarter),Vector3.right*0.04f);centreMotion.Step(0.02f,Vector3.zero);centreMotion.Release();centreMotion.Step(0.02f,Vector3.zero);
                var beforeRegrab=centreMotion.OffsetAt(quarter);centreMotion.Grab(new Vector3(0,0,quarter),Vector3.zero);centreMotion.Step(0.02f,Vector3.zero);
                Need(Vector3.Distance(centreMotion.OffsetAt(quarter),beforeRegrab)<0.00001f,"Regrab snapped interpolated organ controls back to rest");
                centreMotion.Reset();float middle=original.bounds.center.z;centreMotion.Grab(new Vector3(0,0,middle),Vector3.right*0.05f);centreMotion.Step(0.02f,Vector3.zero);
                float held=centreMotion.OffsetAt(middle).magnitude;Need(held>0,"Centre contact did not deform organ midpoint");
                float near=(original.bounds.max.z-original.bounds.min.z)/1000;
                Need(Vector3.Distance(centreMotion.OffsetAt(middle-near),centreMotion.OffsetAt(middle))<0.00001f&&Vector3.Distance(centreMotion.OffsetAt(middle+near),centreMotion.OffsetAt(middle))<0.00001f,"Centre-controlled interpolation kinked at midpoint");
                centreMotion.Release();for(int i=0;i<400;i++)centreMotion.Step(0.02f,Vector3.zero);
                Need(centreMotion.OffsetAt(middle).magnitude<held,"Centre contact did not relax");
                centreMotion.Reset();centreMotion.Grab(new Vector3(0,0,middle),Vector3.forward*0.04f);centreMotion.Step(0.02f,Vector3.zero);centreMotion.Release();
                for(int i=0;i<100;i++)centreMotion.Step(0.02f,Vector3.zero);
                Need(centreMotion.MaximumOffset<0.0004f,"Longitudinal grab did not recover with axial supports");
            }
            Need(filter.sharedMesh==original,"Centre motion did not restore source mesh");
            obj.transform.localScale=new Vector3(2,0.5f,3);obj.transform.rotation=Quaternion.Euler(0,35,0);
            using(var scaled=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f,null,true))
            {
                var requested=obj.transform.InverseTransformVector(Vector3.right*0.3f);scaled.Grab(original.bounds.center,requested);scaled.Step(0.02f,Vector3.zero);
                var audit=scaled.MeshAudit();Need(audit.finite&&audit.maximum>0&&audit.maximum<=0.10001f&&Mathf.Abs(audit.maximum-scaled.MaximumOffset)<0.00001f,"Scaled organ exceeded world-metre displacement bound");
                scaled.Release();for(int i=0;i<400;i++)scaled.Step(0.02f,Vector3.zero);Need(scaled.MeshAudit().maximum<audit.maximum,"Scaled organ did not relax");
            }
            Need(filter.sharedMesh==original,"Scaled motion did not restore source mesh");
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);}
    }
    static void CheckOrganResetNormals()
    {
        var obj=new GameObject("Organ normal restoration fixture");var filter=obj.AddComponent<MeshFilter>();var mesh=new Mesh();
        mesh.vertices=new[]{Vector3.zero,Vector3.right,Vector3.forward};mesh.triangles=new[]{0,1,2};var authored=new[]{Vector3.right,Vector3.right,Vector3.right};mesh.normals=authored;filter.sharedMesh=mesh;
        try
        {
            using(var organ=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f))
            {organ.Grab(Vector3.zero,Vector3.up*0.01f);organ.Step(0.02f,Vector3.zero);organ.Reset();Need(filter.sharedMesh.normals.SequenceEqual(authored),"Organ reset did not restore authored normals");}
            mesh.normals=Array.Empty<Vector3>();
            using(var organ=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f))
            {organ.Reset();Need(filter.sharedMesh.normals.Length==mesh.vertexCount,"Missing source normals did not use geometric fallback");}
            var replacement=UnityEngine.Object.Instantiate(mesh);var replacementVertices=replacement.vertices;
            try
            {
                using(var organ=new TissueOrganMotion(filter,0.1f,1,0.85f,4,0.1f,0.02f))
                {
                    var owned=filter.sharedMesh;var ownedBefore=owned.vertices;filter.sharedMesh=replacement;bool grabRejected=false,stepRejected=false;
                    try{organ.Grab(Vector3.zero,Vector3.up*0.01f);}catch(InvalidOperationException){grabRejected=true;}
                    try{organ.Step(0.02f,Vector3.zero);}catch(InvalidOperationException){stepRejected=true;}
                    Need(grabRejected&&stepRejected&&filter.sharedMesh==replacement&&replacement.vertices.SequenceEqual(replacementVertices)&&owned.vertices.SequenceEqual(ownedBefore),"Replaced organ mesh was accepted or mutated");
                }
                Need(filter.sharedMesh==replacement,"Organ disposal overwrote replacement mesh");
            }
            finally{filter.sharedMesh=mesh;UnityEngine.Object.DestroyImmediate(replacement);}
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);UnityEngine.Object.DestroyImmediate(mesh);}
    }
    static void CheckSharedSkinPull()
    {
        var profile=SurgeryProfile.Load();float radius=profile.Get("needle.influence_x","m"),floor=profile.Get("cut.anatomy_y","m"),limit=profile.Get("needle.max_displacement","m");
        var a=new GameObject("Shared skin a");var b=new GameObject("Shared skin b");var ma=new Mesh();var mb=new Mesh();
        var vertices=new[]{new Vector3(-radius/2,floor+radius,-radius/2),new Vector3(radius/2,floor+radius,-radius/2),new Vector3(radius/2,floor+radius,radius/2),new Vector3(-radius/2,floor+radius,radius/2)};
        ma.vertices=vertices;mb.vertices=vertices;ma.triangles=new[]{0,1,2};mb.triangles=new[]{0,2,3};ma.RecalculateNormals();mb.RecalculateNormals();var fa=a.AddComponent<MeshFilter>();var fb=b.AddComponent<MeshFilter>();fa.sharedMesh=ma;fb.sharedMesh=mb;
        try
        {
            using(var skin=new SutureSkinBridge(new[]{fa,fb},profile,0,2))
            {
                var start=new Vector3(radius/4,floor+radius,-radius/4);Need(skin.BeginPull(start,0.02f),"Shared skin pull bind failed");skin.MovePull(start+Vector3.up*limit/10);skin.StepPull(0.02f);skin.Apply(Array.Empty<SutureSkinBridge.Driver>());
                var va=fa.sharedMesh.vertices;var vb=fb.sharedMesh.vertices;Need((Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCompliantGrab")>=0?Enumerable.Range(0,va.Length).Any(i=>va[i].y>vertices[i].y):va[0].y>vertices[0].y)&&va[0].Equals(vb[0])&&va[2].Equals(vb[2]),"Shared skin seam split during pull");
                skin.ReleasePull();skin.StepPull(0.02f);skin.Apply(Array.Empty<SutureSkinBridge.Driver>());var before=fa.sharedMesh.vertices;
                Need(skin.BeginPull(start,0.02f),"Shared skin regrab failed");skin.StepPull(0.02f);skin.Apply(Array.Empty<SutureSkinBridge.Driver>());va=fa.sharedMesh.vertices;vb=fb.sharedMesh.vertices;
                Need(Vector3.Distance(before[0],va[0])<limit/1000&&va[0].Equals(vb[0])&&va[2].Equals(vb[2]),"Shared skin seam split on regrab");
                skin.ReleasePull();for(int i=0;i<400&&skin.HasPull;i++)skin.StepPull(0.02f);skin.Apply(Array.Empty<SutureSkinBridge.Driver>());va=fa.sharedMesh.vertices;vb=fb.sharedMesh.vertices;
                Need(!skin.HasPull&&va[0].Equals(vertices[0])&&vb[0].Equals(vertices[0]),"Shared skin did not recover");
                var anchor=skin.Bind(0,0);var stitch=new SutureSkinBridge.Driver("shared",anchor,anchor,Vector3.up*limit/10,Vector3.zero,radius,1,false);
                var restBefore=fa.sharedMesh.vertices;int previewRevision=skin.AcceptedRevision;Vector3 previewPoint=default;
                skin.Apply(new[]{stitch},null,candidate=>previewPoint=skin.CandidatePosition(anchor,candidate),false);
                Need(skin.AcceptedRevision==previewRevision&&fa.sharedMesh.vertices.SequenceEqual(restBefore),"Preview uploaded a temporary skin mesh");
                skin.Apply(new[]{stitch});va=fa.sharedMesh.vertices;vb=fb.sharedMesh.vertices;
                Need(previewPoint==skin.Position(anchor)&&va[0].Equals(vb[0])&&va[2].Equals(vb[2]),"Preview mismatch or shared skin seam split under suture");var sutured=(Vector3[])va.Clone();
                var beforeSecond=(Vector3[])vb.Clone();int revision=skin.AcceptedRevision;bool rejected=false,candidateMatches=false;
                try{skin.Apply(new[]{stitch},null,candidate=>{candidateMatches=skin.CandidatePosition(anchor,candidate)==skin.Position(anchor);throw new InvalidOperationException("test rejection");});}catch(InvalidOperationException){rejected=true;}
                Need(candidateMatches&&rejected&&skin.AcceptedRevision==revision&&fa.sharedMesh.vertices.SequenceEqual(sutured)&&fb.sharedMesh.vertices.SequenceEqual(beforeSecond),"Rejected boundary preflight mutated skin or supplied wrong attachment");
                var normalsA=fa.sharedMesh.normals;var normalsB=fb.sharedMesh.normals;var boundsA=fa.sharedMesh.bounds;var boundsB=fb.sharedMesh.bounds;var dirty=new HashSet<MeshFilter>(skin.ProjectionDirty);
                var changed=new SutureSkinBridge.Driver("shared",anchor,anchor,Vector3.up*limit/20,Vector3.zero,radius,1,false);
                foreach(int fault in new[]{0,1,2,3})
                {
                    bool failed=false;skin.UploadFailureForTest=i=>{if(i==fault)throw new InvalidOperationException("injected upload failure");};
                    try{skin.Apply(new[]{changed});}catch(InvalidOperationException e){failed=e.Message=="injected upload failure";}finally{skin.UploadFailureForTest=null;}
                    Need(failed&&skin.AcceptedRevision==revision&&fa.sharedMesh.vertices.SequenceEqual(sutured)&&fb.sharedMesh.vertices.SequenceEqual(beforeSecond)&&fa.sharedMesh.normals.SequenceEqual(normalsA)&&fb.sharedMesh.normals.SequenceEqual(normalsB)&&fa.sharedMesh.bounds.Equals(boundsA)&&fb.sharedMesh.bounds.Equals(boundsB)&&dirty.SetEquals(skin.ProjectionDirty),"Failed upload did not restore both skin meshes and metadata");
                }
                var suturedAnchor=skin.Position(anchor);Need(skin.BeginPull(suturedAnchor,0.02f),"Sutured shared skin pull bind failed");skin.MovePull(suturedAnchor+Vector3.up*limit/20);skin.StepPull(0.02f);skin.Apply(new[]{stitch});va=fa.sharedMesh.vertices;vb=fb.sharedMesh.vertices;
                Need(va[0].y>sutured[0].y&&va[0].Equals(vb[0])&&va[2].Equals(vb[2]),"Sutured shared skin seam split under pull");
                skin.ReleasePull();for(int i=0;i<400&&skin.HasPull;i++)skin.StepPull(0.02f);skin.Apply(new[]{stitch});va=fa.sharedMesh.vertices;vb=fb.sharedMesh.vertices;
                Need(!skin.HasPull&&va[0].Equals(sutured[0])&&va[0].Equals(vb[0]),"Sutured shared skin did not recover");
                Need(skin.BeginPull(suturedAnchor,0.02f),"Shared skin transform fixture bind failed");var beforeTransform=fa.sharedMesh.vertices;
                a.transform.position=b.transform.position=Vector3.right*radius;bool stepRejected=false,applyRejected=false;
                try{skin.StepPull(0.02f);}catch(InvalidOperationException){stepRejected=true;}
                try{skin.Apply(new[]{stitch});}catch(InvalidOperationException){applyRejected=true;}
                Need(stepRejected&&applyRejected&&fa.sharedMesh.vertices.SequenceEqual(beforeTransform),"Changed shared transforms mutated skin");
                a.transform.position=b.transform.position=Vector3.zero;skin.ResetPull();skin.Apply(new[]{stitch});
                Need(skin.BeginPull(suturedAnchor,0.02f),"Shared skin ownership fixture bind failed");var owned=fb.sharedMesh;fb.sharedMesh=mb;stepRejected=applyRejected=false;
                try{skin.StepPull(0.02f);}catch(InvalidOperationException){stepRejected=true;}
                try{skin.Apply(new[]{stitch});}catch(InvalidOperationException){applyRejected=true;}
                Need(stepRejected&&applyRejected&&!skin.BeginPull(suturedAnchor,0.02f)&&fb.sharedMesh==mb&&fa.sharedMesh.vertices.SequenceEqual(beforeTransform),"Replaced skin mesh was mutated or accepted");
                fb.sharedMesh=owned;skin.ResetPull();skin.Apply(new[]{stitch});
                Debug.Log("DCL_SHARED_SKIN_PULL_SELF_TEST PASS splitMesh=true pull=true regrab=true recovery=true suture=true combined=true transformGuard=true ownershipGuard=true preflightAtomic=true uploadRollback=true");
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);UnityEngine.Object.DestroyImmediate(ma);UnityEngine.Object.DestroyImmediate(mb);}
    }
    static void CheckSkinComposition()
    {
        var profile=SurgeryProfile.Load();float radius=profile.Get("needle.influence_x","m"),floor=profile.Get("cut.anatomy_y","m"),limit=profile.Get("needle.max_displacement","m");
        var obj=new GameObject("Skin motion single writer fixture");var filter=obj.AddComponent<MeshFilter>();var mesh=new Mesh();
        mesh.vertices=new[]{new Vector3(-radius/2,floor+radius,-radius/2),new Vector3(radius/2,floor+radius,-radius/2),new Vector3(0,floor+radius,radius/2)};mesh.triangles=new[]{0,1,2};mesh.RecalculateNormals();filter.sharedMesh=mesh;
        try
        {
            using(var skin=new SutureSkinBridge(new[]{filter},profile,0,2))
            {
                var rest=(Vector3[])filter.sharedMesh.vertices.Clone();var solver=new TissueMotion(rest,new[]{1f,1f,1f},Array.Empty<TissueMotion.Edge>());
                for(int i=0;i<rest.Length;i++)solver.Grab(i,rest[i]+Vector3.up*limit/10);
                solver.Step(0.02f,1,Vector3.zero,1);var current=Enumerable.Range(0,rest.Length).Select(solver.Position).ToArray();
                var embedded=new TissueMotionEmbedding(3,new[]{new TissueMotionEmbedding.Binding(0,1,2,Vector3.right),new TissueMotionEmbedding.Binding(0,1,2,Vector3.up),new TissueMotionEmbedding.Binding(0,1,2,Vector3.forward)});
                var offsets=embedded.Offsets(rest,current);
                var motion=new Dictionary<MeshFilter,Vector3[]>{{filter,offsets}};
                var attachment=skin.Bind(0,0);var stitch=new SutureSkinBridge.Driver("fixture",attachment,attachment,Vector3.down*limit/20,Vector3.zero,profile.Get("needle.influence_z","m"),1,false);
                skin.Apply(new[]{stitch});var sutured=(Vector3[])filter.sharedMesh.vertices.Clone();
                skin.Apply(new[]{stitch},motion);
                var combined=(Vector3[])filter.sharedMesh.vertices.Clone();
                Need(Vector3.Distance(combined[0],sutured[0]+offsets[0])<limit/1000,"Motion did not compose with existing suture");
                skin.Apply(Array.Empty<SutureSkinBridge.Driver>(),motion);
                Need(Vector3.Distance(filter.sharedMesh.vertices[0],rest[0]+offsets[0])<limit/1000,"Skin motion was not uploaded by the existing writer");
                var accepted=(Vector3[])filter.sharedMesh.vertices.Clone();offsets[0]=new Vector3(float.NaN,0,0);bool rejected=false;
                try{skin.Apply(Array.Empty<SutureSkinBridge.Driver>(),motion);}catch(ArgumentException){rejected=true;}
                Need(rejected&&filter.sharedMesh.vertices.SequenceEqual(accepted),"Invalid motion mutated the mesh");
                var pull=new TissueSkinPull(rest,new Vector3(0,floor+radius,0),radius,radius,limit,1,0.0001f,0.85f,4,0.02f,1,5,1);
                pull.Grab(Vector3.up*limit/10);var pulled=pull.Step(0.02f);motion[filter]=pulled;skin.Apply(new[]{stitch},motion);
                Need(pulled[0].y>0&&filter.sharedMesh.vertices[0].y>sutured[0].y,"Skin pull did not compose with suture");
                pull.Release();Vector3[] relaxing=pulled;for(int i=0;i<400;i++)relaxing=pull.Step(0.02f);
                Need(relaxing[0].magnitude<pulled[0].magnitude,"Released skin did not move toward equilibrium");
                pull=new TissueSkinPull(rest,new Vector3(0,floor+radius,0),radius,radius,limit,1,0.0001f,0.85f,4,0.02f,1,5,1);var halfPull=new TissueSkinPull(rest,new Vector3(0,floor+radius,0),radius,radius,limit,1,0.0001f,0.85f,4,0.02f,1,5,1);
                pull.Grab(Vector3.up*limit/10);halfPull.Grab(Vector3.up*limit/10);pull.Step(0.02f);halfPull.Step(0.02f);pull.Release();halfPull.Release();
                Vector3[] nominal=null,subdivided=null;for(int i=0;i<50;i++){nominal=pull.Step(0.02f);subdivided=halfPull.Step(0.01f);subdivided=halfPull.Step(0.01f);}
                Need(nominal.All(v=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z))&&subdivided.All(v=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z)),"Skin timestep comparison was nonfinite");
                Debug.Log("DCL_SKIN_TIMESTEP_AUDIT nominal="+nominal[0].magnitude.ToString("R")+" half="+subdivided[0].magnitude.ToString("R")+" measuredMaterial=false");
                skin.Apply(new[]{stitch});Need(skin.BeginPull(new Vector3(0,floor+radius,0),0.02f),"Could not bind pull to skin");
                skin.MovePull(new Vector3(0,floor+radius+limit/10,0));skin.StepPull(0.02f);skin.Apply(new[]{stitch});
                var boundPullVertices=filter.sharedMesh.vertices;Need(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryCompliantGrab")>=0?Enumerable.Range(0,boundPullVertices.Length).Any(i=>boundPullVertices[i].y>sutured[i].y):boundPullVertices[0].y>sutured[0].y,"Bound pull did not deform skin over existing suture");
                var witness=skin.PullMeshAudit();if(Array.IndexOf(Environment.GetCommandLineArgs(),"-surgeryTissueMotionCapture")>=0)Need(witness.finite&&witness.maximum>0,"Skin witness missed the uploaded deformation");
                skin.MovePull(new Vector3(limit,floor+radius,limit));skin.StepPull(0.02f);skin.Apply(new[]{stitch});
                var stretched=filter.sharedMesh.vertices;var restFace=Vector3.Cross(rest[1]-rest[0],rest[2]-rest[0]);var stretchedFace=Vector3.Cross(stretched[1]-stretched[0],stretched[2]-stretched[0]);
                Need(Vector3.Dot(restFace,stretchedFace)>0,"Composed pull reversed a skin face");
                skin.ReleasePull();skin.StepPull(0.02f);skin.Apply(new[]{stitch});
                var beforeRegrab=filter.sharedMesh.vertices;var nextAnchor=skin.Position(attachment);
                Need(skin.BeginPull(nextAnchor,0.02f),"Could not re-grab relaxing skin");skin.StepPull(0.02f);skin.Apply(new[]{stitch});
                var afterRegrab=filter.sharedMesh.vertices;for(int i=0;i<beforeRegrab.Length;i++)Need(Vector3.Distance(beforeRegrab[i],afterRegrab[i])<limit/1000,"Re-grab snapped the previously deformed skin");
                skin.MovePull(nextAnchor+Vector3.up*limit/10);skin.StepPull(0.02f);skin.Apply(new[]{stitch});
                skin.ReleasePull();for(int i=0;i<400&&skin.HasPull;i++)skin.StepPull(0.02f);skin.Apply(new[]{stitch});
                Need(!skin.HasPull&&Vector3.Distance(filter.sharedMesh.vertices[0],sutured[0])<limit/1000,"Released re-grab did not restore sutured state");
                solver.Reset();current=Enumerable.Range(0,rest.Length).Select(solver.Position).ToArray();motion[filter]=embedded.Offsets(rest,current);
                skin.Apply(Array.Empty<SutureSkinBridge.Driver>(),motion);Need(filter.sharedMesh.vertices.SequenceEqual(rest),"Reset did not restore the skin mesh");
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(obj);UnityEngine.Object.DestroyImmediate(mesh);}
    }
}
