using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
namespace DCL.Surgery
{
    internal sealed class WeldedSkinTopology
    {
        readonly struct Edge
        {
            internal readonly int part,a,b;internal readonly Vector3 from,to,normal;
            internal Edge(int part,int a,int b,Vector3 from,Vector3 to,Vector3 normal){this.part=part;this.a=a;this.b=b;this.from=from;this.to=to;this.normal=normal;}
        }
        internal readonly Vector3[] vertices;internal readonly int[] triangles,triangleStarts;internal readonly int[][] map,adjacency,seamVertices,seamFaces,seamFaceVertices;internal readonly bool[] internalSeam;internal readonly int[] normalOffsets,normalParts,normalFaces,seamOffsets,seamParts,seamVertex;
        static int Compare(Vector3 a,Vector3 b){int x=a.x.CompareTo(b.x);if(x!=0)return x;int y=a.y.CompareTo(b.y);return y!=0?y:a.z.CompareTo(b.z);}
        // Start-up stage 2 (2026-12-13): the suture bridge's topology (about 2 s) is a pure function of these arguments, so it is looked up in
        // Resources/SkinTopologyCache.bytes under a key of all of them (see StartupCache); a miss builds it live. -surgeryWriteSkinTopologyCache <file> records.
        const string CacheAlgorithm="welded-skin-topology.1";
        static StartupCache cache;
        internal static WeldedSkinTopology Cached(Vector3[][] positions,int[][] faces,int[][] equivalent,int[][] sourceIds,bool buildNormalAdjacency)
        {
            cache??=new StartupCache("SkinTopologyCache","skin_topology","-surgeryWriteSkinTopologyCache");
            string key;using(var k=new StartupCache.Key(CacheAlgorithm)){k.Add(positions).Add(faces).Add(equivalent).Add(sourceIds).Add(buildNormalAdjacency);key=k.Done();}
            var stored=cache.Find(key);
            if(stored!=null){using var r=new BinaryReader(new MemoryStream(stored));Debug.Log("DCL_STARTUP_CACHE skin_topology HIT");return new WeldedSkinTopology(r);}
            var live=new WeldedSkinTopology(positions,faces,equivalent,sourceIds,buildNormalAdjacency);
            if(cache.Recording){var buffer=new MemoryStream();using(var w=new BinaryWriter(buffer))live.Write(w);cache.Store(key,buffer.ToArray());}
            return live;
        }
        void Write(BinaryWriter w)
        {
            StartupCache.Write(w,vertices);StartupCache.Write(w,triangles);StartupCache.Write(w,triangleStarts);StartupCache.Write(w,map);StartupCache.Write(w,adjacency);
            StartupCache.Write(w,seamVertices);StartupCache.Write(w,seamFaces);StartupCache.Write(w,seamFaceVertices);StartupCache.Write(w,internalSeam);
            StartupCache.Write(w,normalOffsets);StartupCache.Write(w,normalParts);StartupCache.Write(w,normalFaces);StartupCache.Write(w,seamOffsets);StartupCache.Write(w,seamParts);StartupCache.Write(w,seamVertex);
        }
        WeldedSkinTopology(BinaryReader r)
        {
            vertices=StartupCache.Read<Vector3>(r);triangles=StartupCache.Read<int>(r);triangleStarts=StartupCache.Read<int>(r);map=StartupCache.ReadJagged<int>(r);adjacency=StartupCache.ReadJagged<int>(r);
            seamVertices=StartupCache.ReadJagged<int>(r);seamFaces=StartupCache.ReadJagged<int>(r);seamFaceVertices=StartupCache.ReadJagged<int>(r);internalSeam=StartupCache.Read<bool>(r);
            normalOffsets=StartupCache.Read<int>(r);normalParts=StartupCache.Read<int>(r);normalFaces=StartupCache.Read<int>(r);seamOffsets=StartupCache.Read<int>(r);seamParts=StartupCache.Read<int>(r);seamVertex=StartupCache.Read<int>(r);
        }
        internal WeldedSkinTopology(Vector3[][] positions,int[][] faces,int[][] equivalent=null):this(positions,faces,equivalent,null){}
        internal WeldedSkinTopology(Vector3[][] positions,int[][] faces,int[][] equivalent,int[][] sourceIds):this(positions,faces,equivalent,sourceIds,false){}
        internal WeldedSkinTopology(Vector3[][] positions,int[][] faces,int[][] equivalent,int[][] sourceIds,bool buildNormalAdjacency)
        {
            if(positions==null||faces==null||positions.Length!=faces.Length)throw new ArgumentException("Invalid skin parts");
            var starts=new int[positions.Length];triangleStarts=new int[positions.Length];int total=0,faceTotal=0;
            for(int i=0;i<positions.Length;i++){if(positions[i]==null||faces[i]==null||faces[i].Length%3!=0)throw new ArgumentException("Invalid skin topology");starts[i]=total;total+=positions[i].Length;triangleStarts[i]=faceTotal/3;faceTotal+=faces[i].Length;}
            var parent=new int[total];var localParent=new int[total];internalSeam=new bool[positions.Length];for(int i=0;i<total;i++){parent[i]=i;localParent[i]=i;}
            int Root(int x){while(parent[x]!=x){parent[x]=parent[parent[x]];x=parent[x];}return x;}
            void Union(int a,int b){a=Root(a);b=Root(b);if(a!=b)parent[b]=a;}
            int LocalRoot(int x){while(localParent[x]!=x){localParent[x]=localParent[localParent[x]];x=localParent[x];}return x;}
            void LocalUnion(int a,int b){a=LocalRoot(a);b=LocalRoot(b);if(a!=b)localParent[b]=a;}
            if(sourceIds!=null)
            {
                if(sourceIds.Length!=positions.Length)throw new ArgumentException("Invalid source identity parts");var byId=new Dictionary<int,Vector3>();
                for(int p=0;p<positions.Length;p++)
                {
                    if(sourceIds[p]==null||sourceIds[p].Length!=positions[p].Length)throw new ArgumentException("Invalid source identity count");
                    for(int i=0;i<positions[p].Length;i++){int id=sourceIds[p][i];var point=positions[p][i];if(id<0||!float.IsFinite(point.x)||!float.IsFinite(point.y)||!float.IsFinite(point.z))throw new ArgumentException("Invalid source identity");if(byId.TryGetValue(id,out var previous)&&!previous.Equals(point))throw new InvalidOperationException("Source ID position mismatch");byId[id]=point;}
                }
            }
            if(equivalent!=null){if(equivalent.Length!=positions.Length)throw new ArgumentException("Invalid equivalent skin parts");for(int p=0;p<equivalent.Length;p++)foreach(int q in equivalent[p]){if(q<0||q>=positions.Length||positions[p].Length!=positions[q].Length)throw new ArgumentException("Invalid equivalent skin part");for(int i=0;i<positions[p].Length;i++){if(!positions[p][i].Equals(positions[q][i])||(sourceIds!=null&&sourceIds[p][i]!=sourceIds[q][i]))throw new ArgumentException("Unequal equivalent skin points");Union(starts[p]+i,starts[q]+i);}}}
            bool VerifiedEdge(Edge a,Edge b)=>sourceIds!=null&&sourceIds[a.part][a.a]==sourceIds[b.part][b.b]&&sourceIds[a.part][a.b]==sourceIds[b.part][b.a];
            var edges=new Dictionary<(Vector3,Vector3),List<Edge>>();var links=new HashSet<int>[positions.Length];for(int i=0;i<links.Length;i++)links[i]=new HashSet<int>();
            for(int part=0;part<positions.Length;part++)
            {
                var v=positions[part];var f=faces[part];for(int i=0;i<f.Length;i+=3){int a=f[i],b=f[i+1],c=f[i+2];if(a<0||b<0||c<0||a>=v.Length||b>=v.Length||c>=v.Length)throw new ArgumentException("Invalid skin index");var normal=Vector3.Cross(v[b]-v[a],v[c]-v[a]);if(!float.IsFinite(normal.sqrMagnitude)||normal.sqrMagnitude==0)throw new ArgumentException("Invalid skin face");
                    void Add(int x,int y){var from=v[x];var to=v[y];var key=Compare(from,to)<0?(from,to):(to,from);if(!edges.TryGetValue(key,out var list)){list=new List<Edge>();edges.Add(key,list);}list.Add(new Edge(part,x,y,from,to,normal));}Add(a,b);Add(b,c);Add(c,a);}
            }
            var checkedPairs=new HashSet<(int,int)>();foreach(var item in edges){var e=item.Value;if(e.Count!=2||!e[0].from.Equals(e[1].to)||!e[0].to.Equals(e[1].from)||(sourceIds!=null?!VerifiedEdge(e[0],e[1]):Vector3.Dot(e[0].normal,e[1].normal)<=0))continue;if(e[0].part==e[1].part){if(e[0].a==e[1].b&&e[0].b==e[1].a)continue;int start=starts[e[0].part];Union(start+e[0].a,start+e[1].b);Union(start+e[0].b,start+e[1].a);LocalUnion(start+e[0].a,start+e[1].b);LocalUnion(start+e[0].b,start+e[1].a);internalSeam[e[0].part]=true;continue;}if(equivalent!=null&&Array.IndexOf(equivalent[e[0].part],e[1].part)>=0&&(e[0].a!=e[1].b||e[0].b!=e[1].a)){foreach(int q in equivalent[e[0].part]){internalSeam[q]=true;LocalUnion(starts[q]+e[0].a,starts[q]+e[1].b);LocalUnion(starts[q]+e[0].b,starts[q]+e[1].a);}}links[e[0].part].Add(e[1].part);links[e[1].part].Add(e[0].part);Union(starts[e[0].part]+e[0].a,starts[e[1].part]+e[1].b);Union(starts[e[0].part]+e[0].b,starts[e[1].part]+e[1].a);var pair=e[0].part<e[1].part?(e[0].part,e[1].part):(e[1].part,e[0].part);if(checkedPairs.Add(pair)){var left=positions[pair.Item1];var right=positions[pair.Item2];bool same=left.Length==right.Length;for(int i=0;same&&i<left.Length;i++)same=left[i].Equals(right[i])&&(sourceIds==null||sourceIds[pair.Item1][i]==sourceIds[pair.Item2][i]);if(same)for(int i=0;i<left.Length;i++)Union(starts[pair.Item1]+i,starts[pair.Item2]+i);}}
            if(equivalent!=null)for(int p=0;p<equivalent.Length;p++)foreach(int q in equivalent[p]){internalSeam[q]|=internalSeam[p];for(int i=0;i<positions[p].Length;i++){int root=LocalRoot(starts[p]+i)-starts[p];if(root!=i)LocalUnion(starts[q]+i,starts[q]+root);}}
            adjacency=new int[links.Length][];for(int i=0;i<links.Length;i++){adjacency[i]=new int[links[i].Count];links[i].CopyTo(adjacency[i]);Array.Sort(adjacency[i]);}
            var ambiguous=new HashSet<int>();
            if(sourceIds!=null)
            {
            for(int p=0;p<positions.Length;p++){var local=new Dictionary<int,int>();for(int i=0;i<positions[p].Length;i++){int root=Root(starts[p]+i),lr=LocalRoot(starts[p]+i);if(local.TryGetValue(root,out int first)){if(first!=lr)ambiguous.Add(root);}else local.Add(root,lr);}}
            var fans=new Dictionary<int,Dictionary<int,int>>();var incoming=new Dictionary<int,HashSet<int>>();foreach(int root in ambiguous){fans.Add(root,new Dictionary<int,int>());incoming.Add(root,new HashSet<int>());}
            for(int p=0;p<faces.Length;p++)for(int i=0;i<faces[p].Length;i+=3){int a=Root(starts[p]+faces[p][i]),b=Root(starts[p]+faces[p][i+1]),c=Root(starts[p]+faces[p][i+2]);void Add(int center,int next,int previous){if(!fans.TryGetValue(center,out var fan))return;if(center==next||center==previous||next==previous||fan.ContainsKey(next)||!incoming[center].Add(previous))throw new InvalidOperationException("Invalid candidate seam fan");fan.Add(next,previous);}Add(a,b,c);Add(b,c,a);Add(c,a,b);}
            foreach(var item in fans){var fan=item.Value;if(fan.Count<3)throw new InvalidOperationException("Incomplete candidate seam fan");int start=-1;foreach(int x in fan.Keys){start=x;break;}int walk=start;var seen=new HashSet<int>();while(seen.Add(walk)&&fan.TryGetValue(walk,out walk)){}if(walk!=start||seen.Count!=fan.Count)throw new InvalidOperationException("Disconnected candidate seam fan root="+item.Key+" start="+start+" walk="+walk+" seen="+seen.Count+" count="+fan.Count);}
            }
            var roots=new Dictionary<int,int>();var output=new List<Vector3>();map=new int[positions.Length][];
            for(int part=0;part<positions.Length;part++){var used=new Dictionary<int,int>();map[part]=new int[positions[part].Length];for(int i=0;i<map[part].Length;i++){int r=Root(starts[part]+i);if(used.TryGetValue(r,out int first)){if(LocalRoot(starts[part]+first)!=LocalRoot(starts[part]+i)&&!ambiguous.Contains(r))throw new InvalidOperationException("Skin seam joins unverified vertices within one part");}else used.Add(r,i);if(!roots.TryGetValue(r,out int next)){next=output.Count;roots.Add(r,next);output.Add(positions[part][i]);}else if(!output[next].Equals(positions[part][i]))throw new InvalidOperationException("Welded skin vertices differ");map[part][i]=next;}}
            var seam=new HashSet<int>();foreach(var item in edges){var e=item.Value;if(e.Count!=2||!e[0].from.Equals(e[1].to)||!e[0].to.Equals(e[1].from)||(sourceIds!=null?!VerifiedEdge(e[0],e[1]):Vector3.Dot(e[0].normal,e[1].normal)<=0)||(e[0].part==e[1].part&&e[0].a==e[1].b&&e[0].b==e[1].a)||(e[0].part!=e[1].part&&equivalent!=null&&Array.IndexOf(equivalent[e[0].part],e[1].part)>=0&&e[0].a==e[1].b&&e[0].b==e[1].a))continue;seam.Add(map[e[0].part][e[0].a]);seam.Add(map[e[0].part][e[0].b]);}
            seamVertices=new int[positions.Length][];seamFaces=new int[positions.Length][];for(int p=0;p<positions.Length;p++){var local=new HashSet<int>();var selectedFaces=new List<int>();for(int i=0;i<faces[p].Length;i+=3){bool selected=false;for(int j=0;j<3;j++){int v=faces[p][i+j];if(seam.Contains(map[p][v])){local.Add(v);selected=true;}}if(selected)selectedFaces.Add(i);}seamVertices[p]=new int[local.Count];local.CopyTo(seamVertices[p]);Array.Sort(seamVertices[p]);seamFaces[p]=selectedFaces.ToArray();}
            if(buildNormalAdjacency)
            {
                seamFaceVertices=new int[positions.Length][];
                for(int p=0;p<positions.Length;p++){var usedFaces=new HashSet<int>();foreach(int i in seamFaces[p]){usedFaces.Add(faces[p][i]);usedFaces.Add(faces[p][i+1]);usedFaces.Add(faces[p][i+2]);}seamFaceVertices[p]=new int[usedFaces.Count];usedFaces.CopyTo(seamFaceVertices[p]);Array.Sort(seamFaceVertices[p]);}
            }
            vertices=output.ToArray();triangles=new int[faceTotal];int cursor=0;for(int p=0;p<faces.Length;p++)foreach(int index in faces[p])triangles[cursor++]=map[p][index];
            if(buildNormalAdjacency)
            {
                seamOffsets=new int[vertices.Length+1];for(int p=0;p<seamVertices.Length;p++)foreach(int v in seamVertices[p])seamOffsets[map[p][v]+1]++;
                for(int i=1;i<seamOffsets.Length;i++)seamOffsets[i]+=seamOffsets[i-1];seamParts=new int[seamOffsets[vertices.Length]];seamVertex=new int[seamParts.Length];var seamNext=(int[])seamOffsets.Clone();
                for(int p=0;p<seamVertices.Length;p++)foreach(int v in seamVertices[p]){int at=seamNext[map[p][v]]++;seamParts[at]=p;seamVertex[at]=v;}
                normalOffsets=new int[vertices.Length+1];
                for(int p=0;p<faces.Length;p++)foreach(int i in seamFaces[p])for(int j=0;j<3;j++){int id=map[p][faces[p][i+j]];if(seam.Contains(id))normalOffsets[id+1]++;}
                for(int i=1;i<normalOffsets.Length;i++)normalOffsets[i]+=normalOffsets[i-1];
                normalParts=new int[normalOffsets[vertices.Length]];normalFaces=new int[normalParts.Length];var next=(int[])normalOffsets.Clone();
                for(int p=0;p<faces.Length;p++)for(int k=0;k<seamFaces[p].Length;k++){int i=seamFaces[p][k];for(int j=0;j<3;j++){int id=map[p][faces[p][i+j]];if(seam.Contains(id)){int at=next[id]++;normalParts[at]=p;normalFaces[at]=k;}}}
            }
        }
    }
}
