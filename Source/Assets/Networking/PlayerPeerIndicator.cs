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
        [Tooltip("Helmet height in the unified 128 px body, independent of raised weapons and attack canvas bounds.")]
        [SerializeField, Min(0)] private float helmetHeight = .86f;
        private NetworkEntity entity;
        private SpriteRenderer character;
        private RectTransform root, marker;
        private Canvas canvas;
        private Material material;
        private Vector3 headAnchor;
        private CanvasGroup visibility;
        private float soloFade = -1;
        private StageExit victoryExit;
        public void Initialize(NetworkEntity value, NetworkCatalog assets)
        {
            entity = value; var animator = GetComponent<PlayerAnimator>(); character = animator?.Renderer;
            if (!character) character = GetComponentInChildren<SpriteRenderer>();
            // The helmet anchor is independent of swing/death canvas bounds.
            if (animator) headAnchor = transform.InverseTransformPoint(animator.BodyPointToWorld(new Vector2(0, helmetHeight)));
            else if (character) headAnchor = transform.InverseTransformPoint(character.transform.TransformPoint(new Vector3(0, helmetHeight, 0)));
            var sprite = value.NetworkId == 1 ? assets.PlayerOneIndicator : assets.PlayerTwoIndicator;
            root = new GameObject("Peer indicator " + value.NetworkId, typeof(RectTransform), typeof(Canvas)).GetComponent<RectTransform>();
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root.gameObject, gameObject.scene);
            canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 90;
            visibility = root.gameObject.AddComponent<CanvasGroup>(); visibility.blocksRaycasts = false;
            marker = new GameObject("P" + value.NetworkId, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            marker.SetParent(root, false);
            marker.anchorMin = marker.anchorMax = marker.pivot = Vector2.zero;
            var image = marker.GetComponent<Image>(); image.sprite = sprite; image.preserveAspect = true; image.raycastTarget = false;
            if (assets.MenuPixelMaterial) { material = new Material(assets.MenuPixelMaterial); image.material = material; }
            marker.sizeDelta = new Vector2(screenWidth, screenWidth * sprite.rect.height / sprite.rect.width);
        }
        private void LateUpdate()
        {
            if (!root) return;
            var manager = NetworkManager.Instance;
            if (!manager)
            {
                if (soloFade < 0) soloFade = Time.unscaledTime;
                visibility.alpha = 1 - Mathf.SmoothStep(0, 1, (Time.unscaledTime - soloFade) / .25f);
                if (visibility.alpha <= 0) Destroy(this);
                return;
            }
            if (!entity) return;
            var camera = Camera.main;
            bool visible = manager && !manager.Lobby.LocalInLobby && !manager.Lobby.State.IsPresent(entity.OwnerId)
                && entity.State.Alive && camera && character && gameObject.activeInHierarchy;
            if (visible && PlayerDeathSequence.IsWinning)
            {
                if (!victoryExit) foreach (var exit in FindObjectsByType<StageExit>(FindObjectsSortMode.None))
                    if (exit.gameObject.scene == gameObject.scene) { victoryExit = exit; break; }
                if (victoryExit && victoryExit.CoversPeerMarker(entity.PresentationPosition)) visible = false;
            }
            canvas.enabled = visible;
            if (!visible) return;
            visibility.alpha = character.color.a;
            Vector3 head = transform.TransformPoint(headAnchor) + entity.PresentationOffset;
            Vector3 point = camera.WorldToViewportPoint(head);
            canvas.enabled = point.z > 0 && point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;
            float scale = Mathf.Clamp(root.rect.height / 1080f, .65f, 1.6f);
            marker.localScale = Vector3.one * scale;
            marker.anchoredPosition = new Vector2(Mathf.Round(point.x * root.rect.width - screenWidth * scale / 2), Mathf.Round(point.y * root.rect.height + gap * scale));
            if (material) material.SetFloat("_PixelSize", GamePixelGridSettings.GetHudScreenPixelSize(Screen.width, Screen.height));
        }
        private void OnDisable() { if (canvas) canvas.enabled = false; }
        private void OnDestroy() { if (root) Destroy(root.gameObject); if (material) Destroy(material); }
    }
}
