using System;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>Heavy, deliberate movement for Slab Mihail.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D), typeof(CapsuleCollider2D), typeof(MovementSlowdown))]
public sealed class SlabMihailMovement : MonoBehaviour
{
    public enum MovementState { Chasing, Lunge, SlamWindup, Airborne, SlamRecovery, Stunned, Dead, ReturningHome, Attacking, Idling }

    [Header("Heavy chase")]
    [SerializeField, Min(0)] private float moveSpeed = 1.25f;
    [SerializeField, Min(0)] private float acceleration = 3f;
    [SerializeField, Min(0)] private float deceleration = 4.5f;
    [SerializeField, Min(0)] private float stoppingDistance = 1.7f;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .3f;
    [SerializeField] private bool autoFindPlayers = true;
    [SerializeField] private Transform target;
    [SerializeField, Min(0)] private float detectionRange = 14;
    [Header("Home and disengagement")]
    [SerializeField] private bool returnHomeWhenIdle = true;
    [Tooltip("Distance from Mihail, not his home. The player must stay beyond this range to escape.")]
    [SerializeField, Min(0)] private float loseTargetRange = 26;
    [SerializeField, Min(0)] private float loseTargetGraceDuration = 3;
    [Tooltip("Resting-area information only; never limits pursuit, lunges or jumps.")]
    [FormerlySerializedAs("homeLeashRange"), SerializeField, Min(0)] private float homeAreaRadius = 12;
    [SerializeField, Min(0)] private float damageAggroDuration = 5;
    [SerializeField, Min(.01f)] private float returnSpeed = 1.5f;
    [SerializeField, Min(.01f)] private float homeStoppingDistance = .12f;
    [Header("Quiet movement around home")]
    [SerializeField] private bool idleWander = true;
    [SerializeField, Min(.1f)] private float idleRadius = 2.3f;
    [SerializeField, Min(.01f)] private float idleSpeed = .55f;
    [SerializeField] private Vector2 idlePauseDuration = new Vector2(1.1f,2.5f);
    [SerializeField] private Vector2 idleStepDistance = new Vector2(.9f,2);
    [Header("Ground footprint")]
    [SerializeField] private Vector2 groundBodySize = new Vector2(1.9f,.65f);
    [SerializeField] private Vector2 groundBodyOffset = new Vector2(0,-.7f);
    [Header("Solid ground navigation")]
    [SerializeField] private LayerMask obstacleLayers = ~0;
    [SerializeField, Min(.01f)] private float collisionSkin = .035f;

    [Header("Attack movement defaults")]
    [SerializeField, Min(.05f)] private float defaultLungeDistance = 2.25f;
    [SerializeField, Min(.05f)] private float defaultLungeDuration = .45f;
    [SerializeField, Min(.05f)] private float defaultSlamJumpDuration = .7f;
    [SerializeField, Min(0)] private float defaultSlamRecoveryDuration = .65f;

    [Header("Physical body")]
    [SerializeField] private Vector2 bodySize = new Vector2(1.2f, 1.6f);
    [SerializeField] private Vector2 bodyOffset = new Vector2(0, -.025f);
    [SerializeField] private PhysicsMaterial2D bodyMaterial;
    [Header("Hit reaction")]
    [SerializeField, Min(0)] private float knockbackDuration = .12f;
    [SerializeField, Min(0)] private float knockbackSpeed = 2;

