using System.Collections.Generic;
using UnityEngine;

/// <summary>Basic Stage1 enemies idle around a work station until approached or hurt.</summary>
[DefaultExecutionOrder(-200), DisallowMultipleComponent]
public sealed class Stage1EnemyWorkPost : MonoBehaviour
{
    [System.Serializable]
    public sealed class IdleSettings
    {
        public bool enabled = true;
        [Min(0)] public float wanderRadius = 1.35f;
        [Min(.05f)] public float walkSpeed = .55f;
        public Vector2 stepDistance = new Vector2(.45f, 1.05f);
        public Vector2 pauseDuration = new Vector2(1.8f, 4);
        public Vector2 lookInterval = new Vector2(2, 4.5f);
        public Vector2 glanceDuration = new Vector2(.9f, 1.7f);
        [Range(0, 90)] public float maximumLookAngle = 90;
        [Min(15)] public float turnDegreesPerSecond = 90;
        [Min(.05f)] public float arrivalDistance = .12f;
        [Min(.1f)] public float maximumWalkDuration = 5;
        [Range(1, 24)] public int destinationAttempts = 10;

        internal IdleSettings Copy() => (IdleSettings)MemberwiseClone();
    }

    [Header("Awareness (world units)")]
    [SerializeField, Min(.1f)] private float awarenessRadius = 10;
    [SerializeField, Min(.05f)] private float awarenessInterval = .2f;
    [SerializeField] private bool requireLineOfSight = true;
    [SerializeField] private LayerMask sightObstacles = ~0;
    [Header("Quiet workstation idle (also configurable on Stage1EnemyPlacement)")]
    [SerializeField] private IdleSettings idle = new IdleSettings();

    public bool IsOnDuty { get; private set; }
    public int ItemRoomIndex { get; private set; } = -1;
    public Vector3 StationPosition { get; private set; }
    public Vector3 WorkFocus { get; private set; }
    public bool IsWalking { get; private set; }
    public Vector2 IdleVelocity { get; private set; }
    public Vector2 LookDirection { get; private set; } = Vector2.down;
    public float WalkAnimationSpeed => idle != null ? Mathf.Clamp(idle.walkSpeed / 2, .3f, .65f) : .35f;

    private readonly List<Behaviour> heldBehaviours = new List<Behaviour>(2);
    private IHealthBarSource health;
    private IItemDamageable damageable;
    private Component healthComponent;
    private float lastHealth, nextCheck;
    private bool subscribed;
    private Rigidbody2D body;
    private EnemyNavigationAgent navigation;
    private TrowelManiacMovement trowelMovement;
    private System.Random idleRandom;
    private Vector2 idleDestination, lastPosition, workDirection, desiredLookDirection;
    private float nextWalk, walkDeadline, nextLook;
    private bool walking, glancing;

    internal void ConfigureIdle(IdleSettings settings)
    {
        if (settings != null) idle = settings.Copy();
    }

    internal void Configure(Vector3 focus, int roomIndex, float radius, bool lineOfSight)
    {
        StationPosition = transform.position; WorkFocus = focus; ItemRoomIndex = roomIndex;
        awarenessRadius = Mathf.Max(.1f, radius); requireLineOfSight = lineOfSight;
        foreach (var behaviour in GetComponents<MonoBehaviour>())
        {
            if (behaviour is IHealthBarSource source) { health = source; healthComponent = behaviour; }
            if (behaviour is IItemDamageable target) damageable = target;
            if (behaviour.enabled && (behaviour is TrowelManiacMovement || behaviour is TrowelManiacAttack ||
                behaviour is PourGuyMovement || behaviour is PourGuyAttack ||
                behaviour is NailGunnerMovement || behaviour is NailGunnerAttack)) heldBehaviours.Add(behaviour);
        }
        if (health == null || heldBehaviours.Count == 0) { enabled = false; return; }
        lastHealth = health.HealthRatio; IsOnDuty = true;
        foreach (var behaviour in heldBehaviours) behaviour.enabled = false;
        body = GetComponent<Rigidbody2D>(); navigation = GetComponent<EnemyNavigationAgent>();
        trowelMovement = GetComponent<TrowelManiacMovement>();
        idleRandom = new System.Random(GetEntityId().GetHashCode());
        lastPosition = body ? body.position : (Vector2)transform.position;
        workDirection = (Vector2)(focus-StationPosition);
        workDirection = workDirection.sqrMagnitude > .0001f ? workDirection.normalized : Vector2.down;
        LookDirection = desiredLookDirection = workDirection;
        nextWalk = Time.time + Next(idle.pauseDuration);
        nextLook = Time.time + Next(idle.lookInterval);
        GetComponent<TrowelManiacAnimator>()?.SetWorkPost(this);
        GetComponentInChildren<PourGuyAnimator>()?.SetWorkPost(this);
        GetComponent<NailGunnerAnimator>()?.SetWorkPost(this);
        Subscribe();
        trowelMovement?.Face(LookDirection, true);
        GetComponentInChildren<PourGuyAnimator>()?.Face(LookDirection, true);
        GetComponent<NailGunnerAnimator>()?.Face(LookDirection, true);
    }

