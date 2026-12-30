// URP port (2026-12-03) of the built-in capsule surface shader; stage 2 (2026-12-04) adds the subsurface tint and wrap.
Shader "DCL/CapsuleSurface" {
 Properties{_Color("Capsule tint",Color)=(1,1,1,1) _InSitu("Within access window",Float)=0 _FieldZ("Field",Float)=0 _IncisionMask("Swept incision",2D)="black"{} _Window("Window extent",Vector)=(0,0,0,0) _WetMap("Wet film: colour multiplier RGB, film mask A (linear)",2D)="white"{} _WetNormal("Wet relief normal",2D)="bump"{} _Detail("Fine surface for close views",2D)="gray"{} _DetailSize("Fine surface: width (m), mean square slope, pictures per uv",Vector)=(0,0,0,0) _DetailForm("Fine surface: relief, tone, gloss",Vector)=(0,0,0,0) _FilmSmoothness("Film smoothness",Float)=0 _GlintCube("Lamp glints (reflection)",Cube)="black"{} _GlintIntensity("Lamp glint strength",Float)=0 _GlintFloor("Lamp glint share between film patches",Float)=0 _GlintRough("Vertex smoothness without and with full glints",Vector)=(0,0,0,0) _ScatterColor("Subsurface tint (linear)",Vector)=(0,0,0,0) _ScatterWrap("Subsurface wrap",Float)=0 _GlintSwell("Slow swell of the wet film seen by the lamp glints: slope, frequency, strength of its images",Vector)=(0,0,0,0)}
 SubShader{Tags{"RenderType"="Opaque" "RenderPipeline"="UniversalPipeline"}
 HLSLINCLUDE
 #define DCL_TISSUE 1 // room light on organs is tinted, DCLLit.hlsl (N401)
 #define DCL_SOFT_SHADOW_EDGE 0.008 // clamps over the spleen throw a soft-edged shadow, DCLLit.hlsl (N489)
 #define DCL_BREATHES 1 // breathing offset, DCLLit.hlsl (#225)
 #include "Assets/Surgery/Runtime/DCLLit.hlsl"
 #include "Assets/Surgery/Runtime/WoundOutline.cginc"
 #include "Assets/Surgery/Runtime/CloseDetail.hlsl"
 fixed4 _Color;float _InSitu,_FieldZ,_FilmSmoothness,_GlintIntensity,_GlintFloor,_ScatterWrap;float4 _GlintSwell,_GlintRough,_Window,_WetMap_ST,_ScatterColor,_DetailSize,_DetailForm;sampler2D _Detail,_IncisionMask,_WetMap,_WetNormal;samplerCUBE _GlintCube;
 #define DCL_UV_ST _WetMap_ST
 void DCLSurf(DCLInput IN,inout SurfaceOutputStandard o){if(_InSitu>0){float3 p=IN.worldPos;p.z-=_FieldZ;clip(_Window.y-abs(p.z));clip(woundHalfWidth(p.z,_Window.x,_Window.y)-abs(p.x));clip(tex2D(_IncisionMask,float2(0.5,(p.z/_Window.y+1)/2)).r-1);}float4 wet=tex2D(_WetMap,IN.uv);o.Albedo=IN.color.rgb*_Color.rgb*wet.rgb;o.Smoothness=lerp(IN.color.a,_FilmSmoothness,wet.a);
  // Close up the capsule is finely wrinkled and mottled; without that the lamp lay on it in a few broad white shapes with corners (N433).
  CloseDetail fine=CloseDetailUV(_Detail,IN.uv*_DetailSize.z,IN.worldPos,IN.worldNormal,_DetailSize,_DetailForm);dclNormalTilt+=fine.tilt;o.Albedo*=fine.tone;o.Smoothness=CloseGloss(o.Smoothness,fine);
  // Where the surface turns away within a pixel, that pixel sees many directions: the highlight widens with the turn, or a lamp in one of its samples is a white point on the outline (N163).
  float3 turnX=ddx(IN.worldNormal),turnY=ddy(IN.worldNormal);float rough=1-o.Smoothness;rough*=rough;rough=rough*rough+min((dot(turnX,turnX)+dot(turnY,turnY))*0.5,0.18);o.Smoothness=1-sqrt(sqrt(saturate(rough)));
  o.Normal=UnpackNormal(tex2D(_WetNormal,IN.uv));o.Metallic=0;
  // The film also swells slowly over the taut capsule. In places it adds lamp images of its own, soft and short; those of the taut capsule, the long white line among them, stay as they are (N221).
  float3 film=o.Normal;float2 q=IN.uv*_GlintSwell.y*6.2832;film.xy+=_GlintSwell.x*float2(sin(q.x+1.9*sin(q.y*0.7)),sin(q.y*0.9+2.1*sin(q.x*0.6+1)));film=normalize(film);
  float pool=_GlintSwell.z*smoothstep(0.1,0.8,sin(q.x*1.3+1.4*sin(q.y*0.8+2))*sin(q.y*1.7+0.7));
  // The wrinkles bend the image of a lamp only a third as much: in full they combed it into chalky streaks, where a wet capsule mirrors it whole (N843).
  dclNormalTilt-=0.67*fine.tilt;
  o.Emission=max(texCUBE(_GlintCube,reflect(-IN.viewDir,DCLWorldNormal(IN,o.Normal))).rgb,pool*texCUBEbias(_GlintCube,float4(reflect(-IN.viewDir,DCLWorldNormal(IN,film)),2)).rgb)*_GlintIntensity*lerp(_GlintFloor,1,wet.a)*smoothstep(_GlintRough.x,_GlintRough.y,IN.color.a);dclNormalTilt+=0.67*fine.tilt;o.Scatter=half4(_ScatterColor.rgb,_ScatterWrap);}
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
 }Fallback Off
}
