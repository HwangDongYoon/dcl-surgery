// The two full-screen steps of the coat's own pass (CoatPass.cs).
Shader "Hidden/DCL/CoatPass"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        float4 vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }
        ENDHLSL
        // 0: one depth per pixel from the scene's samples. On one surface their mean, its depth at the pixel centre, where the strands have theirs: short
        // strands lie so close to the skin that another choice lets them come and go pixel by pixel on slopes. At an edge the farthest one: with a near one
        // the strands behind that edge are lost and the ground shows through as a line along the leg.
        Pass
        {
            Name "CoatDepth"
            ZWrite On ZTest Always ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local_fragment _ _SCENE_SAMPLES
            #ifdef _SCENE_SAMPLES
            Texture2DMS<float> _SceneDepth; int _SceneSamples;
            float frag(float4 p : SV_POSITION) : SV_Depth
            {
                float a = _SceneDepth.Load(int2(p.xy), 0), b = a, sum = a;
                for (int i = 1; i < _SceneSamples; i++) { float s = _SceneDepth.Load(int2(p.xy), i); a = min(a, s); b = max(b, s); sum += s; }
                #if UNITY_REVERSED_Z
                float far = a, near = b;
                #else
                float far = b, near = a;
                #endif
                return LinearEyeDepth(far, _ZBufferParams) - LinearEyeDepth(near, _ZBufferParams) > 0.01 ? far : sum / _SceneSamples; // 0.01 m: more than one surface in the pixel
            }
            #else
            Texture2D<float> _SceneDepth;
            float frag(float4 p : SV_POSITION) : SV_Depth { return _SceneDepth.Load(int3(p.xy, 0)); }
            #endif
            ENDHLSL
        }
        // 1: the finished coat over the scene. Its depth here is the nearest strand in the pixel, tested against every sample: the samples of an
        // instrument in front of the coat keep the instrument, and those of the skin under it take the coat.
        Pass
        {
            Name "CoatComposite"
            ZWrite Off ZTest LEqual Blend One SrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            Texture2D<float4> _Coat; Texture2D<float> _CoatNear;
            float4 frag(float4 p : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                float near = _CoatNear.Load(int3(p.xy, 0)); if (near <= 0) discard; // no strand here
                near *= 1 + 1.0 / 1024; // one step of the half float, so rounding never puts a strand behind the surface it lies on
                depth = saturate((near - _ZBufferParams.w) / _ZBufferParams.z); // the inverse of LinearEyeDepth
                return _Coat.Load(int3(p.xy, 0));
            }
            ENDHLSL
        }
    }
}
