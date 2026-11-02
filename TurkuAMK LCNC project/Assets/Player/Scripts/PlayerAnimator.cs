using UnityEngine;

/// <summary>Drives the existing four-direction clips from the physical player.</summary>
[DefaultExecutionOrder(50), DisallowMultipleComponent, RequireComponent(typeof(PlayerMovement))]
public sealed class PlayerAnimator : MonoBehaviour
{
    [Header("Existing animation assets")]
    [SerializeField] private Animator animator;
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField, Min(0)] private float animationSpeed = 1;
    [Header("Visual body (physics stays on the player root)")]
    [SerializeField, Min(.01f)] private float visualScale = 2.4f;
    [SerializeField] private Vector2 visualOffset;
    [SerializeField] private Vector2 initialFacing = Vector2.down;

    private PlayerMovement movement;
    private PlayerAttack attack;
    private Vector2 facing;
    public Vector2 FacingDirection => facing;
    private Texture lastTexture;
    private MaterialPropertyBlock spriteProperties;
    private static readonly int MoveX = Animator.StringToHash("MoveX");
    private static readonly int MoveY = Animator.StringToHash("MoveY");
    private static readonly int IsMoving = Animator.StringToHash("IsMoving");
    private static readonly int MainTexture = Shader.PropertyToID("_MainTex");

    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        attack = GetComponent<PlayerAttack>();
        facing = Cardinal(initialFacing);
        ApplyVisualSettings();
        UpdateAnimator();
    }

    private void OnValidate() => ApplyVisualSettings();

    private void ApplyVisualSettings()
    {
        if (!spriteRenderer) return;
        if (spriteRenderer.transform != transform)
        {
            spriteRenderer.transform.localScale = Vector3.one * visualScale;
            spriteRenderer.transform.localPosition = visualOffset;
        }
        spriteRenderer.flipX = spriteRenderer.flipY = false;
    }

    private void Update() => UpdateAnimator();

    private void UpdateAnimator()
    {
        if (!animator || !movement) return;
        bool striking = attack && attack.IsAttacking;
        Vector2 direction = striking ? attack.AttackDirection : movement.MoveInput;
        if (direction.sqrMagnitude > .0001f) facing = Cardinal(direction);
        animator.speed = animationSpeed;
        animator.SetFloat(MoveX, facing.x);
        animator.SetFloat(MoveY, facing.y);
        animator.SetBool(IsMoving, movement.IsMoving && !striking);
    }

    private Vector2 Cardinal(Vector2 direction)
    {
        if (direction.sqrMagnitude < .0001f) return Vector2.down;
        // There are four supplied views. Keep the previous axis on exact
        // diagonals instead of blending two unrelated sprite sequences.
        if (Mathf.Abs(Mathf.Abs(direction.x)-Mathf.Abs(direction.y)) < .001f)
            return facing.x != 0 ? new Vector2(Mathf.Sign(direction.x),0) : new Vector2(0,Mathf.Sign(direction.y));
        return Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
            ? new Vector2(Mathf.Sign(direction.x),0) : new Vector2(0,Mathf.Sign(direction.y));
    }

    private void LateUpdate()
    {
        if (!spriteRenderer || !spriteRenderer.sprite) return;
        Texture texture = spriteRenderer.sprite.texture;
        if (lastTexture == texture) return;
        if (spriteProperties == null) spriteProperties = new MaterialPropertyBlock();
        spriteRenderer.GetPropertyBlock(spriteProperties);
        spriteProperties.SetTexture(MainTexture, texture);
        spriteRenderer.SetPropertyBlock(spriteProperties);
        lastTexture = texture;
    }
}
