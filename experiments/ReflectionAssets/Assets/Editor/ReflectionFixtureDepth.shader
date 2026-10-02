Shader "Hidden/Optikist/FixtureDepth"
{
    SubShader
    {
        Pass
        {
            ZWrite On ZTest LEqual Cull Off ColorMask 0
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 vert(float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }
            float4 frag() : SV_Target { return 0; }
            ENDCG
        }
    }
}
