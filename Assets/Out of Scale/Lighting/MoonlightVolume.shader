// Volumetric moonlight inside a box: marches each view ray through the box and gathers light scattered by the
// air and dust, only where the moonlight really reaches (the main light's shadow map), so shafts take the exact
// shape of the window and its bars and blend into the room with no edges. Stops at walls and objects (scene depth).
// Light source: the main light (the moon), or a spotlight given per box (_UseSpot = 1, set by MoonlightVolumeSource).
// Box space: local Z runs along the light into the room (-0.5 = window side), X and Y across it.
Shader "Out of Scale/Moonlight Volume"
{
    Properties
    {
        _Color ("Tint", Color) = (0.75, 0.82, 1, 1)
        _Intensity ("Intensity", Float) = 1
        _Density ("Density (per metre)", Float) = 0.06
        _Anisotropy ("Forward scattering", Range(0, 0.95)) = 0.6
        _Steps ("Steps", Range(8, 64)) = 28
        _EdgeFade ("Edge fade (box fraction)", Range(0.01, 0.5)) = 0.18
        _Falloff ("Fade into the room (m)", Float) = 9
        _NoiseScale ("Dust scale", Float) = 0.6
        _NoiseAmount ("Dust variation", Range(0, 1)) = 0.55
        _NoiseSpeed ("Dust drift", Float) = 0.08
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+5" "IgnoreProjector" = "True" }
        Pass
        {
            Name "MoonlightVolume"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest Always
            Cull Front

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Intensity, _Density, _Anisotropy, _Steps, _EdgeFade, _Falloff, _NoiseScale, _NoiseAmount, _NoiseSpeed;
            CBUFFER_END
            // per box (MaterialPropertyBlock): spotlight source and the box length in metres
            float _UseSpot, _BoxLength;
            float4 _SpotPos, _SpotDir, _SpotCos, _SpotColor;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            float Hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float Noise(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1,0,0)), f.x), lerp(Hash(i + float3(0,1,0)), Hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0,0,1)), Hash(i + float3(1,0,1)), f.x), lerp(Hash(i + float3(0,1,1)), Hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            // Henyey-Greenstein: haze glows far more when looking toward the light
            float Phase(float mu, float g) { float g2 = g * g; return (1 - g2) / (4 * PI * pow(max(1 + g2 - 2 * g * mu, 1e-4), 1.5)); }

            half4 frag(Varyings i) : SV_Target
            {
                float3 cam = _WorldSpaceCameraPos;
                float3 dir = normalize(i.positionWS - cam);

                // where the view ray is inside the box (object space; t stays in world metres)
                float3 ro = TransformWorldToObject(cam);
                float3 rd = mul((float3x3)GetWorldToObjectMatrix(), dir);
                float3 inv = 1.0 / (abs(rd) > 1e-6 ? rd : 1e-6);
                float3 t0 = (-0.5 - ro) * inv, t1 = (0.5 - ro) * inv;
                float3 tn = min(t0, t1), tf = max(t0, t1);
                float tEnter = max(max(max(tn.x, tn.y), tn.z), 0);
                float tExit = min(min(tf.x, tf.y), tf.z);

                // stop at the first wall or object in the way
                float2 uv = i.positionCS.xy / _ScaledScreenParams.xy;
                float eye = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                float3 camFwd = -UNITY_MATRIX_V[2].xyz;
                tExit = min(tExit, eye / max(dot(dir, camFwd), 1e-3));
                if (tExit <= tEnter) return 0;

                int steps = (int)_Steps;
                float dt = (tExit - tEnter) / steps;
                float jitter = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))) + _Time.y * 0.61803);

                Light main = GetMainLight();
                float3 lightDir = _UseSpot > 0.5 ? 0 : main.direction;
                float3 lightCol = _UseSpot > 0.5 ? _SpotColor.rgb : main.color;
                float3 drift = float3(0.3, -1, 0.5) * _Time.y * _NoiseSpeed;

                float3 sum = 0;
                [loop] for (int s = 0; s < steps; s++)
                {
                    float3 p = cam + dir * (tEnter + (s + jitter) * dt);
                    float3 pOS = TransformWorldToObject(p);
                    // soft box sides and ends: no visible edges
                    float side = saturate((0.5 - max(abs(pOS.x), abs(pOS.y))) / _EdgeFade);
                    float ends = saturate((0.5 - abs(pOS.z)) / (_EdgeFade * 0.5));
                    // thins out with distance into the room
                    float into = (pOS.z + 0.5) * _BoxLength;
                    float fall = exp(-into / max(_Falloff, 0.1));

                    float lit; float3 L;
                    if (_UseSpot > 0.5)
                    {
                        float3 toLight = _SpotPos.xyz - p;
                        float d = length(toLight);
                        L = toLight / d;
                        float cone = smoothstep(_SpotCos.x, _SpotCos.y, dot(-L, _SpotDir.xyz));
                        lit = cone;
                    }
                    else
                    {
                        L = lightDir;
                        lit = MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                    }
                    float dust = lerp(1, Noise(p * _NoiseScale + drift) * 2, _NoiseAmount);
                    float w = lit * side * ends * fall * dust;
                    sum += w * Phase(dot(dir, L), _Anisotropy) * dt;
                }

                float3 col = sum * _Density * lightCol * _Color.rgb * _Intensity * 4 * PI;
                col = (any(isnan(col)) || any(isinf(col))) ? 0 : max(col, 0);
                return half4(col, 0);
            }
            ENDHLSL
        }
    }
}
