using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody2D), typeof(CircleCollider2D))]
public sealed class ConcreteDefenderMovement : MonoBehaviour
{
    [Header("Mixer defense")]
    [SerializeField] private Transform mixer;
    [SerializeField, Min(.1f)] private float defenseRadius = 11f;
    [SerializeField, Min(0)] private float guardDistance = 5f;
    [SerializeField, Min(0)] private float mixerClearance = .8f;
    [SerializeField, Min(0)] private float wallClearance = .5f;
    [SerializeField, Min(.05f)] private float moveSpeed = 3f;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .25f;

    [Header("Walls")]
    [SerializeField] private GameObject wallSegmentPrefab;
    [SerializeField, Range(1, 12)] private int wallSegmentCount = 4;
    [SerializeField, Min(.1f)] private float wallRadius = 2.5f;
    [SerializeField, Min(.1f)] private float wallSegmentLength = 1.8f;
    [SerializeField, Min(.1f)] private float wallThickness = .35f;
    [SerializeField, Min(0)] private float wallBuildInterval = 5f;
    [SerializeField] private Color wallColor = new Color(.42f, .4f, .36f, 1f);

    [Header("Melee")]
    [SerializeField, Min(.1f)] private float attackRange = 1.2f;
    [SerializeField, Min(0)] private int attackDamage = 15;
    [SerializeField, Min(.05f)] private float attackCooldown = 2f;
    [SerializeField, Min(0)] private float attackOffset = .35f;

    private readonly Collider2D[] attackHits = new Collider2D[32];
    private readonly Dictionary<PlayerHealthFunctionality, float> nextDamageTimes =
        new Dictionary<PlayerHealthFunctionality, float>();
    private readonly List<GameObject> builtWalls = new List<GameObject>();

    private Rigidbody2D body;
    private float nextTargetRefresh;
    private float nextWallBuildTime;
    private float knockbackTimeRemaining;
    private float knockbackSpeed;
    private int nextWallIndex;
    private Vector2 guardDirection = Vector2.right;
    private Vector2 attackDirection = Vector2.right;
    private Vector2 knockbackDirection;
    private bool loggedMissingMixer;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0;
        body.constraints |= RigidbodyConstraints2D.FreezeRotation;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;

        CircleCollider2D bodyCollider = GetComponent<CircleCollider2D>();
        bodyCollider.isTrigger = false;
        bodyCollider.radius = Mathf.Max(.1f, bodyCollider.radius);

