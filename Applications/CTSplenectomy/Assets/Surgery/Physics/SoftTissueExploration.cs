using System;
using System.Collections.Generic;
using DCL.Surgery;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace DCL.SoftTissue
{
    // E6: exploration-stage organ grab and push on the soft-tissue engine, behind -surgerySoftTissueEngine (the old organ motion stays the default).
    // The engine works in the CT organ frame. While awake, each rendered organ shows a copy of its shown mesh moved by the engine deformation
    // (shown vertex + embedded pose - embedded rest pose), so at rest the display equals the shown mesh and the smoothed finish is kept.
    // When every particle is back within softtissue.sleep_distance of rest, the world snaps to rest and the shown meshes return, so the old
    // paths see unchanged meshes between gestures. clinicalValidation=false.
    public sealed class SoftTissueExploration : IDisposable
    {
        public static readonly bool Enabled=Array.IndexOf(Environment.GetCommandLineArgs(),"-surgerySoftTissueEngine")>=0;
        public readonly SoftTissueScene scene;
        readonly MeshFilter[] filters;readonly Mesh[] shown,dynamic;readonly NativeArray<float3>[] shownVertices,render,restRender,display,normals;readonly NativeArray<int3>[] renderTriangles;readonly NativeArray<int>[] incidentStart,incidentList;
        readonly int substeps;readonly float sleepDistance,gripRadius;
        readonly List<int> gripParticles=new List<int>();readonly List<float3> gripStart=new List<float3>();int gripBody=-1,gripA,gripB,gripC;Vector3 gripWeights;JobHandle pending;bool displayReady;Vector3 gripPoint;
        public bool Gripping=>gripBody>=0;public bool Awake {get;private set;}
        public SoftBodyWorld World=>scene.world;
        // shownFilters: the MeshFilter of each organ in SoftTissueScene.Organs that the engine renders (null = collider only).
        public SoftTissueExploration(SurgeryProfile profile,IReadOnlyList<MeshFilter> shownFilters,Vector3 localDown)
        {
            scene=new SoftTissueScene(profile,SoftTissueScene.Organs);
            try
            {
                scene.LoadRest(Resources.Load<TextAsset>(SoftTissueScene.RestResource).bytes);
                scene.world.gravity=(float3)localDown.normalized*profile.Get("softtissue.gravity","m");scene.world.profilePhases=false;
                substeps=(int)profile.Get("softtissue.substeps","count");sleepDistance=profile.Get("softtissue.sleep_distance","m");gripRadius=profile.Get("softtissue.grip_radius","m");
                int n=SoftTissueScene.Organs.Length;filters=new MeshFilter[n];shown=new Mesh[n];dynamic=new Mesh[n];shownVertices=new NativeArray<float3>[n];render=new NativeArray<float3>[n];restRender=new NativeArray<float3>[n];display=new NativeArray<float3>[n];normals=new NativeArray<float3>[n];renderTriangles=new NativeArray<int3>[n];incidentStart=new NativeArray<int>[n];incidentList=new NativeArray<int>[n];
                for(int o=0;o<n;o++)
                {
                    var filter=o<shownFilters.Count?shownFilters[o]:null;if(filter==null)continue;var mesh=filter.sharedMesh;
                    if(mesh.vertexCount!=scene.organs[o].embedTriangle.Length)throw new InvalidOperationException("Shown mesh does not match the proxy embedding: "+SoftTissueScene.Organs[o]);
                    filters[o]=filter;shown[o]=mesh;dynamic[o]=UnityEngine.Object.Instantiate(mesh);dynamic[o].name=mesh.name+" (soft tissue)";dynamic[o].MarkDynamic();int count=mesh.vertexCount;
                    shownVertices[o]=new NativeArray<float3>(Array.ConvertAll(mesh.vertices,v=>(float3)v),Allocator.Persistent);display[o]=new NativeArray<float3>(count,Allocator.Persistent);normals[o]=new NativeArray<float3>(count,Allocator.Persistent);
                    render[o]=new NativeArray<float3>(count,Allocator.Persistent);restRender[o]=new NativeArray<float3>(count,Allocator.Persistent);
                    // Per-vertex incident triangles of the render mesh for the normal job (area-weighted, like Mesh.RecalculateNormals on unwelded vertices).
                    var t=mesh.triangles;var tris=new int3[t.Length/3];var start=new int[count+1];for(int k=0;k<tris.Length;k++){tris[k]=new int3(t[3*k],t[3*k+1],t[3*k+2]);start[t[3*k]+1]++;start[t[3*k+1]+1]++;start[t[3*k+2]+1]++;}
                    for(int i=0;i<count;i++)start[i+1]+=start[i];var fill=(int[])start.Clone();var list=new int[t.Length];for(int k=0;k<tris.Length;k++){list[fill[tris[k].x]++]=k;list[fill[tris[k].y]++]=k;list[fill[tris[k].z]++]=k;}
                    renderTriangles[o]=new NativeArray<int3>(tris,Allocator.Persistent);incidentStart[o]=new NativeArray<int>(start,Allocator.Persistent);incidentList[o]=new NativeArray<int>(list,Allocator.Persistent);
                    var body=scene.world.bodies[o];scene.organs[o].Reconstruct(scene.world.restWorld,body.first,scene.world.triangles,body.triFirst,restRender[o]).Complete();
                }
            }
            catch{Dispose();throw;}
        }
        public bool Owns(MeshFilter filter)=>filter!=null&&Array.IndexOf(filters,filter)>=0;
        // The display must still be ours: another path replacing the mesh while the engine is awake is a fault, not something to overwrite.
        public bool DisplayIntact(){for(int o=0;o<filters.Length;o++)if(filters[o]!=null&&filters[o].sharedMesh!=(Awake?dynamic[o]:shown[o]))return false;return true;}
        // Grip the proxy triangle that carries the render vertex with the largest barycentric weight of the hit face (a,b,c), plus every particle
        // of that organ within softtissue.grip_radius of the triangle centroid: a jaw-sized pad, so the organ pushes neighbours as a block instead
        // of one triangle tenting into them (E6 CT fit: the stomach's nearest liver face is a resting neighbour of a lone gripped triangle).
        public void Grab(MeshFilter filter,int a,int b,int c,Vector3 weights)
        {
            int o=Array.IndexOf(filters,filter);if(o<0)throw new ArgumentException("Organ not owned by the soft-tissue engine");Release();Complete();
            int vertex=weights.x>=weights.y&&weights.x>=weights.z?a:weights.y>=weights.z?b:c;var w=scene.world;var body=w.bodies[o];var tri=w.triangles[body.triFirst+scene.organs[o].embedTriangle[vertex]];
            var centre=(w.positions[tri.x]+w.positions[tri.y]+w.positions[tri.z])/3;float r2=gripRadius*gripRadius;
            for(int i=body.first;i<body.first+body.count;i++)if(i==tri.x||i==tri.y||i==tri.z||math.distancesq(w.positions[i],centre)<=r2)
            {gripParticles.Add(i);gripStart.Add(w.positions[i]);w.inverseMass[i]=0;w.velocities[i]=float3.zero;w.grips.Add((i,w.positions[i]));}
            gripBody=o;gripA=a;gripB=b;gripC=c;gripWeights=weights;Wake();UpdateGripPoint();
        }
        // Instrument displacement in the organ frame. Targets are kept inside the cavity by the gripped particles' clearance.
        public void Move(Vector3 localOffset)
        {
            if(!Gripping)return;var w=scene.world;
            for(int k=0;k<gripParticles.Count;k++)
            {
                int i=gripParticles[k];var p=gripStart[k]+(float3)localOffset;
                for(int pass=0;pass<3;pass++){float d=w.cavity.Distance(p);if(d<=-w.thickness[i])break;p-=w.cavity.Gradient(p)*(d+w.thickness[i]);}
                w.grips[k]=(i,p);
            }
        }
        public void Release()
        {
            if(!Gripping)return;Complete();var w=scene.world;foreach(int i in gripParticles){w.inverseMass[i]=1;w.velocities[i]=float3.zero;}w.grips.Clear();gripParticles.Clear();gripStart.Clear();gripBody=-1;
        }
        // Current gripped surface point on the displayed mesh, organ frame (cached at each tick, so callers never wait for the running step).
        public bool TryGripPoint(MeshFilter filter,out Vector3 local)
        {local=gripPoint;return Gripping&&filters[gripBody]==filter&&float.IsFinite(local.x)&&float.IsFinite(local.y)&&float.IsFinite(local.z);}
        void UpdateGripPoint()
        {if(!Gripping)return;var v=displayReady?display[gripBody]:shownVertices[gripBody];gripPoint=(Vector3)(v[gripA]*gripWeights.x+v[gripB]*gripWeights.y+v[gripC]*gripWeights.z);}
        // The step runs as one job chain between ticks (E7): the main thread renders while it runs, and the display is one tick behind.
        public void Complete(){pending.Complete();pending=default;}
        public float MaxRestDistance(){Complete();var w=scene.world;float m=0;for(int i=0;i<w.ParticleCount;i++)m=math.max(m,math.distancesq(w.positions[i],w.restWorld[i]));return math.sqrt(m);}
        public void Tick(float dt)
        {
            if(!Awake)return;Complete();if(!DisplayIntact())throw new InvalidOperationException("Organ display changed under the soft-tissue engine");
            if(!Gripping&&MaxRestDistance()<sleepDistance){Sleep();return;}
            if(displayReady)for(int o=0;o<filters.Length;o++)if(filters[o]!=null){dynamic[o].SetVertices(display[o]);dynamic[o].SetNormals(normals[o]);dynamic[o].RecalculateBounds();}
            UpdateGripPoint();
            // Next step, then each organ's embedding, display offset and normals, all chained behind it.
            var step=scene.world.ScheduleStep(dt,substeps,default);var handles=new NativeArray<JobHandle>(filters.Length,Allocator.Temp);
            for(int o=0;o<filters.Length;o++)if(filters[o]!=null)
            {
                var body=scene.world.bodies[o];int count=display[o].Length;
                var h=scene.organs[o].Reconstruct(scene.world.positions,body.first,scene.world.triangles,body.triFirst,render[o],step);
                h=new Display{shown=shownVertices[o],posed=render[o],rest=restRender[o],display=display[o]}.Schedule(count,1024,h);
                handles[o]=new Normals{positions=display[o],triangles=renderTriangles[o],start=incidentStart[o],list=incidentList[o],normals=normals[o]}.Schedule(count,512,h);
            }
            pending=JobHandle.CombineDependencies(handles);handles.Dispose();displayReady=true;JobHandle.ScheduleBatchedJobs();
        }
        void Wake()
        {
            if(Awake)return;
            for(int o=0;o<filters.Length;o++)if(filters[o]!=null){dynamic[o].SetVertices(shownVertices[o]);dynamic[o].RecalculateNormals();dynamic[o].RecalculateBounds();filters[o].sharedMesh=dynamic[o];}
            Awake=true;displayReady=false;
        }
        void Sleep()
        {
            Complete();var w=scene.world;for(int i=0;i<w.ParticleCount;i++){w.positions[i]=w.restWorld[i];w.velocities[i]=float3.zero;}
            for(int o=0;o<filters.Length;o++)if(filters[o]!=null)filters[o].sharedMesh=shown[o];Awake=false;
        }
        public void Dispose()
        {
            Complete();if(filters!=null)for(int o=0;o<filters.Length;o++)
            {
                if(filters[o]!=null&&dynamic[o]!=null&&filters[o].sharedMesh==dynamic[o])filters[o].sharedMesh=shown[o];
                if(dynamic[o]!=null){if(Application.isPlaying)UnityEngine.Object.Destroy(dynamic[o]);else UnityEngine.Object.DestroyImmediate(dynamic[o]);}foreach(var a in new[]{shownVertices[o],render[o],restRender[o],display[o],normals[o]})if(a.IsCreated)a.Dispose();if(renderTriangles[o].IsCreated)renderTriangles[o].Dispose();if(incidentStart[o].IsCreated){incidentStart[o].Dispose();incidentList[o].Dispose();}
            }
            Awake=false;scene.Dispose();
        }
        [BurstCompile(CompileSynchronously=true)] struct Display:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> shown,posed,rest;[WriteOnly]public NativeArray<float3> display;
            public void Execute(int i)=>display[i]=shown[i]+posed[i]-rest[i];
        }
        [BurstCompile(CompileSynchronously=true)] struct Normals:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> positions;[ReadOnly]public NativeArray<int3> triangles;[ReadOnly]public NativeArray<int> start,list;[WriteOnly]public NativeArray<float3> normals;
            public void Execute(int i)
            {
                var n=float3.zero;for(int k=start[i];k<start[i+1];k++){var t=triangles[list[k]];n+=math.cross(positions[t.y]-positions[t.x],positions[t.z]-positions[t.x]);}
                normals[i]=math.normalizesafe(n,new float3(0,1,0));
            }
        }
    }
}
