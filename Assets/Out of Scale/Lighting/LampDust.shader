// Floating dust motes lit by the level's lamps: a soft additive dot that only shows where a lamp's light reaches it
// (respecting that lamp's shadows, so dust behind a wall stays dark), brighter when looking toward the lamp,
// as dust in a light sparkles most when back-lit. Unlit dust in a dark room is invisible.
Shader "Out of Scale/Lamp Dust"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1, 0.88, 0.68, 1)
        _Intensity ("Light To Brightness", Range(0, 1)) = 0.06
        _Cap ("Brightest", Range(0.5, 10)) = 3
        _Scattering ("Toward-Light Boost", Range(0, 6)) = 2
        _Ambient ("Glow Without Light", Range(0, 0.2)) = 0.01
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+20" "IgnoreProjector" = "True" }
        Pass
        {
            Name "LampDust"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity, _Cap, _Scattering, _Ambient;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half r = length(i.uv * 2.0 - 1.0);
                half spot = saturate(1.0 - r);
                spot *= spot;
                if (spot <= 0.0h) discard;

                float3 rayWS = normalize(i.positionWS - _WorldSpaceCameraPos);
                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);

                half3 lit = 0;
                uint count = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS, half4(1, 1, 1, 1));
                    // l.direction points from the mote to the lamp: looking along it means the mote is back-lit
                    half phase = 0.5h + _Scattering * pow(saturate(dot(rayWS, l.direction) * 0.5h + 0.5h), 6.0h);
                    lit += l.color * (l.distanceAttenuation * l.shadowAttenuation * phase);
                LIGHT_LOOP_END

                lit *= _Intensity;
                lit = lit / (1.0h + max(lit.r, max(lit.g, lit.b)) / _Cap);   // the closest motes glow, they don't blow out
                lit += _Ambient;
                return half4(_Color.rgb * i.color.rgb * lit * (i.color.a * spot), 0);
            }
            ENDHLSL
        }
    }
}
