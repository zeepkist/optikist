// Harness-only stand-in for the shipped material. Real UnityOutlineFX records
// all five passes; final pass writes a blue sentinel for presentation assertions.
Shader "Hidden/UnityOutline"
{
    Properties { _MainTex ("Source", 2D) = "white" {} }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex;
    float4 frag(v2f_img i) : SV_Target { return tex2D(_MainTex, i.uv); }
    float4 sentinel(v2f_img i) : SV_Target { return float4(0, 0, 1, 1); }
    ENDCG
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            ENDCG
        }
        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            ENDCG
        }
        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            ENDCG
        }
        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment sentinel
            ENDCG
        }
    }
}
