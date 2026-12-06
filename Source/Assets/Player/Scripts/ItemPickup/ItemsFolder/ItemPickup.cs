using System.Collections.Generic;
using System.Text;
using UnityEngine;

[System.Flags]
public enum ItemEffectType
{
    None = 0,
    StatBoost = 1 << 0,
    ProjectileWeapon = 1 << 1,
    FireDamage = 1 << 2,
    PoisonDamage = 1 << 3
}

[RequireComponent(typeof(Collider2D), typeof(SpriteRenderer))]
public sealed class ItemPickup : MonoBehaviour
{
    private static Sprite defaultSprite;

    [Header("Local pickup sound")]
    [SerializeField] private AudioClip pickupSound;
    [SerializeField, Range(0, 1)] private float pickupVolume = .32f;
    [SerializeField, Min(0)] private float pickupSoundStart;
    [SerializeField, Min(.05f)] private float pickupSoundDuration = 1.4f;
    [SerializeField, Min(.05f), Tooltip("Maximum visible length in world units during pickup. Keep small objects smaller than tools; aspect ratio is preserved.")]
    private float pickupVisualMaxSize = .6f;

    [SerializeField] private ItemEffectType effects = ItemEffectType.StatBoost;
    [SerializeField, Min(0), Tooltip("Attack damage added when picked up. Set to 0 when the item should only grant other stats.")]
    private int damageBonus = 5;
    [SerializeField, Tooltip("Movement speed added when picked up. Negative values slow the player down, but never below the player's minimum movement speed.")]
    private float movementSpeedBonus = 1f;
    [SerializeField, Tooltip("Max health added when picked up. Can be 0 or negative, but the player's max health cannot go below 1.")]
    private float maxHealthBonus = 25f;
    [SerializeField] private bool healAddedMaxHealth = true;
    [SerializeField, Min(0f)] private float healingBonus;
    [SerializeField, Min(0f), Tooltip("LifeSteal percentage of damage dealt. LifeSteal pickups add their percentages together.")]
    private float lifeStealPercent;
    [SerializeField, Range(1f, 1.25f), Tooltip("Permanent player size multiplier. 1 leaves size unchanged.")]
    private float growthMultiplier = 1f;
    [SerializeField] private GameObject projectilePrefab;
    [SerializeField, Min(0.1f)] private float projectileSpeed = 8f;
    [SerializeField, Min(0f), Tooltip("Set to 0 for a permanent projectile weapon.")]
    private float projectileDuration;
    [SerializeField, Min(1)] private int fireDamagePerTick = 5;
    [SerializeField, Min(0.01f)] private float fireTickInterval = 0.5f;
    [SerializeField, Min(0.01f)] private float fireEffectDuration = 3f;
    [SerializeField] private ParticleSystem fireEffectParticles;
    [SerializeField, Min(1)] private int poisonDamagePerTick = 5;
    [SerializeField, Min(0.01f)] private float poisonTickInterval = 0.5f;
    [SerializeField, Min(0.01f)] private float poisonEffectDuration = 3f;
    [SerializeField] private ParticleSystem poisonEffectParticles;
    [SerializeField, Tooltip("Name shown on the item preview. If empty, the pickup prefab name is used.")]
    private string itemDisplayName;
    [SerializeField, Min(0.1f), Tooltip("World-space distance at which the preview sign appears.")]
    private float previewProximityRadius = 2.5f;
    [SerializeField, Min(0), Tooltip("Small exit-distance tolerance prevents the local card flickering at the proximity boundary.")]
    private float previewExitPadding = .15f;
    [SerializeField, Tooltip("Optional sign prefab. Uses Resources/ItemPreviewSign when left empty.")]
    private GameObject previewSignPrefab;
    [SerializeField, Min(0.1f), Tooltip("World-space sign footprint, also used to avoid covering players and leaving the camera view.")]
    private Vector2 previewSignFootprint = new Vector2(2.6f, 1.3f);
    [SerializeField, Min(0f)] private float previewSignSpacing = 0.15f;
    [SerializeField, Header("Preview Sign Font Sizes"), Min(0.1f), Tooltip("Maximum font size for the item name.")]
    private float previewTitleFontSize = 3.2f;
    [SerializeField, Min(0.1f), Tooltip("Minimum auto-fit font size for the item name.")]
    private float previewTitleMinFontSize = 1.2f;
    [SerializeField, Min(0.1f), Tooltip("Maximum font size for the effect description.")]
    private float previewEffectsFontSize = 2.2f;
    [SerializeField, Min(0.1f), Tooltip("Minimum auto-fit font size for the effect description.")]
    private float previewEffectsMinFontSize = 0.8f;

