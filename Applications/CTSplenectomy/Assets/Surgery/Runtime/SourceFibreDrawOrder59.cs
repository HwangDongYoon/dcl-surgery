using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Rendering
{
    // Early fibre drawing receives Built-in shadows; preserve the original far-to-near area-coverage order.
    [DisallowMultipleComponent]
    [ExecuteAlways]
    public sealed class SourceFibreDrawOrder59:MonoBehaviour
    {
        Renderer[] renderers=Array.Empty<Renderer>();
        int[] priorOrders=Array.Empty<int>(),indices=Array.Empty<int>();
        float[] distances=Array.Empty<float>();
        bool subscribed;

        public void Configure(Renderer[] sourceRenderers)
        {
            if(sourceRenderers==null||sourceRenderers.Length==0||sourceRenderers.Length>32768)throw new ArgumentException("Explicit source fibre renderers required");
            for(int i=0;i<sourceRenderers.Length;i++)
            {
                if(!sourceRenderers[i])throw new ArgumentException("Source fibre renderer missing");
                for(int j=0;j<i;j++)if(sourceRenderers[i]==sourceRenderers[j])throw new ArgumentException("Duplicate source fibre renderer");
                foreach(var material in sourceRenderers[i].sharedMaterials)
                    if(!material||material.renderQueue<=2000||material.renderQueue>2500)throw new ArgumentException("Source fibre renderer must use an explicit pretransparent material");
            }
            Restore();renderers=(Renderer[])sourceRenderers.Clone();priorOrders=new int[renderers.Length];indices=new int[renderers.Length];distances=new float[renderers.Length];
            for(int i=0;i<renderers.Length;i++)priorOrders[i]=renderers[i].sortingOrder;
            Subscribe();
        }

        void OnEnable()=>Subscribe();
        void Subscribe(){if(!subscribed&&isActiveAndEnabled&&renderers.Length!=0){RenderPipelineManager.beginCameraRendering+=OrderSrp;subscribed=true;}}
        // URP culls inside the camera render, after beginCameraRendering, so the order is still set before culling as onPreCull did.
        void OrderSrp(ScriptableRenderContext context,Camera camera)=>Order(camera);
        void OnDisable(){if(subscribed){RenderPipelineManager.beginCameraRendering-=OrderSrp;subscribed=false;}Restore();}
        void OnDestroy()=>OnDisable();
        void Restore(){for(int i=0;i<renderers.Length;i++)if(renderers[i])renderers[i].sortingOrder=priorOrders[i];}
        void Order(Camera camera)
        {
            if(!isActiveAndEnabled||!camera)return;
            var mode=camera.transparencySortMode;var axis=camera.transparencySortAxis;
            if(mode==TransparencySortMode.Default){mode=GraphicsSettings.transparencySortMode;axis=GraphicsSettings.transparencySortAxis;}
            if(mode==TransparencySortMode.Default)mode=camera.orthographic?TransparencySortMode.Orthographic:TransparencySortMode.Perspective;
            for(int i=0;i<renderers.Length;i++)
            {
                indices[i]=i;if(!renderers[i]){distances[i]=float.NegativeInfinity;continue;}
                var center=renderers[i].bounds.center;
                distances[i]=mode==TransparencySortMode.Perspective?(center-camera.transform.position).sqrMagnitude:Vector3.Dot(center-camera.transform.position,mode==TransparencySortMode.CustomAxis?axis:camera.transform.forward);
                if(!float.IsFinite(distances[i])){enabled=false;throw new InvalidOperationException("Nonfinite source fibre sorting distance");}
            }
            // Source chunks are few; in-place insertion avoids per-frame sort delegate/list allocations.
            for(int i=1;i<indices.Length;i++){int value=indices[i],j=i-1;while(j>=0&&distances[indices[j]]<distances[value]){indices[j+1]=indices[j];j--;}indices[j+1]=value;}
            int group=0;
            for(int rank=0;rank<indices.Length;rank++)
            {
                if(rank>0&&distances[indices[rank]]!=distances[indices[rank-1]])group=rank;
                // The source motion uses a common bound; equal-distance chunks must keep the native tie order.
                if(renderers[indices[rank]])renderers[indices[rank]].sortingOrder=group;
            }
        }
    }
}
