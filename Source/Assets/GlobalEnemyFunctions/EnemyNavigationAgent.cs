using System.Collections.Generic;
using UnityEngine;

/// <summary>Static routes plus anticipatory, non-pushing crowd steering for Stage1 actors.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D))]
public sealed class EnemyNavigationAgent : MonoBehaviour
{
    [Header("Building routes")]
    [SerializeField, Min(.1f)] private float repathInterval = .9f;
    [SerializeField, Min(.1f)] private float targetRepathDistance = 1.25f;
    [SerializeField, Min(.05f)] private float waypointDistance = .3f;
    [SerializeField] private LayerMask obstacleLayers = ~0;
    [Header("Crowd spacing and anticipation")]
    [SerializeField, Min(.1f)] private float neighbourDistance = 4;
    [SerializeField, Min(0)] private float personalSpace = .16f;
    [SerializeField, Min(.1f)] private float predictionTime = .8f;
    [SerializeField, Min(.1f)] private float obstacleLookAhead = 1.15f;
    [SerializeField, Min(0)] private float turnPersistence = .22f;
    [Header("Direction stability")]
    [Tooltip("Wait still until a new travel direction remains consistent for this long.")]
    [SerializeField, Min(0)] private float directionConfirmationTime = .16f;
    [Tooltip("Small bends in a route can continue without stopping.")]
    [SerializeField, Range(5, 80)] private float directionChangeAngle = 35;
    [Tooltip("A pending turn must stay within this angle; alternating escape directions reset the wait.")]
    [SerializeField, Range(5, 60)] private float directionAgreementAngle = 25;
    [Tooltip("Keep the current safe direction when another route scores only slightly better.")]
    [SerializeField, Min(0)] private float directionScoreHysteresis = .12f;
    [Tooltip("Do not walk or turn for tiny velocities left over at a blocked contact.")]
    [SerializeField, Min(0)] private float minimumTravelSpeed = .1f;
    [Header("Physical safety")]
    [SerializeField, Min(.005f)] private float collisionSkin = .035f;

    public Vector2 Center => footprint ? (Vector2)footprint.bounds.center : body ? body.position : (Vector2)transform.position;
    public bool HasRoute => route.Count > waypoint;
    public bool IsWaitingForDirection => waitingForDirection && Time.fixedTimeAsDouble-lastSteeringTime <= Time.fixedDeltaTime*2.5;
    private Rigidbody2D body;
    private Collider2D footprint;
    private Stage1NavigationWorld world;
    private readonly List<Vector2> route = new List<Vector2>();
    private readonly RaycastHit2D[] hits = new RaycastHit2D[128];
    private int waypoint;
    private float nextPath;
    private Vector2 pathDestination, lastDirection;
    private Vector2 pendingDirection;
    private float pendingSince;
    private double lastSteeringTime = double.NegativeInfinity;
    private bool waitingForDirection;
    private bool confirmingDirection = true;
    private bool pathPending;
    private Vector2 snapshotCenter, snapshotVelocity, snapshotHalfSize;
    private bool snapshotActive;
    private static double snapshotTime = double.NaN;
    private static readonly Unity.Profiling.ProfilerMarker SteeringMarker = new Unity.Profiling.ProfilerMarker("Stage1.Navigation.Steering");
    private static readonly List<EnemyNavigationAgent> Agents = new List<EnemyNavigationAgent>();
    private static readonly float[] Angles = { 0,-25,25,-50,50,-80,80,-110,110,-145,145,180 };
    private static readonly float[] Speeds = { 1,.5f };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetAgents() { Agents.Clear(); snapshotTime=double.NaN; }

