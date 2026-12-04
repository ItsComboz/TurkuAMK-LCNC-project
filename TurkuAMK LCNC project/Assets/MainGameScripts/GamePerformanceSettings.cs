using UnityEngine;

/// <summary>Shared frame pacing, independent of artwork resolution and physics timing.</summary>
[CreateAssetMenu(menuName = "Horsing Around/Performance Settings")]
public sealed class GamePerformanceSettings : ScriptableObject
{
    [Header("Desktop frame pacing")]
    [SerializeField, Range(30, 144)] private int targetFrameRate = 60;
    [Tooltip("Keep input/render latency small instead of letting an integrated GPU build a long queue.")]
    [SerializeField, Range(1, 3)] private int maximumQueuedFrames = 1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Apply()
    {
        var settings = Resources.Load<GamePerformanceSettings>("GamePerformanceSettings");
        Application.targetFrameRate = settings ? settings.targetFrameRate : 60;
        QualitySettings.vSyncCount = 0;
        QualitySettings.maxQueuedFrames = settings ? settings.maximumQueuedFrames : 1;
    }
}
