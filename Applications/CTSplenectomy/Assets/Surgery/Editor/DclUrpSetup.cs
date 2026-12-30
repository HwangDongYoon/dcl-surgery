using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// URP migration stage 1 (user decision 2026-12-03): every quality level uses one URP asset whose shadow and MSAA settings copy
// the built-in Ultra level this app ran at (4 cascades, 150 m, high-resolution soft shadows, 4 per-object lights), with a Forward
// renderer, HDR on and no post-processing, so the picture matches the built-in one before any look change.
// Shadows 150 m, bias 1/1 -> 8 m, depth bias 0.5, normal bias 0.4 (user decision 2026-12-10, issue #192): the 150 m cascades left
// coarse texels at the wound, and the bias that scales with them let light leak under the drape lip onto the skin as a blotchy band.
// 8 m covers the farthest camera (camera.max_distance 3.5 m) with the table and room shadows; 5 m faded them in the overview.
// Display choices judged on Mac captures (Pharaoh s05 overview and s11 wound, default s04/s11), not measured.
public static class DclUrpSetup
{
    const string AssetPath = "Assets/Settings/DCL_URP.asset";

    // GraphicsSettings.asset is not tracked: a fresh checkout (e.g. the Windows editor) opens without a pipeline, so assign it once.
    [InitializeOnLoadMethod]
    static void EnsureOnLoad() { if (GraphicsSettings.defaultRenderPipeline == null) EditorApplication.delayCall += Apply; }

    public static void Apply()
    {
        var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetPath);
        if (asset == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
            var create = typeof(UniversalRenderPipelineAsset).GetMethod("CreateRendererAsset", BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException("UniversalRenderPipelineAsset.CreateRendererAsset");
            var renderer = (ScriptableRendererData)create.Invoke(null, new object[] { AssetPath, RendererType.UniversalRenderer, true, "Renderer" });
            Set(renderer, "m_RenderingMode", p => p.intValue = (int)RenderingMode.Forward);
            asset = UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(asset, AssetPath);
            Set(asset, "m_SupportsHDR", p => p.boolValue = true);
            Set(asset, "m_MSAA", p => p.intValue = 4);
            Set(asset, "m_MainLightShadowsSupported", p => p.boolValue = true);
            // 4096: with 2048 the second cascade is coarser than the contact shadow of the specimen tray, which broke into comb teeth (N99).
            Set(asset, "m_MainLightShadowmapResolution", p => p.intValue = 4096);
            Set(asset, "m_AdditionalLightsRenderingMode", p => p.intValue = (int)LightRenderingMode.PerVertex); // the lamp pool was ForceVertex under built-in; URP has no per-light mode
            Set(asset, "m_AdditionalLightsPerObjectLimit", p => p.intValue = 4);
            Set(asset, "m_AdditionalLightShadowsSupported", p => p.boolValue = false);
            Set(asset, "m_ShadowDistance", p => p.floatValue = 8);
            Set(asset, "m_ShadowDepthBias", p => p.floatValue = 0.5f);
            Set(asset, "m_ShadowNormalBias", p => p.floatValue = 0.4f);
            Set(asset, "m_ShadowCascadeCount", p => p.intValue = 4);
            Set(asset, "m_Cascade4Split", p => p.vector3Value = new Vector3(0.06666667f, 0.2f, 0.46666667f));
            Set(asset, "m_SoftShadowsSupported", p => p.boolValue = true);
            Set(asset, "m_RequireDepthTexture", p => p.boolValue = false);
            Set(asset, "m_RequireOpaqueTexture", p => p.boolValue = false);
            AssetDatabase.SaveAssets();
        }
        GraphicsSettings.defaultRenderPipeline = asset;
        // URP always lights with linear intensity and colour temperature; an interactive editor writes these as 1, so set them here too
        // and a build and an editor session leave GraphicsSettings.asset unchanged.
        GraphicsSettings.lightsUseLinearIntensity = true; GraphicsSettings.lightsUseColorTemperature = true;
        int level = QualitySettings.GetQualityLevel();
        for (int i = 0; i < QualitySettings.names.Length; i++) { QualitySettings.SetQualityLevel(i, false); QualitySettings.renderPipeline = asset; }
        QualitySettings.SetQualityLevel(level, false);
        // Models imported under the built-in pipeline keep Standard materials until reimported.
        foreach (var path in AssetDatabase.FindAssets("t:Model").Select(AssetDatabase.GUIDToAssetPath))
            if (AssetDatabase.LoadAllAssetsAtPath(path).OfType<Material>().Any(m => m.shader == null || m.shader.name == "Standard"))
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        AssetDatabase.SaveAssets();
        Debug.Log("DCL_URP " + AssetDatabase.GetAssetPath(GraphicsSettings.defaultRenderPipeline));
    }

    static void Set(UnityEngine.Object target, string field, Action<SerializedProperty> write)
    {
        var so = new SerializedObject(target); var p = so.FindProperty(field) ?? throw new MissingFieldException(target.GetType().Name, field);
        write(p); so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(target);
    }
}
