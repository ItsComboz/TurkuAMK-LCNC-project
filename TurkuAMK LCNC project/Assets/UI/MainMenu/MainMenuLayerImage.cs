using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Local, border-pinned deformation: no head scaling or whole-tree rotation.</summary>
public sealed class MainMenuLayerImage : Image
{
    private int kind;
    private float sourceX, sourceY, phase, vibrationX, vibrationY;

    public void Configure(int motionKind, float x, float y)
    {
        kind = motionKind;
        sourceX = x;
        sourceY = y;
        SetVerticesDirty();
    }

    public void SetMotion(double time, float strength)
    {
        if (kind != 2 && kind != 3 && kind != 4) return;
        phase = (float)Math.Sin(time * Math.PI * 2 / (kind == 2 ? 5.6 : 11)) * strength;
        if (kind == 3)
        {
            vibrationX = .16f * (float)Math.Sin(time * Math.PI * 2 / .18) * strength;
            vibrationY = .18f * (float)Math.Sin(time * Math.PI * 2 / .09) * strength;
        }
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        // Image accounts for transparent sprite padding when pairing positions
        // with GetOuterUV. Subdivide that quad rather than stretching its UVs
        // over the full RectTransform (which enlarges a trimmed chest patch).
        base.OnPopulateMesh(mesh);
        if ((kind != 2 && kind != 3 && kind != 4) || !sprite)
            return;
        if (mesh.currentVertCount != 4) return;
        UIVertex bottomLeft = default;
        UIVertex topRight = default;
        mesh.PopulateUIVertex(ref bottomLeft, 0);
        mesh.PopulateUIVertex(ref topRight, 2);
        mesh.Clear();
        Rect rect = GetPixelAdjustedRect();
        const int divisions = 24;
        for (int row = 0; row <= divisions; row++)
        {
            float v = row / (float)divisions;
            for (int col = 0; col <= divisions; col++)
            {
                float u = col / (float)divisions;
                float x = Mathf.Lerp(bottomLeft.position.x, topRight.position.x, u);
                float y = Mathf.Lerp(bottomLeft.position.y, topRight.position.y, v);
                float dx = 0, dy = 0;
                if (kind == 2)
                {
                    // Only the chest/vest moves. Head, hands, tool and boots are rigid.
                    float sx = sourceX + (x - rect.xMin) / rect.width * sprite.rect.width;
                    float sy = sourceY + (rect.yMax - y) / rect.height * sprite.rect.height;
                    float chest = Window(sx, 1167, 1253) * Window(sy, 724, 787);
                    dx = .65f * phase * chest * (sx - 1210) / 43;
                    dy = .5f * phase * chest;
                }
                else
                {
                    // Zero displacement and slope at the boundary prevent patch-edge seams.
                    float weight = Mathf.Sin(u * Mathf.PI) * Mathf.Sin(v * Mathf.PI);
                    weight *= weight;
                    dx = (kind == 3 ? vibrationX : .38f * phase) * weight;
                    dy = (kind == 3 ? vibrationY : .12f * phase) * weight;
                }
                mesh.AddVert(new Vector3(x + dx, y + dy, 0), bottomLeft.color,
                    new Vector2(Mathf.Lerp(bottomLeft.uv0.x, topRight.uv0.x, u),
                        Mathf.Lerp(bottomLeft.uv0.y, topRight.uv0.y, v)));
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
        float weight = Mathf.Sin((value - min) / (max - min) * Mathf.PI);
        return weight * weight;
    }
}
