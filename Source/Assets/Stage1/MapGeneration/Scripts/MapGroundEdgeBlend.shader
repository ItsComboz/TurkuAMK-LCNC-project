Shader "HorsingAround/MapGroundEdgeBlend"
{
    Properties
    {
        _GroundTex("Ground texture", 2D) = "white" {}
        _UvBounds("Sprite UV bounds", Vector) = (0,0,1,1)
        _GroundTexel("Texture texel size", Vector) = (0,0,0,0)
        _Width("Fade width", Float) = .65
        _Irregularity("Edge variation", Float) = .12
        _NoiseScale("Grain scale", Float) = .45
        _Softness("Falloff", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/CombinedShapeLightShared.hlsl"
            TEXTURE2D(_GroundTex); SAMPLER(sampler_GroundTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _UvBounds;
                float4 _GroundTexel;
                float _Width, _Irregularity, _NoiseScale, _Softness;
            CBUFFER_END
            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 distance : TEXCOORD1;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 distance : TEXCOORD1;
                float2 world : TEXCOORD2;
                half2 lightingUV : TEXCOORD3;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.world = TransformObjectToWorld(input.positionOS).xy;
                output.lightingUV = ComputeScreenPos(output.positionCS / output.positionCS.w).xy;
                output.uv = input.uv; output.distance = input.distance; output.color = input.color;
                return output;
            }
            float Hash(float2 p)
            {
                p = frac(p * float2(.1031,.11369));
                p += dot(p,p.yx+19.19);
                return frac((p.x+p.y)*p.x);
            }
            float Noise(float2 p)
            {
                float2 cell=floor(p), blend=frac(p);
                blend=blend*blend*(3-2*blend);
                return lerp(lerp(Hash(cell),Hash(cell+float2(1,0)),blend.x),
                    lerp(Hash(cell+float2(0,1)),Hash(cell+1),blend.x),blend.y);
            }
            half4 SampleGround(Varyings input)
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float variation=(Noise(input.world/max(.01,_NoiseScale))*2-1)*_Irregularity;
                float t=saturate(length(max(input.distance,0))/max(.01,_Width+variation));
                t=pow(t,max(.1,_Softness));
                float alpha=1-t*t*(3-2*t);
                clip(alpha-.001);
                // Mirror beyond the source edge: the contact row exactly matches the actual ground.
                float2 mirrored=1-abs(frac(input.uv*.5)*2-1);
                float2 uv=lerp(_UvBounds.xy,_UvBounds.zw,mirrored);
                uv=clamp(uv,_UvBounds.xy+_GroundTexel.xy*.5,_UvBounds.zw-_GroundTexel.xy*.5);
                half4 main=SAMPLE_TEXTURE2D(_GroundTex,sampler_GroundTex,uv)*input.color;
                main.a*=alpha;
                return main;
            }
            half4 Fragment(Varyings input) : SV_Target
            {
                half4 main=SampleGround(input);
                SurfaceData2D surface; InputData2D lighting;
                InitializeSurfaceData(main.rgb,main.a,half4(1,1,1,1),half3(0,0,1),surface);
                InitializeInputData(input.uv,input.lightingUV,lighting);
                return CombinedShapeLightShared(surface,lighting);
            }
            half4 ForwardFragment(Varyings input) : SV_Target { return SampleGround(input); }
        ENDHLSL
        Pass
        {
            Name "Ground edge 2D"
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/ShapeLightShared.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "Ground edge mesh"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment ForwardFragment
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
