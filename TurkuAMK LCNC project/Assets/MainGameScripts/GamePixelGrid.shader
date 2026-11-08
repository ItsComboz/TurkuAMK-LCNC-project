Shader "Hidden/HorsingAround/GamePixelGrid"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            Name "GamePixelGrid"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _PixelSize;

            half4 Fragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                // Identical cell centres to UI/MainMenuPixelArt, including vertically flipped blits.
                float size = max(1, _PixelSize);
                float2 center = (floor(input.positionCS.xy / size) + .5) * size;
                float2 offset = center - input.positionCS.xy;
                float2 uv = input.texcoord + ddx(input.texcoord) * offset.x + ddy(input.texcoord) * offset.y;
                return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, saturate(uv), 0);
            }
            ENDHLSL
        }
    }
}
