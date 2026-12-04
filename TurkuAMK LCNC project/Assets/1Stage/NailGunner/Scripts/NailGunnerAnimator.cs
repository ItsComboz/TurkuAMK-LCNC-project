using System;
using UnityEngine;

public enum NailGunnerDirection { North, NorthEast, East, SouthEast, South, SouthWest, West, NorthWest }

/// <summary>Eight screen-space directions, with a committed shot and a once-only death cycle.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(NailGunnerMovement))]
public sealed class NailGunnerAnimator : MonoBehaviour
{
    [Header("Visual body (independent of the physical body)")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField, Min(.01f)] private float visualScale = 2.28f;
    [SerializeField] private Vector2 visualOffset = new Vector2(0, -.75f);
    [SerializeField] private Camera directionCamera;
    [SerializeField, Range(0, 20)] private float directionHysteresis = 7;
    [SerializeField, Min(0)] private float facingConfirmationTime = .14f;
    [Header("Animation")]
    [SerializeField, Min(.1f)] private float walkFramesPerSecond = 8;
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 10;
    [SerializeField] private DirectionFrames[] directions;

    [Serializable] public sealed class DirectionFrames
    {
        public NailGunnerDirection direction;
        public Sprite idle;
        [Tooltip("README walking order. No mirroring or rotation.")]
        public Sprite[] walk;
        [Tooltip("First through Fifth; Fifth is the firing pose.")]
        public Sprite[] attack;
        public Sprite[] death;
        [Tooltip("Fifth pose's muzzle in pixels from the 128px canvas's TOP LEFT.")]
        public Vector2 muzzlePixel;
    }

    public NailGunnerDirection Facing { get; private set; } = NailGunnerDirection.South;
    public bool IsDying { get; private set; }
    public SpriteRenderer Renderer => spriteRenderer;
    public Vector2 GroundPoint => transform.TransformPoint(visualOffset);
    private NailGunnerMovement movement;
    private Stage1EnemyWorkPost workPost;
    internal void SetWorkPost(Stage1EnemyWorkPost post) => workPost = post;
    private EnemyNavigationAgent navigation;
    private readonly EnemyFacingStability facingStability = new EnemyFacingStability();
    private bool attacking, wasMoving;
    private float walkTime, attackStart, windup, release, recovery, deathStart;
    private Sprite[] deathFrames;
    private MaterialPropertyBlock properties;
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");

