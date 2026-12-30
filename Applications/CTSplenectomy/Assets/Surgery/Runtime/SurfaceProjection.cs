using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Triangle projection never writes source vertices. Explicit Refresh updates moved runtime clones only.
    public sealed class SurfaceProjection
    {
        readonly float cell;long nextTriangleOrder;bool boundsDirty=true;Vector2Int low,high;
        // Union old and new triangles to include vacated locations.
        // Changed bin ranges are kept as a list and folded into the set only when a caller asks, since most refreshes are never
        // queried per bin (H113: the per-triangle set inserts cost about 3 ms of each stage-13 skin refresh).
        readonly HashSet<Vector2Int> changedBins=new HashSet<Vector2Int>();readonly List<(Vector2Int lo,Vector2Int hi)> changedRanges=new List<(Vector2Int lo,Vector2Int hi)>();
        bool captureChanges,changeFull,changeAny,revisionAdvanced;long changeRevision;internal long ChangeRevision=>changeRevision;float changeMinX,changeMaxX,changeMinZ,changeMaxZ;
        // Changes add up over several captures until the drapes have taken them: letting go of the needle moves the skin twice before one drape refresh.
        internal void BeginChangeCapture(){captureChanges=true;revisionAdvanced=false;}
        internal void TakeChanges(){changeFull=changeAny=false;changedBins.Clear();changedRanges.Clear();}
        internal bool CapturedBinChanged(float x,float z)
        {
            if(changeFull)return true;
            if(changedRanges.Count>0)throw new InvalidOperationException("Changed skin bins are asked before they are gathered");
            return changedBins.Contains(Key(x,z));
        }
        // Writes the set that CapturedBinChanged only reads, so that several threads can ask it.
        internal void GatherChangedBins()
        {
            foreach(var (lo,hi) in changedRanges)for(int bz=lo.y;bz<=hi.y;bz++)for(int bx=lo.x;bx<=hi.x;bx++)changedBins.Add(new Vector2Int(bx,bz));changedRanges.Clear();
        }
        void AdvanceRevision(){if(!revisionAdvanced){checked{changeRevision++;}revisionAdvanced=true;}}
        internal (bool full,Rect? area) CapturedChanges=> (changeFull,changeAny?Rect.MinMaxRect(changeMinX,changeMinZ,changeMaxX,changeMaxZ):(Rect?)null);
        void CapturePoint(Vector3 p)
        {if(!float.IsFinite(p.x)||!float.IsFinite(p.z)){changeFull=true;return;}if(!changeAny){changeMinX=changeMaxX=p.x;changeMinZ=changeMaxZ=p.z;changeAny=true;}else{changeMinX=Mathf.Min(changeMinX,p.x);changeMaxX=Mathf.Max(changeMaxX,p.x);changeMinZ=Mathf.Min(changeMinZ,p.z);changeMaxZ=Mathf.Max(changeMaxZ,p.z);}}
        // lo/hi are the triangle's bin range, already computed by the caller.
        void CaptureTriangle(Vector3 a,Vector3 b,Vector3 c,Vector2Int lo,Vector2Int hi)
        {
            if(!captureChanges)return;AdvanceRevision();CapturePoint(a);CapturePoint(b);CapturePoint(c);if(changeFull)return;
            int last=changedRanges.Count-1;if(last<0||changedRanges[last].lo!=lo||changedRanges[last].hi!=hi)changedRanges.Add((lo,hi));
        }
        readonly Dictionary<MeshFilter,List<Triangle>> surfaces=new Dictionary<MeshFilter,List<Triangle>>();
        // Each surface as last taken. A vertex that has not moved in the mesh, under the same transform, keeps its place without a new transform.
        sealed class Taken{public Vector3[] local,world;public bool[] changed;public int[] indices;public Matrix4x4 frame;}
        readonly Dictionary<MeshFilter,Taken> takenSurfaces=new Dictionary<MeshFilter,Taken>();
        // Vertices as first added, and the surfaces that differ from them now. With none moved, every height equals the one first looked up.
        readonly Dictionary<MeshFilter,Vector3[]> firstVertices=new Dictionary<MeshFilter,Vector3[]>();readonly HashSet<MeshFilter> moved=new HashSet<MeshFilter>();internal bool AsFirstAdded=>moved.Count==0;
        static bool Same(Vector3[] a,Vector3[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(!a[i].Equals(b[i]))return false;return true;}
        readonly List<Vector3> vertexScratch=new List<Vector3>();
        // top, bottom: no triangle in the bin is higher or lower. They may stay too far apart after a triangle has moved, which only costs time.
        sealed class Bin:List<Triangle>{public float top=float.NegativeInfinity,bottom=float.PositiveInfinity;public void Reach(Triangle t){top=Mathf.Max(top,t.top);bottom=Mathf.Min(bottom,t.bottom);}}
        readonly Dictionary<Vector2Int,Bin> bins=new Dictionary<Vector2Int,Bin>();
        // The same bins in a plain table over the area they cover, for the height lookups. It is written only where bins are added and removed,
        // so several threads can read it. Bins spread too far for a table are looked up in the dictionary.
        const int MaximumTable=1<<20; // storage limit only
        Bin[] table=new Bin[0];int tableX,tableZ,tableWidth,tableDepth;
        Bin BinAt(float x,float z)
        {
            var key=Key(x,z);if(table==null)return bins.TryGetValue(key,out var bin)?bin:null;
            long column=(long)key.x-tableX,row=(long)key.y-tableZ;return column>=0&&column<tableWidth&&row>=0&&row<tableDepth?table[row*tableWidth+column]:null;
        }
        // After the dictionary has been changed. bin: null for a removed one.
        void Place(Vector2Int key,Bin bin)
        {
            if(table==null)return;long column=(long)key.x-tableX,row=(long)key.y-tableZ;
            if(column>=0&&column<tableWidth&&row>=0&&row<tableDepth){table[row*tableWidth+column]=bin;return;}
            // Outside: a larger table, with room to spare so that a surface added triangle by triangle does not enlarge it each time.
            bool empty=table.Length==0;long x0=empty?key.x:Math.Min(tableX,(long)key.x),z0=empty?key.y:Math.Min(tableZ,(long)key.y),x1=empty?key.x:Math.Max((long)tableX+tableWidth-1,key.x),z1=empty?key.y:Math.Max((long)tableZ+tableDepth-1,key.y);
            long spareX=(x1-x0)/4+4,spareZ=(z1-z0)/4+4,width=x1-x0+1+2*spareX,depth=z1-z0+1+2*spareZ;
            if(width>MaximumTable||depth>MaximumTable||width*depth>MaximumTable||x0-spareX<int.MinValue||z0-spareZ<int.MinValue){table=null;return;}
            tableX=(int)(x0-spareX);tableZ=(int)(z0-spareZ);tableWidth=(int)width;tableDepth=(int)depth;table=new Bin[width*depth];
            foreach(var pair in bins)table[(pair.Key.y-tableZ)*tableWidth+pair.Key.x-tableX]=pair.Value;
        }
        bool TableHoldsBins()
        {
            if(table==null)return true;int held=0;foreach(var bin in table)if(bin!=null)held++;if(held!=bins.Count)return false;
            foreach(var pair in bins)if(!ReferenceEquals(table[(pair.Key.y-tableZ)*tableWidth+pair.Key.x-tableX],pair.Value))return false;
            return true;
        }
        public readonly struct Hit
        {
            public readonly MeshFilter Filter;public readonly int TriangleIndex;public readonly Vector3 Barycentric,Point;
            public Hit(MeshFilter filter,int triangle,Vector3 weights,Vector3 point){Filter=filter;TriangleIndex=triangle;Barycentric=weights;Point=point;}
        }
        sealed class Triangle
        {
            public Vector3 a,b,c;public float determinant,top,bottom;public readonly MeshFilter filter;public readonly int index;public readonly long order;
            public Triangle(Vector3 aa,Vector3 bb,Vector3 cc,MeshFilter f,int triangle,long registrationOrder){filter=f;index=triangle;order=registrationOrder;Set(aa,bb,cc);}
            public void Set(Vector3 aa,Vector3 bb,Vector3 cc){a=aa;b=bb;c=cc;determinant=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
                // No sample of this triangle is higher than top or lower than bottom: weights reach EdgeSlack outside it, plus float rounding.
                float high=Mathf.Max(a.y,Mathf.Max(b.y,c.y)),low=Mathf.Min(a.y,Mathf.Min(b.y,c.y)),spare=(high-low)*4*EdgeSlack+1e-6f;top=high+spare;bottom=low-spare;}
            // Dimensionless barycentric margin; float32 rounding of u and v is about 1e-7 here, so 1e-3 keeps every rounding miss while
            // rejecting all other misses before the edge test. Declared numerical assumption, not a domain value (issue #178).
            internal const float EdgeSlack=1e-3f;
            public bool Sample(float x,float z,out Hit hit)
            {
                hit=default;if(determinant==0)return false;
                float u=((b.z-c.z)*(x-c.x)+(c.x-b.x)*(z-c.z))/determinant;
                float v=((c.z-a.z)*(x-c.x)+(a.x-c.x)*(z-c.z))/determinant;
                // A point on an edge shared by two triangles can fail this test in both by float rounding (u, v or 1-u-v a few 1e-8 below zero), and the
                // highest-surface pick then returns a lower layer (the Pharaoh dorsal skin under its ventral midline, issue #178). Such points are also
                // accepted by an edge test evaluated in one vertex order per edge, which gives exactly opposite values on both sides of a shared edge.
                // The watertight test runs only for points within EdgeSlack of an edge, so ordinary misses in the bin stay one barycentric test
                // (Windows PR #183 review: an unconditional fallback added about 20 s to player start-up).
                if(u<0||v<0||u+v>1){if(u<-EdgeSlack||v<-EdgeSlack||u+v>1+EdgeSlack||!InsideWatertight(x,z))return false;}hit=new Hit(filter,index,new Vector3(u,v,1-u-v),new Vector3(x,u*a.y+v*b.y+(1-u-v)*c.y,z));return true;
            }
            bool InsideWatertight(float x,float z){float ab=Side(a,b,x,z),bc=Side(b,c,x,z),ca=Side(c,a,x,z);return ab>=0&&bc>=0&&ca>=0||ab<=0&&bc<=0&&ca<=0;}
            static float Side(Vector3 p,Vector3 q,float x,float z){bool flip=p.x>q.x||p.x==q.x&&p.z>q.z;if(flip)(p,q)=(q,p);float side=(q.x-p.x)*(z-p.z)-(q.z-p.z)*(x-p.x);return flip?-side:side;}
        }
        public SurfaceProjection(float binSize){if(!float.IsFinite(binSize)||binSize<=0)throw new ArgumentException("Surface projection bin size");cell=binSize;}
        Vector2Int Key(float x,float z)=>new Vector2Int(Mathf.FloorToInt(x/cell),Mathf.FloorToInt(z/cell));
        void Bins(Triangle t,bool remove)
        {
            boundsDirty=true;
            var lo=Key(Mathf.Min(t.a.x,Mathf.Min(t.b.x,t.c.x)),Mathf.Min(t.a.z,Mathf.Min(t.b.z,t.c.z)));
            var hi=Key(Mathf.Max(t.a.x,Mathf.Max(t.b.x,t.c.x)),Mathf.Max(t.a.z,Mathf.Max(t.b.z,t.c.z)));
            for(int z=lo.y;z<=hi.y;z++)for(int x=lo.x;x<=hi.x;x++)
            {
                var key=new Vector2Int(x,z);
                if(remove){if(bins.TryGetValue(key,out var bucket)){bucket.Remove(t);if(bucket.Count==0){bins.Remove(key);Place(key,null);}}}
                else{if(!bins.TryGetValue(key,out var bucket)){bucket=new Bin();bins.Add(key,bucket);Place(key,bucket);}bucket.Add(t);bucket.Reach(t);}
            }
        }
        public void Add(MeshFilter filter)
        {
            if(surfaces.ContainsKey(filter))throw new ArgumentException("Duplicate projected surface");
            var list=new List<Triangle>();surfaces.Add(filter,list);Refresh(filter);
        }
        // The numbers below count for which the test holds, in ascending order.
        static IEnumerable<int> Which(int count,Func<int,bool> test)
        {
            const int parts=8;var found=new List<int>[parts];
            System.Threading.Tasks.Parallel.For(0,parts,part=>{var list=new List<int>();for(int i=(int)((long)count*part/parts),last=(int)((long)count*(part+1)/parts);i<last;i++)if(test(i))list.Add(i);found[part]=list;});
            foreach(var list in found)foreach(int i in list)yield return i;
        }
        static long IndexCount(Mesh mesh){long n=0;for(int i=0;i<mesh.subMeshCount;i++)n+=mesh.GetIndexCount(i);return n;}
        // What moved in a surface since its last refresh, with its vertices now: the points and the triangles at them, each in ascending order.
        internal sealed class Moved{internal MeshFilter filter;internal Vector3[] vertices;internal List<int> points,faces;}
        internal static int MovedTakenForTest;
        public void Refresh(MeshFilter filter)=>Refresh(filter,null);
        internal void Refresh(MeshFilter filter,Moved moves)
        {
            if(!surfaces.TryGetValue(filter,out var list))throw new ArgumentException("Unknown projected surface");
            var mesh=filter.sharedMesh;var frame=filter.transform.localToWorldMatrix;
            if(moves!=null&&moves.filter==filter&&list.Count>0&&takenSurfaces.TryGetValue(filter,out var last)&&last.local.Length==moves.vertices.Length&&frame.Equals(last.frame))
            {
                bool still=frame.Equals(Matrix4x4.identity);foreach(int i in moves.points){var local=moves.vertices[i];last.local[i]=local;last.world[i]=still?local:filter.transform.TransformPoint(local);}
                MovedTakenForTest++;Take(filter,list,last,moves.faces,false);return;
            }
            mesh.GetVertices(vertexScratch);var vertices=vertexScratch;
            // The surfaces are runtime clones with a fixed topology: the triangles are read again only when their number differs.
            bool known=takenSurfaces.TryGetValue(filter,out var taken)&&taken.local.Length==vertices.Count&&IndexCount(mesh)==taken.indices.Length;
            if(!known)takenSurfaces[filter]=taken=new Taken{local=new Vector3[vertices.Count],world=new Vector3[vertices.Count],changed=new bool[vertices.Count],indices=mesh.triangles};
            var indices=taken.indices;
            if(list.Count!=0&&list.Count!=indices.Length/3)throw new InvalidOperationException("Projected topology changed");
            var worldVertices=taken.world;var changed=taken.changed;bool all=!known||!frame.Equals(taken.frame),identity=frame.Equals(Matrix4x4.identity);var place=filter.transform;
            // Finding what moved only reads, so it runs in parallel; the moved vertices and triangles are then taken in their order.
            foreach(int i in Which(worldVertices.Length,i=>changed[i]=all||!vertices[i].Equals(taken.local[i])))
            {
                var local=vertices[i];taken.local[i]=local;worldVertices[i]=identity?local:place.TransformPoint(local);
            }
            taken.frame=frame;bool initial=list.Count==0;
            Take(filter,list,taken,Which(indices.Length/3,t=>initial||changed[indices[t*3]]||changed[indices[t*3+1]]||changed[indices[t*3+2]]),initial);
        }
        void Take(MeshFilter filter,List<Triangle> list,Taken taken,IEnumerable<int> triangles,bool initial)
        {
            var worldVertices=taken.world;var indices=taken.indices;if(initial)firstVertices[filter]=(Vector3[])worldVertices.Clone();
            if(Same(worldVertices,firstVertices[filter]))moved.Remove(filter);else moved.Add(filter);
            foreach(int triangle in triangles)
            {
                int i=triangle*3;
                var a=worldVertices[indices[i]];var b=worldVertices[indices[i+1]];var c=worldVertices[indices[i+2]];
                if(initial){if(captureChanges){changeFull=true;AdvanceRevision();}var added=new Triangle(a,b,c,filter,i/3,nextTriangleOrder++);list.Add(added);Bins(added,false);continue;}
                var before=list[i/3];if(before.a.Equals(a)&&before.b.Equals(b)&&before.c.Equals(c))continue;
                var oldLo=Key(Mathf.Min(before.a.x,Mathf.Min(before.b.x,before.c.x)),Mathf.Min(before.a.z,Mathf.Min(before.b.z,before.c.z)));
                var oldHi=Key(Mathf.Max(before.a.x,Mathf.Max(before.b.x,before.c.x)),Mathf.Max(before.a.z,Mathf.Max(before.b.z,before.c.z)));
                var lo=Key(Mathf.Min(a.x,Mathf.Min(b.x,c.x)),Mathf.Min(a.z,Mathf.Min(b.z,c.z)));
                var hi=Key(Mathf.Max(a.x,Mathf.Max(b.x,c.x)),Mathf.Max(a.z,Mathf.Max(b.z,c.z)));
                CaptureTriangle(before.a,before.b,before.c,oldLo,oldHi);CaptureTriangle(a,b,c,lo,hi);
                float determinant=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
                bool rebin=oldLo!=lo||oldHi!=hi||(before.determinant==0)!=(determinant==0);
                if(rebin)Bins(before,true);float top=before.top,bottom=before.bottom;before.Set(a,b,c);if(rebin)Bins(before,false);
                else if(before.top>top||before.bottom<bottom)for(int z=lo.y;z<=hi.y;z++)for(int x=lo.x;x<=hi.x;x++)if(bins.TryGetValue(new Vector2Int(x,z),out var bin))bin.Reach(before);
            }
        }
        // Test: rays that pass the skin by less than 0.05 mm, along it, near and from afar. With and without the bins that a ray passes above or below,
        // the answer has to be the same to the bit. Skin that has moved is taken where there is any; otherwise all of it.
        internal (int rays,int hits,int moved) CompareGrazingRays(int perSurface,float tolerance)
        {
            var random=new System.Random(4099);float Next()=>(float)(random.NextDouble()*2-1);int rays=0,hits=0,movedRays=0;
            foreach(var surface in surfaces)
            {
                var list=surface.Value;if(list.Count==0)continue;var now=takenSurfaces[surface.Key].world;var first=firstVertices[surface.Key];var indices=takenSurfaces[surface.Key].indices;
                var some=new List<Triangle>();if(moved.Contains(surface.Key))foreach(var t in list)for(int k=0;k<3;k++)if(!now[indices[t.index*3+k]].Equals(first[indices[t.index*3+k]])){some.Add(t);break;}
                bool any=some.Count>0;
                for(int i=0;i<perSurface;i++)
                {
                    var t=any?some[random.Next(some.Count)]:list[random.Next(list.Count)];float u=(float)random.NextDouble(),v=(float)random.NextDouble()*(1-u);var p=i%2==0?t.a:t.a+(t.b-t.a)*u+(t.c-t.a)*v;
                    var up=Vector3.Cross((t.b-t.a)*1e3f,(t.c-t.a)*1e3f).normalized; // in mm: normalized gives zero for the product of two short edges in metres
                    var along=Vector3.Cross(up,new Vector3(Next(),Next(),Next()));if(along.sqrMagnitude<1e-4f)continue;along=(along.normalized+up*(i%3==0?0:Next()*.02f)).normalized;
                    var ray=new Ray(p+up*(Next()*5e-5f)-along*(i%4<2?.05f:1.2f),along);bool every;Hit whole;EveryBinForTest=true;try{every=TryRaycast(ray,tolerance,out whole);}finally{EveryBinForTest=false;}
                    bool found=TryRaycast(ray,tolerance,out var hit);rays++;if(found)hits++;if(any)movedRays++;
                    if(found!=every||found&&(hit.Filter!=whole.Filter||hit.TriangleIndex!=whole.TriangleIndex||!hit.Point.Equals(whole.Point)))throw new InvalidOperationException("A skipped bin changed the answer of a ray along "+surface.Key.name+": every bin "+every+" "+whole.Point.ToString("R")+", skipping "+found+" "+hit.Point.ToString("R"));
                }
            }
            return (rays,hits,movedRays);
        }
        // Test: every triangle lies exactly where its mesh has it now, so no moved vertex was left out, and the table holds every bin.
        internal bool FollowsMeshes()
        {
            if(!TableHoldsBins())return false;
            foreach(var surface in surfaces)
            {
                var vertices=surface.Key.sharedMesh.vertices;var indices=surface.Key.sharedMesh.triangles;var place=surface.Key.transform;if(indices.Length!=surface.Value.Count*3)return false;
                for(int i=0;i<vertices.Length;i++)vertices[i]=place.TransformPoint(vertices[i]);
                foreach(var t in surface.Value)if(!t.a.Equals(vertices[indices[t.index*3]])||!t.b.Equals(vertices[indices[t.index*3+1]])||!t.c.Equals(vertices[indices[t.index*3+2]]))return false;
            }
            return true;
        }
        public bool TryHit(float x,float z,out Hit hit)
        {
            hit=default;float highest=float.NegativeInfinity;long firstOrder=long.MaxValue;bool found=false;
            var bucket=BinAt(x,z);if(bucket!=null)foreach(var t in bucket)
                if(!(t.top<highest)&&t.Sample(x,z,out var candidate)&&(candidate.Point.y>highest||candidate.Point.y==highest&&t.order<firstOrder)){highest=candidate.Point.y;firstOrder=t.order;hit=candidate;found=true;}
            return found;
        }
        internal bool TryTrackedPoint(Hit binding,out Vector3 point)
        {
            point=default;
            if(binding.Filter==null||!surfaces.TryGetValue(binding.Filter,out var triangles)||binding.TriangleIndex<0||binding.TriangleIndex>=triangles.Count)return false;
            var w=binding.Barycentric;if(!float.IsFinite(w.x)||!float.IsFinite(w.y)||!float.IsFinite(w.z))return false;
            var t=triangles[binding.TriangleIndex];point=t.a*w.x+t.b*w.y+t.c*w.z;
            return float.IsFinite(point.x)&&float.IsFinite(point.y)&&float.IsFinite(point.z);
        }
        void RefreshBounds()
        {
            if(!boundsDirty)return;bool first=true;foreach(var key in bins.Keys){if(first){low=high=key;first=false;}else{low=Vector2Int.Min(low,key);high=Vector2Int.Max(high,key);}}boundsDirty=false;
        }
        internal static bool EveryBinForTest; // the ray tries every bin on its way
        internal bool TryRaycast(Ray ray,float tolerance,out Hit hit)=>TryRaycastFiltered(ray,tolerance,null,out hit);
        internal bool TryRaycastFiltered(Ray ray,float tolerance,Func<Vector3,bool> accept,out Hit hit)
        {
            hit=default;var origin=ray.origin;var direction=ray.direction;
            if(!float.IsFinite(tolerance)||tolerance<0||!float.IsFinite(origin.x)||!float.IsFinite(origin.y)||!float.IsFinite(origin.z)||!float.IsFinite(direction.x)||!float.IsFinite(direction.y)||!float.IsFinite(direction.z)||direction.sqrMagnitude==0||bins.Count==0)return false;
            RefreshBounds();double enter=0,exit=double.PositiveInfinity;
            bool Clip(double o,double d,double min,double max){if(d==0)return o>=min&&o<=max;double a=(min-o)/d,b=(max-o)/d;if(a>b){double tmp=a;a=b;b=tmp;}enter=Math.Max(enter,a);exit=Math.Min(exit,b);return enter<=exit;}
            if(!Clip(origin.x,direction.x,(double)low.x*cell,((double)high.x+1)*cell)||!Clip(origin.z,direction.z,(double)low.y*cell,((double)high.y+1)*cell)||exit<0)return false;
            int x=Mathf.Clamp((int)Math.Floor((origin.x+direction.x*enter)/cell),low.x,high.x),z=Mathf.Clamp((int)Math.Floor((origin.z+direction.z*enter)/cell),low.y,high.y);
            int sx=Math.Sign(direction.x),sz=Math.Sign(direction.z);double deltaX=sx==0?double.PositiveInfinity:cell/Math.Abs((double)direction.x),deltaZ=sz==0?double.PositiveInfinity:cell/Math.Abs((double)direction.z);
            double nextX=sx==0?double.PositiveInfinity:(((double)x+(sx>0?1:0))*cell-origin.x)/direction.x,nextZ=sz==0?double.PositiveInfinity:(((double)z+(sz>0?1:0))*cell-origin.z)/direction.z;
            double from=enter,spare=0.1*cell/Math.Max(Math.Abs((double)direction.x),Math.Max(Math.Abs((double)direction.z),1e-9));float closest=float.PositiveInfinity;long order=long.MaxValue;bool found=false;
            while(x>=low.x&&x<=high.x&&z>=low.y&&z<=high.y)
            {
                // Over this bin the ray stays between two heights. Wholly above or below the skin there it hits nothing: a pointer beside the patient sent it past
                // tens of thousands of triangles in every frame. A triangle that lies in several bins is tried in each of them, with the same answer.
                double until=Math.Min(Math.Min(nextX,nextZ),exit),y0=origin.y+direction.y*(from-spare),y1=origin.y+direction.y*(until+spare);
                if(bins.TryGetValue(new Vector2Int(x,z),out var bucket)&&(EveryBinForTest||!(Math.Min(y0,y1)>bucket.top+1e-5)&&!(Math.Max(y0,y1)<bucket.bottom-1e-5)))foreach(var triangle in bucket)
                {
                    var e1=triangle.b-triangle.a;var e2=triangle.c-triangle.a;var p=Vector3.Cross(direction,e2);float det=Vector3.Dot(e1,p);if(!float.IsFinite(det)||det==0)continue;
                    // Rounding can put a ray at a shared edge outside both triangles, and it then hit the far flank through the skin (Pharaoh midline).
                    // The slack closes that gap; the height check below still rejects points off the surface.
                    var offset=origin-triangle.a;float u=Vector3.Dot(offset,p)/det;if(!float.IsFinite(u)||u<-Triangle.EdgeSlack||u>1+Triangle.EdgeSlack)continue;var q=Vector3.Cross(offset,e1);float v=Vector3.Dot(direction,q)/det;if(!float.IsFinite(v)||v<-Triangle.EdgeSlack||u+v>1+Triangle.EdgeSlack)continue;
                    float distance=Vector3.Dot(e2,q)/det;if(!float.IsFinite(distance)||distance<=0||distance>closest||distance==closest&&triangle.order>=order)continue;var point=ray.GetPoint(distance);
                    if(!TryHit(point.x,point.z,out var top)||!float.IsFinite(top.Point.y)||Mathf.Abs(point.y-top.Point.y)>tolerance||(accept!=null&&!accept(point)))continue;
                    closest=distance;order=triangle.order;hit=new Hit(triangle.filter,triangle.index,new Vector3(1-u-v,u,v),point);found=true;
                }
                double boundary=Math.Min(nextX,nextZ);if(boundary>exit||boundary>closest||double.IsPositiveInfinity(boundary))break;
                from=boundary;if(nextX<=nextZ){x+=sx;nextX+=deltaX;}else{z+=sz;nextZ+=deltaZ;}
            }
            return found;
        }
        public float Height(float x,float z)=>TryHit(x,z,out var hit)?hit.Point.y:float.NegativeInfinity;
        // The larger of floor and Height(x,z); triangles that lie wholly under the floor are not sampled.
        public float HeightAbove(float x,float z,float floor)
        {
            var bucket=BinAt(x,z);if(bucket!=null&&bucket.top>floor)foreach(var t in bucket)if(t.top>floor&&t.Sample(x,z,out var hit)&&hit.Point.y>floor)floor=hit.Point.y;
            return floor;
        }
        // Upper bound of Height over an xz box: the highest top of the bins it covers.
        public float MaxHeight(float minX,float maxX,float minZ,float maxZ)
        {
            var lo=Key(minX,minZ);var hi=Key(maxX,maxZ);float top=float.NegativeInfinity;
            if((long)(hi.x-lo.x+1)*(hi.y-lo.y+1)>bins.Count){foreach(var pair in bins)if(pair.Key.x>=lo.x&&pair.Key.x<=hi.x&&pair.Key.y>=lo.y&&pair.Key.y<=hi.y)top=Mathf.Max(top,pair.Value.top);return top;}
            for(int z=lo.y;z<=hi.y;z++)for(int x=lo.x;x<=hi.x;x++)if(bins.TryGetValue(new Vector2Int(x,z),out var bucket))top=Mathf.Max(top,bucket.top);
            return top;
        }
    }
}
