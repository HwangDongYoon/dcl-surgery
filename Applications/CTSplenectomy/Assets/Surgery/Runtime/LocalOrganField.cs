using System;
using UnityEngine;
namespace DCL.Surgery
{
// Visual local response for proxy organs and membranes; parameters are not tissue measurements.
internal sealed class LocalOrganField
{
 readonly Vector3[] rest,baseGlobal,carry,weightedBase;readonly int solveIterations;readonly float[] kernel,factor;readonly int[] vertices;readonly Vector3 bary;readonly float baryKernel;
 public LocalOrganField(Vector3[] rest,int a,int b,int c,Vector3 bary,float radius,float strength,int solveIterations,Vector3[] global,Vector3[] current,Matrix4x4 frame,int[] triangles,(int[] offsets,int[] neighbours) adjacent)
 {
  if(rest==null||global==null||current==null||rest.Length!=global.Length||rest.Length!=current.Length||a<0||b<0||c<0||a>=rest.Length||b>=rest.Length||c>=rest.Length||!float.IsFinite(radius)||radius<=0||!float.IsFinite(strength)||strength<0||strength>1||solveIterations<=0||!float.IsFinite(bary.x)||!float.IsFinite(bary.y)||!float.IsFinite(bary.z)||bary.x<0||bary.y<0||bary.z<0||Mathf.Abs(bary.x+bary.y+bary.z-1)>1e-5f)throw new ArgumentException("Invalid local field");
  this.solveIterations=solveIterations;this.rest=(Vector3[])rest.Clone();baseGlobal=(Vector3[])global.Clone();carry=(Vector3[])current.Clone();vertices=new[]{a,b,c};this.bary=bary;kernel=new float[rest.Length];factor=new float[rest.Length];var anchor=rest[a]*bary.x+rest[b]*bary.y+rest[c]*bary.z;
  for(int i=0;i<rest.Length;i++)if(!Finite(rest[i])||!Finite(global[i])||!Finite(current[i]))throw new ArgumentException("Nonfinite local field");
  bool anchorFace=false;for(int i=0;i<triangles.Length;i+=3){int x=triangles[i],y=triangles[i+1],z=triangles[i+2];if((x==a||x==b||x==c)&&(y==a||y==b||y==c)&&(z==a||z==b||z==c))anchorFace=true;}if(a==b||b==c||a==c||!anchorFace)throw new ArgumentException("Invalid anchor face");
  var distance=new float[rest.Length];for(int i=0;i<distance.Length;i++)distance[i]=float.PositiveInfinity;var pending=new System.Collections.Generic.SortedSet<(float distance,int index)>();foreach(int v in vertices){float d=frame.MultiplyVector(rest[v]-anchor).magnitude;if(!float.IsFinite(d))throw new ArgumentException("Invalid distance");distance[v]=d;pending.Add((d,v));}
  while(pending.Count>0){var nearest=pending.Min;pending.Remove(nearest);if(nearest.distance>=radius)continue;for(int edge=adjacent.offsets[nearest.index];edge<adjacent.offsets[nearest.index+1];edge++){int v=adjacent.neighbours[edge];float d=nearest.distance+frame.MultiplyVector(rest[v]-rest[nearest.index]).magnitude;if(!float.IsFinite(d))throw new ArgumentException("Invalid edge");if(d>=radius||d>=distance[v])continue;if(float.IsFinite(distance[v]))pending.Remove((distance[v],v));distance[v]=d;pending.Add((d,v));}}
  for(int i=0;i<rest.Length;i++){float t=Mathf.Clamp01(distance[i]/radius);kernel[i]=1-t*t*(3-2*t);factor[i]=1-strength+strength*kernel[i];}
  baryKernel=kernel[a]*bary.x+kernel[b]*bary.y+kernel[c]*bary.z;if(!float.IsFinite(baryKernel)||baryKernel<=1e-5f)throw new ArgumentException("Anchor outside kernel support");weightedBase=Weighted(baseGlobal);
 }
 internal static (int[] offsets,int[] neighbours) BuildAdjacency(int vertexCount,int[] triangles)
 {
  if(vertexCount<0||triangles==null||triangles.Length%3!=0)throw new ArgumentException("Invalid topology");var offsets=new int[checked(vertexCount+1)];
  void Count(int x,int y){if(x<0||y<0||x>=vertexCount||y>=vertexCount)throw new ArgumentException("Invalid topology");if(x!=y){offsets[x+1]=checked(offsets[x+1]+1);offsets[y+1]=checked(offsets[y+1]+1);}}
  for(int i=0;i<triangles.Length;i+=3){Count(triangles[i],triangles[i+1]);Count(triangles[i+1],triangles[i+2]);Count(triangles[i+2],triangles[i]);}for(int i=1;i<offsets.Length;i++)offsets[i]=checked(offsets[i]+offsets[i-1]);var neighbours=new int[offsets[vertexCount]];var cursor=(int[])offsets.Clone();
  void Edge(int x,int y){if(x!=y){neighbours[cursor[x]++]=y;neighbours[cursor[y]++]=x;}}for(int i=0;i<triangles.Length;i+=3){Edge(triangles[i],triangles[i+1]);Edge(triangles[i+1],triangles[i+2]);Edge(triangles[i+2],triangles[i]);}return(offsets,neighbours);
 }
 // shortcut: only exact manifold boundary matches are joined; inspect ambiguous or near seams in the final asset.
 internal static (int[] offsets,int[] neighbours) BuildSeamAdjacency(Vector3[] rest,int[] triangles)=>BuildSeamAdjacencyWithTopology(rest,triangles,out _);
 internal static (int[] offsets,int[] neighbours) BuildSeamAdjacencyWithTopology(Vector3[] rest,int[] triangles,out WeldedSkinTopology topology)
 {
  topology=null;
  if(rest==null)throw new ArgumentException("Invalid surface vertices");var original=BuildAdjacency(rest.Length,triangles);var seen=new System.Collections.Generic.HashSet<Vector3>(rest.Length);bool duplicates=false;foreach(var vertex in rest)if(!seen.Add(vertex)){duplicates=true;break;}if(!duplicates)return original;
  WeldedSkinTopology welded;try{welded=new WeldedSkinTopology(new[]{rest},new[]{triangles});}catch(Exception e)when(e is ArgumentException||e is InvalidOperationException){return original;}if(!welded.internalSeam[0])return original;topology=welded;
  var map=welded.map[0];var representative=new System.Collections.Generic.Dictionary<int,int>();var extra=new System.Collections.Generic.List<(int,int)>();for(int i=0;i<map.Length;i++){if(representative.TryGetValue(map[i],out int first))extra.Add((first,i));else representative.Add(map[i],i);}if(extra.Count==0)return original;
  var offsets=new int[rest.Length+1];for(int i=0;i<rest.Length;i++)offsets[i+1]=original.offsets[i+1]-original.offsets[i];foreach(var pair in extra){offsets[pair.Item1+1]++;offsets[pair.Item2+1]++;}for(int i=1;i<offsets.Length;i++)offsets[i]=checked(offsets[i]+offsets[i-1]);var neighbours=new int[offsets[rest.Length]];var cursor=(int[])offsets.Clone();for(int i=0;i<rest.Length;i++)for(int j=original.offsets[i];j<original.offsets[i+1];j++)neighbours[cursor[i]++]=original.neighbours[j];foreach(var pair in extra){neighbours[cursor[pair.Item1]++]=pair.Item2;neighbours[cursor[pair.Item2]++]=pair.Item1;}return(offsets,neighbours);
 }
 static bool Finite(Vector3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
 Vector3[] Weighted(Vector3[] delta)
 {
  if(delta==null||delta.Length!=rest.Length)throw new ArgumentException("Invalid field size");var result=new Vector3[rest.Length];for(int i=0;i<delta.Length;i++){if(!Finite(delta[i]))throw new ArgumentException("Nonfinite field delta");result[i]=delta[i]*factor[i];}
  var wanted=delta[vertices[0]]*bary.x+delta[vertices[1]]*bary.y+delta[vertices[2]]*bary.z;var actual=result[vertices[0]]*bary.x+result[vertices[1]]*bary.y+result[vertices[2]]*bary.z;var correction=(wanted-actual)/baryKernel;
  for(int i=0;i<result.Length;i++)result[i]+=correction*kernel[i];return result;
 }
 LocalOrganField(LocalOrganField source,Vector3[] global,Vector3[] current)
 {
  if(global==null||current==null||global.Length!=source.rest.Length||current.Length!=source.rest.Length)throw new ArgumentException("Invalid local rebase");
  for(int i=0;i<global.Length;i++)if(!Finite(global[i])||!Finite(current[i]))throw new ArgumentException("Nonfinite local rebase");
  solveIterations=source.solveIterations;rest=source.rest;kernel=source.kernel;factor=source.factor;vertices=source.vertices;bary=source.bary;baryKernel=source.baryKernel;baseGlobal=(Vector3[])global.Clone();carry=(Vector3[])current.Clone();weightedBase=Weighted(baseGlobal);
 }
 internal LocalOrganField Rebase(Vector3[] global,Vector3[] current)=>new LocalOrganField(this,global,current);
 internal Vector3 Anchor(Vector3[] values)=>values[vertices[0]]*bary.x+values[vertices[1]]*bary.y+values[vertices[2]]*bary.z;
 // shortcut: numerical contact correction is a visual approximation, not measured tissue mechanics.
 internal bool TryCorrectRaw(Vector3[] raw,Vector3 desired,Func<Vector3,Vector3> map,Matrix4x4 frame,float maximum,float tolerance,out bool corrected)
 {
  corrected=false;Vector3 Evaluate(Vector3 c)=>map(raw[vertices[0]]+c*kernel[vertices[0]])*bary.x+map(raw[vertices[1]]+c*kernel[vertices[1]])*bary.y+map(raw[vertices[2]]+c*kernel[vertices[2]])*bary.z;
  Vector3 correction=Vector3.zero;float errorLimit=tolerance*tolerance,step=tolerance;
  try{for(int iteration=0;iteration<solveIterations;iteration++)
  {
   var value=Evaluate(correction);var residual=frame.MultiplyVector(desired-value);float error=residual.sqrMagnitude;if(!float.IsFinite(error))return false;
   if(error<=errorLimit){for(int i=0;i<raw.Length;i++)if(!Finite(raw[i]+correction*kernel[i]))return false;for(int i=0;i<raw.Length;i++)raw[i]+=correction*kernel[i];corrected=correction.sqrMagnitude>0;return true;}
   var x=frame.MultiplyVector(Evaluate(correction+Vector3.right*step)-value)/step;var y=frame.MultiplyVector(Evaluate(correction+Vector3.up*step)-value)/step;var z=frame.MultiplyVector(Evaluate(correction+Vector3.forward*step)-value)/step;
   float determinant=Vector3.Dot(x,Vector3.Cross(y,z));if(!float.IsFinite(determinant)||determinant==0)return false;
   var update=new Vector3(Vector3.Dot(residual,Vector3.Cross(y,z)),Vector3.Dot(x,Vector3.Cross(residual,z)),Vector3.Dot(x,Vector3.Cross(y,residual)))/determinant;
   if(!Finite(update))return false;float worldLength=frame.MultiplyVector(update).magnitude;if(!float.IsFinite(worldLength))return false;if(worldLength>maximum)update*=maximum/worldLength;
   bool improved=false;for(int attempt=0;attempt<solveIterations;attempt++){var candidate=correction+update;float next=frame.MultiplyVector(desired-Evaluate(candidate)).sqrMagnitude;if(float.IsFinite(next)&&next<error){correction=candidate;improved=true;break;}update*=.5f;}
   if(!improved)return false;
  }}catch(InvalidOperationException){return false;}
  return false;
 }
 internal Vector3[] Held(Vector3[] global)
 {
  if(global==null||global.Length!=rest.Length)throw new ArgumentException("Invalid global field");var delta=new Vector3[global.Length];for(int i=0;i<delta.Length;i++)delta[i]=global[i]-baseGlobal[i];var weighted=Weighted(delta);for(int i=0;i<weighted.Length;i++)weighted[i]+=carry[i];return weighted;
 }
 internal Vector3[] Released(Vector3[] global,float fraction)
 {
  if(!float.IsFinite(fraction)||fraction<0||fraction>1)throw new ArgumentException("Invalid carry fraction");var now=Weighted(global);var original=weightedBase;for(int i=0;i<now.Length;i++)now[i]+=(carry[i]-original[i])*fraction;return now;
 }
}

}
