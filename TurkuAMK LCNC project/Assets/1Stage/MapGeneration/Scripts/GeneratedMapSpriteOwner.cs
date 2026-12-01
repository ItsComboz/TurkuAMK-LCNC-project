using System.Collections.Generic;
using UnityEngine;

/// <summary>Releases runtime fence crops when their generated map is removed.</summary>
[DisallowMultipleComponent]
public sealed class GeneratedMapSpriteOwner : MonoBehaviour
{
    private readonly List<Sprite> sprites = new List<Sprite>();
    public void Own(Sprite sprite) => sprites.Add(sprite);
    private void OnDestroy()
    {
        foreach (var sprite in sprites)
            if (sprite) Destroy(sprite);
    }
}
