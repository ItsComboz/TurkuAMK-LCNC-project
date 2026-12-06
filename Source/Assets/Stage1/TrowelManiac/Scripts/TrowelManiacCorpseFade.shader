Shader "Sprites/TrowelManiacCorpseFade"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _DeathBlur ("Blur radius in sprite pixels", Range(0, 3)) = 0
        _DeathFade ("Opacity", Range(0, 1)) = 1
        [HideInInspector] _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            struct Attributes { COMMON_2D_INPUTS half4 color : COLOR; };
            struct Varyings { COMMON_2D_OUTPUTS half4 color : COLOR; };
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            SAMPLER(sampler_CorpseLinearClamp);
            float4 _MainTex_TexelSize;
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _DeathBlur;
                float _DeathFade;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                Varyings output = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            half4 SamplePremultiplied(float2 uv)
            {
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_CorpseLinearClamp, uv);
                color.rgb *= color.a;
                return color;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 step = _MainTex_TexelSize.xy * _DeathBlur;
                half4 sharp = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                sharp.rgb *= sharp.a;
                half4 blur = SamplePremultiplied(input.uv) * 4;
                blur += SamplePremultiplied(input.uv + float2(step.x,0)) * 2;
                blur += SamplePremultiplied(input.uv - float2(step.x,0)) * 2;
                blur += SamplePremultiplied(input.uv + float2(0,step.y)) * 2;
                blur += SamplePremultiplied(input.uv - float2(0,step.y)) * 2;
                blur += SamplePremultiplied(input.uv + step);
                blur += SamplePremultiplied(input.uv - step);
                blur += SamplePremultiplied(input.uv + float2(step.x,-step.y));
                blur += SamplePremultiplied(input.uv + float2(-step.x,step.y));
                half4 color = lerp(sharp, blur / 16, saturate(_DeathBlur * 2));
                // Blur premultiplied color and coverage together to avoid dark halos.
                color.rgb *= input.color.rgb * input.color.a * _DeathFade;
                color.a *= input.color.a * _DeathFade;
                return color;
            }
            ENDHLSL
        }
    }
}
