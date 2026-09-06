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
            Texture2DArray<float4> _DxrGiIrradiance;
            Texture2DArray<float4> _DxrGiDistance;
            sampler2D _CameraDepthTexture;
            sampler2D _CameraGBufferTexture0;
            sampler2D _CameraGBufferTexture1;
            sampler2D _CameraGBufferTexture2;
            float4 _DxrTextureSize;
            float4 _DxrVolumeSize;
            float4 _DxrSourceSize;
            float4x4 _DxrCameraToWorld;
            float4x4 _DxrCameraInvProjection;
            float4 _DxrCameraOrigin;
            float _DxrProjectionFlip;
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
            int _EnableGlobalIllumination;
            int _HasShadowSun;
            int _ShadowLightCount;
            int _HxFallbackReason;
            float4 _DxrGiProbeCounts;
            float4 _DxrGiVolumeOrigin;
            float4 _DxrGiSettings;
            float4 _DxrGiScrollOffset;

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
                float2 clipXY = uv * 2.0 - 1.0;
                clipXY.y *= -_DxrProjectionFlip;
                float4 viewPosition = mul(_DxrCameraInvProjection, float4(clipXY, rawDepth, 1.0));
                viewPosition /= max(abs(viewPosition.w), 0.000001);
                return mul(_DxrCameraToWorld, float4(viewPosition.xyz, 1.0)).xyz;
            }

            bool HasValidDepth(float rawDepth)
            {
            #if defined(UNITY_REVERSED_Z)
                return rawDepth > 0.000001;
            #else
                return rawDepth < 0.999999;
            #endif
            }

            float2 SignNotZero(float2 value)
            {
                return float2(value.x >= 0.0 ? 1.0 : -1.0, value.y >= 0.0 ? 1.0 : -1.0);
            }

            float2 OctahedralEncode(float3 direction)
            {
                direction /= max(0.000001, abs(direction.x) + abs(direction.y) + abs(direction.z));
                float2 encoded = direction.xy;
                if (direction.z < 0.0)
                    encoded = (1.0 - abs(encoded.yx)) * SignNotZero(encoded);
                return encoded * 0.5 + 0.5;
            }

            float4 SampleGiIrradianceAtlas(int3 probe, float3 direction)
            {
                probe += (int3)_DxrGiScrollOffset.xyz;
                int3 probeCounts = (int3)_DxrGiProbeCounts.xyz;
                probe.x = probe.x >= probeCounts.x ? probe.x - probeCounts.x : probe.x;
                probe.y = probe.y >= probeCounts.y ? probe.y - probeCounts.y : probe.y;
                probe.z = probe.z >= probeCounts.z ? probe.z - probeCounts.z : probe.z;
                int texels = (int)_DxrGiProbeCounts.w;
                float2 coordinate = saturate(OctahedralEncode(direction)) * (texels - 1);
                int2 lower = clamp((int2)floor(coordinate), 0, texels - 1);
                int2 upper = min(lower + 1, texels - 1);
                float2 blend = frac(coordinate);
                int2 tile = int2(probe.x, probe.z) * texels;
                float4 a = _DxrGiIrradiance.Load(int4(tile + lower, probe.y, 0));
                float4 b = _DxrGiIrradiance.Load(int4(tile + int2(upper.x, lower.y), probe.y, 0));
                float4 c = _DxrGiIrradiance.Load(int4(tile + int2(lower.x, upper.y), probe.y, 0));
                float4 d = _DxrGiIrradiance.Load(int4(tile + upper, probe.y, 0));
                return lerp(lerp(a, b, blend.x), lerp(c, d, blend.x), blend.y);
            }

            float2 SampleGiDistanceAtlas(int3 probe, float3 direction)
            {
                probe += (int3)_DxrGiScrollOffset.xyz;
                int3 probeCounts = (int3)_DxrGiProbeCounts.xyz;
                probe.x = probe.x >= probeCounts.x ? probe.x - probeCounts.x : probe.x;
                probe.y = probe.y >= probeCounts.y ? probe.y - probeCounts.y : probe.y;
                probe.z = probe.z >= probeCounts.z ? probe.z - probeCounts.z : probe.z;
                int texels = (int)_DxrGiProbeCounts.w;
                float2 coordinate = saturate(OctahedralEncode(direction)) * (texels - 1);
                int2 lower = clamp((int2)floor(coordinate), 0, texels - 1);
                int2 upper = min(lower + 1, texels - 1);
                float2 blend = frac(coordinate);
                int2 tile = int2(probe.x, probe.z) * texels;
                float2 a = _DxrGiDistance.Load(int4(tile + lower, probe.y, 0)).xy;
                float2 b = _DxrGiDistance.Load(int4(tile + int2(upper.x, lower.y), probe.y, 0)).xy;
                float2 c = _DxrGiDistance.Load(int4(tile + int2(lower.x, upper.y), probe.y, 0)).xy;
                float2 d = _DxrGiDistance.Load(int4(tile + upper, probe.y, 0)).xy;
                return lerp(lerp(a, b, blend.x), lerp(c, d, blend.x), blend.y);
            }

            float3 SampleDdgiIrradiance(float3 worldPosition, float3 normal, float3 viewDirection)
            {
                float spacing = max(0.001, _DxrGiVolumeOrigin.w);
                float3 biasedPosition = worldPosition +
                    normal * _DxrGiSettings.y + viewDirection * _DxrGiSettings.z;
                float3 grid = (biasedPosition - _DxrGiVolumeOrigin.xyz) / spacing;
                float3 maximum = _DxrGiProbeCounts.xyz - 1.0;
                if (any(grid < 0.0) || any(grid > maximum))
                    return 0.0;

                int3 baseProbe = min((int3)floor(grid), (int3)_DxrGiProbeCounts.xyz - 2);
                float3 blend = saturate(grid - baseProbe);
                float3 irradianceSum = 0.0;
                float weightSum = 0.0;
                [unroll]
                for (int offsetY = 0; offsetY < 2; offsetY++)
                {
                    [unroll]
                    for (int offsetZ = 0; offsetZ < 2; offsetZ++)
                    {
                        [unroll]
                        for (int offsetX = 0; offsetX < 2; offsetX++)
                        {
                            int3 offset = int3(offsetX, offsetY, offsetZ);
                            int3 probe = baseProbe + offset;
                            float3 probePosition = _DxrGiVolumeOrigin.xyz + (float3)probe * spacing;
                            float3 probeToPoint = biasedPosition - probePosition;
                            float distanceToProbe = length(probeToPoint);
                            float3 direction = probeToPoint / max(0.0001, distanceToProbe);
                            float4 irradiance = SampleGiIrradianceAtlas(probe, normal);
                            if (irradiance.a < 0.5)
                                continue;

                            float2 moments = SampleGiDistanceAtlas(probe, direction);
                            float delta = max(0.0, distanceToProbe - moments.x);
                            float variance = max(0.01, moments.y - moments.x * moments.x);
                            float visibility = delta <= 0.0
                                ? 1.0
                                : variance / (variance + delta * delta);
                            visibility = visibility * visibility * visibility;
                            float wrap = saturate((dot(-direction, normal) + 1.0) * 0.5);
                            wrap = wrap * wrap + 0.05;
                            float3 cornerWeight = lerp(1.0 - blend, blend, (float3)offset);
                            float weight = cornerWeight.x * cornerWeight.y * cornerWeight.z * visibility * wrap;
                            irradianceSum += max(0.0, irradiance.rgb) * weight;
                            weightSum += weight;
                        }
                    }
                }
                return weightSum > 0.0001 ? irradianceSum / weightSum : 0.0;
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
                float4 sampleValue = tex2D(_DxrVolumeTexture, sampleUv);
                if (!isfinite(sampleDepth) || !isfinite(rawDepth) || !all(isfinite(sampleValue)) ||
                    sampleValue.a < 0 || sampleValue.a > 1) return;
                float weight = exp2(-abs(sampleDepth - rawDepth) * 1024.0);
                volume += sampleValue * weight;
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
                return totalWeight > 0.0001 && all(isfinite(volume)) ? volume / totalWeight : float4(0, 0, 0, 1);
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
                float3 viewDirection = normalize(_DxrCameraOrigin.xyz - worldPosition);
                float3 indirectLighting = 0.0;
                if (_EnableGlobalIllumination != 0 && HasValidDepth(rawDepth))
                {
                    float3 irradiance = SampleDdgiIrradiance(worldPosition, normal, viewDirection);
                    indirectLighting = gbuffer0.rgb * irradiance * (_DxrGiSettings.x / UNITY_PI);
                }
                if (_DebugView == 12)
                    return float4(indirectLighting, 1);
                float3 result = source.rgb;
                result += indirectLighting;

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
                float3 f0 = saturate(gbuffer1.rgb);
                float3 fresnel = f0 + ((1.0 - f0) * pow(1.0 - nDotV, 5.0));
                float smoothWeight = saturate((smoothness - _SmoothnessThreshold) / max(0.001, 1.0 - _SmoothnessThreshold));
                float3 weight = smoothWeight * fresnel * saturate(hitKind * 2.0) * saturate(gbuffer0.a);
                if (_EnableReflections != 0)
                    result += reflection * weight;
                if (_EnableVolumetrics != 0)
                    result = result * saturate(volume.a) + volume.rgb;
                if (_EnableVolumetrics != 0 && _VolumeBlur.w > 0.5)
                    result += Dither(uv * _DxrSourceSize.xy) / 1024.0;
                return float4(result, source.a);
            }
            ENDCG
        }
    }

    Fallback Off
}
