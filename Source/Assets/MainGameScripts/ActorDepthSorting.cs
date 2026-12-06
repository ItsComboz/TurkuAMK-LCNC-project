using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Sort complete actors by their stable ground point, back to front.</summary>
[DefaultExecutionOrder(10000), DisallowMultipleComponent, RequireComponent(typeof(SortingGroup))]
public sealed class ActorDepthSorting : MonoBehaviour
{
    [Header("Ground point (local units, independent of animation bounds)")]
    [SerializeField] private Vector2 groundOffset = new Vector2(0, -.875f);
    [SerializeField] private Camera sortingCamera;
    [Header("Draw order")]
    [SerializeField] private int baseSortingOrder = 1000;
    [SerializeField, Min(.001f)] private float depthPrecision = .01f;

    private SortingGroup group;
    private int depthBucket, registration;
    private Vector3 presentationOffset;
    private static readonly List<ActorDepthSorting> Actors = new List<ActorDepthSorting>();
    private static int nextRegistration, sortedFrame = -1;
    public Vector3 GroundPoint => transform.TransformPoint(groundOffset) + presentationOffset;
    public Vector2 LocalGroundOffset => groundOffset;
    public void SetPresentationOffset(Vector3 value) { if (presentationOffset == value) return; presentationOffset = value; sortedFrame = -1; }

    public void SetGroundOffset(Vector2 value)
    {
        groundOffset = value;
        sortedFrame = -1;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRegistry()
    {
        Actors.Clear();
        nextRegistration = 0;
        sortedFrame = -1;
    }

    private void OnEnable()
    {
        group = GetComponent<SortingGroup>();
        registration = nextRegistration++;
        Actors.Add(this);
        sortedFrame = -1;
    }

    private void OnDisable()
    {
        Actors.Remove(this);
        sortedFrame = -1;
    }

    private void LateUpdate()
    {
        if (sortedFrame == Time.frameCount) return;
        sortedFrame = Time.frameCount;
        foreach (var actor in Actors)
        {
            if (!actor.sortingCamera) actor.sortingCamera = Camera.main;
            Vector3 up = actor.sortingCamera ? actor.sortingCamera.transform.up : Vector3.up;
            Vector3 point = actor.GroundPoint;
            actor.depthBucket = Mathf.RoundToInt(Vector3.Dot(point, up) / Mathf.Max(.001f, actor.depthPrecision));
        }
        Actors.Sort(CompareDepth);
        for (int i = 0; i < Actors.Count; i++)
            Actors[i].group.sortingOrder = Mathf.Clamp(Actors[i].baseSortingOrder + i, short.MinValue, short.MaxValue);
    }

    private static int CompareDepth(ActorDepthSorting left, ActorDepthSorting right)
    {
        int depth = right.depthBucket.CompareTo(left.depthBucket);
        // Equal ground heights use a persistent tie-breaker, rather than
        // allowing Unity to alternate two overlapping actors each frame.
        return depth != 0 ? depth : left.registration.CompareTo(right.registration);
    }
}
