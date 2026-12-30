Shader "Hidden/DCL/SourceAgXExposurePreview"
{
 Properties { _MainTex("Linear HDR input",2D)="black"{} _ExposureScale("Look development exposure",Float)=1 _SourceLUT("Source AgX linear display output",3D)="black"{} }
 SubShader { Cull Off ZWrite Off ZTest Always
  Pass {
   CGPROGRAM
   #pragma vertex vert_img
   #pragma fragment frag
   #pragma target 3.5
   #include "UnityCG.cginc"
   sampler2D _MainTex;
   sampler3D _SourceLUT;
   float _ExposureScale;
   float4 frag(v2f_img input):SV_Target
   {
    float3 hdr=tex2D(_MainTex,input.uv).rgb*_ExposureScale;
    float3 ev=clamp(log2(max(hdr,exp2(-12.0))),-12.0,12.0);
    float3 uvw=((ev+12.0)/24.0*128.0+0.5)/129.0;
    return float4(tex3D(_SourceLUT,uvw).rgb,1);
   }
   ENDCG
  }
 }
}
