Shader "Hidden/Optikist/PlanarComposite"
{
    Properties { _MainTex ("Reflection", 2D) = "black" {} _Strength ("Reflection Strength", Range(0,1)) = 0.9 }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Pass
        {
            ZWrite Off ZTest Equal Cull Back
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4x4 _PlanarViewProjection;
            float _Strength;
            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 position : SV_POSITION; float4 reflection : TEXCOORD0; };
            v2f vert(appdata input)
            {
                v2f output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.reflection = mul(_PlanarViewProjection, mul(unity_ObjectToWorld, input.vertex));
                return output;
            }
            float4 frag(v2f input) : SV_Target
            {
                clip(input.reflection.w - 0.0001);
                float2 uv = input.reflection.xy / input.reflection.w * 0.5 + 0.5;
                clip(uv); clip(1.0 - uv);
                return float4(tex2D(_MainTex, uv).rgb, saturate(_Strength));
            }
            ENDCG
        }
    }
    Fallback Off
}
