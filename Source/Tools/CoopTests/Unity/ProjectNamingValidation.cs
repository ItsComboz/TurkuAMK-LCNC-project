using System;
using System.IO;
using HorsingAround.Networking.Editor;
using UnityEditor;
using UnityEngine;

public static class ProjectNamingValidation
{
    [Serializable] private sealed class Entry { public string Path; public string Guid; }
    [Serializable] private sealed class Audit { public Entry[] Entries; }

    public static void Run()
    {
        if (!Application.dataPath.Contains("LCNC-MergeVerification-")) throw new Exception("Owned validation clone only");
        var args = Environment.GetCommandLineArgs(); int index = Array.IndexOf(args, "-namingAudit");
        if (index < 0) throw new Exception("Missing pre-migration GUID snapshot");
        var audit = JsonUtility.FromJson<Audit>(File.ReadAllText(args[index + 1]));
        foreach (var entry in audit.Entries)
        {
            if (AssetDatabase.AssetPathToGUID(entry.Path) != entry.Guid)
                throw new Exception("Asset GUID changed or asset disappeared: " + entry.Path);
        }
        int prefabs = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!prefab) throw new Exception("Unreadable prefab: " + path);
            foreach (var node in prefab.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(node.gameObject) != 0)
                    throw new Exception("Missing script on " + path + ": " + node.name);
            prefabs++;
        }
        NetworkCatalogBuilder.Rebuild();
        Debug.Log($"PROJECT_NAMING_PASS: {audit.Entries.Length} original asset GUIDs preserved; {prefabs} prefabs load without missing scripts; co-op catalog rebuilt");
    }
}
