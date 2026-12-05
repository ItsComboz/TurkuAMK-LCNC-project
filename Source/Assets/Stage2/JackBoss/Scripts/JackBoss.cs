using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stationary desk boss with three attack phases and explicit vulnerability windows.
/// Attach this component to Jack's body and assign the projectile prefab fields.
/// </summary>
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
public sealed class JackBoss : MonoBehaviour, IItemDamageable
{
    private static Sprite defaultSprite;
    private enum BossState
    {
        RadioCall,
        VulnerableAfterCall,
        PaperworkAttack,
        VulnerableAfterPaperwork,
        ChairCharge,
        VulnerableAfterCharge,
        ProximitySwing,
        Dead
    }

    [Header("Health")]
    [SerializeField, Min(1)] private int maxHealth = 1000;
    [SerializeField, Min(.1f)] private float startDelay = 1.5f;
    [SerializeField, Min(.1f)] private float vulnerabilityDuration = 5f;
    [SerializeField, Min(0)] private float deathDelay = 1.5f;

    [Header("References")]
    [SerializeField] private GameObject radioSignalPrefab;
    [SerializeField] private GameObject officeSupplyPrefab;
    [SerializeField] private Transform deskObject;
    [SerializeField] private Animator animator;
    [SerializeField] private string callTrigger = "Call";
    [SerializeField] private string angryTrigger = "Angry";
    [SerializeField] private string riseTrigger = "Rise";
    [SerializeField] private string chairTrigger = "ChairCharge";
    [SerializeField] private string deathTrigger = "Death";

    [Header("Phase 1 - radio call")]
    [SerializeField, Min(.1f)] private float callDuration = 7f;
    [SerializeField, Min(.05f)] private float radioPulseInterval = .85f;
    [SerializeField, Range(4, 24)] private int radioSignalsPerPulse = 12;
    [SerializeField, Min(.1f)] private float radioSignalSpeed = 4.5f;
    [SerializeField, Min(0)] private int radioSignalDamage = 10;
    [SerializeField, Min(.1f)] private float radioSignalLifetime = 2.4f;

    [Header("Close-range retaliation")]
    [SerializeField, Min(.1f)] private float proximityRadius = 1.55f;
    [SerializeField, Min(.05f)] private float armSwingDuration = 1.25f;
    [SerializeField, Min(.05f)] private float armSwingDamageInterval = .35f;
    [SerializeField, Min(0)] private int armSwingDamage = 22;

    [Header("Phase 2 - paperwork and office supplies")]
    [SerializeField, Min(.1f)] private float paperworkDuration = 6f;
    [SerializeField, Min(.05f)] private float throwInterval = .65f;
    [SerializeField, Min(0)] private int officeSupplyDamage = 16;
    [SerializeField, Min(.1f)] private float officeSupplySpeed = 5.5f;
    [SerializeField, Min(.1f)] private float officeSupplyLifetime = 4f;
    [SerializeField, Min(.1f)] private float officeSupplySpawnDistance = 1f;

    [Header("Phase 3 - chair charge")]
    [SerializeField, Min(.1f)] private float chairChargeDuration = 8f;
    [SerializeField, Min(.1f)] private float chairSpeed = 5.5f;
    [SerializeField, Min(0)] private int chairImpactDamage = 30;
    [SerializeField, Min(.1f)] private float chairImpactRadius = 1.15f;
    [SerializeField, Range(0, 90)] private float bounceRandomAngle = 35f;

    public int CurrentHealth { get; private set; }
    public bool IsAlive => CurrentHealth > 0 && state != BossState.Dead;
    public bool IsVulnerable => state == BossState.VulnerableAfterCall
        || state == BossState.VulnerableAfterPaperwork
        || state == BossState.VulnerableAfterCharge;
    public string CurrentPhase => state.ToString();

    private BossState state;
    private Rigidbody2D body;
    private Collider2D bodyCollider;
    private Coroutine bossRoutine;
    private Transform player;
    private float nextTargetRefresh;

    private void Awake()
    {
        CurrentHealth = Mathf.Max(1, maxHealth);
        body = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<Collider2D>();
        body.bodyType = RigidbodyType2D.Dynamic;
        body.gravityScale = 0;
        body.constraints = RigidbodyConstraints2D.FreezeRotation;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        EnsurePlaceholderVisuals();
        state = BossState.RadioCall;
    }

