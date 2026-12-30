using System.Collections.Generic;
using System.Reflection;
using DCL.Surgery;
using UnityEngine;
// Measurement only: builds the world (which presses the organ bed and restores its volume, logging [SpleenBed] lines),
// then reports the stage-6 risen-spleen visibility probe. Engineering check, synthetic, clinicalValidation=false.
public static class SpleenBedVolumeCheck
{
    const BindingFlags H=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    public static void Check()
    {
        var root=new GameObject("spleen bed volume check");var session=root.AddComponent<SurgerySession>();var world=root.AddComponent<SurgeryWorld>();
        try
        {
            world.Initialize(session);typeof(SurgerySession).GetField("world",H).SetValue(session,world);typeof(SurgerySession).GetField("selfTesting",H).SetValue(session,true);
            typeof(SurgerySession).GetProperty("StageIndex").SetValue(session,6);typeof(SurgerySession).GetProperty("IsHome").SetValue(session,false);((HashSet<int>[])typeof(SurgerySession).GetField("records",H).GetValue(session))[6].UnionWith(new[]{0,1});
            world.Interaction.FillStage(5);world.SetStage(6,new HashSet<int>{0,1},false,false,false);world.SetView("operative");
            Debug.Log("DCL_SPLEEN_BED_CHECK "+typeof(SurgeryWorld).GetMethod("SpleenVisibilityProbe",H).Invoke(world,null));
            // Organ against organ: vertices of each reference organ inside each other organ (signed distance), to see whether the volume restore pushes organs into one another.
            var organs=(Dictionary<string,GameObject>)typeof(SurgeryWorld).GetField("referenceOrgans",H).GetValue(world);float tolerance=SurgeryProfile.Load().Get("needle.float_tolerance","m");
            var ids=new[]{"liver","stomach","bowel","kidneys"};var world_=new Dictionary<string,Vector3[]>();var fields=new Dictionary<string,SignedMeshDistance>();
            foreach(var id in ids){if(!organs.ContainsKey(id))continue;var f=organs[id].GetComponent<MeshFilter>();var v=f.sharedMesh.vertices;var w=new Vector3[v.Length];for(int i=0;i<v.Length;i++)w[i]=f.transform.TransformPoint(v[i]);world_[id]=w;
                try{fields[id]=new SignedMeshDistance(w,f.sharedMesh.triangles,tolerance);}catch(System.ArgumentException e){Debug.Log("DCL_SPLEEN_BED_PAIR field "+id+" unavailable: "+e.Message);}}
            foreach(var a in world_.Keys)foreach(var b in fields.Keys){if(a==b)continue;int inside=0;float deepest=0;foreach(var q in world_[a])if(fields[b].TryDistance(q,out float d)&&d<0){inside++;deepest=Mathf.Min(deepest,d);}
                Debug.Log("DCL_SPLEEN_BED_PAIR "+a+"->"+b+" inside="+inside+"/"+world_[a].Length+" deepest="+(-deepest*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+"mm");}
            try{world.VerifyVisualGeometry();Debug.Log("DCL_SPLEEN_BED_VERIFY_VISUAL PASS");}catch(System.Exception e){Debug.Log("DCL_SPLEEN_BED_VERIFY_VISUAL FAIL "+e.Message);}
        }
        finally{Object.DestroyImmediate(root);}
    }
}
