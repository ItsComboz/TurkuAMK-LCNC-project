using System.Collections.Generic;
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
    [Header("Nail gun shot audio")]
    [SerializeField] private AudioClip shotSound;
    [SerializeField, Range(0, 1)] private float shotSoundVolume = .075f;
    [SerializeField, Min(0)] private float shotSoundStartTime = .26f;
    [SerializeField, Range(0, .1f)] private float shotSoundPitchVariation = .025f;
    [SerializeField, Min(0)] private float shotSoundFullVolumeDistance = 8;
    [SerializeField, Min(.1f)] private float shotSoundAudibleDistance = 24;
    [SerializeField, Min(1)] private int maximumShotVoices = 4;
    [SerializeField, Min(0)] private float shotSoundSpacing = .05f;
    [Header("Nail flight: quiet air movement")]
    [SerializeField] private AudioClip flightSound;
    [SerializeField, Range(0, 1)] private float flightSoundVolume = .0375f;
    [SerializeField, Min(0)] private float flightSoundStartTime = .12f;
    [SerializeField, Min(.05f)] private float flightSoundDuration = .55f;
    [Header("Projectile")]
    [SerializeField] private Sprite projectileSprite;
    [SerializeField, Min(.01f)] private float projectileSpeed = 13.8f;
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
    private readonly List<RaycastHit2D> aimSightHits = new List<RaycastHit2D>();
    private AudioSource shotAudioSource;
    private double shotSoundEndsAt;
    private static double nextShotSoundTime;
    private static readonly List<NailGunnerAttack> ShotVoices = new List<NailGunnerAttack>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetShotVoices()
    {
        ShotVoices.Clear();
        nextShotSoundTime = double.NegativeInfinity;
    }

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
            Vector2 exposed = AttackAimAssist.ExposedTargetPoint(movement.BodyCenter, transform, target, obstructionLayers, aimSightHits);
            if (!HasLineOfSight(movement.BodyCenter, exposed, target)) return;
            if (!projectileSprite || !spriteAnimator || !spriteRenderer) return;
            attackTarget = target;
            aimPoint = exposed;
            attackStart = Time.time;
            attacking = true;
            fired = aimLocked = false;
            movement.SetAttacking(true);
            HorsingAround.Networking.NetworkManager.Instance?.NotifyAttack(this, aimPoint - movement.BodyCenter);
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
                aimPoint = AttackAimAssist.ExposedTargetPoint(movement.BodyCenter, transform, attackTarget, obstructionLayers, aimSightHits);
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
            Vector2 point = AttackAimAssist.ExposedTargetPoint(muzzle, transform, attackTarget, obstructionLayers, aimSightHits);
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
        if (flightSound && flightSoundVolume > 0)
        {
            var flight = shot.AddComponent<ProjectileFlightSound>();
            flight.Configure(flightSound, flightSoundVolume, flightSoundStartTime, flightSoundDuration);
            flight.Begin(this);
        }
        PlayShotSound(muzzle);
    }

    private void PlayShotSound(Vector2 muzzle)
    {
        double now = AudioSettings.dspTime;
        if (!shotSound || shotSoundVolume <= 0 || now < nextShotSoundTime) return;
        HorsingAround.Networking.NetworkManager.Instance?.NotifySound(this, shotSound, GameAudioBus.Enemy, muzzle,
            shotSoundVolume, Mathf.Min(1, shotSound.length - shotSoundStartTime), shotSoundStartTime, 1);
        if (!GameAudio.LocallyAudible(gameObject.scene)) return;
        float volume = shotSoundVolume;
        var camera = Camera.main;
        if (camera)
        {
            float distance = Vector2.Distance(muzzle, camera.transform.position);
            float far = Mathf.Max(shotSoundFullVolumeDistance + .01f, shotSoundAudibleDistance);
            volume *= 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(shotSoundFullVolumeDistance, far, distance));
        }
        if (volume <= .001f) return;
        ShotVoices.RemoveAll(voice => !voice || !voice.shotAudioSource
            || !voice.shotAudioSource.isActiveAndEnabled || now >= voice.shotSoundEndsAt);
        if (ShotVoices.Count >= Mathf.Max(1, maximumShotVoices)) return;
        if (!shotAudioSource)
        {
            shotAudioSource = gameObject.AddComponent<AudioSource>();
            shotAudioSource.playOnAwake = false;
            shotAudioSource.loop = false;
            shotAudioSource.spatialBlend = 0;
            shotAudioSource.dopplerLevel = 0;
            shotAudioSource.priority = 190;
            GameAudio.Route(shotAudioSource, GameAudioBus.Enemy);
        }
        shotAudioSource.clip = shotSound;
        shotAudioSource.volume = volume;
        shotAudioSource.pitch = 1 + Random.Range(-shotSoundPitchVariation, shotSoundPitchVariation);
        float start = Mathf.Clamp(shotSoundStartTime, 0, Mathf.Max(0, shotSound.length - .01f));
        shotAudioSource.Play();
        // Skip the recording's silent lead-in so the pneumatic snap matches nail release.
        shotAudioSource.timeSamples = Mathf.Clamp(Mathf.RoundToInt(start * shotSound.frequency), 0, shotSound.samples - 1);
        shotSoundEndsAt = now + (shotSound.length - start) / shotAudioSource.pitch + .02f;
        nextShotSoundTime = now + shotSoundSpacing;
        ShotVoices.Add(this);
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