    private void EnsurePlaceholderVisuals()
    {
        if (defaultSprite == null)
        {
            defaultSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1),
                new Vector2(.5f, .5f), 1f);
        }

        foreach (var renderer in GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!renderer.sprite) renderer.sprite = defaultSprite;
            renderer.sortingOrder = Mathf.Max(renderer.sortingOrder, 50);
        }
    }

    private void Start()
    {
        bossRoutine = StartCoroutine(RunBossPhases());
    }

    private void Update()
    {
        if (!IsAlive) return;
        if (Time.time < nextTargetRefresh) return;
        nextTargetRefresh = Time.time + .2f;
        player = FindLivingPlayer();
    }

    private void FixedUpdate()
    {
        if (!body || state == BossState.Dead) return;
        if (state != BossState.ChairCharge) body.linearVelocity = Vector2.zero;
    }

    private IEnumerator RunBossPhases()
    {
        yield return new WaitForSeconds(startDelay);

        yield return RadioCallPhase();
        if (!IsAlive) yield break;
        yield return VulnerabilityWindow(BossState.VulnerableAfterCall);

        yield return PaperworkPhase();
        if (!IsAlive) yield break;
        yield return VulnerabilityWindow(BossState.VulnerableAfterPaperwork);

        yield return ChairChargePhase();
        if (!IsAlive) yield break;
        yield return VulnerabilityWindow(BossState.VulnerableAfterCharge);
    }

    private IEnumerator RadioCallPhase()
    {
        state = BossState.RadioCall;
        TriggerAnimation(callTrigger);
        float elapsed = 0;
        float nextPulse = 0;
        int pulseIndex = 0;

        while (elapsed < callDuration && IsAlive)
        {
            if (IsPlayerTooClose())
            {
                yield return ProximitySwing();
                if (!IsAlive) yield break;
            }

            if (elapsed >= nextPulse)
            {
                EmitRadioPulse(pulseIndex++);
                nextPulse += radioPulseInterval;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    private IEnumerator PaperworkPhase()
    {
        state = BossState.PaperworkAttack;
        TriggerAnimation(angryTrigger);
        float elapsed = 0;
        float nextThrow = 0;

        while (elapsed < paperworkDuration && IsAlive)
        {
            if (IsPlayerTooClose())
            {
                yield return ProximitySwing();
                if (!IsAlive) yield break;
            }

            if (elapsed >= nextThrow)
            {
                ThrowOfficeSupply();
                nextThrow += throwInterval;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    private IEnumerator ChairChargePhase()
    {
        state = BossState.ChairCharge;
        TriggerAnimation(chairTrigger);
        if (deskObject) deskObject.gameObject.SetActive(false);

        Vector2 direction = DirectionToPlayer();
        if (direction.sqrMagnitude < .0001f) direction = Vector2.right;
        body.linearVelocity = direction * chairSpeed;

        float elapsed = 0;
        var damaged = new HashSet<PlayerHealthFunctionality>();
        while (elapsed < chairChargeDuration && IsAlive)
        {
            DamagePlayersInCircle(body.position, chairImpactRadius, chairImpactDamage, damaged);
            elapsed += Time.fixedDeltaTime;
            yield return new WaitForFixedUpdate();
        }

        body.linearVelocity = Vector2.zero;
    }

    private IEnumerator VulnerabilityWindow(BossState vulnerableState)
    {
        state = vulnerableState;
        float elapsed = 0;
        while (elapsed < vulnerabilityDuration && IsAlive)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }
    }

    private IEnumerator ProximitySwing()
    {
        BossState previousState = state;
        state = BossState.ProximitySwing;
        TriggerAnimation(riseTrigger);
        float elapsed = 0;
        float nextDamage = 0;
        var damaged = new HashSet<PlayerHealthFunctionality>();

        while (elapsed < armSwingDuration && IsAlive)
        {
            if (elapsed >= nextDamage)
            {
                DamagePlayersInCircle(body.position, proximityRadius, armSwingDamage, damaged);
                nextDamage += armSwingDamageInterval;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }

        if (IsAlive) state = previousState;
    }

    private void EmitRadioPulse(int pulseIndex)
    {
        int count = Mathf.Max(4, radioSignalsPerPulse);
        float stagger = pulseIndex % 2 == 0 ? 0 : Mathf.PI / count;
        var color = new Color(.3f, .85f, 1f, .95f);
        JackBossTelegraph.Radial(body.position, 2.2f, count, color, .22f);

        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.PI * 2f / count + stagger;
            SpawnProjectile(radioSignalPrefab, body.position,
                new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), radioSignalSpeed,
                radioSignalDamage, radioSignalLifetime, color, .18f);
        }
    }

    private void ThrowOfficeSupply()
    {
        Vector2 direction = DirectionToPlayer();
        if (direction.sqrMagnitude < .0001f || !officeSupplyPrefab) return;
        Vector2 origin = body.position + direction * officeSupplySpawnDistance;
        var color = new Color(.9f, .78f, .48f, 1f);
        JackBossTelegraph.Line(body.position, origin + direction * 2f, color, .15f);
        SpawnProjectile(officeSupplyPrefab, origin, direction, officeSupplySpeed,
            officeSupplyDamage, officeSupplyLifetime, color, .28f);
    }

    private void SpawnProjectile(GameObject prefab, Vector2 position, Vector2 direction,
        float speed, int damage, float lifetime, Color color, float size)
    {
        if (!prefab) return;
        var instance = Instantiate(prefab, position, Quaternion.identity);
        var projectile = instance.GetComponent<JackBossProjectile>();
        if (projectile)
            projectile.Initialize(direction, speed, damage, lifetime, transform, color, size);
        else
            Destroy(instance);
    }

    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true)
    {
        if (!IsAlive || !IsVulnerable || damage <= 0) return 0;
        int dealt = Mathf.Min(CurrentHealth, damage);
        CurrentHealth -= dealt;
        if (CurrentHealth <= 0) Die();
        return dealt;
    }

    public void TakeDamage(int damage) => TakeItemDamage(damage, transform.position);

    private void Die()
    {
        if (state == BossState.Dead) return;
        state = BossState.Dead;
        body.linearVelocity = Vector2.zero;
        body.simulated = false;
        if (bodyCollider) bodyCollider.enabled = false;
        TriggerAnimation(deathTrigger);
        if (bossRoutine != null) StopCoroutine(bossRoutine);
        bossRoutine = null;
        if (deathDelay <= 0) Destroy(gameObject);
        else Destroy(gameObject, deathDelay);
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (state != BossState.ChairCharge || collision.contactCount == 0) return;
        var hitPlayer = collision.collider.GetComponentInParent<PlayerHealthFunctionality>();
        if (hitPlayer)
        {
            hitPlayer.TakeDamage(chairImpactDamage);
            return;
        }

        Vector2 reflected = Vector2.Reflect(body.linearVelocity.normalized, collision.GetContact(0).normal);
        reflected = Rotate(reflected, Random.Range(-bounceRandomAngle, bounceRandomAngle));
        body.linearVelocity = reflected.normalized * chairSpeed * Random.Range(.82f, 1.15f);
    }

    private bool IsPlayerTooClose()
    {
        return player && (GetColliderCenter(player) - body.position).sqrMagnitude
            <= proximityRadius * proximityRadius;
    }

    private Vector2 DirectionToPlayer()
    {
        if (!player) return Vector2.zero;
        Vector2 offset = GetColliderCenter(player) - body.position;
        return offset.sqrMagnitude > .0001f ? offset.normalized : Vector2.zero;
    }

    private Transform FindLivingPlayer()
    {
        Transform nearest = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (var candidate in GameObject.FindGameObjectsWithTag("Player"))
        {
            var health = candidate.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0) continue;
            float distance = (GetColliderCenter(candidate.transform) - body.position).sqrMagnitude;
            if (distance < nearestDistance) { nearestDistance = distance; nearest = candidate.transform; }
        }
        return nearest;
    }

    private static void DamagePlayersInCircle(Vector2 center, float radius, int damage,
        HashSet<PlayerHealthFunctionality> alreadyDamaged)
    {
        foreach (var collider in Physics2D.OverlapCircleAll(center, radius))
        {
            var health = collider.GetComponentInParent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth > 0 && alreadyDamaged.Add(health)) health.TakeDamage(damage);
        }
    }

    private void TriggerAnimation(string trigger)
    {
        if (animator && !string.IsNullOrEmpty(trigger)) animator.SetTrigger(trigger);
    }

    private static Vector2 Rotate(Vector2 vector, float degrees)
    {
        float radians = degrees * Mathf.Deg2Rad;
        float cosine = Mathf.Cos(radians);
        float sine = Mathf.Sin(radians);
        return new Vector2(vector.x * cosine - vector.y * sine, vector.x * sine + vector.y * cosine);
    }

    private static Vector2 GetColliderCenter(Transform target)
    {
        var collider = target.GetComponent<Collider2D>() ?? target.GetComponentInChildren<Collider2D>();
        return collider ? collider.bounds.center : (Vector2)target.position;
    }

    private void OnDisable()
    {
        if (bossRoutine != null) StopCoroutine(bossRoutine);
        if (body) body.linearVelocity = Vector2.zero;
    }
}
