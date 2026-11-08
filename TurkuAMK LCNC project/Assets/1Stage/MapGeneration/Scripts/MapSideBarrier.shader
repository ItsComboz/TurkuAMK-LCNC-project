Shader "HorsingAround/MapSideBarrier"
{
    Properties
    {
        [PerRendererData] _MainTex ("Wall Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _SoilTex ("Ground Texture", 2D) = "white" {}
        _SideEdgeProfile ("Original Wall Silhouette", 2D) = "white" {}
        _StoneTint ("Concrete Colour Match", Color) = (1,1,1,1)
        _SurfaceParams ("Kind, Foot Height, Blend Height, Strength", Vector) = (0,0,0.45,0.9)
        _SoilUVRect ("Soil Sprite UV", Vector) = (0,0,1,1)
        _SoilParams ("Tile Size, Half Extent, Grain Size, Unused", Vector) = (3.75,45,0.07,0)
        _SideContactParams ("Soil Width, Source Width, Source Height, Overlap Start", Vector) = (14,209,1144,858)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="Universal2D" }
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_SoilTex);
            SAMPLER(sampler_SoilTex);
            TEXTURE2D(_SideEdgeProfile);
            SAMPLER(sampler_SideEdgeProfile);
            float4x4 _MapWorldToLocal;
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _StoneTint;
                float4 _SurfaceParams;
                float4 _SoilUVRect;
                float4 _SoilParams;
                float4 _SideContactParams;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; float2 sourceUV : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float2 mapPosition : TEXCOORD1; float2 sourceUV : TEXCOORD2; };
            float Grain(float2 position)
            {
                return frac(sin(dot(position, float2(127.1, 311.7))) * 43758.5453);
            }
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.sourceUV = input.sourceUV;
                output.mapPosition = mul(_MapWorldToLocal, float4(TransformObjectToWorld(input.positionOS), 1)).xy;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                half4 colour = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _Color;
                float highest = max(colour.r, max(colour.g, colour.b));
                float lowest = min(colour.r, min(colour.g, colour.b));
                float stone = 1 - smoothstep(.22, .5, (highest - lowest) / max(highest, .001));
                colour.rgb *= lerp(half3(1,1,1), _StoneTint.rgb, stone);
                if (_SurfaceParams.x > .5)
                {
                    float grain = Grain(floor(input.mapPosition / max(.01, _SoilParams.z)));
                    float2 soilUV = frac((input.mapPosition + _SoilParams.yy) / max(.01, _SoilParams.x));
                    soilUV = lerp(_SoilUVRect.xy, _SoilUVRect.zw, soilUV);
                    half3 soil = SAMPLE_TEXTURE2D(_SoilTex, sampler_SoilTex, soilUV).rgb;
                    if (_SurfaceParams.x < 1.5)
                    {
                        // The lower black stroke is buried beneath a small irregular soil lip.
                        float height = input.mapPosition.y - _SurfaceParams.y;
                        float blend = max(.01, _SurfaceParams.z);
                        float irregularHeight = height + (grain - .5) * blend * .3;
                        float concrete = smoothstep(-blend * .15, blend, irregularHeight);
                        colour.rgb = lerp(soil, colour.rgb, lerp(1, concrete, _SurfaceParams.w));
                        colour.a *= smoothstep(-blend * .35, blend * .12, irregularHeight);
                    }
                    else
                    {
                        // Keep every original wall pixel and its alpha. Only colour a narrow
                        // ground-facing rim with soil, following the original silhouette.
                        float silhouette = SAMPLE_TEXTURE2D(_SideEdgeProfile, sampler_SideEdgeProfile,
                            float2(.5, input.sourceUV.y)).r * _SideContactParams.y;
                        float distance = silhouette - input.sourceUV.x * _SideContactParams.y;
                        float width = max(1, _SideContactParams.x) * lerp(.75, 1.15, grain);
                        float insideGround = step(-_SoilParams.y, input.mapPosition.y) * step(input.mapPosition.y, _SoilParams.y);
                        // The last part of a section lies in front of the next post. That edge
                        // touches concrete rather than soil; the receiving post supplies its own rim.
                        float sourceY = input.sourceUV.y * _SideContactParams.z;
                        float groundFacing = 1 - smoothstep(_SideContactParams.w + 35, _SideContactParams.w + 50, sourceY);
                        float soilMix = (1 - smoothstep(0, width, distance)) * _SurfaceParams.w * insideGround * groundFacing;
                        colour.rgb = lerp(colour.rgb, soil, soilMix);
                    }
                }
                return colour;
            }
            ENDHLSL
        }
    }
}
