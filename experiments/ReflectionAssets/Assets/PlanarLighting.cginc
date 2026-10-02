#ifndef OPTIKIST_PLANAR_LIGHTING
#define OPTIKIST_PLANAR_LIGHTING
sampler2D _OptikistPlanarTexture;
sampler2D _OptikistPlanarMask;
float4x4 _OptikistPlanarViewProjection;
float4 _OptikistPlanarNormal;
float _OptikistPlanarReady;
float _OptikistPlanarMaxMip;

// Replace only indirect specular. Unity BRDF supplies material Fresnel and roughness response.
float3 OptikistSelectPlanar(float2 screenUV, float3 worldPosition, float4 gbuffer0,
    float4 gbuffer1, float3 normal, float3 view, float3 fallback)
{
    if (_OptikistPlanarReady < 0.5) return fallback;
    float weight = tex2D(_OptikistPlanarMask, screenUV).r;
    float4 projected = mul(_OptikistPlanarViewProjection, float4(worldPosition, 1));
    if (weight <= 0 || projected.w <= 0.0001) return fallback;
    float2 uv = projected.xy / projected.w * 0.5 + 0.5;
    if (any(uv < 0) || any(uv > 1)) return fallback;
    weight *= pow(saturate(dot(normalize(normal), _OptikistPlanarNormal.xyz)), 16);
    float lod = SmoothnessToRoughness(gbuffer1.a) * _OptikistPlanarMaxMip;
    float3 radiance = tex2Dlod(_OptikistPlanarTexture, float4(uv, 0, lod)).rgb;
    half oneMinusReflectivity;
    EnergyConservationBetweenDiffuseAndSpecular(gbuffer0.rgb, gbuffer1.rgb, oneMinusReflectivity);
    UnityLight light; light.color = 0; light.dir = 0; light.ndotl = 0;
    UnityIndirect indirect; indirect.diffuse = 0; indirect.specular = radiance;
    float3 specular = UNITY_BRDF_PBS(gbuffer0.rgb, gbuffer1.rgb, oneMinusReflectivity,
        gbuffer1.a, normalize(normal), normalize(view), light, indirect).rgb;
    if (any(specular != specular) || any(abs(specular) > 65504)) return fallback;
    return lerp(fallback, specular, saturate(weight));
}
#endif
