using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Movement")]
    [Min(0)]
    public float moveSpeed = 5f;
    [SerializeField, Min(0)] private float collisionSkin = .01f;
    [SerializeField] private LayerMask collisionLayers = ~0;

    public Vector2 MoveInput { get; private set; }
    public bool IsMoving { get; private set; }

    private Rigidbody2D body;
    private readonly RaycastHit2D[] movementHits = new RaycastHit2D[32];
    private ContactFilter2D movementFilter;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        movementFilter = new ContactFilter2D
        {
            useTriggers = false
        };
        movementFilter.SetLayerMask(collisionLayers);
    }

    public bool AddMoveSpeed(float increase)
    {
        float updatedMoveSpeed = moveSpeed + increase;
        if (increase <= 0f || float.IsNaN(increase) || float.IsInfinity(increase)
            || moveSpeed < 0f || float.IsNaN(moveSpeed) || float.IsInfinity(moveSpeed)
            || float.IsNaN(updatedMoveSpeed) || float.IsInfinity(updatedMoveSpeed))
        {
            Debug.LogError("Movement speed increase must be positive and finite.", this);
            return false;
        }

        moveSpeed = updatedMoveSpeed;
        return true;
    }

    private void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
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
        Vector2 movementStep = MoveInput * moveSpeed * Time.fixedDeltaTime;
        float distance = movementStep.magnitude;
        if (distance == 0f)
        {
            return;
        }

        int hitCount = body.Cast(
            movementStep / distance,
            movementFilter,
            movementHits,
            distance);

        float allowedDistance = distance;
        for (int i = 0; i < hitCount; i++)
        {
            if (movementHits[i].distance < allowedDistance)
            {
                allowedDistance = Mathf.Max(0f, movementHits[i].distance - collisionSkin);
            }
        }

        IsMoving = allowedDistance > .0001f;
        body.MovePosition(body.position + movementStep.normalized * allowedDistance);
    }

    private void OnDisable()
    {
        MoveInput = Vector2.zero;
        IsMoving = false;
        if (body) body.linearVelocity = Vector2.zero;
    }
}
