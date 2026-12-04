using System;
using UnityEngine;

public enum TrowelManiacDirection { North, NorthEast, East, SouthEast, South, SouthWest, West, NorthWest }

/// <summary>Compass sectors are measured on screen, clockwise from the top.</summary>
public static class TrowelManiacDirections
{
    public static TrowelManiacDirection FromWorld(Vector2 direction, Camera camera)
    {
        if (direction.sqrMagnitude < .0001f) return TrowelManiacDirection.South;
        Vector2 right = camera ? ((Vector2)camera.transform.right).normalized : Vector2.right;
        Vector2 up = camera ? ((Vector2)camera.transform.up).normalized : Vector2.up;
        float angle = Mathf.Atan2(Vector2.Dot(direction, right), Vector2.Dot(direction, up)) * Mathf.Rad2Deg;
        return (TrowelManiacDirection)Mathf.FloorToInt(Mathf.Repeat(angle + 22.5f, 360) / 45);
    }

    public static Vector2 ToWorld(TrowelManiacDirection direction, Camera camera)
    {
        float angle = (int)direction * 45 * Mathf.Deg2Rad;
        Vector2 right = camera ? ((Vector2)camera.transform.right).normalized : Vector2.right;
        Vector2 up = camera ? ((Vector2)camera.transform.up).normalized : Vector2.up;
        return (right * Mathf.Sin(angle) + up * Mathf.Cos(angle)).normalized;
    }
}

[DisallowMultipleComponent, RequireComponent(typeof(TrowelManiacMovement))]
public sealed class TrowelManiacAnimator : MonoBehaviour
{
    [Header("Visual body")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField, Min(.01f)] private float visualScale = 1.7f;
    [SerializeField] private Vector2 visualOffset = new Vector2(0, -.875f);
    [SerializeField] private int sortingOrder = 1000;
    [Header("Animation")]
    [SerializeField, Min(.1f)] private float walkFramesPerSecond = 8;
    [SerializeField] private DirectionFrames[] directions;
    [Header("Death and corpse fade")]
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 10;
    [SerializeField] private Material corpseFadeMaterial;
    [SerializeField, Range(0, 3)] private float corpseBlurPixels = 2.5f;

    public bool IsDying { get; private set; }

    [Serializable]
    public sealed class DirectionFrames
    {
        public TrowelManiacDirection direction;
        public Sprite idle;
        [Tooltip("Walking cycle, in the order shown by the character README.")]
        public Sprite[] walk;
        [Tooltip("Wind-up, extension, contact (First, Second, Third).")]
        public Sprite[] attack;
        [Tooltip("Death sequence: First through Seventh. Played once, then hold the final pose.")]
        public Sprite[] death;
    }

    private TrowelManiacMovement movement;
    private Stage1EnemyWorkPost workPost;
    internal void SetWorkPost(Stage1EnemyWorkPost post) => workPost = post;
    private float walkTime, attackStart, windup, active, recovery;
    private bool wasMoving, attacking;
    private TrowelManiacDirection attackDirection;
    private Sprite[] deathFrames;
    private float deathStart;
    private bool fadingCorpse;
    private Sprite corpseQuad;
    private Color corpseColor;
    private MaterialPropertyBlock spriteProperties;
    private static readonly int MainTexture = Shader.PropertyToID("_MainTex");
    private static readonly int MainTexelSize = Shader.PropertyToID("_MainTex_TexelSize");
    private static readonly int DeathBlur = Shader.PropertyToID("_DeathBlur");
    private static readonly int DeathFade = Shader.PropertyToID("_DeathFade");

    private void Awake()
    {
        movement = GetComponent<TrowelManiacMovement>();
        ApplyVisualSettings();
        Show(FindFrames(TrowelManiacDirection.South)?.idle);
    }

    private void OnValidate() => ApplyVisualSettings();

    private void ApplyVisualSettings()
    {
        if (!spriteRenderer) return;
        // Only the art changes scale. The stable physical capsule is independent.
        if (spriteRenderer.transform != transform)
        {
            spriteRenderer.transform.localPosition = visualOffset;
            spriteRenderer.transform.localScale = Vector3.one * visualScale;
        }
        spriteRenderer.transform.localRotation = Quaternion.identity;
        spriteRenderer.flipX = spriteRenderer.flipY = false;
        spriteRenderer.sortingOrder = sortingOrder;
        spriteRenderer.spriteSortPoint = SpriteSortPoint.Pivot;
    }

