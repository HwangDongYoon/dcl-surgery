Shader "DCL/V59SourceFibre" {
 Properties { _MainTex("Coordinate identity",2D)="white"{} _RootMotionEnabled("Source root attachment",Float)=0
 _IncisionMask("Swept incision",2D)="black"{} _ClosureMask("Local skin opening",2D)="white"{} _MovedWound("Moved wound boundary",2D)="black"{} _MovedWoundEnabled("Moved wound enabled",Float)=0 _NonuniformWound("Nonuniform wound",Float)=0 _MovedWoundRange("Moved wound range",Vector)=(0,0,0,0) _Open("Opening",Float)=0 _Anatomy("Anatomy",Float)=0 _FieldZ("Field centre",Float)=0 _CutLimits("Cutaway limits",Vector)=(1,1,1,1) _AuthoredField("Clear fibres inside the prepared field",Float)=0 _Prepared("Prepared area",Float)=0 _ClipA("Clipped areas A",Vector)=(0,0,0,0) _ClipB("Clipped areas B",Vector)=(0,0,0,0) _FieldExtent("Prepared field",Vector)=(1,1,1,1) _VentralFade("Ventral fade",Vector)=(0,0,0,0) }
 SubShader {
 Tags { "RenderType"="Transparent" "Queue"="AlphaTest" "RenderPipeline"="UniversalPipeline" } Cull Off ZWrite Off
 // Drawn by CoatPass. Target 0: colour, and in alpha what is left of the scene. Target 1 (its own pass only): 1 / eye depth of the nearest strand.
 Blend 0 SrcAlpha OneMinusSrcAlpha,Zero OneMinusSrcAlpha
 Blend 1 One One
 BlendOp 1 Max
 HLSLINCLUDE
 // URP port 2026-12-03 of the built-in fibre surface shader: same strand geometry, clipping and lighting mix.
 // The built-in decal:blend forward pass becomes one blended UniversalForward pass; the strand term sums the main and additional lights.
 #include "Assets/Surgery/Runtime/DCLLit.hlsl"
 struct appdata_full { float4 vertex:POSITION; float3 normal:NORMAL; float4 tangent:TANGENT; float4 color:COLOR; float4 texcoord:TEXCOORD0; float4 texcoord1:TEXCOORD1; };
 #if defined(SHADER_API_D3D11) || defined(SHADER_API_METAL) || defined(SHADER_API_VULKAN) || defined(SHADER_API_GLCORE)
 #define DCL_FIBRE_BUFFER 1
 StructuredBuffer<float4> _RootDelta;
 StructuredBuffer<float4> _RootRotation;
 StructuredBuffer<float4> _RootPivot;
 #endif
 float _RootMotionEnabled;uint _RootCount;
 float _Open,_Anatomy,_FieldZ,_MovedWoundEnabled,_NonuniformWound;float4 _MovedWoundRange,_CutLimits;
 sampler2D _IncisionMask,_ClosureMask,_MovedWound;
 #include "PatientFibreWound.cginc"
 #include "CoatField.hlsl"
 float PreparedField(float3 world,float over){return PreparedFieldAt(DCLPatientPoint(world),over);}
 #include "DrapeFibreRoot.hlsl"
 float _CoatSegment; // longest strand segment (m), 0 for coats with root motion
 float3 RotateByQuaternion(float4 q,float3 v){return v+2*cross(q.xyz,cross(q.xyz,v)+q.w*v);}
 // Strand point follows its root: turned by the root pose rotation about the rest anchor, then moved with the current skin anchor.
 void FibreAnchor(appdata_full v,out float3 p,out float valid,inout float3 along) {
  p=TransformObjectToWorld(v.vertex.xyz);
  valid=1;
  #ifdef DCL_FIBRE_BUFFER
  if(_RootMotionEnabled>0.5){uint id=(uint)v.texcoord1.y;if(id<_RootCount){float4 delta=_RootDelta[id];float4 q=_RootRotation[id];float3 pivot=_RootPivot[id].xyz;p=pivot+delta.xyz+RotateByQuaternion(q,p-pivot);along=RotateByQuaternion(q,along);valid=delta.w*RootOutsideDrape(pivot+delta.xyz);}else valid=0;}
  #endif
  valid*=FlattenUnderDrape(p);
  p+=DCLBreathOffset(p); // after the flatten: the drape and the skin under it rise together (#225)
 }
 ENDHLSL
 // No ShadowCaster pass: the body mesh casts the coat's shadow. Single strands filled only parts of shadow-map texels and left a ragged
 // edge on the table (#225); the coat's own shading barely changed without them.
 Pass {
  Name "ForwardLit"
  Tags { "LightMode"="DCLCoat" }
  HLSLPROGRAM
  #pragma vertex vert
  #pragma fragment frag
  #pragma target 4.5
  #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
  #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
  #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
  #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
  struct Varyings { float4 pos:SV_POSITION; float4 worldPos:TEXCOORD0; float coverage:TEXCOORD1; half3 light:TEXCOORD2; float2 across:TEXCOORD3; };
  float _DCLStrandFill; // ambient fill of a strand in the lamp's shadow, as the skin under it has (_CoatShadeFill): without it a white hair in the shade was a dark line on its own ground (N884)
  float _DCLHairGlint; // share by which the shine of a strand takes the strand's colour
  float _CoatSoft; // 1 where the coat has one sample per pixel (CoatPass)
  Varyings LeftOut(){Varyings o=(Varyings)0;o.pos=asfloat(0x7fc00000u).xxxx;return o;} // a triangle with a NaN corner is not drawn
  // DCLLighting for a strand (no scatter), with the main light's shadow taken from the strand points.
  half3 FibreLighting(DCLInput IN,SurfaceOutputStandard o,half shadow) {
   float3 n=DCLWorldNormal(IN,o.Normal);
   SurfaceData s=(SurfaceData)0;s.albedo=o.Albedo;s.metallic=o.Metallic;s.smoothness=o.Smoothness;s.occlusion=o.Occlusion;s.alpha=o.Alpha;s.normalTS=float3(0,0,1);
   BRDFData brdf;InitializeBRDFData(s,brdf);
   // Much of the shine of a hair has passed through it and carries its colour; all white, single strands lay on a brown coat like scattered needles (N684).
   brdf.specular*=lerp(1,s.albedo/max(max(s.albedo.r,s.albedo.g),max(s.albedo.b,1e-4)),_DCLHairGlint);
   BRDFData coat=(BRDFData)0;half rough=1-s.smoothness;
   Light main=GetMainLight();main.shadowAttenuation=shadow;
   half3 c=GlobalIllumination(brdf,coat,0,EvaluateAmbientProbe(n),1,IN.worldPos,n,IN.viewDir,0);
   c+=LightingPhysicallyBased(brdf,main,n,IN.viewDir)+DCLDisneyDiffuseDelta(brdf,rough,main,n,IN.viewDir)+IN.vertexLight*brdf.diffuse;
   #ifdef _ADDITIONAL_LIGHTS_VERTEX
   uint lightsCount=GetAdditionalLightsCount();
   LIGHT_LOOP_BEGIN(lightsCount)
    int k=GetPerObjectLightIndex(lightIndex);
    #if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
    float w=_AdditionalLightsBuffer[k].position.w;
    #else
    float w=_AdditionalLightsPosition[k].w;
    #endif
    if(w==0){Light light=GetAdditionalPerObjectLight(k,IN.worldPos);c+=LightingPhysicallyBased(brdf,light,n,IN.viewDir)+DCLDisneyDiffuseDelta(brdf,rough,light,n,IN.viewDir);}
   LIGHT_LOOP_END
   #endif
   return c;
  }
  Varyings vert(appdata_full v) {
   Varyings o;
   #ifdef DCL_FIBRE_BUFFER
   uint strand=(uint)v.texcoord1.y; // exported coats: rest roots only (PatientFibreWoundSync)
   if(_RootMotionEnabled<=0.5&&strand<_RootCount&&RootOutsideDrape(TransformObjectToWorld(_RootPivot[strand].xyz))==0)return LeftOut(); // rooted under the cloth
   #endif
   // The clippers take a strand at its root: one rooted outside hangs over the edge by its own length. One rooted inside still
   // covers the skin outside, or the coat's bare ground would show where the hair leans away from the edge.
   float over=0;
   #ifdef DCL_FIBRE_BUFFER
   if(_RootMotionEnabled<=0.5&&strand<_RootCount){float h=frac(strand*0.61803399);over=_DCLClipEdge.y*h*h*(1-PreparedField(TransformObjectToWorld(_RootPivot[strand].xyz),0));}
   #endif
   float3 along=normalize(TransformObjectToWorldDir(v.normal));
   float3 p;float valid;FibreAnchor(v,p,valid,along);
   // Inside the clipped field the fragments end at alpha 0: leave out the points whose neighbours along the strand are there too.
   if(_CoatSegment>0&&PreparedField(p,over)>=0.9999&&PreparedField(p-along*_CoatSegment,over)>=0.9999&&PreparedField(p+along*_CoatSegment,over)>=0.9999)return LeftOut();
   float3 view=lerp(_WorldSpaceCameraPos-p,float3(UNITY_MATRIX_I_V._m02,UNITY_MATRIX_I_V._m12,UNITY_MATRIX_I_V._m22),unity_OrthoParams.w);
   float3 side=cross(along,normalize(view));
   if(dot(side,side)<1e-10)side=cross(along,float3(UNITY_MATRIX_I_V._m01,UNITY_MATRIX_I_V._m11,UNITY_MATRIX_I_V._m21));
   side=normalize(side);
   // One-pixel raster support integrates subpixel fibre coverage, not a wider source radius.
   float depth=abs(mul(UNITY_MATRIX_V,float4(p,1)).z);
   float pixelWorld=2*lerp(depth,1,unity_OrthoParams.w)/(abs(UNITY_MATRIX_P._m11)*_ScreenParams.y);
   float radius=max(v.texcoord1.x,pixelWorld*0.5);
   o.coverage=valid*v.texcoord1.x/radius;
   // With one sample per pixel the ribbon is half a pixel wider on each side and fades over its outer pixel (frag), so a strand covers its share of
   // each pixel it touches instead of all or nothing: the same total cover, without the grain.
   if(_CoatSoft>0){o.across=float2(v.texcoord.x*(radius/pixelWorld+0.5),radius/pixelWorld+0.5);radius+=0.5*pixelWorld;}else o.across=float2(0,1);
   o.worldPos=float4(p+side*v.texcoord.x*radius,over);
   o.pos=TransformWorldToHClip(o.worldPos.xyz);
   // The strand is lit here, about 1 cm apart along it: per fragment the light was half of the coat's cost (issue #236). A strand is seldom wider
   // than a pixel, so each edge takes the mean light of its half of the round strand instead of the light at one random spot across it, which
   // read as grain. Eight spots hold the highlight: with 16 the coat's mean light changes by 0.1 % or less, with 4 by 1 to 2.4 %.
   DCLInput IN;IN.worldPos=p;IN.worldNormal=normalize(cross(side,along));IN.worldTangent=float4(along,1);IN.uv=v.texcoord.xy;IN.color=v.color;IN.front=true;IN.viewDir=GetWorldSpaceNormalizeViewDir(p);
   IN.vertexLight=DCLVertexLighting(p,IN.worldNormal);half shadow=GetMainLight(TransformWorldToShadowCoord(p)).shadowAttenuation; // point lights, and one filtered shadow tap
   SurfaceOutputStandard s=DCLDefaultSurface();s.Albedo=v.color.rgb;s.Metallic=0;s.Smoothness=1-v.color.a;s.Occlusion=1;
   o.light=s.Albedo*(_DCLStrandFill*Luminance(EvaluateAmbientProbe(IN.worldNormal))*saturate((1-shadow)/max(_MainLightShadowParams.x,1e-3)));
   for(int k=0;k<8;k++){float across=v.texcoord.x*(k+0.5)/8;s.Normal=float3(0,-across,sqrt(1-across*across));o.light+=FibreLighting(IN,s,shadow)/8;}
   return o;
  }
  half4 frag(Varyings i,out float near:SV_Target1):SV_Target0 {
   half a=saturate(i.coverage)*saturate(i.across.y-abs(i.across.x))*(1-PreparedField(i.worldPos.xyz,i.worldPos.w))*FibreWoundVisible(i.worldPos.xyz); // finalcolor:FibreAreaCoverage, keepalpha
   near=a>0?1/LinearEyeDepth(i.pos.z,_ZBufferParams):0;return half4(i.light,a);
  }
  ENDHLSL
 }
 } FallBack Off
}
