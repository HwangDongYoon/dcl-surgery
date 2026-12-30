// Ultrasound guide: the outline of the scan plane inside the patient, over everything (ZTest Always). The image itself is shown only
// in the panel; the plane keeps just its border, traced from the image alpha (inside the fan = 1; the depth and focus marks
// beside it = 254/255, which counts as outside).
Shader "DCL/UltrasoundFan"
{
    Properties
    {
        _MainTex ("Image", 2D) = "black" {}
        _Opacity ("Opacity", Range(0,1)) = 0.75
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "UltrasoundFan"
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite Off
            ZTest Always
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            // GATHER_ALPHA_TEXTURE2D needs the 5.0 profile on D3D11/12; without it the pass failed to compile there and the plane drew Unity's
            // magenta error shader (Windows BED236-492: "GatherAlpha requires shader model 5 or higher", "not supported on this GPU").
            #pragma target 5.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float _Opacity; float4 _MainTex_TexelSize;
            // Bilinear mix of the four texels' inside tests (alpha 255 only), so the border stays smooth.
            float Inside(float2 uv)
            {
                if (any(uv < 0) || any(uv > 1)) return 0;
                float4 t = step(254.5 / 255, GATHER_ALPHA_TEXTURE2D(_MainTex, sampler_MainTex, uv)); float2 f = frac(uv * _MainTex_TexelSize.zw - 0.5);
                return lerp(lerp(t.w, t.z, f.x), lerp(t.x, t.y, f.x), f.y);
            }
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes v) { Varyings o; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); o.uv = v.uv; return o; }
            half4 frag(Varyings i) : SV_Target
            {
                float2 d = _MainTex_TexelSize.xy * 3;
                float here = Inside(i.uv), around = min(min(Inside(i.uv + float2(d.x, 0)), Inside(i.uv - float2(d.x, 0))), min(Inside(i.uv + float2(0, d.y)), Inside(i.uv - float2(0, d.y))));
                half edge = here > 0.5 && around < 0.5 ? 1 : 0;
                return half4(0.45, 0.85, 1.0, edge * _Opacity);
            }
            ENDHLSL
        }
    }
}
