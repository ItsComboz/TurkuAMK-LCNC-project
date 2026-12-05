using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HorsingAround.Networking
{
    /// <summary>Detach the current world, without reloading it or resetting its actors.</summary>
    public sealed class SoloContinuation : MonoBehaviour
    {
        private readonly List<Action> resume = new();
        private bool defeated;
        private Stage1VictoryCondition.Settings victory;

        internal void Initialize(NetworkManager manager, bool bossDefeated, Stage1VictoryCondition.Settings settings)
        {
            defeated = bossDefeated; victory = settings;
            foreach (var entity in manager.Entities.Values)
            {
                if (!entity) continue;
                if ((entity.Target.Kind == NetworkTargetKind.Player && entity != manager.LocalPlayer)
                    || entity.Target.Kind == NetworkTargetKind.Projectile)
                {
                    if (!entity.gameObject.activeInHierarchy) { Destroy(entity.gameObject); continue; }
                    foreach (var behaviour in entity.GetComponents<MonoBehaviour>()) behaviour.enabled = false;
                    foreach (var collider in entity.GetComponentsInChildren<Collider2D>()) collider.enabled = false;
                    if (entity.TryGetComponent<Rigidbody2D>(out var body)) body.simulated = false;
                    FadeObject(entity.gameObject, .25f);
                    Destroy(entity);
                }
                else resume.Add(entity.PrepareSolo());
            }
        }
        private IEnumerator Start()
        {
            // Destroy(NetworkEntity) completes at frame end; no ownership guard
            // may observe the retired manager while local simulation restarts.
            yield return null;
            foreach (var restore in resume) restore();
            if (defeated) Stage1VictoryCondition.RestoreDefeatedBoss(gameObject.scene, victory);
            Destroy(gameObject);
        }
        internal static void FadeObject(GameObject target, float seconds)
            => target.AddComponent<SoloDepartingVisual>().Initialize(seconds);
    }

    internal sealed class SoloDepartingVisual : MonoBehaviour
    {
        private SpriteRenderer[] sprites;
        private Color[] colors;
        private float duration, started;
        internal void Initialize(float seconds)
        {
            duration = seconds; started = Time.unscaledTime;
            sprites = GetComponentsInChildren<SpriteRenderer>(); colors = new Color[sprites.Length];
            for (int i = 0; i < sprites.Length; i++) colors[i] = sprites[i].color;
        }
        private void Update()
        {
            float t = Mathf.Clamp01((Time.unscaledTime - started) / duration);
            for (int i = 0; i < sprites.Length; i++) if (sprites[i])
            { var color = colors[i]; color.a *= 1 - Mathf.SmoothStep(0, 1, t); sprites[i].color = color; }
            if (t >= 1) Destroy(gameObject);
        }
    }
}
