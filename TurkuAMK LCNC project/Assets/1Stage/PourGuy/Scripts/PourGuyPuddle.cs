using System.Collections.Generic;
using UnityEngine;

public class PourGuyPuddle : MonoBehaviour
{
    private readonly Dictionary<MovementSlowdown, int> affectedCharacters =
        new Dictionary<MovementSlowdown, int>();
    private float remainingLifetime;
    private float movementSpeedMultiplier;

    public void Initialize(float lifetime, float speedMultiplier)
    {
        remainingLifetime = lifetime;
        movementSpeedMultiplier = speedMultiplier;
    }

    private void Update()
    {
        remainingLifetime -= Time.deltaTime;
        if (remainingLifetime <= 0f)
        {
            Destroy(gameObject);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        MovementSlowdown movementSlowdown =
            other.GetComponentInParent<MovementSlowdown>();
        if (movementSlowdown == null)
        {
            return;
        }

        if (affectedCharacters.TryGetValue(movementSlowdown, out int colliderCount))
        {
            affectedCharacters[movementSlowdown] = colliderCount + 1;
        }
        else
        {
            affectedCharacters.Add(movementSlowdown, 1);
            movementSlowdown.ApplySlowdown(this, movementSpeedMultiplier);
        }
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        MovementSlowdown movementSlowdown =
            other.GetComponentInParent<MovementSlowdown>();
        if (movementSlowdown == null
            || !affectedCharacters.TryGetValue(movementSlowdown, out int colliderCount))
        {
            return;
        }

        if (colliderCount > 1)
        {
            affectedCharacters[movementSlowdown] = colliderCount - 1;
        }
        else
        {
            affectedCharacters.Remove(movementSlowdown);
            movementSlowdown.RemoveSlowdown(this);
        }
    }

    private void OnDisable()
    {
        foreach (MovementSlowdown movementSlowdown in affectedCharacters.Keys)
        {
            if (movementSlowdown != null)
            {
                movementSlowdown.RemoveSlowdown(this);
            }
        }

        affectedCharacters.Clear();
    }
}
