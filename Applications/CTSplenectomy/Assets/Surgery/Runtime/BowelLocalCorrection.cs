using System;
using System.Collections.Generic;
using UnityEngine;
namespace DCL.Surgery
{
    // Experimental graph-distance falloff; not calibrated tissue mechanics or complete collision handling.
    internal sealed class BowelLocalCorrection
    {
        readonly Vector3[] rest;readonly int[][] adjacent;readonly float radius;
        internal BowelLocalCorrection(Vector3[] vertices,int[] triangles,float radius)
        {
            if(vertices==null||triangles==null||triangles.Length%3!=0||!float.IsFinite(radius)||radius<=0)throw new ArgumentException("Invalid local correction geometry");
            rest=(Vector3[])vertices.Clone();this.radius=radius;var lists=new List<int>[rest.Length];for(int i=0;i<lists.Length;i++)lists[i]=new List<int>();
            void Edge(int a,int b){if(a<0||b<0||a>=rest.Length||b>=rest.Length||a==b)throw new ArgumentException("Invalid local edge");lists[a].Add(b);lists[b].Add(a);}
            for(int i=0;i<triangles.Length;i+=3){Edge(triangles[i],triangles[i+1]);Edge(triangles[i+1],triangles[i+2]);Edge(triangles[i+2],triangles[i]);}
            adjacent=new int[lists.Length][];for(int i=0;i<lists.Length;i++)adjacent[i]=lists[i].ToArray();
        }
        // shortcut: nearest-seed correction is a visual approximation; contact validation must follow.
        internal bool ApplyNearestCancelable(Vector3[] candidate,List<(int index,Vector3 delta)> constraints,System.Threading.CancellationToken cancellation)
        {
            if(candidate==null||candidate.Length!=rest.Length||constraints==null||constraints.Count==0)return false;
            var distances=new float[rest.Length];var source=new int[rest.Length];var sums=new Vector3[rest.Length];var counts=new int[rest.Length];var queue=new SortedSet<(float distance,int source,int index)>();
            for(int i=0;i<distances.Length;i++){cancellation.ThrowIfCancellationRequested();distances[i]=float.PositiveInfinity;source[i]=-1;}
            foreach(var c in constraints){cancellation.ThrowIfCancellationRequested();if(c.index<0||c.index>=rest.Length||!float.IsFinite(c.delta.x)||!float.IsFinite(c.delta.y)||!float.IsFinite(c.delta.z))return false;sums[c.index]+=c.delta;counts[c.index]++;}
            for(int i=0;i<counts.Length;i++)if(counts[i]>0){sums[i]/=counts[i];distances[i]=0;source[i]=i;queue.Add((0,i,i));}
            while(queue.Count>0){cancellation.ThrowIfCancellationRequested();var entry=queue.Min;queue.Remove(entry);foreach(int next in adjacent[entry.index]){float length=Vector3.Distance(rest[entry.index],rest[next]);if(!float.IsFinite(length)||length<=0)return false;float distance=entry.distance+length;if(distance>=radius||distance>distances[next]||(distance==distances[next]&&entry.source>=source[next]))continue;if(float.IsFinite(distances[next]))queue.Remove((distances[next],source[next],next));distances[next]=distance;source[next]=entry.source;queue.Add((distance,entry.source,next));}}
            var nextValues=new Vector3[rest.Length];for(int i=0;i<nextValues.Length;i++){cancellation.ThrowIfCancellationRequested();nextValues[i]=source[i]<0?candidate[i]:candidate[i]+sums[source[i]]*(1-distances[i]/radius);if(!float.IsFinite(nextValues[i].x)||!float.IsFinite(nextValues[i].y)||!float.IsFinite(nextValues[i].z))return false;}cancellation.ThrowIfCancellationRequested();Array.Copy(nextValues,candidate,candidate.Length);return true;
        }
        // shortcut: rigid companion displacement is an uncalibrated visual approximation.
        internal bool ApplyRigidCancelable(Vector3[] candidate,List<(int index,Vector3 delta)> constraints,int passes,System.Threading.CancellationToken cancellation)
        {
            if(candidate==null||candidate.Length!=rest.Length||constraints==null||constraints.Count==0||passes<1)return false;
            Vector3 shift=Vector3.zero;for(int pass=0;pass<passes;pass++)foreach(var c in constraints){cancellation.ThrowIfCancellationRequested();if(c.index<0||c.index>=candidate.Length)return false;float size=c.delta.magnitude;if(!float.IsFinite(size))return false;if(size<=0)continue;var normal=c.delta/size;float gap=size-Vector3.Dot(shift,normal);if(gap>0)shift+=normal*gap;}
            if(!float.IsFinite(shift.x)||!float.IsFinite(shift.y)||!float.IsFinite(shift.z))return false;
            var next=new Vector3[candidate.Length];for(int i=0;i<candidate.Length;i++){cancellation.ThrowIfCancellationRequested();next[i]=candidate[i]+shift;if(!float.IsFinite(next[i].x)||!float.IsFinite(next[i].y)||!float.IsFinite(next[i].z))return false;}
            cancellation.ThrowIfCancellationRequested();Array.Copy(next,candidate,candidate.Length);return true;
        }
        internal bool Apply(Vector3[] candidate,List<(int index,Vector3 delta)> constraints)=>ApplyCancelable(candidate,constraints,default);
        internal bool ApplyCancelable(Vector3[] candidate,List<(int index,Vector3 delta)> constraints,System.Threading.CancellationToken cancellation)
        {
            if(candidate==null||candidate.Length!=rest.Length||constraints==null||constraints.Count==0)return false;
            var corrections=new Dictionary<int,Vector3>();var weights=new Dictionary<int,float>();
            foreach(var constraint in constraints)
            {
                cancellation.ThrowIfCancellationRequested();var distances=new Dictionary<int,float>{{constraint.index,0}};var queue=new SortedSet<(float distance,int index)>{(0,constraint.index)};
                while(queue.Count>0)
                {
                    cancellation.ThrowIfCancellationRequested();var entry=queue.Min;queue.Remove(entry);float weight=1-entry.distance/radius;
                    corrections.TryGetValue(entry.index,out var previous);corrections[entry.index]=previous+constraint.delta*weight;weights.TryGetValue(entry.index,out float previousWeight);weights[entry.index]=previousWeight+weight;
                    foreach(int next in adjacent[entry.index])
                    {
                        float length=Vector3.Distance(rest[entry.index],rest[next]);if(!float.IsFinite(length)||length<=0)return false;float distance=entry.distance+length;if(distance>=radius)continue;
                        if(distances.TryGetValue(next,out var existing)&&existing<=distance)continue;if(distances.TryGetValue(next,out existing))queue.Remove((existing,next));distances[next]=distance;queue.Add((distance,next));
                    }
                }
            }
            cancellation.ThrowIfCancellationRequested();foreach(var entry in corrections){var value=candidate[entry.Key]+entry.Value/Mathf.Max(1,weights[entry.Key]);if(!float.IsFinite(value.x)||!float.IsFinite(value.y)||!float.IsFinite(value.z))return false;}
            cancellation.ThrowIfCancellationRequested();foreach(var entry in corrections)candidate[entry.Key]+=entry.Value/Mathf.Max(1,weights[entry.Key]);return true;
        }
    }
}
