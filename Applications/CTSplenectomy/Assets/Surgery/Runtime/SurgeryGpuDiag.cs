using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DCL.Surgery
{
    // Issue #236 GPU attribution, diagnostic only: attached only when one of these flags is given, so default runs are untouched.
    //   -surgeryDiagHide a,b,c   force-hide every renderer whose GameObject, material or shader name contains a substring (case-insensitive)
    //   -surgeryDiagNoShadows    no shadow casting from any light
    //   -surgeryDiagShadowMap n  main light shadow map size in pixels
    //   -surgeryDiagShadowBias k  both shadow biases of the pipeline times k; they count in shadow map pixels, so at twice the map size k 2 keeps them in metres
    //   -surgeryDiagScale f      URP render scale (with -surgeryDiagOffscreen: the RenderTexture size instead)
    //   -surgeryDiagMsaa n       URP MSAA sample count (1, 2, 4, 8)
    //   -surgeryDiagOffscreen WxH  render the screen cameras into a WxH RenderTexture (URP MSAA kept), in -batchmode (without -nographics) they are rendered by hand once per frame, which a window does not need
    // Rescans periodically so renderers and lights created by later stages are caught too.
    public sealed class SurgeryGpuDiag : MonoBehaviour
    {
        string[] hide=Array.Empty<string>();bool noShadows;RenderTexture offscreen;readonly List<Camera> cameras=new List<Camera>();readonly List<Renderer> hidden=new List<Renderer>();int nextScan;

        public static void Attach(GameObject host,string[] args)
        {
            int h=Array.IndexOf(args,"-surgeryDiagHide"),s=Array.IndexOf(args,"-surgeryDiagScale"),m=Array.IndexOf(args,"-surgeryDiagMsaa"),o=Array.IndexOf(args,"-surgeryDiagOffscreen"),map=Array.IndexOf(args,"-surgeryDiagShadowMap"),bias=Array.IndexOf(args,"-surgeryDiagShadowBias");
            bool noShadows=Array.IndexOf(args,"-surgeryDiagNoShadows")>=0;
            if(h<0&&s<0&&m<0&&o<0&&map<0&&bias<0&&!noShadows)return;
            var urp=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            float scale=s>=0&&s<args.Length-1?float.Parse(args[s+1],System.Globalization.CultureInfo.InvariantCulture):1;
            if(s>=0&&o<0&&urp!=null)urp.renderScale=scale;
            if(m>=0&&m<args.Length-1&&urp!=null)urp.msaaSampleCount=int.Parse(args[m+1]);
            if(map>=0&&map<args.Length-1&&urp!=null)urp.mainLightShadowmapResolution=int.Parse(args[map+1]);
            if(bias>=0&&bias<args.Length-1&&urp!=null){float k=float.Parse(args[bias+1],System.Globalization.CultureInfo.InvariantCulture);urp.shadowDepthBias*=k;urp.shadowNormalBias*=k;}
            var diag=host.AddComponent<SurgeryGpuDiag>();diag.noShadows=noShadows;
            if(o>=0&&o<args.Length-1){var size=args[o+1].Split('x');diag.offscreen=new RenderTexture(Mathf.RoundToInt(int.Parse(size[0])*scale),Mathf.RoundToInt(int.Parse(size[1])*scale),24){name="DCL GPU diag offscreen",antiAliasing=urp!=null?urp.msaaSampleCount:1};}
            if(h>=0&&h<args.Length-1)diag.hide=args[h+1].ToLowerInvariant().Split(',',StringSplitOptions.RemoveEmptyEntries);
            Debug.Log("DCL_GPU_DIAG hide="+string.Join("|",diag.hide)+" noShadows="+noShadows+" renderScale="+(urp!=null?urp.renderScale.ToString("R"):"na")+" msaa="+(urp!=null?urp.msaaSampleCount.ToString():"na")+" shadowMap="+(urp!=null?urp.mainLightShadowmapResolution.ToString():"na")+" shadowBias="+(urp!=null?urp.shadowDepthBias.ToString("R")+"/"+urp.shadowNormalBias.ToString("R"):"na")+" screen="+Screen.width+"x"+Screen.height);
        }

        void LateUpdate()
        {
            if(Time.frameCount>=nextScan){nextScan=Time.frameCount+30;Scan();}
            foreach(var r in hidden)if(r!=null)r.forceRenderingOff=true;
            if(Application.isBatchMode)foreach(var c in cameras)if(c!=null&&c.isActiveAndEnabled)c.Render();
        }

        void Scan()
        {
            if(offscreen!=null)foreach(var c in FindObjectsByType<Camera>())if(c.targetTexture==null&&c.enabled&&c.GetUniversalAdditionalCameraData().renderType==CameraRenderType.Base){c.targetTexture=offscreen;cameras.Add(c);Debug.Log("DCL_GPU_DIAG_OFFSCREEN camera="+c.name+" size="+offscreen.width+"x"+offscreen.height+" msaa="+offscreen.antiAliasing);}
            if(noShadows)foreach(var light in FindObjectsByType<Light>(FindObjectsInactive.Include))light.shadows=LightShadows.None;
            if(hide.Length==0)return;
            foreach(var r in FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            {
                if(hidden.Contains(r)||!Matches(r))continue;
                hidden.Add(r);
                var mesh=r is SkinnedMeshRenderer skinned?skinned.sharedMesh:r.GetComponent<MeshFilter>()?.sharedMesh;
                Debug.Log("DCL_GPU_DIAG_HIDE frame="+Time.frameCount+" name="+r.name+" type="+r.GetType().Name+" active="+r.gameObject.activeInHierarchy+" enabled="+r.enabled+" vertices="+(mesh!=null?mesh.vertexCount:0)+" materials="+string.Join("|",Array.ConvertAll(r.sharedMaterials,x=>x==null?"null":x.name+"/"+x.shader.name)));
            }
        }

        bool Matches(Renderer r)
        {
            var names=new List<string>{r.gameObject.name};
            foreach(var m in r.sharedMaterials)if(m!=null){names.Add(m.name);names.Add(m.shader.name);}
            foreach(var n in names){string lower=n.ToLowerInvariant();foreach(var s in hide)if(lower.Contains(s))return true;}
            return false;
        }
    }
}
