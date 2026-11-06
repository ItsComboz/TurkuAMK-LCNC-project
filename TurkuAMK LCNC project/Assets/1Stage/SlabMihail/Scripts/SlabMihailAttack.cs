using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SlabMihailAttack : MonoBehaviour
{
    private enum Pattern { Lunge, Slam, Sludge }

    [Header("General pacing")]
    [SerializeField, Min(.1f)] private float firstAttackDelay = 1.5f;
    [SerializeField, Min(.1f)] private float attackCooldown = 2.2f;
    [SerializeField] private bool chooseRandomPattern = true;
    [SerializeField, Min(.1f)] private float attackRange = 12;

    [Header("Lunge")]
    [SerializeField, Min(.05f)] private float lungeWindup = .65f;
    [SerializeField, Min(.1f)] private float lungeDistance = 2.8f;
    [SerializeField, Min(.05f)] private float lungeDuration = .45f;
    [SerializeField, Min(0)] private int lungeDamage = 18;
    [SerializeField, Min(.1f)] private float lungeHitRadius = .8f;

    [Header("Jump slam")]
    [SerializeField, Min(.05f)] private float slamWindup = .9f;
    [SerializeField, Min(.1f)] private float slamRadius = 2.1f;
    [SerializeField, Min(.05f)] private float slamJumpDuration = .7f;
    [SerializeField, Min(.05f)] private float slamRecovery = .65f;
    [SerializeField, Min(0)] private int slamDamage = 28;

    [Header("Concrete sludge")]
    [SerializeField] private GameObject sludgePrefab;
    [SerializeField, Min(.05f)] private float sludgeWindup = .65f;
    [SerializeField, Min(.1f)] private float sludgeSpeed = 5f;
    [SerializeField, Min(0)] private int sludgeDamage = 12;
    [SerializeField, Min(.1f)] private float sludgeSpawnDistance = 1.1f;

    private SlabMihailMovement movement;
    private Coroutine attackRoutine;
    private float nextAttackTime;
    private int previousPattern = -1;

    private void Awake()
    {
        movement = GetComponent<SlabMihailMovement>();
        if (!sludgePrefab) Debug.LogWarning("SlabMihailAttack has no concrete sludge prefab assigned.", this);
    }

    private void Start() => nextAttackTime = Time.time + firstAttackDelay;

    private void Update()
    {
        if (attackRoutine != null || movement.IsDead || movement.IsBusy
            || !movement.Target || Time.time < nextAttackTime
            || Vector2.Distance(movement.TargetCenter, movement.BodyCenter) > attackRange) return;

        attackRoutine = StartCoroutine(PerformAttack(ChoosePattern()));
    }

    private Pattern ChoosePattern()
    {
        if (!chooseRandomPattern)
        {
            previousPattern = (previousPattern + 1) % 3;
            return (Pattern)previousPattern;
        }

        int selected = Random.Range(0, 3);
        if (selected == previousPattern) selected = (selected + 1) % 3;
        previousPattern = selected;
        return (Pattern)selected;
    }

    private IEnumerator PerformAttack(Pattern pattern)
    {
        switch (pattern)
        {
            case Pattern.Lunge: yield return LungeAttack(); break;
            case Pattern.Slam: yield return SlamAttack(); break;
            case Pattern.Sludge: yield return SludgeAttack(); break;
        }

        nextAttackTime = Time.time + attackCooldown;
        attackRoutine = null;
    }

    private IEnumerator LungeAttack()
    {
        Transform target = movement.Target;
        Vector2 direction = DirectionTo(target);
        if (direction == Vector2.zero) yield break;

        movement.BeginSlamWindup();
        SlabMihailTelegraph.Line(movement.BodyCenter, movement.BodyCenter + direction * lungeDistance,
            new Color(1f, .25f, .12f, .9f), lungeWindup);
        yield return new WaitForSeconds(lungeWindup);

        if (!movement.BeginLunge(direction, lungeDistance, lungeDuration))
        {
            movement.CancelAttackMovement();
            yield break;
        }
        var damaged = new HashSet<PlayerHealthFunctionality>();
        float endTime = Time.time + lungeDuration;
        while (Time.time < endTime && !movement.IsDead)
        {
            DamagePlayersInCircle(movement.BodyCenter, lungeHitRadius, lungeDamage, damaged);
            yield return new WaitForFixedUpdate();
        }
        movement.CancelAttackMovement();
    }

    private IEnumerator SlamAttack()
    {
        Transform target = movement.Target;
        if (!target) yield break;
        Vector2 landingPoint = movement.ClampToArena(SlabMihailMovement.GetColliderCenter(target));

        movement.BeginSlamWindup();
        SlabMihailTelegraph.Circle(landingPoint, slamRadius, new Color(1f, .55f, .08f, .9f),
            slamWindup + slamJumpDuration);
        yield return new WaitForSeconds(slamWindup);

        if (!movement.BeginSlam(landingPoint, slamJumpDuration, slamRecovery))
        {
            movement.CancelAttackMovement();
            yield break;
        }
        while (!movement.IsSlamRecovering && !movement.IsDead) yield return null;
        if (!movement.IsDead)
        {
            DamagePlayersInCircle(landingPoint, slamRadius, slamDamage,
                new HashSet<PlayerHealthFunctionality>());
            while (movement.IsSlamRecovering) yield return new WaitForFixedUpdate();
        }
    }

    private IEnumerator SludgeAttack()
    {
        Transform target = movement.Target;
        if (!target || !sludgePrefab) yield break;
        Vector2 direction = DirectionTo(target);
        if (direction == Vector2.zero) yield break;

        movement.BeginSlamWindup();
        Vector2 origin = movement.BodyCenter;
        SlabMihailTelegraph.Line(origin, origin + direction * 3.5f,
            new Color(.65f, .85f, .55f, .9f), sludgeWindup);
        yield return new WaitForSeconds(sludgeWindup);

        if (!movement.IsDead)
        {
            var sludge = Instantiate(sludgePrefab, origin + direction * sludgeSpawnDistance, Quaternion.identity);
            var projectile = sludge.GetComponent<SlabMihailConcreteSludge>();
            if (projectile) projectile.Initialize(direction, sludgeSpeed, sludgeDamage, transform);
            else Destroy(sludge);
        }
        movement.CancelAttackMovement();
    }

    private Vector2 DirectionTo(Transform target)
    {
        if (!target) return Vector2.zero;
        Vector2 offset = SlabMihailMovement.GetColliderCenter(target) - movement.BodyCenter;
        return offset.sqrMagnitude > .0001f ? offset.normalized : Vector2.zero;
    }

    private static void DamagePlayersInCircle(Vector2 center, float radius, int damage,
        HashSet<PlayerHealthFunctionality> damaged)
    {
        var hits = Physics2D.OverlapCircleAll(center, radius);
        foreach (var hit in hits)
        {
            var player = hit.GetComponentInParent<PlayerHealthFunctionality>();
            if (player && player.CurrentHealth > 0 && damaged.Add(player)) player.TakeDamage(damage);
        }
    }

    private void OnDisable()
    {
        if (attackRoutine != null) StopCoroutine(attackRoutine);
        attackRoutine = null;
        if (movement && !movement.IsDead) movement.CancelAttackMovement();
    }
}