    public event System.Action<ItemPickup> Collected;

    private bool collected;
    private Collider2D pickupCollider;
    private Collider2D pedestalFootprint;
    private SpriteRenderer pedestalRenderer;
    private Transform previewProximity;
    private readonly Dictionary<ItemSystem, int> nearbyPlayers = new Dictionary<ItemSystem, int>();
    private readonly List<ItemSystem> stalePlayers = new List<ItemSystem>();
    private ItemPreviewSign previewSign;
    private bool previewContentInitialized;
    private bool previewSignUnavailable;
    private string previewName;
    private string previewDescription;
    private bool previewRequested;

    private void Reset()
    {
        GetComponent<Collider2D>().isTrigger = true;
    }

    private void Awake()
    {
        pickupCollider = GetComponent<Collider2D>();
        if (!pickupCollider.isTrigger)
        {
            Debug.LogError("Item pickup colliders must have Is Trigger enabled.", this);
            enabled = false;
            return;
        }

        SpriteRenderer spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer.sprite == null)
        {
            if (defaultSprite == null)
            {
                defaultSprite = Sprite.Create(
                    Texture2D.whiteTexture,
                    new Rect(0f, 0f, 1f, 1f),
                    new Vector2(0.5f, 0.5f),
                    1f);
            }

            spriteRenderer.sprite = defaultSprite;
        }

        spriteRenderer.sortingOrder = Mathf.Max(spriteRenderer.sortingOrder, 1);