    public void Initialize(Rigidbody2D owner, Collider2D collider) { body=owner; footprint=collider; ResetRoute(); }
    public void ResetRoute()
    {
        if (world) world.CancelPath(this);
        pathPending = false;
        route.Clear(); waypoint=0; nextPath=0;
        lastDirection=pendingDirection=Vector2.zero; waitingForDirection=false;
        confirmingDirection=true;
        lastSteeringTime=double.NegativeInfinity;
    }
    public void SetObstacleLayers(LayerMask layers) { if (obstacleLayers!=layers) { obstacleLayers=layers; ResetRoute(); } }
    public bool CanSee(Vector2 point) => Ready() && World().SegmentClear(Center,point,Vector2.one*.03f,obstacleLayers);
    public bool CanTravelDirect(Vector2 bodyPosition) => Ready() && World().SegmentClear(Center,
        bodyPosition+Center-body.position,(Vector2)footprint.bounds.extents+Vector2.one*collisionSkin,obstacleLayers);
    private void Awake() => body=GetComponent<Rigidbody2D>();
    private void OnEnable() { if (!Agents.Contains(this)) Agents.Add(this); snapshotTime=double.NaN; }
    private void OnDisable()
    {
        if (world) world.CancelPath(this);
        pathPending = false;
        Agents.Remove(this); snapshotTime=double.NaN;
    }

    internal void CancelPendingPath(Stage1NavigationWorld source)
    {
        if (world != source) return;
        pathPending = false;
        nextPath = 0;
    }

