using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Open hand on hover, closed hand throughout a pointer press and drag.</summary>
[DisallowMultipleComponent]
public sealed class VolumeHandleCursor : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    public bool IsGrabbing => pressed;

    private Slider slider;
    private MasterVolumeControl owner;
    private bool inside, pressed;
    private Texture2D grabCursor, grabbingCursor;
    private Texture2D activeCursor;

    public void Configure(Slider target, MasterVolumeControl control) { slider = target; owner = control; }
    public void OnPointerEnter(PointerEventData eventData) { inside = true; UpdateCursor(); }
    public void OnPointerExit(PointerEventData eventData) { inside = false; UpdateCursor(); }
    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || !slider || !slider.IsInteractable()) return;
        pressed = true;
        slider.OnPointerDown(eventData);
        UpdateCursor();
    }
    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        pressed = false;
        if (slider) slider.OnPointerUp(eventData);
        if (owner) owner.FlushSettings();
        UpdateCursor();
    }
    private void LateUpdate() => UpdateCursor();
    private void UpdateCursor()
    {
        if ((!inside && !pressed) || !slider || !slider.IsActive() || !slider.IsInteractable() || !Application.isFocused)
        {
            UIHoverCursorState.Release(this);
            return;
        }
        if (!grabCursor) grabCursor = CreateHand(false);
        if (!grabbingCursor) grabbingCursor = CreateHand(true);
        var target = pressed ? grabbingCursor : grabCursor;
        if (activeCursor == target && UIHoverCursorState.IsOwnedBy(this)) return;
        UIHoverCursorState.Set(this, target, new Vector2(16, 16));
        activeCursor = target;
    }

    private static Texture2D CreateHand(bool closed)
    {
        string[] rows = closed ? new[]
        {
            "", "", "", "", "", "", "", "       ### ### ###",
            "      #...#...#...###", "      #...#...#...#..#", "      #.............#",
            "      #.............#", "   ####.............#", "  #...#.............#",
            "  #.................#", "  #.................#", "   #................#",
            "   #................#", "    #..............#", "     #.............#",
            "      #...........#", "      #...........#", "      #############"
        } : new[]
        {
            "", "", "           ###", "       ### #...####", "      #...##...#...#",
            "      #...##...#...####", "      #...##...#...#..#", "      #...##...#...#..#",
            "      #...##...#...#..#", "      #...##...#...#..#", "      #..............#",
            "      #..............#", "   ####..............#", "  #...#..............#",
            "  #..................#", "   #.................#", "    #................#",
            "     #...............#", "      #.............#", "      #.............#",
            "       #...........#", "       #...........#", "       #############"
        };
        var pixels = new Color32[32 * 32];
        for (int y = 0; y < rows.Length; y++)
        for (int x = 0; x < rows[y].Length; x++)
            if (rows[y][x] != ' ') pixels[(31 - y) * 32 + x] = rows[y][x] == '#'
                ? new Color32(28, 23, 18, 255) : new Color32(255, 248, 225, 255);
        var texture = new Texture2D(32, 32, TextureFormat.RGBA32, false)
        {
            name = closed ? "Volume grabbing cursor" : "Volume grab cursor",
            hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels); texture.Apply(false, false);
        return texture;
    }

    private void OnApplicationFocus(bool focused)
    {
        if (focused) return;
        inside = pressed = false;
        UIHoverCursorState.Release(this);
        if (owner) owner.FlushSettings();
    }
    private void OnDisable()
    {
        inside = pressed = false;
        UIHoverCursorState.Release(this);
        if (grabCursor) Destroy(grabCursor);
        if (grabbingCursor) Destroy(grabbingCursor);
        grabCursor = grabbingCursor = activeCursor = null;
    }
}
