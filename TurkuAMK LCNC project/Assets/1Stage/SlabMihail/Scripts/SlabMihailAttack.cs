using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SlabMihailAttack : MonoBehaviour
{
    private enum Pattern { Lunge, Slam, Sludge, Melee }

    [Header("General pacing")]
    [SerializeField, Min(.1f)] private float firstAttackDelay = 1.5f;
    [SerializeField, Min(.1f)] private float attackCooldown = 2.2f;
    [SerializeField] private bool chooseRandomPattern = true;
    [Tooltip("Relative ranged-pattern chances: lunge, jump ultimate, concrete ball. At most two repeats in a row.")]
    [SerializeField] private Vector3 patternWeights = new Vector3(1, 1, 2.4f);
    [SerializeField, Min(.1f)] private float attackRange = 12;
    [Header("Basic hammer strike")]
    [SerializeField, Min(.05f)] private float meleeWindup = .32f;
    [SerializeField, Min(.02f)] private float meleeContactDuration = .14f;
    [SerializeField, Min(.05f)] private float meleeRecovery = .32f;
    [SerializeField, Min(0)] private int meleeDamage = 20;
    [SerializeField, Min(.1f)] private float meleeRange = 3.05f;
    [SerializeField, Range(30, 180)] private float meleeArcDegrees = 125;
    [SerializeField, Min(.1f)] private float meleeCooldown = 1.4f;
    [SerializeField, Min(.1f)] private float closeAttackRange = 3.1f;
    [SerializeField, Min(.05f)] private float closePlayerGrace = .55f;
    [SerializeField] private LayerMask obstructionLayers = ~0;

    [Header("Jump ultimate voice") ]
    [SerializeField] private AudioClip[] ultimateClips;
    [SerializeField, Range(0,1)] private float ultimateVolume = .14f;

    [Header("Jump ultimate ground targeting") ]
    [SerializeField] private Sprite targetingSprite;
    [SerializeField] private int targetingSortingOrder = 3;
    [SerializeField, Range(.1f,1)] private float targetLockFraction = .75f;

    [Header("Lunge")]
    [SerializeField, Min(.05f)] private float lungeWindup = .65f;
    [SerializeField, Min(.1f)] private float lungeSpeed = 4.5f;
    [SerializeField, Min(.05f)] private float lungeDuration = 1.1f;
    [SerializeField, Range(0, 360)] private float lungeSteeringDegrees = 110;
    [SerializeField, Min(.1f)] private float lungeStoppingDistance = 2.1f;
    [SerializeField, Min(.05f)] private float lungeStrikeWindup = .28f;
    [SerializeField, Min(0)] private int lungeStrikeDamage = 20;

    [Header("Jump slam")]
    [SerializeField, Min(.05f)] private float slamWindup = .9f;
    [SerializeField, Min(.1f)] private float slamRadius = 2.1f;
    [SerializeField, Min(.05f)] private float slamJumpDuration = .7f;
    [SerializeField, Min(.05f)] private float slamRecovery = .65f;
    [SerializeField, Min(0)] private int slamDamage = 100;

    [Header("Concrete sludge")]
    [SerializeField] private GameObject sludgePrefab;
    [SerializeField, Min(.05f)] private float sludgeWindup = .65f;
    [SerializeField, Min(.1f)] private float sludgeSpeed = 12f;
    [SerializeField, Min(0)] private int sludgeDamage = 20;
    [Tooltip("Scales the ball artwork and its swept collision radius together.")]
    [SerializeField, Range(.5f, 2)] private float sludgeSizeMultiplier = 1.2f;
    [SerializeField, Min(.1f)] private float sludgeSpawnDistance = 1.1f;
    [SerializeField, Min(0)] private float sludgeHammerClearance = .08f;

    private SlabMihailMovement movement;
    private SlabMihailHealth health;
    private SlabMihailAnimator visual;
    private Coroutine attackRoutine;
    private float nextAttackTime;
    private int previousPattern = -1;
    private int patternRepeats;
    private SlabMihailTelegraph activeTarget;
    private Vector2 aimedPoint;
    private AudioSource ultimateVoice;
    private int lastUltimateClip=-1;
    private float nearbyTime;
    private Transform nearbyTarget;
    public AudioSource UltimateVoice => ultimateVoice;

    private void Awake()
    {
        movement = GetComponent<SlabMihailMovement>();
        health = GetComponent<SlabMihailHealth>();
        visual = GetComponent<SlabMihailAnimator>();
        ultimateVoice=gameObject.AddComponent<AudioSource>();ultimateVoice.playOnAwake=false;
        ultimateVoice.loop=false;ultimateVoice.spatialBlend=0;ultimateVoice.dopplerLevel=0;ultimateVoice.priority=70;ultimateVoice.volume=ultimateVolume;
        GameAudio.Route(ultimateVoice, GameAudioBus.Boss);
        if (!sludgePrefab) Debug.LogWarning("SlabMihailAttack has no concrete sludge prefab assigned.", this);
    }

    private void Start() => nextAttackTime = Time.time + ScaledDuration(firstAttackDelay);

    private void Update()
    {
        if (attackRoutine != null && !CanContinue()) { CancelAttack(); return; }
        if (movement.Target != nearbyTarget) { nearbyTarget = movement.Target; nearbyTime = 0; }
        float distance = movement.Target ? Vector2.Distance(movement.TargetCenter, movement.BodyCenter) : float.PositiveInfinity;
        if (movement.IsEngaged && attackRoutine == null && !movement.IsBusy && distance <= closeAttackRange)
            nearbyTime += Time.deltaTime;
        else nearbyTime = 0;
        if (attackRoutine != null || movement.IsDead || movement.IsBusy
            || !movement.Target || Time.time < nextAttackTime
            || distance > attackRange) return;

        // Give a nearby player a readable grace period; ranged/random patterns
        // never interrupt it with an immediate, untelegraphed close strike.
        if (distance <= closeAttackRange && nearbyTime < closePlayerGrace) return;
        Pattern pattern = distance <= closeAttackRange ? Pattern.Melee : ChoosePattern();
        HorsingAround.Networking.NetworkManager.Instance?.NotifyAttack(this, movement.TargetCenter - movement.BodyCenter);
        nearbyTime = 0;
        attackRoutine = StartCoroutine(PerformAttack(pattern));
    }

    private Pattern ChoosePattern()
    {
        if (!chooseRandomPattern)
        {
            previousPattern = (previousPattern + 1) % 3;
            return (Pattern)previousPattern;
        }

        float total = 0;
        for (int i = 0; i < 3; i++) if (i != previousPattern || patternRepeats < 2) total += Mathf.Max(0, patternWeights[i]);
        int selected = (previousPattern + 1) % 3;
        float roll = Random.value * total;
        for (int i = 0; i < 3 && total > 0; i++)
        {
            if (i == previousPattern && patternRepeats >= 2) continue;
            roll -= Mathf.Max(0, patternWeights[i]);
            if (roll < 0) { selected = i; break; }
        }
        patternRepeats = selected == previousPattern ? patternRepeats + 1 : 1;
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
            case Pattern.Melee: yield return BasicStrike(movement.Target, false, ScaledDuration(meleeWindup), meleeDamage); break;
        }

        if (visual) visual.EndBasicAttack();
        if (!movement.IsDead && movement.State != SlabMihailMovement.MovementState.Stunned) movement.CancelAttackMovement();
        nextAttackTime = Time.time + ScaledDuration(pattern == Pattern.Melee ? meleeCooldown : attackCooldown);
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

        if (!movement.BeginLunge(direction, lungeSpeed * lungeDuration, duration))
        {
            movement.CancelAttackMovement();
            yield break;
        }
        float endTime = Time.time + duration;
        while (Time.time < endTime && CanContinue() && movement.State == SlabMihailMovement.MovementState.Lunge)
        {
            if (Vector2.Distance(movement.TargetCenter, movement.BodyCenter) <= lungeStoppingDistance) break;
            Vector2 toward = DirectionTo(target);
            movement.SteerLunge(toward, lungeSteeringDegrees);
            if (visual) visual.Face(toward);
            yield return new WaitForFixedUpdate();
        }
        if (!CanContinue()) yield break;
        movement.CancelAttackMovement();
        yield return BasicStrike(target, false, ScaledDuration(lungeStrikeWindup), lungeStrikeDamage);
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
        if (visual) visual.BeginUltimate(windup, recovery);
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
        bool landingSwingPlayed = false;
        while (movement.IsAirborne && CanContinue())
        {
            float remaining = jumpDuration * (1 - movement.AirborneProgress);
            if (!landingSwingPlayed && remaining <= .18f)
            { landingSwingPlayed = true; GetComponent<SlabMihailAudio>()?.Swing(remaining); }
            yield return null;
        }
        ClearTarget();
        if (CanContinue() && movement.IsSlamRecovering)
        {
            GetComponent<SlabMihailAudio>()?.Land(landingPoint);
            DamagePlayersInCircle(landingPoint, slamRadius, slamDamage,
                new HashSet<PlayerHealthFunctionality>(), true);
            while (movement.IsSlamRecovering) yield return new WaitForFixedUpdate();
        }
        if (visual) visual.EndUltimate();
    }

    private IEnumerator SludgeAttack()
    {
        if (!sludgePrefab) yield break;
        yield return BasicStrike(movement.Target, true, ScaledDuration(sludgeWindup), meleeDamage);
    }

    private IEnumerator BasicStrike(Transform target, bool ranged, float windup, int damage)
    {
        Vector2 direction = DirectionTo(target);
        if (!CanContinue() || direction.sqrMagnitude < .0001f || !movement.BeginBasicAttack()) yield break;
        Vector2 committedAim = SlabMihailMovement.GetColliderCenter(target);
        yield return FaceBeforeStrike(direction);
        if (!CanContinue()) yield break;
        float active = ScaledDuration(meleeContactDuration), recovery = ScaledDuration(meleeRecovery);
        if (visual) visual.BeginBasicAttack(windup, active, recovery);
        GetComponent<SlabMihailAudio>()?.Swing(windup);
        float until = Time.time + windup;
        while (Time.time < until && CanContinue()) yield return null;
        if (!CanContinue()) yield break;
        Vector2 hammer = visual ? visual.ShowImpactAndGetHammerPoint(direction, sludgeSpawnDistance)
            : movement.BodyCenter + direction * sludgeSpawnDistance;
        var damaged = new HashSet<PlayerHealthFunctionality>();
        GetComponent<SlabMihailAudio>()?.Contact(hammer);
        if (ranged && ClearPath(movement.BodyCenter, hammer))
        {
            Vector2 flight = (committedAim-hammer).sqrMagnitude > .0001f ? (committedAim-hammer).normalized : direction;
            var sludge = Instantiate(sludgePrefab, hammer + flight * sludgeHammerClearance, Quaternion.identity);
            var projectile = sludge.GetComponent<SlabMihailConcreteSludge>();
            if (projectile) projectile.Initialize(flight, sludgeSpeed, sludgeDamage, transform, sludgeSizeMultiplier);
            else Destroy(sludge);
        }
        until = Time.time + active;
        do
        {
            DamageMelee(direction, damage, damaged);
            yield return null;
        } while (Time.time < until && CanContinue());
        until = Time.time + recovery;
        while (Time.time < until && CanContinue()) yield return null;
        if (visual) visual.EndBasicAttack();
    }

    private void DamageMelee(Vector2 direction, int damage, HashSet<PlayerHealthFunctionality> damaged)
    {
        Vector2 origin = movement.BodyCenter;
        foreach (var hit in Physics2D.OverlapCircleAll(origin, meleeRange))
        {
            var player = hit.GetComponentInParent<PlayerHealthFunctionality>();
            if (!player || player.CurrentHealth <= 0 || damaged.Contains(player)) continue;
            Vector2 point = SlabMihailMovement.GetColliderCenter(player.transform), offset = point-origin;
            if (offset.magnitude > meleeRange || (offset.sqrMagnitude > .0001f && Vector2.Angle(direction,offset) > meleeArcDegrees*.5f)
                || !ClearPath(origin,point)) continue;
            damaged.Add(player); player.TakeDamage(damage);
        }
    }

    private bool ClearPath(Vector2 from, Vector2 to)
    {
        foreach (var hit in Physics2D.LinecastAll(from,to,obstructionLayers))
        {
            var collider=hit.collider;
            if (!collider || collider.isTrigger || collider.transform.IsChildOf(transform)
                || collider.GetComponentInParent<PlayerHealthFunctionality>() || collider.GetComponentInParent<EnemyAudio>()) continue;
            return false;
        }
        return true;
    }

    private bool CanContinue() => movement && movement.IsEngaged && !movement.IsDead &&
        movement.State != SlabMihailMovement.MovementState.Stunned;

    private void PlayUltimateVoice()
    {
        if(!ultimateVoice || ultimateVoice.isPlaying || ultimateClips==null || ultimateClips.Length==0)return;
        int selected=Random.Range(0,ultimateClips.Length);
        if(ultimateClips.Length>1 && selected==lastUltimateClip)selected=(selected+1+Random.Range(0,ultimateClips.Length-1))%ultimateClips.Length;
        var clip=ultimateClips[selected];if(!clip)return;
        lastUltimateClip=selected;ultimateVoice.clip=clip;ultimateVoice.volume=ultimateVolume;ultimateVoice.Play();
        HorsingAround.Networking.NetworkManager.Instance?.NotifySound(this, clip, GameAudioBus.Boss, transform.position,
            ultimateVolume, Mathf.Min(5, clip.length), 0, 1);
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
            if(!CanContinue() || !target){ClearTarget();yield break;}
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
        CancelAttack();
    }

    private void CancelAttack()
    {
        if (attackRoutine != null) StopCoroutine(attackRoutine);
        attackRoutine = null;
        nearbyTime = 0;
        GetComponent<SlabMihailAudio>()?.CancelSwing();
        if (visual) visual.EndBasicAttack();
        ClearTarget();
        if (visual) visual.EndUltimate();
        if(ultimateVoice)ultimateVoice.Stop();
        if (movement && !movement.IsDead && movement.State != SlabMihailMovement.MovementState.Stunned) movement.CancelAttackMovement();
        nextAttackTime = Time.time + ScaledDuration(attackCooldown);
    }
}