    internal void ResumeAfterNetwork()
    {
        var station = StationPosition;
        foreach (var behaviour in GetComponents<MonoBehaviour>())
            if (behaviour is TrowelManiacMovement || behaviour is TrowelManiacAttack ||
                behaviour is PourGuyMovement || behaviour is PourGuyAttack ||
                behaviour is NailGunnerMovement || behaviour is NailGunnerAttack) behaviour.enabled = true;
        heldBehaviours.Clear();
        // A pursuing worker continues pursuing; a worker at its station keeps its idle.
        if (Vector2.Distance(transform.position, station) > idle.wanderRadius + 1) return;
        enabled = true;
        Configure(WorkFocus, ItemRoomIndex, awarenessRadius, requireLineOfSight);
        StationPosition = station;
    }

    private float Next(Vector2 range)
        => Mathf.Lerp(Mathf.Max(.1f, range.x), Mathf.Max(.1f, Mathf.Max(range.x, range.y)), (float)idleRandom.NextDouble());

    private void FixedUpdate()
    {
        if (!IsOnDuty || !body) return;
        Vector2 travelled = body.position-lastPosition;
        lastPosition = body.position;
        IsWalking = false;
        if (idle == null || !idle.enabled || health == null || health.HealthRatio <= 0 || !navigation)
        { StopIdle(); return; }
        if (walking)
        {
            Vector2 offset = idleDestination-body.position;
            if (offset.magnitude <= idle.arrivalDistance || Time.time >= walkDeadline)
            {
                walking = false; StopIdle(); navigation.ResetRoute();
                nextWalk = Time.time+Next(idle.pauseDuration);
                desiredLookDirection = workDirection; glancing = false;
                nextLook = Time.time+Next(idle.lookInterval);
            }
            else
            {
                desiredLookDirection = offset.normalized;
                // Turn on the spot before a short walk; never slide sideways
                // through the whole idle step while looking at the work surface.
                Vector2 velocity = Vector2.Angle(LookDirection, desiredLookDirection) > 22.5f ? Vector2.zero :
                    navigation.VelocityTo(navigation.Center+offset, Mathf.Min(idle.walkSpeed, offset.magnitude/Time.fixedDeltaTime));
                // Crowd avoidance can bend a short walk, but must never take a
                // worker out of their small station area or through a prop.
                Vector2 nextPosition = body.position+velocity*Time.fixedDeltaTime;
                if (Vector2.Distance(nextPosition, StationPosition) > idle.wanderRadius) velocity = Vector2.zero;
                IdleVelocity = body.linearVelocity = velocity;
                IsWalking = velocity.sqrMagnitude > .0025f && travelled.sqrMagnitude > .00000025f;
                if (velocity.sqrMagnitude > .0025f) desiredLookDirection = velocity.normalized;
            }
        }
        else
        {
            StopIdle();
            if (Time.time >= nextLook)
            {
                glancing = !glancing;
                float angle = 0;
                if (glancing)
                {
                    int steps = Mathf.FloorToInt(idle.maximumLookAngle/45);
                    angle = steps > 0 ? 45*idleRandom.Next(1, steps+1)*(idleRandom.Next(2) == 0 ? -1 : 1) : 0;
                }
                desiredLookDirection = Quaternion.Euler(0, 0, angle)*workDirection;
                nextLook = Time.time+Next(glancing ? idle.glanceDuration : idle.lookInterval);
            }
            if (Time.time >= nextWalk)
            {
                walking = ChooseDestination();
                if (walking) { walkDeadline = Time.time+idle.maximumWalkDuration; navigation.ResetRoute(); }
                else nextWalk = Time.time+Next(idle.pauseDuration);
            }
        }
        LookDirection = Vector3.RotateTowards(LookDirection, desiredLookDirection,
            Mathf.Max(15, idle.turnDegreesPerSecond)*Mathf.Deg2Rad*Time.fixedDeltaTime, 0);
        if (trowelMovement) trowelMovement.Face(LookDirection);
    }

