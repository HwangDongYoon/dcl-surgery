using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Rendering
{
    [RequireComponent(typeof(Camera))]
    [ExecuteAlways]
    public sealed class SourceDisplayProfile59 : MonoBehaviour
    {
        const int Size = 129;
        const string SourceHash = "b7b39bec2be55728c77906c8985c5a9be77892594ab75644f83b4aaeaca2dae1";
        Texture3D lut;
        Material material;
        Camera owner;
        bool previousHDR;

        // Explicit setup keeps the profile inactive in existing scenes and prefabs.
        public void Configure(byte[] sourceBytes, Shader shader, float exposureEV)
        {
            if (sourceBytes == null || sourceBytes.Length != Size * Size * Size * 8)
                throw new InvalidDataException("V59 source display LUT size differs");
            using (var hash = SHA256.Create())
                if (BitConverter.ToString(hash.ComputeHash(sourceBytes)).Replace("-", "").ToLowerInvariant() != SourceHash)
                    throw new InvalidDataException("V59 source display LUT hash differs");
            if (!float.IsFinite(exposureEV) || Mathf.Abs(exposureEV) > 12)
                throw new ArgumentOutOfRangeException(nameof(exposureEV));
            if (!shader || shader.name != "Hidden/DCL/SourceAgXExposurePreview" || !shader.isSupported || QualitySettings.activeColorSpace != ColorSpace.Linear || GraphicsSettings.currentRenderPipeline != null)
                throw new InvalidOperationException("V59 source display profile requires its supported shader and Built-in Linear rendering");
            if (!SystemInfo.supports3DTextures || SystemInfo.maxTexture3DSize < Size || !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf) || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                throw new InvalidOperationException("V59 source display LUT unsupported");
            Texture3D nextLut = null;
            Material nextMaterial = null;
            try
            {
                nextLut = new Texture3D(Size, Size, Size, TextureFormat.RGBAHalf, false)
                    { name = "V59SourceDisplayProfileLUT", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                nextLut.SetPixelData(sourceBytes, 0);
                nextLut.Apply(false, true);
                nextMaterial = new Material(shader) { name = "V59SourceDisplayProfileMaterial", hideFlags = HideFlags.DontSave };
                nextMaterial.SetTexture("_SourceLUT", nextLut);
                nextMaterial.SetFloat("_ExposureScale", Mathf.Pow(2, exposureEV));
            }
            catch
            {
                Dispose(nextMaterial); Dispose(nextLut);
                throw;
            }
            Release();
            owner = GetComponent<Camera>();
            previousHDR = owner.allowHDR;
            owner.allowHDR = true;
            lut = nextLut; material = nextMaterial;
            enabled = true;
        }

        void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            bool previousWrite = GL.sRGBWrite;
            var previousTarget = RenderTexture.active;
            try
            {
                GL.sRGBWrite = destination ? destination.sRGB : QualitySettings.activeColorSpace == ColorSpace.Linear;
                if (material) Graphics.Blit(source, destination, material);
                else Graphics.Blit(source, destination);
            }
            finally { GL.sRGBWrite = previousWrite; RenderTexture.active = previousTarget; }
        }

        void OnDisable() { Release(); }
        void OnDestroy() { Release(); }

        void Release()
        {
            if (owner) owner.allowHDR = previousHDR;
            owner = null;
            Dispose(material); material = null;
            Dispose(lut); lut = null;
        }

        static void Dispose(UnityEngine.Object value)
        {
            if (!value) return;
            if (Application.isPlaying) Destroy(value);
            else DestroyImmediate(value);
        }
    }
}
