using UnityEngine;

public class CameraFollow : MonoBehaviour
{   
    // Camera follows player smoothly wtih delay.
    // variable "smoothTime" determines how close or far the camera follows. Bigger number farther, smaller number closer
    [SerializeField] private Transform target;
    [SerializeField] private float smoothTime = 0.3f;

    private Vector3 velocity = Vector3.zero;

    private void Start()
    {
        TryAssignLocalPlayer();
    }

    private void LateUpdate()
    {
        if (target == null && !TryAssignLocalPlayer())
        {
            return;
        }

        Vector3 targetPosition = new Vector3(
            target.position.x,
            target.position.y,
            transform.position.z); // Keep camera's Z

        transform.position = Vector3.SmoothDamp(
            transform.position,
            targetPosition,
            ref velocity,
            smoothTime);
    }

    private bool TryAssignLocalPlayer()
    {
        GameObject localPlayer = GameObject.FindGameObjectWithTag("Player");
        if (localPlayer == null)
        {
            return false;
        }

        SetTarget(localPlayer.transform);
        return true;
    }

    public void SetTarget(Transform newTarget)
    {
        target = newTarget;
    }

}