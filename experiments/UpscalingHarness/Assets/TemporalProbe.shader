Shader "Hidden/Optikist/TemporalProbe"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _CameraDepthTexture;
            sampler2D _CameraMotionVectorsTexture;
            float4 frag(v2f_img input) : SV_Target
            {
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, input.uv);
                float2 motion = tex2D(_CameraMotionVectorsTexture, input.uv).rg;
                return float4(depth, motion, 1);
            }
            ENDCG
        }
    }
}
