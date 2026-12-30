#ifndef DCL_CLOSE_DETAIL_INCLUDED
#define DCL_CLOSE_DETAIL_INCLUDED
// Fine surface for close views: relief, tone and gloss of a few tenths of a millimetre to a centimetre, read from a tiling picture
// (tools/close_detail/tiles.py: red, green = slope, blue = tone, alpha = gloss, 0.5 = none). Its mipmaps average all of it away with distance, so it
// neither flickers nor needs a fade. Needs no shader variant: a size of 0 switches it off. Display only; include after DCLLit.hlsl.
//   size.x = width of the picture in metres, size.y = mean square slope of the picture (printed by the script)
//   form   = shares of the relief, the tone and the gloss
// Use: CloseDetail d = CloseDetailAt(_SkinDetail, p, n, size, form); dclNormalTilt += d.tilt; o.Albedo *= d.tone; o.Smoothness = CloseGloss(o.Smoothness, d);
struct CloseDetail { float3 tilt; float tone, gloss, lost; };
CloseDetail CloseDetailNone() { CloseDetail d; d.tilt = 0; d.tone = 1; d.gloss = 1; d.lost = 0; return d; }
CloseDetail CloseDetailFrom(float3 tilt, float2 marks, float pixel, float4 size, float4 form)
{
    CloseDetail d; d.tilt = -form.x * tilt; d.tone = 1 + form.y * (2 * marks.x - 1); d.gloss = 1 + form.z * (2 * marks.y - 1);
    // Relief finer than a pixel no longer turns the light by itself: it widens the highlight instead, or the surface would grow shinier with distance.
    float far = 64 * pixel / size.x; far *= far; d.lost = form.x * form.x * size.y * far / (1 + far); return d;
}
// p = place on the surface in metres and n = its normal, both in one frame that MOVES WITH the surface (the rest position on an organ that is
// pulled), or the picture slides over it. The tilt comes back in that frame.
CloseDetail CloseDetailAt(sampler2D tile, float3 p, float3 n, float4 size, float4 form)
{
    float3 dx = ddx(p), dy = ddy(p); float pixel = max(length(dx), length(dy));
    [branch] if (size.x <= 0 || pixel * 16 > size.x) return CloseDetailNone();
    float3 w = n * n; w *= w; w /= max(w.x + w.y + w.z, 1e-6); w = max(w - 0.03, 0); w /= w.x + w.y + w.z; // one or two of the three directions nearly everywhere
    p /= size.x; dx /= size.x; dy /= size.x; float3 tilt = 0; float2 marks = 0;
    [branch] if (w.x > 0) { float4 k = tex2Dgrad(tile, p.yz, dx.yz, dy.yz); tilt.yz += w.x * (2 * k.xy - 1); marks += w.x * k.zw; }
    [branch] if (w.y > 0) { float4 k = tex2Dgrad(tile, p.xz + 0.37, dx.xz, dy.xz); tilt.xz += w.y * (2 * k.xy - 1); marks += w.y * k.zw; }
    [branch] if (w.z > 0) { float4 k = tex2Dgrad(tile, p.xy + 0.71, dx.xy, dy.xy); tilt.xy += w.z * (2 * k.xy - 1); marks += w.z * k.zw; }
    return CloseDetailFrom(tilt, marks, pixel, size, form);
}
// The same for a rigid part (steel, N428): the place is taken along the part's own axes in metres, so the brushing turns with the tool. World space in and out.
CloseDetail CloseDetailRigid(sampler2D tile, float3 position, float3 n, float4 size, float4 form)
{
    float3x3 m = (float3x3)unity_ObjectToWorld; float3 scale = max(float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22)), 1e-6);
    CloseDetail d = CloseDetailAt(tile, mul(unity_WorldToObject, float4(position, 1)).xyz * scale, normalize(mul(n, m) / scale), size, form);
    d.tilt = mul(m, d.tilt / scale); return d;
}
// The same for a mesh with texture coordinates: uv counts widths of the picture, position and n are in world space. No tangents needed.
CloseDetail CloseDetailUV(sampler2D tile, float2 uv, float3 position, float3 n, float4 size, float4 form)
{
    float2 across = ddx(uv), down = ddy(uv); float pixel = max(length(across), length(down)) * size.x;
    [branch] if (size.x <= 0 || pixel * 16 > size.x) return CloseDetailNone();
    float4 k = tex2Dgrad(tile, uv, across, down); float2 slope = (2 * k.xy - 1) * size.x;
    float3 sx = ddx(position), sy = ddy(position), r1 = cross(sy, n), r2 = cross(n, sx); float area = dot(sx, r1);
    float3 tilt = abs(area) > 1e-14 ? (dot(slope, across) * r1 + dot(slope, down) * r2) / area : 0;
    return CloseDetailFrom(tilt, k.zw, pixel, size, form);
}
float CloseGloss(float smoothness, CloseDetail d)
{
    float rough = 1 - saturate(smoothness * d.gloss); rough *= rough; return 1 - sqrt(sqrt(rough * rough + d.lost));
}
#endif
