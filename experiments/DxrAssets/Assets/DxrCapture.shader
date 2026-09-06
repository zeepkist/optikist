Shader "ZeepCentraal/DXR/Capture"
{
    Properties
    {
        _BaseColor ("Base Color", Vector) = (1,1,1,1)
        _MainTex ("Base Texture", 2D) = "white" {}
        _EmissionColor ("Emission", Vector) = (0,0,0,0)
        _Metallic ("Metallic", Range(0,1)) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.5
        _Glossiness ("Standard Smoothness", Range(0,1)) = 0.5
        _UseGlossiness ("Use Standard Smoothness", Float) = 1
        _SpecularWorkflow ("Specular Workflow", Float) = 0
        _UVSec ("Detail UV Set", Float) = 0
        _Color ("Vertex Material Color", Vector) = (1,1,1,1)
        _SpecColor ("Specular Color", Vector) = (.04,.04,.04,1)
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Float) = 1
        _MetallicGlossMap ("Metallic Smoothness", 2D) = "white" {}
        _SpecGlossMap ("Specular Smoothness", 2D) = "white" {}
        _GlossMapScale ("Smoothness Scale", Float) = 1
        _SmoothnessTextureChannel ("Smoothness Channel", Float) = 0
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Float) = 1
        _EmissionMap ("Emission Map", 2D) = "white" {}
        _DetailAlbedoMap ("Detail Albedo", 2D) = "gray" {}
        _DetailNormalMap ("Detail Normal", 2D) = "bump" {}
        _DetailMask ("Detail Mask", 2D) = "white" {}
        _DetailNormalMapScale ("Detail Normal Strength", Float) = 1
        _HasNormal ("Has Normal", Float) = 0
        _HasMetallic ("Has Metallic", Float) = 0
        _HasSpecular ("Has Specular", Float) = 0
        _HasDetail ("Has Detail", Float) = 0
        _HasDetailNormal ("Has Detail Normal", Float) = 0
        _Triplanar ("Triplanar", Float) = 0
        _TriplanarSpace ("Triplanar Space", Float) = 0
        _TexPower ("Triplanar Weight", Float) = 7
        _VertexColorStrength ("Vertex Color Strength", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0,1)) = 0.5
        _GeometryKind ("Geometry Kind", Float) = 0
    }

    SubShader
    {
        Pass
        {
            Name "ZeepCentraalDxrCapture"
            Tags { "LightMode" = "RayTracing" }

            HLSLPROGRAM
            #pragma raytracing dxr_capture
            #include "UnityRayTracingMeshUtils.cginc"

            Texture2D<float4> _MainTex;
            SamplerState sampler_MainTex;
            float4 _MainTex_ST;
            float4 _BaseColor;
            float4 _EmissionColor;
            float _Metallic;
            float _Smoothness, _Glossiness, _UseGlossiness, _SpecularWorkflow, _UVSec;
            float _Cutoff;
            float _GeometryKind;
            Texture2D<float4> _BumpMap, _MetallicGlossMap, _SpecGlossMap, _OcclusionMap, _EmissionMap;
            Texture2D<float4> _DetailAlbedoMap, _DetailNormalMap, _DetailMask;
            float4 _Color, _SpecColor, _DetailAlbedoMap_ST;
            float _BumpScale, _GlossMapScale, _SmoothnessTextureChannel, _OcclusionStrength;
            float _HasNormal, _HasMetallic, _HasSpecular, _HasDetail, _HasDetailNormal, _DetailNormalMapScale;
            float _Triplanar, _TriplanarSpace, _TexPower, _VertexColorStrength;

            float4 ReadMap(Texture2D<float4> map, float2 uv, float3 p, float3 weights)
            {
                if (_Triplanar < .5) return map.SampleLevel(sampler_MainTex, uv, 0);
                return map.SampleLevel(sampler_MainTex, p.zy * _MainTex_ST.xy + _MainTex_ST.zw, 0) * weights.x +
                       map.SampleLevel(sampler_MainTex, p.xz * _MainTex_ST.xy + _MainTex_ST.zw, 0) * weights.y +
                       map.SampleLevel(sampler_MainTex, p.xy * _MainTex_ST.xy + _MainTex_ST.zw, 0) * weights.z;
            }

            float3 DecodeNormal(float4 packed, float strength)
            {
                // Unity's RG/AG normal-map packing contract on Windows.
                packed.x *= packed.w;
                float2 xy = (packed.xy * 2 - 1) * strength;
                return float3(xy, sqrt(1 - saturate(dot(xy, xy))));
            }


            struct ReflectionPayload
            {
                float3 color;
                float hitDistance;
                float hitKind;
                float3 worldPosition;
                float3 worldNormal;
                float3 albedo;
                float3 emission;
                float3 specular;
                float smoothness;
                float occlusion;
            };

            struct AttributeData
            {
                float2 barycentrics;
            };

            [shader("closesthit")]
            void DxrReflectionClosestHit(
                inout ReflectionPayload payload : SV_RayPayload,
                AttributeData attributes : SV_IntersectionAttributes)
            {
                uint3 indices = UnityRayTracingFetchTriangleIndices(PrimitiveIndex());
                float2 uv0 = UnityRayTracingFetchVertexAttribute2(indices.x, kVertexAttributeTexCoord0);
                float2 uv1 = UnityRayTracingFetchVertexAttribute2(indices.y, kVertexAttributeTexCoord0);
                float2 uv2 = UnityRayTracingFetchVertexAttribute2(indices.z, kVertexAttributeTexCoord0);
                float3 barycentrics = float3(
                    1.0 - attributes.barycentrics.x - attributes.barycentrics.y,
                    attributes.barycentrics.x,
                    attributes.barycentrics.y);
                float2 uv = ((uv0 * barycentrics.x) + (uv1 * barycentrics.y) + (uv2 * barycentrics.z));
                float2 baseUv = uv;
                uv = (uv * _MainTex_ST.xy) + _MainTex_ST.zw;

                float3 position0 = UnityRayTracingFetchVertexAttribute3(indices.x, kVertexAttributePosition);
                float3 position1 = UnityRayTracingFetchVertexAttribute3(indices.y, kVertexAttributePosition);
                float3 position2 = UnityRayTracingFetchVertexAttribute3(indices.z, kVertexAttributePosition);
                float3 normal0 = UnityRayTracingFetchVertexAttribute3(indices.x, kVertexAttributeNormal);
                float3 normal1 = UnityRayTracingFetchVertexAttribute3(indices.y, kVertexAttributeNormal);
                float3 normal2 = UnityRayTracingFetchVertexAttribute3(indices.z, kVertexAttributeNormal);
                float3 objectPosition =
                    position0 * barycentrics.x + position1 * barycentrics.y + position2 * barycentrics.z;
                float3 objectNormal =
                    normal0 * barycentrics.x + normal1 * barycentrics.y + normal2 * barycentrics.z;
                float3 worldPosition = mul(ObjectToWorld3x4(), float4(objectPosition, 1.0));
                float3 worldNormal = normalize(mul(objectNormal, (float3x3)WorldToObject3x4()));
                if (dot(worldNormal, WorldRayDirection()) > 0.0)
                    worldNormal = -worldNormal;

                float3 projectionPosition = _TriplanarSpace > .5 ? worldPosition : objectPosition;
                float3 projectionNormal = _TriplanarSpace > .5 ? worldNormal : normalize(objectNormal);
                float3 weights = pow(abs(projectionNormal), max(1, _TexPower));
                weights /= max(.0001, weights.x + weights.y + weights.z);
                float4 baseSample = ReadMap(_MainTex, uv, projectionPosition, weights);
                float4 vertexColor =
                    UnityRayTracingFetchVertexAttribute4(indices.x, kVertexAttributeColor) * barycentrics.x +
                    UnityRayTracingFetchVertexAttribute4(indices.y, kVertexAttributeColor) * barycentrics.y +
                    UnityRayTracingFetchVertexAttribute4(indices.z, kVertexAttributeColor) * barycentrics.z;
                float3 albedo = baseSample.rgb * _BaseColor.rgb * _Color.rgb *
                    lerp(1.0.xxx, vertexColor.rgb, _VertexColorStrength);
                float2 detailBaseUv = _UVSec > .5 ?
                    UnityRayTracingFetchVertexAttribute2(indices.x, kVertexAttributeTexCoord1) * barycentrics.x +
                    UnityRayTracingFetchVertexAttribute2(indices.y, kVertexAttributeTexCoord1) * barycentrics.y +
                    UnityRayTracingFetchVertexAttribute2(indices.z, kVertexAttributeTexCoord1) * barycentrics.z : baseUv;
                float2 detailUv = detailBaseUv * _DetailAlbedoMap_ST.xy + _DetailAlbedoMap_ST.zw;
                float detailMask = ReadMap(_DetailMask, uv, projectionPosition, weights).a;
                if (_HasDetail > .5)
                    albedo *= lerp(1.0.xxx, _DetailAlbedoMap.SampleLevel(sampler_MainTex, detailUv, 0).rgb * 2, detailMask);
                if (_HasNormal > .5)
                {
                    if (_Triplanar > .5)
                    {
                        float3 nx = DecodeNormal(_BumpMap.SampleLevel(sampler_MainTex, projectionPosition.zy * _MainTex_ST.xy + _MainTex_ST.zw, 0), _BumpScale);
                        float3 ny = DecodeNormal(_BumpMap.SampleLevel(sampler_MainTex, projectionPosition.xz * _MainTex_ST.xy + _MainTex_ST.zw, 0), _BumpScale);
                        float3 nz = DecodeNormal(_BumpMap.SampleLevel(sampler_MainTex, projectionPosition.xy * _MainTex_ST.xy + _MainTex_ST.zw, 0), _BumpScale);
                        float3 perturbation = float3(0,nx.y,nx.x) * weights.x +
                            float3(ny.x,0,ny.y) * weights.y + float3(nz.xy,0) * weights.z;
                        if (_HasDetailNormal > .5)
                        {
                            float3 dx = DecodeNormal(_DetailNormalMap.SampleLevel(sampler_MainTex, projectionPosition.zy * _DetailAlbedoMap_ST.xy + _DetailAlbedoMap_ST.zw, 0), _DetailNormalMapScale);
                            float3 dy = DecodeNormal(_DetailNormalMap.SampleLevel(sampler_MainTex, projectionPosition.xz * _DetailAlbedoMap_ST.xy + _DetailAlbedoMap_ST.zw, 0), _DetailNormalMapScale);
                            float3 dz = DecodeNormal(_DetailNormalMap.SampleLevel(sampler_MainTex, projectionPosition.xy * _DetailAlbedoMap_ST.xy + _DetailAlbedoMap_ST.zw, 0), _DetailNormalMapScale);
                            perturbation += (float3(0,dx.y,dx.x)*weights.x + float3(dy.x,0,dy.y)*weights.y + float3(dz.xy,0)*weights.z)*detailMask;
                        }
                        float3 mapped = normalize(projectionNormal + perturbation);
                        worldNormal = _TriplanarSpace > .5 ? mapped : normalize(mul(mapped, (float3x3)WorldToObject3x4()));
                    }
                    else
                    {
                        float4 tangent =
                            UnityRayTracingFetchVertexAttribute4(indices.x, kVertexAttributeTangent) * barycentrics.x +
                            UnityRayTracingFetchVertexAttribute4(indices.y, kVertexAttributeTangent) * barycentrics.y +
                            UnityRayTracingFetchVertexAttribute4(indices.z, kVertexAttributeTangent) * barycentrics.z;
                        float3 t = mul((float3x3)ObjectToWorld3x4(), tangent.xyz);
                        t -= worldNormal * dot(t, worldNormal);
                        if (dot(t,t) < .0001) t = cross(abs(worldNormal.y) < .99 ? float3(0,1,0) : float3(1,0,0), worldNormal);
                        t = normalize(t);
                        float3 b = cross(worldNormal, t) * (tangent.w < 0 ? -1 : 1) * sign(determinant((float3x3)ObjectToWorld3x4()));
                        float3 mapped = DecodeNormal(_BumpMap.SampleLevel(sampler_MainTex, uv, 0), _BumpScale);
                        if (_HasDetailNormal > .5)
                        {
                            float3 detail = DecodeNormal(_DetailNormalMap.SampleLevel(sampler_MainTex, detailUv, 0), _DetailNormalMapScale);
                            mapped = normalize(float3(mapped.xy + detail.xy * detailMask, mapped.z * lerp(1, detail.z, detailMask)));
                        }
                        worldNormal = normalize(t * mapped.x + b * mapped.y + worldNormal * mapped.z);
                    }
                }
                if (dot(worldNormal, WorldRayDirection()) > 0) worldNormal = -worldNormal;
                float4 metalSample = ReadMap(_MetallicGlossMap, uv, projectionPosition, weights);
                float4 specSample = ReadMap(_SpecGlossMap, uv, projectionPosition, weights);
                float metallic = saturate(_HasMetallic > .5 ? metalSample.r : _Metallic);
                float smoothness = saturate(_HasMetallic > .5 ? metalSample.a * _GlossMapScale : (_UseGlossiness > .5 ? _Glossiness : _Smoothness));
                if (_HasSpecular > .5) smoothness = saturate(specSample.a * _GlossMapScale);
                if (_SmoothnessTextureChannel > .5) smoothness = saturate(baseSample.a * _GlossMapScale);
                float3 specular = _SpecularWorkflow > .5 ? (_HasSpecular > .5 ? specSample.rgb : _SpecColor.rgb) : lerp(.04.xxx, albedo, metallic);
                float3 diffuse = albedo * (1 - max(specular.r, max(specular.g, specular.b)));
                float ao = lerp(1, ReadMap(_OcclusionMap, uv, projectionPosition, weights).g, _OcclusionStrength);
                float3 emission = _EmissionColor.rgb * ReadMap(_EmissionMap, uv, projectionPosition, weights).rgb;
                payload.color = emission;
                payload.specular = specular;
                payload.smoothness = smoothness;
                payload.occlusion = ao;
                payload.hitDistance = RayTCurrent();
                payload.hitKind = 1.0 + (saturate(_GeometryKind) * 0.1);
                payload.worldPosition = worldPosition;
                payload.worldNormal = worldNormal;
                payload.albedo = diffuse;
                payload.emission = emission;
            }

            [shader("anyhit")]
            void DxrReflectionAnyHit(
                inout ReflectionPayload payload : SV_RayPayload,
                AttributeData attributes : SV_IntersectionAttributes)
            {
                uint3 indices = UnityRayTracingFetchTriangleIndices(PrimitiveIndex());
                float2 uv0 = UnityRayTracingFetchVertexAttribute2(indices.x, kVertexAttributeTexCoord0);
                float2 uv1 = UnityRayTracingFetchVertexAttribute2(indices.y, kVertexAttributeTexCoord0);
                float2 uv2 = UnityRayTracingFetchVertexAttribute2(indices.z, kVertexAttributeTexCoord0);
                float3 barycentrics = float3(
                    1.0 - attributes.barycentrics.x - attributes.barycentrics.y,
                    attributes.barycentrics.x,
                    attributes.barycentrics.y);
                float2 uv = ((uv0 * barycentrics.x) + (uv1 * barycentrics.y) + (uv2 * barycentrics.z));
                uv = (uv * _MainTex_ST.xy) + _MainTex_ST.zw;
                float3 objectPosition =
                    UnityRayTracingFetchVertexAttribute3(indices.x, kVertexAttributePosition) * barycentrics.x +
                    UnityRayTracingFetchVertexAttribute3(indices.y, kVertexAttributePosition) * barycentrics.y +
                    UnityRayTracingFetchVertexAttribute3(indices.z, kVertexAttributePosition) * barycentrics.z;
                float3 objectNormal =
                    UnityRayTracingFetchVertexAttribute3(indices.x, kVertexAttributeNormal) * barycentrics.x +
                    UnityRayTracingFetchVertexAttribute3(indices.y, kVertexAttributeNormal) * barycentrics.y +
                    UnityRayTracingFetchVertexAttribute3(indices.z, kVertexAttributeNormal) * barycentrics.z;
                float3 p = _TriplanarSpace > .5 ? mul(ObjectToWorld3x4(), float4(objectPosition, 1)) : objectPosition;
                float3 n = _TriplanarSpace > .5 ? normalize(mul(objectNormal, (float3x3)WorldToObject3x4())) : normalize(objectNormal);
                float3 weights = pow(abs(n), max(1, _TexPower));
                weights /= max(.0001, weights.x + weights.y + weights.z);
                if ((ReadMap(_MainTex, uv, p, weights).a * _BaseColor.a * _Color.a) < _Cutoff)
                    IgnoreHit();
            }
            ENDHLSL
        }
    }

    Fallback Off
}
