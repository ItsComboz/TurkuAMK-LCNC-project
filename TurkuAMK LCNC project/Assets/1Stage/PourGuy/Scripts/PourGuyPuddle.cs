using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class PourGuyPuddle : MonoBehaviour
{
    [Header("Persistence BEFORE fading (configured by PourGuyAttack)")]
    [SerializeField, Min(.01f)] private float lifetime = 5;
    [SerializeField, Min(.01f)] private float radius = 1.5f;
    [SerializeField, Range(.01f, 1)] private float movementSpeedMultiplier = .5f;
    [Header("Blur dissolve AFTER lifetime")]
    [SerializeField, Min(.01f)] private float fadeDuration = .65f;
    [SerializeField, Range(0, 3)] private float blurPixels = 2.5f;
    [SerializeField] private Material fadeMaterial;
    [Header("Ground footprint")]
    [SerializeField] private Vector2 colliderSizePerRadius = new Vector2(1.6f, .55f);
    [SerializeField] private Vector2 colliderOffsetPerRadius = new Vector2(0, -.1f);
    [SerializeField] private int sortingOrder = 10;

    public bool IsFading { get; private set; }
    public float RemainingLifetime => Mathf.Max(0, lifetime - (Time.time - createdAt));
    public SpriteRenderer Renderer => spriteRenderer;
    private readonly Dictionary<MovementSlowdown, int> affectedCharacters = new Dictionary<MovementSlowdown, int>();
    private SpriteRenderer spriteRenderer;
    private CapsuleCollider2D trigger;
    private SpriteBlurFade fade;
    private float createdAt, fadeStarted;
    private bool initialized;

    public void Initialize(Sprite sprite, Material baseMaterial, Material dissolveMaterial, float duration,
        float puddleRadius, float speedMultiplier, float dissolveDuration, float dissolveBlur, int order,
        Vector2 footprint, Vector2 footprintOffset)
    {
        lifetime = Mathf.Max(.01f, duration); radius = Mathf.Max(.01f, puddleRadius);
        movementSpeedMultiplier = Mathf.Clamp(speedMultiplier, .01f, 1); fadeDuration = Mathf.Max(.01f, dissolveDuration);
        blurPixels = Mathf.Clamp(dissolveBlur, 0, 3); fadeMaterial = dissolveMaterial; sortingOrder = order;
        colliderSizePerRadius = footprint; colliderOffsetPerRadius = footprintOffset;
        // The last frame is a horizontal ground splat, regardless of throw heading.
        transform.rotation = Quaternion.identity; transform.localScale = Vector3.one;
        var visual = new GameObject("GroundMortarVisual"); visual.transform.SetParent(transform, false);
        spriteRenderer = visual.AddComponent<SpriteRenderer>(); spriteRenderer.sprite = sprite;
        spriteRenderer.sharedMaterial = baseMaterial; spriteRenderer.sortingOrder = sortingOrder;
        visual.transform.localScale = Vector3.one * (2 * radius / Mathf.Max(.01f, sprite.bounds.size.x));
        trigger = gameObject.AddComponent<CapsuleCollider2D>(); trigger.direction = CapsuleDirection2D.Horizontal;
        trigger.isTrigger = true;
        trigger.size = new Vector2(Mathf.Max(.01f, footprint.x * radius), Mathf.Max(.01f, footprint.y * radius));
        trigger.offset = footprintOffset * radius;
        createdAt = Time.time; initialized = true;
        HorsingAround.Networking.NetworkManager.Instance?.RegisterTransient(gameObject, true);
    }
    private void Update()
    {
        if (!initialized) return;
        if (!IsFading && Time.time - createdAt >= lifetime) BeginFade();
        if (!IsFading) return;
        float progress = (Time.time - fadeStarted) / Mathf.Max(.01f, fadeDuration);
        fade.SetProgress(progress);
        if (progress >= 1) Destroy(gameObject);
    }
    public void BeginFade()
    {
        if (!initialized || IsFading) return;
        IsFading = true; fadeStarted = Time.time;
        if (trigger) trigger.enabled = false;
        ReleaseSlowdowns();
        fade = spriteRenderer.gameObject.AddComponent<SpriteBlurFade>();
        fade.Begin(spriteRenderer, fadeMaterial, blurPixels);
    }
    private void OnTriggerEnter2D(Collider2D other)
    {
        if (IsFading) return;
        var slowdown = other.GetComponentInParent<MovementSlowdown>();
        if (!slowdown) return;
        if (affectedCharacters.TryGetValue(slowdown, out int count)) affectedCharacters[slowdown] = count + 1;
        else { affectedCharacters.Add(slowdown, 1); slowdown.ApplySlowdown(this, movementSpeedMultiplier); }
    }
    private void OnTriggerExit2D(Collider2D other)
    {
        var slowdown = other.GetComponentInParent<MovementSlowdown>();
        if (!slowdown || !affectedCharacters.TryGetValue(slowdown, out int count)) return;
        if (count > 1) affectedCharacters[slowdown] = count - 1;
        else { affectedCharacters.Remove(slowdown); slowdown.RemoveSlowdown(this); }
    }
    private void ReleaseSlowdowns()
    {
        foreach (var slowdown in affectedCharacters.Keys) if (slowdown) slowdown.RemoveSlowdown(this);
        affectedCharacters.Clear();
    }
    private void OnDisable() => ReleaseSlowdowns();
}
