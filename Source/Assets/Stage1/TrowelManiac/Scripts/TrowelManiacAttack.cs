using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, null, null, "EnemyAttack")]
[DisallowMultipleComponent, RequireComponent(typeof(TrowelManiacMovement))]
public sealed class TrowelManiacAttack : MonoBehaviour
{
    [Header("Attack")]
    [SerializeField, Min(0)] private int attackDamage = 10;
    [SerializeField, Min(0)] private float attackRange = 1.6f;
    [SerializeField, Min(0)] private float attackCooldown = 1.5f;
    [SerializeField, Min(0)] private float combatExitPadding = .25f;
    [SerializeField, Min(0), Tooltip("Stand slightly inside the actual hitbox reach, rather than stopping where every swing misses.")]
    private float approachPadding = .08f;
    [SerializeField, Min(0), Tooltip("Briefly tolerate a passing ally, then move to another attack lane if the strike stays blocked.")]
    private float blockedStrikeRepositionDelay = .25f;
    [Header("Timing (idle / wind-up / contact / recovery)")]
    [SerializeField, Min(.01f)] private float windupDuration = .24f;
    [SerializeField, Min(.01f)] private float hitboxLifetime = .16f;
    [SerializeField, Min(.01f)] private float recoveryDuration = .24f;
    [SerializeField, Range(0, 4)] private float releaseAimCorrectionDegrees = 1.5f;
    [Header("Melee swish (one sound per swing, including misses)")]
    [SerializeField] private AudioClip attackSound;
    [SerializeField, Range(0, 1)] private float attackSoundVolume = .09f;
    [SerializeField, Min(0)] private float attackSoundPeakTime = .04f;
    [SerializeField, Range(0, .1f)] private float attackSoundPitchVariation = .025f;
    [SerializeField, Min(0)] private float attackSoundFullVolumeDistance = 8;
    [SerializeField, Min(.1f)] private float attackSoundAudibleDistance = 24;
    [SerializeField, Min(1)] private int maximumAttackVoices = 4;
    [SerializeField, Min(0)] private float attackSoundSpacing = .05f;
    [Header("Independent, invisible hitbox")]
    [SerializeField] private GameObject attackHitboxPrefab;
    [SerializeField, Min(0)] private float hitboxDistance = .85f;
    [SerializeField] private LayerMask damageLayers = ~0;
    [SerializeField] private bool requireLineOfSight = true;
    [SerializeField] private LayerMask obstacleLayers = ~0;

    public bool IsAttacking { get; private set; }
    public bool HoldsPosition => IsAttacking || holdingPosition;
    public float ApproachDistance => Mathf.Max(.05f, Mathf.Min(attackRange, hitboxDistance + hitboxForwardExtent) - approachPadding);
    private float EngagementDistance => Mathf.Max(.05f, Mathf.Min(attackRange, hitboxDistance + hitboxForwardExtent) - approachPadding * .5f);
    private TrowelManiacMovement movement;
    private TrowelManiacAnimator spriteAnimator;
    private Coroutine attackRoutine;
    private GameObject activeHitbox;
    private float nextAttackTime;
    private float hitboxForwardExtent;
    private float blockedSince = float.NegativeInfinity;
    private bool holdingPosition;
    private Transform combatTarget;
    private readonly List<Collider2D> overlappingColliders = new List<Collider2D>();
    private readonly HashSet<PlayerHealthFunctionality> damagedPlayers = new HashSet<PlayerHealthFunctionality>();
    private readonly List<RaycastHit2D> sightHits = new List<RaycastHit2D>();
    private AudioSource attackAudioSource;
    private double attackSoundEndsAt;
    private static double nextAttackSoundTime;
    private static readonly List<TrowelManiacAttack> AttackVoices = new List<TrowelManiacAttack>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetAttackVoices()
    {
        AttackVoices.Clear();
        nextAttackSoundTime = double.NegativeInfinity;
    }

