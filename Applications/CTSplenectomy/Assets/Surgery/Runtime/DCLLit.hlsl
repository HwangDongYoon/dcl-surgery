// Shared URP lighting for the DCL surface shaders (URP migration stage 1, 2026-12-03).
// The built-in surface shaders were ported one to one: each keeps its surf() body, written against the
// SurfaceOutputStandard/DCLInput names below, and DCLSurfacePass.hlsl supplies the forward, shadow and depth passes.
#ifndef DCL_LIT_INCLUDED
#define DCL_LIT_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

#define fixed half
#define fixed2 half2
#define fixed3 half3
#define fixed4 half4
#define UnpackScaleNormal(packed, scale) UnpackNormalScale(packed, scale)

// Patient field frame. The ultrasound guide may turn the patient onto its side; effects anchored to the operative field in world
// space (clipped patch, wound) then follow the patient through this world-to-installed-frame matrix minus identity. Unset, the
// global is zero and the world position passes through unchanged.
float4x4 _DCLPatientShift;
float3 DCLPatientPoint(float3 world) { return world + mul(_DCLPatientShift, float4(world, 1)).xyz; }
// The same for a normal: skin patterns laid on by the world normal of a turned patient took the wrong side and drew lines down the flank (N896).
float3 DCLPatientDirection(float3 world) { return world + mul((float3x3)_DCLPatientShift, world); }

// Breathing (#225): display-only motion of the abdomen, set each frame by SurgeryWorld.TickBreathing. _DCLBreath.xyz is the
// world offset at the field centre now (ventral rise + caudal slide), _DCLBreathCentre.xyz the centre and .w 1/radius. The
// offset fades smoothly to zero at the radius. Unset, both globals are zero and nothing moves. Only shaders that define
// DCL_BREATHES apply it, in every pass, so shadows and depth (SSAO) move with the surface. CPU meshes, colliders and
// judgments never see it.
float4 _DCLBreath, _DCLBreathCentre;
float3 DCLBreathOffset(float3 world) { float r = saturate(1 - dot((world - _DCLBreathCentre.xyz) * _DCLBreathCentre.w, (world - _DCLBreathCentre.xyz) * _DCLBreathCentre.w)); return _DCLBreath.xyz * (r * r); }

// Same fields as the built-in SurfaceOutputStandard. Normal is tangent space, as in a surface shader that writes o.Normal.
// Scatter is DCL-only (stage 2 realism): rgb tints the light wrapped past the terminator, a is the wrap; 0 keeps plain built-in shading.
struct SurfaceOutputStandard { half3 Albedo; float3 Normal; half3 Emission; half Metallic; half Smoothness; half Occlusion; half Alpha; half4 Scatter; };

// What a built-in Input struct could ask for: world position, interpolated vertex normal (WorldNormalVector of +z),
// the tangent frame, the first UV (with the shader's DCL_UV_ST applied), vertex colour and facing.
struct DCLInput { float3 worldPos; float3 worldNormal; float4 worldTangent; float2 uv; float4 color; bool front; float3 viewDir; half3 vertexLight; };

SurfaceOutputStandard DCLDefaultSurface()
{
    SurfaceOutputStandard o; o.Albedo = 1; o.Normal = float3(0, 0, 1); o.Emission = 0; o.Metallic = 0; o.Smoothness = 0.5; o.Occlusion = 1; o.Alpha = 1; o.Scatter = 0;
    return o;
}

// A surface may tilt its world normal here (relief on a mesh without tangents); zero leaves the normal as it was.
static float3 dclNormalTilt = 0;
// Tangent-space normal to world. Meshes without tangents keep only the normal row, as the built-in path did.
float3 DCLWorldNormal(DCLInput IN, float3 normalTS)
{
    float3 n = IN.worldNormal, t = IN.worldTangent.xyz;
    float3 b = cross(n, t) * (IN.worldTangent.w < 0 ? -1 : 1) * GetOddNegativeScale();
    float3 w = normalTS.x * t + normalTS.y * b + normalTS.z * n + dclNormalTilt;
    return dot(w, w) > 1e-12 ? normalize(w) : n;
}

