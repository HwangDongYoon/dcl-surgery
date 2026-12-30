using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;

public static class SkinNormalParallelParityChecks
{
    static Vector3[] Run(int chunks)
    {
        var profile=SurgeryProfile.Load();var field=typeof(SurgeryProfile).GetField("parameters",BindingFlags.Instance|BindingFlags.NonPublic);var parameter=((IDictionary)field.GetValue(profile))["skin.pull.parallel_chunks"];parameter.GetType().GetField("value").SetValue(parameter,(float)chunks);
        float radius=profile.Get("needle.influence_x","m"),y=profile.Get("cut.anatomy_y","m")+radius,limit=profile.Get("needle.max_displacement","m");
        var a=new GameObject("A");var b=new GameObject("B");var ma=new Mesh();var mb=new Mesh();var p0=new Vector3(-radius/2,y,-radius/2);var p1=new Vector3(radius/2,y,-radius/2);var p2=new Vector3(radius/2,y,radius/2);var p3=new Vector3(-radius/2,y+radius/4,radius/2);
        ma.vertices=new[]{p0,p1,p2};ma.triangles=new[]{0,1,2};b.transform.localScale=new Vector3(2,1,2);mb.vertices=new[]{new Vector3(p0.x/2,p0.y,p0.z/2),new Vector3(p2.x/2,p2.y,p2.z/2),new Vector3(p3.x/2,p3.y,p3.z/2)};mb.triangles=new[]{0,1,2};ma.RecalculateNormals();mb.RecalculateNormals();var fa=a.AddComponent<MeshFilter>();var fb=b.AddComponent<MeshFilter>();fa.sharedMesh=ma;fb.sharedMesh=mb;
        try
        {
            using(var skin=new SutureSkinBridge(new[]{fa,fb},profile,0,2))
            {
                var start=(p0+p2+p3)/3;if(!skin.BeginPull(start,.02f))throw new Exception("skin grab failed");skin.MovePull(start+Vector3.up*limit/10);skin.StepPull(.02f);skin.Apply(Array.Empty<SutureSkinBridge.Driver>());
                return fa.sharedMesh.vertices.Concat(fa.sharedMesh.normals).Concat(fb.sharedMesh.vertices).Concat(fb.sharedMesh.normals).ToArray();
            }
        }
        finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);UnityEngine.Object.DestroyImmediate(ma);UnityEngine.Object.DestroyImmediate(mb);}
    }
    public static void Check(){if(!Run(1).SequenceEqual(Run(8)))throw new Exception("serial and parallel skin outputs differ");Debug.Log("DCL_SKIN_NORMAL_PARALLEL_PARITY PASS serial=1 parallel=8 exact=true scaled=true synthetic=true clinical=false");}
}
