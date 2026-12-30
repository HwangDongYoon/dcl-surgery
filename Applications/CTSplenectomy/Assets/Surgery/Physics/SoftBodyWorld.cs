using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace DCL.SoftTissue
{
    // XPBD soft-tissue world: particles with distance, bending, per-body volume and shape-matching constraints, and a cavity SDF that keeps
    // every particle at least its own `thickness` (wall clearance) inside the peritoneal boundary. Fixed step, small substeps, deterministic Jacobi gathers (no atomics).
    // Engineering solver; material compliances come from SurgeryProfile.json, not from tissue calibration. clinicalValidation=false.
    public sealed class SoftBodyWorld : IDisposable
    {
        public struct Body { public int first,count,triFirst,triCount;public float restVolume,volumeCompliance,shapeStiffness,anchorStiffness; }   // anchor: ligament/mesentery tether toward the CT rest pose
        public NativeArray<float3> positions,previous,velocities,restLocal,restWorld;public NativeArray<float> inverseMass;
        public NativeArray<int2> edges;public NativeArray<float> edgeRest,edgeCompliance;   // stretch and bending edges share one constraint type
        public NativeArray<int3> triangles;public NativeArray<Body> bodies;
        public CavityField cavity;public OrganContact contact;public float maxTravel=float.PositiveInfinity;public NativeArray<float> thickness;public float3 gravity;public float damping;   // maxTravel: free-flight bound per substep (continuous safety, see Predict)
        NativeArray<float3> correction;NativeArray<int> correctionCount;NativeArray<float3> edgeDelta;NativeArray<int> vertexEdgeStart,vertexEdgeList;
        public int ParticleCount=>positions.Length;
        // Instrument grips: a gripped particle has inverse mass 0 and moves toward its target by at most maxTravel per substep, so the tool
        // obeys the same continuous bound as free flight.
        public readonly List<(int index,float3 target)> grips=new List<(int index,float3 target)>();
        public SoftBodyWorld(int particles,int edgeCount,int triangleCount,int bodyCount)
        {
            thickness=new NativeArray<float>(particles,Allocator.Persistent);positions=new NativeArray<float3>(particles,Allocator.Persistent);previous=new NativeArray<float3>(particles,Allocator.Persistent);velocities=new NativeArray<float3>(particles,Allocator.Persistent);
            restLocal=new NativeArray<float3>(particles,Allocator.Persistent);restWorld=new NativeArray<float3>(particles,Allocator.Persistent);inverseMass=new NativeArray<float>(particles,Allocator.Persistent);
            edges=new NativeArray<int2>(edgeCount,Allocator.Persistent);edgeRest=new NativeArray<float>(edgeCount,Allocator.Persistent);edgeCompliance=new NativeArray<float>(edgeCount,Allocator.Persistent);
            triangles=new NativeArray<int3>(triangleCount,Allocator.Persistent);bodies=new NativeArray<Body>(bodyCount,Allocator.Persistent);
            correction=new NativeArray<float3>(particles,Allocator.Persistent);correctionCount=new NativeArray<int>(particles,Allocator.Persistent);edgeDelta=new NativeArray<float3>(edgeCount*2,Allocator.Persistent);
        }
        // Call once after edges and bodies are filled: per-vertex incident edge lists for the deterministic gather, rest frames for shape matching.
        public void Finalise()
        {
            if(vertexEdgeStart.IsCreated){vertexEdgeStart.Dispose();vertexEdgeList.Dispose();}
            var counts=new int[positions.Length+1];foreach(var e in edges){counts[e.x+1]++;counts[e.y+1]++;}
            for(int i=0;i<positions.Length;i++)counts[i+1]+=counts[i];
            vertexEdgeStart=new NativeArray<int>(counts,Allocator.Persistent);var fill=(int[])counts.Clone();var list=new int[edges.Length*2];
            for(int e=0;e<edges.Length;e++){list[fill[edges[e].x]++]=e*2;list[fill[edges[e].y]++]=e*2+1;}
            vertexEdgeList=new NativeArray<int>(list,Allocator.Persistent);
            for(int b=0;b<bodies.Length;b++)
            {
                var body=bodies[b];var c=float3.zero;float m=0;for(int i=body.first;i<body.first+body.count;i++){float w=inverseMass[i]>0?1/inverseMass[i]:0;c+=positions[i]*w;m+=w;}c/=math.max(m,1e-12f);
                for(int i=body.first;i<body.first+body.count;i++)restLocal[i]=positions[i]-c;
                body.restVolume=Volume(positions,triangles,body);bodies[b]=body;
            }
            for(int i=0;i<positions.Length;i++){previous[i]=positions[i];restWorld[i]=positions[i];}
        }
        bool finalised;
        // Overlap-free start (ORGAN_COLLISION_DESIGN v3.1 step 2): with gravity and tethers off, contact and containment separate the proxies;
        // the separated pose then becomes the rest pose (shape frames, volumes and tether targets). Returns the steps used.
        public int Separate(int maxSteps,Func<int> penetrating)
        {
            var g=gravity;gravity=float3.zero;var anchors=new float[bodies.Length];for(int b=0;b<bodies.Length;b++){var body=bodies[b];anchors[b]=body.anchorStiffness;body.anchorStiffness=0;bodies[b]=body;}
            int steps=0;while(steps<maxSteps&&penetrating()>0){Step(1/60f,8);steps++;}
            gravity=g;for(int b=0;b<bodies.Length;b++){var body=bodies[b];body.anchorStiffness=anchors[b];bodies[b]=body;}
            for(int i=0;i<velocities.Length;i++)velocities[i]=float3.zero;Finalise();return steps;
        }
        public static float Volume(NativeArray<float3> p,NativeArray<int3> t,Body body){double v=0;for(int k=body.triFirst;k<body.triFirst+body.triCount;k++){var tri=t[k];v+=math.dot(p[tri.x],math.cross(p[tri.y],p[tri.z]));}return (float)(v/6);}
        // Accumulated wall time per phase: predict, edges, shape, containment, volume, contact, velocity (E7 profiling).
        public static readonly double[] PhaseMs=new double[7];
        // profilePhases: complete and time each phase (E7 checks). The exploration engine turns it off and uses ScheduleStep as one job chain.
        public bool profilePhases=true;
        public void Step(float dt,int substeps)=>ScheduleStep(dt,substeps,default).Complete();
        public JobHandle ScheduleStep(float dt,int substeps,JobHandle d)
        {
            float h=dt/substeps;
            var clock=System.Diagnostics.Stopwatch.StartNew();void Mark(int k){if(!profilePhases)return;d.Complete();PhaseMs[k]+=clock.Elapsed.TotalMilliseconds;clock.Restart();}
            var gripIndex=new NativeArray<int>(grips.Count,Allocator.TempJob);var gripTarget=new NativeArray<float3>(grips.Count,Allocator.TempJob);for(int g=0;g<grips.Count;g++){gripIndex[g]=grips[g].index;gripTarget[g]=grips[g].target;}
            for(int s=0;s<substeps;s++)
            {
                d=new Predict{positions=positions,previous=previous,velocities=velocities,inverseMass=inverseMass,gravity=gravity,h=h,maxTravel=maxTravel}.Schedule(positions.Length,256,d);
                d=new Grip{positions=positions,index=gripIndex,target=gripTarget,maxTravel=maxTravel}.Schedule(d);Mark(0);
                d=new EdgeSolve{positions=positions,inverseMass=inverseMass,edges=edges,rest=edgeRest,compliance=edgeCompliance,h=h,delta=edgeDelta}.Schedule(edges.Length,256,d);
                d=new EdgeGather{positions=positions,delta=edgeDelta,start=vertexEdgeStart,list=vertexEdgeList}.Schedule(positions.Length,256,d);Mark(1);
                for(int b=0;b<bodies.Length;b++)d=new ShapeMatch{positions=positions,inverseMass=inverseMass,restLocal=restLocal,restWorld=restWorld,body=bodies[b],support=-gravity*h*h}.Schedule(d);Mark(2);
                // Containment, then volume (so a body pressed on the wall keeps its volume by bulging along the wall), then organ contact
                // (after volume, which would otherwise push particles back into overlaps), then containment last because it is the hard limit.
                d=Contain(d);Mark(3);
                for(int b=0;b<bodies.Length;b++)d=new VolumeSolve{positions=positions,inverseMass=inverseMass,triangles=triangles,body=bodies[b],h=h,correction=correction}.Schedule(d);Mark(4);
                // Known limit: an organ pressed hard against the wall can be pushed slightly into its neighbour by the final hard containment;
                // alternating contact and containment 3x cut this only from 5 to 3 particles at 3x the cost, so one pass is kept.
                // A once-per-step grid with travel padding was tried (E7): the padded cells crowd and the query cost exceeds the rebuild saving.
                if(contact!=null)d=contact.Schedule(this,d,true,profilePhases);Mark(5);
                d=Contain(d);Mark(3);
                d=new Velocity{positions=positions,previous=previous,velocities=velocities,h=h,damping=damping}.Schedule(positions.Length,256,d);
                if(contact!=null)d=contact.ScheduleVelocity(this,d,h);Mark(6);
            }
            return JobHandle.CombineDependencies(gripIndex.Dispose(d),gripTarget.Dispose(d));
        }
        [BurstCompile(CompileSynchronously=true)] struct Grip:IJob
        {
            public NativeArray<float3> positions;[ReadOnly]public NativeArray<int> index;[ReadOnly]public NativeArray<float3> target;public float maxTravel;
            public void Execute(){for(int g=0;g<index.Length;g++){int i=index[g];var d=target[g]-positions[i];float l=math.length(d);positions[i]+=l>maxTravel?d*(maxTravel/l):d;}}
        }
        JobHandle Contain(JobHandle d)=>cavity.IsCreated?new ContainJob{positions=positions,inverseMass=inverseMass,cavity=cavity,thickness=thickness}.Schedule(positions.Length,256,d):d;
        [BurstCompile(CompileSynchronously=true)] struct Predict:IJobParallelFor
        {
            public NativeArray<float3> positions,previous,velocities;[ReadOnly]public NativeArray<float> inverseMass;public float3 gravity;public float h,maxTravel;
            // Conservative advancement: free flight is capped so two particles close by less than the contact thickness per substep, which the
            // discrete thickness pass then cannot miss (no tunnelling). The cap is a speed limit of maxTravel/h.
            public void Execute(int i){previous[i]=positions[i];if(inverseMass[i]==0)return;velocities[i]+=gravity*h;var step=velocities[i]*h;float l=math.length(step);if(l>maxTravel){step*=maxTravel/l;velocities[i]=step/h;}positions[i]+=step;}
        }
        // XPBD distance constraint evaluated Jacobi-style; each edge writes its two endpoint deltas, the gather sums them per vertex in fixed order.
        [BurstCompile(CompileSynchronously=true)] struct EdgeSolve:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> positions;[ReadOnly]public NativeArray<float> inverseMass,rest,compliance;[ReadOnly]public NativeArray<int2> edges;public float h;
            [NativeDisableParallelForRestriction]public NativeArray<float3> delta;
            public void Execute(int e)
            {
                var ij=edges[e];float wi=inverseMass[ij.x],wj=inverseMass[ij.y];var d=positions[ij.x]-positions[ij.y];float len=math.length(d);float w=wi+wj;
                if(w==0||len<1e-9f){delta[e*2]=delta[e*2+1]=float3.zero;return;}
                float alpha=compliance[e]/(h*h);float lambda=-(len-rest[e])/(w+alpha);var n=d/len;
                delta[e*2]=n*(lambda*wi);delta[e*2+1]=-n*(lambda*wj);
            }
        }
        [BurstCompile(CompileSynchronously=true)] struct EdgeGather:IJobParallelFor
        {
            public NativeArray<float3> positions;[ReadOnly]public NativeArray<float3> delta;[ReadOnly]public NativeArray<int> start,list;
            public void Execute(int i){int a=start[i],b=start[i+1];if(b==a)return;var sum=float3.zero;for(int k=a;k<b;k++)sum+=delta[list[k]];positions[i]+=sum/(b-a)*1.5f;} // 1.5: Jacobi over-relaxation within the stable range
        }
        // Shape matching (Müller 2005) toward the best rigid fit of the rest shape; stiffness < 1 lets contact deform the organ.
        [BurstCompile(CompileSynchronously=true)] struct ShapeMatch:IJob
        {
            public NativeArray<float3> positions;[ReadOnly]public NativeArray<float> inverseMass;[ReadOnly]public NativeArray<float3> restLocal,restWorld;public Body body;public float3 support;
            public void Execute()
            {
                if(body.shapeStiffness<=0)return;var c=float3.zero;float m=0;
                for(int i=body.first;i<body.first+body.count;i++){float w=inverseMass[i]>0?1/inverseMass[i]:0;c+=positions[i]*w;m+=w;}if(m<=0)return;c/=m;
                var A=float3x3.zero;for(int i=body.first;i<body.first+body.count;i++){var p=positions[i]-c;var q=restLocal[i];A+=new float3x3(p*q.x,p*q.y,p*q.z);}
                var R=new float3x3(Rotation(A));
                for(int i=body.first;i<body.first+body.count;i++){if(inverseMass[i]==0)continue;var goal=c+math.mul(R,restLocal[i]);positions[i]+=(goal-positions[i])*body.shapeStiffness+(restWorld[i]-positions[i])*body.anchorStiffness;}
                // The CT pose is the gravity equilibrium: the tether carries the organ weight, so it holds the rest pose exactly when undisturbed.
                if(body.anchorStiffness>0)for(int i=body.first;i<body.first+body.count;i++)if(inverseMass[i]!=0)positions[i]+=support;
            }
            // Rotational part of A by quaternion iteration (Müller et al. 2016, "A Robust Method to Extract the Rotational Part of Deformations").
            static quaternion Rotation(float3x3 A)
            {
                var q=quaternion.identity;
                for(int it=0;it<20;it++)
                {
                    var R=new float3x3(q);var omega=(math.cross(R.c0,A.c0)+math.cross(R.c1,A.c1)+math.cross(R.c2,A.c2))/(math.abs(math.dot(R.c0,A.c0)+math.dot(R.c1,A.c1)+math.dot(R.c2,A.c2))+1e-9f);
                    float w=math.length(omega);if(w<1e-9f)break;q=math.normalize(math.mul(quaternion.AxisAngle(omega/w,w),q));
                }
                return q;
            }
        }
        // XPBD global volume constraint on a closed triangle surface.
        [BurstCompile(CompileSynchronously=true)] struct VolumeSolve:IJob
        {
            public NativeArray<float3> positions;[ReadOnly]public NativeArray<float> inverseMass;[ReadOnly]public NativeArray<int3> triangles;public Body body;public float h;public NativeArray<float3> correction;
            public void Execute()
            {
                if(body.triCount==0||body.restVolume==0)return;
                for(int i=body.first;i<body.first+body.count;i++)correction[i]=float3.zero;
                double v=0;for(int k=body.triFirst;k<body.triFirst+body.triCount;k++){var t=triangles[k];var a=positions[t.x];var b=positions[t.y];var c=positions[t.z];v+=math.dot(a,math.cross(b,c));correction[t.x]+=math.cross(b,c)/6;correction[t.y]+=math.cross(c,a)/6;correction[t.z]+=math.cross(a,b)/6;}
                float C=(float)(v/6)-body.restVolume;float denom=body.volumeCompliance/(h*h);
                for(int i=body.first;i<body.first+body.count;i++)denom+=inverseMass[i]*math.lengthsq(correction[i]);if(denom<=0)return;
                float lambda=-C/denom;for(int i=body.first;i<body.first+body.count;i++)positions[i]+=correction[i]*(lambda*inverseMass[i]);
            }
        }
        // Peritoneal containment: a particle closer than `thickness` to the cavity wall (or outside) is projected back along the field gradient.
        [BurstCompile(CompileSynchronously=true)] struct ContainJob:IJobParallelFor
        {
            public NativeArray<float3> positions;[ReadOnly]public NativeArray<float> inverseMass,thickness;[ReadOnly]public CavityField cavity;
            public void Execute(int i){if(inverseMass[i]==0)return;var p=positions[i];for(int k=0;k<3;k++){float d=cavity.Distance(p);if(d<=-thickness[i])break;p-=cavity.Gradient(p)*(d+thickness[i]);}positions[i]=p;}   // up to 3 projections: the trilinear gradient is approximate
        }
        [BurstCompile(CompileSynchronously=true)] struct Velocity:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> positions,previous;public NativeArray<float3> velocities;public float h,damping;
            public void Execute(int i){velocities[i]=(positions[i]-previous[i])/h*(1-damping);}
        }
        public void Dispose()
        {
            positions.Dispose();previous.Dispose();velocities.Dispose();restLocal.Dispose();restWorld.Dispose();inverseMass.Dispose();edges.Dispose();edgeRest.Dispose();edgeCompliance.Dispose();
            triangles.Dispose();bodies.Dispose();thickness.Dispose();correction.Dispose();correctionCount.Dispose();edgeDelta.Dispose();
            if(vertexEdgeStart.IsCreated)vertexEdgeStart.Dispose();if(vertexEdgeList.IsCreated)vertexEdgeList.Dispose();
        }
    }
}
