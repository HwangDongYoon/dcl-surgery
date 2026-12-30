using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace DCL.Surgery
{
    // Soft highlight shoulder on the surgical camera's HDR colour before the final blit (#225 Goal A, #248 item 4).
    // Without it the close views clipped the lamp-lit coat (about 60% of coat pixels had R at 255 on both patients).
    // See HighlightRolloff.shader for the curve. A knee of 1 or more turns it off (the earlier hard clip).
    [DisallowMultipleComponent]
    public sealed class HighlightRolloff : MonoBehaviour
    {
        Camera target; Pass pass; bool subscribed;

        public void Configure(float knee,float desaturate)
        {
            target = GetComponent<Camera>();
            if (!target || !float.IsFinite(knee) || knee <= 0 || !(desaturate >= 0 && desaturate <= 1)) throw new System.ArgumentException("Highlight roll-off needs a camera and a positive knee");
            if (knee >= 1 || GraphicsSettings.currentRenderPipeline == null) { enabled = false; return; }
            var shader = Shader.Find("Hidden/DCL/HighlightRolloff");
            if (!shader) throw new System.InvalidOperationException("Highlight roll-off shader missing");
            // -nographics self-tests have no GPU, so nothing is drawn and there is nothing to roll off.
            if (!shader.isSupported || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) { enabled = false; Debug.Log("DCL_HIGHLIGHT_ROLLOFF off: no graphics device"); return; }
            var material = new Material(shader) { hideFlags = HideFlags.DontSave }; material.SetFloat("_DCLHighlightKnee", knee); material.SetFloat("_DCLHighlightDesaturate", desaturate);
            pass = new Pass(material);
            if (!subscribed) { RenderPipelineManager.beginCameraRendering += Enqueue; subscribed = true; }
        }

        void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (camera == target && pass != null) camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
        }

        void OnDestroy() { if (subscribed) { RenderPipelineManager.beginCameraRendering -= Enqueue; subscribed = false; } if (pass != null) Destroy(pass.material); }

        sealed class Pass : ScriptableRenderPass
        {
            public readonly Material material;
            public Pass(Material material) { this.material = material; renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing; requiresIntermediateTexture = true; }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var source = resources.activeColorTexture; var desc = graph.GetTextureDesc(source);
                desc.name = "DCL highlight roll-off"; desc.clearBuffer = false; desc.msaaSamples = MSAASamples.None;
                var destination = graph.CreateTexture(desc);
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0), "DCL highlight roll-off");
                resources.cameraColor = destination;
            }
        }
    }
}
