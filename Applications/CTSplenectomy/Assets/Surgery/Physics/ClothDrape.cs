using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Jobs;
using UnityEngine;

namespace DCL.SoftTissue
{
    // Drape settle (user decision 2026-11-19: the cloth and the patient follow ordinary physics). A sheet of its real fabric size starts
    // flat above the support and falls under gravity; PBD distance edges along the weave keep it from stretching, softer diagonal edges
    // resist shear, skip-one edges resist bending, a heightfield contact with position-based Coulomb friction holds it on the patient and table, and the clamped window
    // edge is pinned. Many small substeps with few iterations each; sequential Gauss-Seidel, so the result is deterministic.
    // The sheet is simulated on a uniform grid of drape.cloth.sim_spacing over its flat footprint and the display mesh is interpolated from it.
    // Self-collision (issue #196, user decision 2026-12-11): particles of one sheet that are not near each other in the flat fabric
    // keep drape.cloth.self_distance apart, so a fold cannot pass through itself. Candidate pairs come from a spatial hash once per substep.
    // ponytail: particle-particle only; a fold that crosses by more than self_distance in one substep, or edges crossing between
    // particles, are missed. Add edge-edge or continuous tests if crossings still show.
    // Engineering solver; parameters are drape.cloth.* in SurgeryProfile.json, not fabric calibration. clinicalValidation=false.
    public static class ClothDrape
    {
        public struct Settings{public float gravity,duration,bend,shear,compress,damping,friction,cell,spacing,strainLimit,ply,self,tentWidth,tentSlope,shearLock;public int substeps,iterations;}
        // Rise of a closed hem over the line under it (edge: flat points in order, height: the line at each): the line averaged over reach (m) along the
        // hem, then lifted as evenly where it would cut into a bump. Dips shorter than reach are bridged, long bends are followed.
        internal static float[] HemRise(Vector2[] edge,float[] height,float reach)
        {
            int n=edge.Length;var along=new float[n];float round=0;for(int i=0;i<n;i++){along[i]=round;round+=Vector2.Distance(edge[i],edge[(i+1)%n]);}
            float Apart(int i,int j){float d=Mathf.Abs(along[i]-along[j]);return Mathf.Min(d,round-d);}
            float[] Average(float[] of){var mean=new float[n];for(int i=0;i<n;i++){float sum=0,all=0;for(int j=0;j<n;j++){float d=Apart(i,j)/(reach/2),w=Mathf.Exp(-d*d/2);sum+=w*of[j];all+=w;}mean[i]=sum/all;}return mean;}
            var line=Average(height);var lack=new float[n];for(int i=0;i<n;i++)for(int j=0;j<n;j++)if(Apart(i,j)<=reach/2)lack[i]=Mathf.Max(lack[i],height[j]-line[j]);
            lack=Average(lack);var rise=new float[n];for(int i=0;i<n;i++)rise[i]=Mathf.Max(0,line[i]+lack[i]-height[i]);return rise;
        }
        // Height over a world xz grid. Cells without support hold Floor, so cloth hangs freely there and the drop is a wall at the cell edge.
        public sealed class HeightGrid
        {
            public const float Floor=-10;
            public readonly float x0,z0,cell;public readonly int nx,nz;public readonly float[] h;
            public HeightGrid(float minX,float minZ,float maxX,float maxZ,float cellSize)
            {
                if(!(cellSize>0)||!(maxX>minX)||!(maxZ>minZ))throw new ArgumentException("Invalid cloth height grid");
                x0=minX;z0=minZ;cell=cellSize;nx=Mathf.CeilToInt((maxX-minX)/cell)+1;nz=Mathf.CeilToInt((maxZ-minZ)/cell)+1;h=new float[nx*nz];for(int i=0;i<h.Length;i++)h[i]=Floor;
            }
            public HeightGrid(HeightGrid g){x0=g.x0;z0=g.z0;cell=g.cell;nx=g.nx;nz=g.nz;h=(float[])g.h.Clone();}
            public float X(int i)=>x0+i*cell;public float Z(int k)=>z0+k*cell;
            // Rows in parallel (start-up stage 3): height must be safe to call from several threads.
            public void Fill(Func<float,float,float> height){System.Threading.Tasks.Parallel.For(0,nz,k=>{for(int i=0;i<nx;i++){float y=height(X(i),Z(k));h[k*nx+i]=float.IsFinite(y)?Mathf.Max(y,Floor):Floor;}});}
            public static bool Supported(float y)=>y>Floor+1;
            // Grows the support sideways by at least margin (square window, whole cells): each cell takes the highest cell within reach.
            public void Widen(float margin)
            {
                int r=Mathf.CeilToInt(margin/cell-1e-4f);var row=new float[h.Length];
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++){float m=Floor;for(int a=Mathf.Max(0,i-r);a<=Mathf.Min(nx-1,i+r);a++)m=Mathf.Max(m,h[k*nx+a]);row[k*nx+i]=m;}
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++){float m=Floor;for(int b=Mathf.Max(0,k-r);b<=Mathf.Min(nz-1,k+r);b++)m=Mathf.Max(m,row[b*nx+i]);h[k*nx+i]=m;}
            }
            // A sheet spans outward from a part narrower than width (an upright paw, an ear) instead of hanging straight down around it, which
            // left spires at the table corners (#225 review D3). Narrow parts are what a square opening of that width removes; from each of them
            // the support falls off as a cone of the given slope with a tip rounded over width/4. Wider parts (trunk, thigh, table) keep their shape.
            // Reach 2.5 widths: beyond it the cone is below any hem on this table.
            public void Tent(float width,float slope)
            {
                if(width<=0)return;
                int r=Mathf.CeilToInt(width/2/cell),reach=Mathf.CeilToInt(2.5f*width/cell);float round=width/4;
                float[] Slide(float[] a,int radius,bool max)
                {
                    float[] Pass(float[] q,bool rows){var o=new float[q.Length];System.Threading.Tasks.Parallel.For(0,nz,k=>{for(int i=0;i<nx;i++){float m=q[k*nx+i];int c=rows?i:k,n=rows?nx:nz;for(int j=Mathf.Max(0,c-radius);j<=Mathf.Min(n-1,c+radius);j++){float y=rows?q[k*nx+j]:q[j*nx+i];m=max?Mathf.Max(m,y):Mathf.Min(m,y);}o[k*nx+i]=m;}});return o;}
                    return Pass(Pass(a,true),false);
                }
                var open=Slide(Slide(h,r,false),r,true);var fall=new float[(reach+1)*(reach+1)];
                for(int b=0;b<=reach;b++)for(int a=0;a<=reach;a++){float d2=(a*a+b*b)*cell*cell;fall[b*(reach+1)+a]=a*a+b*b>reach*reach?float.PositiveInfinity:slope*(Mathf.Sqrt(d2+round*round)-round);}
                var tips=new List<int>();for(int i=0;i<h.Length;i++)if(Supported(h[i])&&h[i]-open[i]>round)tips.Add(i);
                var from=(float[])h.Clone();
                System.Threading.Tasks.Parallel.For(0,nz,k=>{foreach(int t in tips){int tk=t/nx,ti=t%nx,b=Mathf.Abs(tk-k);if(b>reach)continue;for(int i=Mathf.Max(0,ti-reach);i<=Mathf.Min(nx-1,ti+reach);i++){float y=from[t]-fall[b*(reach+1)+Mathf.Abs(ti-i)];if(y>h[k*nx+i])h[k*nx+i]=y;}}});
            }
            // Identifies the grid's heights in a cache key.
            public string Hash(){var bytes=new byte[h.Length*4];Buffer.BlockCopy(h,0,bytes,0,bytes.Length);using var sha=SHA256.Create();return Convert.ToBase64String(sha.ComputeHash(bytes));}
            // Takes the higher of this grid and other, which must have the same layout.
            public void Max(HeightGrid other){for(int i=0;i<h.Length;i++)h[i]=Mathf.Max(h[i],other.h[i]);}
            public float Sample(float x,float z)=>Sample(h,nx,nz,x0,z0,cell,x,z);
            internal static float Sample(IReadOnlyList<float> h,int nx,int nz,float x0,float z0,float cell,float x,float z)
            {
                float fx=Mathf.Clamp((x-x0)/cell,0,nx-1.0001f),fz=Mathf.Clamp((z-z0)/cell,0,nz-1.0001f);int i=(int)fx,k=(int)fz;fx-=i;fz-=k;int a=k*nx+i;
                return Mathf.Lerp(Mathf.Lerp(h[a],h[a+1],fx),Mathf.Lerp(h[a+nx],h[a+nx+1],fx),fz);
            }
            // Support for one sheet: the patient/table base raised by its layer offset, and every earlier sheet raised by one ply.
            // offset and share are given per point (x,z); share (0 to 1) is how much of the rise from the base onto the earlier sheets applies.
            public HeightGrid Layer(Func<float,float,float> offset,HeightGrid cover,float ply,Func<float,float,float> share)
            {
                var g=new HeightGrid(this);
                for(int i=0;i<h.Length;i++)
                {
                    float x=x0+i%nx*cell,z=z0+i/nx*cell,y=Supported(h[i])?h[i]+offset(x,z):Floor;
                    if(Supported(cover.h[i])){float over=cover.h[i]+ply;y=Mathf.Max(y,Supported(y)?Mathf.Lerp(y,over,share(x,z)):over);}
                    g.h[i]=y;
                }
                return g;
            }
            // Max-rasterises points into the grid, widened by one cell so the gaps between display vertices stay covered.
            public void Raise(Vector3[] points)
            {
                var r=new float[h.Length];for(int i=0;i<r.Length;i++)r[i]=Floor;
                foreach(var p in points){int i=Mathf.RoundToInt((p.x-x0)/cell),k=Mathf.RoundToInt((p.z-z0)/cell);if(i>=0&&i<nx&&k>=0&&k<nz)r[k*nx+i]=Mathf.Max(r[k*nx+i],p.y);}
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++){float m=Floor;for(int dk=-1;dk<=1;dk++)for(int di=-1;di<=1;di++){int a=i+di,b=k+dk;if(a>=0&&a<nx&&b>=0&&b<nz)m=Mathf.Max(m,r[b*nx+a]);}h[k*nx+i]=Mathf.Max(h[k*nx+i],m);}
            }
        }
        // Display vertices interpolated between simulated particles can dip under what they lie on; need(k) is the rise vertex k requires.
        // The rise is applied as a smooth bump (the largest need within two vertices, averaged over two vertices), which never falls below
        // a vertex's own need, rather than vertex by vertex, which would leave spikes. Returns how many vertices needed a rise.
        public static int Lift(Vector3[] vertices,int n,Func<int,float> need,bool ring=false)
        {
            // ring: the first and last columns are the same fabric line, so the neighbourhood wraps across that seam.
            int period=n-1;int Col(int j)=>ring?((j%period)+period)%period:j;
            // need runs in parallel (start-up stage 3): it must be safe to call from several threads.
            var want=new float[n*n];System.Threading.Tasks.Parallel.For(0,want.Length,k=>want[k]=Mathf.Max(0,need(k)));int count=0;foreach(float w in want)if(w>0)count++;
            if(count==0)return 0;const int r=2;var wide=new float[want.Length];
            for(int a=0;a<n;a++)for(int b=0;b<n;b++){float m=0;for(int i=Mathf.Max(0,a-r);i<=Mathf.Min(n-1,a+r);i++)for(int j=b-r;j<=b+r;j++){if(!ring&&(j<0||j>=n))continue;m=Mathf.Max(m,want[i*n+Col(j)]);}wide[a*n+b]=m;}
            for(int a=0;a<n;a++)for(int b=0;b<n;b++){float sum=0;int c=0;for(int i=Mathf.Max(0,a-r);i<=Mathf.Min(n-1,a+r);i++)for(int j=b-r;j<=b+r;j++){if(!ring&&(j<0||j>=n))continue;sum+=wide[i*n+Col(j)];c++;}vertices[a*n+b].y+=Mathf.Max(want[a*n+Col(b)],sum/c);}
            return count;
        }
        // Per-vertex rise so no display quad dips below need(x,z) at its centre or edge midpoints. A part narrower than the grid (a toe pad,
        // #298) can stand between four vertices that each clear it; Lift only sees the vertices. Feed the result to Lift so the rise is smoothed.
        // floor runs in parallel: it must be safe to call from several threads.
        public static float[] QuadShortfall(Vector3[] v,int n,Func<float,float,float> floor)
        {
            var quad=new float[(n-1)*(n-1)];
            System.Threading.Tasks.Parallel.For(0,quad.Length,q=>
            {
                int a=q/(n-1),b=q%(n-1);Vector3 p00=v[a*n+b],p01=v[a*n+b+1],p10=v[(a+1)*n+b],p11=v[(a+1)*n+b+1];float worst=0;
                foreach(var (s,t) in new[]{(0.5f,0.5f),(0.5f,0f),(0f,0.5f),(1f,0.5f),(0.5f,1f)})
                {
                    var p=Vector3.Lerp(Vector3.Lerp(p00,p01,t),Vector3.Lerp(p10,p11,t),s);float f=floor(p.x,p.z);
                    if(float.IsFinite(f))worst=Mathf.Max(worst,f-p.y);
                }
                quad[q]=worst;
            });
            var rise=new float[v.Length];
            for(int q=0;q<quad.Length;q++)if(quad[q]>0){int a=q/(n-1),b=q%(n-1);foreach(int k in new[]{a*n+b,a*n+b+1,(a+1)*n+b,(a+1)*n+b+1})rise[k]=Mathf.Max(rise[k],quad[q]);}
            return rise;
        }
        // Outward normals of an n-by-n display grid, signed so the highest vertex faces up (the patient side is underneath).
        public static Vector3[] GridNormals(Vector3[] v,int n)
        {
            var nr=new Vector3[v.Length];int top=0;for(int k=1;k<v.Length;k++)if(v[k].y>v[top].y)top=k;
            for(int a=0;a<n;a++)for(int b=0;b<n;b++){var du=v[a*n+Mathf.Min(b+1,n-1)]-v[a*n+Mathf.Max(b-1,0)];var dv=v[Mathf.Min(a+1,n-1)*n+b]-v[Mathf.Max(a-1,0)*n+b];nr[a*n+b]=Vector3.Cross(dv,du).normalized;}
            if(nr[top].y<0)for(int k=0;k<nr.Length;k++)nr[k]=-nr[k];
            return nr;
        }
        // The height-grid lift cannot see where a later sheet hangs beside an earlier one on the flank (the grid holds the earlier
        // skirt's top), so the later sheet can pass through it and the earlier cloth shows as dark dots along the seam (issue #200).
        // Each display vertex within reach of an earlier sheet's surface but less than ply in front of it moves out along that surface's
        // normal to ply in front, applied as the same smooth bump as Lift (topped up along each vertex's own direction). reach: twice the earlier grid's median edge, the search radius
        // that always finds a covering vertex; deeper than reach behind the surface is not this sheet's overlap. side (0.75 reach, 1.5 median edges): a nearest point farther than this
        // across the surface is past the earlier sheet's free edge, where moving would raise a step (engineering assumption, issue #200). Returns how many moved.
        // held(k): a clamped vertex (the fenestrated window ring) stays where it was laid; its neighbours still move, eased by the blur.
        // share(k), 0 to 1: how much of its push a vertex takes.
        public static int Separate(Vector3[] vertices,int n,bool ring,IReadOnlyList<(Vector3[] v,Vector3[] nr)> earlier,float ply,Func<int,bool> held=null,Func<int,float> share=null)
        {
            if(earlier.Count==0)return 0;
            var pts=new List<Vector3>();var nrm=new List<Vector3>();var edges=new List<float>();
            foreach(var (v,nr) in earlier){pts.AddRange(v);nrm.AddRange(nr);int m=Mathf.RoundToInt(Mathf.Sqrt(v.Length));for(int k=0;k+1<v.Length;k+=7)if((k+1)%m!=0)edges.Add((v[k+1]-v[k]).magnitude);}
            edges.Sort();float reach=2*edges[edges.Count/2],side=0.75f*reach;var cells=new Dictionary<Vector3Int,List<int>>();
            Vector3Int C(Vector3 q)=>new Vector3Int(Mathf.FloorToInt(q.x/reach),Mathf.FloorToInt(q.y/reach),Mathf.FloorToInt(q.z/reach));
            for(int i=0;i<pts.Count;i++){var c=C(pts[i]);if(!cells.TryGetValue(c,out var l))cells[c]=l=new List<int>();l.Add(i);}
            // Only earlier cloth that faces the same way counts: where an earlier sheet lies folded, the inner faces of the fold point sideways or
            // back, and pushing along them folded this sheet over itself (golden full drape beside the window, 2026-12-24).
            var here=GridNormals(vertices,n);
            // Each vertex's own search only reads, so they run in parallel (start-up stage 3).
            var want=new Vector3[vertices.Length];var pushed=new bool[vertices.Length];
            System.Threading.Tasks.Parallel.For(0,vertices.Length,k=>
            {
                if(held!=null&&held(k))return;
                var q=vertices[k];var c=C(q);int best=-1;float bd=reach*reach;
                for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)for(int dz=-1;dz<=1;dz++)if(cells.TryGetValue(c+new Vector3Int(dx,dy,dz),out var l))foreach(int i in l){float d2=(pts[i]-q).sqrMagnitude;if(d2<bd&&Vector3.Dot(nrm[i],here[k])>0){bd=d2;best=i;}}
                if(best<0)return;var dq=q-pts[best];float d=Vector3.Dot(dq,nrm[best]);
                if((dq-nrm[best]*d).magnitude>side)return;  // beside the earlier sheet's free edge, not over it
                if(d<ply&&d>-reach){want[k]=nrm[best]*(ply-d);pushed[k]=true;}
            });
            int count=0;foreach(bool p in pushed)if(p)count++;
            // The reverse: an earlier vertex between this sheet's vertices can still poke through a coarser or flatter triangle here,
            // which shows as the same dots; its nearest vertex here moves out along this sheet's normal to ply in front of it.
            var mine=new Dictionary<Vector3Int,List<int>>();
            for(int k=0;k<vertices.Length;k++){var c=C(vertices[k]);if(!mine.TryGetValue(c,out var l))mine[c]=l=new List<int>();l.Add(k);}
            for(int i=0;i<pts.Count;i++)
            {
                var p=pts[i];var c=C(p);int best=-1;float bd=reach*reach;
                for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)for(int dz=-1;dz<=1;dz++)if(mine.TryGetValue(c+new Vector3Int(dx,dy,dz),out var l))foreach(int k in l){float d2=(vertices[k]-p).sqrMagnitude;if(d2<bd){bd=d2;best=k;}}
                if(best<0||held!=null&&held(best))continue;var dp=p-vertices[best];float e=Vector3.Dot(dp,here[best]);
                if((dp-here[best]*e).magnitude>side||e<=-ply||e>=reach)continue;
                var w=here[best]*(e+ply);if(w.sqrMagnitude>want[best].sqrMagnitude){if(want[best]==Vector3.zero)count++;want[best]=w;}
            }
            if(share!=null)for(int k=0;k<want.Length;k++)want[k]*=share(k);
            if(count==0)return 0;int period=n-1;int Col(int j)=>ring?((j%period)+period)%period:j;const int r=2;var wide=new Vector3[want.Length];
            for(int a=0;a<n;a++)for(int b=0;b<n;b++){var m=Vector3.zero;for(int i=Mathf.Max(0,a-r);i<=Mathf.Min(n-1,a+r);i++)for(int j=b-r;j<=b+r;j++){if(!ring&&(j<0||j>=n))continue;var w=want[i*n+Col(j)];if(w.sqrMagnitude>m.sqrMagnitude)m=w;}wide[a*n+b]=m;}
            for(int a=0;a<n;a++)for(int b=0;b<n;b++){if(held!=null&&held(a*n+b))continue;var sum=Vector3.zero;int cnt=0;for(int i=Mathf.Max(0,a-r);i<=Mathf.Min(n-1,a+r);i++)for(int j=b-r;j<=b+r;j++){if(!ring&&(j<0||j>=n))continue;sum+=wide[i*n+Col(j)];cnt++;}
                var own=want[a*n+Col(b)];var avg=sum/cnt;
                // Within the blur radius of a held vertex the neighbours' spread push fades to it over the same r, so the cloth bends up
                // from the clamped ring instead of folding hard one row out (Pharaoh cranial-lateral crease, #273 follow-up).
                if(held!=null){int near=r+1;for(int i=Mathf.Max(0,a-r);i<=Mathf.Min(n-1,a+r);i++)for(int j=b-r;j<=b+r;j++){if(!ring&&(j<0||j>=n))continue;if(held(i*n+Col(j)))near=Mathf.Min(near,Mathf.Max(Mathf.Abs(i-a),Mathf.Abs(j-b)));}avg*=(float)near/(r+1);}
                float need=own.magnitude;if(need>0){var dir=own/need;avg+=dir*Mathf.Max(0,need-Vector3.Dot(avg,dir));}vertices[a*n+b]+=avg;}  // never less than its own need along its own direction
            return count;
        }
        // A display column can be coarser than the simulation grid and catch one side of a thin diagonal ridge, which shows as a
        // one-column fin with a cliff on one side (issue #189, Pharaoh caudal drape corner). A vertex that stands above both neighbours
        // across the columns is part of a fin; a fold two or more columns wide keeps its height. A fin that hangs free anywhere along its
        // column (floor(k) is negative infinity: nothing under it) drops to the higher neighbour over its whole length, but never below
        // floor(k), the height of what lies under it. Dropped only where it hangs free, it ended in a 13 mm step, which showed as a dark
        // diamond (Pharaoh full drape, 2026-12-24). A fin that is supported all along is the crest over a leg or the nose, and stays.
        // Returns how many vertices dropped.
        public static int Unpeak(Vector3[] vertices,int n,Func<int,float> floor,bool ring=false)
        {
            int period=ring?n-1:n,count=0;var side=new float[n*n];
            for(int a=0;a<n;a++)for(int b=0;b<n;b++)side[a*n+b]=!ring&&(b==0||b==n-1)?float.PositiveInfinity:Mathf.Max(vertices[a*n+(b+period-1)%period].y,vertices[a*n+(b+1)%period].y);
            for(int b=0;b<period;b++)for(int a=0;a<n;a++)
            {
                int from=a;bool free=false;for(;a<n&&vertices[a*n+b].y>side[a*n+b];a++)free|=float.IsNegativeInfinity(floor(a*n+b));
                if(free)for(int k=from;k<a;k++){int i=k*n+b;float to=Mathf.Max(side[i],floor(i));if(vertices[i].y>to){vertices[i].y=to;count++;}}
            }
            if(ring)for(int a=0;a<n;a++)vertices[a*n+n-1].y=vertices[a*n].y;
            return count;
        }
        // The window ring (row 0) is clamped, but the free cloth next to it can slide inward over it on a steep flank and fold back across the
        // window (Pharaoh breed-size fit, up to 5 mm on the spleen side). Down each column, the vertices that lie on the window's side of the ring,
        // along the ring's own outward direction, are spread evenly between the ring and the first vertex outside it. The caller restores the
        // clearance. Returns how many vertices moved.
        public static int OpenRim(Vector3[] vertices,int n)
        {
            int count=0;var centre=Vector3.zero;for(int b=0;b<n-1;b++)centre+=vertices[b];centre/=n-1;
            for(int b=0;b<n;b++)
            {
                var rim=vertices[b];var o=rim-centre;o.y=0;o.Normalize();
                int a=1;while(a<n-1&&Vector3.Dot(vertices[a*n+b]-rim,o)<=0)a++;
                for(int k=1;k<a;k++){vertices[k*n+b]=Vector3.Lerp(rim,vertices[a*n+b],(float)k/a);count++;}
            }
            return count;
        }
        // Settles a display mesh in place. The cloth is simulated on its own uniform grid over the sheet's flat footprint (the vertex xz
        // positions at entry are the flat fabric layout), so a sheet whose display grid is uneven, such as the oval-window ring, still
        // settles evenly; each display vertex then takes the settled grid at its flat position. pinned(x,z) marks the clamped fabric
        // (kept where it was laid, at layout(x,z) for grid particles); pinned display vertices are left unchanged.
        public static (float max,float p99) Settle(Vector3[] vertices,Func<float,float,bool> pinned,Func<float,float,float> layout,HeightGrid support,Settings s)
        {using(var run=Begin(vertices,pinned,layout,support,s))return run.Complete();}
        // Schedules the settle on a worker, so sheets that cannot touch each other settle at the same time.
        public static Pending Begin(Vector3[] vertices,Func<float,float,bool> pinned,Func<float,float,float> layout,HeightGrid support,Settings s,Cache cache=null,string passes="")
        {
            if(!(s.spacing>0)||!(s.duration>0)||s.substeps<1||s.iterations<1||!(s.gravity>0)||!(s.bend>=0&&s.bend<=1)||!(s.shear>=0&&s.shear<=1)||!(s.compress>=0&&s.compress<=1)||!(s.damping>=0&&s.damping<1)||!(s.friction>=0)||!(s.self>=0&&s.self<s.spacing*2)||!(s.shearLock>0&&s.shearLock<90))throw new ArgumentException("Invalid cloth settings");
            float minX=float.PositiveInfinity,maxX=float.NegativeInfinity,minZ=float.PositiveInfinity,maxZ=float.NegativeInfinity;
            foreach(var v in vertices){minX=Mathf.Min(minX,v.x);maxX=Mathf.Max(maxX,v.x);minZ=Mathf.Min(minZ,v.z);maxZ=Mathf.Max(maxZ,v.z);}
            int nx=Mathf.Max(2,Mathf.CeilToInt((maxX-minX)/s.spacing)+1),nz=Mathf.Max(2,Mathf.CeilToInt((maxZ-minZ)/s.spacing)+1);
            float dx=(maxX-minX)/(nx-1),dz=(maxZ-minZ)/(nz-1);string key=cache==null?null:Cache.Key(vertices,minX,minZ,nx,nz,dx,dz,pinned,layout,support,s,passes);
            if(cache!=null&&cache.TryGet(key,vertices.Length,out var hit))return new Pending(hit,vertices,key);
            var grid=Build(minX,minZ,nx,nz,dx,dz,pinned,layout,support,s);
            return new Pending(grid,grid.job.Schedule(),vertices,pinned,cache,key);
        }
        internal sealed class Sheet:IDisposable
        {
            public SettleJob job;public float x0,z0,dx,dz;public int nx,nz,structural;public List<int2> edges;public List<float> rest;
            public (float max,float p99) Strain(float3[] p){var q=new float[structural];for(int e=0;e<structural;e++)q[e]=(math.distance(p[edges[e].x],p[edges[e].y])-rest[e])/rest[e];Array.Sort(q);return (q[structural-1],q[structural*99/100]);}
            public void Dispose(){job.p.Dispose();job.w.Dispose();job.edges.Dispose();job.rest.Dispose();job.stiff.Dispose();job.grid.Dispose();job.tether.Dispose();job.reach.Dispose();}
        }
        static Sheet Build(float x0,float z0,int nx,int nz,float dx,float dz,Func<float,float,bool> pinned,Func<float,float,float> layout,HeightGrid support,Settings s)
        {
            int count=nx*nz;var flat=new float2[count];var start=new float3[count];var mass=new float[count];
            for(int j=0;j<nz;j++)for(int i=0;i<nx;i++){int k=j*nx+i;float x=x0+i*dx,z=z0+j*dz;flat[k]=new float2(x,z);bool pin=pinned(x,z);mass[k]=pin?0:1;start[k]=new float3(x,pin?layout(x,z):0,z);}
            // Free particles start flat just above the highest support or pinned point under the sheet and fall from there.
            float top=float.NegativeInfinity;for(int k=0;k<count;k++)top=Mathf.Max(top,mass[k]==0?start[k].y:support.Sample(flat[k].x,flat[k].y));
            for(int k=0;k<count;k++)if(mass[k]!=0)start[k].y=top+support.cell;
            var edges=new List<int2>();var rest=new List<float>();var stiff=new List<float>();
            void Edge(int i0,int j0,int i1,int j1,float k)
            {
                if(i1<0||i1>=nx||j1<0||j1>=nz)return;int a=j0*nx+i0,b=j1*nx+i1;if(mass[a]+mass[b]==0)return;
                edges.Add(new int2(a,b));rest.Add(math.distance(flat[a],flat[b]));stiff.Add(k);
            }
            for(int j=0;j<nz;j++)for(int i=0;i<nx;i++){Edge(i,j,i+1,j,1);Edge(i,j,i,j+1,1);}
            int structural=edges.Count;float minRest=Mathf.Min(dx,dz);
            float bend=1-Mathf.Pow(1-s.bend,1f/s.iterations);
            // Woven fabric shears easily but not freely: diagonal edges at drape.cloth.shear_stiffness (per substep). Fully stiff diagonals lock the
            // sheet flat over a dome (it tents instead of draping); free shear lets a corner reach further than its fabric.
            float shear=1-Mathf.Pow(1-s.shear,1f/s.iterations);for(int j=0;j<nz;j++)for(int i=0;i<nx;i++){Edge(i,j,i+1,j+1,shear);Edge(i+1,j,i,j+1,shear);}   // the bend setting is per substep, independent of the pass count (Mueller et al. 2007)
            // Threads that turn against each other jam at the locking angle (drape.cloth.shear_lock_angle). Without that limit a hem lying on the table
            // sheared until its threads ran almost parallel, which showed as a comb with dark slits (golden caudal drape, #339).
            float turn=Mathf.Sin(s.shearLock*Mathf.Deg2Rad);
            int weave=edges.Count;for(int j=0;j<nz;j++)for(int i=0;i<nx;i++){Edge(i,j,i+2,j,bend);Edge(i,j,i,j+2,bend);}
            // Long-range tethers: a free particle never gets further from its nearest pinned particle than their distance in the flat fabric,
            // so the weight of the sheet hanging from the clamped edge cannot accumulate stretch along it.
            var tether=new int[count];var reach=new float[count];var pins=new List<int>();for(int k=0;k<count;k++)if(mass[k]==0)pins.Add(k);
            for(int k=0;k<count;k++){tether[k]=-1;reach[k]=float.PositiveInfinity;if(mass[k]==0)continue;foreach(int p in pins){float d=math.distance(flat[k],flat[p]);if(d<reach[k]){reach[k]=d;tether[k]=p;}}}
            var job=new SettleJob{p=new NativeArray<float3>(start,Allocator.Persistent),w=new NativeArray<float>(mass,Allocator.Persistent),edges=new NativeArray<int2>(edges.ToArray(),Allocator.Persistent),rest=new NativeArray<float>(rest.ToArray(),Allocator.Persistent),stiff=new NativeArray<float>(stiff.ToArray(),Allocator.Persistent),
                grid=new NativeArray<float>(support.h,Allocator.Persistent),tether=new NativeArray<int>(tether,Allocator.Persistent),reach=new NativeArray<float>(reach,Allocator.Persistent),
                x0=support.x0,z0=support.z0,cell=support.cell,nx=support.nx,nz=support.nz,gravity=s.gravity,h=s.duration/s.substeps,damping=s.damping,friction=s.friction,substeps=s.substeps,iterations=s.iterations,maxTravel=minRest/2,self=s.self,cols=nx,weave=weave,diagonals=structural,shortest=Mathf.Sqrt(1-turn),longest=Mathf.Sqrt(1+turn),compress=1-Mathf.Pow(1-s.compress,1f/s.iterations)};   // a particle moves at most half the shortest edge per substep, so it cannot jump through a neighbour
            return new Sheet{job=job,x0=x0,z0=z0,dx=dx,dz=dz,nx=nx,nz=nz,structural=structural,edges=edges,rest=rest};
        }
        public sealed class Pending:IDisposable
        {
            readonly Sheet grid;JobHandle handle;readonly Vector3[] vertices;readonly Func<float,float,bool> pinned;bool done;readonly Cache cache;readonly string key;readonly Cache.Entry hit;(float max,float p99) strain;
            // A cached sheet comes back finished: Complete returns the vertices that Store recorded, after the caller's own corrections.
            public bool Cached=>hit!=null;
            // Records the vertices as they are now; call it once the caller has finished with them. Does nothing unless the cache records.
            public void Store(){if(hit==null)cache?.Store(key,vertices,strain.max,strain.p99);}
            internal Pending(Sheet sheet,JobHandle h,Vector3[] v,Func<float,float,bool> pin,Cache c,string k){grid=sheet;handle=h;vertices=v;pinned=pin;cache=c;key=k;}
            internal Pending(Cache.Entry entry,Vector3[] v,string k){hit=entry;vertices=v;key=k;done=true;}
            public string KeyName=>key?.Substring(0,8);
            // Writes the settled sheet back and returns the largest and the 99th-percentile structural edge strain of the simulated grid.
            // rimFade > 0: the display mesh is a ring grid whose clamped first row runs between the simulated particles. Over a steep flank the
            // interpolated sheet can miss that line, which showed as a notch or a raised row around the window. Each column takes its rim's miss off again, fading out over rimFade of flat fabric.
            public (float max,float p99) Complete(float rimFade=0)
            {
                if(hit!=null){Array.Copy(hit.vertices,vertices,vertices.Length);return (hit.max,hit.p99);}
                handle.Complete();var settled=grid.job.p.ToArray();Dispose();
                foreach(var q in settled)if(!math.all(math.isfinite(q)))throw new InvalidOperationException("Cloth settle diverged");
                // Catmull-Rom across the 4x4 particles around the point: bilinear interpolation creased the display at every simulated
                // row, which showed as terraced bands on hanging cloth.
                Vector3 At(Vector3 v)
                {
                    float u=Mathf.Clamp((v.x-grid.x0)/grid.dx,0,grid.nx-1),w=Mathf.Clamp((v.z-grid.z0)/grid.dz,0,grid.nz-1);int i=Mathf.Min((int)u,grid.nx-2),j=Mathf.Min((int)w,grid.nz-2);u-=i;w-=j;
                    var wu=CatmullRom(u);var ww=CatmullRom(w);float3 sum=0;
                    for(int b=0;b<4;b++){int row=Mathf.Clamp(j-1+b,0,grid.nz-1);float3 line=0;for(int a=0;a<4;a++)line+=wu[a]*settled[row*grid.nx+Mathf.Clamp(i-1+a,0,grid.nx-1)];sum+=ww[b]*line;}
                    return sum;
                }
                int columns=rimFade>0?Mathf.RoundToInt(Mathf.Sqrt(vertices.Length)):0;var miss=new Vector3[columns];for(int b=0;b<columns;b++)miss[b]=At(vertices[b])-vertices[b];
                for(int k=0;k<vertices.Length;k++)
                {
                    var v=vertices[k];if(pinned(v.x,v.z))continue;
                    vertices[k]=At(v);if(columns==0)continue;
                    var rim=vertices[k%columns];float d=new Vector2(v.x-rim.x,v.z-rim.z).magnitude;if(d<rimFade)vertices[k]-=miss[k%columns]*(1-Mathf.SmoothStep(0,1,d/rimFade));
                }
                strain=grid.Strain(settled);return strain;
            }
            public void Dispose(){if(done)return;done=true;handle.Complete();grid.Dispose();}
            static float4 CatmullRom(float t){float t2=t*t,t3=t2*t;return new float4(-t3+2*t2-t,3*t3-5*t2+2,-3*t3+4*t2+t,t3-t2)*0.5f;}
        }
        // Offline settle cache (user request 2026-11-19): the finished display vertices of each sheet are stored in
        // Resources/DrapeClothCache.bytes under a SHA-256 key of everything the settle reads (solver version, settings, flat layout, support
        // heights, pinned fabric and its laid height) and of what the caller's later passes read (passes: their version, constants and the patient
        // and table heights every drape.cloth.grid_cell). Finished means after those passes, so a cached start skips them. A different key
        // settles in full. Later drapes settle over earlier ones, so their keys also change whenever an earlier sheet settles differently.
        // Bump Algorithm whenever Build or SettleJob changes, and ProcedureVisuals.DrapePasses whenever a pass there or Lift, Unpeak, Separate or
        // QuadShortfall changes, then regenerate into a new file with each patient build (golden and Pharaoh), so no unread entry stays:
        //   player -batchmode -nographics -surgeryWriteDrapeCache <file>   (settles every sheet, adds its entries to <file>, quits)
        // and copy <file> to Assets/Resources/DrapeClothCache.bytes. Writing again from builds that hold the cache and comparing the bytes
        // checks that the cache equals a fresh settle.
        public sealed class Cache
        {
            const string Algorithm="cloth-pbd-flatgrid.8",Magic="DCLCLOTH1";
            internal sealed class Entry{public string key;public Vector3[] vertices;public float max,p99;}
            readonly List<Entry> entries=new List<Entry>();readonly bool recording;
            Cache(bool record){recording=record;}
            // The cache read from a resource (null or empty bytes give an empty cache); a malformed resource is reported and ignored.
            public static Cache Read(byte[] bytes){var c=new Cache(false);if(bytes!=null&&bytes.Length>0&&!c.Load(bytes))Debug.LogWarning("DCL_DRAPE_CACHE MISS reason=format");return c;}
            // A recording cache never answers from what it holds; it keeps the entries already in path and adds every sheet it settles.
            public static Cache Recording(string path){var c=new Cache(true);if(File.Exists(path)&&!c.Load(File.ReadAllBytes(path)))throw new InvalidDataException("Drape cache file malformed: "+path);return c;}
            bool Load(byte[] bytes)
            {
                try
                {
                    using var r=new BinaryReader(new MemoryStream(bytes));if(r.ReadString()!=Magic)return false;int count=r.ReadInt32();
                    for(int e=0;e<count;e++){var entry=new Entry{key=r.ReadString(),max=r.ReadSingle(),p99=r.ReadSingle(),vertices=new Vector3[r.ReadInt32()]};DCL.Surgery.StartupCache.ReadInto(r,entry.vertices);entries.Add(entry);}
                    return true;
                }
                catch(EndOfStreamException){entries.Clear();return false;}
            }
            internal bool TryGet(string key,int count,out Entry hit)
            {
                hit=recording?null:entries.Find(e=>e.key==key&&e.vertices.Length==count);return hit!=null;
            }
            internal void Store(string key,Vector3[] vertices,float max,float p99){if(!recording)return;entries.RemoveAll(e=>e.key==key);entries.Add(new Entry{key=key,vertices=(Vector3[])vertices.Clone(),max=max,p99=p99});}
            public void Save(string path)
            {
                using(var w=new BinaryWriter(File.Create(path))){w.Write(Magic);w.Write(entries.Count);foreach(var e in entries){w.Write(e.key);w.Write(e.max);w.Write(e.p99);w.Write(e.vertices.Length);foreach(var v in e.vertices){w.Write(v.x);w.Write(v.y);w.Write(v.z);}}}
                Debug.Log("DCL_DRAPE_CACHE WRITTEN path="+path+" entries="+entries.Count);
            }
            internal static string Key(Vector3[] vertices,float x0,float z0,int nx,int nz,float dx,float dz,Func<float,float,bool> pinned,Func<float,float,float> layout,HeightGrid support,Settings s,string passes)
            {
                using var buffer=new MemoryStream();using var w=new BinaryWriter(buffer);
                w.Write(Algorithm);w.Write(passes);foreach(float f in new[]{s.gravity,s.duration,s.bend,s.shear,s.compress,s.damping,s.friction,s.cell,s.spacing,s.strainLimit,s.ply,s.self,s.tentWidth,s.tentSlope,s.shearLock})w.Write(f);w.Write(s.substeps);w.Write(s.iterations);
                w.Write(vertices.Length);foreach(var v in vertices){w.Write(v.x);w.Write(v.y);w.Write(v.z);w.Write(pinned(v.x,v.z));}
                w.Write(x0);w.Write(z0);w.Write(nx);w.Write(nz);w.Write(dx);w.Write(dz);
                for(int j=0;j<nz;j++)for(int i=0;i<nx;i++){float x=x0+i*dx,z=z0+j*dz;bool pin=pinned(x,z);w.Write(pin);if(pin)w.Write(layout(x,z));}
                w.Write(support.x0);w.Write(support.z0);w.Write(support.cell);w.Write(support.nx);w.Write(support.nz);w.Write(support.Hash());
                w.Flush();using var sha=SHA256.Create();return Convert.ToBase64String(sha.ComputeHash(buffer.GetBuffer(),0,(int)buffer.Length));
            }
        }
        // Deterministic float mode and synchronous compilation: the settled drape feeds the cloth height field and through it the spleen bed
        // cache key, which must match between the editor, the players and Mac and Windows. Indices are built above, so safety checks are off.
        [BurstCompile(FloatMode=FloatMode.Deterministic,CompileSynchronously=true,DisableSafetyChecks=true)]
        internal struct SettleJob:IJob
        {
            public NativeArray<float3> p;[ReadOnly]public NativeArray<float> w,rest,stiff,grid;[ReadOnly]public NativeArray<int2> edges;
            public float x0,z0,cell,gravity,h,damping,friction,maxTravel,self;public int cols,weave,diagonals;public float compress,shortest,longest;[ReadOnly]public NativeArray<int> tether;[ReadOnly]public NativeArray<float> reach;public int nx,nz,substeps,iterations;
            float Height(float x,float z)
            {
                float fx=math.clamp((x-x0)/cell,0,nx-1.0001f),fz=math.clamp((z-z0)/cell,0,nz-1.0001f);int i=(int)fx,k=(int)fz;fx-=i;fz-=k;int a=k*nx+i;
                return math.lerp(math.lerp(grid[a],grid[a+1],fx),math.lerp(grid[a+nx],grid[a+nx+1],fx),fz);
            }
            public void Execute()
            {
                int count=p.Length;var previous=new NativeArray<float3>(count,Allocator.Temp);var velocity=new NativeArray<float3>(count,Allocator.Temp);var normal=new NativeArray<float3>(count,Allocator.Temp);var depth=new NativeArray<float>(count,Allocator.Temp);
                // Spatial hash for self-collision: cells of reachSelf (a pair can close at most 2 maxTravel in one substep), counting-sorted
                // by bucket in particle order, so the pair list and its order are deterministic.
                int buckets=1;while(buckets<2*count)buckets<<=1;float reachSelf=self+2*maxTravel;
                var head=new NativeArray<int>(buckets+1,Allocator.Temp);var cursor=new NativeArray<int>(buckets,Allocator.Temp);var order=new NativeArray<int>(count,Allocator.Temp);
                var cellOf=new NativeArray<int3>(count,Allocator.Temp);var bucketOf=new NativeArray<int>(count,Allocator.Temp);var pairs=new NativeList<int2>(Allocator.Temp);var apart=new NativeList<float3>(Allocator.Temp);
                for(int step=0;step<substeps;step++)
                {
                    for(int i=0;i<count;i++){previous[i]=p[i];depth[i]=0;if(w[i]==0)continue;velocity[i]=(velocity[i]+new float3(0,-gravity*h,0))*(1-damping);p[i]+=velocity[i]*h;}
                    pairs.Clear();apart.Clear();
                    if(self>0)
                    {
                        for(int t=0;t<=buckets;t++)head[t]=0;
                        for(int i=0;i<count;i++){cellOf[i]=(int3)math.floor(p[i]/reachSelf);bucketOf[i]=(int)(math.hash(cellOf[i])&(uint)(buckets-1));head[bucketOf[i]+1]++;}
                        for(int t=0;t<buckets;t++){head[t+1]+=head[t];cursor[t]=head[t];}
                        for(int i=0;i<count;i++)order[cursor[bucketOf[i]]++]=i;
                        for(int i=0;i<count;i++)for(int o=0;o<27;o++)
                        {
                            var c=cellOf[i]+new int3(o%3-1,o/3%3-1,o/9-1);int b=(int)(math.hash(c)&(uint)(buckets-1));
                            for(int q=head[b];q<head[b+1];q++)
                            {
                                int j=order[q];if(j<=i||!math.all(cellOf[j]==c)||w[i]+w[j]==0)continue;
                                // Particles within two cells in the flat fabric are held by the weave, shear and bend edges instead.
                                if(math.abs(i%cols-j%cols)<=2&&math.abs(i/cols-j/cols)<=2)continue;
                                if(math.distancesq(p[i],p[j])>=reachSelf*reachSelf)continue;
                                // The side each particle was on at the start of the substep, so a pair that crossed during the prediction is pushed back.
                                var d0=previous[j]-previous[i];float l0=math.length(d0);pairs.Add(new int2(i,j));apart.Add(l0>1e-9f?d0/l0:new float3(0,1,0));
                            }
                        }
                    }
                    for(int it=0;it<iterations;it++)
                    {
                        // Alternate sweep direction, so a correction runs the whole length of a hanging sheet in one pass either way.
                        for(int k=0;k<edges.Length;k++)
                        {
                            int e=(it&1)==0?k:edges.Length-1-k;int a=edges[e].x,b=edges[e].y;var d=p[b]-p[a];float l=math.length(d),sum=w[a]+w[b];if(l<1e-9f||sum==0)continue;
                            // A diagonal edge beyond the locking angle comes back to it at full stiffness, then takes the soft shear correction.
                            if(e>=diagonals&&e<weave){float to=math.clamp(l,rest[e]*shortest,rest[e]*longest);if(to!=l){var back=d*((l-to)/l/sum);p[a]+=back*w[a];p[b]-=back*w[b];d=p[b]-p[a];l=math.length(d);}}
                            var move=d*((l-rest[e])/l*(e<weave&&l<rest[e]?stiff[e]*compress:stiff[e])/sum);p[a]+=move*w[a];p[b]-=move*w[b];
                        }
                        for(int i=0;i<count;i++){int j=tether[i];if(j<0)continue;var d=p[i]-p[j];float l=math.length(d);if(l>reach[i])p[i]=p[j]+d*(reach[i]/l);}
                        for(int k=0;k<pairs.Length;k++)
                        {
                            int a=pairs[k].x,b=pairs[k].y;var d=p[b]-p[a];float l=math.length(d);if(l>=self)continue;
                            float along=math.dot(d,apart[k]);bool same=along>0&&l>1e-9f;var dir=same?d/l:apart[k];float gap=same?l:along;
                            var move=dir*((gap-self)/(w[a]+w[b]));p[a]+=move*w[a];p[b]-=move*w[b];
                        }
                        // Contact pushes along the heightfield normal by the depth below a locally planar surface.
                        for(int i=0;i<count;i++)
                        {
                            if(w[i]==0)continue;var q=p[i];float under=Height(q.x,q.z)-q.y;if(under<=0)continue;
                            var n=math.normalize(new float3(-(Height(q.x+cell,q.z)-Height(q.x-cell,q.z))/(2*cell),1,-(Height(q.x,q.z+cell)-Height(q.x,q.z-cell))/(2*cell)));
                            float push=under*n.y;p[i]=q+n*push;normal[i]=n;depth[i]+=push;
                        }
                    }
                    // Coulomb friction on the velocity: the tangential speed of a particle in contact drops by friction times the normal speed
                    // the contact removed. Positions keep the constraint corrections, so friction slows sliding but never holds the sheet stretched.
                    for(int i=0;i<count;i++)
                    {
                        if(w[i]==0)continue;var v=(p[i]-previous[i])/h;
                        if(depth[i]>0){var n=normal[i];var t=v-n*math.dot(v,n);float l=math.length(t),limit=friction*depth[i]/h;v-=l<=limit?t:t*(limit/l);}
                        float speed=math.length(v)*h;if(speed>maxTravel)v*=maxTravel/speed;velocity[i]=v;
                    }
                }
            }
        }
    }
}
