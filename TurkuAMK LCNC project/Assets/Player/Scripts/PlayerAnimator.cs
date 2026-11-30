using System;
using UnityEngine;

public enum PlayerDirection { North, NorthEast, East, SouthEast, South, SouthWest, West, NorthWest }

/// <summary>Eight WASD directions, README walk cycles and a once-only directional death animation.</summary>
[DefaultExecutionOrder(50), DisallowMultipleComponent, RequireComponent(typeof(PlayerMovement))]
public sealed class PlayerAnimator : MonoBehaviour
{
    [Header("Visual body (physics stays on the player root)")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField, Min(.01f)] private float visualScale = 2.35f;
    [SerializeField] private Vector2 visualOffset;
    [SerializeField] private Vector2 initialFacing = new Vector2(1, -1);
    [Header("Animation")]
    [SerializeField, Min(.01f)] private float animationSpeed = 1;
    [SerializeField, Min(.1f)] private float walkFramesPerSecond = 8;
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 10;
    [SerializeField, Range(0, 20)] private float directionHysteresis = 5;
    [Tooltip("Ignore brief blocked physics ticks instead of flickering between idle and walk. Releasing movement still stops immediately.")]
    [SerializeField, Range(0, .25f)] private float movementStopGraceTime = .08f;
    [SerializeField] private DirectionFrames[] directions;

    [Serializable] public sealed class DirectionFrames
    {
        public PlayerDirection direction;
        public Sprite idle;
        [Tooltip("The four supplied walk poses, in their README order. No mirroring or rotation.")]
        public Sprite[] walk;
        [Tooltip("Optional direction-specific attack poses; empty holds this direction's idle stance.")]
        public Sprite[] attack;
        [Tooltip("Optional relative pose times, one per attack sprite. Wind-up and recovery are normalized separately; the contact pose keeps the gameplay hit duration. Include idle at both ends for a complete return.")]
        public float[] attackFrameWeights;
        [Min(0)] public int attackContactFrame = 5;
        [Tooltip("Hammer head on the contact pose, measured from the texture's top-left corner.")]
        public Vector2 attackContactPixel;
        [Tooltip("Include the forward arc of a foreshortened swing in melee reach. Projectiles always leave the actual hammer head.")]
        [Range(0, 1)] public float meleeSweepBlend;
        [Tooltip("Held hammer on the idle pose, measured from its texture's top-left corner.")]
        public Vector2 idleHammerPixel;
        [Tooltip("First through Eighth, played once and held on the final frame.")]
        public Sprite[] death;
    }

    public PlayerDirection Facing { get; private set; } = PlayerDirection.South;
    public Vector2 FacingDirection => DirectionVector(Facing);
    public bool IsDying { get; private set; }
    public bool HasAttackAnimation => Find(Facing)?.attack is { Length: > 0 };
    public float MeleeSweepBlend => Find(Facing)?.meleeSweepBlend ?? 0;
    public SpriteRenderer Renderer => spriteRenderer;