    private void Awake()
    {
        movement = GetComponent<TrowelManiacMovement>();
        spriteAnimator = GetComponent<TrowelManiacAnimator>();
        if (!attackHitboxPrefab) Debug.LogError("Assign TrowelManiac's attack hitbox prefab.", this);
        else
        {
            // The prefab's local X axis is the swing direction after rotation.
            var shape = attackHitboxPrefab.GetComponent<Collider2D>();
            float scale = Mathf.Abs(attackHitboxPrefab.transform.localScale.x);
            if (shape is CapsuleCollider2D capsule) hitboxForwardExtent = (capsule.offset.x + capsule.size.x * .5f) * scale;
            else if (shape is BoxCollider2D box) hitboxForwardExtent = (box.offset.x + box.size.x * .5f) * scale;
            else if (shape is CircleCollider2D circle) hitboxForwardExtent = (circle.offset.x + circle.radius) * scale;
        }
    }

    private void Update()
    {
        if (IsAttacking) return;
        Transform target = movement.Target;
        var health = target ? target.GetComponent<PlayerHealthFunctionality>() : null;
        if (!target || !target.gameObject.activeInHierarchy || (health && health.CurrentHealth <= 0))
        {
            holdingPosition = false;
            combatTarget = null;
            return;
        }
        if (combatTarget != target) holdingPosition = false;
        Vector2 offset = movement.TargetCenter - movement.BodyCenter;
        float range = EngagementDistance + (holdingPosition ? combatExitPadding : 0);
        if (offset.sqrMagnitude > range * range)
        {
            holdingPosition = false;
            return;
        }
        bool clearStrike = HasClearStrike(target);
        if (!clearStrike)
        {
            if (float.IsNegativeInfinity(blockedSince)) blockedSince = Time.time;
            if (Time.time - blockedSince >= blockedStrikeRepositionDelay) holdingPosition = false;
            return;
        }
        blockedSince = float.NegativeInfinity;
        holdingPosition = true;
        combatTarget = target;
        if (movement.IsKnockedBack || Time.time < nextAttackTime || !attackHitboxPrefab || !clearStrike) return;
        nextAttackTime = Time.time + attackCooldown;
        if (offset.sqrMagnitude < .0001f) offset = TrowelManiacMovement.GetColliderCenter(target) - movement.BodyCenter;
        if (offset.sqrMagnitude < .0001f) offset = TrowelManiacDirections.ToWorld(movement.Facing, movement.DirectionCamera);
        movement.Face(offset, true);
        Vector2 direction = offset.normalized;
        IsAttacking = true;
        HorsingAround.Networking.NetworkManager.Instance?.NotifyAttack(this, direction);
        attackRoutine = StartCoroutine(PerformAttack(direction));
    }

    private IEnumerator PerformAttack(Vector2 direction)
    {
        if (spriteAnimator) spriteAnimator.BeginAttack(movement.Facing, windupDuration, hitboxLifetime, recoveryDuration);
        PlayAttackSound();
        yield return new WaitForSeconds(windupDuration);
        if (combatTarget && HasClearStrike(combatTarget))
            direction = AttackAimAssist.LimitCorrection(direction, movement.TargetCenter - movement.BodyCenter, releaseAimCorrectionDegrees);
        // Lock the swing direction, even when the player crosses behind us.
        float rotation = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        activeHitbox = Instantiate(attackHitboxPrefab,
            (Vector3)movement.BodyCenter + (Vector3)(direction * hitboxDistance), Quaternion.Euler(0, 0, rotation));
        var hitboxCollider = activeHitbox.GetComponent<Collider2D>();
        if (!hitboxCollider)
        {
            Debug.LogError("TrowelManiac's hitbox requires a Collider2D.", this);
            CancelAttack();
            yield break;
        }
        hitboxCollider.isTrigger = true;
        damagedPlayers.Clear();
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(damageLayers);
        float activeUntil = Time.time + hitboxLifetime;
        do
        {
            Physics2D.SyncTransforms();
            overlappingColliders.Clear();
            Physics2D.OverlapCollider(hitboxCollider, filter, overlappingColliders);
            foreach (var contact in overlappingColliders)
            {
                var health = contact.GetComponentInParent<PlayerHealthFunctionality>();
                if (health && health.CompareTag("Player") && !damagedPlayers.Contains(health) && HasClearStrike(health.transform))
                {
                    damagedPlayers.Add(health);
                    health.TakeDamage(attackDamage);
                }
            }
            yield return new WaitForFixedUpdate();
        } while (Time.time < activeUntil);
        Destroy(activeHitbox);
        activeHitbox = null;
        yield return new WaitForSeconds(recoveryDuration);
        IsAttacking = false;
        attackRoutine = null;
        if (spriteAnimator) spriteAnimator.EndAttack();
        // A displaced target may be just outside actual weapon reach. After a
        // miss, approach again instead of remaining in a permanent standoff.
        if (damagedPlayers.Count == 0)
            holdingPosition = false;
    }

