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
    [SerializeField] private ActorStridePlayback.Settings stride = new ActorStridePlayback.Settings { referenceSpeed = 2.2f };
    [SerializeField, Range(0, .35f)] private float attackIdleHoldFraction = .1f;
    [SerializeField] private float[] attackPreparationWeights = { .2f, .22f, .28f, .3f };
    [SerializeField] private float[] attackRecoveryWeights = { .25f, .24f, .21f, .18f, .12f };
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 10;
    [SerializeField] private float[] deathPoseWeights = { .55f, .8f, 1f, 1.1f, 1.1f, 1f, 1.45f };
    [SerializeField] private DirectionFrames[] directions;

    [Serializable] public sealed class DirectionFrames
    {
        public NailGunnerDirection direction;
        public Sprite idle;
        [Tooltip("README walking order. No mirroring or rotation.")]
        public Sprite[] walk;
        public int[] walkPlantFrames;
        public float[] walkPoseWeights;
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
    private bool attacking;
    private readonly ActorStridePlayback walkPlayback = new ActorStridePlayback();
    private float attackStart, windup, release, recovery;
    private double deathStart;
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
                Show(deathFrames[ActorPoseTiming.Index((float)((Time.unscaledTimeAsDouble - deathStart) / DeathDuration), deathFrames.Length, deathPoseWeights)]);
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
            {
                float t = elapsed / windup, hold = Mathf.Clamp(attackIdleHoldFraction, 0, .35f);
                Show(t < hold || last == 0 ? frames.idle : frames.attack[ActorPoseTiming.Index((t-hold)/(1-hold), last, attackPreparationWeights)]);
            }
            else if (elapsed < windup + release) Show(frames.attack[last]);
            else
            {
                int step = ActorPoseTiming.Index((elapsed - windup - release) / recovery, last + 1, attackRecoveryWeights);
                Show(step >= last ? frames.idle : frames.attack[last - 1 - Mathf.Max(0, step)]);
            }
            return;
        }
        bool moving = movement && (onDuty ? workPost.IsWalking : movement.IsMoving) && !movement.IsKnockedBack;
        float speed = onDuty ? workPost.WalkAnimationSpeed : movement ? Mathf.Clamp(movement.Velocity.magnitude / Mathf.Max(.01f, stride.referenceSpeed), 0, stride.maximumSpeedMultiplier) : 0;
        int pose = walkPlayback.Sample(moving, speed, walkFramesPerSecond, Time.deltaTime, Time.time,
            frames.walk?.Length ?? 0, frames.walkPoseWeights, frames.walkPlantFrames, stride, !onDuty && movement && movement.IsRetreating);
        Show(pose >= 0 ? frames.walk[pose] : frames.idle);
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
        walkPlayback.Reset();
        attackStart = Time.time;
        windup = Mathf.Max(.01f, windupDuration);
        release = Mathf.Max(.01f, releaseDuration);
        recovery = Mathf.Max(.01f, recoveryDuration);
        var poses = Find(Facing)?.attack;
        Show(attackIdleHoldFraction > 0 ? Find(Facing)?.idle : poses != null && poses.Length > 0 ? poses[0] : Find(Facing)?.idle);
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
        walkPlayback.Reset();
        if (!IsDying) Show(Find(Facing)?.idle);
    }
    public float BeginDeath()
    {
        if (IsDying) return 0;
        IsDying = true;
        attacking = false;
        walkPlayback.Reset();
        deathStart = Time.unscaledTimeAsDouble;
        deathFrames = Find(Facing)?.death;
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return DeathDuration;
    }
    private float DeathDuration => deathFrames != null ? deathFrames.Length / Mathf.Max(.1f, deathFramesPerSecond) : 0;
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
