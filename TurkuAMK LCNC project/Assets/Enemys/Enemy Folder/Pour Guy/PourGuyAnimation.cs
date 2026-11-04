using UnityEngine;

[RequireComponent(typeof(Animator))]
public class PourGuyAnimation : MonoBehaviour
{
    private Animator animator;
    private Transform characterRoot;
    private Vector3 previousPosition;

    private void Awake()
    {
        animator = GetComponent<Animator>();
        characterRoot = transform.parent;
        previousPosition = characterRoot != null
            ? characterRoot.position
            : transform.position;
    }

    private void Update()
    {
        if (characterRoot == null)
        {
            return;
        }

        float speed = (characterRoot.position - previousPosition).magnitude
            / Mathf.Max(Time.deltaTime, 0.0001f);
        animator.SetFloat("Speed", speed);
        previousPosition = characterRoot.position;
    }
}
