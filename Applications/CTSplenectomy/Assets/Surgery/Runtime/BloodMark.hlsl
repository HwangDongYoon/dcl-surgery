#ifndef DCL_BLOOD_MARK_INCLUDED
#define DCL_BLOOD_MARK_INCLUDED
// The red wet mark that blood leaves on organs and fat up to the height it has reached (N544). Without it they stood out of the pooled blood washed clean.
// Display only; include after DCLLit.hlsl. No picture and no shader variant: a strength of 0 returns the surface unchanged.
//   _DCLBloodMark.x = highest level so far (world height, m), y = level now, z = strength 0..1 (0: no blood), w = depth of the uneven edge (m)
//   _DCLBloodMarkTint = light left after one film of blood, per colour
// Do not put the call behind #ifdef DCL_PASS_FORWARD in an HLSLINCLUDE block: the pass defines that name after the block, so the call is never compiled.
// Use on the final colour, before lighting: BloodMark(world, breathes, takes, o.Albedo);
//   breathes = the surface's DCL_BREATHES. The height is compared before the breathing offset, or the edge would slide over the tissue with every breath.
//   takes    = 1 on tissue that is marked. _Breathe alone does not tell: thread, clamps and the cloth under the spleen breathe too.
float4 _DCLBloodMark, _DCLBloodMarkTint;
float DCLBloodHash(float3 p) { p = frac(p * float3(0.1031, 0.1030, 0.0973)); p += dot(p, p.yzx + 33.33); return frac((p.x + p.y) * p.z); }
float DCLBloodNoise(float3 p)
{
    float3 i = floor(p), f = p - i; f = f * f * (3 - 2 * f);
    float2 a = lerp(float2(DCLBloodHash(i), DCLBloodHash(i + float3(0, 0, 1))), float2(DCLBloodHash(i + float3(1, 0, 0)), DCLBloodHash(i + float3(1, 0, 1))), f.x);
    float2 b = lerp(float2(DCLBloodHash(i + float3(0, 1, 0)), DCLBloodHash(i + float3(0, 1, 1))), float2(DCLBloodHash(i + float3(1, 1, 0)), DCLBloodHash(i + float3(1, 1, 1))), f.x);
    a = lerp(a, b, f.y); return lerp(a.x, a.y, f.z);
}
void BloodMark(float3 world, float breathes, float takes, inout half3 albedo)
{
    float3 q = fwidth(world); float pixel = max(q.x, max(q.y, q.z)); // outside the branch
    float3 p = world - DCLBreathOffset(world) * breathes; float edge = max(_DCLBloodMark.w, 1e-4), above = p.y - _DCLBloodMark.x;
    [branch] if (_DCLBloodMark.z * takes <= 0 || above > edge) return;
    float fine = saturate(2 - pixel / 0.0015); // patches smaller than a few pixels give way to their mean, so nothing flickers from afar
    float wide = DCLBloodNoise(p / 0.011), small = lerp(0.5, DCLBloodNoise(p / 0.0032 + 7.7), fine);
    above += edge * (1.4 * wide + 0.6 * small - 1); float soft = max(0.003, pixel); // a sharper edge looked like a patch laid on the bowel
    float cover = 1 - smoothstep(-soft, soft, above);
    // Thick just over the blood, thin where it has run off.
    float height = saturate((p.y - _DCLBloodMark.y) / max(_DCLBloodMark.x - _DCLBloodMark.y, 0.004));
    float film = cover * _DCLBloodMark.z * takes * lerp(1.2, 0.4, height) * (0.55 + 0.6 * wide + 0.3 * small);
    albedo *= (half3)pow(max(_DCLBloodMarkTint.rgb, 1e-3), film); // the gloss stays: organs are wet already, and a glossier liver mirrored the lamps in white sheets
}
#endif
