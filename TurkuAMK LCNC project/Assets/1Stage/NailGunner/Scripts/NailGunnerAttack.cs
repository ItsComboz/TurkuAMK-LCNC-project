using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "TimpuriAttack")]
[DisallowMultipleComponent, RequireComponent(typeof(NailGunnerMovement))]
public class NailGunnerAttack : MonoBehaviour
{
    [Header("Attack timing")]
    [SerializeField, Min(0)] private float attackRange = 8;
    [SerializeField, Min(.01f)] private float windupDuration = .65f;
    [SerializeField, Min(.01f)] private float releaseDuration = .10f;
    [SerializeField, Min(.01f)] private float recoveryDuration = .32f;
    [SerializeField, Min(0)] private float attackCooldown = 2;
    [SerializeField, Min(0)] private float interruptedCooldown = .35f;
    [SerializeField, Min(0)] private float rangeGrace = 1;
    [SerializeField, Min(0)] private float panicDistance = 1.5f;
    [SerializeField, Min(0)] private float approachShotMargin = .5f;
    [Tooltip("Track early, then commit to a dodgeable shot before firing.")]
    [SerializeField, Range(0, 1)] private float aimLockFraction = .75f;
    [SerializeField, Range(0, 4), Tooltip("Maximum once-only correction after the telegraphed aim locks. No projectile homing.")]
    private float releaseAimCorrectionDegrees = 2;
    [SerializeField, Min(0)] private int projectileDamage = 10;
    [Header("Projectile")]
    [SerializeField] private Sprite projectileSprite;
    [SerializeField, Min(.01f)] private float projectileSpeed = 12;
    [SerializeField, Min(.01f)] private float projectileLifetime = 4;
    [SerializeField, Min(.01f)] private float projectileScale = .24f;
    [SerializeField, Min(0)] private float projectileSpawnOffset = .03f;
    [SerializeField, Min(.01f)] private float projectileHitRadius = .04f;
    [SerializeField] private LayerMask obstructionLayers = ~0;

    public bool IsWindingUp => attacking && !fired;
    public bool HoldsPosition => attacking;
    private NailGunnerMovement movement;
    private NailGunnerAnimator spriteAnimator;
    private SpriteRenderer spriteRenderer;
    private Transform attackTarget;
    private Vector2 aimPoint;
    private float attackStart, nextAttackTime;
    private bool attacking, fired, aimLocked;

    private void Awake()
    {
        movement = GetComponent<NailGunnerMovement>();
        spriteAnimator = GetComponent<NailGunnerAnimator>();
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();
    }
    private void Update()
    {
        if (movement.IsDead || movement.IsKnockedBack) { CancelWindup(); return; }
        if (!attacking)
        {
            Transform target = movement.Target;
            if (Time.time < nextAttackTime || !NailGunnerMovement.IsLivingTarget(target) || movement.IsRetreating) return;
            float distance = Vector2.Distance(movement.TargetCenter, movement.BodyCenter);
            if (distance > attackRange || distance < panicDistance) return;
            if (movement.IsMoving && distance > movement.stoppingDistance + approachShotMargin) return;
            if (!HasLineOfSight(movement.BodyCenter, movement.TargetCenter, target)) return;
            if (!projectileSprite || !spriteAnimator || !spriteRenderer) return;
            attackTarget = target;
            aimPoint = NailGunnerMovement.GetTargetCenter(target);
            attackStart = Time.time;
            attacking = true;
            fired = aimLocked = false;
            movement.SetAttacking(true);
            spriteAnimator.BeginAttack(aimPoint - movement.BodyCenter, windupDuration, releaseDuration, recoveryDuration);
            return;
        }
        float elapsed = Time.time - attackStart;
        if (!fired)
        {
            if (!NailGunnerMovement.IsLivingTarget(attackTarget)) { CancelWindup(); return; }
            Vector2 targetCenter = NailGunnerMovement.GetTargetCenter(attackTarget);
            float distance = Vector2.Distance(targetCenter, movement.BodyCenter);
            if (distance > attackRange + rangeGrace || distance < panicDistance) { CancelWindup(); return; }
            if (!aimLocked)
            {
                aimPoint = targetCenter;
                spriteAnimator.Face(aimPoint - movement.BodyCenter);
                aimLocked = elapsed >= windupDuration * aimLockFraction;
            }
            if (elapsed >= windupDuration)
            {
                Vector2 muzzle = spriteAnimator.ShowFiringPose();
                if (!HasLineOfSight(movement.BodyCenter, muzzle, attackTarget)
                    || !HasLineOfSight(muzzle, aimPoint, attackTarget)) { CancelWindup(); return; }
                FireProjectile(muzzle);
                fired = true;
                nextAttackTime = Time.time + attackCooldown;
            }
        }
        if (elapsed >= windupDuration + releaseDuration + recoveryDuration) EndAttack();
    }
    private bool HasLineOfSight(Vector2 origin, Vector2 end, Transform target)
    {
        foreach (var hit in Physics2D.LinecastAll(origin, end, obstructionLayers))
        {
            var other = hit.collider;
            if (!other || other.isTrigger || other.transform.IsChildOf(transform)
                || (target && other.transform.IsChildOf(target))) continue;
            if (other.GetComponentInParent<PlayerHealthFunctionality>()
                || ItemDamageableUtility.TryGet(other, out _, out _)) continue;
            return false;
        }
        return true;
    }
    private void FireProjectile(Vector2 muzzle)
    {
        Vector2 direction = aimPoint - muzzle;
        if (direction.sqrMagnitude < .0001f) direction = Vector2.down;
        direction.Normalize();
        if (NailGunnerMovement.IsLivingTarget(attackTarget))
        {
            Vector2 point = NailGunnerMovement.GetTargetCenter(attackTarget);
            if (HasLineOfSight(muzzle, point, attackTarget))
                direction = AttackAimAssist.LimitCorrection(direction, point - muzzle, releaseAimCorrectionDegrees);
        }
        var shot = new GameObject("NailGunner Nail");
        shot.transform.position = muzzle + direction * projectileSpawnOffset;
        var visual = new GameObject("Visual");
        visual.transform.SetParent(shot.transform, false);
        visual.transform.localScale = Vector3.one * projectileScale;
        visual.transform.right = direction;
        var renderer = visual.AddComponent<SpriteRenderer>();
        renderer.sprite = projectileSprite;
        renderer.sharedMaterial = spriteRenderer.sharedMaterial;
        renderer.color = Color.white;
        renderer.sortingLayerID = spriteRenderer.sortingLayerID;
        renderer.sortingOrder = spriteRenderer.sortingOrder + 1;
        var properties = new MaterialPropertyBlock();
        properties.SetTexture("_MainTex", projectileSprite.texture);
        renderer.SetPropertyBlock(properties);
        float height = muzzle.y - spriteAnimator.GroundPoint.y;
        shot.AddComponent<NailGunnerProjectile>().Initialize(direction, attackTarget, projectileSpeed,
            projectileDamage, projectileLifetime, projectileHitRadius, transform, height);
    }
    private void EndAttack()
    {
        attacking = false;
        attackTarget = null;
        if (movement) movement.SetAttacking(false);
        if (spriteAnimator) spriteAnimator.EndAttack();
    }
    public void CancelWindup()
    {
        if (!attacking) return;
        nextAttackTime = Mathf.Max(nextAttackTime, Time.time + interruptedCooldown);
        EndAttack();
    }
    private void OnDisable() => CancelWindup();
}
