// Opaque surfaces of the operating room and what stands in it. Light as in DCL/StandardLit; on top a wear texture breaks up the flat colour:
// broad stains and scuffs, fine flecks (drawn out into brush marks on steel), uneven gloss and a slightly uneven surface.
// The texture lies on the surface by world position, so the meshes need no UVs. Every channel has the mean 0.5 and fades to it with distance.
Shader "DCL/RoomSurface"
{
    Properties
    {
        _Color("Color", Color) = (1,1,1,1)
        _Glossiness("Smoothness", Range(0,1)) = 0.5
        _Metallic("Metallic", Range(0,1)) = 0
        _Wear("Stains, flecks, slope (linear)", 2D) = "gray" {}
        _WearMix("Share of stains, flecks, gloss change, slope", Vector) = (0,0,0,0)
        _Fill("Light of the room lamps from all sides", Range(0,2)) = 0
        _WearScale("Tiles per metre: stains, flecks across, flecks along", Vector) = (0.7,2.5,2.5,0)
        _Detail("Fine surface for close views", 2D) = "gray" {}
        _DetailSize("Width of that picture (m, 0 = off), mean square slope", Vector) = (0,0,0,0)
        _DetailForm("Shares of its relief, tone and gloss", Vector) = (0,0,0,0)
        _ShadowEdge("Reach of the soft end of a shadow on it (m, 0 = off)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        HLSLINCLUDE
        // The ambient light is set for the wound and leaves walls that the lamps do not face almost black (N240). Real rooms have ceiling lights:
        // this even light reaches the room's own surfaces only.
        float _Fill;
        #define DCL_ROOM_FILL _Fill
        float _ShadowEdge; // floor, tabletop, foot of the table and cloths: the patient's shadow on it ended like cut paper (N614)
        #define DCL_SOFT_SHADOW_EDGE _ShadowEdge
        #include "Assets/Surgery/Runtime/DCLLit.hlsl"
        #include "Assets/Surgery/Runtime/CloseDetail.hlsl"
        sampler2D _Detail; float4 _DetailSize, _DetailForm;
        fixed4 _Color; half _Glossiness, _Metallic; sampler2D _Wear; half4 _WearMix; float4 _WearScale;
        void DCLSurf(DCLInput IN, inout SurfaceOutputStandard o)
        {
            float3 facing = abs(IN.worldNormal), p = IN.worldPos; bool level = facing.y > max(facing.x, facing.z), side = facing.x > facing.z;
            // The place jumps where the plane changes, and a size of picture read from that jump drew a dotted line down every round post (N773): the slopes come from the point itself.
            float3 px = ddx(p), py = ddy(p); float2 at = level ? p.xz : side ? p.zy : p.xy, ax = level ? px.xz : side ? px.zy : px.xy, ay = level ? py.xz : side ? py.zy : py.xy;
            half4 broad = tex2Dgrad(_Wear, at * _WearScale.x, ax * _WearScale.x, ay * _WearScale.x) - 0.5; if (side && !level) { at = at.yx; ax = ax.yx; ay = ay.yx; } // the same axes as CloseDetailAt
            half fine = tex2Dgrad(_Wear, at * _WearScale.yz, ax * _WearScale.yz, ay * _WearScale.yz).g - 0.5;
            // Round a corner the picture changes from one upright plane to the other. On a round wall (the cloth in the bucket) that was a ruled line: it blends there (N706).
            half2 slope = _WearMix.w * broad.ba; dclNormalTilt = level ? float3(slope.x, 0, slope.y) : side ? float3(0, slope.y, slope.x) : float3(slope.x, slope.y, 0);
            float turn = facing.x - facing.z;
            [branch] if (!level && abs(turn) < 0.25)
            {
                float2 other = side ? p.xy : p.zy, ox = side ? px.xy : px.zy, oy = side ? py.xy : py.zy, k = _WearScale.yz;
                half4 b2 = tex2Dgrad(_Wear, other * _WearScale.x, ox * _WearScale.x, oy * _WearScale.x) - 0.5;
                half f2 = (side ? tex2Dgrad(_Wear, other * k, ox * k, oy * k) : tex2Dgrad(_Wear, other.yx * k, ox.yx * k, oy.yx * k)).g - 0.5, share = 0.5 - 0.5 * smoothstep(0, 0.25, abs(turn));
                slope = _WearMix.w * b2.ba; dclNormalTilt = lerp(dclNormalTilt, side ? float3(slope.x, slope.y, 0) : float3(0, slope.y, slope.x), share); broad = lerp(broad, b2, share); fine = lerp(fine, f2, share);
            }
            o.Albedo = _Color.rgb * (1 + _WearMix.x * broad.r + _WearMix.y * fine);
            o.Metallic = _Metallic; o.Smoothness = saturate(_Glossiness + _WearMix.z * (broad.r + 0.5 * fine));
            // A thin tube turns by many degrees within one pixel, and a sharp highlight or mirror image on it breaks into white dashes (N305, N307).
            // The spread of the normal inside the pixel therefore counts as roughness (filter of Tokuyoshi and Kaplanyan 2019; share and limit are design choices).
            float3 dx = ddx(IN.worldNormal), dy = ddy(IN.worldNormal); half rough = 1 - o.Smoothness; rough *= rough;
            // Bare metal shows little but the mirrored room, and its mirror image turns twice as fast as the normal: with the share for a lamp a bright strip of the
            // room, narrower than a pixel, ran down the posts as white dots (N773). Metal therefore counts the spread eight times.
            o.Smoothness = 1 - sqrt(sqrt(saturate(rough * rough + min(lerp(0.5, 4, _Metallic) * (dot(dx, dx) + dot(dy, dy)), lerp(0.18, 0.4, _Metallic)))));
            // From an arm's length: scratches, wipe marks and dull places of steel, the mould grain and scuffs of plastic. The room stands still, so the world is its frame.
            CloseDetail detail = CloseDetailAt(_Detail, p, normalize(IN.worldNormal), _DetailSize, _DetailForm);
            dclNormalTilt += detail.tilt; o.Albedo *= detail.tone; if (_DetailSize.x > 0) o.Smoothness = CloseGloss(o.Smoothness, detail);
            // Where cloth hangs along the light, only the swells of its wear picture still caught the lamp: a comb of light in the folds (N774). They sink in towards that line.
            if (_ShadowEdge > 0) dclNormalTilt *= smoothstep(0, 0.4, abs(dot(normalize(IN.worldNormal), _MainLightPosition.xyz)));
            // The rounding of an edge carries the whole turn of the normal, so its last pixels faced away from the camera and mirrored the lamps above
            // instead of the floor: a thin white line under the housing (N454). A seen point faces the camera at least edge-on.
            float3 seen = normalize(IN.worldNormal) + dclNormalTilt; dclNormalTilt -= min(dot(seen, IN.viewDir), 0) * IN.viewDir;
        }
        ENDHLSL
        Pass { Name "ForwardLit" Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DCLVert
            #pragma fragment DCLFrag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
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
        Pass { Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DCLVert
            #pragma fragment DCLFrag
            #define DCL_PASS_DEPTH
            #include "Assets/Surgery/Runtime/DCLSurfacePass.hlsl"
            ENDHLSL }
    }
    FallBack Off
}
