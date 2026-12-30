// Translucent glove display for the original source323 hands.
// Built-in Standard strips its fade variant when no shipped material uses it,
// so the hands fade through this dedicated shader instead.
Shader "DCL/GloveFade"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _BumpMap ("Normal", 2D) = "bump" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.5
        _Metallic ("Metallic", Range(0,1)) = 0
        _Detail ("Fine surface for close views: steel of a held instrument, wrinkles of the glove", 2D) = "gray" {}
        _DetailSize ("Width of that picture (m, 0 = off), mean square slope, widths per unit of UV (0 = placed by the axes of the part)", Vector) = (0,0,0,0)
        _DetailForm ("Shares of its relief, tone and gloss", Vector) = (0,0,0,0)
        _KeepWorkingEnd ("Keep instrument working end visible", Float) = 0
        _WorkingTip ("Working tip world position", Vector) = (0,0,0,0)
        _GripPosition ("Grip world position", Vector) = (0,0,0,0)
        _ForearmCut ("Forearm cut end world position", Vector) = (0,0,0,0)
        _ForearmAxis ("Outward forearm axis (world, unit)", Vector) = (0,0,0,0)
        _ForearmFade ("Forearm fade length (m), 0 = off", Float) = 0
        // A glove leaves out the pixels a held instrument has marked (NotEqual, Keep); the instrument marks them (Always, Replace).
        _OverSteel ("Glove that passes before a held instrument: strength of its outline, its narrowness, film between, sharpness of the turn that counts", Vector) = (1,1.2,0.1,30)
        [Enum(UnityEngine.Rendering.CompareFunction)] _MarkTest ("Instrument mark test", Float) = 6
        [Enum(UnityEngine.Rendering.StencilOp)] _MarkWrite ("Instrument mark write", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        ZWrite Off
        // Keep only the front shell of a faded solid tool or glove; opaque tissue is already drawn. Without it the bent fingers showed
        // through the back of the hand as dark pieces (N159).
        Pass
        {
            Name "InstrumentSurfaceDepth"
            // URP draws SRPDefaultUnlit before UniversalForward for each object, as the built-in Always pass ran first.
            Tags { "LightMode"="SRPDefaultUnlit" }
            ZWrite On
            ZTest LEqual
            Cull Back
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex toolDepthVertex
            #pragma fragment toolDepthFragment
            // Core and _KeepWorkingEnd come from the SubShader HLSLINCLUDE.
            float4 toolDepthVertex(float4 vertex : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(vertex.xyz);
            }
            half4 toolDepthFragment() : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
        HLSLINCLUDE
        // URP port 2026-12-03: surf() body unchanged; forward pass blends like alpha:fade.
        #include "Assets/Surgery/Runtime/DCLLit.hlsl"
        #include "Assets/Surgery/Runtime/CloseDetail.hlsl"
        sampler2D _Detail; float4 _DetailSize, _DetailForm;
        float4 _MainTex_ST;
        #define DCL_UV_ST _MainTex_ST
        sampler2D _MainTex, _BumpMap;
        fixed4 _Color; half _Glossiness, _Metallic;
        float _KeepWorkingEnd; float3 _WorkingTip, _GripPosition, _ForearmCut, _ForearmAxis; float _ForearmFade;
        // Where the picture is only a hand's breadth high at the glove, the glove would lie over half of it like a fogged pane: it thins out there (N832).
        // The height of the picture at the point counts, not the distance: the close views zoom in instead of coming near. Display choices.
        half NearTheEye(float3 world) { return lerp(0.35, 1, smoothstep(0.1, 0.24, 2 * dot(world - _WorldSpaceCameraPos, -UNITY_MATRIX_V[2].xyz) / abs(UNITY_MATRIX_P._m11))); }
        void DCLSurf(DCLInput IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv) * _Color;
            o.Albedo = c.rgb;
            o.Normal = UnpackNormal(tex2D(_BumpMap, IN.uv));
            o.Metallic = _Metallic; o.Smoothness = _Glossiness;
            o.Alpha = _Color.a;
            CloseDetail detail = CloseDetailNone();
            if (_DetailSize.z > 0) detail = CloseDetailUV(_Detail, IN.uv * _DetailSize.z, IN.worldPos, IN.worldNormal, _DetailSize, _DetailForm);
            else if (_DetailSize.x > 0) detail = CloseDetailRigid(_Detail, IN.worldPos, IN.worldNormal, _DetailSize, _DetailForm);
            if (_DetailSize.x > 0) { dclNormalTilt += detail.tilt; c.rgb *= detail.tone; o.Albedo = c.rgb; }
            // A thin film hides more of what lies behind it where it is seen at a slant: the light passes through more of it. With one opacity
            // for the whole hand the glove was a flat grey plate without fingers or folds (N319). The folds come from the normal map.
            if (_KeepWorkingEnd <= 0) o.Alpha = 1 - pow(1 - min(_Color.a, 0.999), 1 / max(0.25, abs(dot(DCLWorldNormal(IN, o.Normal), IN.viewDir))));
            if (_KeepWorkingEnd <= 0) o.Alpha *= NearTheEye(IN.worldPos);
            // The source forearm ends in a cut edge: fade the glove to nothing over _ForearmFade before that end.
            if (_ForearmFade > 0) o.Alpha *= saturate(dot(_ForearmCut - IN.worldPos, _ForearmAxis) / _ForearmFade);
            if (_KeepWorkingEnd > 0)
            {
                // The reflection probe holds only a sky, dark from the horizon down; steel seen from the side would mirror that instead of a lit theatre.
                o.Emission = c.rgb * _Metallic * 0.12;
                float3 shaft = _GripPosition - _WorkingTip;
                float lengthSquared = dot(shaft, shaft);
                if (lengthSquared > 0)
                    o.Alpha = lerp(1, _Color.a, saturate(dot(IN.worldPos - _WorkingTip, shaft) / lengthSquared));
                // Display proxy: soften the faded handle, keeping the opaque working end unchanged.
                o.Smoothness *= o.Alpha;
            }
            // Light passes a thin see-through glove. Without it a finger turned from the lamp showed as a dark finger-shaped shadow on the skin (N216).
            else o.Emission = c.rgb * _MainLightColor.rgb * 0.55 * (1 - saturate(dot(IN.worldNormal, _MainLightPosition.xyz)));
            if (_DetailSize.x > 0) o.Smoothness = CloseGloss(o.Smoothness, detail);
        }
        ENDHLSL
 Pass { Name "ForwardLit" Tags { "LightMode"="UniversalForward" } Blend SrcAlpha OneMinusSrcAlpha ZWrite Off
  Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp [_MarkTest] Pass [_MarkWrite] }
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
  #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
  #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
  #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
  #define DCL_PASS_FORWARD
  #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
  ENDHLSL }
 // The glove leaves the steel out, so a finger or the back of the hand in front of an instrument was not drawn at all there and the instrument
 // seemed to float before the hand (N543). Only the outline of what passes in front is drawn over the steel; its colour stays.
 Pass { Name "OverSteel" Tags { "LightMode"="UniversalForwardOnly" } Blend SrcAlpha OneMinusSrcAlpha ZWrite Off
  Stencil { Ref 64 ReadMask 64 Comp Equal }
  HLSLPROGRAM
  #pragma vertex overVertex
  #pragma fragment overFragment
  float4 _OverSteel;
  struct OverVaryings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };
  OverVaryings overVertex(float4 vertex : POSITION, float3 normal : NORMAL)
  {
      OverVaryings o; o.positionWS = TransformObjectToWorld(vertex.xyz); o.positionCS = TransformWorldToHClip(o.positionWS); o.normalWS = TransformObjectToWorldNormal(normal);
      if (_KeepWorkingEnd > 0) o.positionCS = float4(0, 0, -1, 0); // the instrument itself: nothing to draw
      return o;
  }
  half4 overFragment(OverVaryings i) : SV_Target
  {
      half turned = 1 - saturate(abs(dot(normalize(i.normalWS), normalize(_WorldSpaceCameraPos - i.positionWS))));
      // Only where the surface turns away within a few pixels is there an outline. A wide wrist seen at a slant is turned everywhere: it covered the whole
      // needle holder with the blue of the glove, which the user does not want on steel.
      half alpha = saturate(_OverSteel.z + _OverSteel.x * pow(turned, _OverSteel.y) * saturate(fwidth(turned) * _OverSteel.w));
      alpha *= NearTheEye(i.positionWS);
      if (_ForearmFade > 0) alpha *= saturate(dot(_ForearmCut - i.positionWS, _ForearmAxis) / _ForearmFade);
      return half4(_Color.rgb, alpha);
  }
  ENDHLSL }
 // Held steel is opaque and casts a shadow; without this pass it seemed to float over the skin (N318). The faded glove turns its own shadow off (OperativeToolHand.SetOpacity).
 Pass { Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ZWrite On ZTest LEqual ColorMask 0
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
  #define DCL_PASS_SHADOW
  #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
  ENDHLSL }
    }
    FallBack Off
}
