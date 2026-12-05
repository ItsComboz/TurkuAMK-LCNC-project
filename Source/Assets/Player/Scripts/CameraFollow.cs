using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    // Camera follows player smoothly wtih delay.
    // variable "smoothTime" determines how close or far the camera follows. Bigger number farther, smaller number closer
    [SerializeField] private Transform target;
    [SerializeField] private float smoothTime = 0.3f;
    [SerializeField] private float maxDistance = 5f;

    public Transform Target => target;

    private Vector3 velocity = Vector3.zero;

    private void OnEnable()
    {
        // Also cover an already-open Stage1 scene during editor script reload.
        if (Application.isPlaying && gameObject.scene.path == GameFlow.FirstStageScenePath
            && TryGetComponent<Camera>(out var camera) && camera.orthographic
            && !TryGetComponent<StagePixelCamera>(out _))
            gameObject.AddComponent<StagePixelCamera>();
    }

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

        Vector3 smoothedPosition = Vector3.SmoothDamp(
            transform.position,
            targetPosition,
            ref velocity,
            smoothTime);

        Vector2 offset = new Vector2(
            smoothedPosition.x - target.position.x,
            smoothedPosition.y - target.position.y);

        float distanceLimit = Mathf.Max(0f, maxDistance);

        if (offset.sqrMagnitude > distanceLimit * distanceLimit)
        {
            Vector2 cappedOffset = offset.normalized * distanceLimit;
            smoothedPosition.x = target.position.x + cappedOffset.x;
            smoothedPosition.y = target.position.y + cappedOffset.y;
        }

        transform.position = smoothedPosition;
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

    public void SetTarget(Transform newTarget, bool snapImmediately = false)
    {
        target = newTarget;
        if (snapImmediately) SnapToTarget();
    }

    public void SnapToTarget()
    {
        if (!target) return;
        transform.position = new Vector3(target.position.x, target.position.y, transform.position.z);
        velocity = Vector3.zero;
    }

}
