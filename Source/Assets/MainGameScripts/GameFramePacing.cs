using UnityEngine;

/// <summary>Keep presentation in step with the current monitor without changing physics or artwork.</summary>
[DisallowMultipleComponent]
public sealed class GameFramePacing : MonoBehaviour
{
    private GamePerformanceSettings settings;
    private double nextRefreshCheck;
    private int appliedSync = -1, appliedTarget = -2, appliedQueue = -1;

    internal void Configure(GamePerformanceSettings configuration)
    {
        settings = configuration;
        Refresh();
    }

    private void Update()
    {
        if (Time.realtimeSinceStartupAsDouble < nextRefreshCheck) return;
        Refresh();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (focused) Refresh();
    }

    private void Refresh()
    {
        nextRefreshCheck = Time.realtimeSinceStartupAsDouble + 1;
        int target = settings ? settings.TargetFrameRate : 60;
        int queue = settings ? settings.MaximumQueuedFrames : 1;
        bool synchronize = !settings || settings.SynchronizeWithDisplay;
        // Mobile/VR runtimes have their own presentation rules. Keep their existing frame limit.
        int sync = synchronize && !Application.isMobilePlatform
            ? SelectSyncInterval(CurrentRefreshRate(), target) : 0;
        int softwareTarget = sync > 0 ? -1 : target;
        // Do not write presentation settings every frame or restart pacing when nothing changed.
        if (sync != appliedSync || softwareTarget != appliedTarget || queue != appliedQueue)
        {
            QualitySettings.vSyncCount = sync;
            Application.targetFrameRate = softwareTarget;
            QualitySettings.maxQueuedFrames = queue;
            appliedSync = sync;
            appliedTarget = softwareTarget;
            appliedQueue = queue;
        }
    }

    private static double CurrentRefreshRate()
    {
#if UNITY_STANDALONE || UNITY_EDITOR
        // This is the display containing this window, including after moving between monitors.
        // Do not repeatedly enumerate desktop display modes via Screen.currentResolution.
        return Screen.mainWindowDisplayInfo.refreshRate.value;
#else
        return Screen.currentResolution.refreshRateRatio.value;
#endif
    }

    internal static int SelectSyncInterval(double refreshRate, int target)
    {
        if (double.IsNaN(refreshRate) || double.IsInfinity(refreshRate) || refreshRate <= 0) return 1;
        // Integer refresh intervals give even presentation. Never fall below the requested rate:
        // 60/120/180/240 Hz -> 60 fps; 144 Hz -> 72 fps, instead of an uneven 60 fps cadence.
        // The small tolerance covers fractional rates such as 59.94 and 119.88 Hz.
        return Mathf.Clamp((int)System.Math.Floor(refreshRate / Mathf.Max(1, target) + .01), 1, 4);
    }
}
