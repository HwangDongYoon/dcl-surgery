using System;
using System.IO;
using System.Linq;
using DCL.SoftTissue;
using Unity.Mathematics;
using UnityEngine;
// Editor-only report captures (not an app feature): -softCaptureOut <dir>. Writes soft-tissue-e6.png (exploration grip before/after) and,
// with -v59Mesh, soft-tissue-e8.png (CT organs scaled by the E8 fit inside the translucent V59 exterior, before settling). Flat colours.
public static class SoftTissueCapture
{
    static readonly Color[] Colours={new Color(0.45f,0.12f,0.1f),new Color(0.85f,0.55f,0.55f),new Color(0.8f,0.65f,0.45f),new Color(0.5f,0.25f,0.15f),new Color(0.35f,0.2f,0.45f)};
    static Texture2D Shot(Vector3 centre,Vector3 from,float size,int w,int h)
    {
        var go=new GameObject("capture camera");var cam=go.AddComponent<Camera>();cam.orthographic=true;cam.orthographicSize=size;cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(0.93f,0.93f,0.92f);cam.nearClipPlane=0.01f;cam.farClipPlane=5;
        go.transform.position=centre+from.normalized*2;go.transform.LookAt(centre,math.abs(from.normalized.y)>0.9f?Vector3.forward:Vector3.up);
        var rt=new RenderTexture(w,h,24){antiAliasing=4};cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;var tex=new Texture2D(w,h,TextureFormat.RGB24,false);tex.ReadPixels(new Rect(0,0,w,h),0,0);tex.Apply();
        RenderTexture.active=null;cam.targetTexture=null;rt.Release();UnityEngine.Object.DestroyImmediate(go);return tex;
    }
    static void Save(string path,params Texture2D[] panels)
    {
        int w=panels.Sum(p=>p.width),h=panels.Max(p=>p.height);var sheet=new Texture2D(w,h,TextureFormat.RGB24,false);int x=0;foreach(var p in panels){sheet.SetPixels(x,0,p.width,p.height,p.GetPixels());x+=p.width;UnityEngine.Object.DestroyImmediate(p);}
        File.WriteAllBytes(path,sheet.EncodeToPNG());UnityEngine.Object.DestroyImmediate(sheet);Debug.Log("DCL_SOFT_TISSUE_CAPTURE "+path);
    }
    static MeshFilter Organ(string name,Material material,float scale,Vector3 offset)
    {
        var (v,t)=OrganProxyBuilder.LoadCT(name);var mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(Array.ConvertAll(v,p=>(Vector3)(p*scale)+offset));mesh.SetTriangles(t,0);mesh.RecalculateNormals();
        var go=new GameObject(name);go.AddComponent<MeshRenderer>().sharedMaterial=material;var f=go.AddComponent<MeshFilter>();f.sharedMesh=mesh;return f;
    }
    public static void Capture()
    {
        var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"-softCaptureOut");if(at<0||at==args.Length-1)throw new ArgumentException("Pass -softCaptureOut <dir>");string dir=args[at+1];
        var light=new GameObject("light").AddComponent<Light>();light.type=LightType.Directional;light.transform.rotation=Quaternion.Euler(60,30,0);RenderSettings.ambientLight=new Color(0.45f,0.45f,0.45f);
        var materials=Colours.Select(c=>new Material(Shader.Find("DCL/StandardLit")){color=c}).ToArray();var filters=new MeshFilter[SoftTissueScene.Organs.Length];
        try
        {
            for(int o=0;o<filters.Length;o++)filters[o]=Organ(SoftTissueScene.Organs[o],materials[o],1,Vector3.zero);
            var bounds=filters[0].sharedMesh.bounds;foreach(var f in filters)bounds.Encapsulate(f.sharedMesh.bounds);var view=new Vector3(0.3f,1f,0.5f);
            var render=filters.Select((f,o)=>SoftTissueScene.Organs[o]=="candidate50"?null:f).ToArray();
            using(var engine=new SoftTissueExploration(DCL.Surgery.SurgeryProfile.Load(),render,Vector3.down))
            {
                var w=engine.World;float3 Centre(SoftBodyWorld.Body b){var s=float3.zero;for(int i=b.first;i<b.first+b.count;i++)s+=w.positions[i];return s/b.count;}
                var toward=math.normalize(Centre(w.bodies[1])-Centre(w.bodies[0]));var lv=filters[0].sharedMesh.vertices;var lt=filters[0].sharedMesh.triangles;
                int best=0;for(int i=1;i<lv.Length;i++)if(math.dot((float3)lv[i],toward)>math.dot((float3)lv[best],toward))best=i;int face=-1;for(int k=0;k<lt.Length&&face<0;k+=3)if(lt[k]==best||lt[k+1]==best||lt[k+2]==best)face=k;
                // View across the drag, centred on the liver-stomach contact; the rest liver stays as a translucent ghost in the second panel.
                view=math.normalize(math.cross(toward,new float3(0,1,0)))+new float3(0,0.7f,0);var focus=(Vector3)(Centre(w.bodies[0])+Centre(w.bodies[1]))*0.5f;
                var before=Shot(focus,view,0.09f,800,700);
                var ghost=new GameObject("rest liver");ghost.AddComponent<MeshRenderer>().sharedMaterial=new Material(Shader.Find("Legacy Shaders/Transparent/Diffuse")){color=new Color(1,1,1,0.35f)};ghost.AddComponent<MeshFilter>().sharedMesh=filters[0].sharedMesh;
                engine.Grab(filters[0],lt[face],lt[face+1],lt[face+2],new Vector3(lt[face]==best?1:0,lt[face+1]==best?1:0,lt[face+2]==best?1:0));
                for(int s=0;s<90;s++){engine.Move((Vector3)(toward*0.03f*math.min(1,(s+1)/60f)));engine.Tick(1/60f);}engine.Tick(1/60f);engine.Complete();
                Save(Path.Combine(dir,"soft-tissue-e6.png"),before,Shot(focus,view,0.09f,800,700));UnityEngine.Object.DestroyImmediate(ghost);
            }
            int m=Array.IndexOf(args,"-v59Mesh");if(m<0)return;
            foreach(var f in filters)UnityEngine.Object.DestroyImmediate(f.gameObject);
            float scale=float.Parse(args[Array.IndexOf(args,"-fitScale")+1],System.Globalization.CultureInfo.InvariantCulture);var t=new Vector3(0,float.Parse(args[Array.IndexOf(args,"-fitTy")+1],System.Globalization.CultureInfo.InvariantCulture),float.Parse(args[Array.IndexOf(args,"-fitTz")+1],System.Globalization.CultureInfo.InvariantCulture));
            for(int o=0;o<filters.Length;o++)filters[o]=Organ(SoftTissueScene.Organs[o],materials[o],scale,t);
            using var r=new BinaryReader(File.OpenRead(args[m+1]));r.ReadBytes(8);int nv=r.ReadInt32(),ni=r.ReadInt32();var pv=new Vector3[nv];for(int i=0;i<nv;i++)pv[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());var pt=new int[ni];for(int i=0;i<ni;i++)pt[i]=r.ReadInt32();
            var skin=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};skin.SetVertices(pv);skin.SetTriangles(pt,0);skin.RecalculateNormals();
            var skinMaterial=new Material(Shader.Find("Legacy Shaders/Transparent/Diffuse")){color=new Color(0.55f,0.5f,0.45f,0.18f)};
            var patient=new GameObject("V59");patient.AddComponent<MeshRenderer>().sharedMaterial=skinMaterial;patient.AddComponent<MeshFilter>().sharedMesh=skin;
            var centre=skin.bounds.center;
            Save(Path.Combine(dir,"soft-tissue-e8.png"),Shot(centre,Vector3.right,0.45f,900,700),Shot(centre,Vector3.up,0.45f,900,700));
            UnityEngine.Object.DestroyImmediate(patient);UnityEngine.Object.DestroyImmediate(skin);
        }
        finally{foreach(var f in filters)if(f!=null){UnityEngine.Object.DestroyImmediate(f.sharedMesh);UnityEngine.Object.DestroyImmediate(f.gameObject);}UnityEngine.Object.DestroyImmediate(light.gameObject);}
    }
}
