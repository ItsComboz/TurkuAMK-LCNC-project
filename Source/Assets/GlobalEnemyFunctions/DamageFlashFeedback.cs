using System.Collections.Generic;
using UnityEngine;

/// <summary>Coordinates damage flashes and small body-attached status sprites without delaying damage.</summary>
[DefaultExecutionOrder(11000), DisallowMultipleComponent]
public sealed class DamageFlashFeedback : MonoBehaviour
{
    public enum Kind { Hit, Fire, Poison }

    [Header("Damage-over-time colors")]
    [SerializeField] private Color fireColor = new Color(1, .35f, .25f, 1);
    [SerializeField] private Color poisonColor = new Color(.35f, 1, .12f, 1);
    [SerializeField, Min(0)] private float flashGap = .035f;

    [Header("Small status sprites (world units)")]
    [SerializeField] private Sprite fireTickSprite;
    [SerializeField] private Sprite poisonTickSprite;
    [SerializeField, Range(0, 4)] private int spritesPerTick = 3;
    [SerializeField, Range(1, 8)] private int maximumTickSprites = 6;
    [SerializeField, Tooltip("Minimum and maximum sprite height, independent of the enemy's scale.")]
    private Vector2 tickSpriteHeight = new Vector2(.34f, .43f);
    [SerializeField, Range(0, .75f)] private float tickSpriteOpacity = .6f;
    [Header("Status sprite placement within the body")]
    [SerializeField, Tooltip("Normalized bottom-left coordinates within the stable body collider.")]
    private Vector2 bodyAreaMin = new Vector2(.25f, .28f);
    [SerializeField] private Vector2 bodyAreaMax = new Vector2(.75f, .78f);
    [SerializeField, Min(0)] private float tickSpriteRise = .24f;
    [SerializeField, Min(0)] private float tickSpriteSway = .045f;
    [Header("Status sprite fade")]
    [SerializeField, Min(.01f)] private float tickSpriteDuration = .66f;
    [SerializeField, Min(.001f)] private float tickSpriteFadeIn = .09f;
    [SerializeField, Min(.001f)] private float tickSpriteFadeOut = .32f;
    [SerializeField, Min(0)] private float tickSpriteStagger = .05f;

    private struct Flash { public Kind kind; public Color color; public float duration; }
    private sealed class TickSprite
    {
        public SpriteRenderer image;
        public Vector3 localStart, localRise, localSway;
        public float started, duration, opacity;
        public bool active;
    }
    private readonly List<Flash> pending = new List<Flash>(2);
    private readonly List<TickSprite> tickSprites = new List<TickSprite>(6);
    private Component owner;
    private SpriteRenderer[] sprites;
    private SpriteRenderer bodyRenderer;
    private Collider2D bodyCollider;
    private Vector3 restingVisualPosition;
    private System.Random tickRandom;
    private Color[] originalColors;
    private Flash current;
    private Kind lastStatus;
    private float phaseEnds;
    private bool displaying, waiting;
    private static Component tickOwner;
    private static Kind tickKind;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetContext() { tickOwner = null; tickKind = Kind.Hit; }

    private void Start() => BindBody();

    private void BindBody()
    {
        if (bodyRenderer) return;
        foreach (var image in sprites ?? GetComponentsInChildren<SpriteRenderer>())
            if (image && image.sprite && !image.name.ToLowerInvariant().Contains("shadow"))
                if (!bodyRenderer || image.bounds.size.sqrMagnitude > bodyRenderer.bounds.size.sqrMagnitude)
                    bodyRenderer = image;
        bodyCollider = GetComponent<Collider2D>();
        if (bodyRenderer) restingVisualPosition = bodyRenderer.transform.localPosition;
    }

    public static int ApplyTick(Component owner, IItemDamageable target, int damage, Kind kind)
    {
        var previousOwner = tickOwner;
        var previousKind = tickKind;
        tickOwner = owner;
        tickKind = kind;
        try { return target.TakeItemDamage(damage, owner.transform.position, applyKnockback: false); }
        finally { tickOwner = previousOwner; tickKind = previousKind; }
    }