    private void Awake()
    {
        movement = GetComponent<NailGunnerMovement>();
        navigation = GetComponent<EnemyNavigationAgent>();
        if (!spriteRenderer) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        ApplyVisualSettings();
        Show(Find(Facing)?.idle);
    }
    private void OnValidate() => ApplyVisualSettings();
    private void ApplyVisualSettings()
    {
        if (!spriteRenderer) return;
        if (spriteRenderer.transform != transform)
        {
            spriteRenderer.transform.localPosition = visualOffset;
            spriteRenderer.transform.localScale = Vector3.one * visualScale;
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
                    Mathf.FloorToInt((Time.time - deathStart) * deathFramesPerSecond))]);
            return;
        }
        bool onDuty = workPost && workPost.IsOnDuty;
        if (!attacking && movement)
        {
            if (onDuty) Face(workPost.LookDirection);
            else if (navigation && navigation.IsWaitingForDirection) facingStability.Reset();
            else if (movement.IsMoving && !movement.IsRetreating) Face(movement.Velocity);
            else if (movement.Target) Face(movement.TargetCenter - movement.BodyCenter);
        }
        var frames = Find(Facing);
        if (frames == null) return;
        if (attacking && frames.attack != null && frames.attack.Length > 0)
        {
            float elapsed = Time.time - attackStart;
            int last = frames.attack.Length - 1;
            if (elapsed < windup)
                Show(frames.attack[Mathf.Clamp(Mathf.FloorToInt(elapsed / windup * Mathf.Max(1, last)), 0, Mathf.Max(0, last - 1))]);
            else if (elapsed < windup + release) Show(frames.attack[last]);
            else
            {
                int step = Mathf.FloorToInt((elapsed - windup - release) / recovery * (last + 1));
                Show(step >= last ? frames.idle : frames.attack[last - 1 - Mathf.Max(0, step)]);
            }
            return;
        }
        bool moving = movement && (onDuty ? workPost.IsWalking : movement.IsMoving) && !movement.IsKnockedBack;
        if (!moving || !wasMoving) walkTime = 0;
        if (moving && frames.walk != null && frames.walk.Length > 0)
        {
            int step = Mathf.FloorToInt(walkTime * walkFramesPerSecond) % frames.walk.Length;
            if (!onDuty && movement.IsRetreating) step = frames.walk.Length - 1 - step;
            Show(frames.walk[step]);
            walkTime += Time.deltaTime * (onDuty ? workPost.WalkAnimationSpeed : 1);
        }
        else Show(frames.idle);
        wasMoving = moving;
    }

    public void Face(Vector2 direction, bool force = false)
    {
        if (IsDying || direction.sqrMagnitude < .0001f) return;
        if (!directionCamera) directionCamera = Camera.main;
        Vector2 right = directionCamera ? ((Vector2)directionCamera.transform.right).normalized : Vector2.right;
        Vector2 up = directionCamera ? ((Vector2)directionCamera.transform.up).normalized : Vector2.up;
        float angle = Mathf.Atan2(Vector2.Dot(direction, right), Vector2.Dot(direction, up)) * Mathf.Rad2Deg;
        if (!force && Mathf.Abs(Mathf.DeltaAngle((int)Facing * 45, angle)) < 22.5f + directionHysteresis)
        { facingStability.Reset(); return; }
        int requested = Mathf.FloorToInt(Mathf.Repeat(angle + 22.5f, 360) / 45);
        if (facingStability.Confirm((int)Facing,requested,facingConfirmationTime,force)) Facing = (NailGunnerDirection)requested;
    }
    public void BeginAttack(Vector2 direction, float windupDuration, float releaseDuration, float recoveryDuration)
    {
        if (IsDying) return;
        Face(direction, true);
        attacking = true;
        wasMoving = false;
        walkTime = 0;
        attackStart = Time.time;
        windup = Mathf.Max(.01f, windupDuration);
        release = Mathf.Max(.01f, releaseDuration);
        recovery = Mathf.Max(.01f, recoveryDuration);
        var poses = Find(Facing)?.attack;
        Show(poses != null && poses.Length > 0 ? poses[0] : Find(Facing)?.idle);
    }
    public Vector2 ShowFiringPose()
    {
        var frames = Find(Facing);
        if (frames?.attack != null && frames.attack.Length > 0) Show(frames.attack[frames.attack.Length - 1]);
        if (frames == null || !spriteRenderer || !spriteRenderer.sprite) return transform.position;
        var sprite = spriteRenderer.sprite;
        Vector2 pixel = new Vector2(frames.muzzlePixel.x, sprite.rect.height - frames.muzzlePixel.y);
        return spriteRenderer.transform.TransformPoint((pixel - sprite.pivot) / sprite.pixelsPerUnit);
    }
    public void EndAttack()
    {
        attacking = false;
        walkTime = 0;
        if (!IsDying) Show(Find(Facing)?.idle);
    }
    public float BeginDeath()
    {
        if (IsDying) return 0;
        IsDying = true;
        attacking = wasMoving = false;
        deathStart = Time.time;
        deathFrames = Find(Facing)?.death;
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return deathFrames.Length / Mathf.Max(.1f, deathFramesPerSecond);
    }
    public void HoldCorpse()
    {
        if (deathFrames != null && deathFrames.Length > 0) Show(deathFrames[deathFrames.Length - 1]);
        enabled = false;
    }
    private DirectionFrames Find(NailGunnerDirection direction)
    {
        if (directions != null)
            foreach (var frames in directions) if (frames != null && frames.direction == direction) return frames;
        return null;
    }
    private void Show(Sprite sprite)
    {
        if (!spriteRenderer || !sprite) return;
        spriteRenderer.sprite = sprite;
        if (properties == null) properties = new MaterialPropertyBlock();
        spriteRenderer.GetPropertyBlock(properties);
        properties.SetTexture(MainTex, sprite.texture);
        spriteRenderer.SetPropertyBlock(properties);
    }
}
