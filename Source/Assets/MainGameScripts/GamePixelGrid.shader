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
                // Rasterization remains locked to the world grid. Reconstruct the
                // fractional scroll AFTER choosing those fixed texels: putting the
                // remainder inside floor() discarded subpixel motion and made the
                // entire scene jump one screen pixel at a time.
                float2 wholeScroll = floor(_ScrollOffset.xy);
                float2 blend = frac(_ScrollOffset.xy);
                float2 pixel = input.positionCS.xy + wholeScroll;
                float2 cell = floor((pixel - origin) / size);
                float2 center = (cell + .5) * size + origin;
                float2 nextCell = floor((pixel + 1 - origin) / size);
                float2 neighbor = (nextCell - cell) * size;
                float2 dx = ddx(input.texcoord), dy = ddy(input.texcoord);
                float2 offset = center - input.positionCS.xy;
                float2 uv = input.texcoord + dx * offset.x + dy * offset.y;
                half4 c00 = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, saturate(uv), 0);
                // Within a cell all four samples are identical. Only its outer
                // screen-pixel edge needs blending; the artwork stays unchanged.
                blend *= step(.5, neighbor);
                if (all(blend == 0)) return c00;
                half4 c10 = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, saturate(uv + dx * neighbor.x), 0);
                half4 c01 = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, saturate(uv + dy * neighbor.y), 0);
                half4 c11 = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, saturate(uv + dx * neighbor.x + dy * neighbor.y), 0);
                return lerp(lerp(c00, c10, blend.x), lerp(c01, c11, blend.x), blend.y);
            }
            ENDHLSL
        }
    }
}
