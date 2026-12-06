using UnityEngine;

/// <summary>
/// Limits how much an enemy can be moved by the player.
/// Add this component to the same GameObject as the enemy Rigidbody2D.
/// </summary>
[DefaultExecutionOrder(1000)]
[DisallowMultipleComponent, RequireComponent(typeof(Rigidbody2D))]
public class EnemyPushResistance : MonoBehaviour
{
    [Header("Player pushing")]
    [Range(0f, 1f)]
    [Tooltip("How much of the player's movement speed can be transferred to this enemy. 0 prevents pushing; 1 allows full pushing.")]
    [SerializeField] private float playerPushAmount = 0.15f;

    [Min(0f)]
    [Tooltip("Maximum speed this enemy can reach from the player pushing it.")]
    [SerializeField] private float maximumPlayerPushSpeed = 0.6f;

    private Rigidbody2D body;
    private PlayerMovement touchingPlayer;
    private Vector2 lastCollisionPosition;
    private bool hasCollisionPosition;
    private TrowelManiacMovement trowel;
    private PourGuyMovement pour;
    private NailGunnerMovement nail;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        trowel = GetComponent<TrowelManiacMovement>(); pour = GetComponent<PourGuyMovement>(); nail = GetComponent<NailGunnerMovement>();
        ClampSettings();
    }

    private void OnValidate() => ClampSettings();

    private void FixedUpdate()
    {
        // Resistance limits contact pushing, not an intentional combat impulse.
        // A delayed remote contact must never cancel the owner's knockback.
        if ((trowel && trowel.IsKnockedBack) || (pour && pour.IsKnockedBack) || (nail && nail.IsKnockedBack)) return;
        if (!touchingPlayer || !hasCollisionPosition) return;

        Vector2 awayFromPlayer = body.position - GetPlayerPosition(touchingPlayer);
        if (awayFromPlayer.sqrMagnitude < 0.0001f) return;
        awayFromPlayer.Normalize();

        float playerPushSpeed = Vector2.Dot(touchingPlayer.DesiredVelocity, awayFromPlayer);
        float allowedPushSpeed = playerPushSpeed > 0f
            ? Mathf.Min(playerPushSpeed * playerPushAmount, maximumPlayerPushSpeed)
            : 0f;

        // Enemy movement scripts run before this component. Limit their outward
        // velocity before the next physics step, so the player cannot drag the
        // enemy through repeated collision corrections.
        float outwardVelocity = Vector2.Dot(body.linearVelocity, awayFromPlayer);
        if (outwardVelocity > allowedPushSpeed)
        {
            body.linearVelocity -= awayFromPlayer * (outwardVelocity - allowedPushSpeed);
        }
    }

    private void ClampSettings()
    {
        playerPushAmount = Mathf.Clamp01(playerPushAmount);
        maximumPlayerPushSpeed = Mathf.Max(0f, maximumPlayerPushSpeed);
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        // Unity delivers collision callbacks even to disabled behaviours. A
        // replica must never fight its authoritative interpolated position.
        if (!isActiveAndEnabled) return;
        PlayerMovement player = collision.collider.GetComponentInParent<PlayerMovement>();
        if (!player) return;

        touchingPlayer = player;
        if (!hasCollisionPosition)
        {
            lastCollisionPosition = body.position;
            hasCollisionPosition = true;
            return;
        }

        Vector2 awayFromPlayer = body.position - GetPlayerPosition(player);
        if (awayFromPlayer.sqrMagnitude < 0.0001f) return;
        awayFromPlayer.Normalize();

        float playerPushSpeed = Vector2.Dot(player.DesiredVelocity, awayFromPlayer);
        float allowedPushSpeed = playerPushSpeed > 0f
            ? Mathf.Min(playerPushSpeed * playerPushAmount, maximumPlayerPushSpeed)
            : 0f;
        float allowedPushDistance = allowedPushSpeed * Time.fixedDeltaTime;

        Vector2 displacement = body.position - lastCollisionPosition;
        float outwardDisplacement = Vector2.Dot(displacement, awayFromPlayer);
        if (outwardDisplacement > allowedPushDistance)
        {
            body.position -= awayFromPlayer * (outwardDisplacement - allowedPushDistance);
        }

        lastCollisionPosition = body.position;
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (!isActiveAndEnabled) return;
        PlayerMovement player = collision.collider.GetComponentInParent<PlayerMovement>();
        if (!player) return;

        touchingPlayer = player;
        lastCollisionPosition = body.position;
        hasCollisionPosition = true;
    }

    private void OnCollisionExit2D(Collision2D collision)
    {
        if (!isActiveAndEnabled) return;
        if (collision.collider.GetComponentInParent<PlayerMovement>())
        {
            touchingPlayer = null;
            hasCollisionPosition = false;
        }
    }

    private void OnDisable() { touchingPlayer = null; hasCollisionPosition = false; }

    private static Vector2 GetPlayerPosition(PlayerMovement player)
    {
        Rigidbody2D playerBody = player.GetComponent<Rigidbody2D>();
        return playerBody ? playerBody.position : (Vector2)player.transform.position;
    }
}
