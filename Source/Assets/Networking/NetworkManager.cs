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
        private static readonly Unity.Profiling.ProfilerMarker SendStateMarker = new("Coop.SendOwned");
        private static readonly Unity.Profiling.ProfilerMarker ApplyStateMarker = new("Coop.ApplyBatch");
        private static readonly Unity.Profiling.ProfilerMarker HitMarker = new("Coop.ApplyHit");
        [Header("Replication (unscaled seconds)")]
        [SerializeField, Range(15, 20)] private int stateRate = 20;
        [SerializeField, Min(.25f)] private float reliableKeyframeInterval = 2;
        [Tooltip("Repeat the final pose for several unreliable ticks after stopping; reliable keyframes still repair any remaining loss.")]
        [SerializeField, Range(.15f, 1)] private float motionResendDuration = .35f;
        [SerializeField, Min(5)] private float loadingTimeout = 45;
        [SerializeField, Min(64)] private int maximumPendingEvents = 4096;
        [SerializeField, Min(1)] private int eventBudgetPerFrame = 32;
        [Header("Combat validation")]
        [SerializeField, Min(1)] private int maximumDamagePerHit = 2000;
        [SerializeField, Min(.1f)] private float maximumHitOriginDistance = 8;
        [SerializeField, Min(.1f)] private float maximumPickupDistance = 4;
        [Header("Session liveness (unscaled seconds)")]
        [SerializeField, Min(.25f)] private float heartbeatInterval = 1;
        [SerializeField, Min(3)] private float peerSilenceTimeout = 8;
        [SerializeField, Min(.25f)] private float leaveAcknowledgementTimeout = 2;
        [SerializeField, Min(.05f)] private float leaveAcknowledgementGrace = .2f;

        public static NetworkManager Instance { get; private set; }
        public static bool InCoop => Instance && Instance.transport != null;
        public NetworkPeer LocalPeer { get; private set; }
        public NetworkPeer RemotePeer => LocalPeer == NetworkPeer.Player1 ? NetworkPeer.Player2 : NetworkPeer.Player1;
        public bool IsHost => LocalPeer == NetworkPeer.Player1;
        public float MaximumPickupDistance => maximumPickupDistance;
        public bool IsRunning { get; private set; }
        public bool IsPeerValidated { get; private set; }
        public bool IsLeaving { get; private set; }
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
        private readonly Dictionary<ulong, (NetworkTarget Player, SlabMihailHealth Boss, int Maximum, double Expires)> pendingBossDamage = new();
        private readonly List<ulong> expiredBossDamage = new();
        private ulong sequence;
        private double nextState, nextKeyframe, nextHello, loadingSince;
        private bool startRequested, disposing, applyingOutcome;
        private double lastPeerActivity, nextHeartbeat, leaveDeadline, peerCloseAfter;
        private ulong localLeaveSequence, remoteLeaveSequence;
        private byte[] leavePacket, leaveAcknowledgement;
        private bool canContinueAfterLeave;
        private string peerMapHash;
        private uint runtimeId;
        private readonly Dictionary<(NetworkPeer, NetworkTarget), ulong> hitWatermarks = new Dictionary<(NetworkPeer, NetworkTarget), ulong>();
        private readonly Dictionary<NetworkTarget, ulong> durableSent = new Dictionary<NetworkTarget, ulong>();
        private readonly List<NetworkEntityState> capturedStates = new(128);
        private readonly List<NetworkEntityState> motionStates = new(128);
        private readonly Dictionary<NetworkTarget, (NetworkPose Pose, double ChangedAt)> lastMotion = new();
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
            manager.gameObject.AddComponent<NetworkReplicationTick>();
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
            if (!IsHost || !IsPeerValidated || IsLeaving || !Lobby.State.BothReady) throw new InvalidOperationException("Both players must ready up in the lobby first.");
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
                try
                {
                    string json = encoding.GetString(packet.Bytes);
                    if (packet.Reliable) Receive(JsonUtility.FromJson<NetworkMessage>(json), true);
                    else
                    {
                        var motion = JsonUtility.FromJson<NetworkStatePacket>(json);
                        if (motion != null && motion.Entities != null)
                            ReceivePacket(new NetworkMessage { Protocol = motion.Protocol, Session = motion.Session, Stage = motion.Stage,
                                Sender = motion.Sender, Sequence = motion.Sequence, Event = NetworkEventKind.EnemyState,
                                Target = new NetworkTarget(NetworkTargetKind.World) }, false, motion.Entities);
                    }
                }
                catch (Exception error) when (error is ArgumentException || error is DecoderFallbackException)
                { Fail("Invalid peer packet."); return; }
                if (transport == null) return;
            }
            double now = Time.unscaledTimeAsDouble;
            if (IsLeaving) { AdvanceLeave(now); return; }
            if (IsPeerValidated)
            {
                float silenceLimit = Mathf.Max(peerSilenceTimeout, heartbeatInterval * 3);
                if (loadingSince > 0 && !IsRunning) silenceLimit = Mathf.Max(silenceLimit, loadingTimeout);
                if (now - lastPeerActivity > silenceLimit)
                { SetStatus("Your co-op peer stopped responding. Continuing solo."); FinishSession(true); return; }
                if (now >= nextHeartbeat)
                {
                    nextHeartbeat = now + heartbeatInterval;
                    transport.TrySend(SessionPacket(NetworkEventKind.SessionHeartbeat, 0), true);
                }
            }
            if (!IsPeerValidated && now >= nextHello)
            { nextHello = now + 1; Send(NetworkEventKind.Hello, new NetworkTarget(NetworkTargetKind.Session), new NetworkHello { ContentHash = Catalog.ContentHash }); }
            if (startRequested && Lobby.CanReady) { startRequested = false; Lobby.ReadyUp(); }
            Lobby.Tick();
            if (loadingSince > 0 && !IsRunning && now - loadingSince > loadingTimeout) { Fail("Co-op stage synchronization timed out."); return; }
        }
        // Receive before gameplay; capture after animations and feedback. A
        // swing/hit can leave on the same frame instead of waiting for Update.
        internal void PublishFrame()
        {
            if (transport == null || IsLeaving) return;
            double now = Time.unscaledTimeAsDouble;
            if (IsRunning && !Lobby.State.BothPresent)
            {
                if (now >= nextKeyframe)
                {
                    nextKeyframe = now + reliableKeyframeInterval;
                    nextState = now + 1d / stateRate; SendOwned(true);
                }
                else if (now >= nextState)
                {
                    double period = 1d / stateRate;
                    // Keep the 20 Hz clock through ordinary frame jitter,
                    // without sending a burst of catch-up packets after a stall.
                    nextState += (Math.Floor((now - nextState) / period) + 1) * period;
                    SendOwned(false);
                }
            }
            for (int i = 0; i < eventBudgetPerFrame && outgoing.Count > 0 && transport != null; i++)
            { if (!transport.TrySend(outgoing.Peek(), true)) break; outgoing.Dequeue(); }
        }
        public void Send<T>(NetworkEventKind kind, NetworkTarget target, T payload, bool reliable = true)
        {
            if (transport == null || disposing || IsLeaving) return;
            var message = new NetworkMessage { Session = transport.SessionId, Stage = Stage, Sender = LocalPeer,
                Sequence = ++sequence, Event = kind, Target = target, Payload = JsonUtility.ToJson(payload) };
            byte[] bytes = encoding.GetBytes(JsonUtility.ToJson(message));
            if (bytes.Length > 12288) { Fail("Co-op packet exceeds its bounded channel size."); return; }
            if (!reliable) { transport.TrySend(bytes, false); return; }
            if (outgoing.Count >= maximumPendingEvents) { Fail("Outgoing co-op event queue overflow."); return; }
            outgoing.Enqueue(bytes);
        }
        private void Receive(NetworkMessage message, bool reliable) => ReceivePacket(message, reliable, null);
        private void ReceivePacket(NetworkMessage message, bool reliable, NetworkEntityState[] motion)
        {
            if (message == null || message.Protocol != NetworkMessage.CurrentProtocol || message.Session != transport.SessionId || message.Sender != RemotePeer) return;
            if (!reliable && message.Event != NetworkEventKind.PlayerState && message.Event != NetworkEventKind.EnemyState) return;
            // Session shutdown/liveness survives stage transitions: the two peers can be
            // in different stage epochs while returning to the lobby or starting a rematch.
            if (reliable && message.Target.Kind == NetworkTargetKind.Session && message.Target.Id == 0 && message.Sequence > 0)
            {
                if (message.Event == NetworkEventKind.Leave || message.Event == NetworkEventKind.LeaveAccepted)
                { ReceiveLeave(message); return; }
                if (message.Event == NetworkEventKind.SessionHeartbeat)
                {
                    // A direct heartbeat can overtake our queued HelloAccepted. Never
                    // let an ignored pre-validation heartbeat advance the event watermark.
                    if (IsPeerValidated) lastPeerActivity = Time.unscaledTimeAsDouble;
                    return;
                }
            }
            if (IsLeaving) return;
            if (reliable && message.Event == NetworkEventKind.StartStage && !IsHost && IsPeerValidated && message.Stage == Stage + 1)
            {
                var start = JsonUtility.FromJson<NetworkStageStart>(message.Payload);
                if (start == null || start.ContentHash != Catalog.ContentHash || start.Scene != GameFlow.FirstStageScenePath) { Fail("Peer stage/content mismatch."); return; }
                StartStage(start, false); return;
            }
            if (!Replicas.AcceptEnvelope(message, reliable)) return;
            lastPeerActivity = Time.unscaledTimeAsDouble;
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
                    ApplyBatch(message, reliable, motion); break;
                case NetworkEventKind.ProjectileSpawn:
                    if (!reliable || !ApplyProjectileStart(message)) ApplyBatch(message, reliable, motion);
                    break;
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
                case NetworkEventKind.PlayerDamage: if (reliable) ApplyPlayerDamage(message); break;
                case NetworkEventKind.PlayerDamageResult: if (reliable) ApplyPlayerDamageResult(message); break;
                case NetworkEventKind.PlayerSlowdown: ApplySlowdown(message); break;
                case NetworkEventKind.ReviveHold:
                    if (!reliable) break;
                    var hold = JsonUtility.FromJson<NetworkReviveHold>(message.Payload);
                    if (hold != null && message.Target.Kind == NetworkTargetKind.Player
                        && Entities.TryGetValue(message.Target, out var downed) && downed && downed.IsOwner
                        && Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Player, hold.Reviver), out var helper)
                        && helper && helper.OwnerId == message.Sender && !Lobby.State.IsPresent(message.Sender))
                        downed.GetComponent<CoopRevive>()?.ReceiveHold(helper, hold.LifeVersion, hold.Held);
                    break;
                case NetworkEventKind.PlayerAttack:
                case NetworkEventKind.EnemyAttack:
                    if (!Entities.TryGetValue(message.Target, out var attacker) || attacker.State.Owner != message.Sender) return;
                    break; // Presentation is sampled from the owner's actual animation; never re-run a remote hitbox.
                case NetworkEventKind.ItemPickup: World.ApplyPickup(message); break;
                case NetworkEventKind.AudioCue:
                    if (reliable) ReceiveSound(message);
                    break;
                case NetworkEventKind.StageComplete:
                    if (!IsHost && reliable) ApplyOutcome(JsonUtility.FromJson<NetworkHello>(message.Payload)?.ContentHash == "win");
                    break;
                case NetworkEventKind.Despawn:
                    // A confirmed pickup may already have destroyed its local
                    // visual before the owner's ordered despawn arrives.
                    if (Replicas.Entities.TryGetValue(message.Target, out var replica) && replica.Owner == message.Sender)
                    {
                        Replicas.Remove(message.Target, ulong.MaxValue);
                        Entities.TryGetValue(message.Target, out var removed); Entities.Remove(message.Target);
                        bool visualCleanup = removed && message.Target.Kind == NetworkTargetKind.Projectile && ReceiveProjectileEnd(removed, message.Payload);
                        if (removed && !visualCleanup) Destroy(removed.gameObject);
                    }
                    break;
                case NetworkEventKind.ResyncRequest: if (IsHost) World.SendBaseline(); break;
            }
            // Preserve the public targeted-event payload without rebuilding nested JSON
            // on the ordinary motion path, where there are no batch listeners.
            if (motion != null && Events.HasListeners(message.Target))
                message.Payload = JsonUtility.ToJson(new NetworkStateBatch { Entities = motion });
            Events.Dispatch(message);
        }
        private void ApplyBatch(NetworkMessage message, bool reliable, NetworkEntityState[] motion = null)
        {
            using var profile = ApplyStateMarker.Auto();
            if (message.Event == NetworkEventKind.WorldState && message.Target.Kind == NetworkTargetKind.Session)
            { if (!IsHost && reliable && JsonUtility.FromJson<NetworkHello>(message.Payload)?.ContentHash == "running") Resume(); return; }
            var states = motion ?? JsonUtility.FromJson<NetworkStateBatch>(message.Payload)?.Entities;
            if (states == null || states.Length > 16) return;
            foreach (var state in states)
            {
                if (state == null) continue;
                if (!Replicas.Entities.ContainsKey(state.Target))
                {
                    if (!reliable || !Replicas.Spawn(message.Sender, state)) continue;
                    World.SpawnReplica(state);
                }
                else if (!Replicas.Apply(message.Sender, state, !reliable)) continue;
                World.Observe(state);
                if (Entities.TryGetValue(state.Target, out var entity) && entity && !entity.IsOwner
                    && Replicas.Entities.TryGetValue(state.Target, out var canonical)) entity.Apply(canonical);
                // Consumers subscribe to an entity target, irrespective of how
                // many entity states happened to share a transport packet.
                if (!state.Target.Equals(message.Target) && Events.HasListeners(state.Target)
                    && Replicas.Entities.TryGetValue(state.Target, out var accepted))
                    Events.Dispatch(new NetworkMessage { Protocol = message.Protocol, Session = message.Session, Stage = message.Stage,
                        Sender = message.Sender, Sequence = message.Sequence, Event = message.Event, Target = state.Target,
                        Payload = JsonUtility.ToJson(new NetworkStateBatch { Entities = new[] { accepted.Copy() } }) });
            }
        }
        private bool ApplyProjectileStart(NetworkMessage message)
        {
            var start = JsonUtility.FromJson<NetworkProjectileStart>(message.Payload);
            if (start == null || start.Prefab == 0) return false; // Generic animated transients retain their sampled state.
            var prefab = Catalog.Prefab(start.Prefab);
            var shot = prefab ? prefab.GetComponent<ItemProjectile>() : null;
            var image = prefab ? NetworkEntity.FindVisual(prefab) : null;
            var velocity = new Vector2(start.VelocityX, start.VelocityY);
            if (!shot || !image || message.Target.Kind != NetworkTargetKind.Projectile || !float.IsFinite(start.GroundHeight)
                || Mathf.Abs(start.GroundHeight) > 100 || !new NetworkPose { X = start.X, Y = start.Y, VelocityX = start.VelocityX, VelocityY = start.VelocityY }.IsFinite
                || velocity.sqrMagnitude < .000001f) return true;
            float angle = Mathf.Atan2(velocity.y, velocity.x) * Mathf.Rad2Deg;
            var offset = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 0, angle), prefab.transform.localScale).inverse.MultiplyVector(Vector3.down * start.GroundHeight);
            var tint = image.transform == prefab.transform ? shot.ProjectileTint : image.color;
            Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Player, (uint)message.Sender), out var shooter);
            var group = shooter ? shooter.GetComponent<UnityEngine.Rendering.SortingGroup>() : null;
            var state = new NetworkEntityState { Target = message.Target, Owner = message.Sender,
                Prefab = Catalog.Prefabs[start.Prefab - 1].Id, SortingLayer = group ? group.sortingLayerID : image.sortingLayerID, SortingOrder = image.sortingOrder,
                GroundOffsetX = offset.x, GroundOffsetY = offset.y,
                Pose = new NetworkPose { X = start.X, Y = start.Y, Z = prefab.transform.position.z, VelocityX = velocity.x, VelocityY = velocity.y,
                    Sequence = 1, Rotation = angle, Sprite = Catalog.SpriteId(image.sprite), Material = Catalog.MaterialId(image.sharedMaterial),
                    RootScaleX = prefab.transform.localScale.x, RootScaleY = prefab.transform.localScale.y,
                    VisualX = image.transform == prefab.transform ? 0 : image.transform.localPosition.x,
                    VisualY = image.transform == prefab.transform ? 0 : image.transform.localPosition.y,
                    VisualScaleX = image.transform == prefab.transform ? 1 : image.transform.localScale.x,
                    VisualScaleY = image.transform == prefab.transform ? 1 : image.transform.localScale.y,
                    VisualRotation = image.transform == prefab.transform ? 0 : image.transform.localEulerAngles.z,
                    Red = tint.r, Green = tint.g, Blue = tint.b, Alpha = tint.a } };
            if (Replicas.Spawn(message.Sender, state)) World.SpawnReplica(state);
            return true;
        }
        private void SendOwned(bool reliable)
        {
            using var profile = SendStateMarker.Auto();
            capturedStates.Clear();
            // Straight shots are completely determined by their release packet.
            // Their peer advances them locally until the reliable end event.
            foreach (var entity in Entities.Values) if (entity && entity.IsOwner && !entity.HasAnalyticFlight) capturedStates.Add(entity.Capture());
            var states = capturedStates;
            foreach (var state in states) Replicas.Apply(LocalPeer, state, false);
            foreach (var state in states) World.Observe(state);
            if (reliable) foreach (var state in states) durableSent[state.Target] = state.Revision;
            if (!reliable)
            {
                foreach (var state in states)
                    if (!durableSent.TryGetValue(state.Target, out ulong sent) || sent < state.Revision)
                    {
                        durableSent[state.Target] = state.Revision;
                        Send(NetworkEventKind.WorldState, new NetworkTarget(NetworkTargetKind.World), new NetworkStateBatch { Entities = new[] { state } });
                    }
            }
            motionStates.Clear(); double now = Time.unscaledTimeAsDouble;
            foreach (var state in states)
            {
                if (!lastMotion.TryGetValue(state.Target, out var previous) || !state.Pose.SameContent(previous.Pose))
                { previous = (state.Pose, now); lastMotion[state.Target] = previous; }
                if (reliable || state.Downed || now - previous.ChangedAt <= motionResendDuration) motionStates.Add(state);
            }
            for (int i = 0; i < motionStates.Count; i += 8)
            {
                var batch = new NetworkEntityState[Math.Min(8, motionStates.Count - i)];
                motionStates.CopyTo(i, batch, 0, batch.Length);
                if (reliable) Send(NetworkEventKind.WorldState, new NetworkTarget(NetworkTargetKind.World), new NetworkStateBatch { Entities = batch });
                else
                {
                    var packet = new NetworkStatePacket { Session = transport.SessionId, Stage = Stage, Sender = LocalPeer,
                        Sequence = ++sequence, Entities = batch };
                    byte[] bytes = encoding.GetBytes(JsonUtility.ToJson(packet));
                    if (bytes.Length > 12288) { Fail("Co-op state packet exceeds its bounded channel size."); return; }
                    transport.TrySend(bytes, false);
                }
            }
        }
        private void SendDurableEntity(NetworkEntity entity)
        {
            var state = entity.Capture(); Replicas.Apply(LocalPeer, state, false);
            durableSent[state.Target] = state.Revision;
            Send(NetworkEventKind.WorldState, state.Target, new NetworkStateBatch { Entities = new[] { state } });
        }
        internal void Register(NetworkEntity entity, NetworkEntityState state, bool captureSceneState = false)
        {
            Entities.Add(state.Target, entity);
            entity.Initialize(state, Catalog, state.Owner == LocalPeer, captureSceneState);
            Replicas.Spawn(NetworkPeer.Player1, entity.State);
        }
        public void RegisterTransient(GameObject value, bool groundSprite = false)
        {
            if (!IsRunning || !value || value.GetComponent<NetworkEntity>()) return;
            // P1 can be viewing an additive lobby while still simulating P2's
            // world. New world effects belong to that world, not the active menu.
            var stageScene = SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath);
            if (!value.transform.parent && stageScene.isLoaded && value.scene != stageScene)
                SceneManager.MoveGameObjectToScene(value, stageScene);
            var image = NetworkEntity.FindVisual(value);
            if (!image || Catalog.SpriteId(image.sprite) == 0) return;
            var entity = value.AddComponent<NetworkEntity>();
            var pose = new NetworkPose { X = value.transform.position.x, Y = value.transform.position.y };
            var depth = value.GetComponent<ActorDepthSorting>();
            var group = value.GetComponent<UnityEngine.Rendering.SortingGroup>();
            var offset = depth ? depth.LocalGroundOffset : Vector2.zero;
            var state = new NetworkEntityState { Target = new NetworkTarget(NetworkTargetKind.Projectile, (uint)LocalPeer * 1000000 + ++runtimeId),
                Owner = LocalPeer, Prefab = value.GetComponent<ItemProjectile>() ? Catalog.PrefabId(value) ?? "__sprite" : "__sprite",
                GroundSprite = groundSprite, SortingOrder = image.sortingOrder, Pose = pose,
                SortingLayer = group ? group.sortingLayerID : image.sortingLayerID, GroundOffsetX = offset.x, GroundOffsetY = offset.y };
            Register(entity, state); state = entity.Capture(); Replicas.Apply(LocalPeer, state, false);
            if (entity.HasAnalyticFlight)
                Send(NetworkEventKind.ProjectileSpawn, state.Target, new NetworkProjectileStart { Prefab = Catalog.PrefabIndex(state.Prefab),
                    X = state.Pose.X, Y = state.Pose.Y, VelocityX = state.Pose.VelocityX, VelocityY = state.Pose.VelocityY,
                    GroundHeight = depth ? value.transform.position.y - depth.GroundPoint.y : 0 });
            else Send(NetworkEventKind.ProjectileSpawn, state.Target, new NetworkStateBatch { Entities = new[] { state } });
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
            Events.Clear(); pendingBossDamage.Clear();
            Stage++; IsRunning = false; Entities.Clear(); LocalPlayer = null; peerMapHash = null; hitWatermarks.Clear(); durableSent.Clear();
            lastMotion.Clear(); capturedStates.Clear(); motionStates.Clear();
            Replicas.Begin(transport.SessionId, Stage, RemotePeer); loadingSince = Time.unscaledTimeAsDouble;
            World.Configure(start.Seed); ItemPoolRunState.BeginNewRun();
            if (announce) Send(NetworkEventKind.StartStage, new NetworkTarget(NetworkTargetKind.Session), start);
            applyingOutcome = false; Time.timeScale = 1; Lobby.EnterStage();
            if (!SceneTransition.LoadScene(start.Scene, Catalog.TransitionBlur))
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
            if (IsRunning && !IsLeaving && LocalPlayer)
            {
                if (knockback && damage > 0) entity.AnticipateHit(origin, damage);
                Send(NetworkEventKind.EnemyHitRequest, entity.State.Target, new NetworkHitRequest {
                    Attack = ++runtimeId, OwnershipVersion = entity.State.OwnershipVersion, Player = LocalPlayer.State.Target.Id, Damage = damage, OriginX = origin.x, OriginY = origin.y, Knockback = knockback });
            }
            return true;
        }
        public uint NotifyProjectileImpact(Component source, ParticleSystem prefab, Component hitTarget)
        {
            var entity = source.GetComponent<NetworkEntity>();
            if (!IsRunning || !entity || !entity.IsOwner) return 0;
            var target = hitTarget ? hitTarget.GetComponentInParent<NetworkEntity>() : null;
            var p = source.transform.position;
            // Piggyback contact on the existing ordered despawn. The prefab,
            // effect, appearance and random seed are already known locally.
            entity.ProjectileEnd = new NetworkProjectileEnd { Impact = true, HitTarget = target ? target.Target : default, X = p.x, Y = p.y };
            return ItemProjectile.ImpactSeed(entity.NetworkId);
        }
        private bool ReceiveProjectileEnd(NetworkEntity projectile, string payload)
        {
            var cue = JsonUtility.FromJson<NetworkProjectileEnd>(payload);
            if (cue == null || !float.IsFinite(cue.X) || !float.IsFinite(cue.Y)) return false;
            var source = projectile.GetComponent<ItemProjectile>(); var particles = source ? source.ImpactEffect : null;
            if (!particles) return false;
            Entities.TryGetValue(cue.HitTarget, out var target);
            var point = new Vector3(cue.X, cue.Y, projectile.State.Pose.Z);
            Component surface = target ? target : ItemProjectile.FindImpactSurface(point, projectile);
            if (projectile.ProjectileVisual) { projectile.ProjectileVisual.Finish(cue, surface); return true; }
            if (!cue.Impact) return false;
            ItemProjectile.PlayImpact(particles, point, surface, ItemProjectile.ImpactSeed(projectile.NetworkId), projectile.gameObject.scene);
            projectile.gameObject.SetActive(false);
            return false;
        }
        public void NotifyAttack(Component source, Vector2 direction)
        {
            var entity = source.GetComponent<NetworkEntity>();
            if (!IsRunning || !entity || !entity.IsOwner) return;
            Send(entity.Target.Kind == NetworkTargetKind.Player ? NetworkEventKind.PlayerAttack : NetworkEventKind.EnemyAttack,
                entity.Target, new NetworkAttack { Attack = ++runtimeId, X = direction.x, Y = direction.y });
        }
        public void NotifySound(Component actor, AudioClip clip, GameAudioBus bus, Vector2 position, float volume, float duration, float start, float pitch, float delay = 0, Transform follow = null, int priority = 150)
        {
            var entity = actor ? actor.GetComponent<NetworkEntity>() : null;
            if (!IsRunning || IsLeaving || !entity || !entity.IsOwner) return;
            int id = Catalog.AudioId(clip); if (id == 0) return;
            var follower = follow ? follow.GetComponent<NetworkEntity>() : null;
            Send(NetworkEventKind.AudioCue, entity.Target, new NetworkSound { Clip = id, Bus = (int)bus, Priority = Mathf.Clamp(priority, 0, 256),
                Follower = follower ? follower.Target : default,
                X = position.x, Y = position.y, Volume = volume, Duration = duration, Start = start, Pitch = pitch, Delay = delay });
        }
        private void ReceiveSound(NetworkMessage message)
        {
            if (!IsRunning || !Entities.TryGetValue(message.Target, out var actor) || !actor || actor.OwnerId != message.Sender) return;
            var cue = JsonUtility.FromJson<NetworkSound>(message.Payload);
            if (cue == null || !float.IsFinite(cue.X) || !float.IsFinite(cue.Y) || !float.IsFinite(cue.Volume)
                || !float.IsFinite(cue.Duration) || !float.IsFinite(cue.Start) || !float.IsFinite(cue.Pitch)
                || cue.Volume < 0 || cue.Volume > 1 || cue.Duration <= 0 || cue.Priority < 0 || cue.Priority > 256
                || !float.IsFinite(cue.Delay) || cue.Delay < 0 || cue.Delay > 2 || cue.Start < 0 || cue.Pitch < .5f || cue.Pitch > 2) return;
            var bus = (GameAudioBus)cue.Bus;
            if (actor.Target.Kind == NetworkTargetKind.Player)
            { if (bus != GameAudioBus.Player && bus != GameAudioBus.PlayerProjectile) return; }
            else if (actor.Target.Kind == NetworkTargetKind.Enemy)
            { if (bus != GameAudioBus.Enemy && bus != GameAudioBus.Boss && bus != GameAudioBus.WorldProjectile) return; }
            else return;
            var clip = Catalog.Audio(cue.Clip); if (!clip || cue.Start >= clip.length) return;
            bool completeAcrossScenes = bus == GameAudioBus.Boss
                && actor.TryGetComponent<SlabMihailAudio>(out var bossAudio) && bossAudio.IsDeathClip(clip);
            // Only the catalog-verified boss death clip can exceed the ordinary short-cue limit.
            if (cue.Duration > 5 && (!completeAcrossScenes || cue.Duration > (clip.length - cue.Start) / cue.Pitch + .01f)) return;
            if (bus == GameAudioBus.Player) bus = GameAudioBus.Partner;
            if (bus == GameAudioBus.PlayerProjectile) bus = GameAudioBus.WorldProjectile;
            Transform follow = null;
            if (cue.Follower.Id != 0)
            {
                if (cue.Follower.Kind != NetworkTargetKind.Projectile || !Entities.TryGetValue(cue.Follower, out var follower)
                    || !follower || follower.OwnerId != message.Sender) return;
                follow = follower.transform;
            }
            // Remote cues may replace other remote details, while important local feedback retains priority.
            GameAudio.Play(clip, bus, actor.gameObject.scene, new Vector2(cue.X, cue.Y), cue.Volume, cue.Duration, cue.Start, cue.Pitch, follow,
                priority: Mathf.Max(100, cue.Priority), delay: cue.Delay, completeAcrossScenes: completeAcrossScenes);
        }
        private void ApplyHit(NetworkMessage message)
        {
            using var profile = HitMarker.Auto();
            if (message.Target.Kind != NetworkTargetKind.Enemy || !Entities.TryGetValue(message.Target, out var entity) || !entity.IsOwner || !entity.State.Alive) return;
            var hit = JsonUtility.FromJson<NetworkHitRequest>(message.Payload);
            if (hit == null || hit.Attack == 0 || hit.OwnershipVersion != entity.State.OwnershipVersion || hit.Damage <= 0 || hit.Damage > maximumDamagePerHit || !Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Player, hit.Player), out var player)
                || player.State.Owner != message.Sender || !new NetworkPose { X = hit.OriginX, Y = hit.OriginY }.IsFinite
                || Vector2.Distance(entity.transform.position, new Vector2(hit.OriginX, hit.OriginY)) > maximumHitOriginDistance) return;
            var key = (message.Sender, message.Target);
            if (hitWatermarks.TryGetValue(key, out ulong previous) && hit.Attack <= previous) return;
            hitWatermarks[key] = hit.Attack;
            var health = entity.Damageable;
            int dealt = health?.TakeItemDamage(hit.Damage, new Vector2(hit.OriginX, hit.OriginY), hit.Knockback) ?? 0;
            player.GetComponent<ItemSystem>().RegisterDamageDealt(dealt);
            // A hit changes one target, not the whole map. Sending all enemies
            // here floods the ordered channel during P2 melee/DoT bursts.
            if (dealt > 0) SendDurableEntity(entity);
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
        public bool ForwardPlayerDamage(PlayerHealthFunctionality health, int damage, bool ignoreCooldown, SlabMihailHealth boss = null)
        {
            var entity = health.GetComponent<NetworkEntity>();
            if (!entity || entity.IsOwner) return false;
            if (IsHost && IsRunning && damage > 0 && damage <= maximumDamagePerHit)
            {
                var source = boss ? boss.GetComponent<NetworkEntity>() : null;
                ulong request = source && source.IsOwner ? sequence + 1 : 0;
                if (request != 0)
                {
                    // Bounded outstanding receipts. Delayed/duplicate/stale-stage receipts never heal.
                    expiredBossDamage.Clear();
                    foreach (var pair in pendingBossDamage)
                        if (pair.Value.Expires < Time.unscaledTimeAsDouble) expiredBossDamage.Add(pair.Key);
                    foreach (ulong expired in expiredBossDamage) pendingBossDamage.Remove(expired);
                    if (pendingBossDamage.Count >= 128) return true;
                    pendingBossDamage.Add(request, (entity.Target, boss, damage, Time.unscaledTimeAsDouble + 10));
                }
                Send(NetworkEventKind.PlayerDamage, entity.Target, new NetworkPlayerDamage {
                    Damage = damage, IgnoreCooldown = ignoreCooldown, Boss = request != 0 ? source.NetworkId : 0, Request = request });
            }
            return true;
        }
        private void ApplyPlayerDamage(NetworkMessage message)
        {
            if (message.Sender != NetworkPeer.Player1 || !Entities.TryGetValue(message.Target, out var entity) || !entity.IsOwner || message.Target.Kind != NetworkTargetKind.Player) return;
            var damage = JsonUtility.FromJson<NetworkPlayerDamage>(message.Payload);
            if (damage == null || damage.Damage <= 0 || damage.Damage > maximumDamagePerHit) return;
            var health = entity.GetComponent<PlayerHealthFunctionality>();
            if (damage.Boss == 0) { health.TakeDamage(damage.Damage, damage.IgnoreCooldown); return; }
            if (damage.Request != message.Sequence || !Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Enemy, damage.Boss), out var source)
                || source.OwnerId != NetworkPeer.Player1 || !source.TryGetComponent<SlabMihailHealth>(out var boss)) return;
            float dealt = health.TakeBossDamage(damage.Damage, boss, damage.IgnoreCooldown);
            Send(NetworkEventKind.PlayerDamageResult, message.Target, new NetworkPlayerDamageResult { Request = damage.Request, Damage = dealt });
        }
        private void ApplyPlayerDamageResult(NetworkMessage message)
        {
            if (!IsHost || message.Sender != NetworkPeer.Player2 || message.Target.Kind != NetworkTargetKind.Player) return;
            var result = JsonUtility.FromJson<NetworkPlayerDamageResult>(message.Payload);
            if (result == null || !pendingBossDamage.TryGetValue(result.Request, out var pending)
                || !pending.Player.Equals(message.Target) || !(result.Damage >= 0 && result.Damage <= pending.Maximum)) return;
            pendingBossDamage.Remove(result.Request);
            if (pending.Expires >= Time.unscaledTimeAsDouble && pending.Boss) pending.Boss.RecoverFromDamage(result.Damage);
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
            if (entity.Target.Kind == NetworkTargetKind.Projectile)
                Send(NetworkEventKind.Despawn, entity.Target, entity.ProjectileEnd ?? new NetworkProjectileEnd());
            else Send(NetworkEventKind.Despawn, entity.State.Target, new NetworkHello());
            Replicas.Remove(entity.State.Target, ulong.MaxValue); Entities.Remove(entity.State.Target);
            lastMotion.Remove(entity.State.Target); durableSent.Remove(entity.State.Target);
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
        private void PeerLeft()
        {
            SetStatus("Your co-op peer disconnected.");
            FinishSession(localLeaveSequence == 0);
        }
        private void SetStatus(string value) { Status = value; Changed?.Invoke(); }
        public void Fail(string reason)
        {
            if (disposing) return;
            SetStatus(reason); Debug.LogWarning(reason, this);
            FinishSession();
        }
        public void LeaveSession()
        {
            if (disposing || IsLeaving || transport == null) return;
            // Ordered SCTP delivers the latest durable world state before Leave.
            if (IsRunning)
            {
                SendOwned(true);
                while (outgoing.Count > 0 && transport != null && transport.TrySend(outgoing.Peek(), true)) outgoing.Dequeue();
            }
            IsLeaving = true; IsRunning = false;
            leaveDeadline = Time.unscaledTimeAsDouble + leaveAcknowledgementTimeout;
            localLeaveSequence = sequence + 1;
            leavePacket = SessionPacket(NetworkEventKind.Leave, localLeaveSequence);
            outgoing.Clear(); SetStatus("Leaving the co-op session...");
            AdvanceLeave(Time.unscaledTimeAsDouble);
        }
        private byte[] SessionPacket(NetworkEventKind kind, ulong leaving)
        {
            return encoding.GetBytes(JsonUtility.ToJson(new NetworkMessage {
                Session = transport.SessionId, Stage = Stage, Sender = LocalPeer, Sequence = ++sequence,
                Event = kind, Target = new NetworkTarget(NetworkTargetKind.Session),
                Payload = JsonUtility.ToJson(new NetworkSessionSignal { LeaveSequence = leaving }) }));
        }
        private void ReceiveLeave(NetworkMessage message)
        {
            var signal = JsonUtility.FromJson<NetworkSessionSignal>(message.Payload);
            if (signal == null || signal.LeaveSequence == 0) return;
            if (message.Event == NetworkEventKind.LeaveAccepted)
            {
                if (IsLeaving && localLeaveSequence != 0 && signal.LeaveSequence == localLeaveSequence) FinishSession();
                return;
            }
            if (signal.LeaveSequence != message.Sequence) return;
            if (!IsLeaving)
            {
                canContinueAfterLeave = IsRunning && World.IsBound && !Lobby.LocalInLobby && LocalPlayer;
                IsLeaving = true; IsRunning = false;
                leaveDeadline = Time.unscaledTimeAsDouble + leaveAcknowledgementTimeout;
                outgoing.Clear(); SetStatus("Your co-op peer left the session.");
            }
            if (remoteLeaveSequence == 0)
            {
                remoteLeaveSequence = signal.LeaveSequence;
                leaveAcknowledgement = SessionPacket(NetworkEventKind.LeaveAccepted, remoteLeaveSequence);
            }
            AdvanceLeave(Time.unscaledTimeAsDouble);
        }
        private void AdvanceLeave(double now)
        {
            if (transport == null || disposing) return;
            if (leavePacket != null && transport.TrySend(leavePacket, true)) leavePacket = null;
            if (leaveAcknowledgement != null && transport.TrySend(leaveAcknowledgement, true))
            { leaveAcknowledgement = null; peerCloseAfter = now + leaveAcknowledgementGrace; }
            // The initiator waits for the matching application ACK, not merely an empty send buffer.
            // The receiver keeps SCTP alive briefly so its ACK can leave before disposing WebRTC.
            if (now >= leaveDeadline || (localLeaveSequence == 0 && peerCloseAfter > 0
                && now >= peerCloseAfter && transport.ReliableBufferedAmount == 0)) FinishSession(localLeaveSequence == 0);
        }
        private void FinishSession(bool allowSolo = false)
        {
            if (disposing) return;
            bool hadStage = Stage > 0;
            bool finishingOutcome = allowSolo && applyingOutcome && !Lobby.LocalInLobby && PlayerDeathSequence.IsPlaying;
            float outcomeTimeScale = Time.timeScale;
            bool solo = allowSolo && localLeaveSequence == 0 && World && World.IsBound && LocalPlayer
                && !finishingOutcome && !Lobby.LocalInLobby && (IsRunning || canContinueAfterLeave);
            Shader blur = Catalog ? Catalog.TransitionBlur : null;
            if (solo) World.ContinueSolo();
            StopSession();
            if (finishingOutcome) { Time.timeScale = outcomeTimeScale; return; }
            if (hadStage && !solo) NetworkSessionExit.ReturnToMenu(blur);
        }
        public void StopSession()
        {
            if (disposing) return; disposing = true;
            SceneManager.sceneLoaded -= SceneLoaded;
            if (transport != null) { transport.Message -= ReceiveEvents; transport.StateMessage -= ReceiveState; transport.Closed -= PeerLeft; transport.Dispose(); transport = null; }
            IsRunning = false; Events.Clear(); incoming.Clear(); outgoing.Clear(); Entities.Clear(); pendingBossDamage.Clear();
            Time.timeScale = 1;
            if (Instance == this) Instance = null; Destroy(gameObject);
        }
        private void OnDestroy() { if (!disposing) StopSession(); }
    }
}
