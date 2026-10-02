Shader "Hidden/Optikist/FixtureCopy"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(float3 vertex : POSITION)
            {
                Varyings output; output.position=float4(vertex.xy,0,1); output.uv=(vertex.xy+1)*0.5;
                #if UNITY_UV_STARTS_AT_TOP
                output.uv.y=1-output.uv.y;
                #endif
                return output;
            }
            float4 frag(Varyings input) : SV_Target { return tex2D(_MainTex,input.uv); }
            ENDCG
        }
    }
}
