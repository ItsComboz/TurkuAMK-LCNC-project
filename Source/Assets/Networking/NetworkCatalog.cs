using System;
using System.Collections.Generic;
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
        public AudioClip[] AudioClips;
        public PrefabEntry[] Prefabs;
        public GameObject Player;
        public Sprite PlayerOneIndicator, PlayerTwoIndicator;
        public Shader TransitionBlur;
        public Sprite LobbyTitle, LobbyWaitTitle, ReadyButton, LeaveLobbyButton, LobbyHorse;
        public Material MenuPixelMaterial;
        [NonSerialized] private Dictionary<Sprite, int> spriteIds;
        [NonSerialized] private Dictionary<Material, int> materialIds;
        [NonSerialized] private Dictionary<AudioClip, int> audioIds;
        private void OnEnable() { spriteIds = null; materialIds = null; audioIds = null; }
        private void EnsureLookups()
        {
            if (spriteIds != null) return;
            spriteIds = new Dictionary<Sprite, int>(); materialIds = new Dictionary<Material, int>(); audioIds = new Dictionary<AudioClip, int>();
            if (Sprites != null) for (int i = 0; i < Sprites.Length; i++)
                if (Sprites[i] && !spriteIds.ContainsKey(Sprites[i])) spriteIds.Add(Sprites[i], i + 1);
            if (Materials != null) for (int i = 0; i < Materials.Length; i++)
                if (Materials[i] && !materialIds.ContainsKey(Materials[i])) materialIds.Add(Materials[i], i + 1);
            if (AudioClips != null) for (int i = 0; i < AudioClips.Length; i++)
                if (AudioClips[i] && !audioIds.ContainsKey(AudioClips[i])) audioIds.Add(AudioClips[i], i + 1);
        }
        public int AudioId(AudioClip clip) { EnsureLookups(); return clip && audioIds.TryGetValue(clip, out int id) ? id : 0; }
        public AudioClip Audio(int id) => id > 0 && AudioClips != null && id <= AudioClips.Length ? AudioClips[id - 1] : null;
        public int SpriteId(Sprite sprite)
        {
            if (!sprite || Sprites == null) return 0;
            EnsureLookups();
            if (spriteIds.TryGetValue(sprite, out int id)) return id;
            // Full-Rect runtime copies (Mihail's ground target) share the same
            // asset texture and rect, even though their instance IDs differ.
            for (int i = 0; i < Sprites.Length; i++) if (Sprites[i] && Sprites[i].texture == sprite.texture && Sprites[i].rect == sprite.rect)
            { if (spriteIds.Count < Sprites.Length + 4096) spriteIds[sprite] = i + 1; return i + 1; }
            return 0;
        }
        public Sprite Sprite(int id) => id > 0 && Sprites != null && id <= Sprites.Length ? Sprites[id - 1] : null;
        public int MaterialId(Material material)
        {
            if (!material || Materials == null) return 0;
            EnsureLookups();
            if (materialIds.TryGetValue(material, out int id)) return id;
            string assetName = material.name.Replace(" (Instance)", "");
            for (int i = 0; i < Materials.Length; i++)
                if (Materials[i] && Materials[i].shader == material.shader && assetName == Materials[i].name)
                { if (materialIds.Count < Materials.Length + 4096) materialIds[material] = i + 1; return i + 1; }
            // Corpse fades clone their material with a descriptive runtime
            // name. A unique shader match is still an unambiguous asset ID.
            int match = 0;
            for (int i = 0; i < Materials.Length; i++)
                if (Materials[i] && Materials[i].shader == material.shader)
                { if (match != 0) return 0; match = i + 1; }
            if (match != 0 && materialIds.Count < Materials.Length + 4096) materialIds[material] = match;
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
        public int PrefabIndex(string id)
        {
            if (Prefabs != null) for (int i = 0; i < Prefabs.Length; i++) if (Prefabs[i].Id == id) return i + 1;
            return 0;
        }
        public GameObject Prefab(int index) => index > 0 && Prefabs != null && index <= Prefabs.Length ? Prefabs[index - 1].Prefab : null;
    }
}
