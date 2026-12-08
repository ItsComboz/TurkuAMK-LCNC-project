using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using HorsingAround.Networking.Editor;

public static class CoopArtImportValidation
{
    private static readonly string[] Paths = {
        "Assets/Player/Indicators/P1.png", "Assets/Player/Indicators/P2.png",
        "Assets/MainMenu/P2PSetupAssets/LobbyTitle.png", "Assets/MainMenu/P2PSetupAssets/LobbyWaitTitle.png",
        "Assets/MainMenu/P2PSetupAssets/ReadyUpButton.png", "Assets/MainMenu/P2PSetupAssets/LeaveLobbyButton.png" };
    public static void Run()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned clone only");
        var ids = Paths.Select(SpriteId).ToArray();
        var pngs = Paths.Select(File.ReadAllBytes).ToArray();
        var originalMetadata = Paths.Select(p => File.ReadAllBytes(p + ".meta")).ToArray();
        try
        {
            CoopLobbyArtImporter.Prepare(); Check(ids, pngs);
            var metadata = Paths.Select(p => File.ReadAllText(p + ".meta")).ToArray();
            CoopLobbyArtImporter.Prepare(); Check(ids, pngs);
            for (int i = 0; i < Paths.Length; i++)
                if (metadata[i] != File.ReadAllText(Paths[i] + ".meta")) throw new Exception("Repeated preparation changes metadata: " + Paths[i]);
        }
        finally
        {
            for (int i = 0; i < Paths.Length; i++)
            {
                File.WriteAllBytes(Paths[i] + ".meta", originalMetadata[i]);
                AssetDatabase.ImportAsset(Paths[i], ImportAssetOptions.ForceUpdate);
            }
        }
        Debug.Log("COOP_ART_IMPORT_PASS: all six UI sprite IDs, source PNGs and repeated-import metadata remain stable.");
    }
    private static string SpriteId(string path)
    {
        var sprite = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().OrderByDescending(s => s.rect.width * s.rect.height).First();
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sprite, out string guid, out long id); return guid + ":" + id;
    }
    private static void Check(string[] ids, byte[][] pngs)
    {
        for (int i = 0; i < Paths.Length; i++)
            if (ids[i] != SpriteId(Paths[i]) || !pngs[i].SequenceEqual(File.ReadAllBytes(Paths[i]))) throw new Exception("Import changed sprite identity or source pixels: " + Paths[i]);
    }
}