    internal void AcceptPath(Stage1NavigationWorld source, Vector2 destination, List<Vector2> result)
    {
        if (world != source || !isActiveAndEnabled) return;
        pathPending = false;
        nextPath = Time.time + repathInterval;
        pathDestination = destination;
        route.Clear(); route.AddRange(result); waypoint = 0;
        // The actor may have continued along its old route while this search ran.
        // Start at the nearest reachable point, rather than turning back to the old origin.
        if (!Ready()) { route.Clear(); return; }
        float nearest = float.PositiveInfinity;
        Vector2 center = Center, half = (Vector2)footprint.bounds.extents + Vector2.one * collisionSkin;
        bool found = false;
        for (int i = 0; i < route.Count; i++)
        {
            float distance = (route[i] - center).sqrMagnitude;
            if (distance >= nearest || !source.SegmentClear(center, route[i], half, obstacleLayers)) continue;
            nearest = distance; waypoint = i; found = true;
        }
        if (!found) route.Clear();
    }
    private bool Ready()
    {
        if (!body) body=GetComponent<Rigidbody2D>();
        if (!footprint || !footprint.enabled || footprint.isTrigger)
            foreach (var collider in GetComponentsInChildren<Collider2D>())
                if (collider.enabled && !collider.isTrigger && collider.attachedRigidbody==body) { footprint=collider; break; }
        return body && body.simulated && footprint && footprint.enabled && !footprint.isTrigger;
    }
    private Stage1NavigationWorld World()
    {
        if (world) return world;
        foreach (var candidate in FindObjectsByType<Stage1NavigationWorld>(FindObjectsSortMode.None))
            if (candidate.gameObject.scene==gameObject.scene) { world=candidate; return world; }
        var root=new GameObject("Stage1 navigation");
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,gameObject.scene);
        return world=root.AddComponent<Stage1NavigationWorld>();
    }
    private static void Snapshot()
    {
        if (snapshotTime==Time.fixedTimeAsDouble) return;
        snapshotTime=Time.fixedTimeAsDouble;
        foreach (var agent in Agents)
        {
            agent.snapshotActive=agent && agent.isActiveAndEnabled && agent.Ready();
            if (!agent.snapshotActive) continue;
            agent.snapshotCenter=agent.Center;
            agent.snapshotVelocity=agent.body.linearVelocity;
            agent.snapshotHalfSize=agent.footprint.bounds.extents;
        }
    }
    public bool ClearDestination(Vector2 bodyPosition)
    {
        if (!Ready()) return false;
        var offset=Center-body.position;
        return World().PositionClear(bodyPosition+offset,(Vector2)footprint.bounds.extents+Vector2.one*collisionSkin,obstacleLayers);
    }
    public Vector2 VelocityTo(Vector2 destination, float speed)
    {
        using var sample = SteeringMarker.Auto();
        // A gap (attack, knockback, idle) starts a fresh movement decision.
        if(Time.fixedTimeAsDouble-lastSteeringTime>Time.fixedDeltaTime*2.5)
        { pendingDirection=lastDirection=Vector2.zero; confirmingDirection=true; }
        lastSteeringTime=Time.fixedTimeAsDouble;
        waitingForDirection=false;
        if (!Ready() || speed<=.0001f)
        { pendingDirection=lastDirection=Vector2.zero; confirmingDirection=true; return Vector2.zero; }
        Vector2 center=Center, half=(Vector2)footprint.bounds.extents+Vector2.one*collisionSkin;
        var navigation=World(); destination=navigation.Constrain(destination,half);
        Vector2 offset=destination-center;
        if (offset.sqrMagnitude<.0025f)
        { pendingDirection=lastDirection=Vector2.zero; confirmingDirection=true; return Vector2.zero; }
        Vector2 direction;
        if (navigation.SegmentClear(center,destination,half,obstacleLayers))
        {
            if (pathPending) { navigation.CancelPath(this); pathPending = false; }
            direction=offset.normalized;
        }
        else
        {
            if (!pathPending && (Time.time>=nextPath || (destination-pathDestination).sqrMagnitude>targetRepathDistance*targetRepathDistance))
            {
                pathPending = true;
                pathDestination = destination;
                navigation.RequestPath(this,center,destination,half,obstacleLayers);
            }
            while (waypoint<route.Count && Vector2.Distance(center,route[waypoint])<waypointDistance) waypoint++;
            for (int i=1;i<=5 && waypoint+i<route.Count;i++)
            {
                if (!navigation.SegmentClear(center,route[waypoint+i],half,obstacleLayers)) break;
                waypoint+=i; i=0;
            }
            direction=waypoint<route.Count ? (route[waypoint]-center).normalized : Vector2.zero;
        }
        if (direction==Vector2.zero) return WaitForDirection();
        Snapshot();
        float best=float.NegativeInfinity; Vector2 selected=Vector2.zero;
        float horizon=Mathf.Max(.1f,predictionTime);
        foreach (float fraction in Speeds)
        foreach (float angle in Angles)
        {
            Vector2 ray=Quaternion.Euler(0,0,angle)*direction;
            Vector2 velocity=ray*(speed*fraction);
            float distance=Mathf.Max(obstacleLookAhead,speed*horizon);
            float clearance=Clearance(ray,distance,false);
            if (clearance<=collisionSkin+.005f) continue;
            float score=Vector2.Dot(ray,direction)*fraction + Vector2.Dot(ray,lastDirection)*turnPersistence;
            score-= (1-Mathf.Clamp01(clearance/distance))*1.6f;
            score-=CrowdCost(velocity,horizon);
            // Consistent right-side passing breaks head-on symmetry.
            if (angle>0) score-=.025f;
            if (score>best) { best=score; selected=velocity; }
        }
        // Waiting is preferable to forcing through a stationary queue.
        float waitScore=-.2f-CrowdCost(Vector2.zero,horizon);
        if (waitScore>best) selected=Vector2.zero;
        // Include the committed heading itself, rather than snapping between
        // neighbouring samples as their scores trade places in a crowd.
        if(lastDirection!=Vector2.zero && selected.sqrMagnitude>.0001f)
        {
            float distance=Mathf.Max(obstacleLookAhead,speed*horizon);
            float clearance=Clearance(lastDirection,distance,false);
            Vector2 previous=lastDirection*selected.magnitude;
            float score=Vector2.Dot(lastDirection,direction)*(selected.magnitude/speed)+turnPersistence;
            score-=(1-Mathf.Clamp01(clearance/distance))*1.6f;
            score-=CrowdCost(previous,horizon);
            if(clearance>collisionSkin+.005f && score>=best-directionScoreHysteresis && score>=waitScore)
                selected=previous;
        }
        return ConfirmVelocity(ClipVelocity(selected));
    }
    private Vector2 WaitForDirection()
    {
        pendingDirection=Vector2.zero;
        confirmingDirection=true;
        waitingForDirection=true;
        return Vector2.zero;
    }
    private Vector2 ConfirmVelocity(Vector2 velocity)
    {
        if(velocity.sqrMagnitude<minimumTravelSpeed*minimumTravelSpeed || velocity.sqrMagnitude<.000001f)
            return WaitForDirection();
        Vector2 direction=velocity.normalized;
        if(!confirmingDirection && lastDirection!=Vector2.zero && Vector2.Angle(lastDirection,direction)<=directionChangeAngle)
        {
            pendingDirection=Vector2.zero;
            lastDirection=direction;
            return velocity;
        }
        if(pendingDirection==Vector2.zero || Vector2.Angle(pendingDirection,direction)>directionAgreementAngle)
        {
            pendingDirection=direction;
            pendingSince=Time.fixedTime;
        }
        confirmingDirection=true;
        if(Time.fixedTime-pendingSince<directionConfirmationTime)
        {
            waitingForDirection=true;
            return Vector2.zero;
        }
        lastDirection=direction;
        pendingDirection=Vector2.zero;
        confirmingDirection=false;
        return velocity;
    }
    private float CrowdCost(Vector2 candidate,float horizon)
    {
        float cost=0;
        foreach (var other in Agents)
        {
            if (other==this || !other.snapshotActive || other.gameObject.scene!=gameObject.scene) continue;
            Vector2 delta=other.snapshotCenter-snapshotCenter;
            if (delta.sqrMagnitude>neighbourDistance*neighbourDistance) continue;
            Vector2 combined=snapshotHalfSize+other.snapshotHalfSize+Vector2.one*personalSpace;
            Vector2 relative=candidate-other.snapshotVelocity;
            float time=relative.sqrMagnitude>.0001f?Mathf.Clamp(Vector2.Dot(delta,relative)/relative.sqrMagnitude,0,horizon):0;
            Vector2 separation=delta-relative*time;
            float distance=new Vector2(separation.x/combined.x,separation.y/combined.y).magnitude;
            if (distance<1.35f) cost+=(1.35f-distance)*4;
            float current=new Vector2(delta.x/combined.x,delta.y/combined.y).magnitude;
            if (current<1.05f && Vector2.Dot(candidate,delta)>0) cost+=2;
        }
        return cost;
    }
    private float Clearance(Vector2 direction,float distance,bool includeActors)
    {
        var filter=new ContactFilter2D { useTriggers=false }; filter.SetLayerMask(obstacleLayers);
        // The route uses conservative rectangles, but peer contact must use
        // the actual capsule. Its empty rectangle corners must never trap it.
        int count=includeActors ? footprint.Cast(direction,filter,hits,distance)
            : Physics2D.BoxCast(Center,footprint.bounds.size,0,direction,filter,hits,distance);
        if (count==hits.Length) return 0;
        float nearest=distance;
        for (int i=0;i<count;i++)
        {
            var hit=hits[i];
            if (!hit.collider || hit.rigidbody==body || Vector2.Dot(direction,hit.normal)>=-.0001f) continue;
            if (!includeActors && !Stage1NavigationWorld.IsStatic(hit.collider)) continue;
            float available=hit.distance;
            if (includeActors && hit.collider.GetComponentInParent<EnemyNavigationAgent>()) available*=.5f;
            nearest=Mathf.Min(nearest,available);
        }
        return nearest;
    }
    public Vector2 ClipVelocity(Vector2 velocity)
    {
        if (!Ready() || velocity.sqrMagnitude<.000001f) return Vector2.zero;
        float distance=velocity.magnitude*Time.fixedDeltaTime;
        float allowed=Mathf.Max(0,Clearance(velocity.normalized,distance+collisionSkin,true)-collisionSkin);
        return velocity.normalized*(Mathf.Min(distance,allowed)/Time.fixedDeltaTime);
    }
}
