// Highlight roll-off for the surgical camera (#225 Goal A, #248 item 4). The camera renders to a linear HDR target and has no
// tonemapping, so anything brighter than 1 used to clip at the display. This soft shoulder leaves every value at or below
// _DCLHighlightKnee unchanged and compresses the rest towards 1 with a Reinhard shoulder, k+w*(x-k)/(w+x-k), w=1-k: slope 1 at the
// knee (C1) and it reaches sRGB 254 only near 50x over range, so nothing clips in practice. _DCLHighlightDesaturate 0 applies the
// curve to the brightest channel and scales all three channels by the same factor, keeping hue and saturation (no ACES-style shift);
// 1 applies it to each channel on its own, the way a camera washes bright colours towards white; values between blend the two.
Shader "Hidden/DCL/HighlightRolloff"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off
        Pass
        {
            Name "HighlightRolloff"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            float _DCLHighlightKnee, _DCLHighlightDesaturate;
            float3 Shoulder(float3 x, float k) { float w = 1 - k; float3 over = max(x - k, 0); return min(x, k) + w * over / (w + over); }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float4 c = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, input.texcoord, 0);
                float k = _DCLHighlightKnee, m = max(c.r, max(c.g, c.b));
                if (m > k) c.rgb = lerp(c.rgb * (Shoulder(m, k).x / m), Shoulder(c.rgb, k), _DCLHighlightDesaturate);
                return c;
            }
            ENDHLSL
        }
    }
}
