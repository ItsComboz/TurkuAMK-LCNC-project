using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SlabMihailHealth : MonoBehaviour, IItemDamageable
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maxHealth = 1500;
    [SerializeField, Min(1), Tooltip("Applied once when a co-op stage spawns Mihail. Retained if the surviving player continues solo.")]
    private float coopHealthMultiplier = 1.5f;
    [Header("Life steal")]
    [Tooltip("Health recovered per point of actual player damage. 8 means 800%; blocked hits never heal. Only the boss authority applies recovery.")]
    [SerializeField, Min(0)] private float lifeStealMultiplier = 8;
    [Tooltip("Extra recovery while both living players are in the stage. A lone survivor or single player keeps the base recovery.")]
    [SerializeField, Min(1)] private float coopLifeStealMultiplier = 2;
    [Header("Slow recovery between hits (gameplay seconds)")]
    [SerializeField] private bool regenerationEnabled = true;
    [Tooltip("Every damaging hit, including fire and poison ticks, restarts this delay.")]
    [SerializeField, Min(0)] private float regenerationDelay = 6;
    [Tooltip("Small fixed recovery rate, both in combat and while returning home. Never resets health on disengagement.")]
    [SerializeField, Min(0)] private float regenerationHealthPerSecond = 3;
    [Header("Enrage")]
    [Tooltip("Health percentage at which Mihail reaches his maximum attack speed.")]
    [SerializeField, Range(.01f, 1f)] private float criticalHealthThreshold = .2f;
    [Tooltip("Attack speed multiplier at or below the critical health threshold.")]
    [SerializeField, Min(1f)] private float criticalAttackSpeedMultiplier = 1.8f;
    [Header("Damage feedback")]
    [SerializeField, Min(0)] private float damageFlashDuration = .12f;
    [SerializeField] private Color damageFlashColor = new Color(1, .35f, .25f, 1);
    [Header("Corpse timing after the death animation (unscaled seconds)")]
    [SerializeField, Min(0)] private float corpseHoldDuration = .2f;
    [SerializeField, Min(.01f)] private float corpseFadeDuration = .55f;
    [Header("Victory after the nearby fight is cleared")]
    [SerializeField] private Stage1VictoryCondition.Settings victory = new Stage1VictoryCondition.Settings();

    public int CurrentHealth { get; private set; }
    public Stage1VictoryCondition.Settings VictorySettings => victory.Copy();
    public int NetworkMaxHealth => maxHealth;
    public void ApplyNetworkHealth(int health, int maximum)
    {
        bool wasAlive = IsAlive;
        maxHealth = Mathf.Max(1, maximum); CurrentHealth = Mathf.Clamp(health, 0, maxHealth);
        if (wasAlive && !IsAlive) GetComponent<SlabMihailMusic>()?.BossDefeated();
    }

    public bool IsAlive => CurrentHealth > 0;
    public float HealthNormalized => maxHealth > 0 ? Mathf.Clamp01((float)CurrentHealth / maxHealth) : 0f;
    public float AttackSpeedMultiplier
    {
        get
        {
            float threshold = Mathf.Max(.01f, criticalHealthThreshold);
            float progress = Mathf.InverseLerp(0f, threshold, HealthNormalized);
            return Mathf.Lerp(Mathf.Max(1f, criticalAttackSpeedMultiplier), 1f, progress);
        }
    }
    private SpriteRenderer[] sprites;
    private Color[] colors;
    private Coroutine feedback;
    private double lastDamageTime = double.NegativeInfinity;
    private float regenerationRemainder;
    private float lifeStealRemainder;

    public void RecoverFromDamage(float damage)
    {
        var entity = GetComponent<HorsingAround.Networking.NetworkEntity>();
        if ((entity && !entity.IsOwner) || !IsAlive || !(damage > 0) || float.IsInfinity(damage)) return;
        float multiplier = Mathf.Max(0, lifeStealMultiplier);
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.LocalPlayer && network.LocalPlayer.State.Alive && !network.Lobby.LocalInLobby
            && !network.Lobby.State.IsPresent(network.RemotePeer)
            && network.Entities.TryGetValue(new HorsingAround.Networking.NetworkTarget(HorsingAround.Networking.NetworkTargetKind.Player, (uint)network.RemotePeer), out var partner)
            && partner && partner.State.Alive)
            multiplier *= Mathf.Max(1, coopLifeStealMultiplier);
        float amount = damage * multiplier + lifeStealRemainder;
        int recovery = Mathf.Min(maxHealth - CurrentHealth, Mathf.FloorToInt(amount));
        CurrentHealth += recovery;
        lifeStealRemainder = CurrentHealth == maxHealth ? 0 : amount - Mathf.Floor(amount);
    }

    private void Awake()
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.Stage > 0) maxHealth = Mathf.CeilToInt(maxHealth * coopHealthMultiplier);
        CurrentHealth = maxHealth;
        sprites = GetComponentsInChildren<SpriteRenderer>();
        colors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) colors[i] = sprites[i].color;
    }

    private void Update()
    {
        var networkEntity = GetComponent<HorsingAround.Networking.NetworkEntity>();
        if (networkEntity && !networkEntity.IsOwner) return;
        if (!regenerationEnabled || !IsAlive || CurrentHealth >= maxHealth || regenerationHealthPerSecond <= 0)
        { regenerationRemainder = 0; return; }
        if (Time.deltaTime <= 0 || SceneTransition.IsTransitioning) return;
        // Count only the part of this frame after the damage-free delay. Keep
        // fractional HP so the rate is independent of the frame rate.
        double now = Time.timeAsDouble;
        double start = System.Math.Max(now-Time.deltaTime, lastDamageTime+regenerationDelay);
        float elapsed = Mathf.Max(0, (float)(now-start));
        regenerationRemainder = Mathf.Min(maxHealth-CurrentHealth,
            regenerationRemainder+elapsed*regenerationHealthPerSecond);
        int restored = Mathf.FloorToInt(regenerationRemainder);
        CurrentHealth += restored;
        regenerationRemainder -= restored;
    }

    public void TakeDamage(int damage) => TakeItemDamage(damage, transform.position);
    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true)
    {
        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardHit(this, damage, hitOrigin, applyKnockback)) return 0;

        if (!IsAlive || damage <= 0) return 0;
        lastDamageTime = Time.timeAsDouble;
        regenerationRemainder = 0;
        int dealt = Mathf.Min(CurrentHealth, damage);
        CurrentHealth -= dealt;
        if (feedback != null) StopCoroutine(feedback);
        if (!IsAlive)
        {
            GetComponent<SlabMihailMusic>()?.BossDefeated();
            GetComponent<SlabMihailAudio>()?.Die();
            DamageFlashFeedback.Cancel(this);
            var attack = GetComponent<SlabMihailAttack>();
            if (attack) attack.enabled = false;
            GetComponent<SlabMihailMovement>()?.BeginDeath();
            RestoreColors(1);
            var visual = GetComponent<SlabMihailAnimator>();
            float animationDuration = visual ? visual.BeginDeath() : 0;
            foreach (var collider in GetComponentsInChildren<Collider2D>()) collider.enabled = false;
            Stage1VictoryCondition.NotifyBossDefeated(this, victory);
            feedback = StartCoroutine(RemoveCorpse(visual, animationDuration));
        }
        else
        {
            GetComponent<SlabMihailAudio>()?.Hurt();
            GetComponent<SlabMihailMovement>()?.NotifyDamaged(hitOrigin);
            if (applyKnockback) GetComponent<SlabMihailMovement>()?.Knockback((Vector2)transform.position - hitOrigin);
            DamageFlashFeedback.Play(this, sprites, colors, damageFlashColor, damageFlashDuration);
        }
        return dealt;
    }

    private void RestoreColors(float alpha)
    {
        for (int i = 0; i < sprites.Length; i++)
            if (sprites[i]) { Color color = colors[i]; color.a *= alpha; sprites[i].color = color; }
    }

    private IEnumerator RemoveCorpse(SlabMihailAnimator visual, float animationDuration)
    {
        // Victory pauses gameplay when its title enters. The death cycle and
        // final blur must still finish, even if its timing is changed later.
        yield return new WaitForSecondsRealtime(animationDuration + corpseHoldDuration);
        if (visual) visual.BeginCorpseFade();
        float duration = Mathf.Max(.01f, corpseFadeDuration);
        for (float elapsed = 0; elapsed < duration; elapsed += Time.unscaledDeltaTime)
        {
            if (visual) visual.SetCorpseFade(elapsed / duration);
            else RestoreColors(1 - Mathf.SmoothStep(0, 1, elapsed / duration));
            yield return null;
        }
        if (visual) visual.SetCorpseFade(1);
        Destroy(gameObject);
    }
}
