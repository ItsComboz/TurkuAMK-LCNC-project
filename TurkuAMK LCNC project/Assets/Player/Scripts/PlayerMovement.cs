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
    [SerializeField, Min(0)] private float collisionSkin = .01f;
    [SerializeField] private LayerMask collisionLayers = ~0;
    [SerializeField, Range(1, 8), Tooltip("Collision projections used to slide along walls and corners.")]
    private int maximumSlideIterations = 3;
    [SerializeField, Range(1, 8)] private int groundSeparationIterations = 3;
    [SerializeField, Min(.01f)] private float maximumGroundCorrection = .5f;

    public Vector2 MoveInput { get; private set; }
    public Vector2 DesiredVelocity => GameplayInputGate.IsBlocked || (attack && attack.IsAttacking) ? Vector2.zero : MoveInput * moveSpeed * slowdown.SpeedMultiplier;
    public bool IsMoving { get; private set; }

    private Rigidbody2D body;
    private MovementSlowdown slowdown;
    private PlayerAttack attack;
    private Collider2D movementCollider;
    private readonly RaycastHit2D[] movementHits = new RaycastHit2D[128];
    private readonly Collider2D[] groundOverlaps = new Collider2D[128];
    private ContactFilter2D movementFilter;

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
        var keyboard = Keyboard.current;
        if (keyboard == null || GameplayInputGate.IsBlocked)
        {
            MoveInput = Vector2.zero;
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
    }

    private void FixedUpdate()
    {
        IsMoving = false;
        SeparateStaticGroundContacts();
        if (attack && attack.IsAttacking)
        {
            body.linearVelocity = Vector2.zero;
            return;
        }
        Vector2 movementStep = DesiredVelocity * Time.fixedDeltaTime;
        if (movementStep.sqrMagnitude < .00000001f)
        {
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
        body.MovePosition(body.position + movementStep);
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
        MoveInput = Vector2.zero;
        IsMoving = false;
        if (body) body.linearVelocity = Vector2.zero;
    }
}
