using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Shared enemy health display, independent of actor scale, rotation and damage effects.</summary>
[DefaultExecutionOrder(30000), DisallowMultipleComponent]
public sealed class HealthBar : MonoBehaviour
{
    [Header("Appearance (world units)")]
    [SerializeField] private Vector2 size = new Vector2(1.2f, .12f);
    [SerializeField] private Color backgroundColor = new Color(.12f, .04f, .04f, 1);
    [SerializeField] private Color fillColor = Color.red;
    [SerializeField] private int backgroundSortingOrder = 32000;
    [SerializeField] private int fillSortingOrder = 32001;
    [Header("Above the head")]
    [Tooltip("Optional precise anchor. Otherwise use the visible body sprite at spawn.")]
    [SerializeField] private Transform headAnchor;
    [Tooltip("Optional body renderer; automatic selection prefers Visual/Body and ignores shadows.")]
    [SerializeField] private SpriteRenderer bodyRenderer;
    [SerializeField, Min(0)] private float headGap = .18f;
    [SerializeField] private Vector2 offset = Vector2.zero;
    [Header("Animation")]
    [SerializeField, Min(.01f)] private float drainDuration = .2f;

    private static Sprite solidSprite;
    private static readonly Dictionary<Scene, Transform> SceneRoots = new Dictionary<Scene, Transform>();
    private IHealthBarSource healthSource;
    private Transform barTransform, fillTransform;
    private Camera viewCamera;
    private float displayedHealthRatio, targetHealthRatio, drainSpeed;
    private float headHeight, initialScale;
    private Bounds restingBounds;
    private bool started, anchored, hasSpriteBounds;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRoots() => SceneRoots.Clear();

    private void Start()
    {
        size = new Vector2(Mathf.Max(.01f, size.x), Mathf.Max(.01f, size.y));
        drainDuration = Mathf.Max(.01f, drainDuration);
        started = true;
        BindSource();
        if (healthSource == null) { enabled = false; return; }
        SelectBodyRenderer();
        CreateVisuals();
        LateUpdate();
    }

    private void OnEnable()
    {
        if (started) BindSource();
    }

    private void BindSource()
    {
        if (healthSource != null) healthSource.HealthRatioChanged -= OnHealthRatioChanged;
        healthSource = null;
        foreach (var component in GetComponents<MonoBehaviour>())
            if (component is IHealthBarSource source) { healthSource = source; break; }
        if (healthSource == null)
        {
            Debug.LogError($"{nameof(HealthBar)} on '{name}' requires {nameof(IHealthBarSource)}.", this);
            return;
        }
        healthSource.HealthRatioChanged += OnHealthRatioChanged;
        displayedHealthRatio = targetHealthRatio = Mathf.Clamp01(healthSource.HealthRatio);
        drainSpeed = 0;
    }

    private void OnDisable()
    {
        if (healthSource != null) healthSource.HealthRatioChanged -= OnHealthRatioChanged;
        healthSource = null;
        if (barTransform) barTransform.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (barTransform) Destroy(barTransform.gameObject);
    }

    private void OnHealthRatioChanged(float ratio)
    {
        targetHealthRatio = Mathf.Clamp01(ratio);
        if (targetHealthRatio <= 0 && barTransform) barTransform.gameObject.SetActive(false);
    }

