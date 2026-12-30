using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace DCL.Surgery
{
    // Explicit bounded Taubin display derivative. Original mesh object/vertices remain selectable.
    public static class SurfaceFinish
    {
        public static Mesh Create(Mesh source,int iterations,float lambda,float mu,float maximumDisplacement)
        {
            var rest=source.vertices;var v=(Vector3[])rest.Clone();var next=new Vector3[v.Length];var triangles=source.triangles;
            // Startup (2026-12-12): each vertex's neighbours in first-seen order (the order its former insert-only HashSet enumerated) give the
            // same sums in the same order, so the result is bit-identical; vertices are independent within a pass, so the passes run in parallel.
            // Start-up opt2 (2026-12-23): the per-vertex HashSets are gone; each vertex gets 2 slots per incident triangle in one flat array and
            // a repeat is found by scanning its own few slots, then the filled slots are packed in the same order.
            // ponytail: the repeat scan is quadratic in a vertex's degree; fine for surface meshes, a hash only if a mesh has huge fans.
            var slot=new int[v.Length+1];foreach(int p in triangles)slot[p+1]+=2;for(int i=0;i<v.Length;i++)slot[i+1]+=slot[i];
            var slots=new int[slot[v.Length]];var filled=new int[v.Length];
            void Add(int p,int q){int s=slot[p],n=filled[p];for(int k=s;k<s+n;k++)if(slots[k]==q)return;slots[s+n]=q;filled[p]=n+1;}
            for(int i=0;i<triangles.Length;i+=3){int a=triangles[i],b=triangles[i+1],c=triangles[i+2];Add(a,b);Add(a,c);Add(b,a);Add(b,c);Add(c,a);Add(c,b);}
            var first=new int[v.Length+1];for(int i=0;i<v.Length;i++)first[i+1]=first[i]+filled[i];
            var adjacent=new int[first[v.Length]];for(int i=0;i<v.Length;i++)Array.Copy(slots,slot[i],adjacent,first[i],filled[i]);
            for(int pass=0;pass<iterations*2;pass++)
            {
                float weight=pass%2==0?lambda:mu;var from=v;var to=next;
                Parallel.ForEach(Partitioner.Create(0,v.Length),range=>
                {
                    for(int i=range.Item1;i<range.Item2;i++){var mean=Vector3.zero;int count=first[i+1]-first[i];for(int k=first[i];k<first[i+1];k++)mean+=from[adjacent[k]];to[i]=count==0?from[i]:from[i]+weight*(mean/count-from[i]);to[i]=rest[i]+Vector3.ClampMagnitude(to[i]-rest[i],maximumDisplacement);}
                });
                var swap=v;v=next;next=swap;
            }
            var mesh=UnityEngine.Object.Instantiate(source);mesh.name=source.name+" bounded display smoothing";mesh.vertices=v;mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
        // Stage 11 (educational approximation): a CT organ segmented from thick axial slices ends in flat steps facing +-z. Where one
        // such cap carries at least minShare of the surface (planes grouped within tolerance) it showed as a flat cut face, the CT
        // liver's caudal step at the cranial wound end (HILUM-CAPTURE-60/61). Its interior vertices move outward along the cap normal
        // by a quarter-circle fillet h(d) = sqrt(R^2 - (R - min(d, R))^2) of the edge distance d to the cap outline, so the cut reads
        // as a rounded margin; the outline itself stays, so the cap still joins its neighbours. Returns the number of caps rounded.
        public static int RoundSliceCaps(Vector3[] v,int[] triangles,float minShare,float radius,float tolerance)
        {
            if(!(minShare>0&&minShare<1)||!(radius>0)||!(tolerance>0))throw new ArgumentException("Invalid slice cap rounding");
            float total=0;var groups=new Dictionary<(int sign,long plane),List<int>>();var area=new Dictionary<(int,long),float>();var use=new int[v.Length];
            for(int i=0;i<triangles.Length;i+=3)
            {
                var n=Vector3.Cross(v[triangles[i+1]]-v[triangles[i]],v[triangles[i+2]]-v[triangles[i]]);float l=n.magnitude;use[triangles[i]]++;use[triangles[i+1]]++;use[triangles[i+2]]++;
                if(l==0)continue;total+=l/2;if(Mathf.Abs(n.z)/l<.999f)continue;
                var key=(n.z>0?1:-1,(long)Math.Round((v[triangles[i]].z+v[triangles[i+1]].z+v[triangles[i+2]].z)/3/tolerance));
                if(!groups.TryGetValue(key,out var list)){groups[key]=list=new List<int>();area[key]=0;}list.Add(i);area[key]+=l/2;
            }
            int rounded=0;var rest=(Vector3[])v.Clone();
            foreach(var pair in groups)
            {
                if(area[pair.Key]<minShare*total)continue;rounded++;
                var count=new Dictionary<int,int>();var adjacent=new Dictionary<int,HashSet<int>>();
                foreach(int t in pair.Value)for(int a=0;a<3;a++)
                {
                    int p=triangles[t+a];count[p]=count.TryGetValue(p,out int c)?c+1:1;if(!adjacent.TryGetValue(p,out var set))adjacent[p]=set=new HashSet<int>();
                    for(int b=0;b<3;b++)if(a!=b)set.Add(triangles[t+b]);
                }
                // Dijkstra from the outline (cap vertices also used by a triangle outside the cap).
                var dist=new Dictionary<int,float>();var open=new SortedSet<(float d,int p)>();
                foreach(var e in count)if(e.Value<use[e.Key]){dist[e.Key]=0;open.Add((0,e.Key));}
                while(open.Count>0)
                {
                    var head=open.Min;open.Remove(head);
                    foreach(int q in adjacent[head.p]){float nd=head.d+Vector3.Distance(rest[head.p],rest[q]);if(!dist.TryGetValue(q,out float old)||nd<old){if(dist.ContainsKey(q))open.Remove((old,q));dist[q]=nd;open.Add((nd,q));}}
                }
                foreach(var e in count){float d=Mathf.Min(dist.TryGetValue(e.Key,out float x)?x:radius,radius);v[e.Key].z+=pair.Key.sign*Mathf.Sqrt(Mathf.Max(0,radius*radius-(radius-d)*(radius-d)));}
            }
            return rounded;
        }
    }
}