    public Transform Target => target;
    public MovementState State { get; private set; } = MovementState.Chasing;
    public bool IsMoving { get; private set; }
    public bool IsBusy => (State != MovementState.Chasing && State != MovementState.Idling) || knockbackTimer > 0;
    public bool IsAirborne => State == MovementState.Airborne;
    public bool IsSlamRecovering => State == MovementState.SlamRecovery;
    public bool IsDead => State == MovementState.Dead;
    public bool IsReturningHome => State == MovementState.ReturningHome;
    public bool IsIdling => State == MovementState.Idling;
    public Vector2 HomePosition => homePosition;
    public float HomeRadius => homeAreaRadius;
    public bool IsEngaged
    {
        get
        {
            var entity = GetComponent<HorsingAround.Networking.NetworkEntity>();
            return entity && !entity.IsOwner ? entity.State.Engaged : target && !IsDead && !IsReturningHome && !returnRequested;
        }
    }
    public Vector2 GroundPosition => bodyCollider ? (Vector2)bodyCollider.bounds.center : body.position;
    public Vector2 Velocity => body ? body.linearVelocity : Vector2.zero;
    public float AirborneProgress => IsAirborne ? Mathf.Clamp01(actionTimer / Mathf.Max(.01f, actionDuration)) : 0;
    public Vector2 BodyCenter => hurtCollider ? hurtCollider.bounds.center : body.position;
    public Vector2 TargetCenter => target ? GetColliderCenter(target) : BodyCenter;
    public event Action SlamLanded;

