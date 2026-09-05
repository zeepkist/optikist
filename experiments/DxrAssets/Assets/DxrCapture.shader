Shader "ZeepCentraal/DXR/Capture"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (1,1,1,1)
        _MainTex ("Base Texture", 2D) = "white" {}
        _EmissionColor ("Emission", Color) = (0,0,0,0)
        _Metallic ("Metallic", Range(0,1)) = 0
        _Smoothness ("Smoothness", Range(0,1)) = 0.5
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
            float _Smoothness;
            float _Cutoff;
            float _GeometryKind;

            struct ReflectionPayload
            {
                float3 color;
                float hitDistance;
                float hitKind;
                float3 worldPosition;
                float3 worldNormal;
                float3 albedo;
                float3 emission;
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
                float3 worldNormal = normalize(mul((float3x3)ObjectToWorld3x4(), objectNormal));
                if (dot(worldNormal, WorldRayDirection()) > 0.0)
                    worldNormal = -worldNormal;

                float3 albedo = _MainTex.SampleLevel(sampler_MainTex, uv, 0).rgb * _BaseColor.rgb;
                float metallic = saturate(_Metallic);
                float smoothness = saturate(_Smoothness);
                float3 diffuse = albedo * (1.0 - metallic);
                float3 specular = lerp(0.04.xxx, albedo, metallic) * smoothness;
                payload.color = diffuse + specular + _EmissionColor.rgb;
                payload.hitDistance = RayTCurrent();
                payload.hitKind = 1.0 + (saturate(_GeometryKind) * 0.1);
                payload.worldPosition = worldPosition;
                payload.worldNormal = worldNormal;
                payload.albedo = diffuse;
                payload.emission = _EmissionColor.rgb;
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
                if ((_MainTex.SampleLevel(sampler_MainTex, uv, 0).a * _BaseColor.a) < _Cutoff)
                    IgnoreHit();
            }
            ENDHLSL
        }
    }

    Fallback Off
}