        GameObject sensorObject = new GameObject("Item Preview Proximity");
        previewProximity = sensorObject.transform;
        PlacePreviewSensor(transform, transform.position);
        CircleCollider2D sensorCollider = sensorObject.AddComponent<CircleCollider2D>();
        sensorCollider.isTrigger = true;
        sensorCollider.radius = Mathf.Max(0.1f, previewProximityRadius);
        sensorObject.AddComponent<ItemPreviewProximity>().Initialize(this);
    }

    public void ConfigureForPedestal(Collider2D footprint, SpriteRenderer container)
    {
        pedestalFootprint = footprint;
        pedestalRenderer = container;
        // The separate ground sensor owns collection. Keep the visual item's
        // arbitrary sprite bounds from collecting through a tall hurtbox.
        if (pickupCollider) pickupCollider.enabled = false;
        if (footprint && previewProximity) PlacePreviewSensor(footprint.transform, footprint.bounds.center);
    }

    private void PlacePreviewSensor(Transform parent, Vector3 center)
    {
        previewProximity.SetParent(parent, false);
        Vector3 parentScale = parent.lossyScale;
        previewProximity.localScale = new Vector3(
            1f / Mathf.Max(Mathf.Abs(parentScale.x), 0.0001f),
            1f / Mathf.Max(Mathf.Abs(parentScale.y), 0.0001f),
            1f);
        previewProximity.position = center;
    }

    private void Update()
    {
        RemoveDestroyedPlayers();
        if (collected || !LocalPlayerIsNearby())
        {
            SetPreviewVisible(false);
            if (previewSign && previewSign.IsVisible) PositionPreviewSign();
            return;
        }

        if (!EnsurePreviewContent()) return;
        SetPreviewVisible(true);
        PositionPreviewSign();
    }

    private bool EnsurePreviewContent()
    {
        EnsurePreviewSign();
        if (!previewSign) return false;
        if (!previewContentInitialized)
        {
            previewName = GetDisplayName();
            previewDescription = GetEffectDescription();
            previewSign.SetContent(
                previewName,
                previewDescription,
                GetPreviewSignFootprint(),
                previewTitleFontSize,
                previewTitleMinFontSize,
                previewEffectsFontSize,
                previewEffectsMinFontSize);
            previewContentInitialized = true;
        }
        return true;
    }

    private void OnDestroy()
    {
        if (previewProximity && !previewProximity.IsChildOf(transform)) Destroy(previewProximity.gameObject);
        if (previewSign != null)
        {
            previewSign.HideAndDestroy();
        }
    }

    private void OnDisable()
    {
        SetPreviewVisible(false);
        nearbyPlayers.Clear();
    }

    private bool LocalPlayerIsNearby()
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && (!network.IsRunning || network.IsLeaving || network.Lobby.LocalInLobby || !network.LocalPlayer)) return false;
        float radius = Mathf.Max(.1f, previewProximityRadius) + (previewRequested ? previewExitPadding : 0);
        Vector3 center = previewProximity ? previewProximity.position : transform.position;
        foreach (var player in nearbyPlayers.Keys)
        {
            if (!player || !player.isActiveAndEnabled) continue;
            if (network)
            {
                if (network.LocalPlayer.gameObject != player.gameObject || !network.LocalPlayer.IsOwner) continue;
            }
            else if (player.TryGetComponent<HorsingAround.Networking.NetworkEntity>(out _)) continue;
            var health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0) continue;
            if (((Vector2)(player.transform.position - center)).sqrMagnitude <= radius * radius) return true;
        }
        return false;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (collected || pedestalFootprint)
        {
            return;
        }

        ItemSystem itemSystem = other.GetComponentInParent<ItemSystem>();
        if (itemSystem == null)
        {
            if (other.CompareTag("Player"))
            {
                Debug.LogError("Player is missing an ItemSystem component.", other);
            }

            return;
        }

        TryCollect(itemSystem);
    }

    public bool TryCollect(ItemSystem itemSystem)
    {
        if (collected || !itemSystem || PlayerDeathSequence.IsWinning) return false;
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.World.RequestPickup(this, itemSystem)) return false;
        if (!network && itemSystem.TryGetComponent<PlayerPickupPresentation>(out var previousPickup) && previousPickup.IsHolding) return false;
        const ItemEffectType supportedEffects =
            ItemEffectType.StatBoost | ItemEffectType.ProjectileWeapon
            | ItemEffectType.FireDamage | ItemEffectType.PoisonDamage;
        if (effects == ItemEffectType.None || (effects & ~supportedEffects) != 0)
        {
            Debug.LogError("Select at least one supported item effect.", this);
            return false;
        }

        if ((effects & ItemEffectType.ProjectileWeapon) != 0
            && (projectilePrefab == null
                || projectilePrefab.GetComponent<ItemProjectile>() == null
                || projectileSpeed <= 0f
                || projectileDuration < 0f))
        {
            Debug.LogError("Projectile weapon effects require a valid projectile prefab and positive speed.", this);
            return false;
        }

        if ((effects & ItemEffectType.FireDamage) != 0
            && (fireDamagePerTick <= 0 || fireTickInterval <= 0f || fireEffectDuration <= 0f))
        {
            Debug.LogError("Fire damage, tick interval, and effect duration must all be positive.", this);
            return false;
        }

        if ((effects & ItemEffectType.PoisonDamage) != 0
            && (poisonDamagePerTick <= 0 || poisonTickInterval <= 0f || poisonEffectDuration <= 0f))
        {
            Debug.LogError("Poison damage, tick interval, and effect duration must all be positive.", this);
            return false;
        }

        if ((effects & ItemEffectType.StatBoost) != 0
            && !IsStatBoostConfigurationValid())
        {
            Debug.LogError("Stat boost effects require positive damage; movement speed and max health bonuses must be finite.", this);
            return false;
        }

        if ((effects & ItemEffectType.StatBoost) != 0 && !ApplyStatBoost(itemSystem))
        {
            return false;
        }

        if ((effects & ItemEffectType.ProjectileWeapon) != 0
            && !itemSystem.EquipProjectileWeapon(
                projectilePrefab,
                projectileSpeed,
                projectileDuration))
        {
            return false;
        }

        if ((effects & ItemEffectType.FireDamage) != 0
            && !itemSystem.EquipFireDamage(
                fireDamagePerTick,
                fireTickInterval,
                fireEffectDuration,
                fireEffectParticles))
        {
            return false;
        }

        if ((effects & ItemEffectType.PoisonDamage) != 0
            && !itemSystem.EquipPoisonDamage(
                poisonDamagePerTick,
                poisonTickInterval,
                poisonEffectDuration,
                poisonEffectParticles))
        {
            return false;
        }

        if (growthMultiplier > 1f) itemSystem.Grow(growthMultiplier);
        collected = true;
        // Replicated collection also runs on the other peer. Only the player
        // receiving the item hears the pickup, and only after it succeeds.
        bool locallyOwned = !network || (network.LocalPlayer && network.LocalPlayer.gameObject == itemSystem.gameObject);
        var presentation = itemSystem.GetComponent<PlayerPickupPresentation>();
        if (!presentation) presentation = itemSystem.gameObject.AddComponent<PlayerPickupPresentation>();
        if (locallyOwned && itemSystem.isActiveAndEnabled)
            ItemPickupSound.Play(pickupSound, pickupVolume, pickupSoundStart, pickupSoundDuration);
        ItemPreviewSign collectedCard = null;
        if (locallyOwned && itemSystem.isActiveAndEnabled && EnsurePreviewContent())
        {
            // This card belongs only to the collector. Keep its existing world
            // placement after the real/networked pickup has been destroyed.
            nearbyPlayers.TryAdd(itemSystem, 1);
            PositionPreviewSign();
            collectedCard = previewSign;
            previewSign = null;
        }
        var image = GetComponent<SpriteRenderer>();
        presentation.Present(image, locallyOwned, collectedCard, pickupVisualMaxSize);
        if (image) image.enabled = false;
        Collected?.Invoke(this);
        if (pickupCollider) pickupCollider.enabled = false;
        Destroy(gameObject);
        return true;
    }

    private bool IsStatBoostConfigurationValid()
    {
        return damageBonus >= 0
            && !float.IsNaN(movementSpeedBonus)
            && !float.IsInfinity(movementSpeedBonus)
            && !float.IsNaN(maxHealthBonus)
            && !float.IsInfinity(maxHealthBonus)
            && healingBonus >= 0
            && lifeStealPercent >= 0f
            && !float.IsNaN(lifeStealPercent)
            && !float.IsInfinity(lifeStealPercent);
    }

    private bool ApplyStatBoost(ItemSystem itemSystem)
    {
        return itemSystem.ApplyStatBoosts(
            damageBonus,
            movementSpeedBonus,
            maxHealthBonus,
            healAddedMaxHealth,
            healingBonus,
            lifeStealPercent);
    }

    public void RegisterPreviewPlayer(ItemSystem player, bool entered)
    {
        if (player == null || collected)
        {
            return;
        }

        if (entered)
        {
            nearbyPlayers.TryGetValue(player, out int overlapCount);
            nearbyPlayers[player] = overlapCount + 1;
            return;
        }

        if (!nearbyPlayers.TryGetValue(player, out int currentCount))
        {
            return;
        }

        if (currentCount <= 1)
        {
            nearbyPlayers.Remove(player);
        }
        else
        {
            nearbyPlayers[player] = currentCount - 1;
        }
    }

    private void EnsurePreviewSign()
    {
        if (previewSign != null || previewSignUnavailable)
        {
            return;
        }

        GameObject prefab = previewSignPrefab != null
            ? previewSignPrefab
            : Resources.Load<GameObject>("ItemPreviewSign");
        if (prefab == null)
        {
            Debug.LogError("Assign a preview sign prefab or provide Resources/ItemPreviewSign.prefab.", this);
            previewSignUnavailable = true;
            return;
        }

        GameObject instance = Instantiate(prefab);
        previewSign = instance.GetComponent<ItemPreviewSign>();
        if (previewSign == null)
        {
            Debug.LogError("The item preview sign prefab needs an ItemPreviewSign component.", instance);
            Destroy(instance);
            previewSignUnavailable = true;
            return;
        }

        previewSign.SetVisible(false, true);
    }

    private void SetPreviewVisible(bool visible)
    {
        previewRequested = visible;
        if (previewSign)
        {
            if (visible && !previewSign.gameObject.activeSelf) previewSign.gameObject.SetActive(true);
            previewSign.SetVisible(visible);
        }
    }

    private string GetDisplayName()
    {
        if (!string.IsNullOrWhiteSpace(itemDisplayName))
        {
            return itemDisplayName.Trim();
        }

        string fallbackName = gameObject.name.Replace("(Clone)", string.Empty).Trim();
        if (fallbackName.EndsWith("Pickup"))
        {
            fallbackName = fallbackName.Substring(0, fallbackName.Length - "Pickup".Length).Trim();
        }

        return string.IsNullOrWhiteSpace(fallbackName) ? "Item" : fallbackName;
    }

    private string GetEffectDescription()
    {
        var description = new StringBuilder();
        if ((effects & ItemEffectType.StatBoost) != 0)
        {
            AppendEffect(description, $"Damage +{damageBonus}");
            AppendEffect(description, $"Movement speed {(movementSpeedBonus >= 0f ? "+" : string.Empty)}{movementSpeedBonus:0.##}");
            AppendEffect(description, $"Max health {(maxHealthBonus >= 0f ? "+" : string.Empty)}{maxHealthBonus:0.##}{(healAddedMaxHealth && maxHealthBonus > 0f ? " (healed)" : string.Empty)}");
            if (healingBonus > 0f)
            {
                AppendEffect(description, $"Heal {healingBonus:0.##} health");
            }

            if (lifeStealPercent > 0f)
            {
                AppendEffect(description, $"Life steal {lifeStealPercent:0.##}%");
            }
        }

        if ((effects & ItemEffectType.ProjectileWeapon) != 0)
        {
            string duration = projectileDuration <= 0f
                ? "permanent"
                : $"{projectileDuration:0.##}s";
            AppendEffect(
                description,
                $"Adds projectile on attack (player attack damage, speed {projectileSpeed:0.##}, {duration})");
        }

        if ((effects & ItemEffectType.FireDamage) != 0)
        {
            AppendEffect(
                description,
                $"Fire: {fireDamagePerTick} damage every {fireTickInterval:0.##}s for {fireEffectDuration:0.##}s");
        }

        if ((effects & ItemEffectType.PoisonDamage) != 0)
        {
            AppendEffect(
                description,
                $"Poison: {poisonDamagePerTick} damage every {poisonTickInterval:0.##}s for {poisonEffectDuration:0.##}s");
        }

        return description.ToString();
    }

    private static void AppendEffect(StringBuilder description, string effect)
    {
        if (description.Length > 0)
        {
            description.Append('\n');
        }

        description.Append(effect);
    }

    private void RemoveDestroyedPlayers()
    {
        stalePlayers.Clear();
        foreach (ItemSystem player in nearbyPlayers.Keys)
        {
            if (player == null)
            {
                stalePlayers.Add(player);
            }
        }

        foreach (ItemSystem player in stalePlayers)
        {
            nearbyPlayers.Remove(player);
        }
    }

    private void PositionPreviewSign()
    {
        Camera camera = Camera.main;
        Bounds visualBounds = pedestalRenderer ? pedestalRenderer.bounds : pickupCollider ? pickupCollider.bounds : new Bounds(transform.position,Vector3.one);
        Vector3 center = visualBounds.center;
        Vector3 cameraRight = camera != null ? camera.transform.right : Vector3.right;
        Vector3 cameraUp = camera != null ? camera.transform.up : Vector3.up;
        float itemHalfWidth = visualBounds.extents.x;
        float itemHalfHeight = visualBounds.extents.y;
        Vector2 footprint = GetPreviewSignFootprint();
        float spacing = Mathf.Max(0f, previewSignSpacing);

        Vector3[] candidates =
        {
            center + cameraUp * (itemHalfHeight + spacing + footprint.y * 0.5f),
            center - cameraRight * (itemHalfWidth + spacing + footprint.x * 0.5f),
            center + cameraRight * (itemHalfWidth + spacing + footprint.x * 0.5f)
        };

        int selectedCandidate = 0;
        int fewestPlayerOverlaps = int.MaxValue;
        bool foundClearOnScreenCandidate = false;
        for (int i = 0; i < candidates.Length; i++)
        {
            Rect signRect = GetScreenRect(camera, candidates[i], footprint);
            if (camera != null && !IsFullyOnScreen(signRect))
            {
                continue;
            }

            int playerOverlaps = CountPlayerOverlaps(camera, signRect);
            if (playerOverlaps == 0)
            {
                selectedCandidate = i;
                foundClearOnScreenCandidate = true;
                break;
            }

            if (playerOverlaps < fewestPlayerOverlaps)
            {
                fewestPlayerOverlaps = playerOverlaps;
                selectedCandidate = i;
            }
        }

        if (!foundClearOnScreenCandidate && camera != null && fewestPlayerOverlaps == int.MaxValue)
        {
            selectedCandidate = 0;
            candidates[selectedCandidate] = ClampToCamera(camera, candidates[selectedCandidate], footprint);
        }

        previewSign.transform.SetPositionAndRotation(
            candidates[selectedCandidate],
            camera != null ? camera.transform.rotation : transform.rotation);
    }

    private Vector2 GetPreviewSignFootprint()
    {
        if (previewContentInitialized && previewSign && Camera.main)
            return previewSign.GetWorldFootprint(Camera.main);
        return new Vector2(
            Mathf.Max(0.1f, previewSignFootprint.x),
            Mathf.Max(0.1f, previewSignFootprint.y));
    }

    private static Vector3 ClampToCamera(Camera camera, Vector3 center, Vector2 size)
    {
        Rect rect = GetScreenRect(camera, center, size);
        Vector3 viewportCenter = camera.WorldToViewportPoint(center);
        const float edgePadding = 0.015f;
        float minX = rect.width * 0.5f + edgePadding;
        float maxX = 1f - minX;
        float minY = rect.height * 0.5f + edgePadding;
        float maxY = 1f - minY;

        viewportCenter.x = minX > maxX ? 0.5f : Mathf.Clamp(viewportCenter.x, minX, maxX);
        viewportCenter.y = minY > maxY ? 0.5f : Mathf.Clamp(viewportCenter.y, minY, maxY);
        return camera.ViewportToWorldPoint(viewportCenter);
    }

    private int CountPlayerOverlaps(Camera camera, Rect signRect)
    {
        int count = 0;
        foreach (ItemSystem player in nearbyPlayers.Keys)
        {
            if (player == null)
            {
                continue;
            }

            Collider2D playerCollider = player.GetComponent<Collider2D>();
            Vector2 playerSize = playerCollider != null
                ? new Vector2(playerCollider.bounds.size.x, playerCollider.bounds.size.y)
                : new Vector2(0.6f, 1f);
            Vector3 playerCenter = playerCollider != null
                ? playerCollider.bounds.center
                : player.transform.position;
            if (GetScreenRect(camera, playerCenter, playerSize).Overlaps(signRect))
            {
                count++;
            }
        }

        return count;
    }

    private static Rect GetScreenRect(Camera camera, Vector3 center, Vector2 size)
    {
        if (camera == null)
        {
            return new Rect(center.x - size.x * 0.5f, center.y - size.y * 0.5f, size.x, size.y);
        }

        Vector3 right = camera.transform.right * (size.x * 0.5f);
        Vector3 up = camera.transform.up * (size.y * 0.5f);
        Vector3 screenCenter = camera.WorldToViewportPoint(center);
        Vector3 screenRight = camera.WorldToViewportPoint(center + right);
        Vector3 screenLeft = camera.WorldToViewportPoint(center - right);
        Vector3 screenTop = camera.WorldToViewportPoint(center + up);
        Vector3 screenBottom = camera.WorldToViewportPoint(center - up);
        float halfWidth = Mathf.Max(
            Mathf.Abs(screenRight.x - screenCenter.x),
            Mathf.Abs(screenLeft.x - screenCenter.x));
        float halfHeight = Mathf.Max(
            Mathf.Abs(screenTop.y - screenCenter.y),
            Mathf.Abs(screenBottom.y - screenCenter.y));
        return new Rect(
            screenCenter.x - halfWidth,
            screenCenter.y - halfHeight,
            halfWidth * 2f,
            halfHeight * 2f);
    }

    private static bool IsFullyOnScreen(Rect rect)
    {
        const float edgePadding = 0.015f;
        return rect.xMin >= edgePadding
            && rect.yMin >= edgePadding
            && rect.xMax <= 1f - edgePadding
            && rect.yMax <= 1f - edgePadding;
    }
}
