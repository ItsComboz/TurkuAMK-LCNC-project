using System;
using UnityEngine;

public enum PourGuyDirection { North, NorthEast, East, SouthEast, South, SouthWest, West, NorthWest }

/// <summary>Directional sprite cycles; the stable ground point is independent of animation bounds.</summary>
[DisallowMultipleComponent]
public sealed class PourGuyAnimator : MonoBehaviour
{
    [Header("Visual body")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField, Min(.01f)] private float visualScale = 2.35f;
    [SerializeField] private Vector2 visualOffset = new Vector2(0, -.725f);
    [SerializeField] private Camera directionCamera;
    [SerializeField, Range(0, 20)] private float directionHysteresis = 7;
    [SerializeField, Min(0)] private float facingConfirmationTime = .14f;
    [Header("Animation")]
    [SerializeField, Min(.1f)] private float walkFramesPerSecond = 9;
    [SerializeField] private ActorStridePlayback.Settings stride = new ActorStridePlayback.Settings { referenceSpeed = 2, referencePoseCount = 6 };
    [SerializeField, Range(0, .35f)] private float attackIdleHoldFraction = .12f;
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 10;
    [SerializeField] private float[] deathPoseWeights = { .55f, .8f, 1f, 1.1f, 1.1f, 1f, 1.45f };
    [SerializeField] private DirectionFrames[] directions;

    [Serializable] public sealed class Frame
    {
        public Sprite sprite;
        public bool mirror;
    }
    [Serializable] public sealed class DirectionFrames
    {
        public PourGuyDirection direction;
        public Frame idle;
        public Frame[] walk;
        public int[] walkPlantFrames;
        public float[] walkPoseWeights;
        public Frame[] attack;
        public float[] attackPreparationWeights;
        public float[] attackRecoveryWeights;
        public Frame[] death;
        public float[] deathPoseWeights;
    }

    public PourGuyDirection Facing { get; private set; } = PourGuyDirection.South;
    public bool IsDying { get; private set; }
    public SpriteRenderer Renderer => spriteRenderer;
    private PourGuyMovement movement;
    private Stage1EnemyWorkPost workPost;
    internal void SetWorkPost(Stage1EnemyWorkPost post) => workPost = post;
    private EnemyNavigationAgent navigation;
    private readonly EnemyFacingStability facingStability = new EnemyFacingStability();
    private float attackStart, windup, release, recovery;
    private double deathStart;
    private bool attacking;
    private readonly ActorStridePlayback walkPlayback = new ActorStridePlayback();
    private Frame[] deathFrames;
    private float[] activeDeathWeights;
    private MaterialPropertyBlock properties;
    private static readonly int MainTex = Shader.PropertyToID("_MainTex");

    private void Awake()
    {
        movement = GetComponent<PourGuyMovement>() ?? GetComponentInParent<PourGuyMovement>();
        if (movement) navigation = movement.GetComponent<EnemyNavigationAgent>();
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
        spriteRenderer.spriteSortPoint = SpriteSortPoint.Pivot;
    }

    private void LateUpdate()
    {
        if (IsDying)
        {
            if (deathFrames != null && deathFrames.Length > 0)
                Show(deathFrames[ActorPoseTiming.Index((float)((Time.unscaledTimeAsDouble - deathStart) / DeathDuration), deathFrames.Length, activeDeathWeights)]);
            return;
        }
        bool onDuty = workPost && workPost.IsOnDuty;
        if (!attacking && movement)
        {
            if (onDuty) Face(workPost.LookDirection);
            else if (navigation && navigation.IsWaitingForDirection) facingStability.Reset();
            else if (movement.IsMoving && !movement.IsRetreating) Face(movement.Velocity);
            else if (movement.Target) Face((Vector2)movement.Target.position - movement.BodyCenter);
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
                Show(t < hold || last == 0 ? frames.idle : frames.attack[ActorPoseTiming.Index((t-hold)/(1-hold), last, frames.attackPreparationWeights)]);
            }
            else if (elapsed < windup + release) Show(frames.attack[last]);
            else
            {
                // Release is held exactly once. Recovery starts with the prior
                // pose, rather than replaying the throw's release frame.
                int index = ActorPoseTiming.Index((elapsed - windup - release) / recovery, last + 1, frames.attackRecoveryWeights);
                Show(index >= last ? frames.idle : frames.attack[last - 1 - index]);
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
        Vector2 right = directionCamera ? (Vector2)directionCamera.transform.right : Vector2.right;
        Vector2 up = directionCamera ? (Vector2)directionCamera.transform.up : Vector2.up;
        float angle = Mathf.Atan2(Vector2.Dot(direction, right), Vector2.Dot(direction, up)) * Mathf.Rad2Deg;
        float current = (int)Facing * 45;
        if (!force && Mathf.Abs(Mathf.DeltaAngle(current, angle)) < 22.5f + directionHysteresis)
        { facingStability.Reset(); return; }
        int requested = Mathf.FloorToInt(Mathf.Repeat(angle + 22.5f, 360) / 45);
        if (facingStability.Confirm((int)Facing,requested,facingConfirmationTime,force)) Facing = (PourGuyDirection)requested;
    }
    public void BeginAttack(Vector2 direction, float windupDuration, float releaseDuration, float recoveryDuration)
    {
        if (IsDying) return;
        Face(direction, true);
        attacking = true; walkPlayback.Reset(); attackStart = Time.time;
        windup = Mathf.Max(.01f, windupDuration); release = Mathf.Max(.01f, releaseDuration); recovery = Mathf.Max(.01f, recoveryDuration);
        var frames = Find(Facing);
        Show(attackIdleHoldFraction > 0 ? frames?.idle : frames?.attack is { Length: > 0 } poses ? poses[0] : frames?.idle);
    }
    public void EndAttack() { attacking = false; walkPlayback.Reset(); if (!IsDying) Show(Find(Facing)?.idle); }
    public float BeginDeath()
    {
        if (IsDying) return 0;
        IsDying = true; attacking = false; walkPlayback.Reset(); deathStart = Time.unscaledTimeAsDouble;
        var frames = Find(Facing);
        deathFrames = frames?.death;
        activeDeathWeights = frames?.deathPoseWeights is { Length: > 0 } ? frames.deathPoseWeights : deathPoseWeights;
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return DeathDuration;
    }
    private float DeathDuration => deathFrames != null ? deathFrames.Length / Mathf.Max(.1f, deathFramesPerSecond) : 0;
    public void HoldCorpse()
    {
        if (deathFrames != null && deathFrames.Length > 0) Show(deathFrames[deathFrames.Length - 1]);
        // Freeze the final sprite before the blur helper replaces its mesh.
        enabled = false;
    }
    private DirectionFrames Find(PourGuyDirection direction)
    {
        if (directions != null) foreach (var frames in directions) if (frames != null && frames.direction == direction) return frames;
        return null;
    }
    private void Show(Frame frame)
    {
        if (!spriteRenderer || frame == null || !frame.sprite) return;
        spriteRenderer.sprite = frame.sprite; spriteRenderer.flipX = frame.mirror; spriteRenderer.flipY = false;
        if (properties == null) properties = new MaterialPropertyBlock();
        spriteRenderer.GetPropertyBlock(properties);
        properties.SetTexture(MainTex, frame.sprite.texture);
        spriteRenderer.SetPropertyBlock(properties);
    }
}
