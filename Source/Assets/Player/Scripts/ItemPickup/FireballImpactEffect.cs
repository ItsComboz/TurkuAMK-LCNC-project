using UnityEngine;
using UnityEngine.Rendering;

/// <summary>The shared projectile impact burst, tinted into small translucent red sparks.</summary>
[DefaultExecutionOrder(11001), DisallowMultipleComponent, RequireComponent(typeof(ParticleSystem))]
public sealed class FireballImpactEffect : MonoBehaviour
{
    [Header("Subtle fire impact")]
    [SerializeField] private Color sparkColor = new Color(.95f, .18f, .07f, 1);
    [SerializeField, Range(0, .8f)] private float peakOpacity = .48f;
    [Header("Impact draw order")]
    [SerializeField] private int sortingOffset = 1;
    [SerializeField] private int fallbackSortingOrder = 1200;
    private ParticleSystemRenderer sparks;
    private SortingGroup targetGroup;
    private Renderer targetRenderer;
    // Compatibility for the projectile's effect cleanup; there are no extra wisps.
    public float WispLifetime => 0;

    public void Initialize(Component hitTarget)
    {
        var particles = GetComponent<ParticleSystem>();
        var main = particles.main;
        var tint = sparkColor; tint.a = Mathf.Clamp(peakOpacity, 0, .8f); main.startColor = tint;
        var fade = particles.colorOverLifetime; fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
            new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(.7f, .35f), new GradientAlphaKey(0, 1) });
        fade.color = gradient;
        sparks = GetComponent<ParticleSystemRenderer>();
        if (hitTarget)
        {
            targetGroup = hitTarget.GetComponentInParent<SortingGroup>();
            foreach (var image in hitTarget.GetComponentsInChildren<SpriteRenderer>())
                if (image && image.sprite && (!targetRenderer || image.bounds.size.sqrMagnitude > targetRenderer.bounds.size.sqrMagnitude)) targetRenderer = image;
        }
        UpdateSorting();
    }
    private void LateUpdate() => UpdateSorting();
    private void UpdateSorting()
    {
        if (!sparks) return;
        sparks.sortingLayerID = targetGroup ? targetGroup.sortingLayerID : targetRenderer ? targetRenderer.sortingLayerID : 0;
        sparks.sortingOrder = Mathf.Clamp(targetGroup ? targetGroup.sortingOrder + sortingOffset : targetRenderer ? targetRenderer.sortingOrder + sortingOffset : fallbackSortingOrder, short.MinValue, short.MaxValue);
    }
}
