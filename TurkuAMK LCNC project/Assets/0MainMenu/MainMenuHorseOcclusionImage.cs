using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

/// <summary>Redraw the original foreground horse over P2, without a rectangular background plate.</summary>
public sealed class MainMenuHorseOcclusionImage : Image
{
    // Original artwork coordinates, matching build_menu_background.py's horse outline.
    // Only the draw mesh is clipped; no artwork pixels or source PNGs are modified.
    private static readonly Vector2[] Outline = {
        new(1148,835),new(1148,810),new(1159,790),new(1156,775),new(1149,759),
        new(1152,739),new(1166,712),new(1179,699),new(1174,688),new(1182,678),new(1190,674),
        new(1191,663),new(1204,657),new(1210,642),new(1227,634),new(1242,637),new(1247,651),
        new(1257,656),new(1260,669),new(1251,675),new(1255,683),new(1268,688),new(1278,691),
        new(1279,702),new(1269,708),new(1258,708),new(1258,728),new(1265,738),new(1277,742),
        new(1285,750),new(1314,744),new(1314,718),new(1330,711),new(1350,712),new(1356,737),
        new(1362,750),new(1362,773),new(1344,779),new(1326,770),new(1324,759),new(1286,767),
        new(1270,777),new(1258,775),new(1256,794),new(1266,808),new(1270,831),new(1262,838),
        new(1231,836),new(1226,830),new(1223,813),new(1216,799),new(1207,790),new(1197,807),
        new(1196,831),new(1190,838)
    };
    private static readonly int[] Triangles = Triangulate();
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear(); if (!sprite) return;
        Rect rect = GetPixelAdjustedRect(); Vector4 uv = DataUtility.GetOuterUV(sprite);
        foreach (var point in Outline)
        {
            float u = point.x / 1672f, v = 1 - point.y / 941f;
            mesh.AddVert(new Vector3(rect.xMin + rect.width * u, rect.yMin + rect.height * v), color,
                new Vector2(Mathf.Lerp(uv.x, uv.z, u), Mathf.Lerp(uv.y, uv.w, v)));
        }
        for (int i = 0; i < Triangles.Length; i += 3) mesh.AddTriangle(Triangles[i], Triangles[i+1], Triangles[i+2]);
    }
    private static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
    private static int[] Triangulate()
    {
        var remaining = new List<int>(); var output = new List<int>(); float area = 0;
        for (int i = 0; i < Outline.Length; i++) { remaining.Add(i); var a = Outline[i]; var b = Outline[(i+1)%Outline.Length]; area += a.x*b.y-b.x*a.y; }
        if (area < 0) remaining.Reverse();
        while (remaining.Count > 3)
        {
            bool clipped = false;
            for (int i = 0; i < remaining.Count; i++)
            {
                int a = remaining[(i+remaining.Count-1)%remaining.Count], b = remaining[i], c = remaining[(i+1)%remaining.Count];
                if (Cross(Outline[a], Outline[b], Outline[c]) <= 0) continue;
                bool contains = false;
                foreach (int p in remaining)
                    if (p != a && p != b && p != c && Cross(Outline[a],Outline[b],Outline[p]) >= 0
                        && Cross(Outline[b],Outline[c],Outline[p]) >= 0 && Cross(Outline[c],Outline[a],Outline[p]) >= 0)
                    { contains = true; break; }
                if (contains) continue;
                output.Add(a); output.Add(b); output.Add(c); remaining.RemoveAt(i); clipped = true; break;
            }
            if (!clipped) throw new InvalidOperationException("Foreground horse outline must be a simple polygon.");
        }
        output.AddRange(remaining); return output.ToArray();
    }
}
