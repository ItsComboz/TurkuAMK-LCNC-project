using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Rasterize stable texels; the final world pass restores smooth subpixel scrolling.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Camera))]
public sealed class StagePixelCamera : MonoBehaviour
{
    [Header("World rendering")]
    [SerializeField] private bool stabilizeRendering = true;
    [SerializeField] private bool smoothScrolling = true;

    private Camera worldCamera;
    private Vector3 renderPosition;
    private bool overridingView;

    public bool IsRenderingStabilized => overridingView;

    public Vector2 GetScrollOffset(int width, int height)
    {
        if (!overridingView || !smoothScrolling) return Vector2.zero;
        Vector3 remainder = worldCamera.transform.position - renderPosition;
        float pixelsPerUnit = height / (2 * worldCamera.orthographicSize);
        return new Vector2(Vector3.Dot(remainder, worldCamera.transform.right),
            Vector3.Dot(remainder, worldCamera.transform.up)) * pixelsPerUnit;
    }

    private void OnEnable()
    {
        worldCamera = GetComponent<Camera>();
        RenderPipelineManager.beginCameraRendering += BeginRendering;
        RenderPipelineManager.endCameraRendering += EndRendering;
    }

    private void BeginRendering(ScriptableRenderContext context, Camera camera)
    {
        if (camera != worldCamera || !stabilizeRendering || !camera.orthographic || camera.cameraType != CameraType.Game) return;
        camera.ResetWorldToCameraMatrix();
        float cell = GamePixelGridSettings.GetScreenPixelSize(camera.pixelWidth, camera.pixelHeight)
            * (2 * camera.orthographicSize / Mathf.Max(1, camera.pixelHeight));
        Vector3 position = camera.transform.position;
        Vector3 right = camera.transform.right, up = camera.transform.up;
        float x = Vector3.Dot(position, right), y = Vector3.Dot(position, up);
        renderPosition = position + right * (Mathf.Round(x / cell) * cell - x)
            + up * (Mathf.Round(y / cell) * cell - y);
        camera.worldToCameraMatrix *= Matrix4x4.Translate(position - renderPosition);
        overridingView = true;
    }

    private void EndRendering(ScriptableRenderContext context, Camera camera)
    {
        if (camera == worldCamera) RestoreView();
    }

    private void RestoreView()
    {
        if (overridingView && worldCamera) worldCamera.ResetWorldToCameraMatrix();
        overridingView = false;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= BeginRendering;
        RenderPipelineManager.endCameraRendering -= EndRendering;
        RestoreView();
    }
}