    private bool ChooseDestination()
    {
        if (idle.wanderRadius < idle.arrivalDistance*2) return false;
        for (int i = 0; i < idle.destinationAttempts; i++)
        {
            float angle = (float)idleRandom.NextDouble()*Mathf.PI*2;
            Vector2 candidate = body.position+new Vector2(Mathf.Cos(angle), Mathf.Sin(angle))*Next(idle.stepDistance);
            candidate = (Vector2)StationPosition+Vector2.ClampMagnitude(candidate-(Vector2)StationPosition, idle.wanderRadius);
            if (Vector2.Distance(candidate, body.position) < idle.arrivalDistance*2 ||
                !navigation.ClearDestination(candidate) || !navigation.CanTravelDirect(candidate)) continue;
            idleDestination = candidate;
            return true;
        }
        return false;
    }

    private void StopIdle()
    {
        IsWalking = false; IdleVelocity = Vector2.zero;
        if (body) body.linearVelocity = Vector2.zero;
    }

    private void Subscribe()
    {
        if (!subscribed && health != null) { health.HealthRatioChanged += HealthChanged; subscribed = true; }
    }
    private void Unsubscribe()
    {
        if (subscribed && health != null) health.HealthRatioChanged -= HealthChanged;
        subscribed = false;
    }
    private void HealthChanged(float ratio)
    {
        if (IsOnDuty && ratio < lastHealth) Release(ratio > 0);
        lastHealth = ratio;
    }

    private void Update()
    {
        if (!IsOnDuty || !healthComponent || Time.timeScale <= 0 || Time.time < nextCheck) return;
        nextCheck = Time.time+awarenessInterval;
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            var playerHealth = player.GetComponent<PlayerHealthFunctionality>();
            if (playerHealth && playerHealth.CurrentHealth <= 0) continue;
            var playerCollider = player.GetComponent<Collider2D>();
            Vector2 point = playerCollider ? (Vector2)playerCollider.bounds.center : (Vector2)player.transform.position;
            if ((point-(Vector2)transform.position).sqrMagnitude > awarenessRadius*awarenessRadius) continue;
            if (requireLineOfSight && !HasSight(point, player.transform)) continue;
            Release(true); return;
        }
    }

    private bool HasSight(Vector2 point, Transform player)
    {
        var collider = GetComponent<Collider2D>();
        Vector2 origin = collider ? (Vector2)collider.bounds.center : (Vector2)transform.position;
        foreach (var hit in Physics2D.LinecastAll(origin, point, sightObstacles))
        {
            if (!hit.collider || hit.collider.isTrigger || hit.transform.IsChildOf(transform) || hit.transform.IsChildOf(player)) continue;
            if (hit.rigidbody && hit.rigidbody.bodyType != RigidbodyType2D.Static) continue;
            return false;
        }
        return true;
    }

    private void Release(bool alive)
    {
        IsOnDuty = false; Unsubscribe();
        walking = false; StopIdle();
        if (navigation) navigation.ResetRoute();
        // Fatal-hit movement must still process its knockback/death state.
        // The health component switches that state synchronously after this event.
        if (!healthComponent) return;
        // NetworkEntity disables this workstation when it becomes a replica.
        // OnDisable must not wake its held AI again on the non-owning peer.
        var entity = GetComponent<HorsingAround.Networking.NetworkEntity>();
        if (entity && !entity.IsOwner) return;
        foreach (var behaviour in heldBehaviours)
            if (behaviour && ((alive && (damageable == null || damageable.IsAlive)) ||
                behaviour is TrowelManiacMovement || behaviour is PourGuyMovement || behaviour is NailGunnerMovement)) behaviour.enabled = true;
    }
    private void OnEnable() { if (IsOnDuty) Subscribe(); }
    private void OnDisable()
    {
        Unsubscribe();
        if (IsOnDuty && gameObject.activeInHierarchy) Release(damageable == null || damageable.IsAlive);
    }
    private void OnDestroy() => Unsubscribe();
}
