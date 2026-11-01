using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Text-selection cursor for editable and read-only signature fields.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(TMP_InputField))]
public sealed class UIInputFieldCursor : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private TMP_InputField field;
    private Texture2D cursor;
    private bool pointerInside;

    private void OnEnable() => field = GetComponent<TMP_InputField>();
    public void OnPointerEnter(PointerEventData eventData) { pointerInside = true; UpdateCursor(); }
    public void OnPointerExit(PointerEventData eventData) { pointerInside = false; UpdateCursor(); }
    private void LateUpdate() => UpdateCursor();
    private void OnApplicationFocus(bool focused) { if (!focused) UIHoverCursorState.Release(this); }

    private void UpdateCursor()
    {
        if (!Application.isPlaying) return;
        if (!pointerInside || !field || !field.IsActive() || !field.IsInteractable() ||
            !Application.isFocused || SceneTransition.IsTransitioning)
        {
            UIHoverCursorState.Release(this);
            return;
        }
        if (UIHoverCursorState.IsOwnedBy(this)) return;
        if (!cursor) cursor = CreateCursor();
        UIHoverCursorState.Set(this, cursor, new Vector2(15.5f, 15.5f));
    }

    private static Texture2D CreateCursor()
    {
        const int size = 32;
        var mask = new bool[size * size];
        for (int y = 5; y <= 26; y++)
            for (int x = 15; x <= 16; x++) mask[y * size + x] = true;
        foreach (int y in new[] { 5, 6, 25, 26 })
            for (int x = 10; x <= 21; x++) mask[y * size + x] = true;
        var pixels = new Color32[size * size];
        for (int y = 1; y < size - 1; y++)
            for (int x = 1; x < size - 1; x++)
            {
                bool border = false;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++) border |= mask[(y + dy) * size + x + dx];
                if (border) pixels[(size - 1 - y) * size + x] = mask[y * size + x]
                    ? new Color32(40, 30, 24, 255) : new Color32(255, 250, 240, 255);
            }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "Signature text cursor", hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }

    private void OnDisable()
    {
        pointerInside = false;
        UIHoverCursorState.Release(this);
        if (cursor)
        {
            if (Application.isPlaying) Destroy(cursor);
            else DestroyImmediate(cursor);
        }
        cursor = null;
    }
}

internal static class UIHoverCursorState
{
    private static Object owner;
    public static bool IsOwnedBy(Object candidate) => owner == candidate;
    public static void Set(Object candidate, Texture2D texture, Vector2 hotspot)
    {
        Cursor.SetCursor(texture, hotspot, CursorMode.Auto);
        owner = candidate;
    }
    public static void Release(Object candidate)
    {
        if (owner != candidate) return;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        owner = null;
    }
}
