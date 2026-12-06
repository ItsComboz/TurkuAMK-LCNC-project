using System.Collections.Generic;
using UnityEngine;

/// <summary>Flying mortar follows a fixed arc; only its visual rotates, never the final ground puddle.</summary>
public sealed class PourGuyProjectile : MonoBehaviour, HorsingAround.Networking.INetworkMotionSource
{
    [Header("Flight (configured by PourGuyAttack)")]
    [SerializeField, Min(.01f)] private float flightTime = .65f;
    [SerializeField, Min(0)] private float throwHeight = 1;
    [SerializeField, Min(.01f)] private float visualScale = .9f;
    [SerializeField, Min(0)] private int damage = 10;
    [SerializeField, Min(.01f)] private float impactRadius = .5f;
    [SerializeField] private Sprite[] splashFrames;
    [Header("Ground puddle")]
    [SerializeField, Min(.01f)] private float puddleDuration = 5;
    [SerializeField, Min(.01f)] private float puddleRadius = 1.5f;
    [SerializeField, Range(.01f, 1)] private float movementSpeedMultiplier = .5f;
    [SerializeField, Min(.01f)] private float puddleFadeDuration = .65f;
    [SerializeField, Range(0, 3)] private float puddleBlurPixels = 2.5f;
    [SerializeField] private Material puddleFadeMaterial;
    [SerializeField] private int puddleSortingOrder = 10;
    [SerializeField] private Vector2 puddleColliderSize = new Vector2(1.6f, .55f);
    [SerializeField] private Vector2 puddleColliderOffset = new Vector2(0, -.1f);

    private Vector2 startPosition, landingPosition;
    private SpriteRenderer visual;
    private Material baseMaterial;
    private float elapsed;
    private bool initialized, landed;
    public Vector2 NetworkVelocity => initialized && !landed ? (landingPosition - startPosition) / flightTime : Vector2.zero;

    public void Initialize(Vector2 destination, float duration, float height, float scale, int projectileDamage,
        float damageRadius, Sprite[] frames, Material spriteMaterial, float lifetime, float radius,
        float slowMultiplier, float fadeDuration, float blurPixels, Material fadeMaterial, int groundOrder,
        Vector2 colliderSize, Vector2 colliderOffset)
    {
        if (frames == null || frames.Length < 2) { Destroy(gameObject); return; }
        startPosition = transform.position; landingPosition = destination;
        flightTime = Mathf.Max(.01f, duration); throwHeight = Mathf.Max(0, height); visualScale = Mathf.Max(.01f, scale);
        damage = projectileDamage; impactRadius = Mathf.Max(.01f, damageRadius); splashFrames = frames;
        baseMaterial = spriteMaterial; puddleDuration = lifetime; puddleRadius = radius;
        movementSpeedMultiplier = slowMultiplier; puddleFadeDuration = fadeDuration;
        puddleBlurPixels = blurPixels; puddleFadeMaterial = fadeMaterial; puddleSortingOrder = groundOrder;
        puddleColliderSize = colliderSize; puddleColliderOffset = colliderOffset;
        var image = new GameObject("FlyingMortarVisual"); image.transform.SetParent(transform, false);
        visual = image.AddComponent<SpriteRenderer>(); visual.sprite = frames[0]; visual.sharedMaterial = baseMaterial;
        image.transform.localScale = Vector3.one * visualScale;
        gameObject.AddComponent<ActorDepthSorting>().SetGroundOffset(Vector2.zero);
        initialized = true;
        HorsingAround.Networking.NetworkManager.Instance?.RegisterTransient(gameObject);
    }
    private void Update()
    {
        if (!initialized || landed) return;
        elapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(elapsed / flightTime);
        transform.position = Vector2.Lerp(startPosition, landingPosition, progress);
        visual.transform.localPosition = Vector3.up * (Mathf.Sin(progress * Mathf.PI) * throwHeight);
        Vector2 tangent = landingPosition - startPosition + Vector2.up * (Mathf.Cos(progress * Mathf.PI) * Mathf.PI * throwHeight);
        if (tangent.sqrMagnitude > .0001f) visual.transform.right = tangent;
        int flyingCount = splashFrames.Length - 1;
        visual.sprite = splashFrames[Mathf.Min(flyingCount - 1, Mathf.FloorToInt(progress * flyingCount))];
        if (progress >= 1) Land();
    }
    private void Land()
    {
        landed = true;
        var damaged = new HashSet<PlayerHealthFunctionality>();
        foreach (var hit in Physics2D.OverlapCircleAll(landingPosition, impactRadius))
        {
            var health = hit.GetComponentInParent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth > 0 && damaged.Add(health)) health.TakeDamage(damage);
        }
        var puddle = new GameObject("PourGuyPuddle").AddComponent<PourGuyPuddle>();
        puddle.transform.position = landingPosition;
        puddle.Initialize(splashFrames[splashFrames.Length - 1], baseMaterial, puddleFadeMaterial,
            puddleDuration, puddleRadius, movementSpeedMultiplier, puddleFadeDuration, puddleBlurPixels,
            puddleSortingOrder, puddleColliderSize, puddleColliderOffset);
        Destroy(gameObject);
    }
}
