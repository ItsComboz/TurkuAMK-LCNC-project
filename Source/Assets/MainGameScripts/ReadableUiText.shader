Shader "UI/HorsingAround/ReadableText"
{
    Properties
    {
        _MainTex ("Font Atlas", 2D) = "white" {}
        _FaceColor ("Ink", Color) = (1,1,1,1)
        _FaceDilate ("Stroke adjustment", Range(-1,1)) = 0
        _WeightNormal ("Normal weight", Float) = 0
        _WeightBold ("Bold weight", Float) = .5
        _Sharpness ("Sharpness", Range(-1,1)) = .18
        _PixelSize ("Screen pixel size", Float) = 1
        _GradientScale ("Font padding", Float) = 7
        _TextureWidth ("Atlas width", Float) = 1024
        _TextureHeight ("Atlas height", Float) = 1024
        _ScaleRatioA ("Scale ratio", Float) = 1
        _OutlineWidth ("Outline width", Float) = 0
        _OutlineSoftness ("Outline softness", Float) = 0
        _ClipRect ("Clip Rect", Vector) = (-32767,-32767,32767,32767)
        _StencilComp ("Stencil comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil operation", Float) = 0
        _StencilWriteMask ("Stencil write mask", Float) = 255
        _StencilReadMask ("Stencil read mask", Float) = 255
        _ColorMask ("Color mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            struct Input { float4 vertex:POSITION; float4 uv:TEXCOORD0; fixed4 color:COLOR; };
            struct Output { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float2 position:TEXCOORD1; fixed4 color:COLOR; float bold:TEXCOORD2; };
            sampler2D _MainTex;
            fixed4 _FaceColor;
            float4 _ClipRect;
            float _FaceDilate, _WeightNormal, _WeightBold, _Sharpness, _PixelSize;
            int _UIVertexColorAlwaysGammaSpace;
            Output Vert(Input v)
            {
                Output o; o.vertex=UnityObjectToClipPos(v.vertex);o.uv=v.uv.xy;o.position=v.vertex.xy;
                if(_UIVertexColorAlwaysGammaSpace && !IsGammaSpace())v.color.rgb=UIGammaToLinear(v.color.rgb);
                o.color=v.color*_FaceColor;o.bold=v.uv.w<-.000001?1:0;return o;
            }
            fixed4 Frag(Output i):SV_Target
            {
                float smoothDistance=tex2D(_MainTex,i.uv).a;
                float2 atlasUV=i.uv;
                if(_PixelSize>1.001)
                {
                    // Same fine atlas-anchored grid as item cards, with the
                    // derivative-based SDF scale used by responsive overlays.
                    float2 stepUV=max(abs(ddx(atlasUV))+abs(ddy(atlasUV)),1e-7)*_PixelSize;
                    atlasUV=(floor(atlasUV/stepUV)+.5)*stepUV;
                }
                float distance=_PixelSize>1.001?tex2D(_MainTex,atlasUV).a:smoothDistance;
                // Derivatives keep ink readable through overlay/camera canvases,
                // scaling and the paper's rotation, without a cached SDF scale.
                float edge=max(.002,fwidth(smoothDistance)*(.8-_Sharpness*.2));
                float threshold=.5-_FaceDilate*.08-lerp(_WeightNormal,_WeightBold,i.bold)*.025;
                float alpha=smoothstep(threshold-edge,threshold+edge,distance)*i.color.a;
                #ifdef UNITY_UI_CLIP_RECT
                alpha*=UnityGet2DClipping(i.position,_ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(alpha-.001);
                #endif
                return fixed4(i.color.rgb*alpha,alpha);
            }
            ENDCG
        }
    }
}