    public static void Play(Component owner, SpriteRenderer[] sprites, Color[] originals, Color hitColor, float duration)
    {
        if (duration <= 0 || !owner) return;
        var feedback = owner.GetComponent<DamageFlashFeedback>();
        if (!feedback) feedback = owner.gameObject.AddComponent<DamageFlashFeedback>();
        feedback.owner = owner;
        feedback.sprites = sprites;
        feedback.originalColors = originals;
        feedback.enabled = true;
        Kind kind = tickOwner == owner ? tickKind : Kind.Hit;
        var flash = new Flash { kind = kind, duration = duration,
            color = kind == Kind.Poison ? feedback.poisonColor : kind == Kind.Fire ? feedback.fireColor : hitColor };
        if (kind == Kind.Hit || (!feedback.displaying && !feedback.waiting && feedback.pending.Count == 0))
        {
            // Direct hits remain immediately readable; queued status colors follow them.
            feedback.Begin(flash);
            return;
        }
        for (int i = 0; i < feedback.pending.Count; i++)
            if (feedback.pending[i].kind == kind) { feedback.pending[i] = flash; return; }
        // At most one waiting pulse per status: rapid ticks cannot build a stale backlog.
        feedback.pending.Add(flash);
    }

    public static void Cancel(Component owner)
    {
        var feedback = owner ? owner.GetComponent<DamageFlashFeedback>() : null;
        if (feedback) { feedback.Clear(); feedback.enabled = false; }
    }

    private void Begin(Flash flash)
    {
        current = flash;
        displaying = true;
        waiting = false;
        phaseEnds = Time.time + flash.duration;
        if (flash.kind != Kind.Hit) lastStatus = flash.kind;
        Tint(flash.color);
        if (flash.kind != Kind.Hit) ShowTickSprites(flash.kind);
    }

    private void LateUpdate()
    {
        if (!owner) return;
        if (owner is IItemDamageable target && !target.IsAlive) { Clear(); enabled = false; return; }
        UpdateTickSprites();
        if (displaying && Time.time >= phaseEnds)
        {
            Restore();
            displaying = false;
            waiting = true;
            phaseEnds = Time.time + Mathf.Max(0, flashGap);
        }
        if (waiting && Time.time >= phaseEnds) waiting = false;
        if (!displaying && !waiting && pending.Count > 0)
        {
            Kind next = lastStatus == Kind.Fire ? Kind.Poison : Kind.Fire;
            int index = pending.FindIndex(flash => flash.kind == next);
            if (index < 0) index = 0;
            var flash = pending[index];
            pending.RemoveAt(index);
            Begin(flash);
        }
        if (displaying) Tint(current.color);
    }

    private void Tint(Color color)
    {
        if (sprites == null || originalColors == null) return;
        for (int i = 0; i < sprites.Length; i++)
            if (sprites[i]) { var tint = color; tint.a *= originalColors[i].a; sprites[i].color = tint; }
    }

    private void Restore()
    {
        if (sprites == null || originalColors == null) return;
        for (int i = 0; i < sprites.Length; i++) if (sprites[i]) sprites[i].color = originalColors[i];
    }

