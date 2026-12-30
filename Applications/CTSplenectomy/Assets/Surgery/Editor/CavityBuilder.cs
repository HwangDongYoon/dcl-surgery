using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using DCL.Surgery;
using DCL.SoftTissue;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
// E3 asset authoring: peritoneal cavity SDF. The CT body surface is offset inward by a body-wall thickness derived from the CT itself:
// the organs abut the peritoneum, so a low percentile of the organ-to-skin depth over all organ proxy vertices estimates the wall.
public static class CavityBuilder
{
    // The CT body is an open, non-manifold trunk slab, so the field is built on the grid: unsigned distance from a triangle bucket search
    // (clamped to `reach`), sign from a 6-connected flood of the exterior that starts at the x/y grid borders. The grid's z range is the
    // slab itself, so the open cranial/caudal cuts cannot leak into the trunk. Accuracy is about one cell.
    internal static float[] BodyField(float3[] v,int[] t,float3 lo,int3 size,float cell,float reach)
    {
        float bucket=cell*2;var buckets=new System.Collections.Generic.Dictionary<int3,System.Collections.Generic.List<int>>();
        for(int f=0;f<t.Length/3;f++){var a=v[t[3*f]];var b=v[t[3*f+1]];var c=v[t[3*f+2]];var mn=(int3)math.floor(math.min(a,math.min(b,c))/bucket);var mx=(int3)math.floor(math.max(a,math.max(b,c))/bucket);
            for(int z=mn.z;z<=mx.z;z++)for(int y=mn.y;y<=mx.y;y++)for(int x=mn.x;x<=mx.x;x++){var k=new int3(x,y,z);if(!buckets.TryGetValue(k,out var l))buckets[k]=l=new System.Collections.Generic.List<int>();l.Add(f);}}
        int rings=(int)math.ceil(reach/bucket)+1;var dist=new float[size.x*size.y*size.z];
        Parallel.For(0,size.z,z=>{for(int y=0;y<size.y;y++)for(int x=0;x<size.x;x++)
        {
            var p=lo+new float3(x,y,z)*cell;var home=(int3)math.floor(p/bucket);float best=reach*reach;
            for(int dz=-rings;dz<=rings;dz++)for(int dy=-rings;dy<=rings;dy++)for(int dx=-rings;dx<=rings;dx++)
                if(buckets.TryGetValue(home+new int3(dx,dy,dz),out var list))foreach(int f in list){var q=OrganProxyBuilderClosest(p,v[t[3*f]],v[t[3*f+1]],v[t[3*f+2]]);best=math.min(best,math.lengthsq(p-q));}
            dist[x+size.x*(y+size.y*z)]=math.sqrt(best);
        }});
        var outside=new bool[dist.Length];var queue=new System.Collections.Generic.Queue<int3>();float surface=cell*0.87f;
        void Seed(int x,int y,int z){int i=x+size.x*(y+size.y*z);if(!outside[i]&&dist[i]>=surface){outside[i]=true;queue.Enqueue(new int3(x,y,z));}}
        for(int z=0;z<size.z;z++){for(int x=0;x<size.x;x++){Seed(x,0,z);Seed(x,size.y-1,z);}for(int y=0;y<size.y;y++){Seed(0,y,z);Seed(size.x-1,y,z);}}
        var steps=new[]{new int3(1,0,0),new int3(-1,0,0),new int3(0,1,0),new int3(0,-1,0),new int3(0,0,1),new int3(0,0,-1)};
        while(queue.Count>0){var c=queue.Dequeue();foreach(var d in steps){var n=c+d;if(math.any(n<0)||math.any(n>=size))continue;Seed(n.x,n.y,n.z);}}
        for(int i=0;i<dist.Length;i++)if(!outside[i])dist[i]=-dist[i];
        return dist;
    }
    static float3 OrganProxyBuilderClosest(float3 p,float3 a,float3 b,float3 c)
    {
        var ab=b-a;var ac=c-a;var ap=p-a;float d1=math.dot(ab,ap),d2=math.dot(ac,ap);if(d1<=0&&d2<=0)return a;
        var bp=p-b;float d3=math.dot(ab,bp),d4=math.dot(ac,bp);if(d3>=0&&d4<=d3)return b;float vc=d1*d4-d3*d2;if(vc<=0&&d1>=0&&d3<=0)return a+ab*(d1/(d1-d3));
        var cp=p-c;float d5=math.dot(ab,cp),d6=math.dot(ac,cp);if(d6>=0&&d5<=d6)return c;float vb=d5*d2-d1*d6;if(vb<=0&&d2>=0&&d6<=0)return a+ac*(d2/(d2-d6));
        float va=d3*d6-d5*d4;if(va<=0&&(d4-d3)>=0&&(d5-d6)>=0)return b+(c-b)*((d4-d3)/((d4-d3)+(d5-d6)));float den=1/(va+vb+vc);return a+ab*(vb*den)+ac*(vc*den);
    }
    public static void Build()
    {
        var profile=SurgeryProfile.Load();float cell=profile.Get("softtissue.cavity_cell","m"),percentile=profile.Get("softtissue.wall_percentile","ratio");
        var (bv,bt)=OrganProxyBuilder.LoadCT("body");
        var bmin=(float3)bv.Aggregate(math.min);var bmax=(float3)bv.Aggregate(math.max);var lo=new float3(bmin.x-cell*3,bmin.y-cell*3,bmin.z);var hi=new float3(bmax.x+cell*3,bmax.y+cell*3,bmax.z);var size=(int3)math.floor((hi-lo)/cell)+1;
        var raw=BodyField(bv,bt,lo,size,cell,0.06f);
        var field=new CavityField(size,lo,cell,Unity.Collections.Allocator.Temp);for(int i=0;i<raw.Length;i++)field.values[i]=raw[i];
        // Organ-to-skin depth over every proxy vertex (positive inside the skin).
        var depths=OrganProxyBuilder.Organs.SelectMany(o=>OrganProxy.Read(File.ReadAllBytes($"Assets/Resources/SoftTissue/{o}-proxy.bytes")).vertices).Select(p=>-field.Distance(p)).OrderBy(x=>x).ToArray();field.Dispose();
        float wall=depths[(int)(percentile*(depths.Length-1))];
        Debug.Log($"DCL_SOFT_TISSUE_CAVITY organDepth min={depths[0]:F4} p{percentile*100:F0}={wall:F4} median={depths[depths.Length/2]:F4} outsideSkin={depths.Count(d=>d<0)}");
        var values=raw.Select(d=>d+wall).ToArray();
        string sha;using(var h=SHA256.Create())sha=BitConverter.ToString(h.ComputeHash(Resources.Load<TextAsset>("CT/body").bytes)).Replace("-","").ToLowerInvariant();
        using(var w=new BinaryWriter(File.Create("Assets/Resources/SoftTissue/cavity.bytes")))
        {w.Write(System.Text.Encoding.ASCII.GetBytes("DCLSTC01"));w.Write(sha);w.Write(wall);w.Write(lo.x);w.Write(lo.y);w.Write(lo.z);w.Write(cell);w.Write(size.x);w.Write(size.y);w.Write(size.z);foreach(var v in values)w.Write(v);}
        AssetDatabase.Refresh();Debug.Log($"DCL_SOFT_TISSUE_CAVITY wall={wall:F4} m grid={size} cell={cell}");
    }
}
