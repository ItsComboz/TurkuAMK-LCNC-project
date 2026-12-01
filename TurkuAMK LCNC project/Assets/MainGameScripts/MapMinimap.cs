using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>HUD minimap that projects generated map locations into a UI rectangle.</summary>
[DisallowMultipleComponent]
public sealed class MapMinimap : MonoBehaviour
{
    [Header("Collected item rooms")]
    [SerializeField] private Color collectedRoomColor = new Color(.45f, .45f, .45f, 1);

    private RectTransform mapRect;
    private MapGenerationLogic map;
    private Sprite specialRoomIcon;
    private Sprite southEastAreaIcon;
    private Sprite playerIcon;
    private Vector2 iconSize;
    private Color specialRoomColor;
    private Color southEastAreaColor;
    private Material collectedRoomMaterial;
    private readonly List<RectTransform> specialRoomMarkers = new List<RectTransform>();
    private readonly List<RectTransform> playerMarkers = new List<RectTransform>();
    private readonly List<PlayerHealthFunctionality> players = new List<PlayerHealthFunctionality>();
    private RectTransform southEastMarker;
    private SlabMihailMovement boss;
    private bool hadBoss;
    private float nextBossSearch;
    private float nextMapSearch;
    private float nextPlayerSearch;
    private int lastSpecialRoomCount = -1;

    public void Configure(Vector2 size, Vector2 position, Vector2 anchor, Sprite background,
        Color backgroundColor, Sprite specialIcon, Color specialColor, Sprite southEastIcon,
        Color southEastColor, Sprite playerMarkerIcon, Vector2 markerSize, Color collectedColor, Material artworkMaterial)
    {
        var rect = (RectTransform)transform;
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;

        var image = GetComponent<Image>() ?? gameObject.AddComponent<Image>();
        image.sprite = background;
        image.color = backgroundColor;
        image.preserveAspect = false;
        image.raycastTarget = false;

        specialRoomIcon = specialIcon;
        southEastAreaIcon = southEastIcon;
        playerIcon = playerMarkerIcon;
        specialRoomColor = specialColor;
        collectedRoomColor = collectedColor;
        if (artworkMaterial)
        {
            collectedRoomMaterial = new Material(artworkMaterial) { hideFlags = HideFlags.HideAndDontSave };
            collectedRoomMaterial.SetFloat("_Saturation", 0);
            collectedRoomMaterial.SetFloat("_PixelSize", 1);
            collectedRoomMaterial.SetFloat("_OutlineWidth", 0);
        }
        southEastAreaColor = southEastColor;
        iconSize = markerSize;
        mapRect = rect;
        southEastMarker = CreateMarker("South East Area", southEastAreaIcon, southEastAreaColor);
        southEastMarker.sizeDelta = iconSize;
    }

    private void LateUpdate()
    {
        if (!mapRect) return;
        if (!map && Time.unscaledTime >= nextMapSearch)
        {
            nextMapSearch = Time.unscaledTime + .25f;
            map = FindAnyObjectByType<MapGenerationLogic>();
        }
        if (!map) return;

        EnsureSpecialMarkers();
        for (int i = 0; i < specialRoomMarkers.Count; i++)
        {
            SetMarkerPosition(specialRoomMarkers[i], map.SpecialRoomPositions[i]);
            bool collected = map.IsSpecialRoomCollected(i);
            var image = specialRoomMarkers[i].GetComponent<Image>();
            image.color = collected ? collectedRoomColor : specialRoomColor;
            image.material = collected ? collectedRoomMaterial : null;
        }

        RefreshPlayers();
        for (int i = 0; i < playerMarkers.Count; i++)
            SetMarkerPosition(playerMarkers[i], players[i].transform.position);

        if (southEastMarker)
        {
            if(!boss && Time.unscaledTime>=nextBossSearch)
            {
                nextBossSearch=Time.unscaledTime+.25f;boss=FindAnyObjectByType<SlabMihailMovement>();
                if(boss)hadBoss=true;
            }
            southEastMarker.gameObject.SetActive(southEastAreaIcon && (!hadBoss || (boss && !boss.IsDead)));
            if (southEastAreaIcon)
                SetMarkerPosition(southEastMarker,boss ? boss.transform.position : map.SouthEastAreaPosition);
        }
    }

    private void RefreshPlayers()
    {
        if (Time.unscaledTime < nextPlayerSearch) return;
        nextPlayerSearch = Time.unscaledTime + .15f;

        PlayerHealthFunctionality[] found = FindObjectsByType<PlayerHealthFunctionality>();
        bool changed = found.Length != players.Count;
        if (!changed)
        {
            for (int i = 0; i < found.Length; i++)
                if (!players.Contains(found[i])) { changed = true; break; }
        }
        if (!changed) return;

        players.Clear();
        players.AddRange(found);
        foreach (RectTransform marker in playerMarkers)
            Destroy(marker.gameObject);
        playerMarkers.Clear();
        for (int i = 0; i < players.Count; i++)
        {
            RectTransform marker = CreateMarker("Player", playerIcon, Color.white);
            marker.sizeDelta = iconSize;
            marker.gameObject.SetActive(playerIcon);
            playerMarkers.Add(marker);
        }
    }

    private void EnsureSpecialMarkers()
    {
        int count = map.SpecialRoomPositions.Count;
        if (count == lastSpecialRoomCount) return;
        lastSpecialRoomCount = count;

        foreach (RectTransform marker in specialRoomMarkers)
            Destroy(marker.gameObject);
        specialRoomMarkers.Clear();
        for (int i = 0; i < count; i++)
        {
            RectTransform marker = CreateMarker("Special Room", specialRoomIcon, specialRoomColor);
            marker.sizeDelta = iconSize;
            marker.gameObject.SetActive(specialRoomIcon);
            specialRoomMarkers.Add(marker);
        }
    }

    private RectTransform CreateMarker(string label, Sprite sprite, Color color)
    {
        var image = new GameObject(label, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(transform, false);
        image.sprite = sprite;
        image.color = color;
        image.preserveAspect = true;
        image.raycastTarget = false;
        RectTransform rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.pivot = new Vector2(.5f, .5f);
        return rect;
    }

    private void SetMarkerPosition(RectTransform marker, Vector3 worldPosition)
    {
        Vector2 normalized = map.GetMapNormalizedPosition(worldPosition);
        Vector2 halfMarker = marker.sizeDelta * .5f;
        Vector2 size = mapRect.rect.size;
        Vector2 inset = new Vector2(Mathf.Clamp01(halfMarker.x / Mathf.Max(1, size.x)),
            Mathf.Clamp01(halfMarker.y / Mathf.Max(1, size.y)));
        marker.anchorMin = marker.anchorMax = new Vector2(
            Mathf.Lerp(inset.x, 1 - inset.x, normalized.x), Mathf.Lerp(inset.y, 1 - inset.y, normalized.y));
        marker.anchoredPosition = Vector2.zero;
    }

    private void OnDestroy()
    {
        if (!collectedRoomMaterial) return;
        if (Application.isPlaying) Destroy(collectedRoomMaterial);
        else DestroyImmediate(collectedRoomMaterial);
    }
}
