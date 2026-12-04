using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>One screen-space pixel grid shared by world rendering and UI artwork.</summary>
[CreateAssetMenu(menuName = "Horsing Around/Pixel Grid Settings")]
public sealed class GamePixelGridSettings : ScriptableObject
{
    private const string ResourceName = "GamePixelGridSettings";

    [Header("Shared artwork resolution")]
    [SerializeField, Range(1, 12)] private float referencePixelSize = 4;
    [SerializeField] private Vector2 referenceResolution = new Vector2(1920, 1080);
    [Tooltip("Matches the main menu CanvasScaler: 0 = width, 1 = height.")]
    [SerializeField, Range(0, 1)] private float matchWidthOrHeight = .5f;
    [Header("Stage1 resolution")]
    [Tooltip("128 = original grid, 192 = intermediate detail, 256 = twice the original detail. Main menu stays unchanged.")]
    [SerializeField, Range(128, 256)] private int stage1ArtResolution = 192;

    private static GamePixelGridSettings instance;

    public static float ScreenPixelSize => GetScreenPixelSize(Screen.width, Screen.height);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState() => instance = null;

    public static float GetScreenPixelSize(int width, int height)
        => GetPixelSize(width, height, SceneManager.GetActiveScene().path == GameFlow.FirstStageScenePath);

    // Persistent HUD artwork must not change detail when the active scene changes.
    public static float GetHudScreenPixelSize(int width, int height)
        => GetPixelSize(width, height, true);

    private static float GetPixelSize(int width, int height, bool stageDetail)
    {
        if (!instance) instance = Resources.Load<GamePixelGridSettings>(ResourceName);
        Vector2 reference = instance ? instance.referenceResolution : new Vector2(1920, 1080);
        float size = instance ? instance.referencePixelSize : 4;
        if (stageDetail)
            size *= 128f / (instance ? instance.stage1ArtResolution : 192);
        float match = instance ? Mathf.Clamp01(instance.matchWidthOrHeight) : .5f;
        // Same logarithmic interpolation as CanvasScaler.ScaleWithScreenSize.
        float scale = Mathf.Pow(Mathf.Max(1, width) / Mathf.Max(1, reference.x), 1 - match)
            * Mathf.Pow(Mathf.Max(1, height) / Mathf.Max(1, reference.y), match);
        return Mathf.Max(1, Mathf.Round(size * scale));
    }
}
