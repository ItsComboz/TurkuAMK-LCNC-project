using UnityEngine;

/// <summary>Outward safety margin in world units, including rotated/non-uniformly scaled props.</summary>
public static class GroundFootprintUtility
{
    public static Vector2[] Expand(Transform frame, Vector2[] points, float margin)
    {
        if (margin <= 0 || points.Length < 3) return points;
        var world = new Vector2[points.Length];
        float area = 0;
        for (int i=0;i<points.Length;i++) world[i] = frame.TransformPoint(points[i]);
        for (int i=0;i<world.Length;i++)
        {
            var a=world[i]-world[0];var b=world[(i+1)%world.Length]-world[0];area += a.x*b.y-b.x*a.y;
        }
        float sign = area >= 0 ? 1 : -1;
        var expanded = new Vector2[points.Length];
        for (int i=0;i<world.Length;i++)
        {
            Vector2 previous = (world[i]-world[(i+world.Length-1)%world.Length]).normalized;
            Vector2 next = (world[(i+1)%world.Length]-world[i]).normalized;
            Vector2 first = new Vector2(previous.y,-previous.x)*sign;
            Vector2 second = new Vector2(next.y,-next.x)*sign;
            Vector2 offset = (first+second)*(margin/Mathf.Max(.1f,1+Vector2.Dot(first,second)));
            offset = Vector2.ClampMagnitude(offset,margin*2.5f);
            expanded[i] = frame.InverseTransformPoint(world[i]+offset);
        }
        return expanded;
    }
}
