Shader "Hidden/Optikist/GateA/PostProcessCopy"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _UVTransform, _Dithering_Coords;
            float _GateOutputWidth, _GateNoiseWidth;
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(float4 vertex : POSITION)
            {
                Varyings result;
                result.position = float4(vertex.xy, 0, 1);
                result.uv = (vertex.xy + 1) * .5;
                // The shipped layer supplies the platform/output flip via _UVTransform.
                // Do not apply a second UNITY_UV_STARTS_AT_TOP flip in this fixture.
                result.uv = result.uv * _UVTransform.xy + _UVTransform.zw;
                return result;
            }
            float4 Frag(Varyings input) : SV_Target
            {
                // Alpha witnesses dimensions consumed by the real downstream Dithering.Render.
                return float4(tex2D(_MainTex, input.uv).rgb,
                    _Dithering_Coords.x * _GateNoiseWidth / _GateOutputWidth);
            }
            ENDHLSL
        }
    }
}
