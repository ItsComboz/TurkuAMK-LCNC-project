using System;
using UnityEngine;

namespace HorsingAround.Networking
{
    /// <summary>Build-time stable asset IDs. No AssetDatabase or asset-name guesses in the player.</summary>
    public sealed class NetworkCatalog : ScriptableObject
    {
        [Serializable] public sealed class PrefabEntry { public string Id; public GameObject Prefab; }
        public string ContentHash;
        public Sprite[] Sprites;
        public Material[] Materials;
        public PrefabEntry[] Prefabs;
        public GameObject Player;
        public Sprite PlayerOneIndicator, PlayerTwoIndicator;
        public Shader TransitionBlur;
        public Sprite LobbyTitle, LobbyWaitTitle, ReadyButton, LeaveLobbyButton, LobbyHorse;
        public Material MenuPixelMaterial;
        public int SpriteId(Sprite sprite)
        {
            if (!sprite || Sprites == null) return 0;
            int index = Array.IndexOf(Sprites, sprite);
            if (index >= 0) return index + 1;
            // Full-Rect runtime copies (Mihail's ground target) share the same
            // asset texture and rect, even though their instance IDs differ.
            for (int i = 0; i < Sprites.Length; i++) if (Sprites[i] && Sprites[i].texture == sprite.texture && Sprites[i].rect == sprite.rect) return i + 1;
            return 0;
        }
        public Sprite Sprite(int id) => id > 0 && Sprites != null && id <= Sprites.Length ? Sprites[id - 1] : null;
        public int MaterialId(Material material)
        {
            if (!material || Materials == null) return 0;
            for (int i = 0; i < Materials.Length; i++)
                if (Materials[i] == material || (Materials[i] && Materials[i].shader == material.shader && material.name.Replace(" (Instance)", "") == Materials[i].name)) return i + 1;
            // Corpse fades clone their material with a descriptive runtime
            // name. A unique shader match is still an unambiguous asset ID.
            int match = 0;
            for (int i = 0; i < Materials.Length; i++)
                if (Materials[i] && Materials[i].shader == material.shader)
                { if (match != 0) return 0; match = i + 1; }
            return match;
        }
        public Material Material(int id) => id > 0 && Materials != null && id <= Materials.Length ? Materials[id - 1] : null;
        public string PrefabId(GameObject instance)
        {
            string name = instance.name.Replace("(Clone)", "").Trim();
            if (Prefabs != null) foreach (var entry in Prefabs) if (entry.Prefab && entry.Prefab.name == name) return entry.Id;
            return null;
        }
        public GameObject Prefab(string id)
        {
            if (Prefabs != null) foreach (var entry in Prefabs) if (entry.Id == id) return entry.Prefab;
            return null;
        }
    }
}
