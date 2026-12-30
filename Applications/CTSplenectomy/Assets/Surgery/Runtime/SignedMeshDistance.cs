using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // shortcut: point samples cannot prove whole-surface or continuous collision safety.
    public sealed class SignedMeshDistance
    {
        sealed class Node { public Bounds bounds;public Vector3 min,max,referenceMin,referenceMax;public int start,count;public int[] vertexIds;public Node left,right;public void SetBounds(Bounds value){bounds=value;min=value.min;max=value.max;} }
        sealed class AxisOrder : IComparer<int>
        {
            readonly Vector3[] centres;readonly int axis;
            public AxisOrder(Vector3[] values,int component){centres=values;axis=component;}
            public int Compare(int a,int b)=>centres[a][axis].CompareTo(centres[b][axis]);
        }
        internal long SurfaceRevision {get;private set;}
        bool frozenTemplate;volatile bool referenceBoundsReady;readonly object referenceBoundsLock=new object();readonly Vector3[] vertices,referenceVertices,centres;readonly int[] triangles,order;readonly Node root;readonly float tolerance,motionBound;[ThreadStatic] static List<float> hits;
        public SignedMeshDistance(Vector3[] points,int[] indices,float distanceTolerance,float maximumMotion=0)
        {
            if(points==null||points.Length==0||indices==null||indices.Length==0||indices.Length%3!=0||!float.IsFinite(distanceTolerance)||distanceTolerance<=0||!float.IsFinite(maximumMotion)||maximumMotion<0||!float.IsFinite(2*(maximumMotion+distanceTolerance)))throw new ArgumentException("Invalid signed mesh inputs");
            vertices=(Vector3[])points.Clone();referenceVertices=(Vector3[])points.Clone();triangles=(int[])indices.Clone();tolerance=distanceTolerance;motionBound=maximumMotion;
            foreach(var v in vertices)if(!Finite(v))throw new ArgumentException("Nonfinite mesh vertex");
            foreach(int i in triangles)if(i<0||i>=vertices.Length)throw new ArgumentException("Invalid mesh index");
            int count=triangles.Length/3;centres=new Vector3[count];order=new int[count];var edges=new Dictionary<(int,int),(int count,int balance)>();
            void Edge(int a,int b){var key=a<b?(a,b):(b,a);int sign=a<b?1:-1;if(edges.TryGetValue(key,out var previous))edges[key]=(previous.count+1,previous.balance+sign);else edges.Add(key,(1,sign));}
            for(int i=0;i<count;i++){int ai=triangles[3*i],bi=triangles[3*i+1],ci=triangles[3*i+2];var a=vertices[ai];var b=vertices[bi];var c=vertices[ci];float area=Vector3.Cross(b-a,c-a).sqrMagnitude;if(!float.IsFinite(area)||area==0)throw new ArgumentException("Degenerate mesh triangle");centres[i]=(a+b+c)/3;if(!Finite(centres[i]))throw new ArgumentException("Invalid triangle centre");order[i]=i;Edge(ai,bi);Edge(bi,ci);Edge(ci,ai);}
            foreach(var edge in edges.Values)if(edge.count!=2||edge.balance!=0)throw new ArgumentException("Signed mesh must be closed and consistently oriented");
            root=Build(0,count);
        }
        // The caller must keep the source template immutable while copying.
        internal void FreezeForClone()
        {
            if(frozenTemplate)throw new InvalidOperationException("Distance template already frozen");for(int i=0;i<vertices.Length;i++)if(!vertices[i].Equals(referenceVertices[i]))throw new InvalidOperationException("Cannot freeze modified template");frozenTemplate=true;
        }
        void RejectFrozen(){if(frozenTemplate)throw new InvalidOperationException("Frozen distance template cannot be refitted");}
        internal SignedMeshDistance CloneUnmodified()
        {
            if(!frozenTemplate)throw new InvalidOperationException("Distance template not frozen");for(int i=0;i<vertices.Length;i++)if(!vertices[i].Equals(referenceVertices[i]))throw new InvalidOperationException("Distance template was modified");
            return new SignedMeshDistance(this);
        }
        SignedMeshDistance(SignedMeshDistance source)
        {
            vertices=(Vector3[])source.vertices.Clone();referenceVertices=(Vector3[])source.referenceVertices.Clone();centres=(Vector3[])source.centres.Clone();triangles=(int[])source.triangles.Clone();order=(int[])source.order.Clone();tolerance=source.tolerance;motionBound=source.motionBound;root=Copy(source.root);referenceBoundsReady=source.referenceBoundsReady;
        }
        static Node Copy(Node source)
        {if(source==null)return null;return new Node{bounds=source.bounds,min=source.min,max=source.max,referenceMin=source.referenceMin,referenceMax=source.referenceMax,start=source.start,count=source.count,vertexIds=source.vertexIds==null?null:(int[])source.vertexIds.Clone(),left=Copy(source.left),right=Copy(source.right)};}
        public bool MatchesReference(Vector3[] points,int[] indices)
        {
            if(points==null||indices==null||points.Length!=referenceVertices.Length||indices.Length!=triangles.Length)return false;
            for(int i=0;i<points.Length;i++)if(!points[i].Equals(referenceVertices[i]))return false;
            for(int i=0;i<indices.Length;i++)if(indices[i]!=triangles[i])return false;
            return true;
        }
        static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        public static bool IntersectsBounds(Bounds bounds,Vector3 origin,Vector3 direction)
        {
            if(!Finite(origin)||!Finite(direction)||!Finite(bounds.min)||!Finite(bounds.max)||direction.sqrMagnitude==0)return false;
            float near=0,far=float.PositiveInfinity;var lo=bounds.min;var hi=bounds.max;
            for(int i=0;i<3;i++)
            {
                if(direction[i]==0){if(origin[i]<lo[i]||origin[i]>hi[i])return false;continue;}
                float a=(lo[i]-origin[i])/direction[i],b=(hi[i]-origin[i])/direction[i];if(a>b){float swap=a;a=b;b=swap;}near=Mathf.Max(near,a);far=Mathf.Min(far,b);if(near>far)return false;
            }
            return true;
        }
        // Unrolled: the Vector3 indexer is a switch per access on this hot traversal path; same per-axis arithmetic and summation order.
        static float NodeDistanceSquared(Node node,Vector3 point)
        {var lo=node.min;var hi=node.max;float dx=point.x<lo.x?lo.x-point.x:point.x>hi.x?point.x-hi.x:0,dy=point.y<lo.y?lo.y-point.y:point.y>hi.y?point.y-hi.y:0,dz=point.z<lo.z?lo.z-point.z:point.z>hi.z?point.z-hi.z:0;float result=0;result+=dx*dx;result+=dy*dy;result+=dz*dz;return result;}
        void BuildExactReferenceBounds(Node node)
        {
            if(node.left!=null){BuildExactReferenceBounds(node.left);BuildExactReferenceBounds(node.right);node.referenceMin=Vector3.Min(node.left.referenceMin,node.right.referenceMin);node.referenceMax=Vector3.Max(node.left.referenceMax,node.right.referenceMax);return;}
            var lo=referenceVertices[node.vertexIds[0]];var hi=lo;foreach(var id in node.vertexIds){lo=Vector3.Min(lo,referenceVertices[id]);hi=Vector3.Max(hi,referenceVertices[id]);}node.referenceMin=lo;node.referenceMax=hi;
        }
        static double DownPositive(double value)=>value<=0?0:BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(value)-1);
        static double ReferenceBoxLower(Node node,Vector3 point)
        {
            double max=0;for(int axis=0;axis<3;axis++){double p=point[axis],lo=node.referenceMin[axis],hi=node.referenceMax[axis];double gap=p<lo?lo-p:p>hi?p-hi:0;max=Math.Max(max,DownPositive(gap));}return max;
        }
        static void ReferenceNearestBox(Node node,Vector3 point,ref double best)
        {
            double lower=ReferenceBoxLower(node,point);if(lower>=best)return;if(node.left==null){best=lower;return;}
            double a=ReferenceBoxLower(node.left,point),b=ReferenceBoxLower(node.right,point);if(a<=b){ReferenceNearestBox(node.left,point,ref best);ReferenceNearestBox(node.right,point,ref best);}else{ReferenceNearestBox(node.right,point,ref best);ReferenceNearestBox(node.left,point,ref best);}
        }
        internal double ReferenceBoxDistanceLower(Vector3 point)
        {
            if(!Finite(point))throw new ArgumentException("Nonfinite reference point");if(!referenceBoundsReady)lock(referenceBoundsLock){if(!referenceBoundsReady){BuildExactReferenceBounds(root);referenceBoundsReady=true;}}double best=double.PositiveInfinity;ReferenceNearestBox(root,point,ref best);return best;
        }
        Node Build(int start,int count)
        {
            var node=new Node{start=start,count=count};var first=order[start]*3;var bounds=new Bounds(vertices[triangles[first]],Vector3.zero);var centreBounds=new Bounds(centres[order[start]],Vector3.zero);
            for(int i=start;i<start+count;i++){int f=order[i]*3;bounds.Encapsulate(vertices[triangles[f]]);bounds.Encapsulate(vertices[triangles[f+1]]);bounds.Encapsulate(vertices[triangles[f+2]]);centreBounds.Encapsulate(centres[order[i]]);}
            if(motionBound>0)bounds.Expand(2*(motionBound+tolerance));node.SetBounds(bounds);if(count<=8){var unique=new HashSet<int>();for(int i=start;i<start+count;i++){int f=order[i]*3;unique.Add(triangles[f]);unique.Add(triangles[f+1]);unique.Add(triangles[f+2]);}node.vertexIds=new int[unique.Count];unique.CopyTo(node.vertexIds);return node;}
            var size=centreBounds.size;int axis=size.x>=size.y&&size.x>=size.z?0:size.y>=size.z?1:2;Array.Sort(order,start,count,new AxisOrder(centres,axis));int left=count/2;node.left=Build(start,left);node.right=Build(start+left,count-left);return node;
        }
        // Accumulates raw min/max and builds each node's Bounds once; Bounds.Encapsulate per vertex re-derives centre/extents every call.
        void Refit(Node node)
        {
            Vector3 lo,hi;
            if(node.left!=null){Refit(node.left);Refit(node.right);lo=Vector3.Min(node.left.min,node.right.min);hi=Vector3.Max(node.left.max,node.right.max);}
            else{var ids=node.vertexIds;lo=hi=vertices[ids[0]];for(int i=1;i<ids.Length;i++){var v=vertices[ids[i]];lo=Vector3.Min(lo,v);hi=Vector3.Max(hi,v);}}
            var bounds=new Bounds();bounds.SetMinMax(lo,hi);node.SetBounds(bounds);
        }
        void RefitFrontier(Node node,int depth,List<Node> frontier)
        {if(depth==0||node.left==null){frontier.Add(node);return;}RefitFrontier(node.left,depth-1,frontier);RefitFrontier(node.right,depth-1,frontier);}
        void CombineFrontier(Node node,int depth)
        {if(depth==0||node.left==null)return;CombineFrontier(node.left,depth-1);CombineFrontier(node.right,depth-1);var bounds=new Bounds();bounds.SetMinMax(Vector3.Min(node.left.min,node.right.min),Vector3.Max(node.left.max,node.right.max));node.SetBounds(bounds);}
        public void UpdateVertices(Vector3[] points)
        {
            RejectFrozen();
            if(motionBound>0)throw new InvalidOperationException("Bounded surface cannot be refitted");
            if(points==null||points.Length!=vertices.Length)throw new ArgumentException("Signed mesh topology changed");foreach(var point in points)if(!Finite(point))throw new ArgumentException("Nonfinite mesh vertex");
            for(int i=0;i<triangles.Length;i+=3){float area=Vector3.Cross(points[triangles[i+1]]-points[triangles[i]],points[triangles[i+2]]-points[triangles[i]]).sqrMagnitude;if(!float.IsFinite(area)||area==0)throw new ArgumentException("Degenerate mesh triangle");}
            Array.Copy(points,vertices,points.Length);Refit(root);SurfaceRevision++;
        }
        // Call only after the solver has validated its candidate faces against inversion.
        public void UpdateValidatedVerticesWithinBound(Vector3[] points)
        {
            RejectFrozen();
            if(motionBound<=0||points==null||points.Length!=vertices.Length)throw new ArgumentException("Invalid bounded surface update");
            float limit=motionBound+tolerance;if(!float.IsFinite(limit)||!float.IsFinite(limit*limit))throw new ArgumentException("Invalid motion bound");for(int i=0;i<points.Length;i++)if(!Finite(points[i])||(points[i]-referenceVertices[i]).sqrMagnitude>limit*limit)throw new ArgumentException("Surface escaped its motion bound");
            Array.Copy(points,vertices,points.Length);SurfaceRevision++;
        }
        // Call only after the solver has validated its candidate faces against inversion.
        public void RefitValidatedVertices(Vector3[] points)
        {
            RejectFrozen();
            if(motionBound>0||points==null||points.Length!=vertices.Length)throw new ArgumentException("Invalid surface refit");
            foreach(var point in points)if(!Finite(point))throw new ArgumentException("Nonfinite mesh vertex");Array.Copy(points,vertices,points.Length);Refit(root);SurfaceRevision++;
        }
        // Unity objects are never read by the parallel workers; all inputs are copied arrays.
        public void RefitValidatedVerticesParallel(Vector3[] points,int depth)
        {
            RejectFrozen();
            if(motionBound>0||points==null||points.Length!=vertices.Length||depth<1||depth>5)throw new ArgumentException("Invalid surface refit");
            bool unchanged=true;for(int i=0;i<points.Length;i++){if(!Finite(points[i]))throw new ArgumentException("Nonfinite mesh vertex");if(!points[i].Equals(vertices[i]))unchanged=false;}if(unchanged)return;Array.Copy(points,vertices,points.Length);
            var frontier=new List<Node>();RefitFrontier(root,depth,frontier);System.Threading.Tasks.Parallel.For(0,frontier.Count,i=>Refit(frontier[i]));CombineFrontier(root,depth);SurfaceRevision++;
        }
        static Vector3 Closest(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {
            var ab=b-a;var ac=c-a;var ap=p-a;float d1=Vector3.Dot(ab,ap),d2=Vector3.Dot(ac,ap);if(d1<=0&&d2<=0)return a;
            var bp=p-b;float d3=Vector3.Dot(ab,bp),d4=Vector3.Dot(ac,bp);if(d3>=0&&d4<=d3)return b;float vc=d1*d4-d3*d2;if(vc<=0&&d1>=0&&d3<=0)return a+ab*(d1/(d1-d3));
            var cp=p-c;float d5=Vector3.Dot(ab,cp),d6=Vector3.Dot(ac,cp);if(d6>=0&&d5<=d6)return c;float vb=d5*d2-d1*d6;if(vb<=0&&d2>=0&&d6<=0)return a+ac*(d2/(d2-d6));
            float va=d3*d6-d5*d4;if(va<=0&&(d4-d3)>=0&&(d5-d6)>=0)return b+(c-b)*((d4-d3)/((d4-d3)+(d5-d6)));
            float denominator=1/(va+vb+vc);return a+ab*(vb*denominator)+ac*(vc*denominator);
        }
        void Nearest(Node node,Vector3 point,float lowerBound,ref float best,ref Vector3 closest,ref int face)
        {
            if(lowerBound>best)return;
            if(node.left!=null){float a=NodeDistanceSquared(node.left,point),b=NodeDistanceSquared(node.right,point);if(a<=b){Nearest(node.left,point,a,ref best,ref closest,ref face);Nearest(node.right,point,b,ref best,ref closest,ref face);}else{Nearest(node.right,point,b,ref best,ref closest,ref face);Nearest(node.left,point,a,ref best,ref closest,ref face);}return;}
            for(int i=node.start;i<node.start+node.count;i++){int f=order[i]*3;var p=Closest(point,vertices[triangles[f]],vertices[triangles[f+1]],vertices[triangles[f+2]]);float d=(p-point).sqrMagnitude;if(d<best){best=d;closest=p;face=f/3;}}
        }
        internal bool TryNearestSurface(Vector3 point,out Vector3 closest,out int face)
        {
            closest=default;face=-1;if(!Finite(point))return false;float best=float.PositiveInfinity;Nearest(root,point,NodeDistanceSquared(root,point),ref best,ref closest,ref face);return float.IsFinite(best)&&best>=0&&face>=0&&Finite(closest);
        }
        void Crossings(Node node,Ray ray,int axis,List<float> hits)
        {
            var lo=node.min;var hi=node.max;var origin=ray.origin;if(!Finite(origin)||!Finite(lo)||!Finite(hi))return;
            bool intersects=axis==0?origin.x<=hi.x&&origin.y>=lo.y&&origin.y<=hi.y&&origin.z>=lo.z&&origin.z<=hi.z:axis==1?origin.y<=hi.y&&origin.x>=lo.x&&origin.x<=hi.x&&origin.z>=lo.z&&origin.z<=hi.z:origin.z<=hi.z&&origin.x>=lo.x&&origin.x<=hi.x&&origin.y>=lo.y&&origin.y<=hi.y;
            if(!intersects)return;if(node.left!=null){Crossings(node.left,ray,axis,hits);Crossings(node.right,ray,axis,hits);return;}
            for(int i=node.start;i<node.start+node.count;i++)
            {
                int f=order[i]*3;var a=vertices[triangles[f]];var e1=vertices[triangles[f+1]]-a;var e2=vertices[triangles[f+2]]-a;var cross=Vector3.Cross(ray.direction,e2);float det=Vector3.Dot(e1,cross);if(det==0)continue;
                var offset=ray.origin-a;float u=Vector3.Dot(offset,cross)/det;if(u<0||u>1)continue;var q=Vector3.Cross(offset,e1);float v=Vector3.Dot(ray.direction,q)/det;if(v<0||u+v>1)continue;float distance=Vector3.Dot(e2,q)/det;if(float.IsFinite(distance)&&distance>0)hits.Add(distance);
            }
        }
        bool Inside(Vector3 point,Vector3 direction,Vector3 jitter)=>InsideWithAmbiguity(point,direction,jitter,out _);
        bool InsideWithAmbiguity(Vector3 point,Vector3 direction,Vector3 jitter,out bool ambiguous)
        {
            if(hits==null)hits=new List<float>();hits.Clear();Crossings(root,new Ray(point+jitter,direction),direction.x!=0?0:direction.y!=0?1:2,hits);hits.Sort();int unique=0;float previous=float.NegativeInfinity;ambiguous=false;
            foreach(float hit in hits)if(hit-previous>tolerance){unique++;previous=hit;}else ambiguous=true;
            return unique%2!=0;
        }
        // Close crossings can represent two distinct surfaces; ambiguous edge rays fail closed.
        bool TryTopologyParity(Vector3 p,out bool inside)
        {
            inside=false;bool x,y,z;if(!ParityAxis(p,0,out x)||!ParityAxis(p,1,out y)||!ParityAxis(p,2,out z)||x!=y||y!=z)return false;inside=x;return true;
        }
        bool ParityAxis(Vector3 p,int axis,out bool inside)
        {
            double q1=axis==0?p.y:p.x,q2=axis==2?p.y:p.z,start=axis==0?p.x:axis==1?p.y:p.z;int count=0;bool ambiguous=false;
            void Visit(Node node)
            {
                if(ambiguous)return;var lo=node.min;var hi=node.max;
                double min1=axis==0?lo.y:lo.x,max1=axis==0?hi.y:hi.x,min2=axis==2?lo.y:lo.z,max2=axis==2?hi.y:hi.z,maxStart=axis==0?hi.x:axis==1?hi.y:hi.z;
                if(start>maxStart+tolerance||q1<min1-tolerance||q1>max1+tolerance||q2<min2-tolerance||q2>max2+tolerance)return;
                if(node.left!=null){Visit(node.left);Visit(node.right);return;}
                for(int i=node.start;i<node.start+node.count;i++)
                {
                    int f=order[i]*3;var a=vertices[triangles[f]];var b=vertices[triangles[f+1]];var c=vertices[triangles[f+2]];
                    double a1=axis==0?a.y:a.x,a2=axis==2?a.y:a.z,b1=axis==0?b.y:b.x,b2=axis==2?b.y:b.z,c1=axis==0?c.y:c.x,c2=axis==2?c.y:c.z;
                    double ex=b1-a1,ey=b2-a2,fx=c1-a1,fy=c2-a2,qx=q1-a1,qy=q2-a2,det=ex*fy-ey*fx;
                    double error=8*2.2204460492503131e-16*(Math.Abs(ex*fy)+Math.Abs(ey*fx));
                    if(Math.Abs(det)<=error){if(q1>=Math.Min(a1,Math.Min(b1,c1))-tolerance&&q1<=Math.Max(a1,Math.Max(b1,c1))+tolerance&&q2>=Math.Min(a2,Math.Min(b2,c2))-tolerance&&q2<=Math.Max(a2,Math.Max(b2,c2))+tolerance){ambiguous=true;return;}continue;}
                    double u=(qx*fy-qy*fx)/det,w=(ex*qy-ey*qx)/det;if(u< -1e-6||w< -1e-6||u+w>1+1e-6)continue;
                    double h=(axis==0?a.x:axis==1?a.y:a.z)*(1-u-w)+(axis==0?b.x:axis==1?b.y:b.z)*u+(axis==0?c.x:axis==1?c.y:c.z)*w;
                    if(h<=start)continue;if(u<=1e-6||w<=1e-6||1-u-w<=1e-6){ambiguous=true;return;}count++;
                }
            }
            Visit(root);inside=(count&1)!=0;return !ambiguous;
        }
        // Burst batch path for the per-sample organ contact checks. Results match TryDistance bit for bit;
        // samples whose parity the kernel cannot settle are recomputed with the managed TryDistance.
        internal static bool UseBurst=true,VerifyBurst;
        internal static long BurstQueries,BurstFallbacks,BurstMismatches;
        Node[] flatNodes;int[] flatRight;readonly object flatLock=new object();(long revision,Kernels.DistanceNode[] nodes,Kernels.DistanceTriangle[] tris) flatData=(-1,null,null);
        (Kernels.DistanceNode[] nodes,Kernels.DistanceTriangle[] tris) FlatNodes()
        {
            var data=flatData;if(data.nodes!=null&&data.revision==SurfaceRevision)return (data.nodes,data.tris);
            lock(flatLock)
            {
                data=flatData;long revision=SurfaceRevision;if(data.nodes!=null&&data.revision==revision)return (data.nodes,data.tris);
                if(flatNodes==null){var list=new List<Node>();var right=new List<int>();void Walk(Node node){int index=list.Count;list.Add(node);right.Add(-1);if(node.left==null)return;Walk(node.left);right[index]=list.Count;Walk(node.right);}Walk(root);flatNodes=list.ToArray();flatRight=right.ToArray();}
                var nodes=new Kernels.DistanceNode[flatNodes.Length];for(int i=0;i<nodes.Length;i++){var n=flatNodes[i];nodes[i]=new Kernels.DistanceNode{min=n.min,max=n.max,right=flatRight[i],start=n.start,count=n.count};}
                var tris=new Kernels.DistanceTriangle[order.Length];Kernels.SignedDistanceKernel.Prepare(vertices,triangles,order,tris);
                flatData=(revision,nodes,tris);return (nodes,tris);
            }
        }
        // The surface must not be refitted while a batch runs, the same rule as for concurrent TryDistance calls.
        internal void TryDistanceBatch(Vector3[] points,int count,float[] signed,Vector3[] nearest,bool[] ok,System.Threading.CancellationToken cancellation)
        {
            if(points==null||count<0||count>points.Length||signed==null||signed.Length<count||nearest==null||nearest.Length<count||ok==null||ok.Length<count)throw new ArgumentException("Invalid distance batch");
            var options=new System.Threading.Tasks.ParallelOptions{CancellationToken=cancellation};
            if(!UseBurst){System.Threading.Tasks.Parallel.For(0,count,options,i=>{cancellation.ThrowIfCancellationRequested();ok[i]=TryDistance(points[i],out signed[i],out nearest[i],out _);});return;}
            var (nodes,tris)=FlatNodes();var face=new int[count];var status=new byte[count];const int Chunk=256;int chunks=(count+Chunk-1)/Chunk;long fallbacks=0,mismatches=0;
            System.Threading.Tasks.Parallel.For(0,chunks,options,part=>
            {
                cancellation.ThrowIfCancellationRequested();int first=part*Chunk,last=Math.Min(count,first+Chunk);long localFallbacks=0,localMismatches=0;
                Kernels.SignedDistanceKernel.Query(first,last,points,tris,nodes,tolerance,signed,nearest,face,status);
                for(int i=first;i<last;i++)
                {
                    if(status[i]==Kernels.SignedDistanceKernel.Fallback){localFallbacks++;ok[i]=TryDistance(points[i],out signed[i],out nearest[i],out _);continue;}
                    ok[i]=status[i]==Kernels.SignedDistanceKernel.Ok;
                    if(VerifyBurst){bool managed=TryDistance(points[i],out float d,out var c,out int f);if(managed!=ok[i]||(managed&&(BitConverter.SingleToInt32Bits(d)!=BitConverter.SingleToInt32Bits(signed[i])||!c.Equals(nearest[i])||f!=face[i])))localMismatches++;}
                }
                System.Threading.Interlocked.Add(ref fallbacks,localFallbacks);System.Threading.Interlocked.Add(ref mismatches,localMismatches);
            });
            System.Threading.Interlocked.Add(ref BurstQueries,count);System.Threading.Interlocked.Add(ref BurstFallbacks,fallbacks);System.Threading.Interlocked.Add(ref BurstMismatches,mismatches);
        }
        public bool TryDistance(Vector3 point,out float signedDistance)
        {return TryDistance(point,out signedDistance,out _,out _);}
        public bool TryDistance(Vector3 point,out float signedDistance,out Vector3 nearest,out int face)
        {
            signedDistance=0;nearest=default;face=-1;if(!Finite(point))return false;float best=float.PositiveInfinity;Nearest(root,point,NodeDistanceSquared(root,point),ref best,ref nearest,ref face);if(!float.IsFinite(best)||best<0||face<0||!Finite(nearest))return false;float distance=Mathf.Sqrt(best);if(distance<=2*tolerance)return true;
            // Conservative margin accounts for bounds rounding before declaring a point exterior.
            var lo=root.min;var hi=root.max;float margin=2*tolerance+8*1.1920929e-7f*Mathf.Max(Mathf.Max(Mathf.Abs(lo.x),Mathf.Abs(hi.x)),Mathf.Max(Mathf.Max(Mathf.Abs(lo.y),Mathf.Abs(hi.y)),Mathf.Max(Mathf.Abs(lo.z),Mathf.Abs(hi.z))));
            if(point.x<lo.x-margin||point.x>hi.x+margin||point.y<lo.y-margin||point.y>hi.y+margin||point.z<lo.z-margin||point.z>hi.z+margin){signedDistance=distance;return true;}
            bool x=InsideWithAmbiguity(point,Vector3.right,new Vector3(0,tolerance/2,tolerance),out bool ax),y=InsideWithAmbiguity(point,Vector3.up,new Vector3(tolerance/2,0,tolerance),out bool ay),z=InsideWithAmbiguity(point,Vector3.forward,new Vector3(tolerance/2,tolerance,0),out bool az);
            if(ax||ay||az||x!=y||y!=z){if(!TryTopologyParity(point,out x))return false;}signedDistance=x?-distance:distance;return float.IsFinite(signedDistance);
        }
        // Baseline preparation can try conservative nearby witnesses; live contact still fails closed.
        internal bool TryBaselineDistance(Vector3 point,out float signedDistance)
        {
            if(TryDistance(point,out signedDistance,out var nearest,out int face))return true;
            if(face<0||!Finite(point)||!Finite(nearest))return false;
            float distance=Vector3.Distance(point,nearest);var lo=root.min;var hi=root.max;
            float magnitude=0;for(int axis=0;axis<3;axis++)magnitude=Mathf.Max(magnitude,Mathf.Max(Mathf.Abs(lo[axis]),Mathf.Abs(hi[axis])));
            float margin=2*tolerance+8*1.1920929e-7f*magnitude;
            if(!TryNearbyParity(point,distance,margin,out bool inside)&&!TryWinding(point,out inside))return false;
            signedDistance=inside?-distance:distance;return float.IsFinite(signedDistance);
        }
        // Fallback sign for a closed mesh when the nearby parity witnesses disagree: the generalized winding number (sum of signed solid
        // angles, Van Oosterom-Strackee) in double precision. Accepted only when it is clearly 0 or +-1; open or self-overlapping meshes fail.
        bool TryWinding(Vector3 point,out bool inside)
        {
            double total=0;
            for(int t=0;t<triangles.Length;t+=3)
            {
                Vector3 a=vertices[triangles[t]]-point,b=vertices[triangles[t+1]]-point,c=vertices[triangles[t+2]]-point;
                double ax=a.x,ay=a.y,az=a.z,bx=b.x,by=b.y,bz=b.z,cx=c.x,cy=c.y,cz=c.z;
                double la=Math.Sqrt(ax*ax+ay*ay+az*az),lb=Math.Sqrt(bx*bx+by*by+bz*bz),lc=Math.Sqrt(cx*cx+cy*cy+cz*cz);
                double det=ax*(by*cz-bz*cy)-ay*(bx*cz-bz*cx)+az*(bx*cy-by*cx);
                double div=la*lb*lc+(ax*bx+ay*by+az*bz)*lc+(bx*cx+by*cy+bz*cz)*la+(cx*ax+cy*ay+cz*az)*lb;
                total+=2*Math.Atan2(det,div);
            }
            double winding=Math.Abs(total/(4*Math.PI));inside=winding>0.5;
            return double.IsFinite(winding)&&(winding<0.1||Math.Abs(winding-1)<0.1);
        }
        // Experimental: only use agreeing nearby parity witnesses well inside the nearest-surface clearance.
        bool TryNearbyParity(Vector3 point,float distance,float margin,out bool inside)
        {
            inside=false;if(!float.IsFinite(distance)||!float.IsFinite(margin)||distance<=8*tolerance+margin)return false;
            double radius=2.0*tolerance+margin;if(!NoSurfaceInCube(point,radius))return false;
            int count=0;bool result=false;
            for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)for(int c=-1;c<=1;c++)
            {
                if(a==0&&b==0&&c==0)continue;var shifted=point+new Vector3(a,b,c)*tolerance;
                float displacement=Vector3.Distance(point,shifted);if(!Finite(shifted)||!float.IsFinite(displacement)||displacement<=0||displacement>=distance-margin||Math.Abs((double)shifted.x-point.x)>radius||Math.Abs((double)shifted.y-point.y)>radius||Math.Abs((double)shifted.z-point.z)>radius)continue;
                if(!TryTopologyParity(shifted,out bool sample))continue;if(count>0&&sample!=result)return false;result=sample;count++;
            }
            inside=result;return count>=2;
        }
        // Subdivide ambiguous triangle boxes; reaching the depth bound fails closed.
        bool NoSurfaceInCube(Vector3 point,double radius)
        {
            if(!double.IsFinite(radius)||radius<=0)return false;
            int subdivisionBudget=4096;
            double lx=(double)point.x-radius,hx=(double)point.x+radius,ly=(double)point.y-radius,hy=(double)point.y+radius,lz=(double)point.z-radius,hz=(double)point.z+radius;
            bool Clear((double x,double y,double z) a,(double x,double y,double z) b,(double x,double y,double z) c,int depth)
            {
                if(Math.Max(a.x,Math.Max(b.x,c.x))<lx||Math.Min(a.x,Math.Min(b.x,c.x))>hx||Math.Max(a.y,Math.Max(b.y,c.y))<ly||Math.Min(a.y,Math.Min(b.y,c.y))>hy||Math.Max(a.z,Math.Max(b.z,c.z))<lz||Math.Min(a.z,Math.Min(b.z,c.z))>hz)return true;
                if(depth==0||--subdivisionBudget<0)return false;
                double ab=(a.x-b.x)*(a.x-b.x)+(a.y-b.y)*(a.y-b.y)+(a.z-b.z)*(a.z-b.z),bc=(b.x-c.x)*(b.x-c.x)+(b.y-c.y)*(b.y-c.y)+(b.z-c.z)*(b.z-c.z),ca=(c.x-a.x)*(c.x-a.x)+(c.y-a.y)*(c.y-a.y)+(c.z-a.z)*(c.z-a.z);
                if(bc>ab&&bc>=ca){var t=a;a=b;b=c;c=t;}else if(ca>ab&&ca>bc){var t=a;a=c;c=b;b=t;}
                var m=((a.x+b.x)*.5,(a.y+b.y)*.5,(a.z+b.z)*.5);
                return Clear(a,m,c,depth-1)&&Clear(m,b,c,depth-1);
            }
            double magnitude=Math.Max(Math.Abs(point.x),Math.Max(Math.Abs(point.y),Math.Abs(point.z)));
            for(int axis=0;axis<3;axis++)magnitude=Math.Max(magnitude,Math.Max(Math.Abs(root.min[axis]),Math.Abs(root.max[axis])));
            double padding=32*1.1920929e-7*magnitude+2*tolerance;
            bool Visit(Node node)
            {
                if(!Finite(node.min)||!Finite(node.max))return false;
                if(node.max.x+padding<lx||node.min.x-padding>hx||node.max.y+padding<ly||node.min.y-padding>hy||node.max.z+padding<lz||node.min.z-padding>hz)return true;
                if(node.left!=null)return Visit(node.left)&&Visit(node.right);
                for(int i=node.start;i<node.start+node.count;i++)
                {
                    int f=order[i]*3;var a=vertices[triangles[f]];var b=vertices[triangles[f+1]];var c=vertices[triangles[f+2]];
                    if(!Clear((a.x,a.y,a.z),(b.x,b.y,b.z),(c.x,c.y,c.z),24))return false;
                }
                return true;
            }
            return Visit(root);
        }
        // Experimental discrete broad phase; does not test containment or motion between frames.
        public (int pairs,int unknown,int candidates,bool truncated) ProbeTrianglePairs(Vector3[] other,int[] indices,int candidateLimit,HashSet<long> pairIds=null,Func<int,int,bool> pairFilter=null,HashSet<long> unknownIds=null)
        {
            if(other==null||indices==null||indices.Length%3!=0||candidateLimit<=0)throw new ArgumentException("Invalid triangle probe inputs");
            foreach(var p in other)if(!Finite(p))throw new ArgumentException("Nonfinite probe vertex");
            foreach(var index in indices)if(index<0||index>=other.Length)throw new ArgumentException("Invalid probe index");
            int pairs=0,unknown=0,candidates=0;bool stopped=false;
            bool Overlaps(Bounds bounds,Vector3 lo,Vector3 hi){var min=bounds.min;var max=bounds.max;return lo.x<=max.x+tolerance&&hi.x>=min.x-tolerance&&lo.y<=max.y+tolerance&&hi.y>=min.y-tolerance&&lo.z<=max.z+tolerance&&hi.z>=min.z-tolerance;}
            void Visit(Node node,Vector3 a,Vector3 b,Vector3 c,Vector3 lo,Vector3 hi,int otherFace)
            {
                if(stopped||!Overlaps(node.bounds,lo,hi))return;
                if(node.left!=null){Visit(node.left,a,b,c,lo,hi,otherFace);Visit(node.right,a,b,c,lo,hi,otherFace);return;}
                for(int i=node.start;i<node.start+node.count;i++)
                {
                    if(pairFilter!=null&&!pairFilter(otherFace,order[i]))continue;
                    if(candidates>=candidateLimit){stopped=true;return;}candidates++;int f=order[i]*3;
                    if(!TriangleIntersectionProbe.TryIntersect(a,b,c,vertices[triangles[f]],vertices[triangles[f+1]],vertices[triangles[f+2]],tolerance,out bool hit)){unknown++;unknownIds?.Add(((long)otherFace<<32)|(uint)order[i]);}
                    else if(hit){pairs++;pairIds?.Add(((long)otherFace<<32)|(uint)order[i]);}
                }
            }
            for(int i=0;i<indices.Length&&!stopped;i+=3)
            {var a=other[indices[i]];var b=other[indices[i+1]];var c=other[indices[i+2]];Visit(root,a,b,c,Vector3.Min(a,Vector3.Min(b,c)),Vector3.Max(a,Vector3.Max(b,c)),i/3);}
            return(pairs,unknown,candidates,stopped);
        }
        public void Triangle(int face,out Vector3 a,out Vector3 b,out Vector3 c)
        {if(face<0||face>=triangles.Length/3)throw new ArgumentOutOfRangeException(nameof(face));int f=face*3;a=vertices[triangles[f]];b=vertices[triangles[f+1]];c=vertices[triangles[f+2]];}
    }
}