    private void LateUpdate()
    {
        if (IsDying)
        {
            if (!fadingCorpse && deathFrames != null && deathFrames.Length > 0)
            {
                int frame = Mathf.Clamp(Mathf.FloorToInt((Time.time-deathStart)*deathFramesPerSecond), 0, deathFrames.Length-1);
                Show(deathFrames[frame]);
            }
            return;
        }
        var frames = FindFrames(attacking ? attackDirection : movement.Facing);
        if (frames == null) return;
        if (attacking)
        {
            float elapsed = Time.time - attackStart;
            Sprite pose;
            if (elapsed < windup)
            {
                int step = Mathf.Min(2, Mathf.FloorToInt(elapsed / windup * 3));
                pose = step == 0 ? frames.idle : frames.attack[step - 1];
            }
            else if (elapsed < windup + active) pose = frames.attack[2];
            else
            {
                int step = Mathf.Clamp(Mathf.FloorToInt((elapsed - windup - active) / recovery * 3), 0, 2);
                pose = step == 2 ? frames.idle : frames.attack[1-step];
            }
            Show(pose);
            return;
        }
        bool onDuty = workPost && workPost.IsOnDuty;
        bool moving = (onDuty ? workPost.IsWalking : movement.IsMoving) && !movement.IsKnockedBack;
        if (!moving || !wasMoving) walkTime = 0;
        if (moving && frames.walk != null && frames.walk.Length > 0)
        {
            Show(frames.walk[Mathf.FloorToInt(walkTime * walkFramesPerSecond) % frames.walk.Length]);
            walkTime += Time.deltaTime * (onDuty ? workPost.WalkAnimationSpeed : 1);
        }
        else Show(frames.idle);
        wasMoving = moving;
    }

    public void BeginAttack(TrowelManiacDirection direction, float windupDuration, float activeDuration, float recoveryDuration)
    {
        if (IsDying) return;
        attackDirection = direction;
        windup = Mathf.Max(.01f, windupDuration);
        active = Mathf.Max(.01f, activeDuration);
        recovery = Mathf.Max(.01f, recoveryDuration);
        attackStart = Time.time;
        attacking = true;
        wasMoving = false;
    }

    public void EndAttack()
    {
        if (IsDying) return;
        attacking = false;
        walkTime = 0;
        if (movement) Show(FindFrames(movement.Facing)?.idle);
    }

    public float BeginDeath()
    {
        if (IsDying) return 0;
        IsDying = true;
        attacking = wasMoving = false;
        deathStart = Time.time;
        deathFrames = FindFrames(movement ? movement.Facing : TrowelManiacDirection.South)?.death;
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return deathFrames.Length / Mathf.Max(.1f, deathFramesPerSecond);
    }

    public void BeginCorpseFade()
    {
        if (fadingCorpse || !spriteRenderer) return;
        if (deathFrames != null && deathFrames.Length > 0) Show(deathFrames[deathFrames.Length-1]);
        fadingCorpse = true;
        corpseColor = spriteRenderer.color;
        if (corpseFadeMaterial && spriteRenderer.sprite)
        {
            var sprite = spriteRenderer.sprite;
            // A tight sprite mesh cuts off a blur at the silhouette. Use the
            // original transparent 128px canvas only for the final fading pose.
            corpseQuad = Sprite.Create(sprite.texture, sprite.rect,
                sprite.pivot / sprite.rect.size, sprite.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            corpseQuad.name = "Fading TrowelManiac corpse";
            corpseQuad.hideFlags = HideFlags.HideAndDontSave;
            Show(corpseQuad);
            spriteRenderer.sharedMaterial = corpseFadeMaterial;
        }
        SetCorpseFade(0);
    }

    public void SetCorpseFade(float progress)
    {
        if (!spriteRenderer || !fadingCorpse) return;
        float eased = Mathf.SmoothStep(0, 1, Mathf.Clamp01(progress));
        if (!corpseFadeMaterial)
        {
            spriteRenderer.color = new Color(corpseColor.r, corpseColor.g, corpseColor.b, corpseColor.a*(1-eased));
            return;
        }
        spriteRenderer.GetPropertyBlock(spriteProperties);
        spriteProperties.SetFloat(DeathBlur, corpseBlurPixels*eased);
        spriteProperties.SetFloat(DeathFade, 1-eased);
        var texture = spriteRenderer.sprite.texture;
        spriteProperties.SetVector(MainTexelSize, new Vector4(1f/texture.width,1f/texture.height,texture.width,texture.height));
        spriteRenderer.SetPropertyBlock(spriteProperties);
    }

    private void OnDestroy()
    {
        if (corpseQuad) Destroy(corpseQuad);
    }

    private DirectionFrames FindFrames(TrowelManiacDirection direction)
    {
        if (directions != null)
            foreach (var frames in directions) if (frames != null && frames.direction == direction) return frames;
        return null;
    }

    private void Show(Sprite sprite)
    {
        if (!spriteRenderer || !sprite) return;
        if (spriteRenderer.sprite == sprite && spriteProperties != null) return;
        spriteRenderer.sprite = sprite;
        // Bind each frame to its own renderer. Actors share the same material
        // but must not share the first actor's texture in a batched draw.
        if (spriteProperties == null) spriteProperties = new MaterialPropertyBlock();
        spriteRenderer.GetPropertyBlock(spriteProperties);
        spriteProperties.SetTexture(MainTexture, sprite.texture);
        spriteRenderer.SetPropertyBlock(spriteProperties);
    }
}
