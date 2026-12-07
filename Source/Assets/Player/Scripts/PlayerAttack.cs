using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerAttack : MonoBehaviour
{
    [Header("Turn, wind-up, contact and recovery")]
    [SerializeField, Range(0, .08f)] private float arrowChordWindow = .035f;
    [SerializeField, Min(.005f)] private float turnSecondsPerSector = .025f;
    [SerializeField, Min(.01f)] private float windupDuration = .28f;
    [SerializeField, Min(.01f)] private float recoveryDuration = .16f;
    [SerializeField] private GameObject hitboxPrefab;
    [SerializeField, Min(.1f), Tooltip("Scales only the ordinary melee contact shape; projectile size and artwork stay unchanged.")]
    private float meleeHitboxScale = 1.2f;
    [SerializeField, Min(0f)] private float hitboxDistance = 1f;
    [SerializeField, Min(0.01f)] private float hitboxLifetime = 0.2f;
    [SerializeField, Min(0f)] private float attackCooldown = 0.5f;
    [SerializeField, Min(0)] private int attackDamage = 10;
    [SerializeField, Range(0f, 180f), Tooltip("Angle between projectile paths. The pattern is centered on the attack direction and capped at 180 degrees.")]
    private float projectileSeparationDegrees = 15f;
    [Header("Subtle aim assistance (committed before the swing)")]
    [SerializeField, Min(0)] private float aimAssistRange = 4.4f;
    [SerializeField, Range(0, 10)] private float aimAssistConeDegrees = 10;
    [SerializeField, Range(0, 1)] private float aimAssistStrength = .7f;
    [SerializeField] private LayerMask aimAssistLayers = ~0;
    [SerializeField] private LayerMask obstructionLayers = ~0;
    [SerializeField] private bool requireLineOfSight = true;
    [SerializeField, Min(0)] private float projectileHammerClearance = .02f;
    [Header("Projectile assistance at hammer release")]
    [Tooltip("Target center must be inside this angle on either side of the chosen eight-way heading. Values below 22.5 leave gaps between directions. The flight line then compensates for the hammer's offset.")]
    [SerializeField, Range(0, 20)] private float projectileAimAssistDegrees = 10;
    [SerializeField, Min(0)] private float projectileAimAssistRange = 16;
    [Tooltip("Very close targets are handled by the hammer; avoids sideways snaps from a muzzle already past the target.")]
    [SerializeField, Min(0)] private float projectileAimAssistMinimumRange = 2.25f;
    [Header("Hammer swing sound (also on misses)")]
    [SerializeField] private AudioClip swingSound;
    [SerializeField, Range(0f, 1f)] private float swingSoundVolume = .18f;
    [SerializeField, Range(0f, .1f)] private float swingSoundPitchVariation = .035f;
    [Header("Melee impact sound")]
    [SerializeField] private AudioClip hitSound;
    [SerializeField, Range(0f, 1f)] private float hitSoundVolume = .36f;
    [SerializeField, Range(0f, .1f)] private float hitSoundPitchVariation = .035f;
    [Tooltip("Skip the clip's quiet lead-in so its impact lines up with the melee hit.")]
    [SerializeField, Min(0f)] private float hitSoundStartTime = .31f;
    [Tooltip("Prevents very fast attacks from retriggering the impact sound excessively.")]
    [SerializeField, Min(0f)] private float minimumHitSoundInterval = .08f;

    private float nextAttackTime;
    private bool attacking, pendingInput;
    private Vector2 pendingDirection;
    private float pendingSince;
    private Coroutine attackRoutine;
    private GameObject activeHitbox;
    private PlayerAnimator spriteAnimator;
    private ItemSystem itemSystem;
    private Collider2D playerCollider;
    private AudioSource swingAudioSource;
    private AudioSource hitAudioSource;
    private float nextHitSoundTime;
    private readonly System.Random audioRandom = new System.Random();
    public Vector2 AttackDirection { get; private set; } = Vector2.down;
    public int AttackDamage => attackDamage;
    public bool IsAttacking => attacking;
    private readonly List<Collider2D> overlappingColliders = new List<Collider2D>();
    private readonly HashSet<Component> damagedEnemies = new HashSet<Component>();
    private readonly List<Collider2D> aimCandidates = new List<Collider2D>();
    private readonly HashSet<Component> aimTargets = new HashSet<Component>();
    private readonly List<RaycastHit2D> sightHits = new List<RaycastHit2D>();

    private void Awake()
    {
        itemSystem = GetComponent<ItemSystem>();
        playerCollider = GetComponent<Collider2D>();
        spriteAnimator = GetComponent<PlayerAnimator>();
        if (swingSound) swingAudioSource = CreateAttackAudioSource("Melee swing audio", 128);
        if (hitSound) CreateHitAudioSource();
    }

    private void CreateHitAudioSource() => hitAudioSource = CreateAttackAudioSource("Melee impact audio", 96);

    private AudioSource CreateAttackAudioSource(string sourceName, int priority)
    {
        var source = new GameObject(sourceName).AddComponent<AudioSource>();
        source.transform.SetParent(transform, false);
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0;
        source.dopplerLevel = 0;
        source.priority = priority;
        source.priority = sourceName.Contains("impact") ? 65 : 85;
        source.ignoreListenerVolume = false;
        source.ignoreListenerPause = false;
        GameAudio.Route(source, GameAudioBus.Player);
        return source;
    }

    private void PlaySwingSound()
    {
        if (!swingSound || swingSoundVolume <= 0 || Time.timeScale <= 0) return;
        if (!swingAudioSource) swingAudioSource = CreateAttackAudioSource("Melee swing audio", 128);
        swingAudioSource.clip = swingSound;
        swingAudioSource.volume = swingSoundVolume;
        swingAudioSource.pitch = 1f + ((float)audioRandom.NextDouble() * 2f - 1f) * swingSoundPitchVariation;
        // A separate voice lets the whoosh finish naturally beneath a successful impact.
        swingAudioSource.Play();
        GameAudio.FocusPlayer();
        HorsingAround.Networking.NetworkManager.Instance?.NotifySound(this, swingSound, GameAudioBus.Player,
            transform.position, swingSoundVolume, Mathf.Min(1, swingSound.length), 0, swingAudioSource.pitch);
    }

    private void PlayHitSound()
    {
        if (!hitSound || hitSoundVolume <= 0 || Time.timeScale <= 0 || Time.unscaledTime < nextHitSoundTime) return;
        if (!hitAudioSource) CreateHitAudioSource();
        nextHitSoundTime = Time.unscaledTime + minimumHitSoundInterval;
        hitAudioSource.clip = hitSound;
        hitAudioSource.volume = hitSoundVolume;
        hitAudioSource.pitch = 1f + ((float)audioRandom.NextDouble() * 2f - 1f) * hitSoundPitchVariation;
        // One voice per player: a new impact restarts its tail rather than stacking loud hits.
        hitAudioSource.Play();
        hitAudioSource.timeSamples = Mathf.Clamp(Mathf.RoundToInt(hitSoundStartTime * hitSound.frequency), 0,
            Mathf.Max(0, hitSound.samples - 1));
        GameAudio.FocusPlayer(.2f);
        HorsingAround.Networking.NetworkManager.Instance?.NotifySound(this, hitSound, GameAudioBus.Player,
            transform.position, hitSoundVolume, Mathf.Min(1, hitSound.length - hitSoundStartTime), hitSoundStartTime, hitAudioSource.pitch);
    }

    private void OnDisable()
    {
        CancelAttack();
        if (hitAudioSource) hitAudioSource.Stop();
    }

    public bool AddAttackDamage(int damage)
    {
        if (damage <= 0 || attackDamage > int.MaxValue - damage)
        {
            Debug.LogError("Attack damage increase must be positive and cannot exceed the integer limit.", this);
            return false;
        }

        attackDamage += damage;
        return true;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || GameplayInputGate.IsBlocked || Time.timeScale <= 0 || attacking || Time.time < nextAttackTime)
        {
            pendingInput = false;
            return;
        }
        var direction = new Vector2((keyboard.rightArrowKey.isPressed ? 1 : 0) - (keyboard.leftArrowKey.isPressed ? 1 : 0),
            (keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.downArrowKey.isPressed ? 1 : 0));
        if (direction.sqrMagnitude < .0001f) { pendingInput = false; return; }
        pendingDirection = direction.normalized;
        if (!pendingInput) { pendingInput = true; pendingSince = Time.time; }
        if (Time.time - pendingSince >= arrowChordWindow) { pendingInput = false; TryAttack(pendingDirection); }
    }

    public bool TryAttack(Vector2 direction)
    {
        if (!isActiveAndEnabled || GameplayInputGate.IsBlocked || Time.timeScale <= 0 || attacking || Time.time < nextAttackTime
            || direction.sqrMagnitude < .0001f || (spriteAnimator && spriteAnimator.IsDying)) return false;
        if (hitboxPrefab == null)
        {
            Debug.LogError("Assign a hitbox prefab to PlayerAttack.", this);
            return false;
        }
        nextAttackTime = Time.time + attackCooldown;
        AttackDirection = Assist(direction.normalized);
        HorsingAround.Networking.NetworkManager.Instance?.NotifyAttack(this, AttackDirection);
        attacking = true;
        pendingInput = false;
        var body = GetComponent<Rigidbody2D>(); if (body) body.linearVelocity = Vector2.zero;
        attackRoutine = StartCoroutine(PerformAttack());
        return true;
    }

    private void Attack(Vector2 direction) => TryAttack(direction);

    private Vector2 BodyCenter => playerCollider ? (Vector2)playerCollider.bounds.center : (Vector2)transform.position;

    private Vector2 Assist(Vector2 direction)
    {
        if (aimAssistRange <= 0 || aimAssistConeDegrees <= 0 || aimAssistStrength <= 0) return direction;
        var filter = new ContactFilter2D { useTriggers = true }; filter.SetLayerMask(aimAssistLayers);
        aimCandidates.Clear(); aimTargets.Clear();
        Physics2D.OverlapCircle(BodyCenter, aimAssistRange, filter, aimCandidates);
        float score = float.PositiveInfinity; Vector2 best = direction;
        foreach (var other in aimCandidates)
        {
            if (!other || other.transform.IsChildOf(transform) || !ItemDamageableUtility.TryGet(other, out var enemy, out var component)
                || !enemy.IsAlive || !aimTargets.Add(component)) continue;
            var collider = component.GetComponent<Collider2D>();
            Vector2 point = collider ? (Vector2)collider.bounds.center : (Vector2)component.transform.position;
            Vector2 desired = point - BodyCenter;
            float angle = Vector2.Angle(direction, desired);
            if (angle > aimAssistConeDegrees || desired.sqrMagnitude > aimAssistRange * aimAssistRange
                || !Clear(BodyCenter, point, component.transform)) continue;
            float candidateScore = angle + desired.magnitude / Mathf.Max(.01f, aimAssistRange);
            if (candidateScore >= score) continue;
            score = candidateScore;
            best = AttackAimAssist.LimitCorrection(direction, desired, aimAssistConeDegrees * aimAssistStrength);
        }
        return best;
    }

    private bool Clear(Vector2 origin, Vector2 point, Transform target = null) => !requireLineOfSight ||
        AttackAimAssist.HasLineOfSight(origin, point, transform, target, obstructionLayers, sightHits);

    private IEnumerator PerformAttack()
    {
        float turn = spriteAnimator ? spriteAnimator.BeginAttackTurn(AttackDirection, turnSecondsPerSector) : 0;
        // A rendered turn may need an extra frame at low frame rates. Start the
        // wind-up only after every intervening compass view has actually shown.
        if (turn > 0)
            while (spriteAnimator && spriteAnimator.isActiveAndEnabled && spriteAnimator.IsTurning) yield return null;
        if (spriteAnimator) spriteAnimator.BeginSwing(windupDuration, hitboxLifetime, recoveryDuration);
        PlaySwingSound();
        yield return new WaitForSeconds(windupDuration);
        Vector2 hammer = spriteAnimator ? spriteAnimator.ShowImpactAndGetHammerPoint() : BodyCenter + AttackDirection * hitboxDistance;
        if (itemSystem && itemSystem.HasProjectileWeapon && Clear(BodyCenter, hammer)) FireProjectiles(AttackDirection, hammer);
        // Until that direction has swing art, attack forward rather than at
        // the sideways position of the tool in a static held-tool pose.
        Vector2 forwardReach = BodyCenter + AttackDirection * hitboxDistance;
        // A foreshortened diagonal swing covers the arc between the visible
        // low hammer and its forward reach. Its projectile origin stays exact.
        Vector2 hitPoint = spriteAnimator && spriteAnimator.HasAttackAnimation
            ? Vector2.Lerp(hammer, forwardReach, spriteAnimator.MeleeSweepBlend) : forwardReach;
        var rotation = Quaternion.Euler(0, 0, Mathf.Atan2(AttackDirection.y, AttackDirection.x) * Mathf.Rad2Deg);
        activeHitbox = Instantiate(hitboxPrefab, hitPoint, rotation);
        activeHitbox.transform.localScale *= meleeHitboxScale;
        Collider2D hitboxCollider = activeHitbox.GetComponent<Collider2D>();
        if (hitboxCollider == null)
        {
            Debug.LogError("The hitbox prefab must have a Collider2D.", hitboxPrefab);
            FinishAttack(); yield break;
        }
        // The collider's local offset must not move its centre past the drawn hammer.
        activeHitbox.transform.position = (Vector3)hitPoint - activeHitbox.transform.TransformVector(hitboxCollider.offset);
        var contactFilter = new ContactFilter2D();
        contactFilter.useTriggers = true;
        contactFilter.SetLayerMask(Physics2D.AllLayers);
        damagedEnemies.Clear();
        bool sounded = false;
        float end = Time.time + hitboxLifetime;
        do
        {
            if (Time.timeScale > 0)
            {
                Physics2D.SyncTransforms();
                overlappingColliders.Clear();
                Physics2D.OverlapCollider(hitboxCollider, contactFilter, overlappingColliders);
                if (DamageOverlaps(BodyCenter) && !sounded) { PlayHitSound(); sounded = true; }
            }
            yield return null;
        } while (Time.time < end);
        activeHitbox.SetActive(false); Destroy(activeHitbox); activeHitbox = null;
        yield return new WaitForSeconds(recoveryDuration);
        FinishAttack();
    }

    private bool DamageOverlaps(Vector2 attackOrigin)
    {
        bool successfulHit = false;
        foreach (Collider2D overlappingCollider in overlappingColliders)
        {
            if (ItemDamageableUtility.TryGet(
                    overlappingCollider,
                    out IItemDamageable damageable,
                    out Component damageableComponent)
                && damageable.IsAlive
                && !damagedEnemies.Contains(damageableComponent)
                && Clear(attackOrigin, overlappingCollider.bounds.center, damageableComponent.transform))
            {
                damagedEnemies.Add(damageableComponent);
                int damageDealt = damageable.TakeItemDamage(attackDamage, attackOrigin);
                if (damageDealt > 0) successfulHit = true;
                // Remote damage is confirmed by its owner, so TakeItemDamage
                // returns zero locally. Contact audio still belongs to this
                // swing, immediately; never predict HP, loot or damage credit.
                var remote = damageableComponent.GetComponent<HorsingAround.Networking.NetworkEntity>();
                if (remote && !remote.IsOwner && remote.State.Alive
                    && HorsingAround.Networking.NetworkManager.Instance.IsRunning) successfulHit = true;
                if (itemSystem != null)
                {
                    itemSystem.RegisterDamageDealt(damageDealt);
                }

                if (damageable.IsAlive && itemSystem != null)
                {
                    itemSystem.ApplyFireDamage(damageableComponent);
                    itemSystem.ApplyPoisonDamage(damageableComponent);
                }
            }
        }

        return successfulHit;
    }

    public void CancelAttack()
    {
        if (attackRoutine != null) StopCoroutine(attackRoutine);
        if (swingAudioSource) swingAudioSource.Stop();
        FinishAttack();
    }

    private void FinishAttack()
    {
        if (activeHitbox) { activeHitbox.SetActive(false); Destroy(activeHitbox); }
        activeHitbox = null; attackRoutine = null; attacking = pendingInput = false;
        if (spriteAnimator) spriteAnimator.EndAttack();
    }

    private void FireProjectiles(Vector2 direction, Vector2 hammer)
    {
        int projectileCount = itemSystem.ProjectileCount;
        if (projectileCount <= 0)
        {
            return;
        }
        direction = AssistProjectile(direction, hammer);

        const float maximumProjectileSpread = 180f;
        float configuredSeparation = Mathf.Max(0f, projectileSeparationDegrees);
        float maximumSeparation = projectileCount > 1
            ? maximumProjectileSpread / (projectileCount - 1)
            : configuredSeparation;
        float separation = Mathf.Min(configuredSeparation, maximumSeparation);
        float totalSpread = separation * (projectileCount - 1);
        float firstOffset = -totalSpread * 0.5f;

        for (int i = 0; i < projectileCount; i++)
        {
            float offset = firstOffset + separation * i;
            float radians = offset * Mathf.Deg2Rad;
            Vector2 projectileDirection = new Vector2(
                direction.x * Mathf.Cos(radians) - direction.y * Mathf.Sin(radians),
                direction.x * Mathf.Sin(radians) + direction.y * Mathf.Cos(radians));
            itemSystem.TryFireProjectile(projectileDirection, i, hammer + direction * projectileHammerClearance);
        }
    }

    private Vector2 AssistProjectile(Vector2 direction, Vector2 hammer)
    {
        if (projectileAimAssistDegrees <= 0 || projectileAimAssistRange <= 0) return direction;
        float heading = Mathf.Round(Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg / 45) * 45 * Mathf.Deg2Rad;
        Vector2 sector = new Vector2(Mathf.Cos(heading), Mathf.Sin(heading));
        var filter = new ContactFilter2D { useTriggers = true }; filter.SetLayerMask(aimAssistLayers);
        aimCandidates.Clear(); aimTargets.Clear();
        Physics2D.OverlapCircle(BodyCenter, projectileAimAssistRange, filter, aimCandidates);
        float score = float.PositiveInfinity; Vector2 best = direction;
        foreach (var other in aimCandidates)
        {
            if (!other || other.transform.IsChildOf(transform) || !ItemDamageableUtility.TryGet(other, out var enemy, out var component)
                || !enemy.IsAlive || !aimTargets.Add(component)) continue;
            var collider = component.GetComponent<Collider2D>();
            Vector2 point = collider ? (Vector2)collider.bounds.center : (Vector2)component.transform.position;
            Vector2 fromBody = point - BodyCenter, flight = point - hammer;
            float distance = fromBody.magnitude, angle = Vector2.Angle(sector, fromBody);
            if (distance < projectileAimAssistMinimumRange || distance > projectileAimAssistRange
                || angle > projectileAimAssistDegrees || Vector2.Dot(flight.normalized, sector) < .9f
                || !Clear(hammer, point, component.transform)) continue;
            float value = angle / Mathf.Max(.01f, projectileAimAssistDegrees) + distance / projectileAimAssistRange * .2f;
            if (value >= score) continue;
            score = value; best = flight.normalized;
        }
        return best;
    }
}