// Punctual additional lights in per-vertex mode, lit the way the built-in vertex lights were (Shade4PointLights): a spot is treated as
// a point light (no cone) with attenuation 1/(1+25 d²/range²), so the lamp pool keeps the built-in falloff instead of URP's windowed 1/d².
half3 DCLVertexLighting(float3 positionWS, half3 normalWS)
{
    half3 c = 0;
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    uint lightsCount = GetAdditionalLightsCount();
    LIGHT_LOOP_BEGIN(lightsCount)
        int i = GetPerObjectLightIndex(lightIndex);
#if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
        float4 p = _AdditionalLightsBuffer[i].position; half3 color = _AdditionalLightsBuffer[i].color.rgb; float invRange2 = _AdditionalLightsBuffer[i].attenuation.x;
#else
        float4 p = _AdditionalLightsPosition[i]; half3 color = _AdditionalLightsColor[i].rgb; float invRange2 = _AdditionalLightsAttenuation[i].x;
#endif
        if (p.w > 0) // directional lights were per-pixel under built-in: DCLLighting adds them
        {
            float3 v = p.xyz - positionWS; float d2 = max(dot(v, v), HALF_MIN);
            c += color * (saturate(dot(normalWS, v * rsqrt(d2))) / (1 + 25 * d2 * invRange2));
        }
    LIGHT_LOOP_END
#endif
    return c;
}

// Built-in Standard (BRDF1) scaled direct diffuse by the Disney term; URP Lit uses plain Lambert. Return the missing part for one light.
half3 DCLDisneyDiffuseDelta(BRDFData brdf, half perceptualRoughness, Light light, half3 normalWS, half3 viewDirectionWS)
{
    half nl = saturate(dot(normalWS, light.direction)), nv = abs(dot(normalWS, viewDirectionWS));
    half lh = saturate(dot(light.direction, SafeNormalize(light.direction + viewDirectionWS)));
    half fd90 = 0.5 + 2 * lh * lh * perceptualRoughness;
    half disney = (1 + (fd90 - 1) * pow(1 - nl, 5)) * (1 + (fd90 - 1) * pow(1 - nv, 5));
    return brdf.diffuse * light.color * (light.distanceAttenuation * light.shadowAttenuation * nl * (disney - 1));
}

// Cheap subsurface look: diffuse wrapped by scatter.a past the terminator, the extra light tinted by scatter.rgb, so tissue
// shades soft and reddish at grazing light instead of the hard Lambert edge that reads as plastic.
half3 DCLScatterDelta(BRDFData brdf, Light light, half3 normalWS, half4 scatter)
{
    half nl = dot(normalWS, light.direction), wrapped = saturate((nl + scatter.a) / (1 + scatter.a));
    return brdf.diffuse * light.color * scatter.rgb * (light.distanceAttenuation * light.shadowAttenuation * (wrapped - saturate(nl)));
}

