using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace DCL.Surgery
{
    // Issue #236: on the Windows Arc GPU the hidden parts of the organs are shaded before the parts in front of them cover them. In stages 8 to 10 a
    // depth pass of every opaque surface first saved 2.2 to 4.8 ms a frame in the close view and cost nothing in the operative view. The stages before
    // and after got slower, and the Mac GPU drops hidden parts by itself, so the pass is left out there.
    // Unity's own depth priming needs MSAA off. -surgeryDepthFirst on|off: for comparison, on any GPU, in the same stages.
    public sealed class DepthFirstPass : ScriptableRenderPass
    {
        static readonly ShaderTagId tag = new ShaderTagId("DepthOnly");
        internal static int Stage; // the stage in the surgery view, 0 in any other view
        internal static int Drawn { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            var type = SystemInfo.graphicsDeviceType; if (type == GraphicsDeviceType.Null) return;
            var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "-surgeryDepthFirst"); string mode = i >= 0 && i + 1 < args.Length ? args[i + 1] : "";
            bool on = mode == "on" || mode != "off" && type == GraphicsDeviceType.Direct3D12; Debug.Log("DCL_DEPTH_FIRST on=" + on + " mode=" + mode);
            if (!on) return; var pass = new DepthFirstPass();
            RenderPipelineManager.beginCameraRendering += (context, camera) => { if (Stage >= 8 && Stage <= 10 && camera.cameraType == CameraType.Game) { Drawn++; camera.GetUniversalAdditionalCameraData().scriptableRenderer?.EnqueuePass(pass); } };
        }

        DepthFirstPass() { renderPassEvent = RenderPassEvent.BeforeRenderingOpaques; requiresIntermediateTexture = true; }

        sealed class Data { public RendererListHandle list; }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var rendering = frame.Get<UniversalRenderingData>(); var camera = frame.Get<UniversalCameraData>();
            var drawing = RenderingUtils.CreateDrawingSettings(tag, rendering, camera, frame.Get<UniversalLightData>(), camera.defaultOpaqueSortFlags);
            var list = graph.CreateRendererList(new RendererListParams(rendering.cullResults, drawing, new FilteringSettings(RenderQueueRange.opaque, camera.camera.cullingMask)));
            using var builder = graph.AddRasterRenderPass<Data>("DCL depth first", out var data); data.list = list; builder.UseRendererList(list);
            builder.SetRenderAttachmentDepth(frame.Get<UniversalResourceData>().activeDepthTexture, AccessFlags.ReadWrite);
            // The depth and the colour pass may place a vertex a rounding step apart. The first depth is pushed back a little, so that it never hides
            // the surface it belongs to; the colour pass then writes the true depth, and the picture is the one without this pass.
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc((Data d, RasterGraphContext context) => { context.cmd.SetGlobalDepthBias(1, 1); context.cmd.DrawRendererList(d.list); context.cmd.SetGlobalDepthBias(0, 0); });
        }
    }
}
