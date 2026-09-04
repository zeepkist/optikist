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
            sampler2D _DxrVolumeDiagnostics;
            Texture2DArray<float4> _DxrShadowCookieAtlas;
            SamplerState sampler_DxrShadowCookieAtlas;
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
            struct DxrGpuShadowLight
            {
                float4 PositionRange;
                float4 DirectionCone;
                float4 Color;
                float4 Parameters;
                float4 Cookie;
            };
            struct DxrGpuDirectionalLight
            {
                float4 SurfaceDirection;
                float4 SurfaceColor;
                float4 VolumeDirection;
                float4 VolumeColor;
                float4 Scattering;
                float4 Noise;
                float4 Fog;
                float4 Flags;
                float4 Tint;
                float4 TintEdge;
                float4 Extra;
                float4 NoiseScale;
                float4 NoiseOffset;
            };
            struct DxrGpuAtmosphere
            {
                float4 Global;
                float4 Height;
                float4 AmbientSky;
                float4 AmbientEquator;
                float4 AmbientGround;
                float4 NoiseScale;
                float4 NoiseOffset;
                float4 Temporal;
                float4 Resolve;
                float4 Extinction;
                float4 Tint;
                float4 TintEdge;
                float4 TintParameters;
                float4 Celestial;
                float4 Blur;
            };
            StructuredBuffer<DxrGpuShadowLight> _DxrShadowLights;
            StructuredBuffer<DxrGpuDirectionalLight> _DxrDirectionalLights;
            StructuredBuffer<DxrGpuAtmosphere> _DxrAtmosphere;
#define _DxrSunDirection (_DxrDirectionalLights[0].SurfaceDirection)
#define _DxrSunColor (_DxrDirectionalLights[0].SurfaceColor)
#define _VolumeBlur (_DxrAtmosphere[0].Blur)
            float _SmoothnessThreshold;
            int _DebugView;
            int _EnableReflections;
            int _EnableShadows;
            int _EnableVolumetrics;
            int _HasShadowSun;
            int _ShadowLightCount;
            int _HxFallbackReason;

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

            float Dither(float2 uv)
            {
                float3 value = frac(float3(uv.xyx) * 0.1031);
                value += dot(value, value.yzx + 33.33);
                return frac((value.x + value.y) * value.z) - 0.5;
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
                float nDotV = saturate(dot(normal, viewDirection));
                float3 halfDirection = normalize(lightDirection + viewDirection);
                float nDotH = saturate(dot(normal, halfDirection));
                float lDotH = saturate(dot(lightDirection, halfDirection));
                float roughness = max(0.04, 1.0 - smoothness);
                float alpha = roughness * roughness;
                float alpha2 = alpha * alpha;
                float denominator = nDotH * nDotH * (alpha2 - 1.0) + 1.0;
                float distribution = alpha2 / max(0.0001, UNITY_PI * denominator * denominator);
                float k = (roughness + 1.0);
                k = (k * k) * 0.125;
                float visibilityL = nDotL / max(0.0001, nDotL * (1.0 - k) + k);
                float visibilityV = nDotV / max(0.0001, nDotV * (1.0 - k) + k);
                float3 fresnel = specularColor + (1.0 - specularColor) * pow(1.0 - lDotH, 5.0);
                float3 specular = distribution * visibilityL * visibilityV * fresnel * 0.25;
                return (diffuseColor / UNITY_PI + specular) * nDotL * lightColor;
            }

            float2 SpotCookieUv(float3 lightForward, float3 fromLight, float outerCos)
            {
                float3 forward = normalize(lightForward);
                float3 helper = abs(forward.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0);
                float3 tangent = normalize(cross(helper, forward));
                float3 bitangent = cross(forward, tangent);
                float z = max(0.0001, dot(fromLight, forward));
                float sinOuter = sqrt(saturate(1.0 - outerCos * outerCos));
                float tanOuter = sinOuter / max(0.0001, outerCos);
                return 0.5 + float2(dot(fromLight, tangent), dot(fromLight, bitangent)) /
                    max(0.0001, 2.0 * z * tanOuter);
            }

            float LocalAttenuation(float3 worldPosition, int index, out float3 lightDirection)
            {
                DxrGpuShadowLight light = _DxrShadowLights[index];
                float3 offset = light.PositionRange.xyz - worldPosition;
                float distanceToLight = length(offset);
                lightDirection = offset / max(0.001, distanceToLight);
                float attenuation = saturate(1.0 - distanceToLight / max(0.001, light.PositionRange.w));
                attenuation *= attenuation;
                float spotCos = light.DirectionCone.w;
                if (spotCos >= 0.0)
                {
                    float cone = dot(-lightDirection, normalize(light.DirectionCone.xyz));
                    float innerCos = max(spotCos + 0.0001, light.Parameters.w);
                    attenuation *= saturate((cone - spotCos) / max(0.001, innerCos - spotCos));
                    if (light.Cookie.x > 0.5)
                    {
                        float2 cookieUv = SpotCookieUv(light.DirectionCone.xyz, -lightDirection, spotCos);
                        attenuation *= _DxrShadowCookieAtlas.SampleLevel(
                            sampler_DxrShadowCookieAtlas,
                            float3(cookieUv, light.Cookie.w),
                            0).a;
                    }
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
                float4 volumeDiagnostics = tex2D(_DxrVolumeDiagnostics, uv);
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
                if (_DebugView == 6)
                    return float4(volumeDiagnostics.rrr, 1);
                if (_DebugView == 7)
                    return float4(volume.rgb, 1);
                if (_DebugView == 8)
                    return float4(volume.aaa, 1);
                if (_DebugView == 9)
                {
                    float value = volumeDiagnostics.g;
                    return float4(frac(value * 7.0), frac(value * 13.0), frac(value * 19.0), 1);
                }
                if (_DebugView == 10)
                    return float4(volumeDiagnostics.b, volumeDiagnostics.b * 0.7, 0, 1);
                if (_DebugView == 11)
                {
                    if (_HxFallbackReason == 0)
                        return float4(0.05, 0.65, 0.1, 1);
                    float reason = saturate(_HxFallbackReason / 10.0);
                    return float4(0.8, reason * 0.6, 0.05, 1);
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
                            lightDirection, _DxrShadowLights[index].Color.rgb * attenuation);
                        result += direct * ((SampleLocalVisibility(uv, index) - 1.0) *
                            saturate(_DxrShadowLights[index].Parameters.x));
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
                if (_EnableVolumetrics != 0 && _VolumeBlur.z > 0.5)
                    result = result / (1.0 + max(0.0, result));
                if (_EnableVolumetrics != 0 && _VolumeBlur.w > 0.5)
                    result += Dither(uv * _DxrSourceSize.xy) / 1024.0;
                return float4(result, source.a);
            }
            ENDCG
        }
    }

    Fallback Off
}
