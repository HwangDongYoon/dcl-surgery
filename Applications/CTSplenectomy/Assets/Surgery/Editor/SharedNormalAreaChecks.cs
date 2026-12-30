using System;
using System.Collections.Generic;
using System.Linq;
using DCL.Surgery;
using UnityEngine;
public static class SharedNormalAreaChecks
{
    static void Need(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    public static void Check()
    {
        var profile=SurgeryProfile.Load();float r=profile.Get("needle.influence_x","m"),y=profile.Get("cut.anatomy_y","m")+r,limit=profile.Get("needle.max_displacement","m");
        var vertices=new[]{new Vector3(0,y,0),new Vector3(r/2,y,0),new Vector3(0,y,r/2),new Vector3(0,y+r/4,0),new Vector3(-r/2,y,0)};
        var a=new GameObject("normal-test-a");var b=new GameObject("normal-test-b");var fa=a.AddComponent<MeshFilter>();var fb=b.AddComponent<MeshFilter>();var ma=new Mesh();var mb=new Mesh();
        try
        {
            ma.vertices=vertices;mb.vertices=vertices;ma.triangles=new[]{0,1,2};mb.triangles=new[]{0,3,4};ma.RecalculateNormals();mb.RecalculateNormals();fa.sharedMesh=ma;fb.sharedMesh=mb;
            using(var skin=new SutureSkinBridge(new[]{fa,fb},profile,0,2))
            {
                var start=new Vector3(r/8,y,r/8);Need(skin.BeginPull(start,.02f),"weighted fixture bind failed");skin.MovePull(start+Vector3.up*limit/20);skin.StepPull(.02f);skin.Apply(Array.Empty<SutureSkinBridge.Driver>());
                var v=fa.sharedMesh.vertices;var first=Vector3.Cross(v[1]-v[0],v[2]-v[0]);var second=Vector3.Cross(v[3]-v[0],v[4]-v[0]);var expected=(first+second).normalized;var naive=(first.normalized+second.normalized).normalized;
                var na=fa.sharedMesh.normals;var nb=fb.sharedMesh.normals;Need(Vector3.Distance(expected,na[0])<1e-6f&&Vector3.Distance(expected,nb[0])<1e-6f,"shared normal lost area weighting");Need(Vector3.Distance(expected,naive)>0.01f,"fixture fails to distinguish unit averaging");
            }
            fa.sharedMesh=ma;fb.sharedMesh=mb;
            using(var skin=new SutureSkinBridge(new[]{fa,fb},profile,0,2))
            {
                var otherBefore=fb.sharedMesh.normals;var moved=new Vector3[vertices.Length];for(int i=0;i<moved.Length;i++)moved[i]=Vector3.up*limit/50;
                skin.Apply(Array.Empty<SutureSkinBridge.Driver>(),new Dictionary<MeshFilter,Vector3[]>{{fa,moved}});
                Need(fb.sharedMesh.normals.SequenceEqual(otherBefore),"unchanged part normals changed when only one part moved");
            }
            fa.sharedMesh=ma;fb.sharedMesh=mb;mb.triangles=new[]{0,2,1};mb.RecalculateNormals();
            using(var skin=new SutureSkinBridge(new[]{fa,fb},profile,0,2))
            {
                var beforeA=fa.sharedMesh.vertices;var beforeB=fb.sharedMesh.vertices;var normalA=fa.sharedMesh.normals;var normalB=fb.sharedMesh.normals;int revision=skin.AcceptedRevision;
                var start=new Vector3(r/8,y,r/8);Need(skin.BeginPull(start,.02f),"opposite fixture bind failed");skin.MovePull(start+Vector3.up*limit/20);skin.StepPull(.02f);bool rejected=false;
                try{skin.Apply(Array.Empty<SutureSkinBridge.Driver>());}catch(InvalidOperationException){rejected=true;}
                Need(rejected&&skin.AcceptedRevision==revision&&fa.sharedMesh.vertices.SequenceEqual(beforeA)&&fb.sharedMesh.vertices.SequenceEqual(beforeB)&&fa.sharedMesh.normals.SequenceEqual(normalA)&&fb.sharedMesh.normals.SequenceEqual(normalB),"opposite winding was not rejected with rollback");
            }
            Debug.Log("DCL_SHARED_NORMAL_AREA_FIXTURE PASS weighted=true oppositeRejected=true rollback=true partialPartPreserved=true synthetic=true gpu=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);UnityEngine.Object.DestroyImmediate(ma);UnityEngine.Object.DestroyImmediate(mb);}
    }
}
