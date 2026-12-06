using UnityEngine;

/// <summary>Shared frame pacing, independent of artwork resolution and physics timing.</summary>
[CreateAssetMenu(menuName = "Horsing Around/Performance Settings")]
public sealed class GamePerformanceSettings : ScriptableObject
{
    [Header("Desktop frame pacing")]
    [Tooltip("Present complete frames at display refresh boundaries to prevent tearing and software-timer microstutter.")]
    [SerializeField] private bool synchronizeWithDisplay = true;
    [SerializeField, Range(30, 144)] private int targetFrameRate = 60;
    [Tooltip("Keep input/render latency small instead of letting an integrated GPU build a long queue.")]
    [SerializeField, Range(1, 3)] private int maximumQueuedFrames = 1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Apply()
    {
        var settings = Resources.Load<GamePerformanceSettings>("GamePerformanceSettings");
        var pacing = new GameObject("Display frame pacing").AddComponent<GameFramePacing>();
        Object.DontDestroyOnLoad(pacing.gameObject);
        pacing.Configure(settings);
    }

    internal bool SynchronizeWithDisplay => synchronizeWithDisplay;
    internal int TargetFrameRate => Mathf.Clamp(targetFrameRate, 30, 144);
    internal int MaximumQueuedFrames => Mathf.Clamp(maximumQueuedFrames, 1, 3);
}