    public void CancelAttack()
    {
        if (attackAudioSource) attackAudioSource.Stop();
        AttackVoices.Remove(this);
        if (attackRoutine != null) StopCoroutine(attackRoutine);
        attackRoutine = null;
        if (activeHitbox)
        {
            activeHitbox.SetActive(false);
            Destroy(activeHitbox);
        }
        activeHitbox = null;
        IsAttacking = false;
        holdingPosition = false;
        combatTarget = null;
        blockedSince = float.NegativeInfinity;
        if (spriteAnimator) spriteAnimator.EndAttack();
    }

    private void OnDisable() => CancelAttack();

    private void PlayAttackSound()
    {
        double now = AudioSettings.dspTime;
        if (!attackSound || attackSoundVolume <= 0 || now < nextAttackSoundTime) return;
        HorsingAround.Networking.NetworkManager.Instance?.NotifySound(this, attackSound, GameAudioBus.Enemy, movement.BodyCenter,
            attackSoundVolume, Mathf.Min(1, attackSound.length), 0, 1, Mathf.Max(0, windupDuration - attackSoundPeakTime));
        if (!GameAudio.LocallyAudible(gameObject.scene)) return;
        float volume = attackSoundVolume;
        var camera = Camera.main;
        if (camera)
        {
            float distance = Vector2.Distance(movement.BodyCenter, camera.transform.position);
            float far = Mathf.Max(attackSoundFullVolumeDistance + .01f, attackSoundAudibleDistance);
            volume *= 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(attackSoundFullVolumeDistance, far, distance));
        }
        if (volume <= .001f) return;
        AttackVoices.RemoveAll(voice => !voice || !voice.attackAudioSource || now >= voice.attackSoundEndsAt);
        if (AttackVoices.Count >= Mathf.Max(1, maximumAttackVoices)) return;
        if (!attackAudioSource)
        {
            attackAudioSource = gameObject.AddComponent<AudioSource>();
            attackAudioSource.playOnAwake = false;
            attackAudioSource.loop = false;
            attackAudioSource.spatialBlend = 0;
            attackAudioSource.dopplerLevel = 0;
            attackAudioSource.priority = 190;
            GameAudio.Route(attackAudioSource, GameAudioBus.Enemy);
        }
        attackAudioSource.clip = attackSound;
        attackAudioSource.volume = volume;
        attackAudioSource.pitch = 1 + Random.Range(-attackSoundPitchVariation, attackSoundPitchVariation);
        // The short recording peaks at contact, as the tool completes its swing.
        float delay = Mathf.Max(0, windupDuration - attackSoundPeakTime / attackAudioSource.pitch);
        attackAudioSource.PlayScheduled(now + delay);
        attackSoundEndsAt = now + delay + attackSound.length / attackAudioSource.pitch + .02f;
        nextAttackSoundTime = now + attackSoundSpacing;
        AttackVoices.Add(this);
    }

    public bool HasClearStrike(Transform target)
    {
        if (!target) return false;
        if (!requireLineOfSight) return true;
        var filter = new ContactFilter2D { useTriggers = false };
        filter.SetLayerMask(obstacleLayers);
        sightHits.Clear();
        Physics2D.Linecast(
            movement.BodyCenter,
            TrowelManiacMovement.GetTargetPoint(target, movement.BodyCenter),
            filter,
            sightHits);
        foreach (var hit in sightHits)
        {
            if (!hit.collider || hit.transform.IsChildOf(transform) || hit.transform.IsChildOf(target)) continue;
            return false;
        }
        return true;
    }
}
