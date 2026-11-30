using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>HUD minimap that projects generated map locations into a UI rectangle.</summary>
[DisallowMultipleComponent]
public sealed class MapMinimap : MonoBehaviour
{
    private RectTransform mapRect;
    private MapGenerationLogic map;
    private Sprite specialRoomIcon;
    private Sprite southEastAreaIcon;
    private Sprite playerIcon;
    private Vector2 iconSize;
    private Color specialRoomColor;
    private Color southEastAreaColor;
    private readonly List<RectTransform> specialRoomMarkers = new List<RectTransform>();
    private readonly List<RectTransform> playerMarkers = new List<RectTransform>();
    private readonly List<PlayerHealthFunctionality> players = new List<PlayerHealthFunctionality>();
    private RectTransform southEastMarker;
    private float nextMapSearch;
    private float nextPlayerSearch;
    private int lastSpecialRoomCount = -1;

    public void Configure(Vector2 size, Vector2 position, Vector2 anchor, Sprite background,
        Color backgroundColor, Sprite specialIcon, Color specialColor, Sprite southEastIcon,
        Color southEastColor, Sprite playerMarkerIcon, Vector2 markerSize)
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
            SetMarkerPosition(specialRoomMarkers[i], map.SpecialRoomPositions[i]);

        RefreshPlayers();
        for (int i = 0; i < playerMarkers.Count; i++)
            SetMarkerPosition(playerMarkers[i], players[i].transform.position);

        if (southEastMarker)
        {
            southEastMarker.gameObject.SetActive(southEastAreaIcon);
            if (southEastAreaIcon)
                SetMarkerPosition(southEastMarker, map.SouthEastAreaPosition);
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
        marker.anchorMin = marker.anchorMax = normalized;
        marker.anchoredPosition = Vector2.zero;
    }
}
