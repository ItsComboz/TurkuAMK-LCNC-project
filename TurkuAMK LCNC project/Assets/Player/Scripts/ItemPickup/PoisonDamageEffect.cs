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

    public static bool TryApply(
        Component targetComponent,
        int damage,
        float interval,
        float effectDuration,
        ParticleSystem particles)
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

        PoisonDamageEffect effect = targetComponent.GetComponent<PoisonDamageEffect>();
        if (effect == null)
        {
            effect = targetComponent.gameObject.AddComponent<PoisonDamageEffect>();
        }

        effect.StartEffect(damageable, targetComponent, damage, interval, effectDuration, particles);
        return true;
    }

    private void StartEffect(
        IItemDamageable newTarget,
        Component newTargetComponent,
        int damage,
        float interval,
        float effectDuration,
        ParticleSystem particles)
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

            target.TakeItemDamage(damagePerTick, transform.position);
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
