using UnityEngine;
using UnityEngine.UI;

namespace HorsingAround.Networking
{
    /// <summary>A small screen-facing marker, positioned above the animated helmet.</summary>
    [DefaultExecutionOrder(20000), DisallowMultipleComponent]
    public sealed class PlayerPeerIndicator : MonoBehaviour
    {
        [SerializeField, Min(8)] private float screenWidth = 44;
        [SerializeField, Min(0)] private float gap = 7;
        private NetworkEntity entity;
        private SpriteRenderer character;
        private RectTransform root, marker;
        private Canvas canvas;
        private Material material;
        public void Initialize(NetworkEntity value, NetworkCatalog assets)
        {
            entity = value; character = GetComponent<PlayerAnimator>()?.Renderer;
            if (!character) character = GetComponentInChildren<SpriteRenderer>();
            var sprite = value.NetworkId == 1 ? assets.PlayerOneIndicator : assets.PlayerTwoIndicator;
            root = new GameObject("Peer indicator " + value.NetworkId, typeof(RectTransform), typeof(Canvas)).GetComponent<RectTransform>();
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root.gameObject, gameObject.scene);
            canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 90;
            marker = new GameObject("P" + value.NetworkId, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            marker.SetParent(root, false);
            marker.anchorMin = marker.anchorMax = marker.pivot = Vector2.zero;
            var image = marker.GetComponent<Image>(); image.sprite = sprite; image.preserveAspect = true; image.raycastTarget = false;
            if (assets.MenuPixelMaterial) { material = new Material(assets.MenuPixelMaterial); image.material = material; }
            marker.sizeDelta = new Vector2(screenWidth, screenWidth * sprite.rect.height / sprite.rect.width);
        }
        private void LateUpdate()
        {
            if (!root || !entity) return;
            var manager = NetworkManager.Instance;
            var camera = Camera.main;
            bool visible = manager && !manager.Lobby.LocalInLobby && !manager.Lobby.State.IsPresent(entity.OwnerId)
                && entity.State.Alive && camera && character && gameObject.activeInHierarchy;
            canvas.enabled = visible;
            if (!visible) return;
            Vector3 head = new Vector3(character.bounds.center.x, character.bounds.max.y, character.bounds.center.z);
            Vector3 point = camera.WorldToViewportPoint(head);
            canvas.enabled = point.z > 0 && point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;
            float scale = Mathf.Clamp(root.rect.height / 1080f, .65f, 1.6f);
            marker.localScale = Vector3.one * scale;
            marker.anchoredPosition = new Vector2(Mathf.Round(point.x * root.rect.width - screenWidth * scale / 2), Mathf.Round(point.y * root.rect.height + gap * scale));
            if (material) material.SetFloat("_PixelSize", Mathf.Max(1, root.rect.height / 720f));
        }
        private void OnDisable() { if (canvas) canvas.enabled = false; }
        private void OnDestroy() { if (root) Destroy(root.gameObject); if (material) Destroy(material); }
    }
}
