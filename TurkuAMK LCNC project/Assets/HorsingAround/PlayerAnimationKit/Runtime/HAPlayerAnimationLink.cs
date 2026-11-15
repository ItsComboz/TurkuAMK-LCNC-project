using System;
using System.Reflection;
using UnityEngine;

namespace HorsingAround.AnimationKit
{
    [DisallowMultipleComponent, DefaultExecutionOrder(200)]
    public sealed class HAPlayerAnimationLink : MonoBehaviour
    {
        public Animator targetAnimator;
        public SpriteRenderer targetRenderer;
        [Tooltip("Off when the existing PlayerAnimator drives the parameters.")]
        public bool driveParameters = true;
        [Min(0f)] public float minimumMovementSpeed = 0.025f;
        [HideInInspector] public bool installed;
        [HideInInspector] public RuntimeAnimatorController previousController;
        [HideInInspector] public Sprite previousSprite;
        [HideInInspector] public bool previousAnimatorEnabled;
        [HideInInspector] public bool previousRootMotion;
        [HideInInspector] public bool previousFlipX;
        [HideInInspector] public bool previousFlipY;
        [HideInInspector] public Behaviour existingDriver;
        [HideInInspector] public Animator previousDriverAnimator;
        [HideInInspector] public SpriteRenderer previousDriverRenderer;
        [HideInInspector] public bool changedDriverReferences;
        [HideInInspector] public bool previousDriverEnabled;
        [HideInInspector] public bool addedAnimator;
        [HideInInspector] public string generatedFolder;

        private Vector3 previousPosition;
        private Vector2 facing = Vector2.down;
        private Component movementSource;
        private Component attackSource;
        private PropertyInfo inputProperty, movingProperty, attackingProperty, attackDirectionProperty;
        private static readonly int MoveX = Animator.StringToHash("MoveX");
        private static readonly int MoveY = Animator.StringToHash("MoveY");
        private static readonly int IsMoving = Animator.StringToHash("IsMoving");
        public Vector2 FacingDirection => facing;

        private void OnEnable()
        {
            previousPosition = transform.position;
            if (!driveParameters) return;
            foreach (var component in GetComponents<MonoBehaviour>())
            {
                if (!component || component == this) continue;
                Type type = component.GetType();
                var input = type.GetProperty("MoveInput", BindingFlags.Public | BindingFlags.Instance);
                var moving = type.GetProperty("IsMoving", BindingFlags.Public | BindingFlags.Instance);
                if (input != null && input.PropertyType == typeof(Vector2) &&
                    moving != null && moving.PropertyType == typeof(bool))
                {
                    movementSource = component;
                    inputProperty = input;
                    movingProperty = moving;
                }
                var attacking = type.GetProperty("IsAttacking", BindingFlags.Public | BindingFlags.Instance);
                var direction = type.GetProperty("AttackDirection", BindingFlags.Public | BindingFlags.Instance);
                if (attacking != null && attacking.PropertyType == typeof(bool) &&
                    direction != null && direction.PropertyType == typeof(Vector2))
                {
                    attackSource = component;
                    attackingProperty = attacking;
                    attackDirectionProperty = direction;
                }
            }
            if (targetAnimator)
            {
                targetAnimator.SetFloat(MoveX, facing.x);
                targetAnimator.SetFloat(MoveY, facing.y);
                targetAnimator.SetBool(IsMoving, false);
            }
        }

        private void Update()
        {
            if (!driveParameters || !targetAnimator) return;
            Vector2 displacement = transform.position - previousPosition;
            previousPosition = transform.position;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            bool moving = displacement.sqrMagnitude >
                minimumMovementSpeed * minimumMovementSpeed * dt * dt;
            Vector2 direction = displacement;
            if (movementSource)
            {
                direction = (Vector2)inputProperty.GetValue(movementSource);
                moving = (bool)movingProperty.GetValue(movementSource);
            }
            if (attackSource && (bool)attackingProperty.GetValue(attackSource))
            {
                direction = (Vector2)attackDirectionProperty.GetValue(attackSource);
                moving = false;
            }
            if (direction.sqrMagnitude > 0.000001f) facing = Cardinal(direction);
            targetAnimator.SetFloat(MoveX, facing.x);
            targetAnimator.SetFloat(MoveY, facing.y);
            targetAnimator.SetBool(IsMoving, moving);
        }

        private Vector2 Cardinal(Vector2 direction)
        {
            float x = Mathf.Abs(direction.x), y = Mathf.Abs(direction.y);
            if (Mathf.Abs(x - y) < 0.0001f)
                return facing.x != 0f ? new Vector2(Mathf.Sign(direction.x), 0f)
                    : new Vector2(0f, Mathf.Sign(direction.y));
            return x > y ? new Vector2(Mathf.Sign(direction.x), 0f)
                : new Vector2(0f, Mathf.Sign(direction.y));
        }
    }
}
