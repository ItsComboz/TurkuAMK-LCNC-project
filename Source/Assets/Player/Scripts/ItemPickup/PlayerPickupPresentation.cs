using System.Collections.Generic;
using UnityEngine;

/// <summary>Owner-local pickup commitment, with shared cosmetic reward artwork.</summary>
[DefaultExecutionOrder(-40), DisallowMultipleComponent]
public sealed class PlayerPickupPresentation : MonoBehaviour
{
    [Header("Pickup presentation (unscaled seconds)")]
    [SerializeField, Min(0), Tooltip("Keep the collector's card visible this long after pickup recovery releases movement.")]
    private float infoHoldAfterRecovery = .4f;
    [Header("Reward icon")]
    [SerializeField, Min(.05f), Tooltip("One shared duration for the icon animation and movement lock, independent of sound length.")]
    private float animationDuration = 1f;
    [SerializeField, Min(0)] private float liftHeight = .18f;
    [SerializeField, Range(1, 2), Tooltip("Maximum growth; the item's own physical size limit can make it smaller instead.")]
    private float endScaleMultiplier = 1.15f;
    [SerializeField, Range(0, .9f)] private float fadeStart = .4f;

    public bool IsHolding => isActiveAndEnabled && Time.realtimeSinceStartupAsDouble < holdUntil;
    public float HoldRemaining => IsHolding ? (float)(holdUntil - Time.realtimeSinceStartupAsDouble) : 0;
    private double holdUntil;
    private bool ownsInput;
    private readonly List<ItemPickupFlight> visuals = new();
    private readonly List<ItemPreviewSign> cards = new();

    public float Present(SpriteRenderer source, bool locallyOwned, ItemPreviewSign card, float maxWorldSize)
    {
        if (!isActiveAndEnabled) { if (card) card.HideAndDestroy(); return 0; }
        float hold = Mathf.Max(.05f, animationDuration);
        double started = Time.realtimeSinceStartupAsDouble;
        holdUntil = System.Math.Max(holdUntil, started + hold);
        if (locallyOwned)
        {
            ownsInput = true;
            GameplayInputGate.Acquire(this);
            GetComponent<PlayerAttack>()?.CancelAttack();
            GetComponent<PlayerMovement>()?.StopForInputLock();
            if (card)
            {
                card.HoldThenDestroy(hold + infoHoldAfterRecovery);
                cards.Add(card);
            }
        }
        if (source && source.sprite)
        {
            visuals.Add(ItemPickupFlight.Create(source, transform, hold, liftHeight, endScaleMultiplier, maxWorldSize, fadeStart, started));
        }
        return hold;
    }

    private void Update()
    {
        var health = GetComponent<PlayerHealthFunctionality>();
        var revive = GetComponent<HorsingAround.Networking.CoopRevive>();
        if (PlayerDeathSequence.IsPlaying || health && health.CurrentHealth <= 0 || revive && (revive.IsDowned || revive.IsRecovering))
        { CancelPresentation(); return; }
        if (!IsHolding && ownsInput) ReleaseInput();
        visuals.RemoveAll(visual => !visual);
        cards.RemoveAll(card => !card);
    }

    private void ReleaseInput()
    {
        ownsInput = false;
        if (!IsHolding) foreach (var visual in visuals) if (visual) visual.Complete();
        GameplayInputGate.Release(this);
    }

    private void FixedUpdate()
    {
        // Release before PlayerMovement reads input in this same physics step.
        if (!IsHolding && ownsInput) ReleaseInput();
    }

    public void CancelPresentation()
    {
        holdUntil = 0;
        ReleaseInput();
        foreach (var visual in visuals) if (visual) Destroy(visual.gameObject);
        visuals.Clear();
        foreach (var card in cards) if (card) { card.SetVisible(false, true); card.HideAndDestroy(); }
        cards.Clear();
    }
    private void OnDisable() => CancelPresentation();
}
