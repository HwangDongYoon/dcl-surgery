using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace DCL.SoftTissue
{
    // Discrete organ-organ thickness contact (ORGAN_COLLISION_DESIGN v3.1, discrete stage): every particle keeps at least `thickness`
    // outside the triangles of every other body, pushed along that triangle's outward normal. Triangles are hashed into a uniform grid each
    // substep; each particle reads a position snapshot and writes only itself, so the pass is deterministic. CCD comes in E4b.
    public sealed class OrganContact : IDisposable
    {
        public readonly NativeArray<int> bodyOf,triangleBody;NativeArray<int> cellStart,cellItems,cellCursor,cellBodies;NativeArray<float3> appliedPush,appliedBary,velocityCopy;NativeArray<int> appliedTri;NativeArray<int3> triangleLo,triangleHi;float3 gridOrigin;int3 gridSize;NativeArray<float3> snapshot,vertexNormals;NativeArray<int> incidentStart,incidentList;
        public float thickness,cell,penetrationDepth,maxStep;
        public OrganContact(SoftBodyWorld world,float thickness,float cell,float penetrationDepth)
        {
            this.thickness=thickness;this.cell=cell;this.penetrationDepth=penetrationDepth;maxStep=thickness*0.5f;
            bodyOf=new NativeArray<int>(world.ParticleCount,Allocator.Persistent);triangleBody=new NativeArray<int>(world.triangles.Length,Allocator.Persistent);
            for(int b=0;b<world.bodies.Length;b++){var body=world.bodies[b];for(int i=body.first;i<body.first+body.count;i++)bodyOf[i]=b;for(int k=body.triFirst;k<body.triFirst+body.triCount;k++)triangleBody[k]=b;}
            // Dense candidate grid over the cavity box (CSR: cell start offsets into a triangle list), rebuilt by one Burst job per substep.
            // Triangle boxes are padded by thickness plus penetration depth, so a particle only scans its own cell.
            if(world.cavity.IsCreated){gridOrigin=world.cavity.origin;gridSize=(int3)math.ceil((float3)world.cavity.size*world.cavity.cell/cell)+1;}
            else{var lo=new float3(float.MaxValue);var hi=new float3(float.MinValue);foreach(var q in world.positions){lo=math.min(lo,q);hi=math.max(hi,q);}gridOrigin=lo-0.05f;gridSize=(int3)math.ceil((hi-lo+0.1f)/cell)+1;}
            cellStart=new NativeArray<int>(gridSize.x*gridSize.y*gridSize.z+1,Allocator.Persistent);cellItems=new NativeArray<int>(world.triangles.Length*27,Allocator.Persistent);cellCursor=new NativeArray<int>(gridSize.x*gridSize.y*gridSize.z,Allocator.Persistent);cellBodies=new NativeArray<int>(gridSize.x*gridSize.y*gridSize.z,Allocator.Persistent);triangleLo=new NativeArray<int3>(world.triangles.Length,Allocator.Persistent);triangleHi=new NativeArray<int3>(world.triangles.Length,Allocator.Persistent);snapshot=new NativeArray<float3>(world.ParticleCount,Allocator.Persistent);vertexNormals=new NativeArray<float3>(world.ParticleCount,Allocator.Persistent);
            var counts=new int[world.ParticleCount+1];foreach(var t in world.triangles){counts[t.x+1]++;counts[t.y+1]++;counts[t.z+1]++;}for(int i=0;i<world.ParticleCount;i++)counts[i+1]+=counts[i];
            var fill=(int[])counts.Clone();var list=new int[world.triangles.Length*3];for(int k=0;k<world.triangles.Length;k++){var t=world.triangles[k];list[fill[t.x]++]=k;list[fill[t.y]++]=k;list[fill[t.z]++]=k;}
            incidentStart=new NativeArray<int>(counts,Allocator.Persistent);incidentList=new NativeArray<int>(list,Allocator.Persistent);appliedPush=new NativeArray<float3>(world.ParticleCount,Allocator.Persistent);appliedBary=new NativeArray<float3>(world.ParticleCount,Allocator.Persistent);velocityCopy=new NativeArray<float3>(world.ParticleCount,Allocator.Persistent);appliedTri=new NativeArray<int>(world.ParticleCount,Allocator.Persistent);
        }
        // The candidate grid is rebuilt once per step (rebuild=true on the first substep) with the step's travel bound added to the padding.
        public float stepTravel;
        public static readonly double[] PhaseMs=new double[4];   // E7: normals, clear, insert, push
        public void Solve(SoftBodyWorld world,bool rebuild=true)=>Schedule(world,default,rebuild,true).Complete();
        // timed: complete and time each phase (E7 profile); otherwise one job chain, so the step can run while the main thread renders.
        public JobHandle Schedule(SoftBodyWorld world,JobHandle d,bool rebuild=true,bool timed=false)
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();void Mark(int k){if(!timed)return;d.Complete();PhaseMs[k]+=clock.Elapsed.TotalMilliseconds;clock.Restart();}
            d=new Copy{source=world.positions,target=snapshot}.Schedule(world.ParticleCount,1024,d);
            d=new Normals{positions=snapshot,triangles=world.triangles,start=incidentStart,list=incidentList,normals=vertexNormals}.Schedule(world.ParticleCount,256,d);Mark(0);
            if(rebuild){Mark(1);d=ScheduleGrid(world,d);}Mark(2);
            d=new Push{appliedPush=appliedPush,appliedBary=appliedBary,appliedTri=appliedTri,cellBodies=cellBodies,normals=vertexNormals,snapshot=snapshot,positions=world.positions,inverseMass=world.inverseMass,triangles=world.triangles,bodyOf=bodyOf,triangleBody=triangleBody,cellStart=cellStart,cellItems=cellItems,origin=gridOrigin,size=gridSize,cell=cell,thickness=thickness,depth=penetrationDepth,maxStep=maxStep}.Schedule(world.ParticleCount,128,d);Mark(3);
            return d;
        }
        // Inelastic contact (loop Q7 option 1): after the world's velocity update, take back the normal speed this substep's push added and
        // keep only a separating normal speed relative to the touched face. An approaching particle then moves with the face instead of
        // bouncing off it (the bounce kept a particle pinched between two faces chattering), and a pushed organ still follows the pusher.
        // The push itself is unchanged.
        public JobHandle ScheduleVelocity(SoftBodyWorld world,JobHandle d,float h)
        {
            d=new Copy{source=world.velocities,target=velocityCopy}.Schedule(world.ParticleCount,1024,d);
            return new ContactVelocity{applied=appliedPush,bary=appliedBary,tri=appliedTri,triangles=world.triangles,before=velocityCopy,velocities=world.velocities,h=h}.Schedule(world.ParticleCount,256,d);
        }
        [BurstCompile(CompileSynchronously=true)] struct ContactVelocity:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> applied,bary,before;[ReadOnly]public NativeArray<int> tri;[ReadOnly]public NativeArray<int3> triangles;[WriteOnly]public NativeArray<float3> velocities;public float h;
            public void Execute(int j)
            {
                var v=before[j];var a=applied[j];float l=math.length(a);if(l==0){velocities[j]=v;return;}var n=a/l;var t=triangles[tri[j]];var b=bary[j];
                var face=before[t.x]*b.x+before[t.y]*b.y+before[t.z]*b.z;float rel=math.dot(v-face,n);velocities[j]=v+(math.max(rel-l/h,0)-rel)*n;
            }
        }
        [BurstCompile(CompileSynchronously=true)] struct Copy:IJobParallelFor{[ReadOnly]public NativeArray<float3> source;[WriteOnly]public NativeArray<float3> target;public void Execute(int i)=>target[i]=source[i];}
        // Check helper: particles lying inside another organ's proxy (nearest candidate triangle on its inner side, deeper than `tolerance`).
        public int CountPenetrating(SoftBodyWorld world,float tolerance)
        {
            snapshot.CopyFrom(world.positions);
            new Normals{positions=snapshot,triangles=world.triangles,start=incidentStart,list=incidentList,normals=vertexNormals}.Schedule(world.ParticleCount,256).Complete();
            Build(world);
            using var flags=new NativeArray<int>(world.ParticleCount,Allocator.TempJob);
            new Inside{normals=vertexNormals,snapshot=snapshot,triangles=world.triangles,bodyOf=bodyOf,triangleBody=triangleBody,cellStart=cellStart,cellItems=cellItems,origin=gridOrigin,size=gridSize,cell=cell,depth=penetrationDepth,tolerance=tolerance,flags=flags}.Schedule(world.ParticleCount,128).Complete();
            int n=0;foreach(int f in flags)n+=f;return n;
        }
        [BurstCompile(CompileSynchronously=true)] struct Inside:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> snapshot,normals;[ReadOnly]public NativeArray<int3> triangles;[ReadOnly]public NativeArray<int> bodyOf,triangleBody;[ReadOnly]public NativeArray<int> cellStart,cellItems;public float3 origin;public int3 size;public float cell,depth,tolerance;
            public NativeArray<int> flags;
            public void Execute(int i)
            {
                var p=snapshot[i];int body=bodyOf[i];float best=float.PositiveInfinity,side=1;int bestK=int.MaxValue;
                int home=Cell(p,origin,size,cell);
                for(int item=cellStart[home];item<cellStart[home+1];item++)
                {
                    int k=cellItems[item];
                    if(triangleBody[k]==body)continue;var t=triangles[k];var a=snapshot[t.x];var b=snapshot[t.y];var c=snapshot[t.z];var q=Geometry.ClosestOnTriangle(p,a,b,c);float d2=math.lengthsq(p-q);
                    if(d2<best||d2==best&&k<bestK){best=d2;bestK=k;side=math.dot(p-q,Geometry.SmoothNormal(q,a,b,c,normals[t.x],normals[t.y],normals[t.z]));}
                }
                float d=math.sqrt(best);flags[i]=side<0&&d>tolerance&&d<depth?1:0;
            }
        }
        // Area-weighted vertex normals over a fixed incident-triangle list (deterministic; used for the inside/outside sign at edges and vertices).
        [BurstCompile(CompileSynchronously=true)] struct Normals:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> positions;[ReadOnly]public NativeArray<int3> triangles;[ReadOnly]public NativeArray<int> start,list;public NativeArray<float3> normals;
            public void Execute(int i){var n=float3.zero;for(int k=start[i];k<start[i+1];k++){var t=triangles[list[k]];n+=math.cross(positions[t.y]-positions[t.x],positions[t.z]-positions[t.x]);}normals[i]=math.normalizesafe(n);}
        }
        void Build(SoftBodyWorld world)=>ScheduleGrid(world,default).Complete();
        // Check helper: rebuilds the grid and confirms that no triangle was dropped as a sliver (its padded box spans more than 4 cells) and that every
        // triangle is listed, in ascending order, in every cell its padded box covers (no capacity overflow).
        public bool VerifyGrid(SoftBodyWorld world)
        {
            snapshot.CopyFrom(world.positions);Build(world);
            for(int c=0;c+1<cellStart.Length;c++)for(int i=cellStart[c]+1;i<cellStart[c+1];i++)if(cellItems[i-1]>=cellItems[i])return false;
            for(int k=0;k<triangleLo.Length;k++)if(math.any(triangleHi[k]<triangleLo[k]))return false;
            for(int k=0;k<triangleLo.Length;k++){var a=triangleLo[k];var b=triangleHi[k];for(int z=a.z;z<=b.z;z++)for(int y=a.y;y<=b.y;y++)for(int x=a.x;x<=b.x;x++){int c=x+gridSize.x*(y+gridSize.y*z);if(System.Array.BinarySearch(cellItems.GetSubArray(cellStart[c],cellStart[c+1]-cellStart[c]).ToArray(),k)<0)return false;}}
            return true;
        }
        // Counting sort of padded triangle boxes into cells (CSR). Parallel over z layers: each layer owns its cells and walks the triangles in
        // index order, so the cell lists are identical to a serial build (deterministic without atomics).
        JobHandle ScheduleGrid(SoftBodyWorld world,JobHandle d)
        {
            d=new GridBounds{positions=snapshot,triangles=world.triangles,cell=cell,pad=thickness+penetrationDepth+stepTravel,origin=gridOrigin,size=gridSize,lo=triangleLo,hi=triangleHi}.Schedule(world.triangles.Length,512,d);
            d=new GridCount{lo=triangleLo,hi=triangleHi,size=gridSize,cellStart=cellStart}.Schedule(gridSize.z,1,d);
            d=new GridPrefix{cellStart=cellStart,cursor=cellCursor,capacity=cellItems.Length}.Schedule(d);
            return new GridFill{lo=triangleLo,hi=triangleHi,triangleBody=triangleBody,size=gridSize,cursor=cellCursor,cellItems=cellItems,cellBodies=cellBodies}.Schedule(gridSize.z,1,d);
        }
        internal static int Cell(float3 p,float3 origin,int3 size,float cell){var c=math.clamp((int3)math.floor((p-origin)/cell),0,size-1);return c.x+size.x*(c.y+size.y*c.z);}
        [BurstCompile(CompileSynchronously=true)] struct GridBounds:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> positions;[ReadOnly]public NativeArray<int3> triangles;public float cell,pad;public float3 origin;public int3 size;[WriteOnly]public NativeArray<int3> lo,hi;
            public void Execute(int k)
            {
                var t=triangles[k];var l=math.min(positions[t.x],math.min(positions[t.y],positions[t.z]))-pad;var h=math.max(positions[t.x],math.max(positions[t.y],positions[t.z]))+pad;
                var a=math.clamp((int3)math.floor((l-origin)/cell),0,size-1);var b=math.clamp((int3)math.floor((h-origin)/cell),0,size-1);
                if(math.any(b-a>3))b=a-1;   // degenerate sliver: empty range
                lo[k]=a;hi[k]=b;
            }
        }
        // Layer z writes cellStart[c+1] for its own cells c, i.e. indices z*L+1 .. (z+1)*L: disjoint between layers.
        [BurstCompile(CompileSynchronously=true)] struct GridCount:IJobParallelFor
        {
            [ReadOnly]public NativeArray<int3> lo,hi;public int3 size;[NativeDisableParallelForRestriction]public NativeArray<int> cellStart;
            public void Execute(int z)
            {
                int layer=size.x*size.y;for(int i=z*layer+1;i<=(z+1)*layer;i++)cellStart[i]=0;if(z==0)cellStart[0]=0;
                for(int k=0;k<lo.Length;k++){var a=lo[k];var b=hi[k];if(z<a.z||z>b.z)continue;for(int y=a.y;y<=b.y;y++)for(int x=a.x;x<=b.x;x++)cellStart[x+size.x*(y+size.y*z)+1]++;}
            }
        }
        // Inclusive prefix sum (entry c+1 holds the count of cell c, so cellStart[c] becomes the start of cell c); starts are clamped to the item capacity, so an overflow empties the last cells instead of reading past the list.
        [BurstCompile(CompileSynchronously=true)] struct GridPrefix:IJob
        {
            public NativeArray<int> cellStart,cursor;public int capacity;
            public void Execute(){int sum=0;for(int i=0;i<cellStart.Length;i++){sum+=cellStart[i];cellStart[i]=math.min(sum,capacity);}for(int i=0;i<cursor.Length;i++)cursor[i]=cellStart[i];}
        }
        [BurstCompile(CompileSynchronously=true)] struct GridFill:IJobParallelFor
        {
            [ReadOnly]public NativeArray<int3> lo,hi;[ReadOnly]public NativeArray<int> triangleBody;public int3 size;[NativeDisableParallelForRestriction]public NativeArray<int> cursor,cellItems,cellBodies;
            public void Execute(int z)
            {
                for(int c=size.x*size.y*z;c<size.x*size.y*(z+1);c++)cellBodies[c]=0;
                for(int k=0;k<lo.Length;k++){var a=lo[k];var b=hi[k];if(z<a.z||z>b.z)continue;for(int y=a.y;y<=b.y;y++)for(int x=a.x;x<=b.x;x++){int c=x+size.x*(y+size.y*z);int i=cursor[c];if(i<cellItems.Length){cellItems[i]=k;cursor[c]=i+1;cellBodies[c]|=1<<triangleBody[k];}}}
            }
        }
        [BurstCompile(CompileSynchronously=true)] struct Push:IJobParallelFor
        {
            [ReadOnly]public NativeArray<float3> snapshot,normals;[ReadOnly]public NativeArray<float> inverseMass;[ReadOnly]public NativeArray<int3> triangles;[ReadOnly]public NativeArray<int> bodyOf,triangleBody;
            [ReadOnly]public NativeArray<int> cellStart,cellItems,cellBodies;public float3 origin;public int3 size;public float cell,thickness,depth,maxStep;
            [NativeDisableParallelForRestriction]public NativeArray<float3> positions;[WriteOnly]public NativeArray<float3> appliedPush,appliedBary;[WriteOnly]public NativeArray<int> appliedTri;
            public void Execute(int i)
            {
                appliedPush[i]=float3.zero;appliedTri[i]=-1;if(inverseMass[i]==0)return;var p=snapshot[i];int body=bodyOf[i];float best=float.PositiveInfinity;int bestK=int.MaxValue;var q=float3.zero;var normal=float3.zero;
                // Nearest triangle of any other organ decides (ties by triangle index, so the hash insertion order cannot change the result): an edge/vertex closest point makes a plane test lie, so only the nearest feature counts.
                int home=Cell(p,origin,size,cell);
                if((cellBodies[home]&~(1<<body))==0)return;   // no other organ's triangle in the cell: same result as scanning it
                for(int item=cellStart[home];item<cellStart[home+1];item++)
                {
                    int k=cellItems[item];
                    if(triangleBody[k]==body)continue;var t=triangles[k];var a=snapshot[t.x];var b=snapshot[t.y];var c=snapshot[t.z];var cq=Geometry.ClosestOnTriangle(p,a,b,c);float d2=math.lengthsq(p-cq);
                    if(d2<best||d2==best&&k<bestK){best=d2;bestK=k;q=cq;normal=Geometry.SmoothNormal(cq,a,b,c,normals[t.x],normals[t.y],normals[t.z]);}
                }
                if(best>(thickness+depth)*(thickness+depth))return;float dist=math.sqrt(best);bool inside=math.dot(p-q,normal)<0;
                float signedDistance=inside?-dist:dist;if(signedDistance>=thickness)return;
                var direction=!inside&&dist>1e-7f?(p-q)/dist:normal;var push=direction*(thickness-signedDistance);
                var applied=push*0.5f*math.min(1,maxStep/math.max(math.length(push),1e-12f));   // half each side, at most maxStep per substep so overlaps relax without overshoot
                positions[i]+=applied;appliedPush[i]=applied;appliedTri[i]=bestK;var tb=triangles[bestK];appliedBary[i]=Geometry.Barycentric(q,snapshot[tb.x],snapshot[tb.y],snapshot[tb.z]);
            }
        }
        public void Dispose(){appliedPush.Dispose();appliedBary.Dispose();velocityCopy.Dispose();appliedTri.Dispose();cellBodies.Dispose();bodyOf.Dispose();triangleBody.Dispose();cellStart.Dispose();cellItems.Dispose();cellCursor.Dispose();triangleLo.Dispose();triangleHi.Dispose();snapshot.Dispose();vertexNormals.Dispose();incidentStart.Dispose();incidentList.Dispose();}
    }
    public static class Geometry
    {
        // Barycentric blend of vertex normals at a point on the triangle (Phong normal): a consistent inside/outside sign at edges and vertices.
        public static float3 SmoothNormal(float3 q,float3 a,float3 b,float3 c,float3 na,float3 nb,float3 nc)
        {
            var v0=b-a;var v1=c-a;var v2=q-a;float d00=math.dot(v0,v0),d01=math.dot(v0,v1),d11=math.dot(v1,v1),d20=math.dot(v2,v0),d21=math.dot(v2,v1),den=d00*d11-d01*d01;
            if(math.abs(den)<1e-20f)return math.normalizesafe(na+nb+nc);float v=(d11*d20-d01*d21)/den,w=(d00*d21-d01*d20)/den;return math.normalizesafe(na*(1-v-w)+nb*v+nc*w);
        }
        public static float3 Barycentric(float3 q,float3 a,float3 b,float3 c)
        {
            var v0=b-a;var v1=c-a;var v2=q-a;float d00=math.dot(v0,v0),d01=math.dot(v0,v1),d11=math.dot(v1,v1),d20=math.dot(v2,v0),d21=math.dot(v2,v1),den=d00*d11-d01*d01;
            if(math.abs(den)<1e-20f)return new float3(1f/3);float v=(d11*d20-d01*d21)/den,w=(d00*d21-d01*d20)/den;return math.saturate(new float3(1-v-w,v,w));
        }
        public static float3 ClosestOnTriangle(float3 p,float3 a,float3 b,float3 c)
        {
            var ab=b-a;var ac=c-a;var ap=p-a;float d1=math.dot(ab,ap),d2=math.dot(ac,ap);if(d1<=0&&d2<=0)return a;
            var bp=p-b;float d3=math.dot(ab,bp),d4=math.dot(ac,bp);if(d3>=0&&d4<=d3)return b;float vc=d1*d4-d3*d2;if(vc<=0&&d1>=0&&d3<=0)return a+ab*(d1/(d1-d3));
            var cp=p-c;float d5=math.dot(ab,cp),d6=math.dot(ac,cp);if(d6>=0&&d5<=d6)return c;float vb=d5*d2-d1*d6;if(vb<=0&&d2>=0&&d6<=0)return a+ac*(d2/(d2-d6));
            float va=d3*d6-d5*d4;if(va<=0&&(d4-d3)>=0&&(d5-d6)>=0)return b+(c-b)*((d4-d3)/((d4-d3)+(d5-d6)));float den=1/(va+vb+vc);return a+ab*(vb*den)+ac*(vc*den);
        }
    }
}
