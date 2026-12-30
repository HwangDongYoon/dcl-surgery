using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace DCL.Surgery
{
    // Issue #236: the coat is many layers of blended strands. Blended into the 4-sample scene it cost about 72 ms a frame on the Windows Arc GPU, and
    // the cost followed the number of samples. So V59Fibre (LightMode DCLCoat) is drawn here, after the opaque objects: into a target of its own with one
    // sample per pixel (colour, and what is left of the scene in alpha), then once over the scene, which keeps its samples.
    // -surgeryCoatSamples scene draws the strands straight into the scene as before, for comparison.
    public sealed class CoatPass : ScriptableRenderPass
    {
        static CoatPass pass; static readonly ShaderTagId tag = new ShaderTagId("DCLCoat");
        static readonly int depthId = Shader.PropertyToID("_SceneDepth"), samplesId = Shader.PropertyToID("_SceneSamples"), softId = Shader.PropertyToID("_CoatSoft"), coatId = Shader.PropertyToID("_Coat"), nearId = Shader.PropertyToID("_CoatNear");
        readonly Material material; readonly bool own; readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

        // Coat renderers with the boxes their strands fill (null: the renderer's own bounds). Without a strand in view the pass is left out.
        static readonly Dictionary<Renderer, Bounds[]> coats = new Dictionary<Renderer, Bounds[]>(); static readonly Plane[] planes = new Plane[6];
        public static void Coat(Renderer renderer, Bounds[] boxes = null) => coats[renderer] = boxes;
        public static int Drawn { get; private set; } // camera renders with the pass, for the review log
        static bool InView(Camera camera)
        {
            if (camera.cameraType == CameraType.Reflection) return false; // the sky probe shows no strand; its single-sampled target would need shaders of its own
            GeometryUtility.CalculateFrustumPlanes(camera, planes);
            foreach (var coat in coats)
            {
                var r = coat.Key; if (!r || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                if (coat.Value == null) { if (GeometryUtility.TestPlanesAABB(planes, r.bounds)) return true; continue; }
                foreach (var box in coat.Value) if (GeometryUtility.TestPlanesAABB(planes, box)) return true;
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || pass != null) return;
            var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "-surgeryCoatSamples"); string mode = i >= 0 && i + 1 < args.Length ? args[i + 1] : "own";
            var shader = Resources.Load<Shader>("CoatPass/CoatPass"); if (!shader) throw new InvalidOperationException("Coat pass shader missing");
            pass = new CoatPass(new Material(shader) { hideFlags = HideFlags.DontSave }, shader.isSupported && mode != "scene");
            RenderPipelineManager.beginCameraRendering += (context, camera) => { if (InView(camera)) { Drawn++; camera.GetUniversalAdditionalCameraData().scriptableRenderer?.EnqueuePass(pass); } };
            Debug.Log("DCL_COAT_PASS own=" + pass.own + " mode=" + mode);
        }

        CoatPass(Material material, bool own) { this.material = material; this.own = own; renderPassEvent = RenderPassEvent.AfterRenderingOpaques; requiresIntermediateTexture = true; }

        sealed class Data { public RendererListHandle strands; public TextureHandle depth, coat, near; public int samples; public Material material; public MaterialPropertyBlock block; }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            var resources = frame.Get<UniversalResourceData>(); var rendering = frame.Get<UniversalRenderingData>(); var camera = frame.Get<UniversalCameraData>();
            var drawing = RenderingUtils.CreateDrawingSettings(tag, rendering, camera, frame.Get<UniversalLightData>(), camera.defaultOpaqueSortFlags);
            var strands = graph.CreateRendererList(new RendererListParams(rendering.cullResults, drawing, new FilteringSettings(RenderQueueRange.opaque, camera.camera.cullingMask)));
            var scene = resources.activeColorTexture; var sceneDepth = resources.activeDepthTexture; bool apart = own && !camera.xr.enabled && !resources.isActiveTargetBackBuffer;
            var from = apart ? graph.GetTextureDesc(sceneDepth) : default; apart &= from.bindTextureMS || from.msaaSamples == MSAASamples.None; // the pass needs every depth sample; Metal and D3D12 give them
            TextureHandle coat = default, near = default;
            using (var builder = graph.AddRasterRenderPass<Data>("DCL coat", out var data))
            {
                data.strands = strands; data.material = null; builder.UseRendererList(strands); builder.UseAllGlobalTextures(true); builder.AllowGlobalStateModification(true);
                if (resources.mainShadowsTexture.IsValid()) builder.UseTexture(resources.mainShadowsTexture);
                if (resources.additionalShadowsTexture.IsValid()) builder.UseTexture(resources.additionalShadowsTexture);
                if (apart)
                {
                    var desc = graph.GetTextureDesc(scene); desc.msaaSamples = MSAASamples.None; desc.bindTextureMS = false; desc.filterMode = FilterMode.Point;
                    desc.name = "DCL coat"; desc.format = GraphicsFormat.R16G16B16A16_SFloat; desc.clearBuffer = true; desc.clearColor = new Color(0, 0, 0, 1); coat = graph.CreateTexture(desc);
                    desc.name = "DCL coat nearest strand"; desc.format = GraphicsFormat.R16_SFloat; desc.clearColor = Color.clear; near = graph.CreateTexture(desc);
                    desc.name = "DCL coat scene depth"; desc.format = from.format; desc.clearBuffer = false; var depth = graph.CreateTexture(desc);
                    data.material = material; data.block = block; data.depth = sceneDepth; data.samples = (int)from.msaaSamples;
                    builder.UseTexture(sceneDepth); builder.SetRenderAttachment(coat, 0, AccessFlags.Write); builder.SetRenderAttachment(near, 1, AccessFlags.Write); builder.SetRenderAttachmentDepth(depth, AccessFlags.Write);
                }
                else { builder.SetRenderAttachment(scene, 0); builder.SetRenderAttachmentDepth(sceneDepth, AccessFlags.Read); }
                builder.SetRenderFunc((Data d, RasterGraphContext context) =>
                {
                    if (d.material)
                    {
                        d.block.Clear(); d.block.SetTexture(depthId, (RTHandle)d.depth); d.block.SetInt(samplesId, d.samples); CoreUtils.SetKeyword(d.material, "_SCENE_SAMPLES", d.samples > 1);
                        context.cmd.DrawProcedural(Matrix4x4.identity, d.material, 0, MeshTopology.Triangles, 3, 1, d.block);
                    }
                    context.cmd.SetGlobalFloat(softId, d.material ? 1 : 0); // softened strand edges, for the one-sample target only
                    context.cmd.DrawRendererList(d.strands);
                });
            }
            if (!apart) return;
            using (var builder = graph.AddRasterRenderPass<Data>("DCL coat over the scene", out var data))
            {
                data.material = material; data.block = block; data.coat = coat; data.near = near; builder.UseTexture(coat); builder.UseTexture(near);
                builder.SetRenderAttachment(scene, 0, AccessFlags.ReadWrite); builder.SetRenderAttachmentDepth(sceneDepth, AccessFlags.Read);
                builder.SetRenderFunc((Data d, RasterGraphContext context) =>
                {
                    d.block.Clear(); d.block.SetTexture(coatId, (RTHandle)d.coat); d.block.SetTexture(nearId, (RTHandle)d.near);
                    context.cmd.DrawProcedural(Matrix4x4.identity, d.material, 1, MeshTopology.Triangles, 3, 1, d.block);
                });
            }
        }
    }
}
