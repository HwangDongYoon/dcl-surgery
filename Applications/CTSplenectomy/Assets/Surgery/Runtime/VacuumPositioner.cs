using System.Collections.Generic;
using UnityEngine;
namespace DCL.Surgery
{
    // Vacuum positioner (bead bag moulded to the patient, then hardened by vacuum) under the Pharaoh in dorsal recumbency (issue #212,
    // user decision 2026-12-12). The deep, narrow sighthound trunk cannot rest flat: its rigid thorax leaves the back up to 6 cm off the
    // table between withers and pelvis. A moulded positioner is how such a dog is held on its back in surgery, so the bag fills that gap.
    // Shape comes from the patient, not invented dimensions: over the tabletop, the bag top follows the lowest skin point of each cell (minus
    // a small gap) wherever the skin is within the wrap height of the table; parts narrower than the opening diameter (tail, paws) are left
    // out; outside the moulded area the bag falls to the table at the given slope. Cells with no bag sit under the tabletop.
    public static class VacuumPositioner
    {
        public struct Settings{public float cell,wrap,gap,opening,slope,endRadius,edge,rim,pucker;public int smoothPasses;}
        public static GameObject Build(Transform parent,IEnumerable<MeshFilter> skin,Bounds table,Settings s,Material material)
        {
            // The grid is inset one cell from the tabletop edge, so its outer (hidden) vertices stay under the top and never show on the rail.
            float top=table.max.y,hidden=top-s.gap,x0=table.min.x+s.cell,z0=table.min.z+s.cell;
            int nx=Mathf.FloorToInt((table.size.x-2*s.cell)/s.cell)+1,nz=Mathf.FloorToInt((table.size.z-2*s.cell)/s.cell)+1;
            var low=new float[nx*nz];for(int i=0;i<low.Length;i++)low[i]=float.PositiveInfinity;
            foreach(var f in skin)
            {
                var m=f.sharedMesh;if(m==null)continue;var w=f.transform.localToWorldMatrix;
                foreach(var p in m.vertices)
                {
                    var q=w.MultiplyPoint3x4(p);if(q.y>top+s.wrap)continue;
                    int i=Mathf.RoundToInt((q.x-x0)/s.cell),k=Mathf.RoundToInt((q.z-z0)/s.cell);if(i<0||k<0||i>=nx||k>=nz)continue;
                    low[k*nx+i]=Mathf.Min(low[k*nx+i],q.y);
                }
            }
            // Opening (erode then dilate) of the moulded footprint drops parts narrower than the opening diameter.
            int r=Mathf.Max(1,Mathf.RoundToInt(s.opening/s.cell));var foot=new bool[low.Length];for(int i=0;i<low.Length;i++)foot[i]=float.IsFinite(low[i]);
            bool[] Morph(bool[] src,bool erode)
            {
                var dst=new bool[src.Length];
                for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)
                {
                    bool v=erode;
                    for(int dk=-r;dk<=r&&v==erode;dk++)for(int di=-r;di<=r;di++)
                    {
                        if(di*di+dk*dk>r*r)continue;int a=i+di,b=k+dk;bool inside=a>=0&&b>=0&&a<nx&&b<nz&&src[b*nx+a];
                        if(erode&&!inside){v=false;break;}if(!erode&&inside){v=true;break;}
                    }
                    dst[k*nx+i]=v;
                }
                return dst;
            }
            var open=Morph(Morph(foot,true),false);
            var h=new float[low.Length];for(int i=0;i<h.Length;i++)h[i]=open[i]&&foot[i]?Mathf.Max(hidden,low[i]-s.gap):float.NegativeInfinity;
            // Bag wall: outside the moulded area, the highest moulded cell within reach minus slope times distance, down to two cells below the tabletop.
            int reach=Mathf.CeilToInt(s.wrap/s.slope/s.cell);var y=new float[h.Length];
            // The wall runs on below the tabletop for two cells. Held just under the top there, every cell of its foot crossed the top at the cell
            // border, and the outline on the table was a staircase of whole cells; now it crosses where the slope does.
            float under=hidden-2*s.slope*s.cell;
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)
            {
                int at=k*nx+i;if(float.IsFinite(h[at])){y[at]=h[at];continue;}float best=under;
                for(int dk=-reach;dk<=reach;dk++)for(int di=-reach;di<=reach;di++){int a=i+di,b=k+dk;if(a<0||b<0||a>=nx||b>=nz)continue;float v=h[b*nx+a];if(!float.IsFinite(v))continue;best=Mathf.Max(best,v-s.slope*s.cell*Mathf.Sqrt(di*di+dk*dk));}
                y[at]=Mathf.Min(best,Mathf.Max(under,low[at]-s.gap));  // never above skin left out of the mould (tail, paws)
            }
            // The wall cells take the highest reach of several moulded cells, and the per-cell lowest skin jumps along the steep flank, which
            // leaves a scalloped, saw-toothed rim; a few 3x3 box passes over every cell round it into the even surface of an evacuated bag.
            // No cell rises above the skin over it (lowest skin minus the gap), so the mould stays under the patient.
            for(int pass=0;pass<s.smoothPasses;pass++)
            {
                var next=(float[])y.Clone();
                for(int k=1;k+1<nz;k++)for(int i=1;i+1<nx;i++){int at=k*nx+i;float sum=0;for(int dk=-1;dk<=1;dk++)for(int di=-1;di<=1;di++)sum+=y[(k+dk)*nx+i+di];next[at]=Mathf.Max(open[at]&&foot[at]?hidden:under,Mathf.Min(sum/9,low[at]-s.gap));}
                y=next;
            }
            // Where the mould reaches the tabletop edge the bag rolls down to it at the wall slope instead of ending in a cut face.
            // At the head and tail end it does so along an arc about the middle of the bag there: on its side the Pharaoh lies with the head at the end of
            // the table, and the bag ended in a straight line beside that edge (Mac verify of PR 426, 2026-12-26).
            int rows=Mathf.CeilToInt(s.wrap/s.slope/s.cell);
            float Middle(int from){float sum=0;int count=0;for(int k=from;k<from+rows;k++)for(int i=0;i<nx;i++)if(y[k*nx+i]>hidden){sum+=i;count++;}return count>0?sum/count:(nx-1)*.5f;}
            float nearMiddle=Middle(0),farMiddle=Middle(nz-rows),bow=s.cell/(2*s.endRadius);
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)
            {
                float edge=Mathf.Min(Mathf.Min(i,nx-1-i),Mathf.Min(k-bow*(i-nearMiddle)*(i-nearMiddle),nz-1-k-bow*(i-farMiddle)*(i-farMiddle)));
                y[k*nx+i]=Mathf.Min(y[k*nx+i],hidden+s.slope*s.cell*Mathf.Max(-1,edge)); // one cell further down inside the tabletop, or the arc shows as teeth
            }
            var vertices=new Vector3[nx*nz];var triangles=new List<int>();
            for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)vertices[k*nx+i]=parent.InverseTransformPoint(new Vector3(x0+i*s.cell,Mathf.Min(y[k*nx+i],top+s.wrap),z0+k*s.cell));
            for(int k=0;k+1<nz;k++)for(int i=0;i+1<nx;i++){int a=k*nx+i;if(y[a]<=hidden&&y[a+1]<=hidden&&y[a+nx]<=hidden&&y[a+nx+1]<=hidden)continue;triangles.AddRange(new[]{a,a+nx,a+1,a+1,a+nx,a+nx+1});}
            var mesh=new Mesh{name="VacuumPositioner",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.vertices=vertices;mesh.triangles=triangles.ToArray();mesh.RecalculateNormals();mesh.RecalculateBounds();
            var g=new GameObject("VacuumPositioner");g.transform.SetParent(parent,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;var hiddenRenderer=g.AddComponent<MeshRenderer>();hiddenRenderer.sharedMaterial=material;hiddenRenderer.enabled=false;
            // Drawn bag. The surface above ends in a feather edge on the table and looked like spilled paint (work item N123). It stays the support
            // for the body and the drapes; what is drawn is the same surface cut at the edge height, a rounded side face and the flat welded rim.
            // At the wall slope nothing of it lies above the support, and the rim ends near the old outline, so no cloth has to be laid again.
            var points=new List<Vector3>();for(int k=0;k<nz;k++)for(int i=0;i<nx;i++)points.Add(new Vector3(x0+i*s.cell,Mathf.Min(y[k*nx+i],top+s.wrap),z0+k*s.cell));
            Drawn(g.transform,parent,points,triangles,top,s,material);
            return g;
        }
        static void Drawn(Transform bag,Transform parent,List<Vector3> v,List<int> source,float top,Settings s,Material material)
        {
            float level=top+s.edge;var tris=new List<int>();var cut=new Dictionary<(int,int),int>();var outward=new Dictionary<int,Vector3>();var border=new List<(int from,int to)>();
            int Cross(int a,int b)
            {
                var key=a<b?(a,b):(b,a);if(cut.TryGetValue(key,out int at))return at;
                v.Add(Vector3.Lerp(v[key.Item1],v[key.Item2],(level-v[key.Item1].y)/(v[key.Item2].y-v[key.Item1].y)));return cut[key]=v.Count-1;
            }
            var poly=new List<int>();
            for(int t=0;t<source.Count;t+=3)
            {
                poly.Clear();int from=-1,to=-1;
                for(int j=0;j<3;j++)
                {
                    int a=source[t+j],b=source[t+(j+1)%3];bool ina=v[a].y>=level,inb=v[b].y>=level;
                    if(ina)poly.Add(a);if(ina==inb)continue;int c=Cross(a,b);poly.Add(c);if(ina)from=c;else to=c;
                }
                for(int j=2;j<poly.Count;j++)tris.AddRange(new[]{poly[0],poly[j-1],poly[j]});
                if(from<0)continue;
                border.Add((from,to));var d=v[to]-v[from];var n=new Vector3(-d.z,0,d.x);
                outward[from]=outward.GetValueOrDefault(from)+n;outward[to]=outward.GetValueOrDefault(to)+n;
            }
            // One bag: where the surface dips under the edge height beside a leg, the cut leaves a scrap of its own. Only the largest piece is drawn.
            var root=new int[v.Count];for(int i=0;i<root.Length;i++)root[i]=i;
            int Root(int i){while(root[i]!=i)i=root[i]=root[root[i]];return i;}
            for(int t=0;t<tris.Count;t+=3){root[Root(tris[t+1])]=Root(tris[t]);root[Root(tris[t+2])]=Root(tris[t]);}
            var size=new Dictionary<int,int>();int largest=-1;foreach(int i in tris){int at=Root(i);size[at]=size.GetValueOrDefault(at)+1;if(largest<0||size[at]>size[largest])largest=at;}
            for(int t=tris.Count-3;t>=0;t-=3)if(Root(tris[t])!=largest)tris.RemoveRange(t,3);
            border.RemoveAll(b=>Root(b.from)!=largest);foreach(int i in new List<int>(outward.Keys))if(Root(i)!=largest)outward.Remove(i);
            // The rim runs round a corner instead of folding there: its direction is evened out with its neighbours' along the outline.
            for(int pass=0;pass<s.smoothPasses;pass++)
            {
                var next=new Dictionary<int,Vector3>();foreach(var o in outward)next[o.Key]=o.Value.normalized;
                foreach(var (from,to) in border){next[from]+=outward[to].normalized;next[to]+=outward[from].normalized;}
                outward=next;
            }
            // Section of the edge, outward and up in metres: the round side, the crease of the weld (twice, for a sharp line), the flat rim with the shallow
            // groove of the welding bar, and its outer edge. The outline stays; between it and the bag the film puckers, as film drawn round a bend does (N615).
            float e=s.edge,r=s.rim;var section=new[]{new Vector2(.22f*e,.76f*e),new Vector2(.36f*e,.52f*e),new Vector2(.38f*e,.3f*e),new Vector2(.3f*e,r),new Vector2(.3f*e,r),new Vector2(.55f*e,r),new Vector2(.61f*e,.45f*r),new Vector2(.67f*e,r),new Vector2(e-r,r),new Vector2(e-r,-r)};
            float Uneven(Vector3 at,float size,float shift)=>2*Mathf.PerlinNoise(at.x/size+shift,at.z/size+shift)-1;
            int Column(Vector3 at,Vector3 n)
            {
                int first=v.Count;float wide=Uneven(at,.024f,31.7f)+.5f*Uneven(at,.010f,7.3f),lift=Uneven(at,.015f,53.1f);
                for(int j=0;j<section.Length;j++)
                {
                    var q=section[j];if(j<3)q.x+=s.pucker*.1f*e*wide*(j+1)/3;else if(j<9)q.y*=1+s.pucker*lift*(j==8?.5f:1);
                    v.Add(new Vector3(at.x,top+q.y,at.z)+n*q.x);
                }
                return first;
            }
            var column=new Dictionary<int,int>();foreach(var o in outward)column[o.Key]=Column(v[o.Key],o.Value.normalized);
            foreach(var (from,to) in border)
            {
                Vector3 a0=v[from],a1=v[to],n0=outward[from].normalized,n1=outward[to].normalized;int steps=Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(a0,a1)/.003f)),top0=from,near=column[from];
                for(int k=1;k<=steps;k++)
                {
                    int top1=to,far=column[to];if(k<steps){float f=(float)k/steps;var at=Vector3.Lerp(a0,a1,f);far=Column(at,Vector3.Lerp(n0,n1,f).normalized);top1=v.Count;v.Add(at);}
                    for(int j=0;j<section.Length;j++)
                    {
                        if(j==4)continue; // the two points of the crease
                        int a=j==0?top0:near+j-1,b=j==0?top1:far+j-1,c=near+j,d=far+j;tris.AddRange(new[]{b,a,c,b,c,d});
                    }
                    top0=top1;near=far;
                }
            }
            var used=new Dictionary<int,int>();var kept=new List<Vector3>();for(int i=0;i<tris.Count;i++){if(!used.TryGetValue(tris[i],out int at)){at=used[tris[i]]=kept.Count;kept.Add(parent.InverseTransformPoint(v[tris[i]]));}tris[i]=at;}
            var mesh=new Mesh{name="VacuumPositionerDrawn",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(kept);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
            var g=new GameObject("VacuumPositionerDrawn");g.transform.SetParent(bag,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;g.AddComponent<MeshRenderer>().sharedMaterial=material;
        }
    }
}