#ifdef DCL_SOFT_SHADOW_EDGE
#if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE)
// A surgical lamp is wide, so a shadow runs out over several millimetres; the map ends it in a ruled or ragged line (N336, N457). Mean of 24 single
// reads (with 8 the shadow of an instrument fell apart into brush strokes) on a disc of this radius (m) across the light, laid on the tangent plane so that a slope does not shade itself. Fixed points: no flicker.
half DCLSoftRead(float3 at, float3 a, float3 b, int i)
{
    float turn = i * 2.399963;
    return half(SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, at + (a * cos(turn) + b * sin(turn)) * sqrt((i + 0.5) / 24)));
}
half DCLSoftShadow(float3 positionWS, float3 normalWS, float radius)
{
    float3 toLight = _MainLightPosition.xyz;
#ifdef _MAIN_LIGHT_SHADOWS_CASCADE
    half cascade = ComputeCascadeIndex(positionWS);
    if (cascade > 3) return 1; // Between the spheres of the cascades no map holds the point. The pipeline calls it lit; here its empty matrix read as full shadow, a dark wedge on the drape (N689).
#else
    half cascade = 0;
#endif
    float3 a = normalize(cross(toLight, abs(toLight.x) < 0.7 ? float3(1, 0, 0) : float3(0, 0, 1))), b = cross(toLight, a);
    float facing = max(dot(toLight, normalWS), 0.3);
    float3x3 turnToMap = (float3x3)_MainLightWorldToShadow[cascade]; float3 at = mul(_MainLightWorldToShadow[cascade], float4(positionWS, 1)).xyz;
    a = mul(turnToMap, (a - toLight * (dot(a, normalWS) / facing)) * radius); b = mul(turnToMap, (b - toLight * (dot(b, normalWS) / facing)) * radius);
    // Every third read first: where these 8 agree the skin is all lit or all dark, and the other 16 are left out. Most of the skin is.
    half sum = 0; int i;
    [unroll] for (i = 2; i < 24; i += 3) sum += DCLSoftRead(at, a, b, i);
    if (sum < 0.01 || sum > 7.99) sum *= 3;
    else { [unroll] for (i = 0; i < 24; i += 3) sum += DCLSoftRead(at, a, b, i) + DCLSoftRead(at, a, b, i + 1); }
    return lerp(lerp(1, sum / 24, half(_MainLightShadowParams.x)), 1, GetMainLightShadowFade(positionWS));
}
#else
half DCLSoftShadow(float3 positionWS, float3 normalWS, float radius) { return 1; }
#endif
#endif

half4 DCLLighting(DCLInput IN, SurfaceOutputStandard o, float4 positionCS)
{
    InputData d = (InputData)0;
    d.positionWS = IN.worldPos; d.positionCS = positionCS;
    d.normalWS = DCLWorldNormal(IN, o.Normal);
    d.viewDirectionWS = IN.viewDir;
    float3 shadowPoint = IN.worldPos;
#ifdef DCL_SHEET_SHADOW_LIFT
    // The settled sheet shades itself where it stands along the light: its own shadow fell there in blocks and stripes and cut the light that
    // wraps round the cloth (N82). There the shadow is read this far (m) in front of the seen side; facing the light it stays on the sheet.
    // The side is the sheet's own, not that of each thread: with the threads' tilt every shadow edge broke up into a comb (N490).
    float3 sheet = IN.worldNormal * o.Normal.z;
    shadowPoint += sheet * ((1 - saturate(dot(sheet, _MainLightPosition.xyz))) * (DCL_SHEET_SHADOW_LIFT));
#endif
    d.shadowCoord = TransformWorldToShadowCoord(shadowPoint);
    d.bakedGI = EvaluateAmbientProbe(d.normalWS);
#ifdef DCL_ROOM_FILL
    d.bakedGI += DCL_ROOM_FILL * (0.75h + 0.25h * d.normalWS.y); // DCL/RoomSurface, and DCL/StandardLit for the limb ropes; tissue keeps the weak ambient light of the wound
#endif
    d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);
    d.shadowMask = half4(1, 1, 1, 1);
    d.vertexLighting = IN.vertexLight; // additional lights in per-vertex mode (VertexLighting returns 0 otherwise)
    SurfaceData s = (SurfaceData)0;
    s.albedo = o.Albedo; s.metallic = o.Metallic; s.smoothness = o.Smoothness; s.occlusion = o.Occlusion;
    s.emission = o.Emission; s.alpha = o.Alpha; s.normalTS = float3(0, 0, 1);
    half3 around = 1;
#ifdef DCL_TISSUE
    // Out of the lamp only the bluish fill and room light reached an organ: red-brown went violet grey there, like cut paper (N401, N363).
    // In a wound that light has met red tissue first, so for organs all light but the lamp's takes this tint.
    around = lerp(1, half3(1.3, 0.6, 0.45), step(1e-4, o.Scatter.a));
    half roomOcclusion = CreateAmbientOcclusionFactor(d, s).indirectAmbientOcclusion; s.occlusion = 0;
#endif
    half4 c = UniversalFragmentPBR(d, s);
    BRDFData brdf; InitializeBRDFData(s, brdf); half perceptualRoughness = 1 - s.smoothness;
