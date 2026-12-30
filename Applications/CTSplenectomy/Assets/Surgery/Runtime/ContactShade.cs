using System;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DCL.Surgery
{
    // Development review only: -surgeryContactShade off, or Intensity=1,Radius=0.03 (any setting of the feature), for a before/after from one build.
    // The shading where surfaces meet is the renderer's own ambient occlusion feature (Assets/Settings/DCL_URP_Renderer.asset).
    static class ContactShade
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void FromCommandLine()
        {
            var args = Environment.GetCommandLineArgs(); int at = Array.IndexOf(args, "-surgeryContactShade");
            if (at < 0 || at + 1 >= args.Length || !(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return;
            foreach (var data in urp.rendererDataList)
                foreach (var feature in data.rendererFeatures)
                {
                    if (!(feature is ScreenSpaceAmbientOcclusion)) continue;
                    if (args[at + 1] == "off") feature.SetActive(false);
                    else
                    {
                        var settings = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(feature);
                        foreach (var pair in args[at + 1].Split(','))
                        {
                            var part = pair.Split('='); var field = settings.GetType().GetField(part[0], BindingFlags.Instance | BindingFlags.NonPublic); float value = float.Parse(part[1], CultureInfo.InvariantCulture);
                            field.SetValue(settings, field.FieldType.IsEnum ? Enum.ToObject(field.FieldType, (int)value) : Convert.ChangeType(value, field.FieldType));
                        }
                    }
                    Debug.Log("DCL_CONTACT_SHADE " + args[at + 1]);
                }
        }
    }
}
