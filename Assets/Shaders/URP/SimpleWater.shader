// Lightweight URP stand-in for HDRP's Water System (which has no URP equivalent).
// Flat transparent surface: procedural scrolling wave normals, depth-based colour/opacity, sun glint, sky reflection.
// Needs "Depth Texture" enabled on the URP asset for the depth tint; without it the surface uses the deep colour.
Shader "OutOfScale/URP Simple Water"
{
    Properties
    {
        _ShallowColor("Shallow Colour", Color) = (0.0, 0.53, 0.78, 1)
        _DeepColor("Deep Colour", Color) = (0.1, 0.49, 0.54, 1)
        _AbsorptionDistance("Absorption Distance (m)", Float) = 2.75
        _ShallowAlpha("Shallow Opacity", Range(0, 1)) = 0.35
        _DeepAlpha("Deep Opacity", Range(0, 1)) = 0.92
        _Smoothness("Smoothness", Range(0, 1)) = 0.95
        _WaveScale("Wave Length (m)", Float) = 2
        _WaveStrength("Wave Normal Strength", Range(0, 1)) = 0.25
        _WaveSpeed("Wave Speed", Float) = 0.8
        _ReflectionStrength("Reflection Strength", Range(0, 1)) = 0.8
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _AbsorptionDistance;
                half _ShallowAlpha;
                half _DeepAlpha;
                half _Smoothness;
                float _WaveScale;
                half _WaveStrength;
                float _WaveSpeed;
                half _ReflectionStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float eyeDepth : TEXCOORD1;
                half fogFactor : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.eyeDepth = -positions.positionVS.z;
                output.fogFactor = ComputeFogFactor(positions.positionCS.z);
                return output;
            }

            // Slope of one sine wave travelling along dir
            float2 WaveSlope(float2 p, float2 dir, float wavelength, float amplitude, float time)
            {
                float k = TWO_PI / wavelength;
                float phase = dot(dir, p) * k + time * sqrt(9.8 * k);
                return dir * (amplitude * k * cos(phase));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 p = input.positionWS.xz;
                float t = _Time.y * _WaveSpeed;
                float L = max(_WaveScale, 0.01);

                float2 slope = WaveSlope(p, normalize(float2(1.0, 0.35)), L, 0.05 * L, t)
                             + WaveSlope(p, normalize(float2(-0.6, 1.0)), L * 0.61, 0.04 * L, t)
                             + WaveSlope(p, normalize(float2(0.2, -1.0)), L * 0.37, 0.025 * L, t)
                             + WaveSlope(p, normalize(float2(-1.0, -0.4)), L * 0.23, 0.015 * L, t);
                float3 normalWS = normalize(float3(-slope.x * _WaveStrength, 1.0, -slope.y * _WaveStrength));

                // Depth of water behind this pixel, from the opaque depth buffer
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float sceneEyeDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float waterDepth = max(sceneEyeDepth - input.eyeDepth, 0.0);
                half depthT = saturate(waterDepth / max(_AbsorptionDistance, 0.01));

                half3 waterColor = lerp(_ShallowColor.rgb, _DeepColor.rgb, depthT);
                half alpha = lerp(_ShallowAlpha, _DeepAlpha, depthT);

                float3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                Light mainLight = GetMainLight();
                half NdotL = saturate(dot(normalWS, mainLight.direction));
                half3 ambient = SampleSH(normalWS);
                half3 diffuse = waterColor * (ambient + mainLight.color * NdotL * 0.5);

                half perceptualRoughness = 1.0 - _Smoothness;
                half3 reflection = GlossyEnvironmentReflection(reflect(-viewDirWS, normalWS), perceptualRoughness, 1.0);
                half fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(normalWS, viewDirWS)), 5.0);

                half3 halfDir = normalize(mainLight.direction + viewDirWS);
                half shininess = exp2(10.0 * _Smoothness + 1.0);
                half3 specular = mainLight.color * pow(saturate(dot(normalWS, halfDir)), shininess) * _Smoothness;

                half3 color = lerp(diffuse, reflection, fresnel * _ReflectionStrength) + specular;
                alpha = saturate(max(alpha, fresnel * _ReflectionStrength) + Luminance(specular));

                color = MixFog(color, input.fogFactor);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