    private Rigidbody2D body;
    private CapsuleCollider2D bodyCollider;
    private CapsuleCollider2D hurtCollider;
    private readonly Collider2D[] landingOverlaps = new Collider2D[64];
    private float nextTargetRefresh;
    private float actionTimer;
    private float actionDuration;
    private float actionRecoveryDuration;
    private float actionDistance;
    private Vector2 actionDirection;
    private Vector2 slamStartPosition;
    private Vector2 slamLandingPosition;
    private MovementSlowdown slowdown;
    private Bounds arenaBounds;
    private bool hasArenaBounds;
    private float knockbackTimer;
    private Vector2 knockbackDirection;
    private Vector2 homePosition;
    private EnemyNavigationAgent navigation;
    private System.Random idleRandom;
    private Vector2 idleDestination;
    private float idleWaitUntil, idleMoveDeadline;
    private bool hasIdleDestination;
    private bool returnRequested;
    private float damageAggroUntil;
    private float outOfRangeSince = -1;
    private ContactFilter2D navigationFilter;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        hurtCollider = GetComponent<CapsuleCollider2D>();
        slowdown = GetComponent<MovementSlowdown>();
        ConfigureBody();
        var ground = transform.Find("Ground body");
        if (!ground) { ground = new GameObject("Ground body").transform; ground.SetParent(transform,false); }
        ground.gameObject.layer=gameObject.layer;
        bodyCollider=ground.GetComponent<CapsuleCollider2D>();
        if(!bodyCollider)bodyCollider=ground.gameObject.AddComponent<CapsuleCollider2D>();
        bodyCollider.direction=CapsuleDirection2D.Horizontal;bodyCollider.size=groundBodySize;bodyCollider.offset=groundBodyOffset;
        bodyCollider.isTrigger=false;bodyCollider.sharedMaterial=bodyMaterial;
        navigation=GetComponent<EnemyNavigationAgent>() ?? gameObject.AddComponent<EnemyNavigationAgent>();
        navigation.Initialize(body,bodyCollider);navigation.SetObstacleLayers(obstacleLayers);
        idleRandom=new System.Random(GetEntityId().GetHashCode());
        homePosition=body.position;
        navigationFilter=new ContactFilter2D{useTriggers=false};navigationFilter.SetLayerMask(obstacleLayers);
    }

    private void OnValidate() => ConfigureBody();

    private void ConfigureBody()
    {
        var capsule = GetComponent<CapsuleCollider2D>();
        if (capsule)
        {
            capsule.direction = CapsuleDirection2D.Vertical;
            capsule.size = new Vector2(Mathf.Max(.05f, bodySize.x), Mathf.Max(.05f, bodySize.y));
            capsule.offset = bodyOffset;
            capsule.isTrigger = true;
            capsule.sharedMaterial = bodyMaterial;
        }

        var rigidbody = GetComponent<Rigidbody2D>();
        if (!rigidbody) return;
        // Mihail is moved by this script and must not be displaced by player physics.
        rigidbody.bodyType = RigidbodyType2D.Kinematic;
        rigidbody.gravityScale = 0;
        rigidbody.constraints = RigidbodyConstraints2D.FreezeRotation;
        rigidbody.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rigidbody.interpolation = RigidbodyInterpolation2D.Interpolate;
    }

    private void Update()
    {
        if (IsDead || !autoFindPlayers || Time.time < nextTargetRefresh) return;
        nextTargetRefresh = Time.time + targetRefreshInterval;

        // Keep a living opponent until they genuinely outrun the boss. Crossing
        // the original boss-room boundary must never cancel an active fight.
        if (IsLivingPlayer(target))
        {
            float range = Mathf.Max(detectionRange, loseTargetRange);
            bool inRange = (GetColliderCenter(target) - BodyCenter).sqrMagnitude <= range * range;
            if (inRange || Time.time < damageAggroUntil)
            {
                outOfRangeSince = -1;
                return;
            }
            if (outOfRangeSince < 0) outOfRangeSince = Time.time;
            if (Time.time - outOfRangeSince < loseTargetGraceDuration) return;
        }

        Transform nearest = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            if (!IsLivingPlayer(player.transform)) continue;
            float distance = (GetColliderCenter(player.transform) - BodyCenter).sqrMagnitude;
            if (distance >= nearestDistance) continue;
            if (distance > detectionRange * detectionRange) continue;
            nearestDistance=distance;nearest=player.transform;
        }
        if (nearest) Engage(nearest);
        else if (target) RequestReturnHome();
    }

    private static bool IsLivingPlayer(Transform player)
    {
        if (!player || !player.gameObject.activeInHierarchy) return false;
        var health = player.GetComponent<PlayerHealthFunctionality>();
        return !health || health.CurrentHealth > 0;
    }

    private void FixedUpdate()
    {
        if (IsDead) { StopBody(); return; }
        if (knockbackTimer > 0 && State == MovementState.Chasing)
        {
            body.linearVelocity = ClipStaticVelocity(knockbackDirection * knockbackSpeed);
            knockbackTimer = Mathf.Max(0, knockbackTimer - Time.fixedDeltaTime);
            IsMoving = false;
            return;
        }
        switch (State)
        {
            case MovementState.Lunge: UpdateLunge(); break;
            case MovementState.Airborne: UpdateSlamJump(); break;
            case MovementState.SlamWindup:
            case MovementState.Attacking:
            case MovementState.Stunned: StopBody(); break;
            case MovementState.SlamRecovery: UpdateSlamRecovery(); break;
            case MovementState.ReturningHome: UpdateReturnHome(); break;
            case MovementState.Idling: UpdateIdle(); break;
            default: UpdateChase(); break;
        }
    }

    private void UpdateChase()
    {
        if(returnRequested || !target || !target.gameObject.activeInHierarchy)
        {
            if(returnHomeWhenIdle && Vector2.Distance(body.position,homePosition)>homeStoppingDistance){RequestReturnHome();UpdateReturnHome();}
            else if(idleWander){State=MovementState.Idling;UpdateIdle();}
            else StopBody();
            return;
        }
        Vector2 offset = TargetCenter - BodyCenter;
        if (offset.sqrMagnitude <= stoppingDistance * stoppingDistance && navigation.CanSee(TargetCenter))
        {
            body.linearVelocity = Vector2.MoveTowards(body.linearVelocity, Vector2.zero,
                deceleration * Time.fixedDeltaTime);
            IsMoving = body.linearVelocity.sqrMagnitude > .0025f;
            return;
        }
        Travel(offset,moveSpeed);
        IsMoving = body.linearVelocity.sqrMagnitude > .0025f;
    }

    public void SetHomePosition(Vector2 position,bool snapToHome=false)
    {
        homePosition=ClampToArena(position);returnRequested=false;target=null;damageAggroUntil=0;outOfRangeSince=-1;
        hasIdleDestination=false;idleWaitUntil=Time.time+.5f;
        if(IsIdling || IsReturningHome)State=MovementState.Chasing;
        if(navigation)navigation.ResetRoute();
        if(snapToHome){body.position=homePosition;transform.position=new Vector3(homePosition.x,homePosition.y,transform.position.z);StopBody();}
    }

    private void Engage(Transform player)
    {
        target=player;returnRequested=false;outOfRangeSince=-1;
        hasIdleDestination=false;
        if(IsReturningHome || IsIdling){State=MovementState.Chasing;navigation.ResetRoute();StopBody();}
    }

    public void NotifyDamaged(Vector2 hitOrigin)
    {
        if(IsDead)return;
        Transform attacker=null;float nearest=float.PositiveInfinity;
        foreach(var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            var health=player.GetComponent<PlayerHealthFunctionality>();
            if(health && health.CurrentHealth<=0)continue;
            float distance=((Vector2)player.transform.position-hitOrigin).sqrMagnitude;
            if(distance<nearest){nearest=distance;attacker=player.transform;}
        }
        if(attacker){Engage(attacker);damageAggroUntil=Time.time+damageAggroDuration;nextTargetRefresh=Time.time+targetRefreshInterval;}
    }

    public Vector2 FindSafeLanding(Vector2 requested)
    {
        Vector2 desired=ClampToArena(requested);
        if(IsGroundClear(desired))return desired;
        // Prefer a nearby clear landing on the approach side, without teleporting through a prop.
        for(float t=.95f;t>=0;t-=.05f)
        {
            Vector2 point=Vector2.Lerp(body.position,desired,t);
            if(IsGroundClear(point))return point;
        }
        return body.position;
    }

    private bool IsGroundClear(Vector2 position)
    {
        Vector2 scale=transform.lossyScale;
        Vector2 center=position+Vector2.Scale(groundBodyOffset,scale);
        Vector2 size=Vector2.Scale(groundBodySize,new Vector2(Mathf.Abs(scale.x),Mathf.Abs(scale.y)))+Vector2.one*collisionSkin*2;
        int count=Physics2D.OverlapCapsule(center,size,CapsuleDirection2D.Horizontal,transform.eulerAngles.z,navigationFilter,landingOverlaps);
        for(int i=0;i<count;i++)
        {
            var hit=landingOverlaps[i];if(!hit || hit.attachedRigidbody==body)continue;
            if(!hit.attachedRigidbody || hit.attachedRigidbody.bodyType==RigidbodyType2D.Static)return false;
        }
        return true;
    }

    private void RequestReturnHome()
    {
        if(IsDead)return;
        target=null;returnRequested=returnHomeWhenIdle;outOfRangeSince=-1;
        if(State==MovementState.Chasing || IsReturningHome || IsIdling)
        {State=returnRequested?MovementState.ReturningHome:MovementState.Chasing;StopBody();}
    }

    private void UpdateReturnHome()
    {
        if(State!=MovementState.ReturningHome)return;
        Vector2 offset=homePosition-body.position;
        if(offset.magnitude<=homeStoppingDistance)
        {
            body.position=homePosition;StopBody();returnRequested=false;State=MovementState.Chasing;
            hasIdleDestination=false;idleWaitUntil=Time.time+NextIdle(idlePauseDuration);
            nextTargetRefresh=Time.time;return;
        }
        Travel(offset,Mathf.Min(returnSpeed,offset.magnitude/Time.fixedDeltaTime));
    }

    private void Travel(Vector2 offset,float speed)
    {
        navigation.SetObstacleLayers(obstacleLayers);
        Vector2 desired=navigation.VelocityTo(navigation.Center+offset,speed*slowdown.SpeedMultiplier);
        if(navigation.IsWaitingForDirection){StopBody();return;}
        Vector2 velocity=Vector2.MoveTowards(body.linearVelocity,desired,acceleration*Time.fixedDeltaTime);
        body.linearVelocity=ClipStaticVelocity(velocity);
        IsMoving=body.linearVelocity.sqrMagnitude>.0025f;
    }

    private float NextIdle(Vector2 range) => Mathf.Lerp(Mathf.Max(.1f,range.x),Mathf.Max(range.x,range.y),(float)idleRandom.NextDouble());
    private void UpdateIdle()
    {
        if(target){State=MovementState.Chasing;UpdateChase();return;}
        if(!idleWander){StopBody();return;}
        if(Time.time<idleWaitUntil){StopBody();return;}
        if(!hasIdleDestination)
        {
            for(int i=0;i<16;i++)
            {
                float angle=(float)idleRandom.NextDouble()*Mathf.PI*2;
                Vector2 candidate=body.position+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*NextIdle(idleStepDistance);
                candidate=homePosition+Vector2.ClampMagnitude(candidate-homePosition,idleRadius);
                candidate=ClampToArena(candidate);
                if(Vector2.Distance(candidate,body.position)<.5f || !navigation.ClearDestination(candidate) || !navigation.CanTravelDirect(candidate))continue;
                idleDestination=candidate;hasIdleDestination=true;
                idleMoveDeadline=Time.time+Vector2.Distance(candidate,body.position)/Mathf.Max(.01f,idleSpeed)*2+2;
                navigation.ResetRoute();break;
            }
            if(!hasIdleDestination){idleWaitUntil=Time.time+NextIdle(idlePauseDuration);StopBody();return;}
        }
        Vector2 offset=idleDestination-body.position;
        if(offset.magnitude<=homeStoppingDistance || Time.time>=idleMoveDeadline)
        {hasIdleDestination=false;idleWaitUntil=Time.time+NextIdle(idlePauseDuration);StopBody();return;}
        Travel(offset,Mathf.Min(idleSpeed,offset.magnitude/Time.fixedDeltaTime));
    }

    private Vector2 ClipStaticVelocity(Vector2 velocity)
    {
        if(velocity.sqrMagnitude<.000001f)return Vector2.zero;
        navigation.SetObstacleLayers(obstacleLayers);
        Vector2 clipped=navigation.ClipVelocity(velocity);
        if(IsIdling)
        {
            Vector2 proposed=body.position+clipped*Time.fixedDeltaTime;
            if((proposed-homePosition).sqrMagnitude>idleRadius*idleRadius)
                clipped=navigation.ClipVelocity((homePosition+Vector2.ClampMagnitude(proposed-homePosition,idleRadius)-body.position)/Time.fixedDeltaTime);
        }
        Vector2 next=body.position+clipped*Time.fixedDeltaTime;
        Vector2 clamped=ClampToArena(next);
        // Preserve small velocities without subtracting nearly equal, large
        // world positions. Only an actual arena-boundary clamp needs that delta.
        return clamped.Equals(next)?clipped:(clamped-body.position)/Time.fixedDeltaTime;
    }

    private void UpdateLunge()
    {
        actionTimer += Time.fixedDeltaTime;
        body.linearVelocity = ClipStaticVelocity(actionDirection * (actionDistance / Mathf.Max(.01f, actionDuration)));
        IsMoving = true;
        if (actionTimer < actionDuration) return;
        State = MovementState.SlamWindup;
        actionTimer = 0;
        StopBody();
    }

    private void UpdateSlamJump()
    {
        actionTimer += Time.fixedDeltaTime;
        float progress = Mathf.Clamp01(actionTimer / Mathf.Max(.01f, actionDuration));
        Vector2 nextPosition = Vector2.Lerp(slamStartPosition, slamLandingPosition, progress);
        body.MovePosition(nextPosition);
        IsMoving = (nextPosition - body.position).sqrMagnitude > .000001f;
        if (progress < 1) return;
        body.position = slamLandingPosition;
        State = MovementState.SlamRecovery;
        actionTimer = actionRecoveryDuration;
        IsMoving = false;
        SlamLanded?.Invoke();
    }

    private void UpdateSlamRecovery()
    {
        StopBody();
        actionTimer -= Time.fixedDeltaTime;
        if (actionTimer <= 0) State = MovementState.Chasing;
    }

    /// <summary>Starts a committed, straight-line lunge.</summary>
    public bool BeginLunge(Vector2 direction, float distance = -1, float duration = -1)
    {
        if (IsDead || (IsBusy && State != MovementState.SlamWindup)
            || direction.sqrMagnitude < .0001f) return false;
        actionDirection = direction.normalized;
        actionDistance = distance > 0 ? distance : defaultLungeDistance;
        actionDuration = duration > 0 ? duration : defaultLungeDuration;
        actionTimer = 0;
        State = MovementState.Lunge;
        return true;
    }

    public void SteerLunge(Vector2 direction, float degreesPerSecond)
    {
        if (State != MovementState.Lunge || direction.sqrMagnitude < .0001f) return;
        actionDirection = Vector3.RotateTowards(actionDirection, direction.normalized,
            Mathf.Max(0, degreesPerSecond) * Mathf.Deg2Rad * Time.fixedDeltaTime, 0);
    }

    public bool BeginBasicAttack()
    {
        if (IsDead || State == MovementState.Stunned || IsAirborne || IsSlamRecovering || IsReturningHome) return false;
        State = MovementState.Attacking; StopBody(); return true;
    }

    /// <summary>Starts a jump and brings Mihail down at the supplied position.</summary>
    public bool BeginSlam(Vector2 landingPosition, float jumpDuration = -1, float recoveryDuration = -1)
    {
        if (IsDead || (IsBusy && State != MovementState.SlamWindup)) return false;
        slamStartPosition = body.position;
        slamLandingPosition = FindSafeLanding(landingPosition);
        actionDuration = jumpDuration > 0 ? jumpDuration : defaultSlamJumpDuration;
        actionRecoveryDuration = recoveryDuration >= 0 ? recoveryDuration : defaultSlamRecoveryDuration;
        actionTimer = 0;
        State = MovementState.Airborne;
        StopBody();
        return true;
    }

    public void BeginSlamWindup()
    {
        if (!IsDead && !IsBusy) { State = MovementState.SlamWindup; StopBody(); }
    }

    public void SetStunned(bool stunned)
    {
        if (IsDead) return;
        State = stunned ? MovementState.Stunned : MovementState.Chasing;
        if (stunned) StopBody();
    }

    public void CancelAttackMovement()
    {
        if (IsDead) return;
        State = returnRequested ? MovementState.ReturningHome : MovementState.Chasing;
        actionTimer = 0;
        StopBody();
    }

    public void BeginDeath()
    {
        State = MovementState.Dead;
        target = null;
        StopBody();
    }

    public void SetArenaBounds(Bounds bounds) { arenaBounds = bounds; hasArenaBounds = true; }

    public Vector2 ClampToArena(Vector2 position)
    {
        if (!hasArenaBounds) return position;
        Vector2 extent = bodyCollider.bounds.extents;
        Vector2 offset = bodyCollider.bounds.center - transform.position;
        return new Vector2(Mathf.Clamp(position.x, arenaBounds.min.x + extent.x - offset.x,
            arenaBounds.max.x - extent.x - offset.x), Mathf.Clamp(position.y, arenaBounds.min.y + extent.y - offset.y,
            arenaBounds.max.y - extent.y - offset.y));
    }

    public void Knockback(Vector2 direction)
    {
        if (IsBusy || IsDead) return;
        knockbackDirection = direction.sqrMagnitude > .0001f ? direction.normalized : Vector2.up;
        knockbackTimer = knockbackDuration;
    }

    private void StopBody()
    {
        body.linearVelocity = Vector2.zero;
        IsMoving = false;
    }

    public static Vector2 GetColliderCenter(Transform targetTransform)
    {
        var targetCollider = targetTransform.GetComponent<Collider2D>()
            ?? targetTransform.GetComponentInChildren<Collider2D>();
        return targetCollider ? targetCollider.bounds.center : (Vector2)targetTransform.position;
    }

    private void OnDisable() { if (body) StopBody(); }
}
