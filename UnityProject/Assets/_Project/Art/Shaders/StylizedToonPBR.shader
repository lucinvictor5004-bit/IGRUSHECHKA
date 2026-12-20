Shader "ZAO/StylizedToonPBR"
{
    Properties
    {
        [Header(Base Surface)]
        _BaseMap ("Base Map (Albedo)", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1.0, 1.0, 1.0, 1.0)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0.0, 2.0)) = 1.0

        [Header(PBR Specular)]
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.0
        _Smoothness ("Smoothness", Range(0.0, 1.0)) = 0.35
        _SpecularTint ("Specular Tint", Color) = (1.0, 0.98, 0.92, 1.0)
        _SpecularStepping ("Specular Toon Sharpness", Range(0.0, 1.0)) = 0.35

        [Header(Toon Ramp and Shadow Tint)]
        _ShadowColor ("Cool/Warm Shadow Tint", Color) = (0.290, 0.365, 0.451, 1.0) // #4A5D73 cool slate
        _ShadowThreshold ("Shadow Threshold", Range(-0.5, 0.8)) = 0.12
        _ShadowSmoothness ("Shadow Smoothness", Range(0.01, 0.6)) = 0.18

        [Header(Top Down Vertical Gradient)]
        _GradientStrength ("Gradient Strength", Range(0.0, 1.0)) = 0.25
        _GradientTopColor ("Top Tint (Warm/Bright)", Color) = (1.05, 1.03, 0.98, 1.0)
        _GradientBottomColor ("Bottom Tint (Cool/Grounded)", Color) = (0.62, 0.66, 0.72, 1.0)
        _GradientMinY ("Gradient Min Y (Object)", Float) = 0.0
        _GradientMaxY ("Gradient Max Y (Object)", Float) = 1.8

        [Header(Fresnel Rim Light)]
        _RimColor ("Rim Color", Color) = (0.72, 0.84, 0.92, 1.0)
        _RimPower ("Rim Power", Range(1.0, 10.0)) = 3.5
        _RimIntensity ("Rim Intensity", Range(0.0, 1.5)) = 0.35
        _RimLightMask ("Rim Directional Mask", Range(0.0, 1.0)) = 0.35

        [Header(Emission)]
        [HDR] _EmissionColor ("Emission Color", Color) = (0.0, 0.0, 0.0, 1.0)
        _EmissionMap ("Emission Map", 2D) = "white" {}
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap);
        SAMPLER(sampler_BumpMap);
        TEXTURE2D(_EmissionMap);
        SAMPLER(sampler_EmissionMap);

        // Identical UnityPerMaterial CBUFFER across all passes for 100% SRP Batcher compatibility
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            float _BumpScale;

            half _Metallic;
            half _Smoothness;
            half4 _SpecularTint;
            half _SpecularStepping;

            half4 _ShadowColor;
            half _ShadowThreshold;
            half _ShadowSmoothness;

            half _GradientStrength;
            half4 _GradientTopColor;
            half4 _GradientBottomColor;
            float _GradientMinY;
            float _GradientMaxY;

            half4 _RimColor;
            half _RimPower;
            half _RimIntensity;
            half _RimLightMask;

            half4 _EmissionColor;
        CBUFFER_END
        ENDHLSL

        // ====================================================================
        // Pass 1: UniversalForward (Toon-PBR + Shadows + Forward+ + Fog)
        // ====================================================================
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float2 lightmapUV : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float4 tangentWS   : TEXCOORD3;
                float  objectY     : TEXCOORD4;
                float  fogFactor   : TEXCOORD5;
                #if defined(LIGHTMAP_ON)
                float2 lightmapUV  : TEXCOORD6;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = normInputs.normalWS;
                output.tangentWS = float4(normInputs.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.objectY = input.positionOS.y;
                output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);

                #if defined(LIGHTMAP_ON)
                output.lightmapUV = input.lightmapUV * unity_LightmapST.xy + unity_LightmapST.zw;
                #endif

                return output;
            }

            half3 ComputeStylizedLight(
                Light light,
                half3 albedo,
                float3 normalWS,
                float3 viewDirWS,
                half smoothness,
                half metallic,
                bool isMainLight)
            {
                half ndl = dot(normalWS, light.direction);
                half atten = light.distanceAttenuation * light.shadowAttenuation;

                // Soft 2-step toon ramp
                half ramp = smoothstep(_ShadowThreshold - _ShadowSmoothness, _ShadowThreshold + _ShadowSmoothness, ndl);
                half litFactor = ramp * atten;

                half3 diffuseColor;
                if (isMainLight)
                {
                    // Shift shadow toward cool/warm tinted shadow color instead of muddy black
                    half3 shadedTint = lerp(_ShadowColor.rgb, half3(1.0h, 1.0h, 1.0h), litFactor);
                    diffuseColor = albedo * shadedTint * light.color;
                }
                else
                {
                    diffuseColor = albedo * light.color * litFactor;
                }

                // Stylized PBR specular (Blinn-Phong with controllable toon stepping)
                float3 halfVec = normalize(light.direction + viewDirWS);
                half ndh = saturate(dot(normalWS, halfVec));
                half specPower = exp2(10.0h * smoothness + 1.0h);
                half specRaw = pow(ndh, specPower);
                half specToon = smoothstep(0.15h, 0.15h + (1.0h - _SpecularStepping) * 0.5h + 0.05h, specRaw);
                half specAmount = lerp(specRaw, specToon, _SpecularStepping) * smoothness * litFactor;

                half3 f0 = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metallic);
                half3 specColor = lerp(_SpecularTint.rgb, albedo, metallic) * (f0 + 0.35h) * specAmount * light.color;

                return diffuseColor * (1.0h - metallic * 0.5h) + specColor;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Base albedo + Top-Down vertical gradient
                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = baseSample.rgb * _BaseColor.rgb;

                float gradRange = max(_GradientMaxY - _GradientMinY, 0.001);
                half gradT = saturate((input.objectY - _GradientMinY) / gradRange);
                half3 gradTint = lerp(_GradientBottomColor.rgb, _GradientTopColor.rgb, gradT);
                albedo *= lerp(half3(1.0h, 1.0h, 1.0h), gradTint, _GradientStrength);

                // Normal mapping
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                float3 bitangentWS = cross(input.normalWS, input.tangentWS.xyz) * input.tangentWS.w;
                float3 normalWS = normalize(
                    normalTS.x * input.tangentWS.xyz +
                    normalTS.y * bitangentWS +
                    normalTS.z * input.normalWS);

                float3 viewDirWS = normalize(GetWorldSpaceViewDir(input.positionWS));

                // Main directional light with URP realtime shadows
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);

                half3 color = ComputeStylizedLight(
                    mainLight, albedo, normalWS, viewDirWS, _Smoothness, _Metallic, true);

                // Baked GI / Spherical Harmonics ambient
                #if defined(LIGHTMAP_ON)
                half3 bakedGI = SampleLightmap(input.lightmapUV, normalWS);
                #else
                half3 bakedGI = SampleSH(normalWS);
                #endif
                color += albedo * bakedGI * 0.45h;

                // Forward+ Additional Lights (flashlights, lanterns, bioluminescent accents)
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light addLight = GetAdditionalLight(lightIndex, inputData.positionWS);
                    color += ComputeStylizedLight(
                        addLight, albedo, normalWS, viewDirWS, _Smoothness, _Metallic, false);
                LIGHT_LOOP_END
                #endif

                // Fresnel Rim Light (keeps silhouettes readable at night and in heavy fog)
                half ndv = saturate(dot(normalWS, viewDirWS));
                half fresnel = pow(1.0h - ndv, _RimPower);
                half mainDirMask = lerp(1.0h, saturate(dot(normalWS, mainLight.direction) * 0.5h + 0.5h), _RimLightMask);
                half3 rimTint = _RimColor.rgb * max(bakedGI + mainLight.color * 0.35h, half3(0.25h, 0.30h, 0.38h));
                color += rimTint * fresnel * _RimIntensity * mainDirMask;

                // Emission (bioluminescence, reflective stripes, LED indicators)
                half3 emission = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb;
                color += emission;

                // URP Exponential / Linear Fog
                color = MixFog(color, input.fogFactor);

                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        // ====================================================================
        // Pass 2: ShadowCaster
        // ====================================================================
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            ShadowVaryings ShadowPassVertex(ShadowAttributes input)
            {
                ShadowVaryings output = (ShadowVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowPassFragment(ShadowVaryings input) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        // ====================================================================
        // Pass 3: DepthOnly (for _CameraDepthTexture & water shoreline foam)
        // ====================================================================
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthVaryings DepthOnlyVertex(DepthAttributes input)
            {
                DepthVaryings output = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half DepthOnlyFragment(DepthVaryings input) : SV_Target
            {
                return input.positionCS.z;
            }
            ENDHLSL
        }

        // ====================================================================
        // Pass 4: DepthNormals (for URP SSAO & edge detection)
        // ====================================================================
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing

            struct DNAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DNVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DNVaryings DepthNormalsVertex(DNAttributes input)
            {
                DNVaryings output = (DNVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 DepthNormalsFragment(DNVaryings input) : SV_Target
            {
                float3 normalWS = NormalizeNormalPerPixel(input.normalWS);
                return half4(normalWS, 0.0h);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
