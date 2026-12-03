using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Small translucent fire wisps above the lighter's one-shot impact sparks.</summary>
[DefaultExecutionOrder(11001), DisallowMultipleComponent, RequireComponent(typeof(ParticleSystem))]
public sealed class FireballImpactEffect : MonoBehaviour
{
    [Header("Fire tick wisps (world units)")]
    [SerializeField] private Sprite fireTickSprite;
    [SerializeField, Range(0, 5)] private int wispCount = 4;
    [SerializeField] private Vector2 wispHeight = new Vector2(.26f, .36f);
    [SerializeField, Range(0, .65f)] private float wispOpacity = .5f;
    [SerializeField, Min(0)] private float spawnRadius = .2f;
    [SerializeField] private Vector2 wispDuration = new Vector2(.44f, .62f);
    [SerializeField] private Vector2 wispRise = new Vector2(.32f, .48f);
    [SerializeField, Min(0)] private float wispSway = .045f;
    [SerializeField, Min(0)] private float wispStagger = .035f;
    [SerializeField, Min(.001f)] private float fadeInDuration = .055f;
    [SerializeField, Min(.001f)] private float fadeOutDuration = .3f;
    [Header("Impact draw order")]
    [SerializeField] private int sortingOffset = 1;
    [SerializeField] private int fallbackSortingOrder = 1200;

    private struct Wisp
    {
        public SpriteRenderer renderer;
        public Vector3 start;
        public float delay, duration, rise, sway, opacity;
    }
    private Wisp[] wisps;
    private ParticleSystemRenderer sparkRenderer;
    private SortingGroup targetGroup;
    private Renderer targetRenderer;
    private float started;
    private bool initialized;

    public float WispLifetime => Mathf.Max(.01f, wispDuration.y) + Mathf.Max(0, wispCount - 1) * wispStagger + .05f;

    public void Initialize(Component hitTarget)
    {
        if (initialized) return;
        initialized = true; started = Time.time;
        sparkRenderer = GetComponent<ParticleSystemRenderer>();
        if (hitTarget)
        {
            targetGroup = hitTarget.GetComponentInParent<SortingGroup>();
            // A root health component often holds its artwork on a child.
            foreach (var image in hitTarget.GetComponentsInChildren<SpriteRenderer>())
                if (image && image.sprite && (!targetRenderer || image.bounds.size.sqrMagnitude > targetRenderer.bounds.size.sqrMagnitude))
                    targetRenderer = image;
            if (!targetRenderer) targetRenderer = hitTarget.GetComponent<Renderer>();
        }
        UpdateSorting();
        if (!fireTickSprite || wispCount <= 0) return;

        // A separate random stream cannot perturb damage, drops or map generation.
        var random = new System.Random(GetEntityId().GetHashCode());
        wisps = new Wisp[Mathf.Clamp(wispCount, 0, 5)];
        for (int i = 0; i < wisps.Length; i++)
        {
            float spread = (i + (float)random.NextDouble()) / wisps.Length;
            Vector3 offset = new Vector3(Mathf.Lerp(-spawnRadius, spawnRadius, spread),
                Mathf.Lerp(-spawnRadius*.35f, spawnRadius*.5f, (float)random.NextDouble()), 0);
            var image = new GameObject("Impact fire wisp").AddComponent<SpriteRenderer>();
            image.gameObject.layer = gameObject.layer;
            image.transform.SetParent(transform, false);
            image.sprite = fireTickSprite;
            if (sparkRenderer && sparkRenderer.sharedMaterial) image.sharedMaterial = sparkRenderer.sharedMaterial;
            // Explicit texture binding also works with the project's custom sprite materials.
            var properties = new MaterialPropertyBlock(); properties.SetTexture("_MainTex", fireTickSprite.texture); image.SetPropertyBlock(properties);
            float height = Mathf.Lerp(wispHeight.x, wispHeight.y, (float)random.NextDouble());
            float size = Mathf.Max(.01f,height) / Mathf.Max(.001f,fireTickSprite.bounds.size.y);
            Vector3 parentScale = transform.lossyScale;
            image.transform.localScale = new Vector3(size / Mathf.Max(.001f,Mathf.Abs(parentScale.x)), size / Mathf.Max(.001f,Mathf.Abs(parentScale.y)), 1);
            image.transform.rotation = Quaternion.identity;
            image.color = Color.clear;
            wisps[i] = new Wisp { renderer=image, start=transform.position+offset,
                delay=i*wispStagger, duration=Mathf.Max(.01f,Mathf.Lerp(wispDuration.x,wispDuration.y,(float)random.NextDouble())),
                rise=Mathf.Lerp(wispRise.x,wispRise.y,(float)random.NextDouble()),
                sway=wispSway*((float)random.NextDouble()*2-1), opacity=wispOpacity*Mathf.Lerp(.8f,1,(float)random.NextDouble()) };
        }
        UpdateSorting();
    }

    private void LateUpdate()
    {
        if (!initialized) return;
        UpdateSorting();
        if (wisps == null) return;
        foreach (var wisp in wisps)
        {
            if (!wisp.renderer) continue;
            float elapsed = Time.time-started-wisp.delay;
            if (elapsed < 0 || elapsed >= wisp.duration) { wisp.renderer.enabled=false; continue; }
            float t=elapsed/wisp.duration;
            float fadeIn=Mathf.SmoothStep(0,1,elapsed/Mathf.Max(.001f,fadeInDuration));
            float fadeOut=1-Mathf.SmoothStep(0,1,(elapsed-wisp.duration+fadeOutDuration)/Mathf.Max(.001f,fadeOutDuration));
            wisp.renderer.enabled=true;
            wisp.renderer.color=new Color(1,1,1,Mathf.Clamp(wisp.opacity,0,.65f)*fadeIn*fadeOut);
            wisp.renderer.transform.position=wisp.start+new Vector3(Mathf.Sin(t*Mathf.PI)*wisp.sway,t*wisp.rise,0);
        }
    }

    private void UpdateSorting()
    {
        int layer=targetGroup ? targetGroup.sortingLayerID : targetRenderer ? targetRenderer.sortingLayerID : 0;
        int order=targetGroup ? targetGroup.sortingOrder+sortingOffset : targetRenderer ? targetRenderer.sortingOrder+sortingOffset : fallbackSortingOrder;
        order=Mathf.Clamp(order,short.MinValue,short.MaxValue);
        if (sparkRenderer) { sparkRenderer.sortingLayerID=layer; sparkRenderer.sortingOrder=order; }
        if (wisps != null)
            foreach(var wisp in wisps)
                if(wisp.renderer) { wisp.renderer.sortingLayerID=layer; wisp.renderer.sortingOrder=Mathf.Min(short.MaxValue,order+1); }
    }
}
