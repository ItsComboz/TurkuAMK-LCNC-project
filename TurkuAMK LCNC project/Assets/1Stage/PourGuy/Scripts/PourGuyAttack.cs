using UnityEngine;

[DisallowMultipleComponent, RequireComponent(typeof(PourGuyMovement))]
public sealed class PourGuyAttack : MonoBehaviour
{
    [Header("Attack pacing")]
    [SerializeField, Min(0)] private float attackRange = 8;
    [SerializeField, Min(.01f)] private float windupDuration = .7f;
    [SerializeField, Min(.01f)] private float throwDuration = .12f;
    [SerializeField, Min(.01f)] private float recoveryDuration = .3f;
    [SerializeField, Min(0)] private float attackCooldown = 3;
    [SerializeField, Min(0)] private float interruptRecovery = .4f;
    [SerializeField, Min(0)] private int projectileDamage = 10;
    [Header("Flying mortar")]
    [SerializeField] private Sprite[] splashFrames;
    [SerializeField, Min(.01f)] private float projectileFlightTime = .65f;
    [SerializeField, Min(.01f)] private float projectileScale = .9f;
    [SerializeField, Min(0)] private float throwHeight = 1;
    [SerializeField] private Vector2 launchOffset = new Vector2(0, .2f);
    [SerializeField, Min(0)] private float launchForwardOffset = .4f;
    [SerializeField, Min(.01f)] private float impactRadius = .5f;
    [Header("Ground puddle (last Splash frame, never rotated)")]
    [Tooltip("Seconds the puddle stays on the ground and slows characters BEFORE fading.")]
    [SerializeField, Min(.01f)] private float puddleDuration = 5;
    [SerializeField, Min(.01f)] private float puddleRadius = 1.5f;
    [SerializeField, Range(.01f, 1)] private float movementSpeedMultiplier = .5f;
    [SerializeField, Min(.01f)] private float puddleFadeDuration = .65f;
    [SerializeField, Range(0, 3)] private float puddleBlurPixels = 2.5f;
    [SerializeField] private Material puddleFadeMaterial;
    [SerializeField] private int puddleSortingOrder = 10;
    [Tooltip("Trigger footprint in world units per puddle radius; X is horizontal on the ground.")]
    [SerializeField] private Vector2 puddleColliderSize = new Vector2(1.6f, .55f);
    [SerializeField] private Vector2 puddleColliderOffset = new Vector2(0, -.1f);

    public bool HoldsPosition => phase != Phase.Idle;
    public bool IsWindingUp => phase == Phase.Windup;
    private enum Phase { Idle, Windup, Release, Recovery }
    private Phase phase;
    private float phaseEnd, nextAttackTime;
    private Vector2 committedTarget;
    private PourGuyMovement movement;
    private PourGuyAnimator animator;

    private void Awake()
    {
        movement = GetComponent<PourGuyMovement>();
        animator = GetComponent<PourGuyAnimator>();
    }
    private void Update()
    {
        if (movement.IsDead || movement.IsKnockedBack) { CancelAttack(); return; }
        if (phase == Phase.Idle)
        {
            Transform player = movement.Target;
            if (!player || !player.gameObject.activeInHierarchy || Time.time < nextAttackTime) return;
            var collider = player.GetComponent<Collider2D>();
            Vector2 target = collider ? (Vector2)collider.bounds.center : (Vector2)player.position;
            if (Vector2.Distance(movement.BodyCenter, target) > attackRange) return;
            committedTarget = target;
            phase = Phase.Windup; phaseEnd = Time.time + windupDuration;
            if (animator) animator.BeginAttack(target - movement.BodyCenter, windupDuration, throwDuration, recoveryDuration);
            return;
        }
        if (Time.time < phaseEnd) return;
        if (phase == Phase.Windup)
        {
            FireProjectile();
            phase = Phase.Release; phaseEnd = Time.time + throwDuration;
        }
        else if (phase == Phase.Release) { phase = Phase.Recovery; phaseEnd = Time.time + recoveryDuration; }
        else
        {
            phase = Phase.Idle; nextAttackTime = Time.time + attackCooldown;
            if (animator) animator.EndAttack();
        }
    }
    private void FireProjectile()
    {
        if (splashFrames == null || splashFrames.Length < 2)
        { Debug.LogError("Assign the ordered Splash frames to PourGuyAttack.", this); return; }
        Vector2 direction = (committedTarget - movement.BodyCenter).normalized;
        var projectile = new GameObject("PourGuyProjectile").AddComponent<PourGuyProjectile>();
        projectile.transform.position = movement.BodyCenter + launchOffset + direction * launchForwardOffset;
        var renderer = animator ? animator.Renderer : GetComponentInChildren<SpriteRenderer>();
        projectile.Initialize(committedTarget, projectileFlightTime, throwHeight, projectileScale,
            projectileDamage, impactRadius, splashFrames, renderer ? renderer.sharedMaterial : null,
            puddleDuration, puddleRadius, movementSpeedMultiplier, puddleFadeDuration,
            puddleBlurPixels, puddleFadeMaterial, puddleSortingOrder, puddleColliderSize, puddleColliderOffset);
    }
    public void CancelAttack()
    {
        if (phase == Phase.Idle) return;
        phase = Phase.Idle; nextAttackTime = Mathf.Max(nextAttackTime, Time.time + interruptRecovery);
        if (animator) animator.EndAttack();
    }
    private void OnDisable() => CancelAttack();
}
