using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace HorsingAround.Networking
{
    [DisallowMultipleComponent]
    public sealed class NetworkWorldManager : MonoBehaviour
    {
        [Header("Starting formation: P1 in front, P2 behind and to the left")]
        [SerializeField] private Vector2 playerTwoSpawnOffset = new Vector2(-1.25f, 1.15f);
        [SerializeField, Min(.01f)] private float spawnClearance = .08f;
        [SerializeField, Min(.1f)] private float spawnSearchStep = .35f;
        [SerializeField, Min(1)] private int spawnSearchRings = 12;
        public int Seed { get; private set; }
        public bool IsBound { get; private set; }
        public string MapHash { get; private set; }
        public bool BossDefeated { get; private set; }
        private Stage1VictoryCondition.Settings victorySettings;
        private NetworkManager manager;
        private bool collecting;
        internal bool ApplyingPickup => collecting;
        public void Configure(int seed) { Seed = seed; IsBound = BossDefeated = false; victorySettings = null; MapHash = null; manager = GetComponent<NetworkManager>(); }
        internal void Observe(NetworkEntityState state) { if (state.Boss && !state.Alive) BossDefeated = true; }
        internal void ContinueSolo()
        {
            var continuation = new GameObject("Continue current stage solo").AddComponent<SoloContinuation>();
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(continuation.gameObject, manager.LocalPlayer.gameObject.scene);
            continuation.Initialize(manager, BossDefeated, victorySettings);
        }
        public IDisposable GenerationScope()
        {
            var old = UnityEngine.Random.state; UnityEngine.Random.InitState(Seed);
            return new Scope(() => UnityEngine.Random.state = old);
        }
        public void Bind(MapGenerationLogic map, Transform root)
        {
            if (IsBound) return;
            manager = GetComponent<NetworkManager>();
            var original = GameObject.FindGameObjectWithTag("Player");
            if (!original) { manager.Fail("Stage 1 has no player."); return; }
            // Clone the prepared scene avatar, including Stage1's runtime feet
            // collider and scene scale overrides, rather than a raw prefab body.
            var remote = Instantiate(original, original.transform.position, original.transform.rotation);
            remote.name = "Remote Player"; remote.transform.localScale = original.transform.localScale;
            uint ownId = (uint)manager.LocalPeer, otherId = (uint)manager.RemotePeer;
            Vector3 first = map.PlayerSpawnPosition;
            if (!FindFormationSpawn(map, original, first, out first, out var second))
            { manager.Fail("No clear space for the two-player starting formation."); return; }
            original.transform.position = ownId == 1 ? first : second;
            remote.transform.position = otherId == 1 ? first : second;
            original.GetComponent<Rigidbody2D>().position = original.transform.position;
            remote.GetComponent<Rigidbody2D>().position = remote.transform.position;
            Physics2D.SyncTransforms();
            RegisterPlayer(original, ownId); RegisterPlayer(remote, otherId);
            manager.LocalPlayer = manager.Entities[new NetworkTarget(NetworkTargetKind.Player, ownId)];
            victorySettings = root.GetComponentInChildren<SlabMihailHealth>()?.VictorySettings;
            foreach (var a in original.GetComponentsInChildren<Collider2D>()) foreach (var b in remote.GetComponentsInChildren<Collider2D>()) Physics2D.IgnoreCollision(a, b);
            foreach (var camera in FindObjectsByType<CameraFollow>()) camera.SetTarget(original.transform, true);

            var description = new StringBuilder();
            foreach (var t in root.GetComponentsInChildren<Transform>().OrderBy(t => Path(t, root), StringComparer.Ordinal))
            {
                string prefab = manager.Catalog.PrefabId(t.gameObject);
                if (prefab == null) continue; // Screen-dependent forest/grass and presentation-only helpers are not world topology.
                Vector3 p = t.localPosition;
                description.Append(prefab).Append(':').Append(p.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(',').Append(p.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(',').Append(t.localScale.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(',').Append(t.localScale.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(',').Append(t.localEulerAngles.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            }
            using (var hash = SHA256.Create()) MapHash = Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(description.ToString())));
            uint enemy = 1000, item = 1000;
            foreach (var health in root.GetComponentsInChildren<MonoBehaviour>().Where(c => c is IItemDamageable).OrderBy(c => Path(c.transform, root), StringComparer.Ordinal))
                Register(health.gameObject, new NetworkTarget(NetworkTargetKind.Enemy, ++enemy), NetworkPeer.Player1, health is SlabMihailHealth);
            foreach (var pickup in root.GetComponentsInChildren<ItemPickup>().OrderBy(c => Path(c.transform, root), StringComparer.Ordinal))
                Register(pickup.gameObject, new NetworkTarget(NetworkTargetKind.Item, ++item), NetworkPeer.Player1, false);
            IsBound = true; Time.timeScale = 0;
            manager.NotifyMapBound();
        }
        private bool FindFormationSpawn(MapGenerationLogic map, GameObject player, Vector3 desired, out Vector3 first, out Vector3 second)
        {
            var feet = player.GetComponentsInChildren<Collider2D>().Where(c => c.enabled && !c.isTrigger)
                .OrderBy(c => c.bounds.size.x * c.bounds.size.y).FirstOrDefault();
            Vector2 size = feet ? (Vector2)feet.bounds.size : new Vector2(1.08f, .54f);
            Vector2 offset = feet ? (Vector2)(feet.bounds.center - player.transform.position) : Vector2.zero;
            var pickups = FindObjectsByType<ItemPickup>();
            // Move the entire formation when geometry blocks its preferred
            // position. Never turn the second slot into a side-by-side spawn.
            for (int ring = 0; ring <= spawnSearchRings; ring++)
            for (int sample = 0; sample < (ring == 0 ? 1 : 16); sample++)
            {
                float angle = (-45 + sample * 22.5f) * Mathf.Deg2Rad;
                Vector3 shift = ring * spawnSearchStep * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                first = desired + shift;
                second = first + (Vector3)playerTwoSpawnOffset;
                if (Clear(first) && Clear(second)) return true;
            }
            first = second = desired; return false;
            bool Clear(Vector3 point)
            {
                var local = map.transform.InverseTransformPoint(point);
                if (Mathf.Abs(local.x) > map.PlayableHalfExtent - size.x / 2 || Mathf.Abs(local.y) > map.PlayableHalfExtent - size.y / 2) return false;
                if (pickups.Any(p => p && Vector2.Distance(point, p.transform.position) < 1.75f)) return false;
                foreach (var hit in Physics2D.OverlapBoxAll((Vector2)point + offset, size + Vector2.one * spawnClearance * 2, 0))
                    if (!hit.isTrigger && !hit.GetComponentInParent<PlayerMovement>()) return false;
                return true;
            }
        }
        private static string Path(Transform t, Transform root)
        {
            string value = t.GetSiblingIndex().ToString("D5") + ":" + t.name;
            while (t.parent && t.parent != root) { t = t.parent; value = t.GetSiblingIndex().ToString("D5") + ":" + t.name + "/" + value; }
            return value;
        }
        private void RegisterPlayer(GameObject player, uint id)
        {
            var entity = Register(player, new NetworkTarget(NetworkTargetKind.Player, id), (NetworkPeer)id, false);
            player.AddComponent<PlayerPeerIndicator>().Initialize(entity, manager.Catalog);
        }
        private NetworkEntity Register(GameObject value, NetworkTarget target, NetworkPeer owner, bool boss)
        {
            var entity = value.AddComponent<NetworkEntity>();
            var p = value.transform.position;
            var state = new NetworkEntityState { Target = target, Owner = owner, Boss = boss,
                Prefab = manager.Catalog.PrefabId(value), Health = target.Kind == NetworkTargetKind.Item ? 0 : 1,
                MaxHealth = target.Kind == NetworkTargetKind.Item ? 0 : 1, Pose = new NetworkPose { X = p.x, Y = p.y, Z = p.z } };
            manager.Register(entity, state, captureSceneState: true);
            if (entity.IsOwner) manager.Replicas.Apply(owner, entity.Capture(), false);
            return entity;
        }
        public void SendBaseline()
        {
            if (!manager.IsHost || !IsBound) return;
            foreach (var entity in manager.Entities.Values.Where(e => e).ToArray())
            {
                var state = entity.IsOwner ? entity.Capture() : entity.State.Copy();
                manager.Send(NetworkEventKind.Baseline, new NetworkTarget(NetworkTargetKind.World), new NetworkStateBatch { Entities = new[] { state } });
            }
            manager.Send(NetworkEventKind.BaselineAccepted, new NetworkTarget(NetworkTargetKind.World), new NetworkHello());
        }
        public void SpawnReplica(NetworkEntityState state)
        {
            if (manager.Entities.ContainsKey(state.Target)) return;
            var prefab = manager.Catalog.Prefab(state.Prefab);
            if (state.Prefab == "__sprite")
            {
                var root = new GameObject("Peer effect " + state.Target.Id); root.transform.position = new Vector3(state.Pose.X, state.Pose.Y, state.Pose.Z);
                var stageScene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath);
                if (stageScene.isLoaded) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, stageScene);
                var visual = new GameObject("Visual"); visual.transform.SetParent(root.transform, false);
                var image = visual.AddComponent<SpriteRenderer>(); image.sprite = manager.Catalog.Sprite(state.Pose.Sprite);
                image.sortingLayerID = state.SortingLayer; image.sortingOrder = state.SortingOrder;
                if (!state.GroundSprite)
                {
                    root.AddComponent<ActorDepthSorting>().SetGroundOffset(new Vector2(state.GroundOffsetX, state.GroundOffsetY));
                    root.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingLayerID = state.SortingLayer;
                }
                var proxy = root.AddComponent<NetworkEntity>(); manager.Entities.Add(state.Target, proxy); proxy.Initialize(state, manager.Catalog, false); return;
            }
            if (!prefab) { manager.Fail("Peer referenced an unknown entity prefab."); return; }
            var instance = Instantiate(prefab, new Vector3(state.Pose.X, state.Pose.Y, state.Pose.Z), Quaternion.Euler(0, 0, state.Pose.Rotation));
            var world = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath);
            if (world.isLoaded) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance, world);
            if (state.Target.Kind == NetworkTargetKind.Projectile && !state.GroundSprite)
            {
                var depth = instance.GetComponent<ActorDepthSorting>() ?? instance.AddComponent<ActorDepthSorting>();
                depth.SetGroundOffset(new Vector2(state.GroundOffsetX, state.GroundOffsetY));
                instance.GetComponent<UnityEngine.Rendering.SortingGroup>().sortingLayerID = state.SortingLayer;
            }
            var entity = instance.AddComponent<NetworkEntity>();
            manager.Entities.Add(state.Target, entity); entity.Initialize(state, manager.Catalog, false);
        }
        public bool RequestPickup(ItemPickup item, ItemSystem player)
        {
            if (collecting) return false;
            if (!manager.IsRunning) return true;
            if (player.TryGetComponent<PlayerPickupPresentation>(out var presentation) && presentation.IsHolding) return true;
            var entity = item.GetComponent<NetworkEntity>(); var actor = player.GetComponent<NetworkEntity>();
            if (!entity || !actor || !actor.IsOwner) return true;
            if (manager.IsHost) CommitPickup(entity, actor);
            else manager.Send(NetworkEventKind.ItemPickup, entity.State.Target, new NetworkPickupRequest { Player = actor.State.Target.Id });
            return true;
        }
        public void ApplyPickup(NetworkMessage message)
        {
            var request = JsonUtility.FromJson<NetworkPickupRequest>(message.Payload);
            if (request == null || message.Target.Kind != NetworkTargetKind.Item || !manager.Entities.TryGetValue(message.Target, out var item)
                || !manager.Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Player, request.Player), out var player)) return;
            if (manager.IsHost)
            { if (player.State.Owner == message.Sender) CommitPickup(item, player); }
            else if (message.Sender == NetworkPeer.Player1) Collect(item, player);
        }
        private void CommitPickup(NetworkEntity item, NetworkEntity player)
        {
            if (manager.ApplyingOutcome) return;
            if (player.TryGetComponent<PlayerPickupPresentation>(out var presentation) && presentation.IsHolding) return;
            if (item.State.Collected || !item.GetComponent<ItemPickup>() || !player.State.Alive
                || Vector2.Distance(item.transform.position, player.transform.position) > manager.MaximumPickupDistance) return;
            if (Collect(item, player))
                manager.Send(NetworkEventKind.ItemPickup, item.State.Target, new NetworkPickupRequest { Player = player.State.Target.Id });
        }
        private bool Collect(NetworkEntity item, NetworkEntity player)
        {
            if (item.State.Collected) return false;
            collecting = true;
            try
            {
                var pickup = item.GetComponent<ItemPickup>();
                if (!pickup || !pickup.TryCollect(player.GetComponent<ItemSystem>())) return false;
                item.State.Collected = true;
                return true;
            }
            finally { collecting = false; }
        }
        private sealed class Scope : IDisposable
        {
            private Action restore;
            public Scope(Action restore) { this.restore = restore; }
            public void Dispose() { var action = restore; restore = null; action?.Invoke(); }
        }
    }
}
