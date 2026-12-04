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
    [SerializeField, Min(0)] private float facingConfirmationTime = .14f;
    [SerializeField, Min(.01f)] private float turnStepDuration = .065f;
    [Header("Directional walking")]
    [SerializeField, Min(.1f)] private float walkFramesPerSecond = 5;
    [Tooltip("World speed at the configured four-pose reference cadence. Extra in-betweens share the same stride duration.")]
    [SerializeField, Min(.1f)] private float referenceWalkSpeed = 1.25f;
    [Tooltip("Briefly finish the current foot plant when coming to a natural stop.")]
    [SerializeField, Range(0, .2f)] private float stopSettleDuration = .07f;
    [SerializeField, Min(.05f)] private float strideResetDelay = .2f;
    [Tooltip("After a full stop, start with a planted foot rather than appearing halfway through a kick.")]
    [SerializeField] private bool startWalkGrounded = true;
    [Header("Ground sprint / lunge")]
    [Tooltip("Faster stride using the moving walk poses, without the idle holds. Never used for the jump ultimate.")]
    [SerializeField, Min(.1f)] private float sprintFramesPerSecond = 14;
    [Header("Basic strike presentation")]
    [Tooltip("Standing anticipation within the existing wind-up. Changing this does not change hit or projectile timing.")]
    [SerializeField, Range(0, .35f)] private float attackStandingHoldFraction = .12f;
    [Header("Jump ultimate presentation")]
    [SerializeField] private bool showJumpShadow = true;
    [SerializeField] private Vector2 jumpShadowOffset = new Vector2(0, -.81f);
    [SerializeField] private Vector2 jumpShadowSize = new Vector2(1.7f, .42f);
    [SerializeField, Range(0, .5f)] private float jumpShadowOpacity = .23f;
    [SerializeField] private int jumpShadowSortingOrder = 2;
    [Header("Shared landing dust and concrete")]
    [SerializeField] private SlabMihailImpactEffect.Settings landingImpact = new SlabMihailImpactEffect.Settings();
    [Header("Optional legacy cycles")]
    [SerializeField] private Sprite[] walkFrames;
    [SerializeField] private Sprite[] attackFrames;
    [SerializeField, Min(.1f)] private float framesPerSecond = 6;
    [Header("Death and corpse fade (unscaled seconds)")]
    [SerializeField, Min(.1f)] private float deathFramesPerSecond = 9;
    [Tooltip("Relative pose durations: quick recoil, accelerating fall, then a short landing hold. Total cycle duration stays unchanged.")]
    [SerializeField] private float[] deathPoseWeights = { .5f, .7f, 1f, 1.05f, 1.1f, 1.05f, 1f, 1.6f };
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
        [Tooltip("One complete stride, including any reviewed passing poses. Standing poses are filtered out for older prefabs.")]
        public Sprite[] walk;
        [Tooltip("Relative durations of the moving walk poses. Empty uses equal durations; the complete stride keeps the same cadence.")]
        public float[] walkPoseWeights;
        [Tooltip("Grounded walk poses to settle into when stopping. Empty retains the original four-pose settling behavior.")]
        public Sprite[] walkSettleFrames;
        [Tooltip("Preparation poses followed by contact. NorthWest uses four poses; other directions use three.")]
        public Sprite[] attack;
        [Tooltip("Optional additional wind-up poses, after the initial standing hold and before contact. Contact remains the last attack pose.")]
        public Sprite[] attackPreparation;
        [Tooltip("Relative wind-up pose durations. Empty or invalid weights use equal durations without changing the combat window.")]
        public float[] attackPreparationWeights;
        [Tooltip("Optional recovery poses in order, returning from contact to standing. Empty uses the original recovery.")]
        public Sprite[] attackRecovery;
        [Tooltip("Relative recovery pose durations. Empty or invalid weights use equal durations.")]
        public float[] attackRecoveryWeights;
        [Tooltip("Hammer contact point, in pixels from the attack texture's top-left corner.")]
        public Vector2 attackHammerPixel;
        [Tooltip("Held hammer on this direction's standing pose, in pixels from the texture's top-left corner.")]
        public Vector2 idleHammerPixel;
        [Tooltip("First through Eighth, played once in the direction at death.")]
        public Sprite[] death;
        [Tooltip("Jump ultimate preparation, including standing and the crouch/rebound. Empty keeps this direction's standing view.")]
        public Sprite[] ultimateWindup;
        public float[] ultimateWindupWeights;
        [Tooltip("Takeoff through descent. Ground contact belongs to recovery, never to the airborne interval.")]
        public Sprite[] ultimateFlight;
        public float[] ultimateFlightWeights;
        [Tooltip("Ground impact, lifting the tool and returning to standing. Starts on the physics landing event.")]
        public Sprite[] ultimateRecovery;
        public float[] ultimateRecoveryWeights;
        [Tooltip("Ground contact point on the ultimate's landing image, in pixels from its top-left corner.")]
        public Vector2 ultimateImpactPixel;
    }

    public SlabMihailDirection Facing { get; private set; } = SlabMihailDirection.South;
    public bool IsDying { get; private set; }
    public bool IsAttacking => basicAttack && !IsDying;
    public bool IsTurning => Facing != requestedFacing && !IsDying;
    public float MaximumTurnDuration => 4 * Mathf.Max(.01f, turnStepDuration);
    private SlabMihailMovement movement;
    private EnemyNavigationAgent navigation;
    private readonly EnemyFacingStability facingStability = new EnemyFacingStability();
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
    private SlabMihailDirection requestedFacing = SlabMihailDirection.South;
    private float nextTurnStep, walkTime;
    private bool wasWalking;
    private float stoppedAt = float.NegativeInfinity;
    private int settlingPose;
    private bool basicAttack;
    private float attackStarted, attackWindup, attackActive, attackRecovery;
    private SlabMihailDirection attackFacing;
    private bool ultimatePresentation, ultimateInFlight, ultimateLanded;
    private SlabMihailDirection ultimateFacing;
    private float ultimateStarted, ultimateWindupDuration, ultimateRecoveryStarted, ultimateRecoveryDuration;
    private float ultimatePreparationStarted = float.NaN;
    private SpriteRenderer jumpShadow;
    private Sprite jumpShadowSprite;
    private Texture2D jumpShadowTexture;
    private void Awake()
    {
        movement = GetComponent<SlabMihailMovement>();
        if (movement) movement.SlamLanded += OnUltimateLanded;
        navigation = GetComponent<EnemyNavigationAgent>();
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
                float progress = (float)((Time.unscaledTimeAsDouble - deathStart) / DeathDuration);
                int frame = WeightedIndex(progress, deathPoseWeights, deathFrames.Length);
                Show(deathFrames[frame]);
            }
            PositionVisual();
            return;
        }
        if (!movement || movement.IsDead || !spriteRenderer) return;
        if (ultimatePresentation)
        {
            if (movement.State == SlabMihailMovement.MovementState.SlamWindup || movement.IsAirborne || movement.IsSlamRecovering)
            {
                if (!ultimateInFlight) AdvanceFacing();
                ShowUltimate(); PositionVisual(); return;
            }
            EndUltimate();
        }
        if (basicAttack)
        {
            ShowBasicAttack();
            PositionVisual();
            return;
        }
        bool sprinting = movement.State == SlabMihailMovement.MovementState.Lunge;
        if(navigation && navigation.IsWaitingForDirection && !movement.IsBusy) facingStability.Reset();
        else if(movement.IsMoving && (!movement.IsBusy || movement.IsReturningHome || sprinting))Face(movement.Velocity, false);
        else if (movement.Target && !movement.IsBusy) Face(movement.TargetCenter - movement.BodyCenter, false);
        AdvanceFacing();
        var view = FindView(Facing);
        bool walking = !movement.IsAirborne && movement.IsMoving && movement.Velocity.sqrMagnitude > .0016f &&
            (!movement.IsBusy || movement.IsReturningHome || sprinting);
        bool hasCycle = view?.walk != null && MovingPoseCount(view) > 0;
        if (walking && hasCycle)
        {
            if (!wasWalking && Time.time - stoppedAt >= strideResetDelay)
                walkTime = startWalkGrounded ? WalkPosePhase(view, SettlingPose(view, 0)) : 0;
            // Phase is shared across direction and speed changes. Neither a
            // turn nor a sprint restart the same foot halfway through a stride.
            // Ordered turns change the view, not the action. Showing a standing
            // pose between moving sectors made each corner visibly hitch.
            Show(MovingPose(view, WalkPoseIndex(view, walkTime)));
            float cadence = sprinting ? sprintFramesPerSecond :
                walkFramesPerSecond * Mathf.Clamp(movement.Velocity.magnitude / referenceWalkSpeed, 0, 1.6f);
            walkTime = Mathf.Repeat(walkTime + Time.deltaTime * Mathf.Max(0, cadence), 4);
        }
        else if (view?.sprite)
        {
            if (wasWalking)
            {
                stoppedAt = Time.time;
                settlingPose = SettlingPose(view, WalkPoseIndex(view, walkTime));
                // A short hesitation resumes from the foot we actually planted,
                // instead of snapping back to the airborne pose before the stop.
                if (hasCycle) walkTime = WalkPosePhase(view, settlingPose);
            }
            bool settle = hasCycle && !IsTurning && !movement.IsAirborne && !movement.IsBusy &&
                Time.time - stoppedAt < stopSettleDuration;
            Show(settle ? MovingPose(view, settlingPose) : view.sprite);
            if (movement.IsBusy || movement.IsAirborne || Time.time - stoppedAt >= strideResetDelay) walkTime = 0;
        }
        else
        {
            Sprite[] cycle = movement.IsBusy && !movement.IsReturningHome ? attackFrames : movement.IsMoving ? walkFrames : null;
            if (cycle != null && cycle.Length > 0)
                Show(cycle[Mathf.FloorToInt(Time.time * framesPerSecond) % cycle.Length]);
            else if (idleSprite) Show(idleSprite);
        }
        wasWalking = walking;
        PositionVisual();
    }

    private static int MovingPoseCount(DirectionSprite view)
    {
        if (view?.walk == null) return 0;
        int movingPoses = 0;
        foreach (var frame in view.walk) if (frame && frame != view.sprite) movingPoses++;
        return movingPoses;
    }

    private static int WalkPoseIndex(DirectionSprite view, float phase) =>
        WeightedIndex(phase / 4, view?.walkPoseWeights, MovingPoseCount(view));

    private static float WalkPosePhase(DirectionSprite view, int pose)
    {
        int count = MovingPoseCount(view);
        if (count == 0) return 0;
        pose = Mathf.Clamp(pose, 0, count - 1);
        if (!TryWeightTotal(view.walkPoseWeights, count, out double total)) return (pose + .5f) * 4 / count;
        double position = view.walkPoseWeights[pose] * .5;
        for (int i = 0; i < pose; i++) position += view.walkPoseWeights[i];
        return (float)(position / total * 4);
    }

    private static int SettlingPose(DirectionSprite view, int current)
    {
        int count = MovingPoseCount(view);
        if (count == 0) return 0;
        if (view.walkSettleFrames != null && view.walkSettleFrames.Length > 0)
            for (int step = 0; step < count; step++)
            {
                int candidate = (current + step) % count;
                if (Array.IndexOf(view.walkSettleFrames, MovingPose(view, candidate)) >= 0) return candidate;
            }
        return (current & 1) == 0 ? (current + 1) % count : current;
    }

    // Durations are relative, so adding a pose never extends the combat window
    // or stride. Invalid Inspector weights fall back to equal timing.
    private static int WeightedIndex(float progress, float[] weights, int count)
    {
        if (count <= 1) return 0;
        progress = Mathf.Clamp01(progress);
        if (!TryWeightTotal(weights, count, out double total)) return Mathf.Min(Mathf.FloorToInt(progress * count), count - 1);
        double position = progress * total;
        for (int i = 0; i < count - 1; i++)
        {
            if (position < weights[i]) return i;
            position -= weights[i];
        }
        return count - 1;
    }

    private static bool TryWeightTotal(float[] weights, int count, out double total)
    {
        total = 0;
        if (weights == null || weights.Length != count) return false;
        foreach (float weight in weights)
        {
            if (weight <= 0 || float.IsNaN(weight) || float.IsInfinity(weight)) return false;
            total += weight;
        }
        return total > 0;
    }

    private static Sprite MovingPose(DirectionSprite view, int selected)
    {
        int movingPoses = MovingPoseCount(view);
        if (movingPoses == 0) return view.sprite;
        selected %= movingPoses;
        foreach (var frame in view.walk)
            if (frame && frame != view.sprite && selected-- == 0) return frame;
        return view.sprite;
    }

    // Explicit attack requests commit immediately; ordinary locomotion confirms first.
    public void Face(Vector2 direction, bool force = true)
    {
        if (IsDying || basicAttack || (ultimatePresentation && ultimateInFlight) || direction.sqrMagnitude < .0001f) return;
        if (!directionCamera) directionCamera = Camera.main;
        Vector2 right = directionCamera ? (Vector2)directionCamera.transform.right : Vector2.right;
        Vector2 up = directionCamera ? (Vector2)directionCamera.transform.up : Vector2.up;
        float angle = Mathf.Atan2(Vector2.Dot(direction, right), Vector2.Dot(direction, up)) * Mathf.Rad2Deg;
        if (Mathf.Abs(Mathf.DeltaAngle((int)requestedFacing * 45, angle)) < 22.5f + directionHysteresis)
        { facingStability.Reset(); return; }
        int requested = Mathf.FloorToInt(Mathf.Repeat(angle + 22.5f, 360) / 45);
        if (facingStability.Confirm((int)requestedFacing,requested,facingConfirmationTime,force))
            requestedFacing = (SlabMihailDirection)requested;
    }

    private void AdvanceFacing()
    {
        if (!IsTurning || Time.time < nextTurnStep) return;
        int clockwise = ((int)requestedFacing - (int)Facing + 8) % 8;
        int step = clockwise <= 4 ? 1 : -1;
        Facing = (SlabMihailDirection)(((int)Facing + step + 8) % 8);
        // Never catch up by skipping sectors after a slow frame. Every view is
        // presented for a full interval, including when a turn is redirected.
        nextTurnStep = Time.time + Mathf.Max(.01f, turnStepDuration);
    }

    private DirectionSprite FindView(SlabMihailDirection direction)
    {
        if (directions != null)
            foreach (var view in directions)
                if (view != null && view.direction == direction) return view;
        return null;
    }

    private Sprite FindSprite(SlabMihailDirection direction) => FindView(direction)?.sprite;

    public void BeginBasicAttack(float windup, float active, float recovery)
    {
        if (IsDying) return;
        basicAttack = true; attackFacing = Facing; requestedFacing = Facing;
        attackStarted = Time.time; attackWindup = Mathf.Max(.02f, windup);
        attackActive = Mathf.Max(.02f, active); attackRecovery = Mathf.Max(.02f, recovery);
        wasWalking = false;
        ShowBasicAttack();
    }

    private void ShowBasicAttack()
    {
        var view = FindView(attackFacing);
        if (view?.attack == null || view.attack.Length < 3) { Show(view?.sprite); return; }
        float elapsed = Time.time - attackStarted;
        if (elapsed < attackWindup)
        {
            float t = elapsed / attackWindup;
            float hold = Mathf.Clamp(attackStandingHoldFraction, 0, .35f);
            if (view.attackPreparation != null && view.attackPreparation.Length > 0)
                Show(t < hold ? view.sprite : view.attackPreparation[WeightedIndex(
                    (t - hold) / (1 - hold), view.attackPreparationWeights, view.attackPreparation.Length)]);
            else if (view.attack.Length == 3) Show(t < hold ? view.sprite : view.attack[t < .65f ? 0 : 1]);
            else Show(t < hold ? view.sprite : view.attack[Mathf.Clamp(
                Mathf.FloorToInt((t-hold)/(1-hold)*(view.attack.Length-1)), 0, view.attack.Length-2)]);
        }
        else if (elapsed < attackWindup + attackActive) Show(view.attack[view.attack.Length-1]);
        else
        {
            float t = (elapsed - attackWindup - attackActive) / attackRecovery;
            if (view.attackRecovery != null && view.attackRecovery.Length > 0)
                Show(view.attackRecovery[WeightedIndex(t, view.attackRecoveryWeights, view.attackRecovery.Length)]);
            else Show(t < .45f ? view.attack[1] : t < .82f ? view.attack[0] : view.sprite);
        }
    }

    public Vector2 ShowImpactAndGetHammerPoint(Vector2 committedDirection, float fallbackReach)
    {
        var view = FindView(attackFacing);
        bool hasPose = view?.attack != null && view.attack.Length >= 3;
        Vector2 pixel = hasPose ? view.attackHammerPixel : view != null ? view.idleHammerPixel : Vector2.zero;
        if (view == null || pixel == Vector2.zero)
            return movement.BodyCenter + committedDirection.normalized * fallbackReach;
        Show(hasPose ? view.attack[view.attack.Length-1] : view.sprite);
        var sprite = spriteRenderer.sprite;
        Vector2 local = new Vector2((pixel.x-sprite.pivot.x)/sprite.pixelsPerUnit,
            (sprite.rect.height-pixel.y-sprite.pivot.y)/sprite.pixelsPerUnit);
        return spriteRenderer.transform.TransformPoint(local);
    }

    public void EndBasicAttack()
    {
        basicAttack = false;
        if (!IsDying) Show(FindSprite(Facing));
    }

    public void BeginUltimate(float windup, float recovery)
    {
        if (IsDying) return;
        basicAttack = false; ultimatePresentation = true;
        ultimateInFlight = ultimateLanded = false;
        ultimateStarted = Time.time; ultimateWindupDuration = Mathf.Max(.02f, windup);
        ultimatePreparationStarted = float.NaN;
        ultimateRecoveryDuration = Mathf.Max(.02f, recovery);
        wasWalking = false; walkTime = 0;
        ShowUltimate();
    }

    private void ShowUltimate()
    {
        if (movement.IsAirborne && !ultimateInFlight)
        {
            ultimateInFlight = true; ultimateFacing = Facing; requestedFacing = Facing;
        }
        var view = FindView(ultimateInFlight ? ultimateFacing : Facing);
        Sprite[] poses; float[] weights; float progress;
        if (movement.IsAirborne)
        {
            poses = view?.ultimateFlight; weights = view?.ultimateFlightWeights;
            progress = movement.AirborneProgress;
        }
        else if (ultimateLanded && movement.IsSlamRecovering)
        {
            poses = view?.ultimateRecovery; weights = view?.ultimateRecoveryWeights;
            progress = (Time.time - ultimateRecoveryStarted) / ultimateRecoveryDuration;
        }
        else
        {
            if (IsTurning)
            {
                ultimatePreparationStarted = float.NaN;
                Show(view?.sprite);
                return;
            }
            // Turning uses the same combat wind-up, but must not consume the
            // first crouch poses. Fit the complete preparation into its
            // remaining window; takeoff and damage timing stay unchanged.
            if (float.IsNaN(ultimatePreparationStarted)) ultimatePreparationStarted = Time.time;
            poses = view?.ultimateWindup; weights = view?.ultimateWindupWeights;
            float remaining = Mathf.Max(.02f, ultimateStarted + ultimateWindupDuration - ultimatePreparationStarted);
            progress = (Time.time - ultimatePreparationStarted) / remaining;
        }
        Show(poses is { Length: > 0 } ? poses[WeightedIndex(progress, weights, poses.Length)] : view?.sprite);
    }

    private void OnUltimateLanded()
    {
        if (!ultimatePresentation || IsDying || ultimateLanded) return;
        // FixedUpdate delivers this before damage polling: impact art and lift
        // reach the ground on the very same landing tick as the hit.
        if (!ultimateInFlight) { ultimateInFlight = true; ultimateFacing = Facing; }
        ultimateLanded = true; ultimateRecoveryStarted = Time.time;
        ShowUltimate(); PositionVisual();
        var view = FindView(ultimateFacing);
        Vector3 point = movement.GroundPosition;
        if (view != null && view.ultimateImpactPixel != Vector2.zero && spriteRenderer.sprite)
        {
            var sprite = spriteRenderer.sprite;
            point = spriteRenderer.transform.TransformPoint(new Vector2(
                (view.ultimateImpactPixel.x-sprite.pivot.x)/sprite.pixelsPerUnit,
                (sprite.rect.height-view.ultimateImpactPixel.y-sprite.pivot.y)/sprite.pixelsPerUnit));
        }
        SlabMihailImpactEffect.Play(point, landingImpact, spriteRenderer.sortingLayerID);
    }

    public void EndUltimate()
    {
        ultimatePresentation = ultimateInFlight = ultimateLanded = false;
        wasWalking = false; walkTime = 0;
        if (jumpShadow) jumpShadow.enabled = false;
        if (!IsDying) Show(FindSprite(Facing));
    }

    public float BeginDeath()
    {
        if (IsDying) return 0;
        IsDying = true;
        basicAttack = false;
        ultimatePresentation = ultimateInFlight = ultimateLanded = false;
        requestedFacing = Facing;
        wasWalking = false;
        deathStart = Time.unscaledTimeAsDouble;
        if (directions != null)
            foreach (var view in directions)
                if (view != null && view.direction == Facing) { deathFrames = view.death; break; }
        PositionVisual();
        if (deathFrames == null || deathFrames.Length == 0) return 0;
        Show(deathFrames[0]);
        return DeathDuration;
    }

    private float DeathDuration => deathFrames != null ? deathFrames.Length / Mathf.Max(.1f, deathFramesPerSecond) : 0;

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
        UpdateJumpShadow();
    }

    private void UpdateJumpShadow()
    {
        bool visible = showJumpShadow && movement && movement.IsAirborne && !IsDying;
        if (!visible) { if (jumpShadow) jumpShadow.enabled = false; return; }
        if (!jumpShadow)
        {
            jumpShadowTexture = new Texture2D(32, 12, TextureFormat.RGBA32, false) { name = "Mihail jump shadow", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color[32*12];
            for (int y=0;y<12;y++) for (int x=0;x<32;x++)
            {
                float nx=(x+.5f-16)/16, ny=(y+.5f-6)/6;
                float alpha=Mathf.Clamp01(1-nx*nx-ny*ny);
                pixels[y*32+x]=new Color(0,0,0,alpha*alpha);
            }
            jumpShadowTexture.SetPixels(pixels); jumpShadowTexture.Apply(false,true);
            jumpShadowSprite=Sprite.Create(jumpShadowTexture,new Rect(0,0,32,12),new Vector2(.5f,.5f),32,0,SpriteMeshType.FullRect);
            jumpShadowSprite.hideFlags=HideFlags.HideAndDontSave;
            // Separate from the actor SortingGroup: this must stay on the ground
            // below every actor and raised prop, like the existing target marker.
            var shadowObject=new GameObject("Mihail jump ground shadow");
            jumpShadow=shadowObject.AddComponent<SpriteRenderer>();jumpShadow.sprite=jumpShadowSprite;
            jumpShadow.sortingLayerID=spriteRenderer.sortingLayerID;jumpShadow.sortingOrder=jumpShadowSortingOrder;
        }
        float height=Mathf.Sin(movement.AirborneProgress*Mathf.PI);
        jumpShadow.enabled=true;jumpShadow.transform.position=transform.TransformPoint(jumpShadowOffset);
        jumpShadow.transform.localScale=new Vector3(jumpShadowSize.x,jumpShadowSize.y*32/12,1)*(1-height*.18f);
        jumpShadow.color=new Color(0,0,0,jumpShadowOpacity*(1-height*.35f));
    }

    private void OnDisable() { if (jumpShadow) jumpShadow.enabled=false; }

    private void OnDestroy()
    {
        if (movement) movement.SlamLanded -= OnUltimateLanded;
        if (fallbackSprite) Destroy(fallbackSprite);
        if (jumpShadow) Destroy(jumpShadow.gameObject);
        if (jumpShadowSprite) Destroy(jumpShadowSprite);
        if (jumpShadowTexture) Destroy(jumpShadowTexture);
    }
}
