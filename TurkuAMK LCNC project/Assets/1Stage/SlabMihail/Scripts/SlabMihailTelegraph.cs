using UnityEngine;

/// <summary>Small runtime-only line renderer used to make Mihail attacks readable.</summary>
public sealed class SlabMihailTelegraph : MonoBehaviour
{
    private LineRenderer line;
    private Material ownedMaterial;

    public static SlabMihailTelegraph Circle(Vector2 center, float radius, Color color, float duration)
    {
        var telegraph = Create(color, duration, 40);
        telegraph.DrawCircle(center, radius);
        return telegraph;
    }

    public static SlabMihailTelegraph Line(Vector2 start, Vector2 end, Color color, float duration)
    {
        var telegraph = Create(color, duration, 2);
        telegraph.line.positionCount = 2;
        telegraph.line.SetPosition(0, start);
        telegraph.line.SetPosition(1, end);
        return telegraph;
    }

    private static SlabMihailTelegraph Create(Color color, float duration, int pointCount)
    {
        var gameObject = new GameObject("Mihail Attack Telegraph");
        var telegraph = gameObject.AddComponent<SlabMihailTelegraph>();
        telegraph.line = gameObject.AddComponent<LineRenderer>();
        telegraph.line.useWorldSpace = true;
        telegraph.line.loop = pointCount > 2;
        telegraph.line.positionCount = pointCount;
        telegraph.line.startWidth = .08f;
        telegraph.line.endWidth = .08f;
        telegraph.line.startColor = color;
        telegraph.line.endColor = color;
        telegraph.ownedMaterial = new Material(Shader.Find("Sprites/Default"));
        telegraph.line.sharedMaterial = telegraph.ownedMaterial;
        telegraph.line.sortingOrder = 20;
        Destroy(gameObject, Mathf.Max(.01f, duration));
        return telegraph;
    }

    private void DrawCircle(Vector2 center, float radius)
    {
        for (int i = 0; i < line.positionCount; i++)
        {
            float angle = i * Mathf.PI * 2f / line.positionCount;
            line.SetPosition(i, center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
        }
    }

    private void OnDestroy() { if (ownedMaterial) Destroy(ownedMaterial); }
}
