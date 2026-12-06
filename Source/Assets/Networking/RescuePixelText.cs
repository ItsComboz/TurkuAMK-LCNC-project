using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace HorsingAround.Networking
{
    /// <summary>Original bold block lettering, drawn on an integer screen-pixel grid.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class RescuePixelText : MaskableGraphic
    {
        public float FontSize { get; set; } = 24;
        public string Text
        {
            get => text;
            set
            {
                value ??= "";
                if (text == value) return;
                text = value.ToUpperInvariant(); SetVerticesDirty();
            }
        }
        private string text = "";
        private float lastScale;
        // Seven columns, nine rows. Two-cell stems keep the lettering bold
        // without relying on synthetic SDF weight or a smooth fallback font.
        private static readonly Dictionary<char, string> Glyphs = new()
        {
            ['D']="1111100/1111110/1100011/1100011/1100011/1100011/1100011/1111110/1111100",
            ['E']="1111111/1111111/1100000/1111110/1111110/1100000/1100000/1111111/1111111",
            ['F']="1111111/1111111/1100000/1111110/1111110/1100000/1100000/1100000/1100000",
            ['I']="1111111/1111111/0011100/0011100/0011100/0011100/0011100/1111111/1111111",
            ['L']="1100000/1100000/1100000/1100000/1100000/1100000/1100000/1111111/1111111",
            ['N']="1100011/1110011/1111011/1111011/1101111/1101111/1100111/1100011/1100011",
            ['O']="0111110/1111111/1100011/1100011/1100011/1100011/1100011/1111111/0111110",
            ['R']="1111110/1111111/1100011/1100011/1111110/1111000/1101100/1100110/1100011",
            ['S']="0111111/1111111/1100000/1100000/0111110/0000011/0000011/1111111/1111110",
            ['T']="1111111/1111111/0011100/0011100/0011100/0011100/0011100/0011100/0011100",
            ['V']="1100011/1100011/1100011/1100011/1100011/0110110/0110110/0011100/0001000",
            ['W']="1100011/1100011/1100011/1100011/1101011/1101011/1111111/1110111/1100011",
            ['0']="0111110/1111111/1100011/1100011/1100011/1100011/1100011/1111111/0111110",
            ['1']="0001100/0011100/0111100/0001100/0001100/0001100/0001100/0111111/0111111",
            ['2']="0111110/1111111/1100011/0000011/0001110/0011100/0110000/1111111/1111111",
            ['3']="1111110/1111111/0000011/0000011/0011110/0000011/0000011/1111111/1111110",
            ['4']="1100011/1100011/1100011/1100011/1111111/1111111/0000011/0000011/0000011",
            ['5']="1111111/1111111/1100000/1100000/1111110/0000011/0000011/1111111/1111110",
            ['6']="0111110/1111111/1100000/1100000/1111110/1100011/1100011/1111111/0111110",
            ['7']="1111111/1111111/0000011/0000110/0000110/0001100/0001100/0011000/0011000",
            ['8']="0111110/1111111/1100011/1100011/0111110/1100011/1100011/1111111/0111110",
            ['9']="0111110/1111111/1100011/1100011/0111111/0000011/0000011/1111111/0111110"
        };
        private void LateUpdate()
        {
            float scale = canvas ? canvas.scaleFactor : 1;
            if (Mathf.Approximately(scale, lastScale)) return;
            lastScale = scale; SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); if (text.Length == 0) return;
            Rect rect = rectTransform.rect;
            float scale = Mathf.Max(.01f, canvas ? canvas.scaleFactor : 1);
            int columns = text.Length * 8 - 1;
            float pixels = Mathf.Max(1, Mathf.Min(Mathf.Round(FontSize * scale / 9),
                Mathf.Floor(rect.width * scale / columns), Mathf.Floor(rect.height * scale / 9)));
            float step = pixels / scale;
            float left = Mathf.Round((rect.center.x - columns * step / 2) * scale) / scale;
            float top = Mathf.Round((rect.center.y + 9 * step / 2) * scale) / scale;
            for (int letter = 0; letter < text.Length; letter++)
            {
                if (!Glyphs.TryGetValue(text[letter], out string glyph)) continue;
                for (int row = 0; row < 9; row++)
                    for (int column = 0; column < 7; column++)
                    {
                        if (glyph[row * 8 + column] != '1') continue;
                        float x = left + (letter * 8 + column) * step, y = top - row * step;
                        int start = mesh.currentVertCount;
                        mesh.AddVert(new Vector3(x, y), color, Vector2.zero);
                        mesh.AddVert(new Vector3(x + step, y), color, Vector2.zero);
                        mesh.AddVert(new Vector3(x + step, y - step), color, Vector2.zero);
                        mesh.AddVert(new Vector3(x, y - step), color, Vector2.zero);
                        mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
                    }
            }
        }
    }
}
