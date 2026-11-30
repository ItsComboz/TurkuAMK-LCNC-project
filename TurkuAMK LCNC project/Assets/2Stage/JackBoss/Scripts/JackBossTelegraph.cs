using UnityEngine;

public sealed class JackBossTelegraph : MonoBehaviour
{
    private LineRenderer line;

    public static JackBossTelegraph Radial(Vector2 center, float radius, int rayCount,
        Color color, float duration)
    {
        var telegraph = Create(Mathf.Max(1, rayCount) * 2, color, duration);
        for (int i = 0; i < rayCount; i++)
        {
            float angle = i * Mathf.PI * 2f / rayCount;
            Vector2 end = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            telegraph.line.SetPosition(i * 2, center);
            telegraph.line.SetPosition(i * 2 + 1, end);
        }
        return telegraph;
    }

    public static JackBossTelegraph Line(Vector2 start, Vector2 end, Color color, float duration)
    {
        var telegraph = Create(2, color, duration);
        telegraph.line.SetPosition(0, start);
        telegraph.line.SetPosition(1, end);
        return telegraph;
    }

    private static JackBossTelegraph Create(int pointCount, Color color, float duration)
    {
        var gameObject = new GameObject("Jack Boss Telegraph");
        var telegraph = gameObject.AddComponent<JackBossTelegraph>();
        telegraph.line = gameObject.AddComponent<LineRenderer>();
        telegraph.line.positionCount = pointCount;
        telegraph.line.useWorldSpace = true;
        telegraph.line.startWidth = .06f;
        telegraph.line.endWidth = .06f;
        telegraph.line.startColor = color;
        telegraph.line.endColor = color;
        telegraph.line.material = new Material(Shader.Find("Sprites/Default"));
        telegraph.line.sortingOrder = 20;
        Destroy(gameObject, Mathf.Max(.01f, duration));
        return telegraph;
    }
}
