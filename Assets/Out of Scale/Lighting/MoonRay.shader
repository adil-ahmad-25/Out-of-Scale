// Fake volumetric light shaft drawn on a stretched cube (object-space Y runs along the beam: -0.5 floor, +0.5 sky).
// The glow comes from how close each view ray passes to the beam's axis, so there are no box edges. On top of that:
// streaks along the beam (the roof's ribs and uneven dust), brighter when looking toward the moon (forward
// scattering, as real haze does), and slowly drifting dust density.
Shader "Out of Scale/Moon Ray"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.35, 0.45, 0.7, 1)
        _Intensity ("Intensity", Range(0, 4)) = 0.6
        _EdgeSoftness ("Edge Softness", Range(0.5, 8)) = 1.6
        _TopFade ("Top Fade", Range(0.01, 0.5)) = 0.12
        _BottomFade ("Bottom Fade", Range(0.01, 1)) = 0.45
        _StreakScale ("Streak Scale", Float) = 9
        _StreakAmount ("Streak Amount", Range(0, 1)) = 0.6
        _Scattering ("Toward-Moon Boost", Range(0, 4)) = 1.5
        _DustScale ("Dust Scale", Float) = 0.35
        _DustAmount ("Dust Amount", Range(0, 1)) = 0.35
        _DustSpeed ("Dust Speed", Float) = 0.15
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+10" "IgnoreProjector" = "True" }
        Pass
        {
            Name "MoonRay"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Front

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity, _EdgeSoftness, _TopFade, _BottomFade, _StreakScale, _StreakAmount, _Scattering;
                half _DustScale, _DustAmount, _DustSpeed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            float hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float noise(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash(i), hash(i + float3(1,0,0)), f.x), lerp(hash(i + float3(0,1,0)), hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(hash(i + float3(0,0,1)), hash(i + float3(1,0,1)), f.x), lerp(hash(i + float3(0,1,1)), hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            half4 frag(Varyings i) : SV_Target
            {
                // Closest approach of this pixel's view ray to the beam axis (back faces are drawn, so the camera can be inside)
                float3 camOS = TransformWorldToObject(_WorldSpaceCameraPos);
                float3 rayOS = TransformWorldToObject(i.positionWS) - camOS;
                float2 p = camOS.xz, v = rayOS.xz;
                float vv = max(dot(v, v), 1e-6);
                float t = clamp(-dot(p, v) / vv, -4.0, 4.0);         // looking straight along the beam: keep it finite
                float dist = abs(p.x * v.y - p.y * v.x) * rsqrt(vv); // 0 on the axis, 0.5 at the box side
                float2 nearest = p + v * t;                          // where across the beam that point is
                float along = saturate(camOS.y + rayOS.y * t + 0.5); // 0 floor, 1 sky

                half core = pow(saturate(1.0 - dist * 2.0), _EdgeSoftness);
                half ends = smoothstep(0.0, _BottomFade, along) * smoothstep(1.0, 1.0 - _TopFade, along);

                // Streaks: noise that barely changes along the beam, so it reads as parallel strands of light
                half streak = noise(float3(nearest * _StreakScale, along * 1.5)) * 0.65 + noise(float3(nearest * _StreakScale * 2.3, along * 3.0 + 7.0)) * 0.35;
                streak = lerp(1.0, saturate(streak * 1.8 - 0.25) * 1.6, _StreakAmount);

                // Looking toward the moon (up the beam) makes haze glow far more than looking across it
                float3 rayWS = normalize(i.positionWS - _WorldSpaceCameraPos);
                float3 towardMoon = normalize(TransformObjectToWorldDir(float3(0, 1, 0)));
                half phase = 0.55 + _Scattering * pow(saturate(dot(rayWS, towardMoon) * 0.5 + 0.5), 5.0);

                half dust = noise(i.positionWS * _DustScale + float3(0, -_Time.y * _DustSpeed, _Time.y * _DustSpeed * 0.5));
                dust = lerp(1.0, 0.4 + dust * 1.2, _DustAmount);

                // fade the beam where it passes right by the camera: standing in a shaft shouldn't fog the whole view
                float3 closestWS = TransformObjectToWorld(camOS + rayOS * max(t, 0.0));
                half nearFade = smoothstep(0.6, 3.0, distance(closestWS, _WorldSpaceCameraPos));
                // camera inside this beam's volume: only a trace of it, the dust motes carry the effect
                float edgeOS = max(abs(camOS.x), abs(camOS.z));
                half inside = (abs(camOS.y) < 0.5) ? smoothstep(0.25, 0.55, edgeOS) : 1.0;
                nearFade *= lerp(0.08, 1.0, inside);
                float3 col = _Color.rgb * _Intensity * core * ends * streak * phase * dust * nearFade;
                col = (any(isnan(col)) || any(isinf(col))) ? 0 : max(col, 0);   // never feed NaN/inf to bloom (black holes)
                return half4(col, 0);
            }
            ENDHLSL
        }
    }
}
