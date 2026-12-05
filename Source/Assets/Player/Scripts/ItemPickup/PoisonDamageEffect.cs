using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class PoisonDamageEffect : MonoBehaviour
{
    private IItemDamageable target;
    private Component targetComponent;
    private int damagePerTick;
    private float tickInterval;
    private float duration;
    private ParticleSystem particlePrefab;
    private ParticleSystem activeParticles;
    private Coroutine effectRoutine;
    private ItemSystem damageOwner;

    public static bool TryApply(
        Component targetComponent,
        int damage,
        float interval,
        float effectDuration,
        ParticleSystem particles,
        ItemSystem owner)
    {
        if (targetComponent == null
            || !(targetComponent is IItemDamageable damageable)
            || damage <= 0
            || interval <= 0f
            || effectDuration <= 0f)
        {
            Debug.LogError("Poison damage requires a damageable target, positive damage, tick interval, and duration.");
            return false;
        }

        var network = HorsingAround.Networking.NetworkManager.Instance;
        if (network && network.ForwardStatus(targetComponent, damage, interval, effectDuration, true, owner)) return true;

        PoisonDamageEffect effect = targetComponent.GetComponent<PoisonDamageEffect>();
        if (effect == null)
        {
            effect = targetComponent.gameObject.AddComponent<PoisonDamageEffect>();
        }

        effect.StartEffect(damageable, targetComponent, damage, interval, effectDuration, particles, owner);
        return true;
    }

    private void StartEffect(
        IItemDamageable newTarget,
        Component newTargetComponent,
        int damage,
        float interval,
        float effectDuration,
        ParticleSystem particles,
        ItemSystem owner)
    {
        if (effectRoutine != null)
        {
            StopCoroutine(effectRoutine);
        }

        StopParticles();
        target = newTarget;
        targetComponent = newTargetComponent;
        damagePerTick = damage;
        tickInterval = interval;
        duration = effectDuration;
        particlePrefab = particles;
        damageOwner = owner;

        if (particlePrefab != null)
        {
            activeParticles = Instantiate(
                particlePrefab,
                targetComponent.transform.position,
                targetComponent.transform.rotation,
                targetComponent.transform);
            activeParticles.Play(true);
        }

        effectRoutine = StartCoroutine(ApplyDamageOverTime());
    }

    private IEnumerator ApplyDamageOverTime()
    {
        float elapsed = 0f;
        while (elapsed + tickInterval <= duration + 0.0001f)
        {
            yield return new WaitForSeconds(tickInterval);
            elapsed += tickInterval;

            if (targetComponent == null
                || !(targetComponent is Behaviour targetBehaviour)
                || !targetBehaviour.isActiveAndEnabled
                || !target.IsAlive)
            {
                break;
            }

            int damageDealt = DamageFlashFeedback.ApplyTick(targetComponent, target, damagePerTick, DamageFlashFeedback.Kind.Poison);
            if (damageOwner != null)
            {
                damageOwner.RegisterDamageDealt(damageDealt);
            }
        }

        float remainingDuration = duration - elapsed;
        if (remainingDuration > 0f && targetComponent != null && target.IsAlive)
        {
            yield return new WaitForSeconds(remainingDuration);
        }

        StopParticles();
        effectRoutine = null;
    }

    private void OnDisable()
    {
        if (effectRoutine != null)
        {
            StopCoroutine(effectRoutine);
            effectRoutine = null;
        }

        StopParticles();
    }

    private void StopParticles()
    {
        if (activeParticles != null)
        {
            Destroy(activeParticles.gameObject);
            activeParticles = null;
        }
    }
}
