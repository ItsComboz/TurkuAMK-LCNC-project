using UnityEngine;

public sealed class ConcreteMixerCannon : MonoBehaviour
{
    [Header("Targeting")]
    [SerializeField] private Transform target;
    [SerializeField] private bool findPlayerAutomatically = true;
    [SerializeField, Min(.05f)] private float targetRefreshInterval = .5f;
    [SerializeField, Min(0)] private float maximumTargetDistance = 30f;

    [Header("Firing")]
    [SerializeField] private Transform muzzle;
    [SerializeField] private GameObject artilleryShellPrefab;
    [SerializeField, Min(.1f)] private float fireInterval = 5f;
    [SerializeField, Min(.1f)] private float shellFlightDuration = 2f;
    [SerializeField, Min(0)] private float shellArcHeight = 4f;
    [SerializeField, Min(0)] private float initialFireDelay = 1f;
    [SerializeField, Min(0)] private float minimumPlayerDistanceToFire = 15f;

    [Header("Fragment burst")]
    [SerializeField] private GameObject fragmentPrefab;
    [SerializeField, Min(1)] private int fragmentCount = 12;
    [SerializeField, Min(0)] private float scatterRadius = 8f;
    [SerializeField, Min(.1f)] private float fragmentFlightDuration = 1f;
    [SerializeField, Min(.01f)] private float fragmentArcHeight = 1.5f;
    [SerializeField, Min(0)] private float impactDamage = 15f;
    [SerializeField, Min(0)] private float impactRadius = 1f;

    [Header("Slow puddle")]
    [SerializeField] private GameObject slowPuddlePrefab;
    [SerializeField, Min(.1f)] private float puddleLifetime = 6f;
    [SerializeField, Min(.05f)] private float puddleRadius = 1f;

    private float nextTargetRefresh;
    private float nextFireTime;
    private float knockbackTimeRemaining;
    private Rigidbody2D body;
    private RigidbodyConstraints2D constraintsBeforeKnockback;
    private bool knockbackActive;
    private bool loggedMissingShell;
    private bool loggedMissingFragment;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
    }

    private void Start()
    {
        nextFireTime = Time.time + initialFireDelay;
        RefreshTarget();
    }

    private void FixedUpdate()
    {
        if (!knockbackActive)
        {
            return;
        }

        knockbackTimeRemaining = Mathf.Max(0, knockbackTimeRemaining - Time.fixedDeltaTime);
        if (knockbackTimeRemaining > 0)
        {
            return;
        }

        body.linearVelocity = Vector2.zero;
        body.constraints = constraintsBeforeKnockback;
        knockbackActive = false;
    }

    public void Knockback(Vector2 direction, float speed)
    {
        if (!body || body.bodyType != RigidbodyType2D.Dynamic || direction.sqrMagnitude < .0001f)
        {
            return;
        }

        if (!knockbackActive)
        {
            constraintsBeforeKnockback = body.constraints;
        }

        body.constraints = constraintsBeforeKnockback & ~RigidbodyConstraints2D.FreezePosition;
        body.linearVelocity = direction.normalized * Mathf.Max(0, speed);
        knockbackTimeRemaining = .2f;
        knockbackActive = true;
    }

    private void Update()
    {
        if (findPlayerAutomatically && Time.time >= nextTargetRefresh)
        {
            nextTargetRefresh = Time.time + targetRefreshInterval;
            RefreshTarget();
        }

        if (!target || !target.gameObject.activeInHierarchy
            || IsTargetOutOfRange() || IsTargetTooCloseToFire()
            || Time.time < nextFireTime)
        {
            return;
        }

        nextFireTime = Time.time + fireInterval;
        FireAtTarget();
    }

    private bool IsTargetTooCloseToFire()
    {
        PlayerHealthFunctionality health = target.GetComponent<PlayerHealthFunctionality>();
        if (health && health.CurrentHealth <= 0)
        {
            return false;
        }

        float minimumDistance = Mathf.Max(0, minimumPlayerDistanceToFire);
        return (target.position - transform.position).sqrMagnitude < minimumDistance * minimumDistance;
    }

    private bool IsTargetOutOfRange()
    {
        float maximumDistance = Mathf.Max(0, maximumTargetDistance);
        return maximumDistance > 0
            && (target.position - transform.position).sqrMagnitude > maximumDistance * maximumDistance;
    }

    private void RefreshTarget()
    {
        if (!findPlayerAutomatically)
        {
            return;
        }

        Transform nearestPlayer = null;
        float nearestDistance = float.PositiveInfinity;
        foreach (GameObject player in GameObject.FindGameObjectsWithTag("Player"))
        {
            PlayerHealthFunctionality health = player.GetComponent<PlayerHealthFunctionality>();
            if (health && health.CurrentHealth <= 0)
            {
                continue;
            }

            float distance = (player.transform.position - transform.position).sqrMagnitude;
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestPlayer = player.transform;
            }
        }

        target = nearestPlayer;
    }

    private void FireAtTarget()
    {
        if (!artilleryShellPrefab)
        {
            if (!loggedMissingShell)
            {
                Debug.LogError("Assign an artillery shell prefab to ConcreteMixerCannon.", this);
                loggedMissingShell = true;
            }
            return;
        }

        if (!fragmentPrefab)
        {
            if (!loggedMissingFragment)
            {
                Debug.LogError("Assign a fragment prefab to ConcreteMixerCannon.", this);
                loggedMissingFragment = true;
            }
            return;
        }

        Vector3 launchPosition = muzzle ? muzzle.position : transform.position;
        GameObject shellObject = Instantiate(
            artilleryShellPrefab,
            launchPosition,
            artilleryShellPrefab.transform.rotation);
        ConcreteMortarShell shell = shellObject.GetComponent<ConcreteMortarShell>();
        if (!shell)
        {
            shell = shellObject.AddComponent<ConcreteMortarShell>();
        }

        shell.Launch(
            launchPosition,
            target.position,
            shellFlightDuration,
            shellArcHeight,
            fragmentPrefab,
            fragmentCount,
            scatterRadius,
            fragmentFlightDuration,
            fragmentArcHeight,
            impactDamage,
            impactRadius,
            slowPuddlePrefab,
            puddleLifetime,
            puddleRadius);
    }
}
