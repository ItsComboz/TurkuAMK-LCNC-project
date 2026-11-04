using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D), typeof(MovementSlowdown))]
public class PlayerMovement : MonoBehaviour
{
    public float moveSpeed = 5f;

    private Rigidbody2D body;
    private MovementSlowdown movementSlowdown;
    private readonly RaycastHit2D[] movementHits = new RaycastHit2D[32];
    private ContactFilter2D movementFilter;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        movementSlowdown = GetComponent<MovementSlowdown>();
        if (movementSlowdown == null)
        {
            movementSlowdown = gameObject.AddComponent<MovementSlowdown>();
        }
        movementFilter = new ContactFilter2D
        {
            useTriggers = false
        };
    }

    private void FixedUpdate()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return;
        }

        var movement = new Vector2(
            (keyboard.dKey.isPressed ? 1f : 0f)
                - (keyboard.aKey.isPressed  ? 1f : 0f),
            (keyboard.wKey.isPressed ? 1f : 0f)
                - (keyboard.sKey.isPressed ? 1f : 0f));

        if (movement.sqrMagnitude > 1f)
        {
            movement.Normalize();
        }

        Vector2 movementStep =
            movement * moveSpeed * movementSlowdown.SpeedMultiplier * Time.fixedDeltaTime;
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
                allowedDistance = Mathf.Max(0f, movementHits[i].distance - 0.01f);
            }
        }

        body.MovePosition(body.position + movementStep.normalized * allowedDistance);
    }
}
