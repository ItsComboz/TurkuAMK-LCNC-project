using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HorsingAround.Networking
{
    [DefaultExecutionOrder(-1000), DisallowMultipleComponent]
    public sealed class NetworkManager : MonoBehaviour
    {
        [Header("Replication (unscaled seconds)")]
        [SerializeField, Range(15, 20)] private int stateRate = 20;
        [SerializeField, Min(.25f)] private float reliableKeyframeInterval = 2;
        [SerializeField, Min(5)] private float loadingTimeout = 45;
        [SerializeField, Min(64)] private int maximumPendingEvents = 4096;
        [SerializeField, Min(1)] private int eventBudgetPerFrame = 32;
        [Header("Combat validation")]
        [SerializeField, Min(1)] private int maximumDamagePerHit = 2000;
        [SerializeField, Min(.1f)] private float maximumHitOriginDistance = 8;
        [SerializeField, Min(.1f)] private float maximumPickupDistance = 4;

        public static NetworkManager Instance { get; private set; }
        public static bool InCoop => Instance && Instance.transport != null;
        public NetworkPeer LocalPeer { get; private set; }
        public NetworkPeer RemotePeer => LocalPeer == NetworkPeer.Player1 ? NetworkPeer.Player2 : NetworkPeer.Player1;
        public bool IsHost => LocalPeer == NetworkPeer.Player1;
        public float MaximumPickupDistance => maximumPickupDistance;
        public bool IsRunning { get; private set; }
        public bool IsPeerValidated { get; private set; }
        public uint Stage { get; private set; }
        public string Status { get; private set; }
        public NetworkWorldManager World { get; private set; }
        public NetworkLobby Lobby { get; private set; }
        public NetworkCatalog Catalog { get; private set; }
        public NetworkEntity LocalPlayer { get; internal set; }
        public readonly NetworkReplicaStore Replicas = new NetworkReplicaStore();
        public readonly NetworkEventRouter Events = new NetworkEventRouter();
        public readonly Dictionary<NetworkTarget, NetworkEntity> Entities = new Dictionary<NetworkTarget, NetworkEntity>();
        public event Action Changed;

        private WebRtcTransport transport;
        private readonly Queue<byte[]> outgoing = new Queue<byte[]>();
        private readonly Queue<(byte[] Bytes, bool Reliable)> incoming = new Queue<(byte[], bool)>();
        private readonly UTF8Encoding encoding = new UTF8Encoding(false, true);
        private ulong sequence;
        private double nextState, nextKeyframe, nextHello, loadingSince;
        private bool startRequested, disposing, applyingOutcome;
        private string peerMapHash;
        private uint runtimeId;
        private readonly Dictionary<(NetworkPeer, NetworkTarget), ulong> hitWatermarks = new Dictionary<(NetworkPeer, NetworkTarget), ulong>();
        private readonly Dictionary<NetworkTarget, ulong> durableSent = new Dictionary<NetworkTarget, ulong>();
        public bool ApplyingOutcome => applyingOutcome;

        public static NetworkManager Attach(P2PSession session)
        {
            if (Instance) throw new InvalidOperationException("A co-op session is already active.");
            if (!session || !session.IsConnected) throw new InvalidOperationException("Connect both players first.");
            var catalog = Resources.Load<NetworkCatalog>("CoopNetworkCatalog");
            if (!catalog || !catalog.Player) throw new InvalidOperationException("Rebuild the co-op network catalog before starting.");
            var manager = new GameObject("Co-op Network Manager").AddComponent<NetworkManager>();
            Instance = manager; DontDestroyOnLoad(manager.gameObject);
            manager.Catalog = catalog;
            manager.transport = session.TakeTransport();
            manager.LocalPeer = (NetworkPeer)(int)manager.transport.Role;
            manager.Replicas.Begin(manager.transport.SessionId, 0, manager.RemotePeer);
            manager.transport.Message += manager.ReceiveEvents;
            manager.transport.StateMessage += manager.ReceiveState;
            manager.transport.Closed += manager.PeerLeft;
            manager.World = manager.gameObject.AddComponent<NetworkWorldManager>();
            manager.Lobby = manager.gameObject.AddComponent<NetworkLobby>();
            manager.Lobby.Initialize(manager);
            manager.gameObject.AddComponent<NetworkOwnershipManager>();
            SceneManager.sceneLoaded += manager.SceneLoaded;
            manager.SetStatus("Checking peer content and protocol...");
            return manager;
        }
        public static NetworkManager StartCoop(P2PSession session)
        {
            var manager = Attach(session); manager.startRequested = true; return manager;
        }
        public void BeginRun()
        {
            if (!IsHost || !IsPeerValidated || !Lobby.State.BothReady) throw new InvalidOperationException("Both players must ready up in the lobby first.");
            StartStage(new NetworkStageStart { Scene = GameFlow.FirstStageScenePath, Seed = Guid.NewGuid().GetHashCode(), ContentHash = Catalog.ContentHash }, true);
        }
        private void ReceiveEvents(byte[] bytes) => Enqueue(bytes, true);
        private void ReceiveState(byte[] bytes) => Enqueue(bytes, false);
        private void Enqueue(byte[] bytes, bool reliable)
        {
            if (disposing || bytes == null || bytes.Length > 12288) return;
            if (incoming.Count >= maximumPendingEvents) { if (reliable) Fail("Peer event queue overflow."); return; }
            incoming.Enqueue((bytes, reliable));
        }
        private void Update()
        {
            if (transport == null) return;
            transport.Tick();
            if (transport == null) return;
            for (int i = 0; i < eventBudgetPerFrame && incoming.Count > 0; i++)
            {
                var packet = incoming.Dequeue();
                try { Receive(JsonUtility.FromJson<NetworkMessage>(encoding.GetString(packet.Bytes)), packet.Reliable); }
                catch (Exception error) when (error is ArgumentException || error is DecoderFallbackException)
                { Fail("Invalid peer packet."); return; }
                if (transport == null) return;
            }
            for (int i = 0; i < eventBudgetPerFrame && outgoing.Count > 0; i++)
            { if (!transport.TrySend(outgoing.Peek(), true)) break; outgoing.Dequeue(); }
            double now = Time.unscaledTimeAsDouble;
            if (!IsPeerValidated && now >= nextHello)
            { nextHello = now + 1; Send(NetworkEventKind.Hello, new NetworkTarget(NetworkTargetKind.Session), new NetworkHello { ContentHash = Catalog.ContentHash }); }
            if (startRequested && Lobby.CanReady) { startRequested = false; Lobby.ReadyUp(); }
            Lobby.Tick();
            if (loadingSince > 0 && !IsRunning && now - loadingSince > loadingTimeout) { Fail("Co-op stage synchronization timed out."); return; }
            if (!IsRunning) return;
            if (now >= nextState) { nextState = now + 1d / stateRate; SendOwned(false); }
            if (now >= nextKeyframe) { nextKeyframe = now + reliableKeyframeInterval; SendOwned(true); }
        }
        public void Send<T>(NetworkEventKind kind, NetworkTarget target, T payload, bool reliable = true)
        {
            if (transport == null || disposing) return;
            var message = new NetworkMessage { Session = transport.SessionId, Stage = Stage, Sender = LocalPeer,
                Sequence = ++sequence, Event = kind, Target = target, Payload = JsonUtility.ToJson(payload) };
            byte[] bytes = encoding.GetBytes(JsonUtility.ToJson(message));
            if (bytes.Length > 12288) { Fail("Co-op packet exceeds its bounded channel size."); return; }
            if (!reliable) { transport.TrySend(bytes, false); return; }
            if (outgoing.Count >= maximumPendingEvents) { Fail("Outgoing co-op event queue overflow."); return; }
            outgoing.Enqueue(bytes);
        }
        private void Receive(NetworkMessage message, bool reliable)
        {
            if (message == null || message.Protocol != NetworkMessage.CurrentProtocol || message.Session != transport.SessionId || message.Sender != RemotePeer) return;
            if (!reliable && message.Event != NetworkEventKind.PlayerState && message.Event != NetworkEventKind.EnemyState) return;
            if (reliable && message.Event == NetworkEventKind.StartStage && !IsHost && IsPeerValidated && message.Stage == Stage + 1)
            {
                var start = JsonUtility.FromJson<NetworkStageStart>(message.Payload);
                if (start == null || start.ContentHash != Catalog.ContentHash || start.Scene != GameFlow.FirstStageScenePath) { Fail("Peer stage/content mismatch."); return; }
                StartStage(start, false); return;
            }
            if (!Replicas.AcceptEnvelope(message, reliable)) return;
            if (message.Event == NetworkEventKind.Hello || message.Event == NetworkEventKind.HelloAccepted)
            {
                if (!reliable || Stage != 0 || message.Target.Kind != NetworkTargetKind.Session) return;
                var hello = JsonUtility.FromJson<NetworkHello>(message.Payload);
                if (hello == null || hello.ContentHash != Catalog.ContentHash) { Fail("The peers use different game content. Install the same build."); return; }
                IsPeerValidated = true;
                if (message.Event == NetworkEventKind.Hello) Send(NetworkEventKind.HelloAccepted, message.Target, hello);
                SetStatus("Both peers validated. Player 1 can start co-op."); return;
            }
            if (!IsPeerValidated) return;
            switch (message.Event)
            {
                case NetworkEventKind.LobbyPresence:
                    if (reliable && message.Target.Kind == NetworkTargetKind.Session) Lobby.Receive(message);
                    break;
                case NetworkEventKind.StageReady:
                    if (IsHost) { peerMapHash = JsonUtility.FromJson<NetworkHello>(message.Payload)?.ContentHash; NotifyMapBound(); }
                    break;
                case NetworkEventKind.Baseline:
                case NetworkEventKind.WorldState:
                case NetworkEventKind.PlayerState:
                case NetworkEventKind.EnemyState:
                case NetworkEventKind.EnemySpawn:
                case NetworkEventKind.ProjectileSpawn:
                    ApplyBatch(message, reliable); break;
                case NetworkEventKind.BaselineAccepted:
                    if (IsHost) { Send(NetworkEventKind.WorldState, new NetworkTarget(NetworkTargetKind.Session), new NetworkHello { ContentHash = "running" }); Resume(); }
                    else if (message.Target.Kind == NetworkTargetKind.World) Send(NetworkEventKind.BaselineAccepted, message.Target, new NetworkHello());
                    break;
                case NetworkEventKind.EnemyHitRequest: ApplyHit(message); break;
                case NetworkEventKind.EnemyStatusRequest: ApplyStatus(message); break;
                case NetworkEventKind.DamageCredit:
                    var credit = JsonUtility.FromJson<NetworkDamageCredit>(message.Payload);
                    if (message.Sender == NetworkPeer.Player1 && credit != null && credit.Damage > 0 && LocalPlayer && credit.Player == LocalPlayer.State.Target.Id)
                        LocalPlayer.GetComponent<ItemSystem>().RegisterDamageDealt(credit.Damage);
                    break;
                case NetworkEventKind.PlayerDamage: ApplyPlayerDamage(message); break;
                case NetworkEventKind.PlayerSlowdown: ApplySlowdown(message); break;
                case NetworkEventKind.PlayerAttack:
                case NetworkEventKind.EnemyAttack:
                    if (!Entities.TryGetValue(message.Target, out var attacker) || attacker.State.Owner != message.Sender) return;
                    break; // Presentation is sampled from the owner's actual animation; never re-run a remote hitbox.
                case NetworkEventKind.ItemPickup: World.ApplyPickup(message); break;
                case NetworkEventKind.StageComplete:
                    if (!IsHost && reliable) ApplyOutcome(JsonUtility.FromJson<NetworkHello>(message.Payload)?.ContentHash == "win");
                    break;
                case NetworkEventKind.Despawn:
                    if (Entities.TryGetValue(message.Target, out var removed) && removed.State.Owner == message.Sender)
                    { Replicas.Remove(message.Target, ulong.MaxValue); Entities.Remove(message.Target); Destroy(removed.gameObject); }
                    break;
                case NetworkEventKind.ResyncRequest: if (IsHost) World.SendBaseline(); break;
                case NetworkEventKind.Leave: Fail("Your co-op peer left the session."); break;
            }
            Events.Dispatch(message);
        }
        private void ApplyBatch(NetworkMessage message, bool reliable)
        {
            if (message.Event == NetworkEventKind.WorldState && message.Target.Kind == NetworkTargetKind.Session)
            { if (!IsHost && reliable && JsonUtility.FromJson<NetworkHello>(message.Payload)?.ContentHash == "running") Resume(); return; }
            var batch = JsonUtility.FromJson<NetworkStateBatch>(message.Payload);
            if (batch?.Entities == null || batch.Entities.Length > 16) return;
            foreach (var state in batch.Entities)
            {
                if (state == null) continue;
                if (!Replicas.Entities.ContainsKey(state.Target))
                {
                    if (!reliable || !Replicas.Spawn(message.Sender, state)) continue;
                    World.SpawnReplica(state);
                }
                else if (!Replicas.Apply(message.Sender, state, !reliable)) continue;
                if (Entities.TryGetValue(state.Target, out var entity) && !entity.IsOwner
                    && Replicas.Entities.TryGetValue(state.Target, out var canonical)) entity.Apply(canonical);
                // Consumers subscribe to an entity target, irrespective of how
                // many entity states happened to share a transport packet.
                if (!state.Target.Equals(message.Target) && Replicas.Entities.TryGetValue(state.Target, out var accepted))
                    Events.Dispatch(new NetworkMessage { Protocol = message.Protocol, Session = message.Session, Stage = message.Stage,
                        Sender = message.Sender, Sequence = message.Sequence, Event = message.Event, Target = state.Target,
                        Payload = JsonUtility.ToJson(new NetworkStateBatch { Entities = new[] { accepted.Copy() } }) });
            }
        }
        private void SendOwned(bool reliable)
        {
            var states = Entities.Values.Where(e => e && e.IsOwner).Select(e => e.Capture()).ToArray();
            foreach (var state in states) Replicas.Apply(LocalPeer, state, false);
            if (!reliable)
            {
                foreach (var state in states)
                    if (!durableSent.TryGetValue(state.Target, out ulong sent) || sent < state.Revision)
                    {
                        durableSent[state.Target] = state.Revision;
                        Send(NetworkEventKind.WorldState, new NetworkTarget(NetworkTargetKind.World), new NetworkStateBatch { Entities = new[] { state } });
                    }
            }
            for (int i = 0; i < states.Length; i += 8)
                Send(reliable ? NetworkEventKind.WorldState : NetworkEventKind.EnemyState, new NetworkTarget(NetworkTargetKind.World),
                    new NetworkStateBatch { Entities = states.Skip(i).Take(8).ToArray() }, reliable);
        }
        internal void Register(NetworkEntity entity, NetworkEntityState state)
        {
            Entities.Add(state.Target, entity); Replicas.Spawn(NetworkPeer.Player1, state);
            entity.Initialize(state, Catalog, state.Owner == LocalPeer);
        }
        public void RegisterTransient(GameObject value, bool groundSprite = false)
        {
            if (!IsRunning || !value || value.GetComponent<NetworkEntity>()) return;
            var image = value.GetComponentInChildren<SpriteRenderer>();
            if (!image || Catalog.SpriteId(image.sprite) == 0) return;
            var entity = value.AddComponent<NetworkEntity>();
            var pose = new NetworkPose { X = value.transform.position.x, Y = value.transform.position.y };
            var state = new NetworkEntityState { Target = new NetworkTarget(NetworkTargetKind.Projectile, (uint)LocalPeer * 1000000 + ++runtimeId),
                Owner = LocalPeer, Prefab = "__sprite", GroundSprite = groundSprite, SortingOrder = image.sortingOrder, Pose = pose };
            Register(entity, state); state = entity.Capture(); Replicas.Apply(LocalPeer, state, false);
            Send(NetworkEventKind.ProjectileSpawn, state.Target, new NetworkStateBatch { Entities = new[] { state } });
        }
        public void NotifyMapBound()
        {
            if (!World.IsBound) return;
            if (!IsHost) Send(NetworkEventKind.StageReady, new NetworkTarget(NetworkTargetKind.World), new NetworkHello { ContentHash = World.MapHash });
            else if (peerMapHash != null)
            {
                if (peerMapHash != World.MapHash) { Fail("Generated map differs between peers."); return; }
                World.SendBaseline();
            }
        }
        private void StartStage(NetworkStageStart start, bool announce)
        {
            Events.Clear();
            Stage++; IsRunning = false; Entities.Clear(); LocalPlayer = null; peerMapHash = null; hitWatermarks.Clear(); durableSent.Clear();
            Replicas.Begin(transport.SessionId, Stage, RemotePeer); loadingSince = Time.unscaledTimeAsDouble;
            World.Configure(start.Seed); ItemPoolRunState.BeginNewRun();
            if (announce) Send(NetworkEventKind.StartStage, new NetworkTarget(NetworkTargetKind.Session), start);
            applyingOutcome = false; Time.timeScale = 1; Lobby.EnterStage();
            SceneManager.LoadSceneAsync(start.Scene, LoadSceneMode.Single);
            SetStatus("Synchronizing Stage 1...");
        }
        public void Resume()
        {
            if (!World.IsBound) return;
            IsRunning = true; loadingSince = 0; Time.timeScale = 1;
            nextKeyframe = 0; SetStatus("Co-op running.");
        }
        public bool ForwardHit(Component target, int damage, Vector2 origin, bool knockback)
        {
            var entity = target.GetComponent<NetworkEntity>();
            if (!entity || entity.IsOwner) return false;
            if (IsRunning && LocalPlayer) Send(NetworkEventKind.EnemyHitRequest, entity.State.Target, new NetworkHitRequest {
                Attack = ++runtimeId, OwnershipVersion = entity.State.OwnershipVersion, Player = LocalPlayer.State.Target.Id, Damage = damage, OriginX = origin.x, OriginY = origin.y, Knockback = knockback });
            return true;
        }
        public void NotifyAttack(Component source, Vector2 direction)
        {
            var entity = source.GetComponent<NetworkEntity>();
            if (!IsRunning || !entity || !entity.IsOwner) return;
            Send(entity.Target.Kind == NetworkTargetKind.Player ? NetworkEventKind.PlayerAttack : NetworkEventKind.EnemyAttack,
                entity.Target, new NetworkAttack { Attack = ++runtimeId, X = direction.x, Y = direction.y });
        }
        private void ApplyHit(NetworkMessage message)
        {
            if (message.Target.Kind != NetworkTargetKind.Enemy || !Entities.TryGetValue(message.Target, out var entity) || !entity.IsOwner || !entity.State.Alive) return;
            var hit = JsonUtility.FromJson<NetworkHitRequest>(message.Payload);
            if (hit == null || hit.Attack == 0 || hit.OwnershipVersion != entity.State.OwnershipVersion || hit.Damage <= 0 || hit.Damage > maximumDamagePerHit || !Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Player, hit.Player), out var player)
                || player.State.Owner != message.Sender || !new NetworkPose { X = hit.OriginX, Y = hit.OriginY }.IsFinite
                || Vector2.Distance(entity.transform.position, new Vector2(hit.OriginX, hit.OriginY)) > maximumHitOriginDistance) return;
            var key = (message.Sender, message.Target);
            if (hitWatermarks.TryGetValue(key, out ulong previous) && hit.Attack <= previous) return;
            hitWatermarks[key] = hit.Attack;
            var health = entity.GetComponents<MonoBehaviour>().OfType<IItemDamageable>().FirstOrDefault();
            int dealt = health?.TakeItemDamage(hit.Damage, new Vector2(hit.OriginX, hit.OriginY), hit.Knockback) ?? 0;
            player.GetComponent<ItemSystem>().RegisterDamageDealt(dealt);
            SendOwned(true);
        }
        public bool ForwardCredit(ItemSystem player, int damage)
        {
            var entity = player.GetComponent<NetworkEntity>();
            if (!entity || entity.IsOwner) return false;
            if (IsHost && damage > 0) Send(NetworkEventKind.DamageCredit, entity.State.Target, new NetworkDamageCredit { Player = entity.State.Target.Id, Damage = damage });
            return true;
        }
        public bool ForwardStatus(Component target, int damage, float interval, float duration, bool poison, ItemSystem owner)
        {
            var entity = target.GetComponent<NetworkEntity>();
            if (!entity || entity.IsOwner) return false;
            var player = owner ? owner.GetComponent<NetworkEntity>() : null;
            if (IsRunning && player && player.IsOwner) Send(NetworkEventKind.EnemyStatusRequest, entity.State.Target, new NetworkStatusRequest {
                Player = player.State.Target.Id, OwnershipVersion = entity.State.OwnershipVersion, Damage = damage, Interval = interval, Duration = duration, Poison = poison });
            return true;
        }
        private void ApplyStatus(NetworkMessage message)
        {
            if (message.Target.Kind != NetworkTargetKind.Enemy || !Entities.TryGetValue(message.Target, out var target) || !target.IsOwner) return;
            var status = JsonUtility.FromJson<NetworkStatusRequest>(message.Payload);
            if (status == null || status.OwnershipVersion != target.State.OwnershipVersion || status.Damage < 1 || status.Damage > maximumDamagePerHit
                || !(status.Interval >= .05f && status.Interval <= 30) || !(status.Duration > 0 && status.Duration <= 60)
                || !Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Player, status.Player), out var player) || player.State.Owner != message.Sender) return;
            var health = target.GetComponents<MonoBehaviour>().FirstOrDefault(c => c is IItemDamageable);
            if (status.Poison) PoisonDamageEffect.TryApply(health, status.Damage, status.Interval, status.Duration, null, player.GetComponent<ItemSystem>());
            else FireDamageEffect.TryApply(health, status.Damage, status.Interval, status.Duration, null, player.GetComponent<ItemSystem>());
        }
        public bool ForwardPlayerDamage(PlayerHealthFunctionality health, int damage, bool ignoreCooldown)
        {
            var entity = health.GetComponent<NetworkEntity>();
            if (!entity || entity.IsOwner) return false;
            if (IsHost && IsRunning) Send(NetworkEventKind.PlayerDamage, entity.State.Target, new NetworkPlayerDamage { Damage = damage, IgnoreCooldown = ignoreCooldown });
            return true;
        }
        private void ApplyPlayerDamage(NetworkMessage message)
        {
            if (message.Sender != NetworkPeer.Player1 || !Entities.TryGetValue(message.Target, out var entity) || !entity.IsOwner || message.Target.Kind != NetworkTargetKind.Player) return;
            var damage = JsonUtility.FromJson<NetworkPlayerDamage>(message.Payload);
            if (damage != null && damage.Damage > 0 && damage.Damage <= maximumDamagePerHit) entity.GetComponent<PlayerHealthFunctionality>().TakeDamage(damage.Damage, damage.IgnoreCooldown);
        }
        public bool ForwardSlowdown(MovementSlowdown player, MonoBehaviour source, float multiplier, bool active)
        {
            var entity = player.GetComponent<NetworkEntity>();
            if (!entity || entity.IsOwner) return false;
            var origin = source ? source.GetComponent<NetworkEntity>() : null;
            if (IsHost && IsRunning && origin && entity.Target.Kind == NetworkTargetKind.Player)
                Send(NetworkEventKind.PlayerSlowdown, entity.Target, new NetworkSlowdown { Source = origin.NetworkId, Multiplier = multiplier, Active = active });
            return true;
        }
        private void ApplySlowdown(NetworkMessage message)
        {
            if (message.Sender != NetworkPeer.Player1 || message.Target.Kind != NetworkTargetKind.Player
                || !Entities.TryGetValue(message.Target, out var player) || !player.IsOwner) return;
            var slow = JsonUtility.FromJson<NetworkSlowdown>(message.Payload);
            if (slow == null || !(slow.Multiplier >= 0 && slow.Multiplier <= 1)
                || !Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Projectile, slow.Source), out var origin)) return;
            var movement = player.GetComponent<MovementSlowdown>();
            if (slow.Active) movement.ApplySlowdown(origin, slow.Multiplier); else movement.RemoveSlowdown(origin);
        }
        public void NotifyDespawn(NetworkEntity entity)
        {
            if (disposing || !IsRunning) return;
            Send(NetworkEventKind.Despawn, entity.State.Target, new NetworkHello());
            Replicas.Remove(entity.State.Target, ulong.MaxValue); Entities.Remove(entity.State.Target);
        }
        public void CompleteStage(bool win)
        {
            if (!IsHost || applyingOutcome) return;
            Send(NetworkEventKind.StageComplete, new NetworkTarget(NetworkTargetKind.World), new NetworkHello { ContentHash = win ? "win" : "loss" });
            ApplyOutcome(win);
        }
        private void ApplyOutcome(bool win)
        {
            if (applyingOutcome) return; applyingOutcome = true;
            if (Lobby.LocalInLobby) return;
            LocalPlayer?.GetComponent<PlayerDeathSequence>()?.PlayNetworkOutcome(win);
        }
        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.path == GameFlow.MainMenuScenePath) Lobby.MenuLoaded(scene);
        }
        internal void NotifyLobbyChanged() => Changed?.Invoke();
        private void PeerLeft() => Fail("Your co-op peer disconnected.");
        private void SetStatus(string value) { Status = value; Changed?.Invoke(); }
        public void Fail(string reason)
        {
            SetStatus(reason); Debug.LogWarning(reason, this);
            bool returnToMenu = Stage > 0 && !Lobby.LocalInLobby;
            if (Stage > 0 && Lobby.LocalInLobby && SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath).isLoaded)
                SceneManager.UnloadSceneAsync(GameFlow.FirstStageScenePath);
            StopSession();
            if (returnToMenu) { Time.timeScale = 1; if (!SceneTransition.IsTransitioning) SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath); }
        }
        public void StopSession()
        {
            if (disposing) return; disposing = true;
            SceneManager.sceneLoaded -= SceneLoaded;
            if (transport != null) { transport.Message -= ReceiveEvents; transport.StateMessage -= ReceiveState; transport.Closed -= PeerLeft; transport.Dispose(); transport = null; }
            IsRunning = false; Events.Clear(); incoming.Clear(); outgoing.Clear(); Entities.Clear();
            Time.timeScale = 1;
            if (Instance == this) Instance = null; Destroy(gameObject);
        }
        private void OnDestroy() { if (!disposing) StopSession(); }
    }
}
