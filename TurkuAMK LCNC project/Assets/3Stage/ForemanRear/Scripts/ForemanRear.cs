using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class ForemanRear : MonoBehaviour, IItemDamageable
{
    [Header("Boss health")]
    [SerializeField, Min(1)] private int maxHealth = 1800;
    [SerializeField, Min(.1f)] private float firstAttackDelay = 2f;
    [SerializeField, Min(.1f)] private float attackRecovery = 1.2f;
    [SerializeField] private Transform target;
    [SerializeField, Min(1)] private int concreteDamage = 18;
    [SerializeField, Min(.1f)] private float concreteSpeed = 7f;
    [SerializeField, Min(.1f)] private float concreteInterval = .72f;
    [SerializeField, Min(.1f)] private float forkliftDuration = 8f;
    [SerializeField, Min(.1f)] private float plankDuration = 4.5f;
    [SerializeField, Min(.1f)] private float finalAttackDuration = 10f;
    [SerializeField] private GameObject forkliftPrefab;
    [SerializeField] private GameObject demolitionWorkerPrefab;

    public int CurrentHealth { get; private set; }
    public bool IsAlive => CurrentHealth > 0;
    private int attackIndex = -1;
    private Coroutine attackRoutine;
    private Coroutine feedback;
    private SpriteRenderer[] sprites;
    private Color[] originalColors;
    private Transform plank;
    private GameObject forklift;
    private GameObject demolitionWorker;

    private void Awake()
    {
        CurrentHealth = maxHealth;
        sprites = GetComponentsInChildren<SpriteRenderer>(true);
        originalColors = new Color[sprites.Length];
        for (int i = 0; i < sprites.Length; i++) originalColors[i] = sprites[i].color;
        if (!target) target = FindPlayer();
    }

    private void Start() => StartCoroutine(BossLoop());

    private IEnumerator BossLoop()
    {
        yield return new WaitForSeconds(firstAttackDelay);
        while (IsAlive)
        {
            target = target ? target : FindPlayer();
            attackIndex = (attackIndex + 1) % 3;
            attackRoutine = StartCoroutine(attackIndex == 0 ? ForkliftAndConcrete() : attackIndex == 1 ? PlankRush() : FinalConstructionAssault());
            yield return attackRoutine;
            attackRoutine = null;
            yield return new WaitForSeconds(attackRecovery);
        }
    }

    private IEnumerator ForkliftAndConcrete()
    {
        forklift = SpawnWorker(forkliftPrefab, "Forklift Driver", new Vector2(-2.2f, 0));
        float end = Time.time + forkliftDuration;
        while (IsAlive && Time.time < end) { FireConcrete(); yield return new WaitForSeconds(concreteInterval); }
    }

    private IEnumerator PlankRush()
    {
        CreatePlank();
        float end = Time.time + plankDuration;
        while (IsAlive && Time.time < end)
        {
            transform.position += (Vector3)(DirectionToTarget() * 3.2f * Time.deltaTime);
            plank.Rotate(Vector3.forward, 720f * Time.deltaTime);
            DamagePlayers(transform.position, 1.15f, 32);
            yield return null;
        }
        DestroyPlank();
    }

    private IEnumerator FinalConstructionAssault()
    {
        forklift = SpawnWorker(forkliftPrefab, "Forklift Driver", new Vector2(-2.4f, 0));
        demolitionWorker = SpawnWorker(demolitionWorkerPrefab, "Demolition Worker", new Vector2(2.4f, 0));
        CreatePlank();
        float end = Time.time + finalAttackDuration;
        while (IsAlive && Time.time < end)
        {
            plank.Rotate(Vector3.forward, 960f * Time.deltaTime);
            DamagePlayers(transform.position, 1.25f, 38);
            transform.position += (Vector3)(DirectionToTarget() * 1.1f * Time.deltaTime);
            yield return null;
        }
        DestroyPlank();
    }

    private GameObject SpawnWorker(GameObject prefab, string workerName, Vector2 offset)
    {
        GameObject worker = prefab ? Instantiate(prefab, transform.position + (Vector3)offset, Quaternion.identity) : new GameObject(workerName);
        worker.name = workerName;
        if (!prefab) worker.transform.position = transform.position + (Vector3)offset;
        if (!worker.GetComponent<Collider2D>()) worker.AddComponent<CircleCollider2D>().radius = .65f;
        if (!worker.GetComponent<Rigidbody2D>()) worker.AddComponent<Rigidbody2D>().gravityScale = 0;
        if (workerName.Contains("Forklift") && !worker.GetComponent<ForkliftDriver>()) worker.AddComponent<ForkliftDriver>();
        if (workerName.Contains("Demolition") && !worker.GetComponent<DemolitionWorker>()) worker.AddComponent<DemolitionWorker>();
        EnsureWorkerVisual(worker, workerName.Contains("Forklift") ? new Color(.9f, .55f, .08f) : new Color(.8f, .25f, .1f));
        return worker;
    }

    private void FireConcrete()
    {
        if (!target) return;
        GameObject block = new GameObject("Foreman Concrete Block");
        block.transform.position = transform.position + (Vector3)(DirectionToTarget() * 1.1f);
        ForemanRearProjectile projectile = block.AddComponent<ForemanRearProjectile>();
        projectile.Initialize(DirectionToTarget(), concreteSpeed, concreteDamage, 8f, .22f, 0, transform);
        EnsureProjectileVisual(block, new Color(.55f, .58f, .62f), Vector2.one * .45f);
    }

    private void CreatePlank()
    {
        if (plank) return;
        GameObject board = new GameObject("Foreman 2x4 Plank"); board.transform.SetParent(transform); board.transform.localPosition = Vector3.zero;
        plank = board.transform; EnsureProjectileVisual(board, new Color(.55f, .28f, .08f), new Vector2(3.2f, .38f));
    }

    private void DestroyPlank() { if (plank) Destroy(plank.gameObject); plank = null; }
    private Vector2 DirectionToTarget() => target ? ((Vector2)target.position - (Vector2)transform.position).normalized : Vector2.right;
    private static Transform FindPlayer() { GameObject player = GameObject.FindGameObjectWithTag("Player"); return player ? player.transform : null; }

    public void TakeDamage(int damage) => TakeItemDamage(damage, transform.position);
    public int TakeItemDamage(int damage, Vector2 hitOrigin, bool applyKnockback = true)
    {
        if (!IsAlive || damage <= 0) return 0;
        int dealt = Mathf.Min(CurrentHealth, damage); CurrentHealth -= dealt;
        if (feedback != null) StopCoroutine(feedback); feedback = StartCoroutine(Flash());
        if (!IsAlive) { if (attackRoutine != null) StopCoroutine(attackRoutine); DestroyPlank(); if (forklift) Destroy(forklift); if (demolitionWorker) Destroy(demolitionWorker); }
        return dealt;
    }

    private IEnumerator Flash()
    {
        foreach (SpriteRenderer sprite in sprites) if (sprite) sprite.color = Color.red;
        yield return new WaitForSeconds(.1f);
        for (int i = 0; i < sprites.Length; i++) if (sprites[i]) sprites[i].color = originalColors[i];
    }

    private static void DamagePlayers(Vector2 center, float radius, int damage)
    { foreach (Collider2D hit in Physics2D.OverlapCircleAll(center, radius)) { PlayerHealthFunctionality player = hit.GetComponentInParent<PlayerHealthFunctionality>(); if (player) player.TakeDamage(damage); } }
    private static void EnsureWorkerVisual(GameObject worker, Color color)
    { if (worker.GetComponentInChildren<SpriteRenderer>()) return; GameObject visual = new GameObject("Visual"); visual.transform.SetParent(worker.transform); SpriteRenderer renderer = visual.AddComponent<SpriteRenderer>(); renderer.sprite = RuntimeSprite.White; renderer.color = color; }
    private static void EnsureProjectileVisual(GameObject obj, Color color, Vector2 size)
    { SpriteRenderer renderer = obj.GetComponent<SpriteRenderer>() ?? obj.AddComponent<SpriteRenderer>(); renderer.sprite = RuntimeSprite.White; renderer.color = color; obj.transform.localScale = size; }
}

internal static class RuntimeSprite
{
    private static Sprite white;
    public static Sprite White => white ? white : white = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 1, 1), new Vector2(.5f, .5f));
}
