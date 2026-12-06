using System;
using System.Collections.Generic;

namespace HorsingAround.Networking
{
    /// <summary>Session-scoped, explicitly targeted events. Disposing a listener removes only that listener.</summary>
    public sealed class NetworkEventRouter
    {
        private readonly Dictionary<NetworkTarget, List<Action<NetworkMessage>>> listeners = new Dictionary<NetworkTarget, List<Action<NetworkMessage>>>();
        public bool HasListeners(NetworkTarget target) => listeners.TryGetValue(target, out var values) && values.Count != 0;
        public IDisposable Subscribe(NetworkTarget target, Action<NetworkMessage> listener)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            if (!listeners.TryGetValue(target, out var values)) listeners.Add(target, values = new List<Action<NetworkMessage>>());
            values.Add(listener);
            return new Subscription(() => {
                values.Remove(listener);
                if (values.Count == 0 && listeners.TryGetValue(target, out var current) && ReferenceEquals(current, values)) listeners.Remove(target);
            });
        }
        public void Dispatch(NetworkMessage message)
        {
            if (message != null && listeners.TryGetValue(message.Target, out var values))
                foreach (var listener in values.ToArray()) listener(message);
        }
        public void Clear() => listeners.Clear();
        private sealed class Subscription : IDisposable
        {
            private Action release;
            public Subscription(Action release) { this.release = release; }
            public void Dispose() { var action = release; release = null; action?.Invoke(); }
        }
    }

    /// <summary>Separate reliable event IDs and per-entity motion sequences; neither clock can roll back the other.</summary>
    public sealed class NetworkReplicaStore
    {
        public readonly Dictionary<NetworkTarget, NetworkEntityState> Entities = new Dictionary<NetworkTarget, NetworkEntityState>();
        private ulong reliableWatermark;
        private readonly Dictionary<NetworkTarget, ulong> tombstones = new Dictionary<NetworkTarget, ulong>();
        public string Session { get; private set; }
        public uint Stage { get; private set; }
        public NetworkPeer RemotePeer { get; private set; }
        public void Begin(string session, uint stage, NetworkPeer remote)
        {
            Session = session; Stage = stage; RemotePeer = remote;
            Entities.Clear(); reliableWatermark = 0; tombstones.Clear();
        }
        public bool AcceptEnvelope(NetworkMessage message, bool reliable)
        {
            if (message == null || message.Protocol != NetworkMessage.CurrentProtocol || message.Session != Session
                || message.Stage != Stage || message.Sender != RemotePeer || message.Sequence == 0
                || !Enum.IsDefined(typeof(NetworkEventKind), message.Event) || !Enum.IsDefined(typeof(NetworkTargetKind), message.Target.Kind)) return false;
            if (!reliable) return true;
            // The Events SCTP stream is ordered. An old replay must stay old
            // for the whole stage, including after any bounded cache eviction.
            if (message.Sequence <= reliableWatermark) return false;
            reliableWatermark = message.Sequence;
            return true;
        }
        public bool Spawn(NetworkPeer sender, NetworkEntityState state)
        {
            if (!Valid(state) || (sender != NetworkPeer.Player1 && !(state.Target.Kind == NetworkTargetKind.Projectile && state.Owner == sender))
                || Entities.ContainsKey(state.Target) || tombstones.ContainsKey(state.Target)) return false;
            if (state.Boss && state.Owner != NetworkPeer.Player1) return false;
            Entities.Add(state.Target, state.Copy());
            return true;
        }
        public bool Apply(NetworkPeer sender, NetworkEntityState incoming, bool motionOnly)
        {
            if (!Valid(incoming) || !Entities.TryGetValue(incoming.Target, out var current)
                || current.Owner != sender || incoming.Owner != current.Owner || incoming.OwnershipVersion != current.OwnershipVersion) return false;
            if (incoming.LifeVersion < current.LifeVersion) return false;
            // A new life phase is durable. A fast State channel must not show
            // a future resurrection before its ordered confirmation arrives.
            if (motionOnly && incoming.LifeVersion != current.LifeVersion) return false;
            bool changed = false;
            if (incoming.Pose.Sequence > current.Pose.Sequence || (!motionOnly && incoming.Revision > current.Revision && incoming.LifeVersion > current.LifeVersion))
            {
                current.Pose = incoming.Pose.Copy(); changed = true;
                if (incoming.LifeVersion == current.LifeVersion)
                { current.DownSecondsRemaining = incoming.DownSecondsRemaining; current.ReviveProgress = incoming.ReviveProgress; }
            }
            if (!motionOnly && incoming.Revision > current.Revision)
            {
                // Death is terminal within an entity generation; a late alive
                // keyframe cannot resurrect a corpse, even with a newer pose.
                bool newPlayerLife = current.Target.Kind == NetworkTargetKind.Player && incoming.LifeVersion > current.LifeVersion;
                current.Alive = newPlayerLife ? incoming.Alive : current.Alive && incoming.Alive;
                current.Health = current.Alive ? incoming.Health : 0;
                current.MaxHealth = incoming.MaxHealth;
                current.Collected |= incoming.Collected;
                current.Engaged = incoming.Engaged;
                current.Revision = incoming.Revision;
                current.SimulationState = incoming.SimulationState;
                current.LifeVersion = incoming.LifeVersion;
                current.Downed = incoming.Downed; current.Recovering = incoming.Recovering;
                current.DownSecondsRemaining = incoming.DownSecondsRemaining; current.ReviveProgress = incoming.ReviveProgress;
                changed = true;
            }
            return changed;
        }
        public bool Transfer(NetworkPeer sender, NetworkEntityState state)
        {
            if (sender != NetworkPeer.Player1 || !Valid(state) || !Entities.TryGetValue(state.Target, out var current)
                || current.Boss || !current.Alive || state.Target.Kind != NetworkTargetKind.Enemy
                || state.OwnershipVersion != current.OwnershipVersion + 1 || string.IsNullOrEmpty(state.SimulationState)) return false;
            Entities[state.Target] = state.Copy();
            return true;
        }
        public void Remove(NetworkTarget target, ulong revision)
        {
            if (Entities.TryGetValue(target, out var state) && revision < state.Revision) return;
            Entities.Remove(target); tombstones[target] = revision;
        }
        private static bool Valid(NetworkEntityState state) => state != null && state.Pose != null && state.Pose.IsFinite
            && float.IsFinite(state.GroundOffsetX) && float.IsFinite(state.GroundOffsetY)
            && Math.Abs(state.GroundOffsetX) < 10000 && Math.Abs(state.GroundOffsetY) < 10000
            && (state.Target.Kind == NetworkTargetKind.Player || state.Target.Kind == NetworkTargetKind.Enemy || state.Target.Kind == NetworkTargetKind.Item || state.Target.Kind == NetworkTargetKind.Projectile)
            && (state.Target.Kind != NetworkTargetKind.Player || state.Target.Id == (uint)state.Owner)
            && (state.Target.Kind != NetworkTargetKind.Item || state.Owner == NetworkPeer.Player1)
            && state.Target.Id != 0 && state.OwnershipVersion > 0 && state.Revision > 0
            && state.LifeVersion > 0 && !float.IsNaN(state.DownSecondsRemaining) && !float.IsInfinity(state.DownSecondsRemaining)
            && state.DownSecondsRemaining >= 0 && state.DownSecondsRemaining <= 3600
            && !float.IsNaN(state.ReviveProgress) && state.ReviveProgress >= 0 && state.ReviveProgress <= 1
            && (!state.Downed || (state.Target.Kind == NetworkTargetKind.Player && !state.Alive))
            && (!state.Recovering || (state.Target.Kind == NetworkTargetKind.Player && state.Alive && !state.Downed))
            && (state.Owner == NetworkPeer.Player1 || state.Owner == NetworkPeer.Player2)
            && !float.IsNaN(state.Health) && !float.IsInfinity(state.Health) && state.Health >= 0
            && !float.IsNaN(state.MaxHealth) && !float.IsInfinity(state.MaxHealth) && state.MaxHealth >= state.Health;
    }
}
