using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace HorsingAround.Networking.Editor
{
    /// <summary>One clean sprite per UI asset. Original PNGs are kept intact.</summary>
    public static class CoopLobbyArtImporter
    {
        [MenuItem("Tools/Horsing Around/Prepare Co-op Lobby Artwork")]
        public static void Prepare()
        {
            var factories = new SpriteDataProviderFactories(); factories.Init();
            foreach (string file in new[] { "Assets/Player/Indicators/P1.png", "Assets/Player/Indicators/P2.png",
                "Assets/MainMenu/P2PSetupAssets/LobbyTitle.png", "Assets/MainMenu/P2PSetupAssets/LobbyWaitTitle.png",
                "Assets/MainMenu/P2PSetupAssets/ReadyUpButton.png", "Assets/MainMenu/P2PSetupAssets/LeaveLobbyButton.png" })
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(file);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Multiple;
                importer.mipmapEnabled = false; importer.filterMode = FilterMode.Point;
                importer.wrapMode = TextureWrapMode.Clamp; importer.npotScale = TextureImporterNPOTScale.None;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.alphaIsTransparency = true; importer.maxTextureSize = 4096;
                foreach (string platform in new[] { "Standalone", "Android", "iPhone" }) importer.ClearPlatformTextureSettings(platform);
                // Decode the original only for the import rectangle. No raster edits.
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                ImageConversion.LoadImage(texture, File.ReadAllBytes(file));
                Rect bounds = MainArtworkBounds(texture);
                UnityEngine.Object.DestroyImmediate(texture);
                var provider = factories.GetSpriteEditorDataProviderFromObject(importer);
                if (provider == null) throw new InvalidOperationException("Sprite data provider missing: " + file);
                provider.InitSpriteEditorDataProvider();
                // Keep the existing name AND GUID: replacing SpriteMetaData
                // minted fresh local IDs and invalidated serialized catalogs.
                var primary = provider.GetSpriteRects().OrderByDescending(r => r.rect.width * r.rect.height).FirstOrDefault();
                if (primary == null) primary = new SpriteRect { name = Path.GetFileNameWithoutExtension(file) + "_0", spriteID = GUID.Generate() };
                primary.rect = bounds; primary.alignment = SpriteAlignment.Center; primary.pivot = Vector2.one * .5f;
                provider.SetSpriteRects(new[] { primary });
                var names = provider.GetDataProvider<ISpriteNameFileIdDataProvider>();
                if (names != null)
                    names.SetNameFileIdPairs(names.GetNameFileIdPairs().Where(p => p.name != primary.name)
                        .Concat(new[] { new SpriteNameFileIdPair(primary.name, primary.spriteID) }).ToArray());
                provider.Apply();
                importer.spritePixelsPerUnit = 128;
                importer.SaveAndReimport();
            }
        }
        private static Rect MainArtworkBounds(Texture2D texture)
        {
            var pixels = texture.GetPixels32(); int width = texture.width, height = texture.height;
            var visited = new bool[pixels.Length]; var groups = new List<(int Count, int MinX, int MinY, int MaxX, int MaxY)>();
            var queue = new Queue<int>(); int largest = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (visited[i] || pixels[i].a < 24) continue;
                visited[i] = true; queue.Enqueue(i); int count = 0, minX = width, minY = height, maxX = 0, maxY = 0;
                while (queue.Count > 0)
                {
                    int at = queue.Dequeue(), x = at % width, y = at / width; count++;
                    minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                    Visit(x - 1, y); Visit(x + 1, y); Visit(x, y - 1); Visit(x, y + 1);
                }
                largest = Math.Max(largest, count); groups.Add((count, minX, minY, maxX, maxY));
            }
            int left = width, bottom = height, right = 0, top = 0;
            foreach (var group in groups)
                if (group.Count >= Math.Max(12, largest / 200))
                { left = Math.Min(left, group.MinX); bottom = Math.Min(bottom, group.MinY); right = Math.Max(right, group.MaxX); top = Math.Max(top, group.MaxY); }
            return Rect.MinMaxRect(Math.Max(0, left - 2), Math.Max(0, bottom - 2), Math.Min(width, right + 3), Math.Min(height, top + 3));
            void Visit(int x, int y)
            {
                if (x < 0 || y < 0 || x >= width || y >= height) return;
                int at = y * width + x;
                if (visited[at] || pixels[at].a < 24) return;
                visited[at] = true; queue.Enqueue(at);
            }
        }
    }
}
