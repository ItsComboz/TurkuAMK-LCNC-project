using System.Collections.Generic;
using UnityEngine;

public sealed class MovementSlow : MonoBehaviour
{
    [SerializeField, Range(.05f, 1f)] private float slowMultiplier = .5f;

    private static readonly Dictionary<PlayerMovement, SlowState> playerStates =
        new Dictionary<PlayerMovement, SlowState>();
    private static readonly List<PlayerMovement> destroyedPlayers = new List<PlayerMovement>();
    private readonly Dictionary<Collider2D, PlayerMovement> overlaps =
        new Dictionary<Collider2D, PlayerMovement>();
    private readonly Dictionary<PlayerMovement, int> playerColliderCounts =
        new Dictionary<PlayerMovement, int>();

    private Collider2D triggerCollider;

    private sealed class SlowState
    {
        public float baseSpeed;
        public float lastAppliedSpeed;
        public readonly Dictionary<MovementSlow, float> sources =
            new Dictionary<MovementSlow, float>();
    }

    private void Awake()
    {
        triggerCollider = GetComponent<Collider2D>();
        if (!triggerCollider)
        {
            Debug.LogError("MovementSlow requires a Collider2D.", this);
            enabled = false;
            return;
        }

        triggerCollider.isTrigger = true;
    }

    private void LateUpdate()
    {
        destroyedPlayers.Clear();
        foreach (KeyValuePair<PlayerMovement, SlowState> entry in playerStates)
        {
            if (!entry.Key)
            {
                destroyedPlayers.Add(entry.Key);
                continue;
            }
            Reconcile(entry.Key, entry.Value);
        }
        foreach (PlayerMovement movement in destroyedPlayers)
        {
            playerStates.Remove(movement);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        PlayerMovement movement = other.GetComponentInParent<PlayerMovement>();
        if (!movement || overlaps.ContainsKey(other))
        {
            return;
        }

        overlaps.Add(other, movement);
        int colliderCount = playerColliderCounts.TryGetValue(movement, out int count) ? count : 0;
        playerColliderCounts[movement] = colliderCount + 1;
        if (colliderCount == 0)
        {
            Register(movement);
        }
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        if (!overlaps.TryGetValue(other, out PlayerMovement movement))
        {
            return;
        }

        overlaps.Remove(other);
        int remaining = playerColliderCounts[movement] - 1;
        if (remaining > 0)
        {
            playerColliderCounts[movement] = remaining;
            return;
        }

        playerColliderCounts.Remove(movement);
        Unregister(movement);
    }

    private void OnDisable()
    {
        foreach (PlayerMovement movement in playerColliderCounts.Keys)
        {
            Unregister(movement);
        }
        overlaps.Clear();
        playerColliderCounts.Clear();
    }

    private void Register(PlayerMovement movement)
    {
        if (!playerStates.TryGetValue(movement, out SlowState state))
        {
            state = new SlowState
            {
                baseSpeed = movement.moveSpeed,
                lastAppliedSpeed = movement.moveSpeed
            };
            playerStates.Add(movement, state);
        }

        state.sources[this] = Mathf.Clamp(slowMultiplier, .05f, 1f);
        Apply(movement, state);
    }

    private void Unregister(PlayerMovement movement)
    {
        if (!playerStates.TryGetValue(movement, out SlowState state))
        {
            return;
        }

        Reconcile(movement, state);
        state.sources.Remove(this);
        if (state.sources.Count == 0)
        {
            if (movement)
            {
                movement.moveSpeed = state.baseSpeed;
            }
            playerStates.Remove(movement);
            return;
        }

        if (movement)
        {
            Apply(movement, state);
        }
    }

    private static void Reconcile(PlayerMovement movement, SlowState state)
    {
        if (!movement)
        {
            return;
        }

        float currentSpeed = movement.moveSpeed;
        if (!Mathf.Approximately(currentSpeed, state.lastAppliedSpeed))
        {
            state.baseSpeed = Mathf.Max(0, state.baseSpeed + currentSpeed - state.lastAppliedSpeed);
            Apply(movement, state);
        }
    }

    private static void Apply(PlayerMovement movement, SlowState state)
    {
        float multiplier = 1f;
        foreach (float sourceMultiplier in state.sources.Values)
        {
            multiplier *= sourceMultiplier;
        }

        state.lastAppliedSpeed = state.baseSpeed * multiplier;
        movement.moveSpeed = state.lastAppliedSpeed;
    }
}
