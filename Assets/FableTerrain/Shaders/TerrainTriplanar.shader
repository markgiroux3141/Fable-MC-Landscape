// Triplanar terrain shader for marching cubes meshes (which have no UVs).
// Textures are projected along the three world axes and blended by the normal;
// grass covers flat ground, rock fades in on steep slopes.
Shader "FableTerrain/Triplanar"
{
    Properties
    {
        _GrassTex ("Grass (flat ground)", 2D) = "white" {}
        _RockTex ("Rock (steep slopes)", 2D) = "gray" {}
        _TexScale ("Texture World Scale", Float) = 4.0
        _SlopeStart ("Rock Blend Start (0=flat 1=vertical)", Range(0, 1)) = 0.35
        _SlopeEnd ("Rock Blend End", Range(0, 1)) = 0.6
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassTex);
            SAMPLER(sampler_GrassTex);
            TEXTURE2D(_RockTex);
            SAMPLER(sampler_RockTex);

            CBUFFER_START(UnityPerMaterial)
                float _TexScale;
                float _SlopeStart;
                float _SlopeEnd;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half3 SampleGrass(float3 p, float3 weights)
            {
                half3 x = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, p.zy / _TexScale).rgb;
                half3 y = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, p.xz / _TexScale).rgb;
                half3 z = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, p.xy / _TexScale).rgb;
                return x * weights.x + y * weights.y + z * weights.z;
            }

            half3 SampleRock(float3 p, float3 weights)
            {
                half3 x = SAMPLE_TEXTURE2D(_RockTex, sampler_RockTex, p.zy / _TexScale).rgb;
                half3 y = SAMPLE_TEXTURE2D(_RockTex, sampler_RockTex, p.xz / _TexScale).rgb;
                half3 z = SAMPLE_TEXTURE2D(_RockTex, sampler_RockTex, p.xy / _TexScale).rgb;
                return x * weights.x + y * weights.y + z * weights.z;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 normalWS = normalize(input.normalWS);

                // Triplanar blend weights, sharpened so projections don't smear.
                float3 weights = pow(abs(normalWS), 4.0);
                weights /= (weights.x + weights.y + weights.z);

                half3 grass = SampleGrass(input.positionWS, weights);
                half3 rock = SampleRock(input.positionWS, weights);

                // 0 = flat ground, 1 = vertical wall / overhang.
                float slope = 1.0 - saturate(normalWS.y);
                half3 albedo = lerp(grass, rock, smoothstep(_SlopeStart, _SlopeEnd, slope));

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half3 lighting = mainLight.color * mainLight.shadowAttenuation *
                                 saturate(dot(normalWS, mainLight.direction));
                half3 ambient = SampleSH(normalWS);

                return half4(albedo * (lighting + ambient), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                positionWS = ApplyShadowBias(positionWS, normalWS, _LightDirection);
                output.positionCS = TransformWorldToHClip(positionWS);
                #if UNITY_REVERSED_Z
                    output.positionCS.z = min(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    output.positionCS.z = max(output.positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
}
