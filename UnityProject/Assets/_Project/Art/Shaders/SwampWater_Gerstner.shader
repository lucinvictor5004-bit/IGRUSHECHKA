Shader "ZAO/SwampWater_Gerstner"
{
    Properties
    {
        [Header(Colors)]
        _ShallowColor ("Shallow Color", Color) = (0.180, 0.349, 0.333, 0.82) // #2E5955
        _DeepColor ("Deep Color", Color) = (0.055, 0.141, 0.157, 0.98)       // #0E2428
        _DepthFadeDistance ("Depth Fade Distance", Range(0.5, 25.0)) = 6.5

        [Header(Shoreline and Crest Foam)]
        _FoamColor ("Foam Color", Color) = (0.851, 0.910, 0.839, 1.0)        // #D9E8D6
        _FoamDistance ("Shore Foam Distance", Range(0.1, 5.0)) = 1.35
        _FoamScale ("Foam Pattern Scale", Range(0.2, 5.0)) = 1.6
        _FoamSpeed ("Foam Scroll Speed", Range(0.0, 2.0)) = 0.45
        _FoamCutoff ("Foam Sharpness Cutoff", Range(0.1, 0.9)) = 0.48
        _CrestFoamThreshold ("Wave Crest Foam Height", Range(0.05, 1.5)) = 0.38
        _CrestFoamIntensity ("Wave Crest Foam Intensity", Range(0.0, 1.0)) = 0.35

        [Header(Surface Ripples and Specular)]
        _RippleScale ("Ripple Scale", Range(0.1, 4.0)) = 0.75
        _RippleSpeed ("Ripple Speed", Range(0.0, 2.0)) = 0.35
        _RippleStrength ("Ripple Normal Strength", Range(0.0, 0.5)) = 0.14
        _Smoothness ("Specular Smoothness", Range(8.0, 256.0)) = 72.0
        _SpecularIntensity ("Specular Intensity", Range(0.0, 2.0)) = 0.65

        [Header(Fresnel)]
        _FresnelColor ("Fresnel Sky Tint", Color) = (0.62, 0.76, 0.78, 1.0)
        _FresnelPower ("Fresnel Power", Range(1.0, 8.0)) = 4.0
        _FresnelIntensity ("Fresnel Intensity", Range(0.0, 1.5)) = 0.55

        [Header(Wave Sync)]
        [Toggle] _UseGlobalWaveParams ("Use Global Wave Time & Storm", Float) = 1.0
        _StormIntensity ("Local Storm Intensity", Range(0.0, 1.0)) = 0.25
        _WaveTimeScale ("Local Time Scale", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "SwampWaterForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "WaterWaves.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _DepthFadeDistance;

                half4 _FoamColor;
                float _FoamDistance;
                float _FoamScale;
                float _FoamSpeed;
                float _FoamCutoff;
                float _CrestFoamThreshold;
                float _CrestFoamIntensity;

                float _RippleScale;
                float _RippleSpeed;
                float _RippleStrength;
                float _Smoothness;
                float _SpecularIntensity;

                half4 _FresnelColor;
                float _FresnelPower;
                float _FresnelIntensity;

                float _UseGlobalWaveParams;
                float _StormIntensity;
                float _WaveTimeScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float  waveHeight  : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
                float  waveTime    : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Fast, smooth procedural value noise (no photo-noise grain, stylized painterly blobs)
            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float StylizedNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);

                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));

                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float3 ComputeRippleNormalOffset(float2 worldXZ, float t)
            {
                float2 uv1 = worldXZ * _RippleScale + float2(t * _RippleSpeed, t * _RippleSpeed * 0.65);
                float2 uv2 = worldXZ * (_RippleScale * 1.65) - float2(t * _RippleSpeed * 0.8, -t * _RippleSpeed * 0.5);

                float n1 = StylizedNoise(uv1);
                float n2 = StylizedNoise(uv2);
                float n1x = StylizedNoise(uv1 + float2(0.15, 0.0));
                float n1z = StylizedNoise(uv1 + float2(0.0, 0.15));
                float n2x = StylizedNoise(uv2 + float2(0.15, 0.0));
                float n2z = StylizedNoise(uv2 + float2(0.0, 0.15));

                float dx = ((n1x - n1) + (n2x - n2)) * _RippleStrength;
                float dz = ((n1z - n1) + (n2z - n2)) * _RippleStrength;

                return float3(-dx, 0.0, -dz);
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);

                float useGlobal = step(0.5, _UseGlobalWaveParams) * step(0.0001, abs(_ZaoWaveTime));
                float waveTime = lerp(_Time.y * _WaveTimeScale, _ZaoWaveTime, useGlobal);
                float storm = lerp(_StormIntensity, _ZaoStormIntensity, useGlobal);

                float3 displacement;
                float3 waveNormal;
                SampleGerstnerWaves(posWS.xz, waveTime, storm, displacement, waveNormal);

                posWS += displacement;

                output.positionWS = posWS;
                output.positionCS = TransformWorldToHClip(posWS);
                output.normalWS = waveNormal;
                output.waveHeight = displacement.y;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                output.waveTime = waveTime;

                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);

                // Scene depth vs water surface depth
                float rawSceneDepth = SampleSceneDepth(screenUV);
                float sceneEyeDepth = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
                float surfaceEyeDepth = -TransformWorldToView(input.positionWS).z;
                float waterDepth = max(0.0, sceneEyeDepth - surfaceEyeDepth);

                // Depth-based color blend (Shallow #2E5955 -> Deep #0E2428)
                float depthFactor = saturate(1.0 - exp(-waterDepth / max(_DepthFadeDistance, 0.001)));
                half4 waterColor = lerp(_ShallowColor, _DeepColor, depthFactor);

                // Perturb Gerstner normal with stylized surface ripples
                float3 rippleOffset = ComputeRippleNormalOffset(input.positionWS.xz, input.waveTime);
                float3 normalWS = normalize(input.normalWS + rippleOffset);
                float3 viewDirWS = normalize(GetWorldSpaceViewDir(input.positionWS));

                // Main directional light (Sun / Moon)
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half mainShadow = lerp(0.55h, 1.0h, mainLight.shadowAttenuation);

                // Soft stylized diffuse + ambient
                half ndl = saturate(dot(normalWS, mainLight.direction));
                half stylizedDiffuse = lerp(0.42h, 1.0h, smoothstep(0.0h, 0.65h, ndl));
                half3 ambient = SampleSH(normalWS);

                // Stylized specular highlight (Sea of Thieves / Dredge crisp glint)
                float3 halfVec = normalize(mainLight.direction + viewDirWS);
                float ndh = saturate(dot(normalWS, halfVec));
                float specRaw = pow(ndh, _Smoothness);
                half specStylized = smoothstep(0.18, 0.65, specRaw) * _SpecularIntensity * mainLight.shadowAttenuation;
                half3 specular = mainLight.color * specStylized;

                // Forward+ Additional Lights (player flashlights, boat lantern, bioluminescent fish)
                half3 additionalLighting = half3(0.0h, 0.0h, 0.0h);
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalizedScreenSpaceUV = screenUV;

                uint pixelLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light addLight = GetAdditionalLight(lightIndex, inputData.positionWS);
                    half addNdl = saturate(dot(normalWS, addLight.direction));
                    float3 addHalf = normalize(addLight.direction + viewDirWS);
                    half addSpec = pow(saturate(dot(normalWS, addHalf)), _Smoothness * 0.5) * 0.5h;
                    half atten = addLight.distanceAttenuation * addLight.shadowAttenuation;
                    additionalLighting += addLight.color * (addNdl * 0.35h + addSpec) * atten;
                LIGHT_LOOP_END
                #endif

                // Fresnel sky sheen
                half ndv = saturate(dot(normalWS, viewDirWS));
                half fresnel = pow(1.0h - ndv, _FresnelPower) * _FresnelIntensity;

                // Stylized shoreline foam (crisp hand-painted edge via depth diff + scrolling noise)
                float2 foamUV1 = input.positionWS.xz * _FoamScale + float2(input.waveTime * _FoamSpeed, input.waveTime * _FoamSpeed * 0.4);
                float2 foamUV2 = input.positionWS.xz * (_FoamScale * 0.7) - float2(input.waveTime * _FoamSpeed * 0.6, input.waveTime * _FoamSpeed * 0.3);
                float foamNoise = (StylizedNoise(foamUV1) + StylizedNoise(foamUV2)) * 0.5;

                float shoreMask = 1.0 - saturate(waterDepth / max(_FoamDistance, 0.001));
                float shoreEdge = shoreMask * (0.65 + 0.7 * foamNoise);
                half shoreFoam = smoothstep(_FoamCutoff, _FoamCutoff + 0.08, shoreEdge);

                // Subtle wave crest foam during storm
                float crestFactor = saturate((input.waveHeight - _CrestFoamThreshold) * 2.5);
                half crestFoam = smoothstep(0.45, 0.65, crestFactor * foamNoise * 1.4) * _CrestFoamIntensity;

                half totalFoam = saturate(shoreFoam + crestFoam);

                // Compose final color
                half3 litWater = waterColor.rgb * (ambient * 0.65h + mainLight.color * stylizedDiffuse * mainShadow)
                               + specular
                               + additionalLighting;

                litWater = lerp(litWater, _FresnelColor.rgb * (ambient + mainLight.color * 0.5h), saturate(fresnel));

                half3 litFoam = _FoamColor.rgb * (ambient * 0.75h + mainLight.color * mainShadow * 0.85h + additionalLighting * 0.5h);
                half3 finalRGB = lerp(litWater, litFoam, totalFoam);

                // Smooth shore alpha feathering + solid foam
                half shoreAlpha = saturate(waterDepth * 3.5);
                half finalAlpha = saturate(max(waterColor.a * shoreAlpha, totalFoam * _FoamColor.a));

                finalRGB = MixFog(finalRGB, input.fogFactor);

                return half4(finalRGB, finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
