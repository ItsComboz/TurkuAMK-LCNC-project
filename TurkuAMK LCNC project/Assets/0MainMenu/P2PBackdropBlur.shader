Shader "Hidden/P2PBackdropBlur"
{
    Properties { _MainTex ("Frame", 2D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float4 _Direction;
            fixed4 frag(v2f_img input) : SV_Target
            {
                float2 d = _MainTex_TexelSize.xy * _Direction.xy;
                fixed4 color = tex2D(_MainTex, input.uv) * .227027027;
                color += tex2D(_MainTex, input.uv + d * 1.384615385) * .316216216;
                color += tex2D(_MainTex, input.uv - d * 1.384615385) * .316216216;
                color += tex2D(_MainTex, input.uv + d * 3.230769231) * .070270270;
                color += tex2D(_MainTex, input.uv - d * 3.230769231) * .070270270;
                return color;
            }
            ENDCG
        }
    }
}
