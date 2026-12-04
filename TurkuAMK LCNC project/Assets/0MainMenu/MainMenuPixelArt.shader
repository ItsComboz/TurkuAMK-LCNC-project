Shader "UI/MainMenuPixelArt"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Saturation ("Saturation", Range(0,1)) = 1
        _PixelSize ("Screen Pixel Size", Float) = 4
        _OutlineWidth ("Outline Width in Screen Pixels", Float) = 0
        _OutlineColor ("Outline Color", Color) = (0,0,0,1)
        _SpriteUVRect ("Sprite UV Bounds", Vector) = (0,0,1,1)
        _SilhouetteMask ("Foreground Silhouette", 2D) = "white" {}
        _SilhouetteRect ("Silhouette UV Bounds", Vector) = (0,0,1,1)
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent"
            "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #pragma multi_compile_local _ MENU_SILHOUETTE_CLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct Input
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Interpolated
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 localPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _Saturation;
            fixed4 _TextureSampleAdd;
            float4 _ClipRect;
            float _PixelSize;
            float _OutlineWidth;
            fixed4 _OutlineColor;
            float4 _SpriteUVRect;
            sampler2D _SilhouetteMask;
            float4 _SilhouetteRect;

            fixed4 SampleOutlinedSprite(float2 uv)
            {
                float inside = step(_SpriteUVRect.x, uv.x) * step(_SpriteUVRect.y, uv.y)
                    * step(uv.x, _SpriteUVRect.z) * step(uv.y, _SpriteUVRect.w);
                fixed4 texel = tex2D(_MainTex, uv) + _TextureSampleAdd;
                texel.a *= inside;
                return texel;
            }

            Interpolated vert(Input input)
            {
                Interpolated output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.vertex);
                output.localPosition = input.vertex;
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color * _Color;
                return output;
            }

            fixed4 frag(Interpolated input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                // Every image samples at the same screen-space cell center.
                // Derivatives map that center back to this sprite's own UVs,
                // even while it slides, scales or deforms. Input stays native.
                float size = max(1, _PixelSize);
                float2 center = (floor(input.position.xy / size) + .5) * size;
                float2 offset = center - input.position.xy;
                float2 dx = ddx(input.uv);
                float2 dy = ddy(input.uv);
                float2 uv = input.uv + dx * offset.x + dy * offset.y;
                fixed4 texel = tex2D(_MainTex, uv) + _TextureSampleAdd;
                if (_OutlineWidth > 0)
                {
                    texel = SampleOutlinedSprite(uv);
                    float silhouette = texel.a;
                    // Dilate the pixelated silhouette by one thin screen-space rim. Offset
                    // screen positions before snapping so the rim does not grow to a whole cell.
                    [unroll] for (int y = -1; y <= 1; y++)
                    [unroll] for (int x = -1; x <= 1; x++)
                    {
                        float2 neighbour = input.position.xy + float2(x, y) * _OutlineWidth;
                        float2 cell = (floor(neighbour / size) + .5) * size;
                        float2 delta = cell - input.position.xy;
                        float2 neighbourUV = input.uv + dx * delta.x + dy * delta.y;
                        silhouette = max(silhouette, SampleOutlinedSprite(neighbourUV).a);
                    }
                    float rim = max(0, silhouette - texel.a) * _OutlineColor.a;
                    float alpha = texel.a + rim;
                    texel.rgb = (texel.rgb * texel.a + _OutlineColor.rgb * rim) / max(alpha, .0001);
                    texel.a = alpha;
                }
                fixed4 color = texel * input.color;
                #ifdef MENU_SILHOUETTE_CLIP
                // Validate the same snapped texel we actually sampled. A tight
                // mesh alone still lets screen-grid sampling reach outside its
                // silhouette and redraw sand over the companion's leg.
                float2 maskUV = (uv - _SilhouetteRect.xy) / max(_SilhouetteRect.zw - _SilhouetteRect.xy, .000001);
                float insideMask = step(0,maskUV.x) * step(0,maskUV.y) * step(maskUV.x,1) * step(maskUV.y,1);
                color.a *= tex2D(_SilhouetteMask, maskUV).r * insideMask;
                #endif
                color.rgb = lerp(dot(color.rgb, float3(.299, .587, .114)).xxx, color.rgb, _Saturation);
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(input.localPosition.xy, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - .001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