#ifdef DCL_TISSUE
    c.rgb += around * GlobalIllumination(brdf, d.bakedGI, roomOcclusion, d.normalWS, d.viewDirectionWS);
#endif
    Light mainLight = GetMainLight(d.shadowCoord, d.positionWS, d.shadowMask);
#ifdef DCL_SOFT_SHADOW_EDGE
#ifdef DCL_TISSUE
    // Light wraps a little past the line where an organ turns from the lamp. Read hard there, the map answered face by face: a bright rim with a dark square in it on the spleen (N999).
    half turned = -o.Scatter.a;
#else
    half turned = 0;
#endif
    [branch] if (DCL_SOFT_SHADOW_EDGE > 0 && dot(IN.worldNormal, mainLight.direction) > turned)
    {
        // Where the lamp slants, read a little in front of the surface (up to 0.4 of the reach): grooves a millimetre deep, smooth in the shading, threw their own shadow and looked cut with a knife (N606).
        // From the lifted point of a sheet, too: read on the sheet itself its swells shaded each other in smudges.
        float3 ahead = IN.worldNormal * (0.4 * (DCL_SOFT_SHADOW_EDGE) * (1 - saturate(dot(IN.worldNormal, mainLight.direction))));
        half sharp = mainLight.shadowAttenuation, soft = DCLSoftShadow(shadowPoint + ahead, IN.worldNormal, DCL_SOFT_SHADOW_EDGE);
        mainLight.shadowAttenuation = soft - sharp; c.rgb += LightingPhysicallyBased(brdf, mainLight, d.normalWS, d.viewDirectionWS);
#ifdef DCL_SHADOW_TINT
        // Flesh in shadow is redder than beside it: only light that has passed through it, and lost its green and blue, still leaves it. With the bluish fill alone
        // the shadow of an instrument was greener than the lit skin and looked like dirt (N842). Display choice; nothing where the lamp grazes.
        c.rgb *= lerp(1, lerp(DCL_SHADOW_TINT, 1, soft), saturate(4 * dot(IN.worldNormal, mainLight.direction)));
#endif
        mainLight.shadowAttenuation = soft;
    }
#endif
#ifdef DCL_SHEET_SHADOW_LIFT
    // Cloth that hangs along the light is half in its own shadow; the map answered all or nothing there and drew dark ovals (N192).
    // Up to DCL_SHEET_SHADOW_GRAZE (cosine to the light) it goes over to half the shadow, whatever the map says.
    half own = mainLight.shadowAttenuation, held = lerp(1 - 0.5h * half(_MainLightShadowParams.x), own, smoothstep(0, DCL_SHEET_SHADOW_GRAZE, dot(sheet, mainLight.direction)));
    mainLight.shadowAttenuation = held - own; c.rgb += LightingPhysicallyBased(brdf, mainLight, d.normalWS, d.viewDirectionWS);
    mainLight.shadowAttenuation = held;
#endif
    c.rgb += DCLDisneyDiffuseDelta(brdf, perceptualRoughness, mainLight, d.normalWS, d.viewDirectionWS) + DCLScatterDelta(brdf, mainLight, d.normalWS, o.Scatter);
#ifdef _ADDITIONAL_LIGHTS_VERTEX
    // The fill directional was a per-pixel light under built-in (diffuse plus specular), so light additional directionals here.
    uint lightsCount = GetAdditionalLightsCount();
    LIGHT_LOOP_BEGIN(lightsCount)
        int i = GetPerObjectLightIndex(lightIndex);
#if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
        float w = _AdditionalLightsBuffer[i].position.w;
#else
        float w = _AdditionalLightsPosition[i].w;
#endif
        if (w == 0)
        {
            Light light = GetAdditionalPerObjectLight(i, d.positionWS); light.color *= around;
            c.rgb += LightingPhysicallyBased(brdf, light, d.normalWS, d.viewDirectionWS) + DCLDisneyDiffuseDelta(brdf, perceptualRoughness, light, d.normalWS, d.viewDirectionWS) + DCLScatterDelta(brdf, light, d.normalWS, o.Scatter);
        }
    LIGHT_LOOP_END
#endif
    return c;
}
#endif
