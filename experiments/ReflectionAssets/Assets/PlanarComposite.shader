Shader "Hidden/Optikist/PlanarComposite"
{
    Properties { _MainTex ("Source", 2D) = "white" {} }
    CGINCLUDE
    #pragma target 5.0
    #include "UnityCG.cginc"
    #include "UnityPBSLighting.cginc"
    #include "UnityStandardBRDF.cginc"
    #include "UnityStandardUtils.cginc"
    sampler2D _MainTex;
    sampler2D _CameraDepthTexture;
    sampler2D _CameraReflectionsTexture;
    sampler2D _CameraGBufferTexture0, _CameraGBufferTexture1, _CameraGBufferTexture2;
    float4x4 _OptikistInverseViewProjection;
    float _OptikistSurfaceStrength, _OptikistMinimumSmoothness;
    float4 _OptikistSurfacePlane;
    #include "PlanarLighting.cginc"
    struct Attributes { float4 vertex : POSITION; };
    struct Varyings { float4 position : SV_POSITION; float4 screen : TEXCOORD0; float planeDistance : TEXCOORD1; };
    Varyings MaskVertex(Attributes input)
    {
        Varyings output; output.position = UnityObjectToClipPos(input.vertex);
        output.screen = ComputeScreenPos(output.position);
        output.planeDistance = dot(_OptikistSurfacePlane, mul(unity_ObjectToWorld, input.vertex)); return output;
    }
    float4 MaskFragment(Varyings input) : SV_Target
    {
        float2 uv = input.screen.xy / input.screen.w;
        clip(0.001 - abs(input.planeDistance));
        clip(tex2D(_CameraGBufferTexture1, uv).a - _OptikistMinimumSmoothness);
        return saturate(_OptikistSurfaceStrength);
    }
    float4 CompositeFragment(v2f_img input) : SV_Target
    {
        float2 uv = input.uv;
        float4 color = tex2D(_MainTex, uv);
        if (_OptikistPlanarReady < 0.5 || tex2D(_OptikistPlanarMask, uv).r <= 0) return color;
        float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv);
        if (Linear01Depth(depth) > 0.999) return color;
        float4 clipPosition = float4(uv * 2 - 1, depth, 1);
        #if !defined(UNITY_REVERSED_Z)
        clipPosition.z = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
        #endif
        float4 world = mul(_OptikistInverseViewProjection, clipPosition);
        float3 position = world.xyz / world.w;
        float4 gbuffer0 = tex2D(_CameraGBufferTexture0, uv);
        float4 gbuffer1 = tex2D(_CameraGBufferTexture1, uv);
        float3 normal = tex2D(_CameraGBufferTexture2, uv).rgb * 2 - 1;
        float3 probes = tex2D(_CameraReflectionsTexture, uv).rgb;
        float3 reflection = OptikistSelectPlanar(uv, position, gbuffer0, gbuffer1, normal, _WorldSpaceCameraPos - position, probes);
        color.rgb = max(0, color.rgb - probes) + reflection * gbuffer0.a;
        return color;
    }
    ENDCG
    SubShader
    {
        Pass
        {
            ZWrite Off ZTest Equal Cull Off
            CGPROGRAM
            #pragma vertex MaskVertex
            #pragma fragment MaskFragment
            ENDCG
        }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment CompositeFragment
            ENDCG
        }
    }
    Fallback Off
}
