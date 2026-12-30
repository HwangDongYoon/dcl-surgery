#ifndef DCL_DRAPE_FIBRE_ROOT
#define DCL_DRAPE_FIBRE_ROOT
// The drape height map of DrapeFibreSupport and the root test on it, shared by V59Fibre.shader (hides the strand) and DrapeFibreCull.compute
// (drops the hidden strand's triangles).
Texture2D _DrapeFibreMap;SamplerState sampler_point_clamp;float4 _DrapeFibreRect;float _DrapeFibreEnabled;
// A strand rooted under the cloth stays under it as a whole: its tip, longer than the cloth overhangs, otherwise shows outside the hem or
// through the hanging side (golden hind paws, #298). Returns 0 for such a root, 1 elsewhere.
float RootOutsideDrape(float3 root) {
 if(_DrapeFibreEnabled<0.5)return 1;
 float2 uv=(root.xz-_DrapeFibreRect.xy)*_DrapeFibreRect.zw;
 return any(uv<0)||any(uv>1)||_DrapeFibreMap.SampleLevel(sampler_point_clamp,uv,0).r>=1000?1:0;
}
SamplerState sampler_linear_clamp;float _DrapeFibreGap,_DrapeFibreReach;
// Fibres under an active drape lie flat just below its lowest cloth layer (DrapeFibreSupport) and are not drawn: where the cloth stands off
// the skin (tents at the fenestration ends, folds) the coat under it otherwise shows past the cloth edge (issue #125 golden 4 cm coat, PR #244
// review), nor within DrapeFibreSupport.Reach of its edge. A strand crossing that edge fades out along the segment. Returns 0 there, 1 elsewhere.
float FlattenUnderDrape(inout float3 p) {
 if(_DrapeFibreEnabled<0.5)return 1;
 float2 uv=(p.xz-_DrapeFibreRect.xy)*_DrapeFibreRect.zw;
 if(any(uv<0)||any(uv>1))return 1;
 float cloth=_DrapeFibreMap.SampleLevel(sampler_point_clamp,uv,0).r;
 if(cloth<1000){p.y=min(p.y,cloth-_DrapeFibreGap);return 0;}
 return _DrapeFibreMap.SampleLevel(sampler_linear_clamp,uv,_DrapeFibreReach).r<9990?0:1;  // cloth within about Reach (mean of the mip below Empty)
}
#endif
