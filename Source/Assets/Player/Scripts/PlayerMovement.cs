using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D), typeof(MovementSlowdown))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Movement")]
    [Min(0)]
    public float moveSpeed = 5f;
    [SerializeField, Min(0.01f), Tooltip("Lowest movement speed allowed after item modifiers are applied.")]
    private float minimumMoveSpeed = 0.1f;
    [Header("Acceleration after a long stop")]
    [SerializeField, Min(0), Tooltip("Shorter pauses, including an ordinary attack, preserve the current running speed.")]
    private float longStopThreshold = .8f;
    [SerializeField, Min(0), Tooltip("Seconds to regain full speed after a long stop. Zero disables the ramp.")]
    private float accelerationDuration = 1f;
    [SerializeField, Range(.05f, 1), Tooltip("Immediate starting speed as a fraction of current maximum speed; no delayed first step.")]
    private float startingSpeedFraction = .35f;
    [SerializeField, Min(0), Tooltip("Ignore tiny contact jitter below this actual movement speed when detecting a long stop.")]
    private float restMotionThreshold = .03f;
    [Header("Collision")]
    [SerializeField, Min(0)] private float collisionSkin = .01f;
    [SerializeField] private LayerMask collisionLayers = ~0;
    [SerializeField, Range(1, 8), Tooltip("Collision projections used to slide along walls and corners.")]
    private int maximumSlideIterations = 3;
    [SerializeField, Range(1, 8)] private int groundSeparationIterations = 3;
    [SerializeField, Min(.01f)] private float maximumGroundCorrection = .5f;

    public Vector2 MoveInput { get; private set; }
    public Vector2 DesiredVelocity => IsScriptedMovement ? scriptedVelocity
        : GameplayInputGate.IsBlocked || (attack && attack.IsAttacking) ? Vector2.zero : MoveInput * moveSpeed * slowdown.SpeedMultiplier * AccelerationScale;
    public bool IsMoving { get; private set; }
    public bool IsScriptedMovement { get; private set; }

    private Rigidbody2D body;
    private MovementSlowdown slowdown;
    private PlayerAttack attack;
    private Collider2D movementCollider;
    private readonly RaycastHit2D[] movementHits = new RaycastHit2D[128];
    private readonly Collider2D[] groundOverlaps = new Collider2D[128];
    private ContactFilter2D movementFilter;
    private Vector2 scriptedVelocity;
    private Transform scriptedIgnoredObstacle;
    private float accelerationProgress = 1;
    private double stoppedSince = double.NaN;
    private Vector2 previousMovementOrigin;
    private bool hasMovementOrigin;
    private float AccelerationScale => accelerationDuration <= 0 ? 1
        : Mathf.Lerp(startingSpeedFraction, 1, Mathf.SmoothStep(0, 1, accelerationProgress));

    private void NoteStopped()
    {
        if (double.IsNaN(stoppedSince)) stoppedSince = Time.realtimeSinceStartupAsDouble;
        if (Time.realtimeSinceStartupAsDouble - stoppedSince >= longStopThreshold) accelerationProgress = 0;
    }

    public void StopForInputLock()
    {
        MoveInput = Vector2.zero;
        IsMoving = false;
        NoteStopped();
        if (body) body.linearVelocity = Vector2.zero;
    }

    /// <summary>Cinematic steering still uses the normal swept ground movement.</summary>
    public void SetScriptedVelocity(Vector2 velocity, Transform ignoredObstacle = null)
    {
        IsScriptedMovement = true;
        scriptedVelocity = velocity;
        scriptedIgnoredObstacle = ignoredObstacle;
        MoveInput = velocity.sqrMagnitude > .0001f ? velocity.normalized : Vector2.zero;
        if (body && velocity.sqrMagnitude < .0001f) body.linearVelocity = Vector2.zero;
    }

    public void EndScriptedMovement()
    {
        IsScriptedMovement = false;
        scriptedVelocity = MoveInput = Vector2.zero;
        scriptedIgnoredObstacle = null;
        IsMoving = false;
        NoteStopped();
        if (body) body.linearVelocity = Vector2.zero;
    }

    private bool IgnoreForCinematic(Collider2D collider) => IsScriptedMovement && collider &&
        ((scriptedIgnoredObstacle && collider.transform.IsChildOf(scriptedIgnoredObstacle))
        || collider.GetComponentInParent<PlayerMovement>());

    /// <summary>Optional ground-contact shape; other stages retain their existing body cast.</summary>
    public void SetMovementCollider(Collider2D collider)
    {
        if (collider && collider.attachedRigidbody == body) movementCollider = collider;
    }

    private void Awake()
    {
        if (float.IsNaN(minimumMoveSpeed) || float.IsInfinity(minimumMoveSpeed) || minimumMoveSpeed <= 0f)
        {
            minimumMoveSpeed = 0.1f;
        }

        if (float.IsNaN(moveSpeed) || float.IsInfinity(moveSpeed) || moveSpeed < minimumMoveSpeed)
        {
            moveSpeed = minimumMoveSpeed;
        }

        body = GetComponent<Rigidbody2D>();
        // Co-op clones an already configured player. The ground child is
        // copied, but this non-serialized collider reference is not.
        var groundBody = transform.Find("Ground body");
        if (groundBody) SetMovementCollider(groundBody.GetComponent<Collider2D>());
        attack = GetComponent<PlayerAttack>();
        slowdown = GetComponent<MovementSlowdown>();
        if (!slowdown) slowdown = gameObject.AddComponent<MovementSlowdown>();
        movementFilter = new ContactFilter2D
        {
            useTriggers = false
        };
        movementFilter.SetLayerMask(collisionLayers);
    }

    public bool AddMoveSpeed(float increase)
    {
        float updatedMoveSpeed = moveSpeed + increase;
        if (float.IsNaN(increase) || float.IsInfinity(increase)
            || float.IsNaN(moveSpeed) || float.IsInfinity(moveSpeed)
            || float.IsNaN(minimumMoveSpeed) || float.IsInfinity(minimumMoveSpeed)
            || minimumMoveSpeed <= 0f
            || float.IsNaN(updatedMoveSpeed) || float.IsInfinity(updatedMoveSpeed))
        {
            Debug.LogError("Movement speed changes and the minimum movement speed must be finite, with a positive minimum speed.", this);
            return false;
        }

        moveSpeed = Mathf.Max(minimumMoveSpeed, updatedMoveSpeed);
        return true;
    }

    private void Update()
    {
        if (IsScriptedMovement) return;
        ReadMovementInput();
    }

    private void ReadMovementInput()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null || GameplayInputGate.IsBlocked)
        {
            MoveInput = Vector2.zero;
            NoteStopped();
            return;
        }

        var movement = new Vector2(
            (keyboard.dKey.isPressed ? 1f : 0f)
                - (keyboard.aKey.isPressed ? 1f : 0f),
            (keyboard.wKey.isPressed ? 1f : 0f)
                - (keyboard.sKey.isPressed ? 1f : 0f));

        if (movement.sqrMagnitude > 1f)
        {
            movement.Normalize();
        }

        MoveInput = movement;
        if (movement.sqrMagnitude < .0001f && !(attack && attack.IsAttacking)) NoteStopped();
    }

    private void FixedUpdate()
    {
        IsMoving = false;
        SeparateStaticGroundContacts();
        if (!IsScriptedMovement)
        {
            // A timed UI lock can end before this physics step. Read held
            // input now instead of waiting for another Update/rendered frame.
            ReadMovementInput();
            if (GameplayInputGate.IsBlocked)
            {
                NoteStopped();
                body.linearVelocity = Vector2.zero;
                return;
            }
            if (attack && attack.IsAttacking)
            {
                // A forced swing pause is not rest: preserve the speed we
                // arrived with, even if a slow frame stretches the animation.
                stoppedSince = double.NaN;
                body.linearVelocity = Vector2.zero;
                return;
            }
            if (MoveInput.sqrMagnitude < .0001f)
            {
                NoteStopped();
                body.linearVelocity = Vector2.zero;
                return;
            }
            if (!double.IsNaN(stoppedSince) && Time.realtimeSinceStartupAsDouble - stoppedSince >= longStopThreshold)
                accelerationProgress = 0;
        }
        Vector2 movementStep = DesiredVelocity * Time.fixedDeltaTime;
        if (movementStep.sqrMagnitude < .00000001f)
        {
            if (!IsScriptedMovement) NoteStopped();
            body.linearVelocity = Vector2.zero;
            return;
        }

        for (int iteration = 0; iteration < Mathf.Clamp(maximumSlideIterations, 1, 8); iteration++)
        {
            if (!FindBlockingHit(movementStep, out var hit)) break;
            float distance = movementStep.magnitude;
            Vector2 direction = movementStep / distance;
            float allowed = Mathf.Max(0, hit.distance - collisionSkin);
            Vector2 remaining = movementStep - direction * allowed;
            // Preserve tangential input. Recast the resulting displacement from the
            // original position, without teleporting the body or breaking interpolation.
            movementStep -= hit.normal * Mathf.Min(0, Vector2.Dot(remaining, hit.normal));
            if (movementStep.sqrMagnitude < .00000001f) break;
        }

        // A final sweep keeps the complete move safe if several surfaces meet.
        if (FindBlockingHit(movementStep, out var finalHit))
            movementStep = movementStep.normalized * Mathf.Max(0, finalHit.distance - collisionSkin);
        IsMoving = movementStep.sqrMagnitude > .00000001f;
        if (!IsScriptedMovement)
        {
            if (IsMoving)
            {
                accelerationProgress = accelerationDuration <= 0 ? 1 : Mathf.Min(1, accelerationProgress + Time.fixedDeltaTime / accelerationDuration);
            }
            else NoteStopped();
        }
        body.MovePosition(body.position + movementStep);
    }

    private void LateUpdate()
    {
        // MovePosition can propose motion during FixedUpdate that the contact
        // solver then rejects. Judge rest from the solved end-of-frame position.
        Vector2 position = body.position;
        Vector2 travelled = hasMovementOrigin ? position - previousMovementOrigin : Vector2.zero;
        previousMovementOrigin = position;
        hasMovementOrigin = true;
        if (IsScriptedMovement || GameplayInputGate.IsBlocked || (attack && attack.IsAttacking) || MoveInput.sqrMagnitude < .0001f) return;
        float meaningfulTravel = Mathf.Min(restMotionThreshold, DesiredVelocity.magnitude * .1f) * Time.deltaTime;
        if (travelled.sqrMagnitude > meaningfulTravel * meaningfulTravel) stoppedSince = double.NaN;
        else NoteStopped();
    }

    private bool FindBlockingHit(Vector2 step, out RaycastHit2D closest)
    {
        closest = default;
        float distance = step.magnitude;
        if (distance < .0001f) return false;
        Vector2 direction = step / distance;
        int hitCount = movementCollider
            ? movementCollider.Cast(direction, movementFilter, movementHits, distance)
            : body.Cast(direction, movementFilter, movementHits, distance);
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < hitCount; i++)
        {
            var hit = movementHits[i];
            if (IgnoreForCinematic(hit.collider)) continue;
            if (hit.rigidbody == body) continue;
            if (Vector2.Dot(direction, hit.normal) >= -.0001f || hit.distance >= nearest) continue;
            nearest = hit.distance;
            closest = hit;
        }
        return nearest < distance;
    }

    private void SeparateStaticGroundContacts()
    {
        if (!movementCollider) return;
        // The Stage1 feet can meet several inclined bases at once. Box2D's
        // contact slop must not accumulate while input keeps pressing inward.
        // Keep the hurt trigger and dynamic enemy contacts out of this pass.
        for (int iteration=0;iteration<groundSeparationIterations;iteration++)
        {
            int count=movementCollider.Overlap(movementFilter,groundOverlaps);
            bool corrected=false;
            for (int i=0;i<count;i++)
            {
                var other=groundOverlaps[i];
                if (IgnoreForCinematic(other)) continue;
                if (!other || other.attachedRigidbody==body ||
                    (other.attachedRigidbody && other.attachedRigidbody.bodyType!=RigidbodyType2D.Static)) continue;
                var contact=movementCollider.Distance(other);
                if (!contact.isValid || contact.distance>=-.001f) continue;
                Vector2 correction=contact.normal*(contact.distance-collisionSkin);
                body.position+=Vector2.ClampMagnitude(correction,maximumGroundCorrection);
                corrected=true;
            }
            if (!corrected) break;
        }
    }

    private void OnDisable()
    {
        EndScriptedMovement();
        MoveInput = Vector2.zero;
        IsMoving = false;
        if (body) body.linearVelocity = Vector2.zero;
    }
}
