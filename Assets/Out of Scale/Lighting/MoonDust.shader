// Floating dust motes for particle systems: a soft additive dot tinted by the particle's colour, brighter when
// looking toward the moon (dust in a light beam sparkles most when back-lit).
Shader "Out of Scale/Moon Dust"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (0.8, 0.88, 1, 1)
        _Intensity ("Intensity", Range(0, 8)) = 1.5
        _MoonDir ("Toward Moon (world)", Vector) = (0, 1, 0, 0)
        _Scattering ("Toward-Moon Boost", Range(0, 6)) = 2.5
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+20" "IgnoreProjector" = "True" }
        Pass
        {
            Name "MoonDust"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity, _Scattering;
                float4 _MoonDir;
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
                half dot1 = saturate(1.0 - r);
                dot1 *= dot1;
                float3 rayWS = normalize(i.positionWS - _WorldSpaceCameraPos);
                half phase = 0.4 + _Scattering * pow(saturate(dot(rayWS, normalize(_MoonDir.xyz)) * 0.5 + 0.5), 6.0);
                return half4(_Color.rgb * i.color.rgb * (i.color.a * dot1 * _Intensity * phase), 0);
            }
            ENDHLSL
        }
    }
}
