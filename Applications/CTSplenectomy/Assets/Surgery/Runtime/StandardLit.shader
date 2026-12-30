// URP stand-in for the built-in Standard shader (URP migration stage 1, 2026-12-03). It keeps Standard's property names
// (_Color, _MainTex, _Glossiness, _Metallic, _MetallicGlossMap, _BumpMap, _EmissionColor, _Mode/_SrcBlend/_DstBlend/_ZWrite)
// so the code that built Standard materials only swaps the shader name. Fade materials set those blend properties and
// _ALPHABLEND_ON exactly as they did for Standard.
Shader "DCL/StandardLit"
{
    Properties
    {
        _Color("Color", Color) = (1,1,1,1)
        _MainTex("Albedo", 2D) = "white" {}
        _Cutoff("Alpha cutoff", Range(0,1)) = 0.5
        _Glossiness("Smoothness", Range(0,1)) = 0.5
        _GlossMapScale("Smoothness scale", Range(0,1)) = 1
        _Metallic("Metallic", Range(0,1)) = 0
        _MetallicGlossMap("Metallic", 2D) = "white" {}
        _BumpScale("Normal scale", Float) = 1
        _BumpMap("Normal map", 2D) = "bump" {}
        _OcclusionStrength("Occlusion strength", Range(0,1)) = 1
        _OcclusionMap("Occlusion", 2D) = "white" {}
        _EmissionColor("Emission", Color) = (0,0,0)
        _EmissionMap("Emission", 2D) = "white" {}
        _Breathe("Breathing weight", Range(0,1)) = 0
        _ShadowInset("Share of the shadow normal bias", Range(0,1)) = 1
        _LightKnee("Light level where the soft top starts", Float) = 0
        _LightCeiling("Highest light level, 0 = no soft top", Float) = 0
        _Scatter("Light wrap", Range(0,1)) = 0
        _Fill("Light of the room lamps from all sides: limb ropes only", Float) = 0
        _ShadowEdge("Reach of the soft end of a shadow on it (m, 0 = off)", Float) = 0
        _ShadeRedden("Fat turns brown-red in shadow, not olive", Range(0,1)) = 0
        _Rod("Line drawn as a round thread: light on it, 0 = plain", Range(0,1)) = 0
        _RodBlood("Blood on such a thread where it enters the tissue and in places between, a = how much", Color) = (0,0,0,0)
        _RodShade("Needle: how dark its flanks are, 0 = thread", Range(0,1)) = 0
        _Detail("Fine surface for close views", 2D) = "gray" {}
        _DetailSize("Width of that picture (m, 0 = off), mean square slope, widths per unit of UV (0 = placed by the axes of the part)", Vector) = (0,0,0,0)
        _DetailForm("Shares of its relief, tone and gloss", Vector) = (0,0,0,0)
        _GlossSpread("Spreads the glint where the surface turns away inside one pixel, 0 = off", Float) = 0
        _Folded("Hilar fat lying folded in the belly", Float) = 0
        _TakesBlood("Tissue on which blood leaves its mark", Float) = 0
        _MirrorAt("Centre of the organ a steel floor mirrors, w = how strongly", Vector) = (0,0,0,0)
        _MirrorHalf("Its half extents", Vector) = (1,1,1,0)
        _MirrorTint("Its colour in the steel", Color) = (0,0,0,1)
        _ClothLight("Light the cloth below throws on walls that face out and down", Color) = (0,0,0)
        [HideInInspector] _Mode("__mode", Float) = 0
        [HideInInspector] _SrcBlend("__src", Float) = 1
        [HideInInspector] _DstBlend("__dst", Float) = 0
        [HideInInspector] _ZWrite("__zw", Float) = 1
        // The peritoneal film leaves out the pixels the retractor has marked (NotEqual, Keep); the retractor marks them (Always, Replace).
        [HideInInspector] _MarkTest("Retractor mark test", Float) = 8
        [HideInInspector] _MarkWrite("Retractor mark write", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        float _ShadowEdge; // the pad: a shadow on it ended in a ruled line (N569)
        #define DCL_SOFT_SHADOW_EDGE _ShadowEdge
        half _Fill; // the ropes hang beside the table, outside the wound, and were almost black on their shaded side (N640)
        #define DCL_ROOM_FILL _Fill
        #include "Assets/Surgery/Runtime/DCLLit.hlsl"
        #include "Assets/Surgery/Runtime/CloseDetail.hlsl"
        #include "Assets/Surgery/Runtime/BloodMark.hlsl"
        float _TakesBlood; // vessels, omentum and film only (N544)
        float _GlossSpread; // hilar fat, omentum and film (N509, N538)
        float _Folded; // hilar fat before the spleen is lifted out (N945)
        sampler2D _Detail; float4 _DetailSize, _DetailForm;
        half _Breathe; // 1 on cavity tissue (vessels, omentum) so it breathes with the organs; instruments keep 0 (#225)
        #define DCL_BREATHES _Breathe
        half _ShadowInset; // below 1 on thin steel, which else loses its width in the shadow map (N46)
        #define DCL_SHADOW_INSET _ShadowInset
        half _LightKnee, _LightCeiling; // pale cloth under the lamp keeps its weave (N127)
        #define DCL_LIGHT_SOFT_TOP half2(_LightKnee, _LightCeiling)
        half _Scatter; // thin gauze passes light like the drapes: without it a strip facing away from the lamp was black (N203)
        half _ShadeRedden; // omentum fat only (N166)
        #define DCL_SHADE_REDDEN _ShadeRedden
        half _RodShade; // polished steel mirrors the dark room at its flanks: evenly pale, the needle looked like a toothpick (N712)
        half _Rod; // suture lines: flat strips that face the camera (N180)
        half4 _RodBlood; float4 _MirrorAt, _MirrorHalf; half4 _MirrorTint;
        fixed4 _Color, _EmissionColor, _ClothLight; float4 _MainTex_ST; half _Cutoff, _Glossiness, _GlossMapScale, _Metallic, _BumpScale, _OcclusionStrength;
        sampler2D _MainTex, _MetallicGlossMap, _BumpMap, _OcclusionMap, _EmissionMap;
        #define DCL_UV_ST _MainTex_ST
        void DCLSurf(DCLInput IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv) * _Color;
            #ifdef _ALPHATEST_ON
            clip(c.a - _Cutoff);
            #endif
            #ifdef DCL_VERTEX_OPACITY
            // The picture of the fat is coarse (half a millimetre a dot): from close up its lobules were a yellow blur, and where they lay over a vessel they cut it into
            // pieces (N980). Along the vessels the fat takes its own mean colour and density; from close up smaller lobules of the same picture come in, which leave
            // the mean as it is and are gone at the usual distance.
            fixed4 even = tex2Dlod(_MainTex, float4(IN.uv, 0, 7)) * _Color; c = lerp(even, c, IN.color.g);
            float2 across = ddx(IN.uv), down = ddy(IN.uv); float near = 1 - smoothstep(0.003, 0.005, max(length(across), length(down))); // widths of the picture (60 mm) in one pixel
            [branch] if (near > 0) c.rgb *= lerp(1, tex2Dgrad(_MainTex, IN.uv * 5, across * 5, down * 5).rgb * _Color.rgb / max(even.rgb, 0.01), 0.7 * near);
            c.a *= IN.color.r; // fat sheet on the spleen (#225); red, because the seal view's ghost material reads vertex alpha
            #endif
            o.Albedo = c.rgb; o.Alpha = c.a; o.Scatter = half4(1, 1, 1, _Scatter);
            #ifdef _METALLICGLOSSMAP
            fixed4 mg = tex2D(_MetallicGlossMap, IN.uv); o.Metallic = mg.r; o.Smoothness = mg.a * _GlossMapScale;
            #else
            o.Metallic = _Metallic; o.Smoothness = _Glossiness;
            #endif
            #ifdef _NORMALMAP
            o.Normal = UnpackNormalScale(tex2D(_BumpMap, IN.uv), _BumpScale);
            #endif
            if (_DetailSize.x > 0)
            {
                CloseDetail detail;
                if (_DetailSize.z > 0) detail = CloseDetailUV(_Detail, IN.uv * _DetailSize.z, IN.worldPos, IN.worldNormal, _DetailSize, _DetailForm);
                else detail = CloseDetailRigid(_Detail, IN.worldPos, IN.worldNormal, _DetailSize, _DetailForm);
                dclNormalTilt += detail.tilt; o.Albedo *= detail.tone; o.Smoothness = CloseGloss(o.Smoothness, detail);
            }
            if (_TakesBlood > 0) BloodMark(IN.worldPos, _Breathe, _TakesBlood, o.Albedo);
            // Across the strip the normal turns like that of a round thread, so it is lit from above and carries a glint along its length.
            // The theatre lamps hang overhead: half way between them and the eye the wet thread shows a pale line, two to three pixels wide at most.
            if (_Rod > 0)
            {
                // A tie two pixels wide showed glint and lamp line as broken white dots: they come in from two to six pixels.
                float wide = smoothstep(2, 6, 1 / max(length(float2(ddx(IN.uv.y), ddy(IN.uv.y))), 1e-4));
                half across = wide * clamp(IN.uv.y * 2 - 1, -0.95, 0.95); o.Normal = half3(0, across, sqrt(1 - across * across));
                float3 facing = normalize(IN.worldNormal), side = cross(facing, normalize(IN.worldTangent.xyz)) * IN.worldTangent.w;
                float3 round = o.Normal.z * facing + across * side, eye = normalize(_WorldSpaceCameraPos - IN.worldPos);
                o.Emission = _Rod * wide * pow(saturate(dot(round, normalize(eye + float3(0, 1, 0)))), 12);
                // Thread in a wound goes down into the tissue at both ends of a turn and carries blood in places; evenly grey, a row of turns read as hatching (N770).
                if (_RodBlood.a > 0)
                {
                    // Over most of a turn: within half a millimetre it changed from grey to dark red, and the turn looked cut into pieces (N990).
                    float coat = max(smoothstep(0.5, 0.04, min(IN.uv.x, 1 - IN.uv.x)), smoothstep(0.15, 0.85, DCLBloodNoise(float3(IN.worldPos.x, 0, IN.worldPos.z) / 0.006))) * _RodBlood.a;
                    o.Albedo = lerp(o.Albedo, _RodBlood.rgb, coat); o.Emission *= 1 - coat; o.Smoothness *= 1 - 0.5 * coat;
                }
                o.Albedo *= 1 - _RodShade * smoothstep(0.25, 0.9, abs(IN.uv.y * 2 - 1)); // whatever its width on the screen: with "wide" a needle of four pixels stayed pale
            }
            o.Occlusion = lerp(1, tex2D(_OcclusionMap, IN.uv).g, _OcclusionStrength);
            o.Emission += _ClothLight.rgb * saturate(0.5 - 1.5 * IN.worldNormal.y); // specimen tray only (N265): none on its floor and inner walls
            #ifdef _EMISSION
            o.Emission += tex2D(_EmissionMap, IN.uv).rgb * _EmissionColor.rgb;
            #endif
        }
        // Brushed steel mirrors what stands on it, sharp where they touch and lost a few centimetres away; without it the specimen tray read as grey plastic (N889).
        // ponytail: the organ is an ellipsoid here, close enough for a blurred image; a mirrored copy of its mesh if the outline is ever seen.
        void MirrorOrgan(DCLInput IN, inout SurfaceOutputStandard o)
        {
            if (_MirrorAt.w <= 0) return;
            float3 from = (IN.worldPos - _MirrorAt.xyz) / _MirrorHalf.xyz, away = reflect(normalize(IN.worldPos - _WorldSpaceCameraPos), normalize(IN.worldNormal)) / _MirrorHalf.xyz;
            float pace = length(away); away /= pace; float along = -dot(from, away), miss = length(from + away * along), blur = 0.12 + 0.5 * saturate(along / pace / 0.08);
            o.Albedo = lerp(o.Albedo, _MirrorTint.rgb, _MirrorAt.w * (1 - smoothstep(1 - blur, 1 + blur, miss)) * saturate(along * 4));
        }
        // Forward pass only. An #ifdef DCL_PASS_FORWARD in this block is never true: the passes define that name after it.
        void SoftFat(DCLInput IN, inout SurfaceOutputStandard o)
        {
            // The rolled edge of the fat turns away within one pixel, and the lamp's glint on it broke into a column of white dots (N509). There the
            // gloss is spread by how much the normal turns inside the pixel (specular antialiasing, Tokuyoshi and Kaplanyan 2019).
            // Folded in the belly its wide flat turns threw the lamp back as one white band, in which colour and grain were gone, and the faces turned
            // down were black slits. Thin fat is dim there, and light comes through it (N945).
            if (_Folded > 0) { o.Smoothness *= 1 - 0.45 * _Folded; o.Emission += o.Albedo * (0.3 * _Folded * saturate(-1.5 * normalize(IN.worldNormal).y)); }
            if (_GlossSpread > 0)
            {
                float3 turnX = ddx(IN.worldNormal), turnY = ddy(IN.worldNormal); float rough = 1 - o.Smoothness;
                o.Smoothness = 1 - pow(saturate(rough * rough * rough * rough + min(0.5 * (dot(turnX, turnX) + dot(turnY, turnY)), 0.18)), 0.25);
            }
        }
        #define DCL_FORWARD_SURFACE(IN, o) SoftFat(IN, o); MirrorOrgan(IN, o)
        ENDHLSL
        Pass { Name "ForwardLit" Tags { "LightMode"="UniversalForward" } Blend [_SrcBlend] [_DstBlend] ZWrite [_ZWrite] Stencil { Ref 32 ReadMask 32 WriteMask 32 Comp [_MarkTest] Pass [_MarkWrite] }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DCLVert
            #pragma fragment DCLFrag
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma shader_feature_local_fragment _EMISSION
            #pragma shader_feature_local_fragment _METALLICGLOSSMAP
            #pragma multi_compile_local_fragment _ DCL_VERTEX_OPACITY
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #define DCL_PASS_FORWARD
            #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
            ENDHLSL }
        // Standard's shadow caster ignored the fade mode: faded objects kept an opaque shadow, as here.
        Pass { Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DCLVert
            #pragma fragment DCLFrag
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #define DCL_PASS_SHADOW
            #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
            ENDHLSL }
        Pass { Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DCLVert
            #pragma fragment DCLFrag
            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #define DCL_PASS_DEPTH
            #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
            ENDHLSL }
    }
    FallBack Off
}
