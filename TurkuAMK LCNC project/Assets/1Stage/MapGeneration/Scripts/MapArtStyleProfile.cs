using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Applies offline-unified Stage1 artwork once, preserving placement and physics.</summary>
[CreateAssetMenu(menuName = "Horsing Around/Map Art Style")]
public sealed class MapArtStyleProfile : ScriptableObject
{
    [Header("Baked artwork density, matched to the Stage1 display grid")]
    [Tooltip("Recorded by Tools/map_asset_unifier.py. Change its configuration and regenerate to change artwork density.")]
    [SerializeField, Min(1)] private float pixelsPerWorldUnit = 18f;
    [SerializeField] private List<Variant> variants = new List<Variant>();

    [Serializable]
    public sealed class Variant
    {
        public Sprite source;
        public Sprite unified;
        public Vector2 worldScale = Vector2.one;
        [Min(0)] public int padding;
    }

    public float PixelsPerWorldUnit => pixelsPerWorldUnit;
    private Dictionary<Sprite, List<Variant>> lookup;
    private void OnEnable() => lookup = null;
    private void OnValidate() => lookup = null;

    private void BuildLookup()
    {
        if (lookup != null) return;
        lookup = new Dictionary<Sprite, List<Variant>>();
        foreach (var variant in variants)
        {
            if (variant == null || !variant.source || !variant.unified) continue;
            if (!lookup.TryGetValue(variant.source, out var choices)) lookup.Add(variant.source, choices = new List<Variant>());
            choices.Add(variant);
        }
    }

    public int Apply(Transform generatedMap)
    {
        BuildLookup();
        int changed = 0;
        foreach (var renderer in generatedMap.GetComponentsInChildren<SpriteRenderer>(true))
        {
            var source = renderer.sprite;
            if (!source || renderer.forceRenderingOff || !lookup.TryGetValue(source, out var choices)) continue;
            Vector3 scale = renderer.transform.lossyScale;
            Variant best = null; float score = float.PositiveInfinity;
            foreach (var choice in choices)
            {
                float difference = Mathf.Abs(Mathf.Log(Mathf.Max(.0001f, Mathf.Abs(scale.x)) / choice.worldScale.x))
                    + Mathf.Abs(Mathf.Log(Mathf.Max(.0001f, Mathf.Abs(scale.y)) / choice.worldScale.y));
                if (difference < score) { best = choice; score = difference; }
            }
            if (best == null) continue;
            // Scale a visual child independently: the original transforms and
            // collider-bearing renderer retain their original sizes and pivots.
            Vector2 originalSize = source.rect.size / source.pixelsPerUnit;
            Vector2 pixels = best.unified.rect.size;
            Vector2 paddedSize = new Vector2(originalSize.x * pixels.x / (pixels.x - best.padding * 2),
                originalSize.y * pixels.y / (pixels.y - best.padding * 2));
            Vector2 visualScale = paddedSize / (pixels / best.unified.pixelsPerUnit);
            var visual = new GameObject("Unified map artwork");
            visual.layer = renderer.gameObject.layer;
            visual.transform.SetParent(renderer.transform, false);
            visual.transform.localScale = new Vector3(visualScale.x, visualScale.y, 1);
            var image = visual.AddComponent<SpriteRenderer>();
            image.sprite = best.unified;
            image.sharedMaterials = renderer.sharedMaterials;
            image.color = renderer.color;
            image.flipX = renderer.flipX;
            image.flipY = renderer.flipY;
            image.sortingLayerID = renderer.sortingLayerID;
            image.sortingOrder = renderer.sortingOrder;
            image.spriteSortPoint = renderer.spriteSortPoint;
            image.maskInteraction = renderer.maskInteraction;
            image.renderingLayerMask = renderer.renderingLayerMask;
            image.shadowCastingMode = renderer.shadowCastingMode;
            image.receiveShadows = renderer.receiveShadows;
            image.enabled = renderer.enabled;
            renderer.forceRenderingOff = true;
            changed++;
        }
        return changed;
    }
}
