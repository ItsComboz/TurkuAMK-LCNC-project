using System;

public interface IHealthBarSource
{
    /// <summary>Current health as a value from zero to one.</summary>
    float HealthRatio { get; }

    /// <summary>Raised whenever health changes, with the updated health ratio.</summary>
    event Action<float> HealthRatioChanged;
}
