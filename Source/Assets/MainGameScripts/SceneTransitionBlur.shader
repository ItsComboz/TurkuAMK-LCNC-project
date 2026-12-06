Shader "UI/SceneTransitionBlur"
{
    Properties
    {
        [PerRendererData] _MainTex ("Captured frame", 2D) = "white" {}
        _Blur ("Blur radius in pixels", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct Output { float4 position : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Blur;
            Output vert(Input input)
            {
                Output output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }
            fixed4 frag(Output input) : SV_Target
            {
                float2 d = _MainTex_TexelSize.xy * _Blur;
                fixed3 color = tex2D(_MainTex, input.uv).rgb * 4;
                color += (tex2D(_MainTex, input.uv + float2(d.x, 0)).rgb +
                          tex2D(_MainTex, input.uv - float2(d.x, 0)).rgb +
                          tex2D(_MainTex, input.uv + float2(0, d.y)).rgb +
                          tex2D(_MainTex, input.uv - float2(0, d.y)).rgb) * 2;
                color += tex2D(_MainTex, input.uv + d).rgb + tex2D(_MainTex, input.uv - d).rgb +
                         tex2D(_MainTex, input.uv + float2(d.x, -d.y)).rgb +
                         tex2D(_MainTex, input.uv + float2(-d.x, d.y)).rgb;
                return fixed4(color / 16 * input.color.rgb, input.color.a);
            }
            ENDCG
        }
    }
}
