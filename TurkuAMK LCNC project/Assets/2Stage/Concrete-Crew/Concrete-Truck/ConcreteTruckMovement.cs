using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(ConcreteTruckMinionSpawner))]
public class ConcreteTruckMovement : MonoBehaviour
{
    private const int MinionCollisionDamage = 30;
    private const float MinionKnockbackSpeed = 12f;

    private enum MovementState
    {
        Circling,
        SpawningMinions,
        Charging
    }

    [Header("Target")]
    [SerializeField] private Transform target;
    [SerializeField] private bool findPlayerAutomatically = true;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .5f;

    [Header("Movement")]
    [SerializeField, Min(0)] private float circleSpeed = 2.5f;
    [SerializeField, Min(.1f)] private float orbitRadius = 5f;
    [SerializeField, Min(0)] private float orbitCorrection = 1.5f;
    [SerializeField] private bool clockwise = true;
    [SerializeField, Min(.1f)] private float circleDuration = 7f;
    [SerializeField, Min(0)] private float collisionSkin = .03f;
    [SerializeField] private LayerMask obstacleLayers = ~0;
    [SerializeField, Min(0)] private float rotationSpeed = 360f;
    [SerializeField] private float spriteForwardAngleOffset;

    [Header("Minions")]
    [SerializeField] private ConcreteTruckMinionSpawner minionSpawner;
    [SerializeField, Min(.1f)] private float minionSpawnDuration = 3f;
    [SerializeField, Min(.1f)] private float minionSpawnInterval = 1f;

    [Header("Charge")]
    [SerializeField, Min(.1f)] private float chargeSpeed = 8f;
    [SerializeField, Min(.1f)] private float chargeDistance = 12f;
    [SerializeField, Min(.1f)] private float maximumChargeDuration = 4f;
    [SerializeField, Min(0)] private int chargeDamage = 20;

    [Header("Concrete trail")]
    [SerializeField] private GameObject concreteTrailPrefab;
    [SerializeField, Min(.05f)] private float trailSpacing = .5f;
    [SerializeField, Min(0)] private float trailBehindDistance = .5f;
    [SerializeField, Min(0)] private float trailLifetime = 15f;

    private readonly RaycastHit2D[] movementHits = new RaycastHit2D[32];
    private readonly Collider2D[] targetHits = new Collider2D[16];
    private readonly System.Collections.Generic.HashSet<PlayerHealthFunctionality> damagedPlayers =
        new System.Collections.Generic.HashSet<PlayerHealthFunctionality>();
    private readonly System.Collections.Generic.HashSet<TrowelManiacHealth> damagedMinions =
        new System.Collections.Generic.HashSet<TrowelManiacHealth>();

    private Rigidbody2D body;
    private Collider2D bodyCollider;
    private Animator visualAnimator;
    private Transform visualTransform;
    private bool loggedMissingMinionSpawner;
    private ContactFilter2D obstacleFilter;
    private MovementState state;
    private float stateTimeRemaining;
    private float spawnTimeRemaining;
    private float targetRefreshTime;
    private float chargeTimeRemaining;
    private float chargeDistanceRemaining;
    private float trailDistanceSinceSpawn;
    private Vector2 chargeDirection;
    private Vector2 lastMovementDirection;
    private bool loggedMissingTrail;
    private bool isMovingThisStep;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<Collider2D>();
        visualAnimator = GetComponentInChildren<Animator>();
        if (visualAnimator)
        {
            visualTransform = visualAnimator.transform;
            visualAnimator.SetInteger("Direction", 0);
            visualAnimator.speed = 0;
        }
        if (!minionSpawner)
        {
            minionSpawner = GetComponent<ConcreteTruckMinionSpawner>();
        }
        if (!bodyCollider)
        {
            Debug.LogError("ConcreteTruckMovement requires a Collider2D on the truck.", this);
            enabled = false;
            return;
        }

        body.gravityScale = 0;
        body.constraints &= ~RigidbodyConstraints2D.FreezeRotation;
        obstacleFilter = new ContactFilter2D { useTriggers = false };
        obstacleFilter.SetLayerMask(obstacleLayers);

