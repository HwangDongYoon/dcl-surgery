// Saline in the opened abdomen, in its bowl and as it is poured (stage 10): nearly clear, seen by its unbroken shine. Display only.
Shader "DCL/StillWater"
{
    Properties { _Color("Tint and opacity", Color) = (1,1,1,0.1) _Ripple("Slope of the ripples", Float) = 0.04 _Shine("Lamp light mirrored", Float) = 0.6 _Pale("Light caught by moving water", Float) = 0 _LampCube("Lamp images", Cube) = "black" {} _LampA("Direction and angular radius of a lamp (radius 0: the cube)", Vector) = (0,1,0,0) _LampB("The second lamp", Vector) = (0,1,0,0) _Rim("Light along the edge",Float) = 1 _Deep("Colour of deep blood", Color) = (0,0,0,1) _DeepAt("Depth over which blood darkens (0: one colour)", Float) = 0 _Scatter("Reach of light sideways in blood (m)", Float) = 0 _Climb("Height of the film on tissue over the pool", Float) = 0 _ZWrite("Hides what lies deeper", Float) = 0 _Soft("Softness of the lamp images", Range(0,1)) = 0 _Break("Share of the fine waves that break them", Range(0,1)) = 1 _Clear("Depth of water that hides most (m), 0 = one opacity", Float) = 0 _Bowl("Radius and depth of the bowl that holds it (m), 0 = none", Vector) = (0,0,0,0) }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "ForwardLit" Tags { "LightMode"="UniversalForward" } Blend One OneMinusSrcAlpha ZWrite [_ZWrite] Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Assets/Surgery/Runtime/DCLLit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            half4 _Color, _Deep; float _DeepAt, _Scatter, _Climb, _Soft, _Break, _Ripple, _Shine, _Pale, _Clear, _Rim; float4 _Bowl, _LampA, _LampB; float4x4 _ToBowl; samplerCUBE _LampCube;
            struct Varyings { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float2 uv : TEXCOORD2; float2 side : TEXCOORD3; };
            Varyings vert(float4 v : POSITION, float3 n : NORMAL, float4 uv : TEXCOORD0) { Varyings o; o.uv = uv.xy; o.side = uv.zw; o.world = TransformObjectToWorld(v.xyz); o.pos = TransformWorldToHClip(o.world + GetWorldSpaceNormalizeViewDir(o.world) * _Climb); o.normal = TransformObjectToWorldNormal(n); return o; }
            // Slope of a few crossing waves, 2 to 5 cm long.
            float2 Slope(float2 p, float t)
            {
                float2 s = 0; const float3 waves[4] = { float3(130, 60, 1.1), float3(-70, 170, 1.4), float3(210, -110, 1.9), float3(40, -240, 1.7) };
                for (int i = 0; i < 4; i++) s += normalize(waves[i].xy) * cos(dot(waves[i].xy, p) + waves[i].z * t + 1.7 * sin(p.x * 41 - p.y * 53 + i)) / 4;
                return s;
            }
            // An operating lamp mirrored on a surface: the six groups of lights around its dark handle, as the lamps of the room have them. One soft disc, folded by the
            // ripples, lay on the blood like a tooth of fog (N743).
            float Lamp(float3 mirrored, float4 lamp, float3 view)
            {
                // Rippled saline: one soft glow, drawn out along the line of sight and wider than the ripples tilt it. A small disc was cut into white chips that seemed to
                // float before the wall (N903), and six groups became a litter of them.
                if (_DeepAt <= 0)
                {
                    float3 off = mirrored - lamp.xyz, far = cross(lamp.xyz, cross(float3(0, 1, 0), view)); float run = dot(off, far) / max(length(far), 1e-3);
                    return exp(-(dot(off, off) - 0.85 * run * run) / max(lamp.w * lamp.w, 1e-6));
                }
                float3 d = (mirrored - lamp.xyz) / max(lamp.w, 1e-4); if (dot(d, d) > 6) return 0;
                float3 a = normalize(cross(lamp.xyz, float3(0.1, 0, 1))), b = cross(lamp.xyz, a), away = cross(lamp.xyz, cross(float3(0, 1, 0), view));
                float2 p = float2(dot(d, a), dot(d, b)), along = float2(dot(away, a), dot(away, b)); along /= max(length(along), 1e-4);
                // Each group glows from its middle and runs out without an edge, drawn longer along the line of sight: blood is never quite still.
                // Narrow enough to stay apart: wider ones ran together to a square of fog where a ripple folds the image. Evenly white discs with an edge of their own, bent by the ripples, looked like five scraps of torn paper (N864).
                float sum = 0.04 * exp(-1.4 * dot(p, p));
                for (int k = 0; k < 6; k++)
                {
                    float2 q = p - 0.68 * float2(cos(1.0472 * k), sin(1.0472 * k)); q -= 0.25 * along * dot(q, along);
                    sum += (0.88 + 0.12 * cos(2.4 * k + 1)) * exp(-dot(q, q) / 0.018);
                }
                return saturate(sum);
            }
            half4 frag(Varyings i) : SV_Target
            {
                if (_Bowl.x > 0)
                {
                    // Only what lies inside the bowl: its wall as a curve of the depth under the rim (SurgeryWorld.BuildLavage).
                    float3 b = mul(_ToBowl, float4(i.world, 1)).xyz; float d = saturate(-b.y / _Bowl.y);
                    clip(min(_Bowl.x * (1 - 0.2 * d - 0.25 * d * d * d * d) - length(b.xz), -b.y));
                }
                float3 view = GetWorldSpaceNormalizeViewDir(i.world), n = dot(i.normal, i.normal) > 1e-6 ? normalize(i.normal) : view; n = dot(n, view) < 0 ? -n : n; float2 s = Slope(i.world.xz, _Time.y) * _Ripple; n = normalize(n + float3(s.x, 0, s.y));
                float3 mirrored = reflect(-view, n); Light sun = GetMainLight();
                half3 lit = max(0, SampleSH(n)) + sun.color * saturate(dot(n, sun.direction)) * 0.6;
                // Deeper water takes more colour; along the line where it meets the tissue it rises a little and catches light.
                half opacity = _Color.a, edge = 0, foot = 0, film = 1; half3 tint = _Color.rgb;
                if (_Clear > 0)
                {
                    float2 uv = GetNormalizedScreenSpaceUV(i.pos); float raw = SampleSceneDepth(uv);
                    #if !UNITY_REVERSED_Z
                    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1, raw);
                    #endif
                    float under = i.world.y - ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP).y;
                    // Seen from above, all that shows through the surface lies under it. A depth above it belongs to an edge in front that covers this pixel in part;
                    // the pool turned clear there and the pale wall behind shone through as a row of dots (N501). The next pixels tell the depth.
                    // Up to _Climb over the pool the tissue wears a film that thins out: the sheet is drawn that much nearer to the eye along the line of sight (N791).
                    float climb = _Climb * view.y; bool wets = climb > 0 && under <= 0 && under > -1.5 * climb; if (wets) film = smoothstep(-climb * (_DeepAt > 0 ? 0.55 + 0.6 * Slope(i.world.xz * 0.8, 0).x : 1), 0, under); // the wet edge stands higher here and lower there: even all along, it was a ruled line on the wall (N979)
                    if (under <= 0 && !wets)
                        for (int e = 0; e < 4; e++)
                        {
                            float2 at = uv + (e < 2 ? float2(e * 2 - 1, 0) : float2(0, e * 2 - 5)) / _ScreenParams.xy; float there = SampleSceneDepth(at);
                            #if !UNITY_REVERSED_Z
                            there = lerp(UNITY_NEAR_CLIP_VALUE, 1, there);
                            #endif
                            under = max(under, i.world.y - ComputeWorldSpacePosition(at, there, UNITY_MATRIX_I_VP).y);
                        }
                    // Blood does not run out to nothing where it meets the tissue: it stands there as a thin film with an edge. On a loop that lies almost level with the
                    // pool, a depth growing from zero spread the edge over a centimetre like fog (N568, N502). A pixel or two wide; the limit of 0.3 mm
                    // keeps outlines of sunken loops, where the depth jumps, from showing as bright threads.
                    float rim = saturate(under / clamp(1.5 * fwidth(under), 1e-6, 3e-4));
                    opacity *= _DeepAt > 0 ? (climb > 0 ? 1 : rim) * (1 - exp(-1.5 - max(0, under) / _Clear)) : 1 - exp(-max(0, under) / _Clear);
                    // A thin film of blood is bright red, a pool almost black.
                    if (_DeepAt > 0)
                    {
                        // Light spreads sideways in blood, so the shade follows the mean depth of its surroundings: read at one point, the rim of a sunken loop
                        // stood out as a sharp arc between red and black (N419). What rises out of the pool, a jaw or a wall, does not count.
                        float thin = exp(-max(0, under) / _DeepAt);
                        if (_Scatter > 0)
                        {
                            float2 reach = _Scatter * 0.5 * abs(UNITY_MATRIX_P[1][1]) / i.pos.w * float2(_ScreenParams.y / _ScreenParams.x, 1); float sum = thin;
                            for (int k = 0; k < 12; k++)
                            {
                                float turn = 2.399963 * k; float2 at = uv + sqrt((k + 0.5) / 12) * float2(cos(turn), sin(turn)) * reach; float there = SampleSceneDepth(at);
                                #if !UNITY_REVERSED_Z
                                there = lerp(UNITY_NEAR_CLIP_VALUE, 1, there);
                                #endif
                                float below = i.world.y - ComputeWorldSpacePosition(at, there, UNITY_MATRIX_I_VP).y; sum += below > 0 ? exp(-below / _DeepAt) : thin;
                            }
                            thin = sum / 13;
                        }
                        // Where the level nears the skin the sheet itself ends before the wall, and its outline lay there like a ruled line (N979): it runs out as a thin red film, farther here and less there.
                        float inside = i.side.y - abs(i.side.x), ragged = 0.003 + 0.0025 * Slope(i.world.xz * 1.2, 0).x; film *= smoothstep(0, ragged, inside); thin = max(thin, 0.6 * (1 - smoothstep(ragged, 3 * ragged, inside)));
                        tint = lerp(_Deep.rgb, tint, thin);
                    }
                    // The line is about two pixels wide on a flat loop and on a steep wall alike. The raised rim mirrors a lamp only where it faces one:
                    // evenly bright all round, it looked like chalk drawn on the bowel (N735), and even a faint line all round like a drawn outline (N844). Strengths by eye.
                    edge = _Rim * 0.2 * smoothstep(0.3, 0.75, Slope(i.world.xz * 1.6, _Time.y * 0.4).x) * saturate(1.5 - abs(under / max(fwidth(under), 1e-6) - 1)) * step(under, 0.004);
                    // Where the saline stands against the wall of the abdomen: a fine line of light in pieces, where the uneven rim faces a lamp, and just under it the darker foot of the rim. Without it
                    // nothing told how high the water stands, and its glow before the wall looked like steam (N930). On the loops an even line looks drawn (N735, N844), so only
                    // beyond the edge of the opening and on what stands steep. 0.6 mm to each side at least, so that it does not thin out from close up, and 1.5 mm at most: along the
                    // outline of a loop the depth jumps, and there the line broke into dashes. Evenly bright from end to end it was a taut white thread: it runs out before the ends of the cut, and
                    // where one pixel spans more than the line is wide, for there it fell into dots. Strengths by eye.
                    if (_Rim > 0)
                    {
                        float3 at = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP), up = cross(ddy(at), ddx(at)); float steep = 1 - smoothstep(0.35, 0.6, abs(up.y) / max(length(up), 1e-12));
                        float wall = steep * smoothstep(0.92, 1.02, abs(i.uv.x)) * step(1e-5, under), span = fwidth(under), wide = clamp(span, 6e-4, 1.5e-3); wall *= (1 - smoothstep(0.6, 0.92, abs(i.uv.y))) * saturate(2 - span / 1.5e-3);
                        edge = max(edge, wall * (0.02 + 0.18 * smoothstep(-0.1, 0.6, Slope(i.world.xz * 1.6, _Time.y * 0.3).x)) * saturate(1.5 - abs(under / wide - 1)));
                        foot = 0.3 * wall * saturate(under / wide - 1.5) * exp(-under / 0.004);
                    }
                }
                // The falling stream is a clear rod: its middle lets everything through, its edges and two thin threads of light show it.
                half pale = 0;
                if (_Pale > 0)
                {
                    float across = i.uv.y * 2 - 1, sway = 0.12 * sin(i.uv.x * 19 - _Time.y * 23);
                    pale = _Pale * (0.06 + smoothstep(0.6, 1, abs(across)) + 1.6 * saturate(1 - abs(across + 0.35 + sway) / 0.1) + 0.8 * saturate(1 - abs(across - 0.3 + sway) / 0.07));
                    opacity *= across * across;
                }
                half fresnel = 0.02 + 0.98 * pow(1 - saturate(dot(n, view)), 5);
                // Finer waves break the lamp images into short streaks; whole images look like petals lying on the water.
                float2 f = Slope(i.world.xz * 2.3, _Time.y * 1.7) * (0.02 + 0.4 * _Ripple) * _Break; float3 broken = reflect(-view, normalize(n + float3(f.x, 0, f.y)));
                // The cube holds a lamp in a few texels: on nearly still blood it was a square with creases (N521), so there the two lamps are worked out.
                half3 lamps = _LampA.w > 0 ? (half3)max(Lamp(broken, _LampA, view), Lamp(broken, _LampB, view)) : texCUBE(_LampCube, broken).rgb;
                // Hard-edged on still water, unlike on tissue. On blood the faint outer part of an image is red: little light there, and the blood under it shows through.
                half3 glow = _DeepAt > 0 ? lamps * lerp(half3(0.55, 0.1, 0.08), half3(1, 1, 1), smoothstep(0.15, 0.85, lamps.r)) : smoothstep(0.25 * (1 - _Soft), 0.85 + 0.15 * _Soft, lamps);
                // Between the images of the lamps a pool is no flat paint (N979): the haze of light round the lamps lies on it in slow broad waves. Strengths by eye.
                half3 calm = 0;
                if (_DeepAt > 0)
                {
                    float2 w = Slope(i.world.xz * 0.45, _Time.y * 0.35) * 0.09; float3 m = reflect(-view, normalize(n + float3(w.x, 0, w.y))), a = m - _LampA.xyz, b = m - _LampB.xyz;
                    // Red and faint, in patches: even and pale, the haze made the pool look like muddy water.
                    calm = half3(0.034, 0.008, 0.007) * exp(-min(dot(a, a), dot(b, b)) / 0.3) * (0.15 + 1.2 * smoothstep(-0.45, 0.6, Slope(i.world.xz * 0.5, _Time.y * 0.25).y));
                }
                half3 shine = calm + _Shine * glow +
                     (pale + edge) * lit + fresnel * max(0, SampleSH(mirrored));
                return half4(tint * opacity * lit + shine, saturate(opacity + fresnel + foot)) * film;
            }
            ENDHLSL
        }
    }
}
