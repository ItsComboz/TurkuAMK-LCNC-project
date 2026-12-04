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
            float4 _GridOrigin;
            float4 _ScrollOffset;

            half4 Fragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                // World-locked cells travel with the scenery during camera movement.
                float size = max(1, _PixelSize);
                float2 origin = _GridOrigin.xy;
                // This pass always uses an intermediate render texture. URP has
                // already flipped its projection where needed; flipping again
                // here would make vertical camera movement resample the scenery.
                float2 center = (floor((input.positionCS.xy + _ScrollOffset.xy - origin) / size) + .5) * size + origin;
                float2 offset = center - input.positionCS.xy;
                float2 uv = input.texcoord + ddx(input.texcoord) * offset.x + ddy(input.texcoord) * offset.y;
                // Interpolate the native framebuffer at fractional camera positions;
                // output cells stay crisp, without alternating nearest-source texels.
                return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, saturate(uv), 0);
            }
            ENDHLSL
        }
    }
}
