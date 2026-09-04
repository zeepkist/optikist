// Upgrade NOTE: commented out 'float4x4 _CameraToWorld', a built-in variable
// Upgrade NOTE: replaced '_CameraToWorld' with 'unity_CameraToWorld'

Shader "Hidden/ZeepCentraal/DXR/Composite"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 5.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _DxrReflectionTexture;
            sampler2D _DxrReflectionMetadata;
            sampler2D _DxrShadowSun;
            sampler2D _DxrShadowLocal;
            sampler2D _DxrVolumeTexture;
            sampler2D _DxrVolumeDepth;
            sampler2D _CameraDepthTexture;
            sampler2D _CameraGBufferTexture0;
            sampler2D _CameraGBufferTexture1;
            sampler2D _CameraGBufferTexture2;
            float4 _DxrTextureSize;
            float4 _DxrVolumeSize;
            float4 _DxrSourceSize;
            float4x4 _CameraInverseProjection;
            float4x4 _DxrCameraToWorld;
            float3 _DxrCameraPosition;
            float4 _DxrSunDirection;
            float4 _DxrSunColor;
            float4 _ShadowLightPositions[16];
            float4 _ShadowLightDirections[16];
            float4 _ShadowLightColors[16];
            float4 _ShadowLightParameters[16];
            float _SmoothnessThreshold;
            int _DebugView;
            int _EnableReflections;
            int _EnableShadows;
            int _EnableVolumetrics;
            int _HasShadowSun;
            int _ShadowLightCount;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata input)
            {
                v2f output;
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                return output;
            }

            float3 DecodeNormal(float2 uv)
            {
                return normalize((tex2D(_CameraGBufferTexture2, uv).xyz * 2.0) - 1.0);
            }

            float3 ReconstructWorldPosition(float2 uv, float rawDepth)
            {
                float2 clipXY = (uv * 2.0) - 1.0;
                clipXY.y = -clipXY.y;
                float4 viewPosition = mul(_CameraInverseProjection, float4(clipXY, rawDepth, 1.0));
                viewPosition /= max(abs(viewPosition.w), 0.000001);
                return mul(_DxrCameraToWorld, float4(viewPosition.xyz, 1.0)).xyz;
            }

            float3 EvaluateDirect(
                float3 diffuseColor,
                float3 specularColor,
                float smoothness,
                float3 normal,
                float3 viewDirection,
                float3 lightDirection,
                float3 lightColor)
            {
                float nDotL = saturate(dot(normal, lightDirection));
                float3 halfDirection = normalize(lightDirection + viewDirection);
                float specularPower = exp2(3.0 + smoothness * 8.0);
                float specular = pow(saturate(dot(normal, halfDirection)), specularPower) * smoothness;
                return (diffuseColor * nDotL + specularColor * specular * nDotL) * lightColor;
            }

            float LocalAttenuation(float3 worldPosition, int index, out float3 lightDirection)
            {
                float3 offset = _ShadowLightPositions[index].xyz - worldPosition;
                float distanceToLight = length(offset);
                lightDirection = offset / max(0.001, distanceToLight);
                float attenuation = saturate(1.0 - distanceToLight / max(0.001, _ShadowLightPositions[index].w));
                attenuation *= attenuation;
                float spotCos = _ShadowLightDirections[index].w;
                if (spotCos >= 0.0)
                {
                    float cone = dot(-lightDirection, normalize(_ShadowLightDirections[index].xyz));
                    attenuation *= saturate((cone - spotCos) / max(0.001, 1.0 - spotCos));
                }
                return attenuation;
            }

            float SampleLocalVisibility(float2 uv, int index)
            {
                int group = index >> 2;
                int channel = index & 3;
                float2 packedUv = float2((uv.x + group) * 0.25, uv.y);
                float4 packed = tex2Dlod(_DxrShadowLocal, float4(packedUv, 0, 0));
                if (channel == 0) return packed.x;
                if (channel == 1) return packed.y;
                if (channel == 2) return packed.z;
                return packed.w;
            }

            void AccumulateVolumeSample(
                float2 sampleUv,
                float rawDepth,
                inout float4 volume,
                inout float totalWeight)
            {
                float sampleDepth = tex2D(_DxrVolumeDepth, sampleUv).r;
                float weight = exp2(-abs(sampleDepth - rawDepth) * 1024.0);
                volume += tex2D(_DxrVolumeTexture, sampleUv) * weight;
                totalWeight += weight;
            }

            float4 SampleBilateralVolume(float2 uv, float rawDepth)
            {
                float2 lowPixel = (uv * _DxrVolumeSize.xy) - 0.5;
                float2 basePixel = floor(lowPixel);
                float4 volume = 0;
                float totalWeight = 0;
                AccumulateVolumeSample((basePixel + float2(0.5, 0.5)) * _DxrVolumeSize.zw, rawDepth, volume, totalWeight);
                AccumulateVolumeSample((basePixel + float2(1.5, 0.5)) * _DxrVolumeSize.zw, rawDepth, volume, totalWeight);
                AccumulateVolumeSample((basePixel + float2(0.5, 1.5)) * _DxrVolumeSize.zw, rawDepth, volume, totalWeight);
                AccumulateVolumeSample((basePixel + float2(1.5, 1.5)) * _DxrVolumeSize.zw, rawDepth, volume, totalWeight);
                return totalWeight > 0.0001 ? volume / totalWeight : float4(0, 0, 0, 1);
            }

            void AccumulateSample(
                float2 sampleUv,
                float rawDepth,
                float3 normal,
                inout float3 reflection,
                inout float hitKind,
                inout float totalWeight)
            {
                float2 metadata = tex2D(_DxrReflectionMetadata, sampleUv).rg;
                float3 sampleNormal = DecodeNormal(sampleUv);
                float depthWeight = exp2(-abs(metadata.x - rawDepth) * 1024.0);
                float normalWeight = pow(saturate(dot(normal, sampleNormal)), 16.0);
                float weight = depthWeight * normalWeight;
                reflection += tex2D(_DxrReflectionTexture, sampleUv).rgb * weight;
                hitKind += metadata.y * weight;
                totalWeight += weight;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                float2 uv = input.uv;
                float4 source = tex2D(_MainTex, uv);
                float rawDepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
                float3 normal = DecodeNormal(uv);

                float2 lowPixel = (uv * _DxrTextureSize.xy) - 0.5;
                float2 basePixel = floor(lowPixel);
                float3 reflection = 0;
                float hitKind = 0;
                float totalWeight = 0;
                AccumulateSample((basePixel + float2(0.5, 0.5)) * _DxrTextureSize.zw, rawDepth, normal, reflection, hitKind, totalWeight);
                AccumulateSample((basePixel + float2(1.5, 0.5)) * _DxrTextureSize.zw, rawDepth, normal, reflection, hitKind, totalWeight);
                AccumulateSample((basePixel + float2(0.5, 1.5)) * _DxrTextureSize.zw, rawDepth, normal, reflection, hitKind, totalWeight);
                AccumulateSample((basePixel + float2(1.5, 1.5)) * _DxrTextureSize.zw, rawDepth, normal, reflection, hitKind, totalWeight);
                if (totalWeight > 0.0001)
                {
                    reflection /= totalWeight;
                    hitKind /= totalWeight;
                }

                if (_DebugView == 1)
                    return float4(reflection, 1);
                if (_DebugView == 2)
                {
                    if (hitKind > 0.75)
                        return float4(1, 1, 1, 1);
                    if (hitKind > 0.25)
                        return float4(0.1, 0.3, 1, 1);
                    return float4(0, 0, 0, 1);
                }

                float sunVisibility = tex2D(_DxrShadowSun, uv).r;
                if (_DebugView == 3)
                {
                    float localTotal = 0.0;
                    [loop]
                    for (int index = 0; index < _ShadowLightCount; index++)
                        localTotal += SampleLocalVisibility(uv, index);
                    float localAverage = _ShadowLightCount == 0 ? 1.0 : localTotal / _ShadowLightCount;
                    return float4(sunVisibility, localAverage, min(sunVisibility, localAverage), 1);
                }

                float4 volume = SampleBilateralVolume(uv, rawDepth);
                if (_DebugView == 4)
                    return float4(volume.rgb + (1.0 - volume.a), 1);
                if (_DebugView == 5)
                {
                    if (hitKind > 1.075)
                        return float4(1.0, 0.2, 0.1, 1);
                    if (hitKind > 1.025)
                        return float4(0.1, 1.0, 0.2, 1);
                    if (hitKind > 0.75)
                        return float4(0.2, 0.4, 1.0, 1);
                    return float4(0, 0, 0, 1);
                }

                float4 gbuffer0 = tex2D(_CameraGBufferTexture0, uv);
                float4 gbuffer1 = tex2D(_CameraGBufferTexture1, uv);
                float smoothness = gbuffer1.a;
                float3 worldPosition = ReconstructWorldPosition(uv, rawDepth);
                float3 viewDirection = normalize(_DxrCameraPosition - worldPosition);
                float3 result = source.rgb;

                if (_EnableShadows != 0)
                {
                    if (_HasShadowSun != 0)
                    {
                        float3 direct = EvaluateDirect(
                            gbuffer0.rgb, gbuffer1.rgb, smoothness, normal, viewDirection,
                            normalize(_DxrSunDirection.xyz), _DxrSunColor.rgb);
                        result += direct * ((sunVisibility - 1.0) * saturate(_DxrSunColor.w));
                    }
                    [loop]
                    for (int index = 0; index < _ShadowLightCount; index++)
                    {
                        float3 lightDirection;
                        float attenuation = LocalAttenuation(worldPosition, index, lightDirection);
                        float3 direct = EvaluateDirect(
                            gbuffer0.rgb, gbuffer1.rgb, smoothness, normal, viewDirection,
                            lightDirection, _ShadowLightColors[index].rgb * attenuation);
                        result += direct * ((SampleLocalVisibility(uv, index) - 1.0) * saturate(_ShadowLightParameters[index].x));
                    }
                }

                float nDotV = saturate(dot(normal, viewDirection));
                float f0 = max(gbuffer1.r, max(gbuffer1.g, gbuffer1.b));
                float fresnel = f0 + ((1.0 - f0) * pow(1.0 - nDotV, 5.0));
                float smoothWeight = saturate((smoothness - _SmoothnessThreshold) / max(0.001, 1.0 - _SmoothnessThreshold));
                float weight = smoothWeight * fresnel * saturate(hitKind * 2.0);
                if (_EnableReflections != 0)
                    result = lerp(result, reflection, weight);
                if (_EnableVolumetrics != 0)
                    result = result * saturate(volume.a) + volume.rgb;
                return float4(result, source.a);
            }
            ENDCG
        }
    }

    Fallback Off
}
