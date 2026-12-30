// Surroundings seen in wet surfaces: the theatre above, the drapes below. Unity's default sky changes from sky to ground within a few degrees,
// and every smooth organ showed that horizon as a drawn line. The brightness is that of the default sky, averaged over its four
// sides: overhead, the glow above the horizon without its peak, and the ground. The colour is that of a theatre's pale walls and ceiling instead
// of blue sky, which turned steel and wet organs blue (display choice, no measured theatre; N439).
Shader "DCL/SoftHorizonSky" {
 Properties{_Top("Overhead (linear)",Vector)=(0.155,0.163,0.172,0) _Side("Just above eye level (linear)",Vector)=(0.54,0.565,0.60,0) _Below("Below (linear)",Vector)=(0.138,0.119,0.103,0) _Soft("Sine of the elevation over which side turns into below",Float)=0.35}
 SubShader{Tags{"Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox"} Cull Off ZWrite Off
 Pass{HLSLPROGRAM
  #pragma vertex vert
  #pragma fragment frag
  #include "UnityCG.cginc"
  float4 _Top,_Side,_Below;float _Soft;
  struct v2f{float4 pos:SV_POSITION;float3 dir:TEXCOORD0;};
  v2f vert(float4 v:POSITION){v2f o;o.pos=UnityObjectToClipPos(v);o.dir=v.xyz;return o;}
  half4 frag(v2f i):SV_Target{float y=normalize(i.dir).y;return half4(lerp(_Below.rgb,lerp(_Side.rgb,_Top.rgb,saturate(y)),smoothstep(-_Soft,_Soft,y)),1);}
  ENDHLSL}
 }Fallback Off
}
