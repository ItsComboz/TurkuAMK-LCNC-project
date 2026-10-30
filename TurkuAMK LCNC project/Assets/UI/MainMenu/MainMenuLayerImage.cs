using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Local, border-pinned deformation: no head scaling or whole-tree rotation.</summary>
public sealed class MainMenuLayerImage : Image
{
    private int kind;
    private float sourceX, sourceY, phase;

    public void Configure(int motionKind, float x, float y)
    {
        kind = motionKind;
        sourceX = x;
        sourceY = y;
        SetVerticesDirty();
    }

    public void SetMotion(double time, float strength)
    {
        if (kind != 2 && kind != 4) return;
        phase = (float)Math.Sin(time * Math.PI * 2 / (kind == 2 ? 5.6 : 11)) * strength;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        if ((kind != 2 && kind != 4) || !sprite)
        {
            base.OnPopulateMesh(mesh);
            return;
        }
        mesh.Clear();
        Rect rect = GetPixelAdjustedRect();
        Vector4 uv = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
        const int divisions = 24;
        for (int row = 0; row <= divisions; row++)
        {
            float v = row / (float)divisions;
            for (int col = 0; col <= divisions; col++)
            {
                float u = col / (float)divisions;
                float x = rect.xMin + rect.width * u;
                float y = rect.yMin + rect.height * v;
                float dx = 0, dy = 0;
                if (kind == 2)
                {
                    // Only the chest/vest moves. Head, hands, tool and boots are rigid.
                    float sx = sourceX + rect.width * u;
                    float sy = sourceY + rect.height * (1 - v);
                    float chest = Window(sx, 1167, 1253) * Window(sy, 724, 787);
                    dx = .65f * phase * chest * (sx - 1210) / 43;
                    dy = .5f * phase * chest;
                }
                else
                {
                    float weight = Mathf.Sin(u * Mathf.PI) * Mathf.Sin(v * Mathf.PI);
                    dx = .38f * phase * weight;
                    dy = .12f * phase * weight;
                }
                mesh.AddVert(new Vector3(x + dx, y + dy, 0), color,
                    new Vector2(Mathf.Lerp(uv.x, uv.z, u), Mathf.Lerp(uv.y, uv.w, v)));
                if (row == divisions || col == divisions) continue;
                int index = row * (divisions + 1) + col;
                mesh.AddTriangle(index, index + divisions + 1, index + 1);
                mesh.AddTriangle(index + 1, index + divisions + 1, index + divisions + 2);
            }
        }
    }

    private static float Window(float value, float min, float max)
    {
        if (value <= min || value >= max) return 0;
        return Mathf.Sin((value - min) / (max - min) * Mathf.PI);
    }
}