        FindMixer();
        nextWallBuildTime = Time.time;
    }

    private void Update()
    {
        if (!mixer && Time.time >= nextTargetRefresh)
        {
            nextTargetRefresh = Time.time + targetRefreshInterval;
            FindMixer();
        }

        if (!mixer)
        {
            if (!loggedMissingMixer)
            {
                Debug.LogError("ConcreteDefenderMovement needs a ConcreteMixerCannon target in the scene.", this);
                loggedMissingMixer = true;
            }
            return;
        }

        BuildWallsOverTime();
        FindAndAttackPlayers();
    }

    private void FixedUpdate()
    {
        if (!mixer)
        {
            body.linearVelocity = Vector2.zero;
            return;
        }

        if (knockbackTimeRemaining > 0)
        {
            knockbackTimeRemaining = Mathf.Max(0, knockbackTimeRemaining - Time.fixedDeltaTime);
            MoveToward(body.position + knockbackDirection * knockbackSpeed * Time.fixedDeltaTime);
            return;
        }

        Vector2 mixerPosition = mixer.position;
        Vector2 playerPosition;
        if (TryFindNearbyPlayer(mixerPosition, out playerPosition))
        {
            Vector2 toPlayer = playerPosition - mixerPosition;
            if (toPlayer.sqrMagnitude > .0001f)
            {
                guardDirection = toPlayer.normalized;
            }

            Vector2 desiredPosition = playerPosition - guardDirection * guardDistance;
            Vector2 fromMixer = desiredPosition - mixerPosition;
            if (fromMixer.magnitude > defenseRadius)
            {
                desiredPosition = mixerPosition + fromMixer.normalized * defenseRadius;
            }

            MoveToward(desiredPosition);
            Vector2 towardPlayer = playerPosition - body.position;
            if (towardPlayer.sqrMagnitude > .0001f)
            {
                attackDirection = towardPlayer.normalized;
            }
            return;
        }

        MoveToward(mixerPosition + guardDirection * guardDistance);
    }

    public void Knockback(Vector2 direction, float speed)
    {
        if (direction.sqrMagnitude < .0001f)
        {
            return;
        }

        knockbackDirection = direction.normalized;
        knockbackSpeed = Mathf.Max(0, speed);
        knockbackTimeRemaining = .2f;
    }

    private void FindMixer()
    {
        if (mixer)
        {
            return;
        }

        ConcreteMixerCannon cannon = FindObjectOfType<ConcreteMixerCannon>();
        if (cannon)
        {
            mixer = cannon.transform;
        }
    }

    private bool TryFindNearbyPlayer(Vector2 mixerPosition, out Vector2 playerPosition)
    {
        playerPosition = default;
        float closestDistance = defenseRadius * defenseRadius;
        bool foundPlayer = false;

        foreach (GameObject player in GameObject.FindGameObjectsWithTag("Player"))
        {
            PlayerHealthFunctionality health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0)
            {
                continue;
            }

            Vector2 position = GetPlayerCenter(player.transform);
            float distance = (position - mixerPosition).sqrMagnitude;
            if (distance > closestDistance)
            {
                continue;
            }

            closestDistance = distance;
            playerPosition = position;
            foundPlayer = true;
        }

        return foundPlayer;
    }

    private void MoveToward(Vector2 destination)
    {
        destination = KeepOutsideMixer(destination);
        Vector2 difference = destination - body.position;
        float distance = difference.magnitude;
        if (distance <= .05f)
        {
            Vector2 finalStep = ConcreteDefenderWallAvoidance.GetSafeDisplacement(
                body,
                difference,
                wallClearance);
            body.MovePosition(body.position + finalStep);
            return;
        }

        Vector2 desiredStep = difference / distance * Mathf.Min(moveSpeed * Time.fixedDeltaTime, distance);
        Vector2 safeStep = ConcreteDefenderWallAvoidance.GetSafeDisplacement(
            body,
            desiredStep,
            wallClearance);
        body.MovePosition(body.position + safeStep);
    }

    private Vector2 KeepOutsideMixer(Vector2 position)
    {
        if (!mixer)
        {
            return position;
        }

        Collider2D mixerCollider = mixer.GetComponent<BoxCollider2D>();
        if (!mixerCollider)
        {
            mixerCollider = mixer.GetComponent<Collider2D>();
        }
        if (!mixerCollider)
        {
            return position;
        }

        Bounds bounds = mixerCollider.bounds;
        CircleCollider2D defenderCollider = GetComponent<CircleCollider2D>();
        float defenderRadius = defenderCollider
            ? defenderCollider.radius * Mathf.Max(
                Mathf.Abs(transform.lossyScale.x),
                Mathf.Abs(transform.lossyScale.y))
            : 0f;
        float padding = defenderRadius + Mathf.Max(0, mixerClearance);
        float minX = bounds.min.x - padding;
        float maxX = bounds.max.x + padding;
        float minY = bounds.min.y - padding;
        float maxY = bounds.max.y + padding;

        if (position.x < minX || position.x > maxX || position.y < minY || position.y > maxY)
        {
            return position;
        }

        float leftDistance = position.x - minX;
        float rightDistance = maxX - position.x;
        float bottomDistance = position.y - minY;
        float topDistance = maxY - position.y;
        float shortestDistance = Mathf.Min(leftDistance, rightDistance, bottomDistance, topDistance);

        if (shortestDistance == leftDistance)
        {
            position.x = minX;
        }
        else if (shortestDistance == rightDistance)
        {
            position.x = maxX;
        }
        else if (shortestDistance == bottomDistance)
        {
            position.y = minY;
        }
        else
        {
            position.y = maxY;
        }

        return position;
    }

    private void BuildWallsOverTime()
    {
        if (nextWallIndex >= Mathf.Clamp(wallSegmentCount, 1, 12)
            || Time.time < nextWallBuildTime)
        {
            return;
        }

        float angle = 360f * nextWallIndex / Mathf.Clamp(wallSegmentCount, 1, 12);
        float radians = angle * Mathf.Deg2Rad;
        Vector2 outward = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        Vector2 position = (Vector2)mixer.position + outward * wallRadius;
        float rotation = angle + 90f;
        GameObject wall = wallSegmentPrefab
            ? Instantiate(wallSegmentPrefab, position, Quaternion.Euler(0, 0, rotation))
            : CreateDefaultWall(position, rotation);

        wall.name = "Concrete Defender Wall";
        if (!wall.GetComponent<ConcreteDefenderWallHealth>())
        {
            wall.AddComponent<ConcreteDefenderWallHealth>();
        }
        builtWalls.Add(wall);
        nextWallIndex++;
        nextWallBuildTime = Time.time + wallBuildInterval;
    }

    private GameObject CreateDefaultWall(Vector2 position, float rotation)
    {
        GameObject wall = new GameObject("Concrete Defender Wall");
        wall.transform.position = position;
        wall.transform.rotation = Quaternion.Euler(0, 0, rotation);
        wall.transform.localScale = new Vector3(wallSegmentLength, wallThickness, 1f);

        SpriteRenderer renderer = wall.AddComponent<SpriteRenderer>();
        renderer.sprite = GetWallSprite();
        renderer.color = wallColor;
        renderer.sortingOrder = 2;

        BoxCollider2D wallCollider = wall.AddComponent<BoxCollider2D>();
        wallCollider.size = Vector2.one;
        return wall;
    }

    private void FindAndAttackPlayers()
    {
        if (!mixer || attackDamage <= 0)
        {
            return;
        }

        Vector2 mixerPosition = mixer.position;
        Vector2 strikeCenter = body.position + attackDirection * attackOffset;
        int hitCount = Physics2D.OverlapCircleNonAlloc(
            strikeCenter,
            attackRange,
            attackHits);

        for (int i = 0; i < hitCount; i++)
        {
            Collider2D hit = attackHits[i];
            PlayerHealthFunctionality health = hit
                ? hit.GetComponentInParent<PlayerHealthFunctionality>()
                : null;
            if (!health || !health.CompareTag("Player") || health.CurrentHealth <= 0)
            {
                attackHits[i] = null;
                continue;
            }

            Vector2 playerPosition = GetPlayerCenter(health.transform);
            if ((playerPosition - mixerPosition).sqrMagnitude > defenseRadius * defenseRadius)
            {
                attackHits[i] = null;
                continue;
            }

            if (!nextDamageTimes.TryGetValue(health, out float nextDamageTime)
                || Time.time >= nextDamageTime)
            {
                health.TakeDamage(attackDamage);
                nextDamageTimes[health] = Time.time + attackCooldown;
            }

            attackHits[i] = null;
        }

        RemoveDestroyedPlayers();
    }

    private void RemoveDestroyedPlayers()
    {
        List<PlayerHealthFunctionality> destroyed = null;
        foreach (KeyValuePair<PlayerHealthFunctionality, float> entry in nextDamageTimes)
        {
            if (entry.Key)
            {
                continue;
            }

            if (destroyed == null)
            {
                destroyed = new List<PlayerHealthFunctionality>();
            }
            destroyed.Add(entry.Key);
        }

        if (destroyed == null)
        {
            return;
        }

        foreach (PlayerHealthFunctionality player in destroyed)
        {
            nextDamageTimes.Remove(player);
        }
    }

    private static Vector2 GetPlayerCenter(Transform player)
    {
        Collider2D playerCollider = player.GetComponent<Collider2D>();
        if (!playerCollider)
        {
            playerCollider = player.GetComponentInChildren<Collider2D>();
        }

        return playerCollider ? playerCollider.bounds.center : player.position;
    }

    private static Sprite GetWallSprite()
    {
        if (wallSprite)
        {
            return wallSprite;
        }

        wallSprite = Sprite.Create(
            Texture2D.whiteTexture,
            new Rect(0, 0, 1, 1),
            new Vector2(.5f, .5f),
            1f);
        wallSprite.name = "Concrete Defender Wall";
        return wallSprite;
    }

    private static Sprite wallSprite;

    private void OnDestroy()
    {
        foreach (GameObject wall in builtWalls)
        {
            if (wall)
            {
                Destroy(wall);
            }
        }
    }
}