    private PlayerMovement movement;
    private PlayerAttack attack;
    private bool wasMoving;
    private float walkTime, deathStarted;
    private float lastMovementTime = float.NegativeInfinity;
    private Sprite[] deathFrames;
    private bool attackVisual, turning, swinging;
    private int turnFrom, turnTo, turnSign, turnSteps;
    private float turnStarted, turnStepTime, swingStarted, swingWindup, swingActive, swingRecovery;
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
        if (attackVisual)
        {
            if (turning)
            {
                int step = Mathf.Min(turnSteps, Mathf.FloorToInt((Time.time - turnStarted) / turnStepTime));
                Facing = (PlayerDirection)((turnFrom + turnSign * step + 16) % 8);
                if (step == turnSteps) { Facing = (PlayerDirection)turnTo; turning = false; }
                Show(Find(Facing)?.idle);
            }
            else if (swinging) ShowSwing();
            else Show(Find(Facing)?.idle);
            return;
        }
        bool striking = attack && attack.IsAttacking;
        Vector2 input = striking ? attack.AttackDirection : movement ? movement.MoveInput : Vector2.zero;
        if (input.sqrMagnitude > .0001f) Face(input);
        var frames = Find(Facing);
        if (frames == null) return;
        bool hasMovementInput = movement && movement.MoveInput.sqrMagnitude > .0001f;
        if (hasMovementInput && movement.IsMoving) lastMovementTime = Time.time;
        if (!hasMovementInput) lastMovementTime = float.NegativeInfinity;
        bool moving = hasMovementInput && !striking &&
            (movement.IsMoving || Time.time - lastMovementTime <= movementStopGraceTime);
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
        attackVisual = turning = swinging = false;
        wasMoving = false;
        deathStarted = Time.unscaledTime;
        deathFrames = Find(Facing)?.death;
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return deathFrames.Length / Mathf.Max(.01f, deathFramesPerSecond * animationSpeed);
    }

    public float BeginAttackTurn(Vector2 direction, float secondsPerSector)
    {
        if (IsDying) return 0;
        turnFrom = (int)Facing;
        float angle = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
        turnTo = Mathf.FloorToInt(Mathf.Repeat(angle + 22.5f, 360) / 45);
        int difference = (turnTo - turnFrom + 12) % 8 - 4;
        turnSign = difference < 0 ? -1 : 1;
        turnSteps = Mathf.Abs(difference);
        turnStepTime = Mathf.Max(.005f, secondsPerSector);
        turnStarted = Time.time;
        attackVisual = true; swinging = false; turning = turnSteps > 0;
        Show(Find(Facing)?.idle);
        return turnSteps * turnStepTime;
    }

    public void BeginSwing(float windup, float active, float recovery)
    {
        if (IsDying) return;
        Facing = (PlayerDirection)turnTo;
        turning = false; swinging = attackVisual = true;
        swingStarted = Time.time;
        swingWindup = Mathf.Max(.01f, windup); swingActive = Mathf.Max(.01f, active); swingRecovery = Mathf.Max(.01f, recovery);
        ShowSwing();
    }

    private void ShowSwing()
    {
        var frames = Find(Facing);
        if (frames == null) return;
        if (frames.attack == null || frames.attack.Length == 0) { Show(frames.idle); return; }
        int contact = Mathf.Clamp(frames.attackContactFrame, 0, frames.attack.Length - 1);
        float elapsed = Time.time - swingStarted;
        if (frames.attackFrameWeights != null && frames.attackFrameWeights.Length == frames.attack.Length)
        {
            if (elapsed < swingWindup)
                Show(WeightedPose(frames, 0, contact, elapsed / swingWindup));
            else if (elapsed < swingWindup + swingActive) Show(frames.attack[contact]);
            else Show(WeightedPose(frames, contact + 1, frames.attack.Length,
                (elapsed - swingWindup - swingActive) / swingRecovery));
            return;
        }
        if (elapsed < swingWindup)
            Show(frames.attack[Mathf.Min(Mathf.Max(0, contact - 1), Mathf.FloorToInt(elapsed / swingWindup * Mathf.Max(1, contact)))]);
        else if (elapsed < swingWindup + swingActive) Show(frames.attack[contact]);
        else
        {
            float t = (elapsed - swingWindup - swingActive) / swingRecovery;
            int follow = frames.attack.Length - contact - 1;
            Show(t >= .7f || follow == 0 ? frames.idle : frames.attack[contact + 1 + Mathf.Min(follow - 1, Mathf.FloorToInt(t / .7f * follow))]);
        }
    }

    private static Sprite WeightedPose(DirectionFrames frames, int begin, int end, float progress)
    {
        if (begin >= end) return frames.idle;
        float total = 0;
        for (int i = begin; i < end; i++) total += Mathf.Max(.01f, frames.attackFrameWeights[i]);
        float time = Mathf.Clamp01(progress) * total;
        for (int i = begin; i < end; i++)
        {
            time -= Mathf.Max(.01f, frames.attackFrameWeights[i]);
            if (time < 0 || i == end - 1) return frames.attack[i];
        }
        return frames.idle;
    }

    public Vector2 ShowImpactAndGetHammerPoint()
    {
        var frames = Find(Facing);
        if (frames == null || !spriteRenderer) return transform.position;
        bool hasPose = frames.attack != null && frames.attack.Length > 0;
        Show(hasPose ? frames.attack[Mathf.Clamp(frames.attackContactFrame, 0, frames.attack.Length - 1)] : frames.idle);
        var sprite = spriteRenderer.sprite;
        if (!sprite) return transform.position;
        Vector2 pixel = hasPose ? frames.attackContactPixel : frames.idleHammerPixel;
        var local = new Vector3((pixel.x - sprite.pivot.x) / sprite.pixelsPerUnit,
            (sprite.rect.height - pixel.y - sprite.pivot.y) / sprite.pixelsPerUnit);
        return spriteRenderer.transform.TransformPoint(local);
    }

    public void EndAttack()
    {
        attackVisual = turning = swinging = false;
        if (!IsDying) Show(Find(Facing)?.idle);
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
