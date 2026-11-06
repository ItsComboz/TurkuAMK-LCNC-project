using UnityEngine;

/// <summary>Optional sprite cycles; keeps jump height separate from the physical ground body.</summary>
[DefaultExecutionOrder(-100), DisallowMultipleComponent]
public sealed class SlabMihailAnimator : MonoBehaviour
{
    [Header("Artwork (empty uses the temporary concrete slab)")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private Sprite idleSprite;
    [SerializeField] private Sprite[] walkFrames;
    [SerializeField] private Sprite[] attackFrames;
    [SerializeField, Min(.1f)] private float framesPerSecond = 6;
    [Header("Placement")]
    [SerializeField] private Vector2 visualOffset = new Vector2(0, .425f);
    [SerializeField] private Vector2 visualSize = new Vector2(1.8f, 2.5f);
    [SerializeField, Min(0)] private float jumpHeight = 1.8f;

    private SlabMihailMovement movement;
    private Sprite fallbackSprite;
    private void Awake()
    {
        movement = GetComponent<SlabMihailMovement>();
        if (!spriteRenderer) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (!spriteRenderer)
        {
            var visual = new GameObject("TemporaryConcreteSlab");
            visual.transform.SetParent(transform, false);
            spriteRenderer = visual.AddComponent<SpriteRenderer>();
        }
        if (!idleSprite)
        {
            fallbackSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f), 1);
            spriteRenderer.sprite = fallbackSprite;
            spriteRenderer.color = new Color(.48f, .46f, .43f, 1);
        }
        else spriteRenderer.sprite = idleSprite;
        PositionVisual();
    }

    private void LateUpdate()
    {
        if (!movement || movement.IsDead || !spriteRenderer) return;
        Sprite[] cycle = movement.IsBusy ? attackFrames : movement.IsMoving ? walkFrames : null;
        if (cycle != null && cycle.Length > 0)
        {
            Sprite sprite = cycle[Mathf.FloorToInt(Time.time * framesPerSecond) % cycle.Length];
            if (sprite) spriteRenderer.sprite = sprite;
        }
        else if (idleSprite) spriteRenderer.sprite = idleSprite;
        if (movement.Target) spriteRenderer.flipX = movement.Target.position.x < transform.position.x;
        PositionVisual();
    }

    private void PositionVisual()
    {
        if (!spriteRenderer || spriteRenderer.transform == transform) return;
        float lift = movement && movement.IsAirborne ? Mathf.Sin(movement.AirborneProgress * Mathf.PI) * jumpHeight : 0;
        spriteRenderer.transform.localPosition = visualOffset + Vector2.up * lift;
        Sprite sprite = spriteRenderer.sprite;
        if (sprite) spriteRenderer.transform.localScale = new Vector3(visualSize.x / Mathf.Max(.01f, sprite.bounds.size.x),
            visualSize.y / Mathf.Max(.01f, sprite.bounds.size.y), 1);
    }

    private void OnDestroy() { if (fallbackSprite) Destroy(fallbackSprite); }
}
