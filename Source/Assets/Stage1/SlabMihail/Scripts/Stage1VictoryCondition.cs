using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Finish Mihail's encounter after the boss and its involved local enemies die.</summary>
[DisallowMultipleComponent]
public sealed class Stage1VictoryCondition : MonoBehaviour
{
    [System.Serializable]
    public sealed class Settings
    {
        [Tooltip("Engaged enemies this close to their player count even just outside the viewport.")]
        [Min(0)] public float nearbyEnemyRadius = 12;
        [Range(0, .2f)] public float viewportPadding = .03f;
        [Min(.05f)] public float checkInterval = .15f;
        [Tooltip("Allow newly alerted enemies to join before declaring the encounter clear.")]
        [Min(0)] public float clearDelay = .5f;

        internal Settings Copy() => (Settings)MemberwiseClone();
    }

    [SerializeField] private Settings settings = new Settings();
    public bool BossDefeated { get; private set; }
    public bool VictoryStarted { get; private set; }
    public int PendingEnemyCount => participants.Count;

    private readonly HashSet<Component> participants = new HashSet<Component>();
    private Camera gameplayCamera;
    private float nextCheck;
    private float clearSince = -1;

    public static void NotifyBossDefeated(SlabMihailHealth boss, Settings options)
    {
        if (!boss || boss.IsAlive) return;
        RestoreDefeatedBoss(boss.gameObject.scene, options, boss.transform.parent);
    }

    internal static void RestoreDefeatedBoss(Scene scene, Settings options, Transform parent = null)
    {
        Stage1VictoryCondition condition = null;
        foreach (var existing in FindObjectsByType<Stage1VictoryCondition>())
            if (existing.gameObject.scene == scene) { condition = existing; break; }
        if (!condition)
        {
            // A sibling survives the corpse fade, but is still removed with
            // this generated map or scene. No persistent/static victory state.
            var root = new GameObject("Stage1 victory condition");
            SceneManager.MoveGameObjectToScene(root, scene);
            root.transform.SetParent(parent, false);
            condition = root.AddComponent<Stage1VictoryCondition>();
        }
        if (condition.VictoryStarted) return;
        condition.settings = options != null ? options.Copy() : new Settings();
        condition.BossDefeated = true;
        condition.clearSince = -1;
        condition.nextCheck = 0;
        condition.CollectParticipants();
    }

    private void Update()
    {
        if (!BossDefeated || VictoryStarted || Time.timeScale <= 0 ||
            PlayerDeathSequence.IsPlaying || SceneTransition.IsTransitioning || Time.time < nextCheck) return;
        nextCheck = Time.time + Mathf.Max(.05f, settings.checkInterval);
        CollectParticipants();
        participants.RemoveWhere(enemy => !enemy || !((IItemDamageable)enemy).IsAlive);
        if (participants.Count > 0) { clearSince = -1; return; }
        if (clearSince < 0) clearSince = Time.time;
        if (Time.time-clearSince < settings.clearDelay) return;
        foreach (var sequence in FindObjectsByType<PlayerDeathSequence>())
        {
            if (sequence.gameObject.scene != gameObject.scene || !sequence.isActiveAndEnabled) continue;
            var player = sequence.GetComponent<PlayerHealthFunctionality>();
            if (player && player.CurrentHealth > 0 && sequence.PlayWin())
            { VictoryStarted = true; return; }
        }
    }

    private void CollectParticipants()
    {
        if (!gameplayCamera) gameplayCamera = Camera.main;
        foreach (var agent in FindObjectsByType<EnemyNavigationAgent>())
        {
            if (agent.gameObject.scene != gameObject.scene || !TryGetThreat(agent, out var health, out var target)) continue;
            if (participants.Contains(health)) continue;
            bool near = ((Vector2)target.position-agent.Center).sqrMagnitude <= settings.nearbyEnemyRadius*settings.nearbyEnemyRadius;
            if (near || IsOnScreen(agent)) participants.Add(health);
        }
    }

    private static bool TryGetThreat(EnemyNavigationAgent agent, out Component health, out Transform target)
    {
        health = null; target = null;
        var post = agent.GetComponent<Stage1EnemyWorkPost>();
        if (post && post.IsOnDuty) return false;
        if (agent.TryGetComponent<TrowelManiacMovement>(out var trowel) && trowel.isActiveAndEnabled && !trowel.IsDead)
        { health = agent.GetComponent<TrowelManiacHealth>(); target = trowel.Target; }
        else if (agent.TryGetComponent<PourGuyMovement>(out var pour) && pour.isActiveAndEnabled && !pour.IsDead)
        { health = agent.GetComponent<PourGuyHealth>(); target = pour.Target; }
        else if (agent.TryGetComponent<NailGunnerMovement>(out var nail) && nail.isActiveAndEnabled && !nail.IsDead)
        { health = agent.GetComponent<NailGunnerHealth>(); target = nail.Target; }
        if (!health || !((IItemDamageable)health).IsAlive || !target || !target.gameObject.activeInHierarchy) return false;
        var playerHealth = target.GetComponent<PlayerHealthFunctionality>();
        return !playerHealth || playerHealth.CurrentHealth > 0;
    }

    private bool IsOnScreen(EnemyNavigationAgent agent)
    {
        if (!gameplayCamera) return false;
        var sprite = agent.GetComponentInChildren<SpriteRenderer>();
        Bounds bounds = sprite ? sprite.bounds : new Bounds(agent.Center, Vector3.one);
        Vector3 min = gameplayCamera.WorldToViewportPoint(bounds.min);
        Vector3 max = gameplayCamera.WorldToViewportPoint(bounds.max);
        float padding = settings.viewportPadding;
        return max.z >= gameplayCamera.nearClipPlane && min.z <= gameplayCamera.farClipPlane &&
            Mathf.Max(min.x, max.x) >= -padding && Mathf.Min(min.x, max.x) <= 1+padding &&
            Mathf.Max(min.y, max.y) >= -padding && Mathf.Min(min.y, max.y) <= 1+padding;
    }
}
