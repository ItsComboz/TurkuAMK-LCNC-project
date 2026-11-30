using System;
using UnityEngine;

public enum PlayerDirection { North, NorthEast, East, SouthEast, South, SouthWest, West, NorthWest }

/// <summary>Eight WASD directions, README walk cycles and a once-only directional death animation.</summary>
[DefaultExecutionOrder(50), DisallowMultipleComponent, RequireComponent(typeof(PlayerMovement))]
public sealed class PlayerAnimator : MonoBehaviour
{
    [Header("Visual body (physics stays on the player root)")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField, Min(.01f)] private float visualScale = 2.4f;
    [SerializeField] private Vector2 visualOffset;
    [SerializeField] private Vector2 initialFacing = Vector2.down;
    [Header("Animation")]
    [SerializeField, Min(.01f)] private float animationSpeed = 1;
    [SerializeField, Min(.1f)] private float walkFramesPerSecond = 8;
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 10;
    [SerializeField, Range(0, 20)] private float directionHysteresis = 5;
    [SerializeField] private DirectionFrames[] directions;

    [Serializable] public sealed class DirectionFrames
    {
        public PlayerDirection direction;
        public Sprite idle;
        [Tooltip("The four supplied walk poses, in their README order. No mirroring or rotation.")]
        public Sprite[] walk;
        [Tooltip("First through Eighth, played once and held on the final frame.")]
        public Sprite[] death;
    }

    public PlayerDirection Facing { get; private set; } = PlayerDirection.South;
    public Vector2 FacingDirection => DirectionVector(Facing);
    public bool IsDying { get; private set; }
    public SpriteRenderer Renderer => spriteRenderer;

    private PlayerMovement movement;
    private PlayerAttack attack;
    private bool wasMoving;
    private float walkTime, deathStarted;
    private Sprite[] deathFrames;
    private MaterialPropertyBlock spriteProperties;
    private Texture lastTexture;
    private static readonly int MainTexture = Shader.PropertyToID("_MainTex");

    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        attack = GetComponent<PlayerAttack>();
        if (!spriteRenderer) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        Face(initialFacing, true);
        ApplyVisualSettings();
        Show(Find(Facing)?.idle);
    }

    private void OnValidate() => ApplyVisualSettings();

    private void ApplyVisualSettings()
    {
        if (!spriteRenderer) return;
        if (spriteRenderer.transform != transform)
        {
            spriteRenderer.transform.localScale = Vector3.one * visualScale;
            spriteRenderer.transform.localPosition = visualOffset;
        }
        spriteRenderer.transform.localRotation = Quaternion.identity;
        spriteRenderer.flipX = spriteRenderer.flipY = false;
        spriteRenderer.spriteSortPoint = SpriteSortPoint.Pivot;
    }

    private void LateUpdate()
    {
        if (IsDying)
        {
            if (deathFrames != null && deathFrames.Length > 0)
                Show(deathFrames[Mathf.Min(deathFrames.Length - 1,
                    Mathf.FloorToInt((Time.unscaledTime - deathStarted) * deathFramesPerSecond * animationSpeed))]);
            return;
        }
        bool striking = attack && attack.IsAttacking;
        Vector2 input = striking ? attack.AttackDirection : movement ? movement.MoveInput : Vector2.zero;
        if (input.sqrMagnitude > .0001f) Face(input);
        var frames = Find(Facing);
        if (frames == null) return;
        bool moving = movement && movement.IsMoving && movement.MoveInput.sqrMagnitude > .0001f && !striking;
        if (!moving || !wasMoving) walkTime = 0;
        if (moving && frames.walk != null && frames.walk.Length > 0)
        {
            Show(frames.walk[Mathf.FloorToInt(walkTime * walkFramesPerSecond) % frames.walk.Length]);
            walkTime += Time.deltaTime * animationSpeed;
        }
        else Show(frames.idle);
        wasMoving = moving;
    }

    public void Face(Vector2 direction, bool force = false)
    {
        if (IsDying || direction.sqrMagnitude < .0001f) return;
        // Match the README keys directly: W is north, D east, S south, A west.
        float angle = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
        if (!force && Mathf.Abs(Mathf.DeltaAngle((int)Facing * 45, angle)) < 22.5f + directionHysteresis) return;
        Facing = (PlayerDirection)Mathf.FloorToInt(Mathf.Repeat(angle + 22.5f, 360) / 45);
    }

    public float BeginDeath()
    {
        if (IsDying) return 0;
        IsDying = true;
        wasMoving = false;
        deathStarted = Time.unscaledTime;
        deathFrames = Find(Facing)?.death;
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return deathFrames.Length / Mathf.Max(.01f, deathFramesPerSecond * animationSpeed);
    }

    private DirectionFrames Find(PlayerDirection direction)
    {
        if (directions != null)
            foreach (var frames in directions)
                if (frames != null && frames.direction == direction) return frames;
        return null;
    }

    private void Show(Sprite sprite)
    {
        if (!spriteRenderer || !sprite) return;
        spriteRenderer.sprite = sprite;
        if (lastTexture == sprite.texture) return;
        if (spriteProperties == null) spriteProperties = new MaterialPropertyBlock();
        spriteRenderer.GetPropertyBlock(spriteProperties);
        spriteProperties.SetTexture(MainTexture, sprite.texture);
        spriteRenderer.SetPropertyBlock(spriteProperties);
        lastTexture = sprite.texture;
    }

    private static Vector2 DirectionVector(PlayerDirection direction)
    {
        switch (direction)
        {
            case PlayerDirection.North: return Vector2.up;
            case PlayerDirection.NorthEast: return new Vector2(1, 1).normalized;
            case PlayerDirection.East: return Vector2.right;
            case PlayerDirection.SouthEast: return new Vector2(1, -1).normalized;
            case PlayerDirection.South: return Vector2.down;
            case PlayerDirection.SouthWest: return new Vector2(-1, -1).normalized;
            case PlayerDirection.West: return Vector2.left;
            default: return new Vector2(-1, 1).normalized;
        }
    }
}
