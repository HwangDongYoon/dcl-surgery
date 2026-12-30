using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using DCL.SoftTissue;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
// E2 asset authoring: deterministic vertex-clustered proxies of the CT organs (S0Spike method) and the render-vertex embedding, written to
// Resources/SoftTissue/<organ>-proxy.bytes with the source mesh hash. Check() verifies exact rest reconstruction and rigid following.
public static class OrganProxyBuilder
{
    public static string[] Organs=>SoftTissueScene.Organs;
    const string Folder="Assets/Resources/SoftTissue";
    static string Hash(byte[] b){using var h=SHA256.Create();return BitConverter.ToString(h.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
    internal static (float3[] v,int[] t) LoadCT(string name)
    {
        var bytes=Resources.Load<TextAsset>("CT/"+name).bytes;using var r=new BinaryReader(new MemoryStream(bytes));int nv=r.ReadInt32(),ni=r.ReadInt32();
        var v=new float3[nv];for(int i=0;i<nv;i++)v[i]=new float3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());var t=new int[ni];for(int i=0;i<ni;i++)t[i]=r.ReadInt32();return (v,t);
    }
    // Uniform-grid vertex clustering; collapsed and duplicate triangles are dropped (S0Spike.Decimate).
    static (float3[] v,int3[] t) Decimate(float3[] v,int[] t,float cell)
    {
        var map=new Dictionary<int3,int>();var sum=new List<float3>();var count=new List<int>();var remap=new int[v.Length];
        for(int i=0;i<v.Length;i++){var key=(int3)math.floor(v[i]/cell);if(!map.TryGetValue(key,out int id)){id=sum.Count;map[key]=id;sum.Add(0);count.Add(0);}sum[id]+=v[i];count[id]++;remap[i]=id;}
        var tris=new List<int3>();var seen=new HashSet<int3>();
        for(int i=0;i<t.Length;i+=3){int a=remap[t[i]],b=remap[t[i+1]],c=remap[t[i+2]];if(a==b||b==c||a==c)continue;var s=new int3(math.min(a,math.min(b,c)),a+b+c-math.min(a,math.min(b,c))-math.max(a,math.max(b,c)),math.max(a,math.max(b,c)));if(seen.Add(s))tris.Add(new int3(a,b,c));}
        return (sum.Select((x,i)=>x/count[i]).ToArray(),tris.ToArray());
    }
    static (float3[] v,int3[] t) ProxyNear(float3[] v,int[] t,int target)
    {
        float lo=1e-4f,hi=0.05f;(float3[],int3[]) best=default;
        for(int i=0;i<24;i++){float mid=math.sqrt(lo*hi);best=Decimate(v,t,mid);if(best.Item1.Length>target)lo=mid;else hi=mid;}
        return best;
    }
    static float3 Closest(float3 p,float3 a,float3 b,float3 c)
    {
        var ab=b-a;var ac=c-a;var ap=p-a;float d1=math.dot(ab,ap),d2=math.dot(ac,ap);if(d1<=0&&d2<=0)return a;
        var bp=p-b;float d3=math.dot(ab,bp),d4=math.dot(ac,bp);if(d3>=0&&d4<=d3)return b;float vc=d1*d4-d3*d2;if(vc<=0&&d1>=0&&d3<=0)return a+ab*(d1/(d1-d3));
        var cp=p-c;float d5=math.dot(ab,cp),d6=math.dot(ac,cp);if(d6>=0&&d5<=d6)return c;float vb=d5*d2-d1*d6;if(vb<=0&&d2>=0&&d6<=0)return a+ac*(d2/(d2-d6));
        float va=d3*d6-d5*d4;if(va<=0&&(d4-d3)>=0&&(d5-d6)>=0)return b+(c-b)*((d4-d3)/((d4-d3)+(d5-d6)));float den=1/(va+vb+vc);return a+ab*(vb*den)+ac*(vc*den);
    }
    public static void Build()
    {
        var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-proxyTarget");int target=at>=0?int.Parse(args[at+1]):(int)DCL.Surgery.SurgeryProfile.Load().Get("softtissue.proxy_target","count");
        Directory.CreateDirectory(Folder);
        foreach(var organ in Organs)
        {
            var profile=DCL.Surgery.SurgeryProfile.Load();int organTarget=at>=0?target:(int)profile.Get(organ=="liver"||organ=="bowel"||organ=="stomach"?$"softtissue.proxy_target_{organ}":"softtissue.proxy_target","count");
            var (rv,rt)=LoadCT(organ);var (pv,pt)=ProxyNear(rv,rt,organTarget);
            var embedTri=new int[rv.Length];var embedW=new float3[rv.Length];float maxOffset=0;
            Parallel.For(0,rv.Length,i=>
            {
                var p=rv[i];float best=float.PositiveInfinity;int bt=0;
                for(int k=0;k<pt.Length;k++){var q=Closest(p,pv[pt[k].x],pv[pt[k].y],pv[pt[k].z]);float d=math.lengthsq(p-q);if(d<best){best=d;bt=k;}}
                // Unclamped plane coordinates on the chosen triangle make the rest reconstruction exact.
                var a=pv[pt[bt].x];var e1=pv[pt[bt].y]-a;var e2=pv[pt[bt].z]-a;var n=math.normalizesafe(math.cross(e1,e2));var d0=p-a;float off=math.dot(d0,n);var inPlane=d0-n*off;
                float d00=math.dot(e1,e1),d01=math.dot(e1,e2),d11=math.dot(e2,e2),d20=math.dot(inPlane,e1),d21=math.dot(inPlane,e2),den=d00*d11-d01*d01;
                embedTri[i]=bt;embedW[i]=new float3((d11*d20-d01*d21)/den,(d00*d21-d01*d20)/den,off);
            });
            foreach(var w in embedW)maxOffset=math.max(maxOffset,math.abs(w.z));
            var path=$"{Folder}/{organ}-proxy.bytes";using(var w=new BinaryWriter(File.Create(path)))OrganProxy.Write(w,organ,Hash(Resources.Load<TextAsset>("CT/"+organ).bytes),pv,pt,embedTri,embedW,maxOffset);
            var sorted=embedW.Select(x=>math.abs(x.z)).OrderBy(x=>x).ToArray();float Q(float q)=>sorted[(int)(q*(sorted.Length-1))];
            Debug.Log($"DCL_SOFT_TISSUE_PROXY {organ} render={rv.Length} proxy={pv.Length} triangles={pt.Length} embedOffset p50={Q(0.5f)*1000:F2} p95={Q(0.95f)*1000:F2} p99={Q(0.99f)*1000:F2} max={maxOffset*1000:F2} mm");
        }
        AssetDatabase.Refresh();
    }
    // Rest reconstruction must be exact; a rigid motion of the proxy must carry every render vertex rigidly.
    public static void Check()
    {
        foreach(var organ in Organs)
        {
            using var proxy=OrganProxy.Read(Resources.Load<TextAsset>("SoftTissue/"+organ+"-proxy").bytes);var (rv,_)=LoadCT(organ);
            if(proxy.sourceSha256!=Hash(Resources.Load<TextAsset>("CT/"+organ).bytes))throw new InvalidDataException("Proxy source hash mismatch: "+organ);
            var tris=new NativeArray<int3>(proxy.triangles,Allocator.TempJob);var render=new NativeArray<float3>(rv.Length,Allocator.TempJob);
            try
            {
                float Err(Func<float3,float3> motion){using var particles=new NativeArray<float3>(proxy.vertices.Select(motion).ToArray(),Allocator.TempJob);proxy.Reconstruct(particles,0,tris,0,render).Complete();float e=0;for(int i=0;i<rv.Length;i++)e=math.max(e,math.distance(render[i],motion(rv[i])));return e;}
                var rot=quaternion.Euler(0.3f,-0.2f,0.5f);float rest=Err(p=>p),rigid=Err(p=>math.mul(rot,p)+new float3(0.01f,-0.02f,0.03f));
                if(rest>1e-6f||rigid>1e-5f)throw new InvalidOperationException($"Embedding error {organ}: rest {rest} rigid {rigid}");
                Debug.Log($"DCL_SOFT_TISSUE_E2 {organ} restError={rest:E2} rigidError={rigid:E2} maxEmbedOffset={proxy.maximumOffset:F4}");
            }
            finally{tris.Dispose();render.Dispose();}
        }
        Debug.Log("DCL_SOFT_TISSUE_E2 PASS organs="+Organs.Length+" synthetic=false clinical=false");
    }
}
