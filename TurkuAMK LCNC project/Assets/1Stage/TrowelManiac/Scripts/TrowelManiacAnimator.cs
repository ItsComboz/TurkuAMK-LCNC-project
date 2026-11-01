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
    [SerializeField, Min(.01f)] private float visualScale = 2;
    [SerializeField] private Vector2 visualOffset = new Vector2(0, -.875f);
    [SerializeField] private int sortingOrder = 1000;
    [Header("Animation")]
    [SerializeField, Min(.1f)] private float walkFramesPerSecond = 8;
    [SerializeField] private DirectionFrames[] directions;

    [Serializable]
    public sealed class DirectionFrames
    {
        public TrowelManiacDirection direction;
        public Sprite idle;
        [Tooltip("Walking cycle, in the order shown by the character README.")]
        public Sprite[] walk;
        [Tooltip("Wind-up, extension, contact (First, Second, Third).")]
        public Sprite[] attack;
    }

    private TrowelManiacMovement movement;
    private float walkTime, attackStart, windup, active, recovery;
    private bool wasMoving, attacking;
    private TrowelManiacDirection attackDirection;
    private MaterialPropertyBlock spriteProperties;
    private static readonly int MainTexture = Shader.PropertyToID("_MainTex");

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
        bool moving = movement.IsMoving && !movement.IsKnockedBack;
        if (!moving || !wasMoving) walkTime = 0;
        if (moving && frames.walk != null && frames.walk.Length > 0)
        {
            Show(frames.walk[Mathf.FloorToInt(walkTime * walkFramesPerSecond) % frames.walk.Length]);
            walkTime += Time.deltaTime;
        }
        else Show(frames.idle);
        wasMoving = moving;
    }

    public void BeginAttack(TrowelManiacDirection direction, float windupDuration, float activeDuration, float recoveryDuration)
    {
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
        attacking = false;
        walkTime = 0;
        if (movement) Show(FindFrames(movement.Facing)?.idle);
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
