// Writes the lowest active cloth height per texel for DrapeFibreSupport.
Shader "Hidden/DCL/DrapeFibreHeight" {
 SubShader {
  Pass {
   Cull Off ZWrite Off ZTest Always BlendOp Min Blend One One
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "UnityCG.cginc"
   struct v2f { float4 pos:SV_POSITION; float y:TEXCOORD0; };
   v2f vert(float4 vertex:POSITION) { v2f o; float3 world=mul(unity_ObjectToWorld,vertex).xyz; o.pos=mul(UNITY_MATRIX_VP,float4(world,1)); o.y=world.y; return o; }
   float4 frag(v2f i):SV_Target { return i.y; }
   ENDCG
  }
 }
}
