using UnityEngine;

public class EnemyMovement : MonoBehaviour
{
    [Header("Movement")]
    public float moveSpeed = 2f;
    public float stoppingDistance = 0.8f;

    private Transform player;
    private Rigidbody2D rb;

    void Start()
    {
        rb = GetComponent<Rigidbody2D>();

        GameObject playerObject =
            GameObject.FindGameObjectWithTag("Player");

        if (playerObject != null)
        {
            player = playerObject.transform;
        }
    }

    void FixedUpdate()
    {
        if (player == null || !player.gameObject.activeInHierarchy)
            return;

        float distance = Vector2.Distance(
            rb.position,
            player.position
        );

        Vector2 direction =
            ((Vector2)player.position - rb.position).normalized;

        if (distance > stoppingDistance)
        {
            Vector2 newPosition =
                rb.position +
                direction * moveSpeed * Time.fixedDeltaTime;

            rb.MovePosition(newPosition);
        }
    }
}