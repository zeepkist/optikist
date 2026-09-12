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
            sampler2D _OptikistGateFullDepth;
            float _UseAttachmentDepth;
            float4 frag(v2f_img input) : SV_Target
            {
                float depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, input.uv);
                if (_UseAttachmentDepth > 0) depth = SAMPLE_DEPTH_TEXTURE(_OptikistGateFullDepth, input.uv);
                float2 motion = tex2D(_CameraMotionVectorsTexture, input.uv).rg;
                return float4(depth, motion, 1);
            }
            ENDCG
        }
    }
}
