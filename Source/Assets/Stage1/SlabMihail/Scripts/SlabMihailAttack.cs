using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SlabMihailAttack : MonoBehaviour
{
    private enum Pattern { None = -1, Lunge, Slam, Sludge, Melee }

    [Header("General pacing")]
    [SerializeField, Min(.1f)] private float firstAttackDelay = 1.5f;
    [SerializeField, Min(.1f)] private float attackCooldown = 1.55f;
    [SerializeField] private bool chooseRandomPattern = true;
    [Tooltip("Base chances: lunge, jump ultimate, concrete ball. Distance, retreat and ultimate cooldown filter these choices.")]
    [SerializeField] private Vector3 patternWeights = new Vector3(1, .6f, 2.4f);
    [SerializeField, Min(.1f)] private float attackRange = 18;
    [Header("Distance-based pressure")]
    [SerializeField, Min(.1f)] private float lungeMinimumRange = 4.8f;
    [SerializeField, Min(.1f)] private float lungeMaximumRange = 9.5f;
    [SerializeField, Min(1)] private float lungeRangeWeight = 4;
    [SerializeField, Min(0)] private float retreatSpeedThreshold = .7f;
    [SerializeField, Min(0)] private float retreatConfirmationTime = .2f;
    [SerializeField, Min(1)] private float retreatSludgeWeight = 2.4f;
    [SerializeField, Min(.1f)] private float ultimateMinimumRange = 5;
    [SerializeField, Min(.1f)] private float ultimateCooldown = 12;
    [SerializeField, Min(1)] private float retreatUltimateWeight = 1.75f;
    [Header("Ranged anticipation")]
    [SerializeField, Range(0, 1)] private float sludgeLeadStrength = .65f;
    [SerializeField, Min(0)] private float sludgeMaximumLeadDistance = 3;
    [Header("Basic hammer strike")]
    [Tooltip("Committed close-strike warning in seconds. Enrage accelerates recovery/cooldown, never this escape window.")]
    [SerializeField, Min(.05f)] private float meleeWindup = .75f;
    [SerializeField, Min(.02f)] private float meleeContactDuration = .18f;
    [SerializeField, Min(.05f)] private float meleeRecovery = .32f;
    [SerializeField, Min(0)] private int meleeDamage = 35;
    [Tooltip("Close hammer strikes deal at least this fraction of the victim's maximum health; also applies to the lunge finisher. Health items cannot replace dodging.")]
    [SerializeField, Range(0, 1)] private float meleeMaxHealthFraction = .3f;
    [SerializeField, Min(.1f)] private float meleeRange = 3.32f;
    [SerializeField, Range(30, 180)] private float meleeArcDegrees = 140;
    [SerializeField, Min(.1f)] private float meleeCooldown = 1;
    [SerializeField, Min(.1f)] private float closeAttackRange = 3.25f;
    [SerializeField, Min(.05f)] private float closePlayerGrace = .24f;
    [SerializeField, Min(0), Tooltip("Brief recovery protection after a non-melee attack; close pressure has its own cooldown.")]
    private float closeFollowupDelay = .25f;
    [SerializeField] private LayerMask obstructionLayers = ~0;

    [Header("Jump ultimate voice") ]
    [SerializeField] private AudioClip[] ultimateClips;
    [SerializeField, Range(0,1)] private float ultimateVolume = .14f;
    [Tooltip("Minimum voiced targeting time before takeoff, including when enraged. The landing impact remains separate.")]
    [SerializeField, Min(.05f)] private float ultimateVoiceLeadTime = 1.2f;

    [Header("Jump ultimate ground targeting") ]
    [SerializeField] private Sprite targetingSprite;
    [SerializeField] private int targetingSortingOrder = 3;
    [SerializeField, Range(.1f,1)] private float targetLockFraction = .75f;

    [Header("Lunge")]
    [SerializeField, Min(.05f)] private float lungeWindup = .45f;
    [SerializeField, Min(.1f)] private float lungeSpeed = 8.5f;
    [Tooltip("Maximum sprint time at lungeSpeed; not compressed by enrage into a faster sprint.")]
    [SerializeField, Min(.05f)] private float lungeDuration = .85f;
    [SerializeField, Range(0, 360)] private float lungeSteeringDegrees = 110;
    [SerializeField, Min(.1f)] private float lungeStoppingDistance = 2.1f;
    [Tooltip("Committed finisher warning after stopping. Remains readable while enraged.")]
    [SerializeField, Min(.05f)] private float lungeStrikeWindup = .34f;
    [SerializeField, Min(0)] private int lungeStrikeDamage = 20;

    [Header("Jump slam")]
    [SerializeField, Min(.05f)] private float slamWindup = .9f;
    [SerializeField, Min(.1f)] private float slamRadius = 2.1f;
    [SerializeField, Min(.05f)] private float slamJumpDuration = .7f;
    [SerializeField, Min(.05f)] private float slamRecovery = .65f;
    [SerializeField, Min(0)] private int slamDamage = 100;
    [Tooltip("Lead a steadily fleeing player, then keep the existing ground-marker lock so changing direction remains a fair dodge.")]
    [SerializeField, Range(0, 1)] private float slamLeadStrength = .65f;
    [SerializeField, Min(0)] private float slamMaximumLeadDistance = 3;

    [Header("Concrete sludge")]
    [SerializeField] private GameObject sludgePrefab;
    [SerializeField, Min(.05f)] private float sludgeWindup = .5f;
    [SerializeField, Min(.1f)] private float sludgeSpeed = 13.8f;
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
    private float nextMeleeTime, nextUltimateTime, retreatTime;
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
        // Warm the voice lines before an attack so decoding cannot move their
        // audible start from the targeting phase to the actual strike.
        if (ultimateClips != null)
            foreach (var clip in ultimateClips) if (clip) clip.LoadAudioData();
        if (!sludgePrefab) Debug.LogWarning("SlabMihailAttack has no concrete sludge prefab assigned.", this);
    }

    private void Start()
    {
        nextMeleeTime = nextAttackTime = Time.time + ScaledDuration(firstAttackDelay);
        nextUltimateTime = Time.time + ultimateCooldown * .5f;
    }

    private void Update()
    {
        if (attackRoutine != null && !CanContinue()) { CancelAttack(); return; }
        if (movement.Target != nearbyTarget) { nearbyTarget = movement.Target; nearbyTime = retreatTime = 0; }
        float distance = movement.Target ? Vector2.Distance(movement.TargetCenter, movement.BodyCenter) : float.PositiveInfinity;
        if (movement.IsEngaged && movement.Target && Vector2.Dot(TargetVelocity(movement.Target), DirectionTo(movement.Target)) > retreatSpeedThreshold)
            retreatTime += Time.deltaTime;
        else retreatTime = 0;
        if (movement.IsEngaged && attackRoutine == null && !movement.IsBusy && distance <= closeAttackRange)
            nearbyTime += Time.deltaTime;
        else nearbyTime = 0;
        if (attackRoutine != null || movement.IsDead || movement.IsBusy
            || !movement.IsEngaged || !movement.Target
            || distance > attackRange) return;

        // Staying in melee range is dangerous even during the separate ranged
        // cooldown, while active attacks/telegraphs always finish normally.
        if (distance <= closeAttackRange)
        {
            if (nearbyTime < closePlayerGrace || Time.time < nextMeleeTime) return;
        }
        else if (Time.time < nextAttackTime || !ClearPath(movement.BodyCenter, movement.TargetCenter)) return;
        Pattern pattern = distance <= closeAttackRange ? Pattern.Melee : ChoosePattern();
        if (pattern == Pattern.None) return;
        HorsingAround.Networking.NetworkManager.Instance?.NotifyAttack(this, movement.TargetCenter - movement.BodyCenter);
        nearbyTime = 0;
        attackRoutine = StartCoroutine(PerformAttack(pattern));
    }

    private Pattern ChoosePattern()
    {
        float distance = Vector2.Distance(movement.TargetCenter, movement.BodyCenter);
        bool retreating = retreatTime > 0 && retreatTime >= retreatConfirmationTime;
        Vector3 weights = ContextWeights(distance, retreating, Time.time);
        float total = 0;
        for (int i = 0; i < 3; i++) if (i != previousPattern || patternRepeats < 2) total += weights[i];
        bool allowRepeat = total <= 0;
        if (allowRepeat) total = weights.x + weights.y + weights.z;
        int selected = (int)Pattern.None;
        float roll = Random.value * total;
        for (int i = 0; i < 3 && total > 0; i++)
        {
            int candidate = chooseRandomPattern ? i : (previousPattern + 1 + i) % 3;
            if (weights[candidate] <= 0 || (!allowRepeat && candidate == previousPattern && patternRepeats >= 2)) continue;
            if (!chooseRandomPattern) { selected = candidate; break; }
            roll -= weights[candidate];
            if (roll < 0) { selected = candidate; break; }
        }
        patternRepeats = selected == previousPattern ? patternRepeats + 1 : 1;
        previousPattern = selected;
        return (Pattern)selected;
    }

    private Vector3 ContextWeights(float distance, bool retreating, float now)
    {
        bool canLunge = distance >= lungeMinimumRange && distance <= Mathf.Max(lungeMinimumRange, lungeMaximumRange);
        bool canSlam = distance >= ultimateMinimumRange && now >= nextUltimateTime;
        return new Vector3(canLunge ? Mathf.Max(0, patternWeights.x) * lungeRangeWeight : 0,
            canSlam ? Mathf.Max(0, patternWeights.y) * (retreating ? retreatUltimateWeight : 1) : 0,
            sludgePrefab ? Mathf.Max(0, patternWeights.z) * (retreating ? retreatSludgeWeight : 1) : 0);
    }

    private static Vector2 TargetVelocity(Transform target)
    {
        if (!target) return Vector2.zero;
        var entity = target.GetComponent<HorsingAround.Networking.NetworkEntity>();
        if (entity && !entity.IsOwner && entity.State != null)
            return new Vector2(entity.State.Pose.VelocityX, entity.State.Pose.VelocityY);
        return target.TryGetComponent<Rigidbody2D>(out var body) ? body.linearVelocity : Vector2.zero;
    }

    private IEnumerator PerformAttack(Pattern pattern)
    {
        // Establish the coroutine handle before a cancelled/invalid action can
        // complete synchronously and leave the attack permanently marked busy.
        yield return null;
        switch (pattern)
        {
            case Pattern.Lunge: yield return LungeAttack(); break;
            case Pattern.Slam: yield return SlamAttack(); break;
            case Pattern.Sludge: yield return SludgeAttack(); break;
            case Pattern.Melee: yield return BasicStrike(movement.Target, false, meleeWindup, meleeDamage); break;
        }

        if (visual) visual.EndBasicAttack();
        if (!movement.IsDead && movement.State != SlabMihailMovement.MovementState.Stunned) movement.CancelAttackMovement();
        nextAttackTime = Time.time + ScaledDuration(pattern == Pattern.Melee ? meleeCooldown : attackCooldown);
        nextMeleeTime = Time.time + ScaledDuration(pattern == Pattern.Melee ? meleeCooldown : closeFollowupDelay);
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
        float duration = lungeDuration;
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
        yield return BasicStrike(target, false, lungeStrikeWindup, lungeStrikeDamage);
    }

    private IEnumerator SlamAttack()
    {
        Transform target = movement.Target;
        if (!target) yield break;
        nextUltimateTime = Time.time + ultimateCooldown;
        Vector2 landingPoint = target.position;

        movement.BeginSlamWindup();
        PlayUltimateVoice();
        float windup = Mathf.Max(ScaledDuration(slamWindup), ultimateVoiceLeadTime);
        float jumpDuration = ScaledDuration(slamJumpDuration);
        float recovery = ScaledDuration(slamRecovery);
        if (visual) visual.BeginUltimate(windup, recovery);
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
        if (!target || !CanContinue()) yield break;
        Vector2 committedAim = SlabMihailMovement.GetColliderCenter(target);
        if (ranged)
        {
            float travelTime = Vector2.Distance(committedAim, movement.BodyCenter) / Mathf.Max(.1f, sludgeSpeed);
            committedAim += Vector2.ClampMagnitude(TargetVelocity(target) * (travelTime + windup) * sludgeLeadStrength, sludgeMaximumLeadDistance);
        }
        Vector2 direction = (committedAim - movement.BodyCenter).normalized;
        if (!CanContinue() || direction.sqrMagnitude < .0001f || !movement.BeginBasicAttack()) yield break;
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
            damaged.Add(player);
            player.TakeBossDamage(Mathf.Max(damage, Mathf.CeilToInt(player.MaxHealth * meleeMaxHealthFraction)), health);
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
                aimedPoint=safeLanding?movement.FindSafeLanding(PredictSlamTarget(target,duration-elapsed+hold)):(Vector2)target.position;
                if(activeTarget)activeTarget.SetCenter(aimedPoint);
                GetComponent<SlabMihailAnimator>()?.Face(aimedPoint-movement.GroundPosition);
            }
            yield return null;
        }
        if(hold<=0)ClearTarget();
    }

    private Vector2 PredictSlamTarget(Transform target, float secondsToImpact)
    {
        return (Vector2)target.position + Vector2.ClampMagnitude(TargetVelocity(target)
            * Mathf.Max(0, secondsToImpact) * slamLeadStrength, slamMaximumLeadDistance);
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

    private void DamagePlayersInCircle(Vector2 center, float radius, int damage,
        HashSet<PlayerHealthFunctionality> damaged, bool groundSlam = false)
    {
        var hits = Physics2D.OverlapCircleAll(center, radius);
        foreach (var hit in hits)
        {
            var player = hit.GetComponentInParent<PlayerHealthFunctionality>();
            if (!player || player.CurrentHealth <= 0) continue;
            // The marked ground area hits the player's feet, not a head extending into it.
            if (groundSlam && ((Vector2)player.transform.position - center).sqrMagnitude > radius * radius) continue;
            if (damaged.Add(player)) player.TakeBossDamage(damage, health, groundSlam);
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
