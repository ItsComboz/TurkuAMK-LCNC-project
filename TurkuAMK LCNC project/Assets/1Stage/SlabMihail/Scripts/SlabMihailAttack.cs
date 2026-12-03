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

    [Header("Jump ultimate voice") ]
    [SerializeField] private AudioClip[] ultimateClips;
    [SerializeField, Range(0,1)] private float ultimateVolume = .26f;

    [Header("Jump ultimate ground targeting") ]
    [SerializeField] private Sprite targetingSprite;
    [SerializeField] private int targetingSortingOrder = 3;
    [SerializeField, Range(.1f,1)] private float targetLockFraction = .75f;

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
    [SerializeField, Min(0)] private int slamDamage = 100;

    [Header("Concrete sludge")]
    [SerializeField] private GameObject sludgePrefab;
    [SerializeField, Min(.05f)] private float sludgeWindup = .65f;
    [SerializeField, Min(.1f)] private float sludgeSpeed = 5f;
    [SerializeField, Min(0)] private int sludgeDamage = 12;
    [SerializeField, Min(.1f)] private float sludgeSpawnDistance = 1.1f;

    private SlabMihailMovement movement;
    private SlabMihailHealth health;
    private Coroutine attackRoutine;
    private float nextAttackTime;
    private int previousPattern = -1;
    private SlabMihailTelegraph activeTarget;
    private Vector2 aimedPoint;
    private AudioSource ultimateVoice;
    private int lastUltimateClip=-1;
    public AudioSource UltimateVoice => ultimateVoice;

    private void Awake()
    {
        movement = GetComponent<SlabMihailMovement>();
        health = GetComponent<SlabMihailHealth>();
        ultimateVoice=gameObject.AddComponent<AudioSource>();ultimateVoice.playOnAwake=false;
        ultimateVoice.loop=false;ultimateVoice.spatialBlend=0;ultimateVoice.dopplerLevel=0;ultimateVoice.priority=70;ultimateVoice.volume=ultimateVolume;
        if (!sludgePrefab) Debug.LogWarning("SlabMihailAttack has no concrete sludge prefab assigned.", this);
    }

    private void Start() => nextAttackTime = Time.time + ScaledDuration(firstAttackDelay);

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

        nextAttackTime = Time.time + ScaledDuration(attackCooldown);
        attackRoutine = null;
    }

    private IEnumerator LungeAttack()
    {
        Transform target = movement.Target;
        Vector2 direction = DirectionTo(target);
        if (direction == Vector2.zero) yield break;

        movement.BeginSlamWindup();
        GetComponent<SlabMihailAnimator>()?.Face(direction);
        float windup = ScaledDuration(lungeWindup);
        float duration = ScaledDuration(lungeDuration);
        yield return new WaitForSeconds(windup);
        direction=DirectionTo(target);
        if(!movement.IsEngaged || direction.sqrMagnitude<.0001f){movement.CancelAttackMovement();yield break;}
        direction.Normalize();
        yield return FaceBeforeStrike(direction);
        if (!movement.IsEngaged) { movement.CancelAttackMovement(); yield break; }

        if (!movement.BeginLunge(direction, lungeDistance, duration))
        {
            movement.CancelAttackMovement();
            yield break;
        }
        var damaged = new HashSet<PlayerHealthFunctionality>();
        float endTime = Time.time + duration;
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
        Vector2 landingPoint = target.position;

        movement.BeginSlamWindup();
        float windup = ScaledDuration(slamWindup);
        float jumpDuration = ScaledDuration(slamJumpDuration);
        float recovery = ScaledDuration(slamRecovery);
        PlayUltimateVoice();
        yield return Aim(target,windup,slamRadius,true,jumpDuration);
        landingPoint=aimedPoint;
        yield return FaceBeforeStrike(landingPoint - movement.GroundPosition);
        if(!movement.IsEngaged){ClearTarget();movement.CancelAttackMovement();yield break;}

        if (!movement.BeginSlam(landingPoint, jumpDuration, recovery))
        {
            movement.CancelAttackMovement();
            yield break;
        }
        while (!movement.IsSlamRecovering && !movement.IsDead) yield return null;
        ClearTarget();
        if (!movement.IsDead)
        {
            DamagePlayersInCircle(landingPoint, slamRadius, slamDamage,
                new HashSet<PlayerHealthFunctionality>(), true);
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
        GetComponent<SlabMihailAnimator>()?.Face(direction);
        float windup = ScaledDuration(sludgeWindup);
        yield return new WaitForSeconds(windup);
        direction=DirectionTo(target);
        if(!movement.IsEngaged || direction.sqrMagnitude<.0001f){movement.CancelAttackMovement();yield break;}
        direction.Normalize();
        yield return FaceBeforeStrike(direction);
        if (!movement.IsEngaged) { movement.CancelAttackMovement(); yield break; }

        if (!movement.IsDead)
        {
            var sludge = Instantiate(sludgePrefab, origin + direction * sludgeSpawnDistance, Quaternion.identity);
            var projectile = sludge.GetComponent<SlabMihailConcreteSludge>();
            if (projectile) projectile.Initialize(direction, sludgeSpeed, sludgeDamage, transform);
            else Destroy(sludge);
        }
        movement.CancelAttackMovement();
    }

    private void PlayUltimateVoice()
    {
        if(!ultimateVoice || ultimateVoice.isPlaying || ultimateClips==null || ultimateClips.Length==0)return;
        int selected=Random.Range(0,ultimateClips.Length);
        if(ultimateClips.Length>1 && selected==lastUltimateClip)selected=(selected+1+Random.Range(0,ultimateClips.Length-1))%ultimateClips.Length;
        var clip=ultimateClips[selected];if(!clip)return;
        lastUltimateClip=selected;ultimateVoice.clip=clip;ultimateVoice.volume=ultimateVolume;ultimateVoice.Play();
    }

    private IEnumerator FaceBeforeStrike(Vector2 direction)
    {
        var visual = GetComponent<SlabMihailAnimator>();
        if (!visual || !visual.isActiveAndEnabled) yield break;
        visual.Face(direction);
        while (visual && visual.isActiveAndEnabled && visual.IsTurning && !movement.IsDead) yield return null;
    }

    private IEnumerator Aim(Transform target,float duration,float radius,bool safeLanding,float hold=0)
    {
        ClearTarget();aimedPoint=target ? (Vector2)target.position : movement.GroundPosition;
        var visual = GetComponent<SlabMihailAnimator>();
        float turnAllowance = visual ? visual.MaximumTurnDuration : 0;
        activeTarget=SlabMihailTelegraph.Target(targetingSprite,aimedPoint,radius,duration+hold+turnAllowance+.2f,targetingSortingOrder);
        for(float elapsed=0;elapsed<duration;elapsed+=Time.deltaTime)
        {
            if(!movement.IsEngaged || !target){ClearTarget();yield break;}
            if(elapsed<duration*targetLockFraction)
            {
                aimedPoint=safeLanding?movement.FindSafeLanding(target.position):(Vector2)target.position;
                if(activeTarget)activeTarget.SetCenter(aimedPoint);
                GetComponent<SlabMihailAnimator>()?.Face(aimedPoint-movement.GroundPosition);
            }
            yield return null;
        }
        if(hold<=0)ClearTarget();
    }

    private void ClearTarget()
    {
        if(activeTarget)Destroy(activeTarget.gameObject);
        activeTarget=null;
    }

    private Vector2 DirectionTo(Transform target)
    {
        if (!target) return Vector2.zero;
        Vector2 offset = SlabMihailMovement.GetColliderCenter(target) - movement.BodyCenter;
        return offset.sqrMagnitude > .0001f ? offset.normalized : Vector2.zero;
    }

    private float ScaledDuration(float baseDuration)
    {
        float multiplier = health ? Mathf.Max(1f, health.AttackSpeedMultiplier) : 1f;
        return Mathf.Max(.02f, baseDuration / multiplier);
    }

    private static void DamagePlayersInCircle(Vector2 center, float radius, int damage,
        HashSet<PlayerHealthFunctionality> damaged, bool groundSlam = false)
    {
        var hits = Physics2D.OverlapCircleAll(center, radius);
        foreach (var hit in hits)
        {
            var player = hit.GetComponentInParent<PlayerHealthFunctionality>();
            if (!player || player.CurrentHealth <= 0) continue;
            // The marked ground area hits the player's feet, not a head extending into it.
            if (groundSlam && ((Vector2)player.transform.position - center).sqrMagnitude > radius * radius) continue;
            if (damaged.Add(player)) player.TakeDamage(damage, groundSlam);
        }
    }

    private void OnDisable()
    {
        if (attackRoutine != null) StopCoroutine(attackRoutine);
        attackRoutine = null;
        ClearTarget();
        if(ultimateVoice)ultimateVoice.Stop();
        if (movement && !movement.IsDead) movement.CancelAttackMovement();
    }
}
