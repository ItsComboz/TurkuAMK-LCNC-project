using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerMovement : MonoBehaviour
{

public float moveSpeed = 5f;

    void FixedUpdate()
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

        transform.position += (Vector3)(movement * moveSpeed * Time.deltaTime);
    }
}
