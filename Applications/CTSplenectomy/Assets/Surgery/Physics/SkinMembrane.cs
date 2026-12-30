using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

namespace DCL.SoftTissue
{
    // Skin tension model A: the skin is a prestressed elastic membrane (XPBD distance network whose rest lengths are shortened by the
    // natural prestrain), held by displacement boundary conditions (limb ties, the trunk). An incision splits the sheet along the cut; the
    // released tension retracts the edges and the gape is read as the widest opening between the split particles.
    // Prestrain comes from the profile's UNVERIFIED canine excision band (loop Q3 b); the compliance is uncalibrated. clinicalValidation=false.
    public sealed class SkinMembrane : IDisposable
    {
        public readonly SoftBodyWorld world;readonly List<int2> pairs;readonly List<int3> rewire;readonly float compliance;bool cut;
        // Flat sheet test fixture: width x height metres, two halves of n/2 x m cells meeting at x=0. Intact skin is one connected sheet: the
        // x=0 column is shared, so it has no seam gap. Rows on the slit (|z| <= slitLength/2) also own a dormant duplicate particle; the
        // incision moves the right half's edges onto the duplicates. The outer border is pinned.
        public static SkinMembrane Sheet(float width,float height,int n,int m,float slitLength,float prestrain,float compliance)
        {
            var points=new List<float3>();var edges=new List<int2>();var dormant=new List<bool>();int half=n/2;var seam=new int[m+1];var onSlit=new bool[m+1];
            for(int j=0;j<=m;j++)onSlit[j]=math.abs(-height/2+height*j/m)<=slitLength/2;
            int[,] Half(int side)
            {
                var id=new int[half+1,m+1];
                for(int i=0;i<=half;i++)for(int j=0;j<=m;j++){if(side==1&&i==0){id[i,j]=seam[j];continue;}float x=side==0?-width/2+width*i/n:width*i/n;id[i,j]=points.Count;points.Add(new float3(x,0,-height/2+height*j/m));if(side==0&&i==half)seam[j]=id[i,j];}
                void Add(int2 e,bool sleeping){edges.Add(e);dormant.Add(sleeping);}
                for(int i=0;i<=half;i++)for(int j=0;j<=m;j++)
                {
                    // The shared seam column's own edges belong to the left half; the right half keeps dormant copies where a slit row will split off.
                    if(i<half)Add(new int2(id[i,j],id[i+1,j]),false);
                    if(j<m&&!(side==1&&i==0&&!onSlit[j]&&!onSlit[j+1]))Add(new int2(id[i,j],id[i,j+1]),side==1&&i==0);
                    if(i<half&&j<m){Add(new int2(id[i,j],id[i+1,j+1]),false);Add(new int2(id[i+1,j],id[i,j+1]),false);}
                }
                return id;
            }
            Half(0);int rightFirstEdge=edges.Count;Half(1);
            var pairs=new List<int2>();var duplicate=new Dictionary<int,int>();
            for(int j=0;j<=m;j++)if(onSlit[j]){duplicate[seam[j]]=points.Count;pairs.Add(new int2(seam[j],points.Count));points.Add(points[seam[j]]);}
            var rewire=new List<int3>();
            for(int e=rightFirstEdge;e<edges.Count;e++){if(duplicate.TryGetValue(edges[e].x,out int a))rewire.Add(new int3(e,0,a));if(duplicate.TryGetValue(edges[e].y,out int b))rewire.Add(new int3(e,1,b));}
            var world=new SoftBodyWorld(points.Count,edges.Count,0,0);
            for(int k=0;k<points.Count;k++){world.positions[k]=points[k];bool boundary=math.abs(points[k].x)>=width/2-1e-6f||math.abs(points[k].z)>=height/2-1e-6f;world.inverseMass[k]=boundary||duplicate.ContainsValue(k)?0:1;}
            for(int e=0;e<edges.Count;e++){world.edges[e]=edges[e];world.edgeRest[e]=math.distance(points[edges[e].x],points[edges[e].y])*(1-prestrain);world.edgeCompliance[e]=dormant[e]?1e9f:compliance;}
            world.gravity=float3.zero;world.damping=0.05f;world.Finalise();
            return new SkinMembrane(world,pairs,rewire,compliance);
        }
        // Skin patch of a patient surface. positions: current (posed) points; rest: the same points in the unloaded skin pose, whose edge
        // lengths times (1 - prestrain) are the natural lengths; pinned: patch border held by the surrounding skin and the limb ties;
        // path: incision vertices in order (the two ends stay joined); right: triangles on the side that moves onto the duplicates.
        // normals: outward surface normals; the body wall keeps every particle from moving inward past its start (Support).
        public static SkinMembrane Patch(float3[] positions,float3[] rest,int[] triangles,bool[] pinned,int[] path,bool[] right,float3[] normals,float prestrain,float compliance)
        {
            var duplicate=new Dictionary<int,int>();var pairs=new List<int2>();int count=positions.Length;
            for(int k=1;k<path.Length-1;k++){duplicate[path[k]]=count;pairs.Add(new int2(path[k],count));count++;}
            var sides=new Dictionary<long,int>();long Key(int a,int b)=>((long)math.min(a,b)<<32)|(uint)math.max(a,b);
            for(int t=0;t<triangles.Length/3;t++)for(int k=0;k<3;k++){long key=Key(triangles[t*3+k],triangles[t*3+(k+1)%3]);sides.TryGetValue(key,out int v);sides[key]=v|(right[t]?2:1);}
            var edges=new List<int2>();var dormant=new List<bool>();var rewire=new List<int3>();
            foreach(var kv in sides)
            {
                int a=(int)(kv.Key>>32),b=(int)(kv.Key&0xffffffff);bool touches=duplicate.ContainsKey(a)||duplicate.ContainsKey(b);
                edges.Add(new int2(a,b));dormant.Add(false);
                if(touches&&kv.Value==2){int e=edges.Count-1;if(duplicate.TryGetValue(a,out int da))rewire.Add(new int3(e,0,da));if(duplicate.TryGetValue(b,out int db))rewire.Add(new int3(e,1,db));}
                if(touches&&kv.Value==3){edges.Add(new int2(a,b));dormant.Add(true);int e=edges.Count-1;if(duplicate.TryGetValue(a,out int da))rewire.Add(new int3(e,0,da));if(duplicate.TryGetValue(b,out int db))rewire.Add(new int3(e,1,db));}
            }
            var world=new SoftBodyWorld(count,edges.Count,0,0);var start=new float3[count];var outward=new float3[count];
            for(int i=0;i<count;i++){int src=i<positions.Length?i:path[1+i-positions.Length];world.positions[i]=positions[src];start[i]=positions[src];outward[i]=normals[src];world.inverseMass[i]=i<positions.Length&&!pinned[i]?1:0;}
            for(int e=0;e<edges.Count;e++){world.edges[e]=edges[e];world.edgeRest[e]=math.distance(rest[edges[e].x],rest[edges[e].y])*(1-prestrain);world.edgeCompliance[e]=dormant[e]?1e9f:compliance;}
            world.gravity=float3.zero;world.damping=0.05f;world.Finalise();
            return new SkinMembrane(world,pairs,rewire,compliance){start=start,outward=outward};
        }
        float3[] start,outward;
        // Body-wall support: no particle sinks below its start along the outward normal.
        public void Support(){if(start==null)return;for(int i=0;i<start.Length;i++){float d=math.dot(world.positions[i]-start[i],outward[i]);if(d<0)world.positions[i]-=d*outward[i];}}
        SkinMembrane(SoftBodyWorld world,List<int2> pairs,List<int3> rewire,float compliance){this.world=world;this.pairs=pairs;this.rewire=rewire;this.compliance=compliance;}
        // Incision: each slit seam particle splits; its duplicate takes the right half's edges, and the dormant right seam edges wake up.
        public void Cut()
        {
            foreach(var p in pairs){world.positions[p.y]=world.positions[p.x];world.inverseMass[p.y]=world.inverseMass[p.x];}
            foreach(var r in rewire){var e=world.edges[r.x];if(r.y==0)e.x=r.z;else e.y=r.z;world.edges[r.x]=e;world.edgeCompliance[r.x]=compliance;}
            world.Finalise();cut=true;
        }
        // Widest opening between the split seam particles; intact skin is one sheet and has none.
        // Split particle pairs (seam particle, its duplicate) in incision order, for the app's gape export.
        public IReadOnlyList<int2> SplitPairs=>pairs;
        public float Gape(){if(!cut)return 0;float g=0;foreach(var p in pairs)g=math.max(g,math.distance(world.positions[p.x],world.positions[p.y]));return g;}
        public void Dispose()=>world.Dispose();
    }
}
