// Derived from Windows source 8af823bb; optional caller-owned X support taper is validated before face guards.
// Engineering visual response only; no calibrated tissue mechanics or clinical validation.
using System;
using System.Collections.Generic;

namespace DCL.Proposals.SutureSkin
{
    internal sealed class SkinResponseLimitException : ArgumentException
    {
        public SkinResponseLimitException(string message) : base(message) { }
    }
    // All positions, offsets and radii use the same caller-declared local metre frame.
    public readonly struct Point3
    {
        public readonly double X, Y, Z;
        public Point3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static Point3 operator +(Point3 a, Point3 b) => new Point3(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static Point3 operator -(Point3 a, Point3 b) => new Point3(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static Point3 operator *(Point3 a, double s) => new Point3(a.X*s,a.Y*s,a.Z*s);
        public override string ToString()=>string.Join(",",X.ToString("R",System.Globalization.CultureInfo.InvariantCulture),Y.ToString("R",System.Globalization.CultureInfo.InvariantCulture),Z.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
        internal bool Finite => Good(X) && Good(Y) && Good(Z);
        internal static bool Good(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        internal double Length
        {
            get
            {
                double m=Math.Max(Math.Abs(X),Math.Max(Math.Abs(Y),Math.Abs(Z)));
                if(m==0)return 0;
                double x=X/m,y=Y/m,z=Z/m;
                return m*Math.Sqrt(x*x+y*y+z*z);
            }
        }
        internal static Point3 Cross(Point3 a, Point3 b) => new Point3(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        internal static double Dot(Point3 a, Point3 b) => a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    }

    public readonly struct SurfaceAnchor
    {
        public readonly string MeshBinding;
        public readonly int Triangle;
        public readonly Point3 Barycentric;
        public SurfaceAnchor(string meshBinding, int triangle, Point3 barycentric)
        { MeshBinding=meshBinding; Triangle=triangle; Barycentric=barycentric; }
    }

    public sealed class Pull
    {
        public readonly string Id;
        public readonly SurfaceAnchor Entry, Exit;
        public readonly Point3 EntryOffsetMetres, ExitOffsetMetres;
        public readonly double RadiusMetres, Amount;
        public Pull(string id, SurfaceAnchor entry, SurfaceAnchor exit, Point3 entryOffsetMetres,
                    Point3 exitOffsetMetres, double radiusMetres, double amount)
        {
            Id=id; Entry=entry; Exit=exit; EntryOffsetMetres=entryOffsetMetres;
            ExitOffsetMetres=exitOffsetMetres; RadiusMetres=radiusMetres; Amount=amount;
        }
    }

    // No usable patient defaults. Every limit must be explicitly supplied and sourced.
    public sealed class Limits
    {
        public readonly int MaxVertices, MaxTriangles, MaxPulls, MaxVisitedVerticesPerAnchor;
        public readonly double MaxDisplacementMetres, MinTriangleDoubleAreaM2, BarycentricSumTolerance;
        public readonly bool AllowSmallOriginalFaces;
        public Limits(int maxVertices, int maxTriangles, int maxPulls, int maxVisitedVerticesPerAnchor,
                      double maxDisplacementMetres, double minTriangleDoubleAreaM2, double barycentricSumTolerance, bool allowSmallOriginalFaces=false)
        {
            MaxVertices=maxVertices; MaxTriangles=maxTriangles; MaxPulls=maxPulls;
            MaxVisitedVerticesPerAnchor=maxVisitedVerticesPerAnchor;
            MaxDisplacementMetres=maxDisplacementMetres; MinTriangleDoubleAreaM2=minTriangleDoubleAreaM2;
            BarycentricSumTolerance=barycentricSumTolerance; AllowSmallOriginalFaces=allowSmallOriginalFaces;
        }
    }

    public readonly struct AnchorResponse
    {
        public readonly string PullId;
        public readonly bool IsEntry;
        public readonly Point3 RestPositionMetres, DeformedPositionMetres, RequestedOffsetMetres;
        public Point3 ResidualMetres => DeformedPositionMetres-RestPositionMetres-RequestedOffsetMetres;
        internal AnchorResponse(string id, bool entry, Point3 rest, Point3 deformed, Point3 requested)
        { PullId=id; IsEntry=entry; RestPositionMetres=rest; DeformedPositionMetres=deformed; RequestedOffsetMetres=requested; }
    }

    public sealed class Response
    {
        public readonly Point3[] PositionsMetres, DisplacementsMetres;
        public readonly AnchorResponse[] Anchors;
        internal Response(Point3[] positions, Point3[] displacements, AnchorResponse[] anchors)
        { PositionsMetres=positions; DisplacementsMetres=displacements; Anchors=anchors; }
    }

    public static class SutureSkinResponse
    {
        static void Require(bool ok, string reason) { if(!ok)throw new ArgumentException(reason); }
        static bool Positive(double x) => Point3.Good(x) && x>0;

        // Capture a tie's current driving offsets. Only the caller commits this snapshot.
        public static Pull Freeze(Pull pull)
        {
            ValidatePull(pull);
            return new Pull(pull.Id,pull.Entry,pull.Exit,pull.EntryOffsetMetres*pull.Amount,
                            pull.ExitOffsetMetres*pull.Amount,pull.RadiusMetres,1);
        }

        // Rest arrays are read only. Re-evaluate from the same rest mesh each frame.
        // Relax by reducing active Amount; cancel by omitting active pulls; reset by
        // clearing both lists. Locked pulls are caller-owned immutable Freeze snapshots.
        internal sealed class ReusableTopology
        {
            readonly int[] indices;readonly int vertexCount;
            internal readonly int[] offsets,neighbors;
            internal ReusableTopology(int[] source,int vertices,int[] starts,int[] links){indices=(int[])source.Clone();vertexCount=vertices;offsets=starts;neighbors=links;}
            internal bool Matches(int[] source,int vertices){if(vertices!=vertexCount||source.Length!=indices.Length)return false;for(int i=0;i<source.Length;i++)if(source[i]!=indices[i])return false;return true;}
        }
        public static Response Evaluate(string meshBinding, Point3[] restMetres, int[] triangleIndices,
                                        bool[] protectedVertices, Pull[] lockedPulls, Pull[] activePulls, Limits limits, double[] xSupportTaper=null, double[] supportWeights=null)
        {ReusableTopology cache=null;return EvaluateCore(meshBinding,restMetres,triangleIndices,protectedVertices,lockedPulls,activePulls,limits,xSupportTaper,supportWeights,ref cache,false);}
        internal static Response EvaluateCached(string meshBinding, Point3[] restMetres, int[] triangleIndices,
                                        bool[] protectedVertices, Pull[] lockedPulls, Pull[] activePulls, Limits limits, double[] xSupportTaper, double[] supportWeights, ref ReusableTopology cache)
        {return EvaluateCore(meshBinding,restMetres,triangleIndices,protectedVertices,lockedPulls,activePulls,limits,xSupportTaper,supportWeights,ref cache,true);}
        static Response EvaluateCore(string meshBinding, Point3[] restMetres, int[] triangleIndices,
                                        bool[] protectedVertices, Pull[] lockedPulls, Pull[] activePulls, Limits limits, double[] xSupportTaper, double[] supportWeights, ref ReusableTopology cache,bool cacheEnabled)
        {
            Require(!string.IsNullOrWhiteSpace(meshBinding),"Explicit mesh binding/version required");
            Require(limits!=null && limits.MaxVertices>0 && limits.MaxTriangles>0 && limits.MaxPulls>0
                && limits.MaxVisitedVerticesPerAnchor>0 && Positive(limits.MaxDisplacementMetres)
                && Positive(limits.MinTriangleDoubleAreaM2) && Positive(limits.BarycentricSumTolerance)
                && limits.BarycentricSumTolerance<1,"Explicit finite positive engineering limits required");
            Require(restMetres!=null && restMetres.Length>0 && restMetres.Length<=limits.MaxVertices,"Invalid rest vertex count");
            Require(triangleIndices!=null && triangleIndices.Length>0 && triangleIndices.Length%3==0
                && triangleIndices.Length/3<=limits.MaxTriangles,"Invalid triangle count");
            Require(protectedVertices!=null && protectedVertices.Length==restMetres.Length,"Explicit protected boundary mask required");
            Require(lockedPulls!=null && activePulls!=null
                && (long)lockedPulls.Length+activePulls.Length<=limits.MaxPulls,"Explicit bounded pull lists required");
            foreach(var p in restMetres)Require(p.Finite,"Nonfinite rest coordinate");
            Require(xSupportTaper==null||xSupportTaper.Length==restMetres.Length,"X support taper length");
            if(xSupportTaper!=null)foreach(double w in xSupportTaper)Require(Point3.Good(w)&&w>=0&&w<=1,"Finite normalized X support taper required");
            Require(supportWeights==null||supportWeights.Length==restMetres.Length,"Support weight length");
            if(supportWeights!=null)foreach(double w in supportWeights)Require(Point3.Good(w)&&w>=0&&w<=1,"Finite normalized support weight required");
            bool reuse=cacheEnabled&&cache!=null&&cache.Matches(triangleIndices,restMetres.Length);
            var adjacency=cacheEnabled?null:new List<int>[restMetres.Length];
            if(adjacency!=null)for(int i=0;i<adjacency.Length;i++)adjacency[i]=new List<int>();
            int[] offsets=reuse?cache.offsets:cacheEnabled?new int[restMetres.Length+1]:null;
            int[] neighbors=reuse?cache.neighbors:null;
            for(int i=0;i<triangleIndices.Length;i+=3)
            {
                int a=triangleIndices[i],b=triangleIndices[i+1],c=triangleIndices[i+2];
                Require(a>=0&&b>=0&&c>=0&&a<restMetres.Length&&b<restMetres.Length&&c<restMetres.Length,"Triangle index outside rest mesh");
                ValidateFace(restMetres[a],restMetres[b],restMetres[c],limits.AllowSmallOriginalFaces?0:limits.MinTriangleDoubleAreaM2);
                if(adjacency!=null){adjacency[a].Add(b);adjacency[a].Add(c);adjacency[b].Add(a);
                adjacency[b].Add(c);adjacency[c].Add(a);adjacency[c].Add(b);}
                else if(!reuse){offsets[a+1]+=2;offsets[b+1]+=2;offsets[c+1]+=2;}
            }
            if(cacheEnabled&&!reuse)
            {
                for(int i=1;i<offsets.Length;i++)offsets[i]+=offsets[i-1];
                neighbors=new int[offsets[offsets.Length-1]];var cursor=(int[])offsets.Clone();
                for(int i=0;i<triangleIndices.Length;i+=3){int a=triangleIndices[i],b=triangleIndices[i+1],c=triangleIndices[i+2];neighbors[cursor[a]++]=b;neighbors[cursor[a]++]=c;neighbors[cursor[b]++]=a;neighbors[cursor[b]++]=c;neighbors[cursor[c]++]=a;neighbors[cursor[c]++]=b;}
            }
            var pulls=new List<Pull>(lockedPulls);pulls.AddRange(activePulls);
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var pull in pulls)
            {
                ValidatePull(pull);Require(ids.Add(pull.Id),"Duplicate pull ID across locked/active lists");
                ValidateAnchor(pull.Entry,meshBinding,triangleIndices,limits);
                ValidateAnchor(pull.Exit,meshBinding,triangleIndices,limits);
            }
            foreach(var pull in lockedPulls)Require(pull.Amount==1,"Locked pull must be a Freeze snapshot with Amount=1");
            var sums=new Point3[restMetres.Length];
            foreach(var pull in pulls)
            {
                Accumulate(pull.Entry,pull.EntryOffsetMetres*pull.Amount,pull.RadiusMetres,restMetres,triangleIndices,
                           protectedVertices,adjacency,offsets,neighbors,sums,limits,supportWeights);
                Accumulate(pull.Exit,pull.ExitOffsetMetres*pull.Amount,pull.RadiusMetres,restMetres,triangleIndices,
                           protectedVertices,adjacency,offsets,neighbors,sums,limits,supportWeights);
            }
            var positions=(Point3[])restMetres.Clone();var displacement=new Point3[positions.Length];
            for(int i=0;i<positions.Length;i++)
            {
                if(protectedVertices[i])continue;
                Require(sums[i].Finite,"Nonfinite accumulated response");
                // Additive driving fields preserve continuity at Amount=0 and
                // Freeze equivalence. Overlapping pulls must still pass the cap.
                var d=xSupportTaper==null?sums[i]:new Point3(sums[i].X*xSupportTaper[i],sums[i].Y,sums[i].Z);
                Require(d.Finite,"Nonfinite displacement");
                if(d.Length>limits.MaxDisplacementMetres)throw new SkinResponseLimitException("Displacement cap exceeded; reject rather than silently clamp");
                if(d.Length==0)continue;
                positions[i]=restMetres[i]+d;
                Require(positions[i].Finite,"Nonfinite output coordinate");
                displacement[i]=positions[i]-restMetres[i];
                Require(displacement[i].Finite,"Nonfinite stored displacement");
                if(displacement[i].Length>limits.MaxDisplacementMetres)throw new SkinResponseLimitException("Stored coordinate displacement exceeds cap");
            }
            bool skipUnchanged=cacheEnabled&&limits.MinTriangleDoubleAreaM2>=1.0/double.MaxValue;
            for(int i=0;i<triangleIndices.Length;i+=3)
            {
                int a=triangleIndices[i],b=triangleIndices[i+1],c=triangleIndices[i+2];
                if(skipUnchanged&&displacement[a].X==0&&displacement[a].Y==0&&displacement[a].Z==0&&displacement[b].X==0&&displacement[b].Y==0&&displacement[b].Z==0&&displacement[c].X==0&&displacement[c].Y==0&&displacement[c].Z==0)continue;
                var oldNormal=ValidateFace(restMetres[a],restMetres[b],restMetres[c],limits.AllowSmallOriginalFaces?0:limits.MinTriangleDoubleAreaM2);
                double faceFloor=limits.AllowSmallOriginalFaces&&oldNormal.Length<=limits.MinTriangleDoubleAreaM2?oldNormal.Length*.5:limits.MinTriangleDoubleAreaM2;
                var newNormal=ValidateFace(positions[a],positions[b],positions[c],faceFloor);
                double agreement=Point3.Dot(oldNormal*(1/oldNormal.Length),newNormal*(1/newNormal.Length));
                Require(Point3.Good(agreement),"Nonfinite triangle orientation");
                if(agreement<=0)throw new SkinResponseLimitException("Triangle orientation changed; reject entire response; binding="+meshBinding+" triangle="+(i/3)+" indices="+a+","+b+","+c+" rest=["+restMetres[a]+";"+restMetres[b]+";"+restMetres[c]+"] proposed=["+positions[a]+";"+positions[b]+";"+positions[c]+"] protected="+protectedVertices[a]+","+protectedVertices[b]+","+protectedVertices[c]+" taper="+(xSupportTaper==null?"identity":xSupportTaper[a]+","+xSupportTaper[b]+","+xSupportTaper[c])+" oldCross="+oldNormal+" newCross="+newNormal+" dot="+agreement+" stage=raw-single-response-before-upload");
            }
            var anchors=new List<AnchorResponse>();
            foreach(var pull in pulls)
            {
                anchors.Add(new AnchorResponse(pull.Id,true,Position(pull.Entry,restMetres,triangleIndices),
                    Position(pull.Entry,positions,triangleIndices),pull.EntryOffsetMetres*pull.Amount));
                anchors.Add(new AnchorResponse(pull.Id,false,Position(pull.Exit,restMetres,triangleIndices),
                    Position(pull.Exit,positions,triangleIndices),pull.ExitOffsetMetres*pull.Amount));
            }
            var result=new Response(positions,displacement,anchors.ToArray());
            if(!reuse&&cacheEnabled)cache=new ReusableTopology(triangleIndices,restMetres.Length,offsets,neighbors);
            return result;
        }

        static void ValidatePull(Pull pull)
        {
            Require(pull!=null&&!string.IsNullOrWhiteSpace(pull.Id),"Pull ID required");
            Require(pull.EntryOffsetMetres.Finite&&pull.ExitOffsetMetres.Finite&&Positive(pull.RadiusMetres),"Explicit finite pull offsets/radius required");
            Require(Point3.Good(pull.Amount)&&pull.Amount>=0&&pull.Amount<=1,"Pull amount must be in [0,1]");
        }
        static void ValidateAnchor(SurfaceAnchor anchor, string binding, int[] triangles, Limits limits)
        {
            Require(anchor.MeshBinding==binding&&anchor.Triangle>=0&&anchor.Triangle<triangles.Length/3,"Anchor mesh binding or triangle invalid");
            var w=anchor.Barycentric;double sum=w.X+w.Y+w.Z;
            Require(w.Finite&&w.X>=0&&w.Y>=0&&w.Z>=0&&w.X<=1&&w.Y<=1&&w.Z<=1
                &&Point3.Good(sum)&&Math.Abs(sum-1)<=limits.BarycentricSumTolerance,"Invalid barycentric weights");
        }
        static Point3 Position(SurfaceAnchor anchor, Point3[] points, int[] triangles)
        {
            var w=anchor.Barycentric;double sum=w.X+w.Y+w.Z;int t=anchor.Triangle*3;
            // Accepted sum-roundoff is explicitly normalized for both rest and output.
            return points[triangles[t]]*(w.X/sum)+points[triangles[t+1]]*(w.Y/sum)+points[triangles[t+2]]*(w.Z/sum);
        }
        static Point3 ValidateFace(Point3 a, Point3 b, Point3 c, double minArea)
        {
            var cross=Point3.Cross(b-a,c-a);
            Require(cross.Finite&&Point3.Good(cross.Length)&&cross.Length>minArea,"Degenerate/invalid triangle double area");
            return cross;
        }
        readonly struct QueueNode : IComparable<QueueNode>
        {
            public readonly double Distance;public readonly int Vertex;
            public QueueNode(double distance,int vertex){Distance=distance;Vertex=vertex;}
            public int CompareTo(QueueNode other){int c=Distance.CompareTo(other.Distance);return c!=0?c:Vertex.CompareTo(other.Vertex);}
        }
        static void Accumulate(SurfaceAnchor anchor, Point3 offset, double radius, Point3[] rest, int[] triangles,
                               bool[] protect,List<int>[] adjacent,int[] offsets,int[] neighbors,Point3[] sums,Limits limits,double[] supportWeights)
        {
            Require(offset.Finite&&Point3.Good(offset.Length),"Nonfinite applied pull");
            if(offset.Length==0)return;
            var origin=Position(anchor,rest,triangles);var distance=new Dictionary<int,double>();
            var queue=new SortedSet<QueueNode>();
            for(int corner=0;corner<3;corner++)
            {
                int v=triangles[anchor.Triangle*3+corner];double d=(rest[v]-origin).Length;
                Require(Point3.Good(d),"Nonfinite anchor seed distance");
                if(!protect[v]&&d<radius){distance[v]=d;queue.Add(new QueueNode(d,v));}
            }
            int visited=0,affected=0;
            while(queue.Count>0)
            {
                var next=queue.Min;queue.Remove(next);
                if(distance[next.Vertex]!=next.Distance)continue;
                Require(++visited<=limits.MaxVisitedVerticesPerAnchor,"Per-anchor work budget exceeded; no partial response");
                double t=next.Distance/radius;
                double w=supportWeights==null?(1-t)*(1-t)*(1+2*t):supportWeights[next.Vertex]; // Declared visual kernel, not tissue stiffness.
                sums[next.Vertex]=sums[next.Vertex]+offset*w;affected++;
                int start=adjacent!=null?0:offsets[next.Vertex],end=adjacent!=null?adjacent[next.Vertex].Count:offsets[next.Vertex+1];
                for(int i=start;i<end;i++)
                {
                    int other=adjacent!=null?adjacent[next.Vertex][i]:neighbors[i];
                    if(protect[other])continue;
                    double edge=(rest[other]-rest[next.Vertex]).Length;
                    Require(Positive(edge),"Invalid rest edge length");
                    double candidate=next.Distance+edge;
                    if(candidate>=radius)continue;
                    if(!distance.TryGetValue(other,out double previous)||candidate<previous)
                    {distance[other]=candidate;queue.Add(new QueueNode(candidate,other));}
                }
            }
            Require(affected>0,"No movable skin support inside explicit radius; do not invent an anchor attachment");
        }
    }
}