    private void ShowTickSprites(Kind kind)
    {
        Sprite sprite = kind == Kind.Fire ? fireTickSprite : poisonTickSprite;
        if (!sprite || spritesPerTick <= 0 || sprites == null) return;
        BindBody();
        if (!bodyRenderer) return;
        // The stable hurt body excludes a raised weapon and transparent sprite
        // padding. Never place a tick relative to the health bar or ground marker.
        Bounds body = bodyCollider ? bodyCollider.bounds : bodyRenderer.bounds;
        if (bodyCollider && bodyRenderer.transform != transform && bodyRenderer.transform.parent)
            body.center += bodyRenderer.transform.parent.TransformVector(bodyRenderer.transform.localPosition - restingVisualPosition);
        Transform anchor = bodyRenderer.transform;
        int activeCount = 0;
        foreach (var existing in tickSprites) if (existing.active) activeCount++;
        for (int i = 0; i < Mathf.Clamp(spritesPerTick, 0, 4); i++)
        {
            if (activeCount >= Mathf.Clamp(maximumTickSprites, 1, 8)) break;
            TickSprite tick = tickSprites.Find(candidate => !candidate.active);
            if (tick == null)
            {
                if (tickSprites.Count >= Mathf.Clamp(maximumTickSprites, 1, 8)) break;
                var visual = new GameObject("Status tick sprite");
                visual.layer = gameObject.layer;
                visual.transform.SetParent(anchor, false);
                tick = new TickSprite { image = visual.AddComponent<SpriteRenderer>() };
                tickSprites.Add(tick);
            }
            // Sample separate body regions and prefer space away from existing
            // wisps. This random stream never changes gameplay or map generation.
            Vector3 position = body.center;
            float bestSpacing = -1;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                float x = (i + RandomTickValue()) / Mathf.Clamp(spritesPerTick, 1, 4);
                Vector3 candidate = new Vector3(
                    Mathf.Lerp(body.min.x, body.max.x, Mathf.Lerp(bodyAreaMin.x, bodyAreaMax.x, x)),
                    Mathf.Lerp(body.min.y, body.max.y, Mathf.Lerp(bodyAreaMin.y, bodyAreaMax.y, RandomTickValue())),
                    bodyRenderer.transform.position.z);
                float spacing = float.PositiveInfinity;
                foreach (var other in tickSprites)
                    if (other.active && other.image) spacing = Mathf.Min(spacing, (other.image.transform.position - candidate).sqrMagnitude);
                if (spacing > bestSpacing) { bestSpacing = spacing; position = candidate; }
            }
            tick.localStart = anchor.InverseTransformPoint(position);
            tick.localRise = anchor.InverseTransformVector(Vector3.up * tickSpriteRise * Mathf.Lerp(.8f, 1.2f, RandomTickValue()));
            tick.localSway = anchor.InverseTransformVector(Vector3.right * tickSpriteSway * (RandomTickValue() < .5f ? -1 : 1));
            tick.started = Time.time + i * tickSpriteStagger;
            tick.duration = Mathf.Max(.01f, tickSpriteDuration * Mathf.Lerp(.85f, 1.15f, RandomTickValue()));
            tick.opacity = Mathf.Clamp(tickSpriteOpacity, 0, .75f) * Mathf.Lerp(.85f, 1, RandomTickValue());
            tick.active = true;
            activeCount++;
            tick.image.sprite = sprite;
            tick.image.sharedMaterial = bodyRenderer.sharedMaterial;
            tick.image.sortingLayerID = bodyRenderer.sortingLayerID;
            tick.image.sortingOrder = bodyRenderer.sortingOrder + 1;
            tick.image.maskInteraction = bodyRenderer.maskInteraction;
            tick.image.transform.localPosition = tick.localStart;
            tick.image.transform.rotation = Quaternion.identity;
            float height = Mathf.Max(.01f, Mathf.Lerp(tickSpriteHeight.x, tickSpriteHeight.y, RandomTickValue()));
            float size = height / Mathf.Max(.001f, sprite.bounds.size.y);
            Vector3 parentScale = anchor.lossyScale;
            tick.image.transform.localScale = new Vector3(size / Mathf.Max(.001f, Mathf.Abs(parentScale.x)),
                size / Mathf.Max(.001f, Mathf.Abs(parentScale.y)), 1);
            tick.image.color = Color.clear;
            tick.image.enabled = false;
        }
    }

    private float RandomTickValue()
    {
        if (tickRandom == null) tickRandom = new System.Random(GetEntityId().GetHashCode());
        return (float)tickRandom.NextDouble();
    }

    private void UpdateTickSprites()
    {
        foreach (var tick in tickSprites)
        {
            if (!tick.active || !tick.image) continue;
            float elapsed = Time.time - tick.started;
            if (elapsed < 0) continue;
            float duration = tick.duration;
            if (elapsed >= duration)
            {
                tick.image.enabled = tick.active = false;
                continue;
            }
            float fadeIn = Mathf.SmoothStep(0, 1, elapsed / Mathf.Max(.001f, tickSpriteFadeIn));
            float fadeOut = 1 - Mathf.SmoothStep(0, 1,
                (elapsed - duration + tickSpriteFadeOut) / Mathf.Max(.001f, tickSpriteFadeOut));
            tick.image.enabled = true;
            tick.image.color = new Color(1, 1, 1, tick.opacity * fadeIn * fadeOut);
            float progress = elapsed / duration;
            tick.image.transform.localPosition = tick.localStart + tick.localRise * progress
                + tick.localSway * Mathf.Sin(progress * Mathf.PI);
        }
    }

    private void Clear()
    {
        Restore(); pending.Clear(); displaying = waiting = false;
        foreach (var tick in tickSprites)
        {
            tick.active = false;
            if (tick.image) tick.image.enabled = false;
        }
    }
    private void OnDisable() => Clear();
}
