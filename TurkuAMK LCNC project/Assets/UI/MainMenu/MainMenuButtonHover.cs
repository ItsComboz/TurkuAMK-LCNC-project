using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Pointer feedback on the artwork, independent of the entrance/layout transform.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(Button))]
public sealed class MainMenuButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private RectTransform visual;
    [SerializeField, Range(1, 1.2f)] private float hoverScale = 1.06f;
    [SerializeField, Min(.01f)] private float smoothingTime = .075f;

    private Button button;
    private bool pointerInside;
    private float currentScale = 1;
    private Texture2D pointerCursor;
    private static MainMenuButtonHover cursorOwner;

    public void Configure(RectTransform artwork)
    {
        visual = artwork;
        button = GetComponent<Button>();
        ResetScale();
    }

    private void OnEnable()
    {
        button = GetComponent<Button>();
        ResetScale();
    }

    private void OnDisable()
    {
        ResetScale();
        if (pointerCursor)
        {
            if (Application.isPlaying) Destroy(pointerCursor);
            else DestroyImmediate(pointerCursor);
        }
        pointerCursor = null;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        pointerInside = true;
        UpdateCursor();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        pointerInside = false;
        UpdateCursor();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) ReleaseCursor();
    }

    private void LateUpdate() => AdvanceHover(Time.unscaledDeltaTime);

    public void AdvanceHover(float deltaSeconds)
    {
        UpdateCursor();
        if (!visual || !button) return;
        float target = pointerInside && button.IsInteractable() ? hoverScale : 1;
        float blend = 1 - Mathf.Exp(-Mathf.Max(0, deltaSeconds) / Mathf.Max(.01f, smoothingTime));
        currentScale = Mathf.Lerp(currentScale, target, blend);
        if (Mathf.Abs(currentScale - target) < .0001f) currentScale = target;
        visual.localScale = Vector3.one * currentScale;
    }

    private void ResetScale()
    {
        ReleaseCursor();
        pointerInside = false;
        currentScale = 1;
        if (visual) visual.localScale = Vector3.one;
    }

    private void UpdateCursor()
    {
        if (!Application.isPlaying) return;
        if (!pointerInside || !button || !button.IsActive() || !button.IsInteractable() ||
            !Application.isFocused || SceneTransition.IsTransitioning)
        {
            ReleaseCursor();
            return;
        }
        if (cursorOwner == this) return;
        if (!pointerCursor) pointerCursor = CreatePointerCursor();
        Cursor.SetCursor(pointerCursor, new Vector2(10, 1), CursorMode.Auto);
        cursorOwner = this;
    }

    private void ReleaseCursor()
    {
        if (cursorOwner != this) return;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        cursorOwner = null;
    }

    private static Texture2D CreatePointerCursor()
    {
        // Small pixel-art hand; Unity needs a readable RGBA32 texture for a hardware cursor.
        string[] rows =
        {
            "",
            "         ###",
            "        #...#",
            "        #...#",
            "        #...#",
            "        #...#",
            "        #...#",
            "        #...#",
            "        #...####",
            "        #...#...####",
            "        #...#...#...###",
            "        #...#...#...#..#",
            "        #..............#",
            "   ###  #..............#",
            "  #...###..............#",
            "  #....................#",
            "   #...................#",
            "    #..................#",
            "     #.................#",
            "      #................#",
            "       #..............#",
            "        #.............#",
            "         #...........#",
            "         #...........#",
            "         #############"
        };
        var pixels = new Color32[32 * 32];
        for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                if (rows[y][x] != ' ')
                    pixels[(31 - y) * 32 + x] = rows[y][x] == '#'
                        ? new Color32(24, 24, 24, 255) : new Color32(255, 255, 255, 255);
        var texture = new Texture2D(32, 32, TextureFormat.RGBA32, false)
        {
            name = "Menu hand cursor",
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }
}
