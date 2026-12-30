// Generic forward / shadow / depth pass for a ported surface shader. Before including, the shader defines
//   void DCLSurf(DCLInput IN, inout SurfaceOutputStandard o)
// and optionally DCL_FORWARD_SURFACE(IN, o) (a forward-pass-only step after DCLSurf), DCL_UV_ST (the _ST vector of its first texture), DCL_VERTEX_MOD(v) (a vertex: modifier on Attributes) and
// DCL_KEEP(IN) (a value below 0 where the fragment is cut away; one discard and return before DCLSurf),
// DCL_REST (IN.color carries the rest position in metres from the first UV instead of the vertex colour),
// DCL_BREATHES (a 0..1 weight for the breathing offset, DCLLit.hlsl).
// Select the pass with DCL_PASS_FORWARD, DCL_PASS_SHADOW or DCL_PASS_DEPTH.
#include "Assets/Surgery/Runtime/DCLLit.hlsl"
#ifdef DCL_PASS_SHADOW
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
float3 _LightDirection; float3 _LightPosition;
#endif

struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 tangentOS : TANGENT; float4 color : COLOR; float4 uv0 : TEXCOORD0; float4 uv3 : TEXCOORD3; };
struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; centroid float3 normalWS : TEXCOORD1; float4 tangentWS : TEXCOORD2; float2 uv : TEXCOORD3; float4 color : COLOR;
    // Centroid: at an MSAA edge the pixel centre can lie outside the triangle, and the light carried past its corners went below zero there (lone black points). The normal carried past them mirrored a lamp there (lone white points, N163).
    centroid half3 vertexLight : TEXCOORD4; };

Varyings DCLVert(Attributes v)
{
#ifdef DCL_VERTEX_MOD
    DCL_VERTEX_MOD(v);
#endif
    Varyings o;
    o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
#ifdef DCL_BREATHES
    o.positionWS += DCLBreathOffset(o.positionWS) * (DCL_BREATHES);
#endif
    o.normalWS = TransformObjectToWorldNormal(v.normalOS);
    o.tangentWS = float4(TransformObjectToWorldDir(v.tangentOS.xyz), v.tangentOS.w);
#ifdef DCL_UV_ST
    o.uv = v.uv0.xy * DCL_UV_ST.xy + DCL_UV_ST.zw;
#else
    o.uv = v.uv0.xy;
#endif
#ifdef DCL_REST
    o.color = v.uv0; // rest position: a pattern read there stays on an organ that is pulled
#else
    o.color = v.color;
#endif
    o.vertexLight = DCLVertexLighting(o.positionWS, o.normalWS);
#ifdef DCL_PASS_SHADOW
    #if _CASTING_PUNCTUAL_LIGHT_SHADOW
    float3 lightDirection = normalize(_LightPosition - o.positionWS);
    #else
    float3 lightDirection = _LightDirection;
    #endif
    // The normal bias moves the surface inwards by up to 0.4 cell x 3.5 (soft shadows), about 2 mm at operating distance. A 4 mm rod then has
    // no width left in the shadow map and its shadow breaks into beads (#212 N46). A thin caster takes less of it.
    float3 inward = o.normalWS;
    #ifdef DCL_SHADOW_INSET
    inward *= DCL_SHADOW_INSET;
    #endif
    o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(o.positionWS, inward, lightDirection)));
#else
    o.positionCS = TransformWorldToHClip(o.positionWS);
#endif
    return o;
}

half4 DCLFrag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
{
    DCLInput IN;
    IN.worldPos = i.positionWS; IN.worldNormal = normalize(i.normalWS); IN.worldTangent = i.tangentWS; IN.uv = i.uv; IN.color = i.color; IN.vertexLight = i.vertexLight;
    IN.front = IS_FRONT_VFACE(face, true, false); IN.viewDir = GetWorldSpaceNormalizeViewDir(i.positionWS);
#ifdef DCL_KEEP
    if (DCL_KEEP(IN) < 0) { discard; return 0; }
#endif
    SurfaceOutputStandard o = DCLDefaultSurface();
    DCLSurf(IN, o); // in the shadow and depth passes only its clip() calls survive
#ifdef DCL_PASS_FORWARD
#ifdef DCL_FORWARD_SURFACE
    DCL_FORWARD_SURFACE(IN, o); // forward-only surface step (lighting lookups the shadow and depth passes must not compile)
#endif
    half4 lit = DCLLighting(IN, o, i.positionCS);
#ifdef DCL_LIGHT_SOFT_TOP
    // x knee, y ceiling of the light on the surface; ceiling 0 leaves it alone. The light is divided by the surface colour first, so
    // the pattern of the cloth keeps its full contrast where the lamp would burn it out (N127).
    half2 top = DCL_LIGHT_SOFT_TOP;
    half light = Luminance(lit.rgb) / max(Luminance(o.Albedo), 0.02), over = light - top.x, room = top.y - top.x;
    if (top.y > 0 && over > 0) lit.rgb *= (top.x + room * over / (room + over)) / light;
#endif
#ifdef DCL_SHADE_REDDEN
    // Cream fat that only gets less light turns olive. Below 0.8 of the full light, green and blue fall faster than red, as in tissue
    // that light reaches through other tissue (N166). 0 leaves the colour alone.
    if (DCL_SHADE_REDDEN > 0) lit.gb *= pow(saturate(Luminance(lit.rgb) / max(Luminance(o.Albedo), 0.02) / 0.8), 2 * DCL_SHADE_REDDEN);
#endif
    return lit;
#else
    return 0;
#endif
}