        BeginCircling();
        RefreshTarget();
    }

    private void Update()
    {
        if (findPlayerAutomatically && Time.time >= targetRefreshTime)
        {
            targetRefreshTime = Time.time + targetRefreshInterval;
            RefreshTarget();
        }
    }

    private void FixedUpdate()
    {
        isMovingThisStep = false;
        if (!target || !target.gameObject.activeInHierarchy)
        {
            body.linearVelocity = Vector2.zero;
            if (visualAnimator)
            {
                visualAnimator.speed = 0;
            }
            return;
        }

        switch (state)
        {
            case MovementState.Circling:
                stateTimeRemaining -= Time.fixedDeltaTime;
                MoveAroundTarget();
                if (stateTimeRemaining <= 0)
                {
                    state = MovementState.SpawningMinions;
                    stateTimeRemaining = minionSpawnDuration;
                    spawnTimeRemaining = 0;
                    body.linearVelocity = Vector2.zero;
                }
                break;

            case MovementState.SpawningMinions:
                body.linearVelocity = Vector2.zero;
                stateTimeRemaining -= Time.fixedDeltaTime;
                spawnTimeRemaining -= Time.fixedDeltaTime;
                if (spawnTimeRemaining <= 0)
                {
                    SpawnMinion();
                    spawnTimeRemaining = minionSpawnInterval;
                }
                if (stateTimeRemaining <= 0)
                {
                    BeginCharge();
                }
                break;

            case MovementState.Charging:
            {
                chargeTimeRemaining -= Time.fixedDeltaTime;
                float movedDistance = MoveWithObstacleAvoidance(
                    chargeDirection,
                    chargeSpeed * Time.fixedDeltaTime,
                    chargeDirection);
                chargeDistanceRemaining -= movedDistance;
                if (movedDistance > .001f)
                {
                    DamagePlayersInContact();
                }
                if (chargeDistanceRemaining <= 0 || chargeTimeRemaining <= 0)
                {
                    BeginCircling();
                }
                break;
            }
        }

        if (visualAnimator)
        {
            visualAnimator.speed = isMovingThisStep ? 1 : 0;
        }
    }

    private void LateUpdate()
    {
        if (visualTransform)
        {
            visualTransform.rotation = Quaternion.identity;
        }
    }

    private void RefreshTarget()
    {
        if (!findPlayerAutomatically)
        {
            return;
        }

        Transform nearestPlayer = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (GameObject player in GameObject.FindGameObjectsWithTag("Player"))
        {
            PlayerHealthFunctionality health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0)
            {
                continue;
            }

            float distance = (GetTargetCenter(player.transform) - body.position).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestPlayer = player.transform;
            }
        }

        target = nearestPlayer;
    }

    private void BeginCircling()
    {
        state = MovementState.Circling;
        stateTimeRemaining = circleDuration;
    }

    private void BeginCharge()
    {
        state = MovementState.Charging;
        chargeDirection = (GetTargetCenter(target) - body.position).normalized;
        if (chargeDirection.sqrMagnitude < .0001f)
        {
            chargeDirection = lastMovementDirection.sqrMagnitude > .0001f
                ? lastMovementDirection
                : Vector2.right;
        }
        chargeDistanceRemaining = chargeDistance;
        chargeTimeRemaining = maximumChargeDuration;
        damagedPlayers.Clear();
        damagedMinions.Clear();
    }

    private void MoveAroundTarget()
    {
        Vector2 offset = body.position - GetTargetCenter(target);
        Vector2 radial = offset.sqrMagnitude > .0001f ? offset.normalized : Vector2.right;
        Vector2 tangent = clockwise
            ? new Vector2(radial.y, -radial.x)
            : new Vector2(-radial.y, radial.x);
        float radiusError = Mathf.Clamp(orbitRadius - offset.magnitude, -orbitRadius, orbitRadius);
        Vector2 desiredDirection = tangent + radial * (radiusError * orbitCorrection / Mathf.Max(orbitRadius, .1f));
        if (desiredDirection.sqrMagnitude < .0001f)
        {
            desiredDirection = tangent;
        }

        MoveWithObstacleAvoidance(desiredDirection.normalized, circleSpeed * Time.fixedDeltaTime, tangent);
    }

    private float MoveWithObstacleAvoidance(Vector2 desiredDirection, float distance, Vector2 preferredTangent)
    {
        if (distance <= 0 || desiredDirection.sqrMagnitude < .0001f)
        {
            return 0;
        }

        desiredDirection.Normalize();
        float bestDistance = GetClearDistance(desiredDirection, distance);
        Vector2 bestDirection = desiredDirection;
        float bestProgress = bestDistance * (1f + Mathf.Max(0, Vector2.Dot(desiredDirection, bestDirection)));
        if (bestDistance < distance)
        {
            Vector2 tangent = preferredTangent.sqrMagnitude > .0001f
                ? preferredTangent.normalized
                : new Vector2(-desiredDirection.y, desiredDirection.x);
            if (Mathf.Abs(Vector2.Dot(tangent, desiredDirection)) < .99f)
            {
                ConsiderMovementDirection(
                    tangent,
                    desiredDirection,
                    distance,
                    ref bestDistance,
                    ref bestDirection,
                    ref bestProgress);
                ConsiderMovementDirection(
                    -tangent,
                    desiredDirection,
                    distance,
                    ref bestDistance,
                    ref bestDirection,
                    ref bestProgress);
            }

            for (int angle = 30; angle <= 150; angle += 30)
            {
                Vector2 positiveDirection = RotateDirection(desiredDirection, angle);
                Vector2 negativeDirection = RotateDirection(desiredDirection, -angle);
                ConsiderMovementDirection(
                    positiveDirection,
                    desiredDirection,
                    distance,
                    ref bestDistance,
                    ref bestDirection,
                    ref bestProgress);
                ConsiderMovementDirection(
                    negativeDirection,
                    desiredDirection,
                    distance,
                    ref bestDistance,
                    ref bestDirection,
                    ref bestProgress);
            }
        }

        if (bestDistance <= .001f)
        {
            return 0;
        }

        Vector2 movement = bestDirection * bestDistance;
        Vector2 newPosition = body.position + movement;
        body.MovePosition(newPosition);
        isMovingThisStep = true;
        lastMovementDirection = bestDirection;
        if (visualAnimator)
        {
            visualAnimator.SetInteger("Direction", GetVisualDirection(bestDirection));
        }
        RotateToward(bestDirection);
        LeaveConcreteTrail(newPosition, bestDirection, bestDistance);
        return bestDistance;
    }

    private static int GetVisualDirection(Vector2 direction)
    {
        int directionIndex = Mathf.RoundToInt(
            Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg / 45f);
        return (directionIndex % 8 + 8) % 8;
    }

    private void ConsiderMovementDirection(
        Vector2 direction,
        Vector2 desiredDirection,
        float distance,
        ref float bestDistance,
        ref Vector2 bestDirection,
        ref float bestProgress)
    {
        float clearDistance = GetClearDistance(direction, distance);
        float progress = clearDistance * (1f + Mathf.Max(0, Vector2.Dot(desiredDirection, direction)));
        if (progress <= bestProgress)
        {
            return;
        }

        bestDistance = clearDistance;
        bestDirection = direction;
        bestProgress = progress;
    }

    private static Vector2 RotateDirection(Vector2 direction, float angle)
    {
        float radians = angle * Mathf.Deg2Rad;
        float sine = Mathf.Sin(radians);
        float cosine = Mathf.Cos(radians);
        return new Vector2(
            direction.x * cosine - direction.y * sine,
            direction.x * sine + direction.y * cosine);
    }

    private void RotateToward(Vector2 direction)
    {
        if (direction.sqrMagnitude < .0001f)
        {
            return;
        }

        float targetAngle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg
            + spriteForwardAngleOffset;
        float nextAngle = Mathf.MoveTowardsAngle(
            body.rotation,
            targetAngle,
            rotationSpeed * Time.fixedDeltaTime);
        body.MoveRotation(nextAngle);
    }

    private float GetClearDistance(Vector2 direction, float distance)
    {
        int hitCount = body.Cast(direction, obstacleFilter, movementHits, distance);
        float nearestHit = distance;
        bool blocked = false;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit2D hit = movementHits[i];
            if (!hit.collider || IsTargetCollider(hit.collider) || IsOwnMinionCollider(hit.collider))
            {
                continue;
            }

            if (Vector2.Dot(direction, hit.normal) >= -.0001f || hit.distance >= nearestHit)
            {
                continue;
            }

            nearestHit = hit.distance;
            blocked = true;
        }

        return blocked ? Mathf.Max(0, nearestHit - collisionSkin) : distance;
    }

    private bool IsTargetCollider(Collider2D other)
    {
        return target && (other.transform == target || other.transform.IsChildOf(target));
    }

    private bool IsOwnMinionCollider(Collider2D other)
    {
        return minionSpawner && minionSpawner.IsSpawnedMinion(other);
    }

    private void SpawnMinion()
    {
        if (!minionSpawner)
        {
            if (!loggedMissingMinionSpawner)
            {
                Debug.LogError("ConcreteTruckMovement requires a ConcreteTruckMinionSpawner.", this);
                loggedMissingMinionSpawner = true;
            }
            return;
        }

        minionSpawner.TrySpawnMinion();
    }

    private void DamagePlayersInContact()
    {
        ContactFilter2D filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(~0);
        int hitCount = Physics2D.OverlapCollider(bodyCollider, filter, targetHits);
        for (int i = 0; i < hitCount; i++)
        {
            Collider2D hitCollider = targetHits[i];
            if (!hitCollider)
            {
                continue;
            }

            if (DestroyDefenderWall(hitCollider))
            {
                continue;
            }

            if (minionSpawner && DamageSpawnedMinion(hitCollider))
            {
                continue;
            }

            PlayerHealthFunctionality playerHealth =
                hitCollider.GetComponentInParent<PlayerHealthFunctionality>();
            if (playerHealth && playerHealth.CompareTag("Player"))
            {
                if (damagedPlayers.Add(playerHealth))
                {
                    playerHealth.TakeDamage(chargeDamage);
                }
                continue;
            }

        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        DamageMinion(collision.collider);
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        DamageMinion(other);
    }

    private void DamageMinion(Collider2D other)
    {
        if (DestroyDefenderWall(other))
        {
            return;
        }

        if (isMovingThisStep)
        {
            DamageSpawnedMinion(other);
        }
    }

    private bool DamageSpawnedMinion(Collider2D other)
    {
        if (!minionSpawner || !minionSpawner.IsSpawnedMinion(other))
        {
            return false;
        }

        TrowelManiacHealth health = other.GetComponentInParent<TrowelManiacHealth>();
        if (!health)
        {
            return minionSpawner.DamageSpawnedMinion(
                other,
                MinionCollisionDamage,
                body.position,
                MinionKnockbackSpeed);
        }

        if (!damagedMinions.Add(health))
        {
            return true;
        }

        minionSpawner.DamageSpawnedMinion(
            other,
            MinionCollisionDamage,
            body.position,
            MinionKnockbackSpeed);
        return true;
    }

    private static bool DestroyDefenderWall(Collider2D other)
    {
        ConcreteDefenderWallHealth wall = other
            ? other.GetComponentInParent<ConcreteDefenderWallHealth>()
            : null;
        if (!wall || !wall.IsAlive)
        {
            return false;
        }

        wall.TakeItemDamage(wall.CurrentHealth, other.transform.position);
        return true;
    }

    private void LeaveConcreteTrail(Vector2 position, Vector2 direction, float distanceMoved)
    {
        if (!concreteTrailPrefab)
        {
            if (!loggedMissingTrail)
            {
                Debug.LogError("Assign a concrete trail prefab to ConcreteTruckMovement.", this);
                loggedMissingTrail = true;
            }
            return;
        }

        float spacing = Mathf.Max(.05f, trailSpacing);
        trailDistanceSinceSpawn += distanceMoved;
        while (trailDistanceSinceSpawn >= spacing)
        {
            trailDistanceSinceSpawn -= spacing;
            Vector2 spawnPosition = position - direction * (trailDistanceSinceSpawn + trailBehindDistance);
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            GameObject trail = Instantiate(
                concreteTrailPrefab,
                spawnPosition,
                Quaternion.Euler(0, 0, angle));
            if (!trail.GetComponent<MovementSlow>())
            {
                trail.AddComponent<MovementSlow>();
            }
            if (trailLifetime > 0)
            {
                Destroy(trail, trailLifetime);
            }
        }
    }

    private static Vector2 GetTargetCenter(Transform targetTransform)
    {
        Collider2D targetCollider = targetTransform.GetComponent<Collider2D>();
        if (!targetCollider)
        {
            targetCollider = targetTransform.GetComponentInChildren<Collider2D>();
        }

        return targetCollider ? targetCollider.bounds.center : targetTransform.position;
    }
}
