// Translucent wet tissue for the perivascular fat: a procedural capillary network and lobule shading in world space,
// so regenerated meshes need no UVs. Built-in Standard strips its fade variant when no shipped material uses it,
// so this dedicated shader ships with Resources/Materials/DCL_WetTissue.mat.
Shader "DCL/WetTissue"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _Alpha ("Opacity", Range(0,1)) = 1
        _Glossiness ("Wet highlight", Range(0,1)) = 0.5
        _VeinColor ("Capillary colour", Color) = (0.45,0.05,0.06,1)
        _VeinScale ("Capillary scale", Float) = 600
        _VeinStrength ("Capillary strength", Range(0,1)) = 0.5
        _VeinAxis ("Capillary axis (world)", Vector) = (1,0,0,0)
        _VeinStretch ("Capillary stretch across axis", Range(0.1,1)) = 1
        _VeinWarp ("Capillary wander", Range(0,2)) = 0
        _LobuleScale ("Lobule scale", Float) = 220
        _LobuleStrength ("Lobule shading", Range(0,1)) = 0.3
        _PrepassZWrite ("Depth prepass (0 off, 1 on)", Float) = 0
        _ScatterColor ("Subsurface tint (linear)", Vector) = (0,0,0,0)
        _ScatterWrap ("Subsurface wrap", Float) = 0
        _EdgeThin ("Opacity lost at the silhouette", Range(0,1)) = 0
        _DepthPull ("Depth offset, for a sheet drawn again on its own surface", Float) = 0
        _CourseEdge ("Vessel course: width of its edge in vessel radii (0 = no course)", Float) = 0
        _Twig ("Side twigs of the course: radius (m), strength", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        LOD 200
        Cull Off
        HLSLINCLUDE
        #define DCL_BREATHES 1 // breathing offset, DCLLit.hlsl (#225)
        // URP port 2026-12-03: surf() body unchanged. Forward pass blends like alpha:fade; the shadow caster stands in for the
        // built-in Standard fallback's opaque shadow.
        #include "Assets/Surgery/Runtime/DCLLit.hlsl"
        #include "Assets/Surgery/Runtime/BloodMark.hlsl"
        fixed4 _Color, _VeinColor; float4 _VeinAxis; float _Alpha, _Glossiness, _VeinScale, _VeinStrength, _VeinStretch, _VeinWarp, _LobuleScale, _LobuleStrength, _ScatterWrap, _EdgeThin, _CourseEdge; float4 _ScatterColor, _Twig;
        float hash(float3 p) { p = frac(p * 0.3183099 + float3(0.1, 0.2, 0.3)); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
        float noise(float3 x)
        {
            float3 i = floor(x), f = frac(x); f = f * f * (3 - 2 * f);
            return lerp(lerp(lerp(hash(i), hash(i + float3(1,0,0)), f.x), lerp(hash(i + float3(0,1,0)), hash(i + float3(1,1,0)), f.x), f.y),
                        lerp(lerp(hash(i + float3(0,0,1)), hash(i + float3(1,0,1)), f.x), lerp(hash(i + float3(0,1,1)), hash(i + float3(1,1,1)), f.x), f.y), f.z);
        }
        // One twig line: f is the place along the vessel, curve where the line runs there and steep its slope; left falls from 1 at its root to 0 at its tip.
        float twigLine(float f, float curve, float steep, float outward, float left, float radius, float across, float along, float pixel)
        {
            // Distance in metres: from the slope of the line on the screen and the size of a pixel there.
            float2 slope = float2(ddx(along), ddy(along)) - steep * outward * float2(ddx(across), ddy(across));
            float away = abs(f - curve) / max(length(slope), 1e-6) * pixel, wide = radius * (0.2 + 0.8 * left);
            return smoothstep(0, 0.4, left) * saturate(0.5 + (wide - away) / max(pixel, 0.4 * wide)) * min(1, 2 * wide / max(pixel, 1e-6));
        }
        // Side twigs of the vessels in the fat. across: 2m on the vessel m, 2m+1 half way to the next one; along: length in twig spacings.
        // Each side of a vessel has room for one twig every two spacings. Two in five are left out, and the rest differ in place, slant, bend,
        // length and strength, and fork part of the way out: at an even spacing they read as a fish bone (#212 N62).
        float twigs(float across, float along, float3 p)
        {
            float vessel = round(across / 2), out_ = across - 2 * vessel, side = step(0, out_), r = abs(out_), outward = side * 2 - 1;
            float at = along / 2 + 0.5 * side + 0.37 * vessel, own = floor(at), f = (at - own) * 2;
            float h = hash(float3(own + 31, vessel + 5, side + 1)), h2 = hash(float3(own + 7, vessel + 9, side + 3)), h3 = hash(float3(own + 53, vessel + 2, side + 11)), h4 = hash(float3(own + 17, vessel + 21, side + 7));
            float reach = lerp(0.6, 1, h3), slant = lerp(0.7, 1.15, h), bend = lerp(0.7, 1.4, h2), wave = 6.28 * h2;
            float curve = 0.5 * h4 + slant * pow(max(r, 1e-3), bend) + 0.08 * (sin(7 * r + wave) - sin(wave)), steep = slant * bend * pow(max(r, 1e-3), bend - 1) + 0.56 * cos(7 * r + wave);
            float pixel = 0.5 * (length(ddx(p)) + length(ddy(p)));
            float fork = lerp(0.4, 0.65, h2) * reach, apart = lerp(0.5, 0.9, h3);
            float stem = twigLine(f, curve, steep, outward, saturate(1 - r / reach), _Twig.x, across, along, pixel);
            float side2 = step(fork, r) * twigLine(f, curve - apart * (r - fork), steep - apart, outward, saturate(1 - r / (0.85 * reach)), 0.7 * _Twig.x, across, along, pixel);
            return _Twig.y * step(0.4, frac(h * 7.3 + h4)) * lerp(0.65, 1, h4) * max(stem, side2);
        }
        void DCLSurf(DCLInput IN, inout SurfaceOutputStandard o)
        {
            float3 p = IN.worldPos;
            // Capillaries: ridges of a value-noise field at two scales read as a branching red network.
            // The field is compressed along the pedicle axis so the ridges run with the vessels, and a low-frequency
            // warp bends them so the grid of the noise lattice does not show.
            float3 axis = normalize(_VeinAxis.xyz + float3(1e-6, 0, 0));
            float3 q = p - axis * dot(p, axis) * (1 - _VeinStretch);
            q += (noise(p * _VeinScale * 0.23 + 11.3) - 0.5) * _VeinWarp / _VeinScale * 4;
            float v1 = abs(noise(q * _VeinScale) - 0.5), v2 = abs(noise(q * _VeinScale * 2.3 + 7.1) - 0.5);
            float vein = saturate(smoothstep(0.06, 0.0, v1) + 0.6 * smoothstep(0.05, 0.0, v2)) * _VeinStrength;
            // Lobules: low-frequency noise darkens the creases between fat lobes.
            float lob = noise(p * _LobuleScale + 3.7);
            float shade = 1 - _LobuleStrength * 0.6 * (1 - smoothstep(0.35, 0.65, lob));
            o.Albedo = lerp(_Color.rgb, _VeinColor.rgb, vein) * shade;
            o.Smoothness = _Glossiness * (1 - 0.3 * vein);
            o.Metallic = 0;
            o.Alpha = _Alpha * _Color.a * IN.color.a; // vertex alpha: the ligament sheet fades out toward the hilum
            // Vessel course in the ligament fat: 2 r is the radius of the nearest vessel in units of uv.x, 2 g its strength. The band is 1.5 radii wide to each side.
            if (_CourseEdge > 0)
            {
                float radii = abs(IN.uv.x - 2 * round(IN.uv.x / 2)) / max(2 * IN.color.r, 1e-3), edge = max(_CourseEdge, fwidth(IN.uv.x) / max(2 * IN.color.r, 1e-3));
                o.Alpha *= saturate(max(2 * IN.color.g * (1 - smoothstep(1.5 - edge / 2, 1.5 + edge / 2, radii)), twigs(IN.uv.x, IN.uv.y, p)));
            }
            // Fat is translucent: light wraps past the terminator with a warm tint, and the thin rim (grazing view) lets more
            // through than the thick core. Both default to 0, so only materials that set them change (perivascular pads).
            o.Alpha *= 1 - _EdgeThin * (1 - abs(dot(IN.worldNormal, IN.viewDir)));
            o.Scatter = half4(_ScatterColor.rgb, _ScatterWrap);
            BloodMark(p, DCL_BREATHES, 1, o.Albedo);
        }
        ENDHLSL
 // Opt-in depth prepass, drawn before ForwardLit: with _PrepassZWrite 1 the back faces and inner overlaps of a merged mesh fail the
 // depth test, so only the outer hull blends. Off by default, so other wet tissue keeps its see-through folds.
 Pass { Name "DepthPrepass" Tags { "LightMode"="SRPDefaultUnlit" } ZWrite [_PrepassZWrite] ColorMask 0 Cull Back
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #define DCL_PASS_DEPTH
  #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
  ENDHLSL }
 Pass { Name "ForwardLit" Tags { "LightMode"="UniversalForward" } Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Offset [_DepthPull], [_DepthPull]
  HLSLPROGRAM
  #pragma target 3.0
  #pragma vertex DCLVert
  #pragma fragment DCLFrag
  #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
  #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
  #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
  // No screen-space contact shade: it belongs to the opaque things behind, and each vessel printed its outline on the fat above it as two dotted lines (N462).
  #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
  #define DCL_PASS_FORWARD
  #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
  ENDHLSL }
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
    Fallback Off
}
