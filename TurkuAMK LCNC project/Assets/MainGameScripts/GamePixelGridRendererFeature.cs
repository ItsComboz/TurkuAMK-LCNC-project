using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

/// <summary>Pixelates the completed world image before the screen-space UI is drawn.</summary>
public sealed class GamePixelGridRendererFeature : ScriptableRendererFeature
{
    [SerializeField] private Shader pixelGridShader;

    private Material material;
    private PixelGridPass pass;

    public override void Create()
    {
        CoreUtils.Destroy(material);
        material = pixelGridShader ? CoreUtils.CreateEngineMaterial(pixelGridShader) : null;
        pass = new PixelGridPass();
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        var camera = renderingData.cameraData.camera;
        if (!material || !camera || camera.cameraType != CameraType.Game
            || renderingData.cameraData.renderType != CameraRenderType.Base) return;
        pass.Setup(material);
        renderer.EnqueuePass(pass);
    }

    protected override void Dispose(bool disposing)
    {
        CoreUtils.Destroy(material);
        material = null;
    }

    private sealed class PixelGridPass : ScriptableRenderPass
    {
        private static readonly int PixelSizeId = Shader.PropertyToID("_PixelSize");
        private static readonly int GridOriginId = Shader.PropertyToID("_GridOrigin");
        private static readonly int ScrollOffsetId = Shader.PropertyToID("_ScrollOffset");
        private Material material;

        public PixelGridPass()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        public void Setup(Material value) => material = value;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;
            var cameraData = frameData.Get<UniversalCameraData>();
            var source = resources.activeColorTexture;
            var descriptor = renderGraph.GetTextureDesc(source);
            descriptor.name = "Game pixel grid";
            descriptor.clearBuffer = false;
            var destination = renderGraph.CreateTexture(descriptor);
            material.SetFloat(PixelSizeId, GamePixelGridSettings.GetScreenPixelSize(
                cameraData.camera.pixelWidth, cameraData.camera.pixelHeight));
            // Anchor texels to the world rather than resampling a different part of
            // every prop as the smooth-follow camera moves across screen-space cells.
            var origin = cameraData.camera.WorldToViewportPoint(Vector3.zero);
            material.SetVector(GridOriginId, cameraData.camera.orthographic
                ? new Vector4(origin.x * descriptor.width, origin.y * descriptor.height, descriptor.height, 0)
                : new Vector4(0, 0, descriptor.height, 0));
            var stableCamera = cameraData.camera.GetComponent<StagePixelCamera>();
            Vector2 scroll = stableCamera ? stableCamera.GetScrollOffset(descriptor.width, descriptor.height) : Vector2.zero;
            material.SetVector(ScrollOffsetId, new Vector4(scroll.x, scroll.y, 0, 0));
            var parameters = new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0);
            renderGraph.AddBlitPass(parameters, passName: "Shared game pixel grid");
            // The final blit uses this result; no read/write feedback or second copy is needed.
            resources.cameraColor = destination;
        }
    }
}
