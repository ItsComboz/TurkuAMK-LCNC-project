using System;
using UnityEngine;

public enum SlabMihailDirection { North, NorthEast, East, SouthEast, South, SouthWest, West, NorthWest }

/// <summary>Eight directional views and a single, grounded death cycle.</summary>
[DefaultExecutionOrder(-100), DisallowMultipleComponent]
public sealed class SlabMihailAnimator : MonoBehaviour
{
    [Header("Default artwork")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private Sprite idleSprite;
    [SerializeField] private DirectionSprite[] directions;
    [Header("Facing")]
    [SerializeField] private Camera directionCamera;
    [SerializeField, Range(0, 20)] private float directionHysteresis = 7;
    [Header("Optional legacy cycles")]
    [SerializeField] private Sprite[] walkFrames;
    [SerializeField] private Sprite[] attackFrames;
    [SerializeField, Min(.1f)] private float framesPerSecond = 6;
    [Header("Death and corpse fade (unscaled seconds)")]
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 9;
    [SerializeField] private Material corpseFadeMaterial;
    [SerializeField, Range(0, 3)] private float corpseBlurPixels = 1.4f;
    [Header("Placement")]
    [SerializeField] private Vector2 visualOffset = new Vector2(0, -.925f);
    [SerializeField, Min(.01f)] private float visualScale = 2.5f;
    [SerializeField, Min(0)] private float jumpHeight = 1.8f;

    [Serializable]
    public sealed class DirectionSprite
    {
        public SlabMihailDirection direction;
        public Sprite sprite;
        [Tooltip("First through Eighth, played once in the direction at death.")]
        public Sprite[] death;
    }

    public SlabMihailDirection Facing { get; private set; } = SlabMihailDirection.South;
    public bool IsDying { get; private set; }
    private SlabMihailMovement movement;
    private Sprite fallbackSprite;
    private MaterialPropertyBlock properties;
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");
    private static readonly int MainTexelSize = Shader.PropertyToID("_MainTex_TexelSize");
    private static readonly int DeathBlur = Shader.PropertyToID("_DeathBlur");
    private static readonly int DeathFade = Shader.PropertyToID("_DeathFade");
    private Sprite[] deathFrames;
    private double deathStart;
    private bool fadingCorpse;
    private Color corpseColor;
    private void Awake()
    {
        movement = GetComponent<SlabMihailMovement>();
        if (!spriteRenderer) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (!spriteRenderer)
        {
            var visual = new GameObject("Visual");
            visual.transform.SetParent(transform, false);
            spriteRenderer = visual.AddComponent<SpriteRenderer>();
        }
        Sprite initial = FindSprite(Facing);
        if (!initial) initial = idleSprite;
        if (!initial)
        {
            fallbackSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f), 1);
            spriteRenderer.sprite = fallbackSprite;
            spriteRenderer.color = new Color(.48f, .46f, .43f, 1);
        }
        else
        {
            spriteRenderer.color = Color.white;
            Show(initial);
        }
        PositionVisual();
    }

    private void OnValidate() => PositionVisual();

    private void LateUpdate()
    {
        if (IsDying)
        {
            if (!fadingCorpse && deathFrames != null && deathFrames.Length > 0)
            {
                int frame = Mathf.Clamp((int)((Time.unscaledTimeAsDouble - deathStart) * deathFramesPerSecond), 0, deathFrames.Length - 1);
                Show(deathFrames[frame]);
            }
            PositionVisual();
            return;
        }
        if (!movement || movement.IsDead || !spriteRenderer) return;
        if (movement.Target && !movement.IsBusy) Face(movement.TargetCenter - movement.BodyCenter);
        else if(movement.IsMoving && (!movement.IsBusy || movement.IsReturningHome))Face(movement.Velocity);
        Sprite directional = FindSprite(Facing);
        if (directional) Show(directional);
        else
        {
            Sprite[] cycle = movement.IsBusy && !movement.IsReturningHome ? attackFrames : movement.IsMoving ? walkFrames : null;
            if (cycle != null && cycle.Length > 0)
                Show(cycle[Mathf.FloorToInt(Time.time * framesPerSecond) % cycle.Length]);
            else if (idleSprite) Show(idleSprite);
        }
        PositionVisual();
    }

    public void Face(Vector2 direction)
    {
        if (IsDying || direction.sqrMagnitude < .0001f) return;
        if (!directionCamera) directionCamera = Camera.main;
        Vector2 right = directionCamera ? (Vector2)directionCamera.transform.right : Vector2.right;
        Vector2 up = directionCamera ? (Vector2)directionCamera.transform.up : Vector2.up;
        float angle = Mathf.Atan2(Vector2.Dot(direction, right), Vector2.Dot(direction, up)) * Mathf.Rad2Deg;
        if (Mathf.Abs(Mathf.DeltaAngle((int)Facing * 45, angle)) < 22.5f + directionHysteresis) return;
        Facing = (SlabMihailDirection)Mathf.FloorToInt(Mathf.Repeat(angle + 22.5f, 360) / 45);
    }

    private Sprite FindSprite(SlabMihailDirection direction)
    {
        if (directions != null)
            foreach (var view in directions)
                if (view != null && view.direction == direction) return view.sprite;
        return null;
    }

    public float BeginDeath()
    {
        if (IsDying) return 0;
        IsDying = true;
        deathStart = Time.unscaledTimeAsDouble;
        if (directions != null)
            foreach (var view in directions)
                if (view != null && view.direction == Facing) { deathFrames = view.death; break; }
        PositionVisual();
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return deathFrames.Length / Mathf.Max(.1f, deathFramesPerSecond);
    }

    public void BeginCorpseFade()
    {
        if (fadingCorpse || !spriteRenderer) return;
        if (deathFrames != null && deathFrames.Length > 0) Show(deathFrames[deathFrames.Length - 1]);
        fadingCorpse = true;
        corpseColor = spriteRenderer.color;
        // Generated death imports use Full Rect, including transparent blur padding.
        if (corpseFadeMaterial) spriteRenderer.sharedMaterial = corpseFadeMaterial;
        SetCorpseFade(0);
    }

    public void SetCorpseFade(float progress)
    {
        if (!fadingCorpse || !spriteRenderer) return;
        float eased = Mathf.SmoothStep(0, 1, Mathf.Clamp01(progress));
        if (!corpseFadeMaterial)
        {
            Color color = corpseColor; color.a *= 1 - eased; spriteRenderer.color = color;
            return;
        }
        if (properties == null) properties = new MaterialPropertyBlock();
        spriteRenderer.GetPropertyBlock(properties);
        properties.SetFloat(DeathBlur, corpseBlurPixels * eased);
        properties.SetFloat(DeathFade, 1 - eased);
        var texture = spriteRenderer.sprite.texture;
        properties.SetVector(MainTexelSize, new Vector4(1f / texture.width, 1f / texture.height, texture.width, texture.height));
        spriteRenderer.SetPropertyBlock(properties);
    }

    private void Show(Sprite sprite)
    {
        if (!sprite) return;
        spriteRenderer.sprite = sprite;
        spriteRenderer.flipX = spriteRenderer.flipY = false;
        if (properties == null) properties = new MaterialPropertyBlock();
        spriteRenderer.GetPropertyBlock(properties);
        properties.SetTexture(MainTex, sprite.texture);
        spriteRenderer.SetPropertyBlock(properties);
    }

    private void PositionVisual()
    {
        if (!spriteRenderer || spriteRenderer.transform == transform) return;
        float lift = movement && movement.IsAirborne ? Mathf.Sin(movement.AirborneProgress * Mathf.PI) * jumpHeight : 0;
        spriteRenderer.transform.localPosition = visualOffset + Vector2.up * lift;
        spriteRenderer.transform.localScale = Vector3.one * visualScale;
        spriteRenderer.transform.localRotation = Quaternion.identity;
        spriteRenderer.spriteSortPoint = SpriteSortPoint.Pivot;
    }

    private void OnDestroy() { if (fallbackSprite) Destroy(fallbackSprite); }
}
