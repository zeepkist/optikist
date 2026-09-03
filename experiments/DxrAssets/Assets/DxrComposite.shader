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
            sampler2D _CameraDepthTexture;
            sampler2D _CameraGBufferTexture1;
            sampler2D _CameraGBufferTexture2;
            float4 _DxrTextureSize;
            float4x4 _CameraInverseProjection;
            // float4x4 _CameraToWorld;
            float3 _DxrCameraPosition;
            float _SmoothnessThreshold;
            int _DebugView;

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

                float4 gbuffer1 = tex2D(_CameraGBufferTexture1, uv);
                float smoothness = gbuffer1.a;
                float2 clipXY = (uv * 2.0) - 1.0;
                clipXY.y = -clipXY.y;
                float4 viewPosition = mul(_CameraInverseProjection, float4(clipXY, rawDepth, 1.0));
                viewPosition /= max(abs(viewPosition.w), 0.000001);
                float3 worldPosition = mul(unity_CameraToWorld, float4(viewPosition.xyz, 1.0)).xyz;
                float3 viewDirection = normalize(_DxrCameraPosition - worldPosition);
                float nDotV = saturate(dot(normal, viewDirection));
                float f0 = max(gbuffer1.r, max(gbuffer1.g, gbuffer1.b));
                float fresnel = f0 + ((1.0 - f0) * pow(1.0 - nDotV, 5.0));
                float smoothWeight = saturate((smoothness - _SmoothnessThreshold) / max(0.001, 1.0 - _SmoothnessThreshold));
                float weight = smoothWeight * fresnel * saturate(hitKind * 2.0);
                return float4(lerp(source.rgb, reflection, weight), source.a);
            }
            ENDCG
        }
    }

    Fallback Off
}
