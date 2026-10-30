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
        phase = (float)Math.Sin(time * Math.PI * 2 / (kind == 2 ? 3.6 : 11)) * strength;
        if (kind == 3)
        {
            vibrationX = .45f * (float)Math.Sin(time * Math.PI * 2 / .24) * strength;
            vibrationY = .3375f * (float)Math.Sin(time * Math.PI * 2 / .16) * strength;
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
                    // The chest, forearms and held tool share the breathing phase.
                    // Head and boots stay fixed; the hammer head translates rigidly.
                    float sx = sourceX + (x - rect.xMin) / rect.width * sprite.rect.width;
                    float sy = sourceY + (rect.yMax - y) / rect.height * sprite.rect.height;
                    // Carry the vest's seams and hem with the chest, rather than
                    // moving only the flat orange center of the texture.
                    float chest = Window(sx, 1162, 1261, 16) * Window(sy, 720, 790, 14);
                    float leftArm = Window(sx, 1145, 1220, 12) * Window(sy, 712, 793, 16);
                    float rightArm = Window(sx, 1236, 1296, 12) * Window(sy, 720, 790, 12);
                    float shaft = Mathf.SmoothStep(0, 1, (sx - 1188) / 16) * Window(sy, 724, 796, 8);
                    float hammerHead = Mathf.SmoothStep(0, 1, (sx - 1290) / 16);
                    float tool = Mathf.Max(shaft, hammerHead);
                    float held = Mathf.Max(tool, Mathf.Max(leftArm, rightArm));
                    float weight = Mathf.Max(chest, held);
                    dx = phase * (.375f * weight + .2f * chest * (sx - 1210) / 49 * (1 - held));
                    dy = phase * weight;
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

    private static float Window(float value, float min, float max, float feather)
    {
        if (value <= min || value >= max) return 0;
        return Mathf.SmoothStep(0, 1, Mathf.Min((value - min) / feather, (max - value) / feather));
    }
}
