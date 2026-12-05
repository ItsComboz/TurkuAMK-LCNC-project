using UnityEngine;

/// <summary>Ground-space approach and shadow destination belonging to an actual stage building.</summary>
[DisallowMultipleComponent]
public sealed class StageExit : MonoBehaviour
{
    [SerializeField] private Vector2 approachPoint;
    [SerializeField] private Vector2 insidePoint;
    [Header("Peer marker behind the doorway lintel")]
    [SerializeField, Range(0, 1)] private float markerOcclusionProgress = .65f;
    [SerializeField, Min(.1f)] private float doorwayHalfWidth = 1.5f;
    public Vector2 Approach => transform.TransformPoint(approachPoint);
    public Vector2 Inside => transform.TransformPoint(insidePoint);
    public void Configure(Vector2 approach, Vector2 inside)
    { approachPoint = approach; insidePoint = inside; }

    public bool CoversPeerMarker(Vector2 groundPoint)
    {
        Vector2 segment = Inside - Approach;
        if (segment.sqrMagnitude < .0001f) return false;
        Vector2 fromEntrance = groundPoint - Approach;
        float progress = Vector2.Dot(fromEntrance, segment) / segment.sqrMagnitude;
        float lateral = Mathf.Abs(Vector2.Dot(fromEntrance, new Vector2(-segment.y, segment.x).normalized));
        return progress >= markerOcclusionProgress && progress <= 1.1f && lateral <= doorwayHalfWidth;
    }
}