    private void LateUpdate()
    {
        if (!barTransform || healthSource == null) return;
        bool alive = targetHealthRatio > 0;
        if (barTransform.gameObject.activeSelf != alive) barTransform.gameObject.SetActive(alive);
        if (!alive) return;
        if (!viewCamera) viewCamera = Camera.main;
        Vector3 up = viewCamera ? viewCamera.transform.up : Vector3.up;
        Vector3 right = viewCamera ? viewCamera.transform.right : Vector3.right;
        if (!anchored) MeasureHead(up);
        float scale = Mathf.Abs(transform.lossyScale.y) / Mathf.Max(.001f, initialScale);
        if (hasSpriteBounds)
        {
            headHeight = float.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = new Vector3((i & 1) == 0 ? restingBounds.min.x : restingBounds.max.x,
                    (i & 2) == 0 ? restingBounds.min.y : restingBounds.max.y, 0);
                if (bodyRenderer.flipX) corner.x = -corner.x;
                if (bodyRenderer.flipY) corner.y = -corner.y;
                headHeight = Mathf.Max(headHeight, Vector3.Dot(bodyRenderer.transform.TransformPoint(corner) - transform.position, up));
            }
            scale = 1;
        }
        Vector3 position = headAnchor ? headAnchor.position : transform.position + up * (headHeight * scale);
        barTransform.SetPositionAndRotation(position + up * (headGap + size.y * .5f + offset.y) + right * offset.x,
            viewCamera ? viewCamera.transform.rotation : Quaternion.identity);
        displayedHealthRatio = Mathf.SmoothDamp(displayedHealthRatio, targetHealthRatio, ref drainSpeed, drainDuration);
        if (Mathf.Abs(displayedHealthRatio - targetHealthRatio) < .001f) displayedHealthRatio = targetHealthRatio;
        UpdateFill();
    }

    private void SelectBodyRenderer()
    {
        if (bodyRenderer) return;
        foreach (var renderer in GetComponentsInChildren<SpriteRenderer>(true))
        {
            string label = renderer.name.ToLowerInvariant();
            if (label.Contains("shadow")) continue;
            if (!bodyRenderer) bodyRenderer = renderer;
            if (label == "visual" || label == "body") { bodyRenderer = renderer; break; }
        }
    }

    private void MeasureHead(Vector3 up)
    {
        initialScale = Mathf.Max(.001f, Mathf.Abs(transform.lossyScale.y));
        headHeight = 0;
        if (bodyRenderer && bodyRenderer.sprite)
        {
            // Tight sprite vertices exclude transparent padding. Capture the resting pose
            // once so a raised weapon or a walk frame cannot make the bar jump.
            Vector2[] vertices = bodyRenderer.sprite.vertices;
            restingBounds = new Bounds(vertices.Length > 0 ? (Vector3)vertices[0] : Vector3.zero, Vector3.zero);
            foreach (var vertex in vertices)
            {
                restingBounds.Encapsulate((Vector3)vertex);
            }
            hasSpriteBounds = true;
            anchored = true;
            return;
        }
        var body = GetComponent<Collider2D>();
        if (body)
        {
            Vector3 extent = body.bounds.extents;
            headHeight = Vector3.Dot(body.bounds.center - transform.position, up)
                + Mathf.Abs(up.x) * extent.x + Mathf.Abs(up.y) * extent.y;
        }
        else headHeight = initialScale;
        // An animator may assign its first sprite later in this frame.
        anchored = !bodyRenderer;
    }

    private void CreateVisuals()
    {
        var scene = gameObject.scene;
        if (!SceneRoots.TryGetValue(scene, out var parent) || !parent)
        {
            parent = new GameObject("Enemy health bars").transform;
            SceneManager.MoveGameObjectToScene(parent.gameObject, scene);
            SceneRoots[scene] = parent;
        }
        barTransform = new GameObject(name + " health").transform;
        barTransform.SetParent(parent, false);
        var background = CreateSprite("Background", backgroundColor, backgroundSortingOrder);
        background.transform.localScale = new Vector3(size.x, size.y, 1);
        fillTransform = CreateSprite("Fill", fillColor, fillSortingOrder).transform;
        UpdateFill();
    }

    private SpriteRenderer CreateSprite(string label, Color color, int order)
    {
        var renderer = new GameObject(label).AddComponent<SpriteRenderer>();
        renderer.transform.SetParent(barTransform, false);
        renderer.sprite = GetSolidSprite();
        renderer.color = color;
        renderer.sortingOrder = order;
        return renderer;
    }

    private void UpdateFill()
    {
        float width = size.x * displayedHealthRatio;
        fillTransform.localScale = new Vector3(width, size.y, 1);
        fillTransform.localPosition = new Vector3((width - size.x) * .5f, 0, 0);
    }

    private static Sprite GetSolidSprite()
    {
        if (!solidSprite)
        {
            solidSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f), 1);
            solidSprite.hideFlags = HideFlags.HideAndDontSave;
        }
        return solidSprite;
    }
}
