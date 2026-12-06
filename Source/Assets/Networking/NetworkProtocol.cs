using System;
using System.Collections.Generic;

namespace HorsingAround.Networking
{
    public enum NetworkPeer { None, Player1, Player2 }
    public enum NetworkTargetKind { Session, World, Player, Enemy, Item, Projectile }
    public enum NetworkEventKind
    {
        Hello, HelloAccepted, StartStage, StageReady, Baseline, BaselineAccepted,
        PlayerState, PlayerAttack, PlayerDamage, EnemySpawn, EnemyState, EnemyAttack,
        EnemyHitRequest, EnemyDamage, EnemyDeath, EnemyOwnershipTransfer,
        WorldState, ItemSpawn, ItemPickup, StageComplete, Leave, ResyncRequest, Despawn, EnemyStatusRequest, ProjectileSpawn,
        PlayerSlowdown, DamageCredit, LobbyPresence, LeaveAccepted, SessionHeartbeat, ReviveHold, AudioCue, PlayerDamageResult
    }

    [Serializable]
    public struct NetworkTarget : IEquatable<NetworkTarget>
    {
        public NetworkTargetKind Kind;
        public uint Id;
        public NetworkTarget(NetworkTargetKind kind, uint id = 0) { Kind = kind; Id = id; }
        public bool Equals(NetworkTarget other) => Kind == other.Kind && Id == other.Id;
        public override bool Equals(object obj) => obj is NetworkTarget other && Equals(other);
        public override int GetHashCode() => ((int)Kind * 397) ^ (int)Id;
        public override string ToString() => Kind + ":" + Id;
    }

    [Serializable]
    public sealed class NetworkMessage
    {
        public const int CurrentProtocol = 5;
        public int Protocol = CurrentProtocol;
        public string Session;
        public uint Stage;
        public NetworkPeer Sender;
        public ulong Sequence;
        public NetworkEventKind Event;
        public NetworkTarget Target;
        public string Payload;
    }

    [Serializable]
    public sealed class NetworkPose
    {
        public float X, Y, Z, VelocityX, VelocityY, Rotation;
        public double SampleTime;
        public ulong Sequence;
        public int Sprite;
        public int Material;
        public float VisualX, VisualY, VisualScaleX = 1, VisualScaleY = 1;
        public bool FlipX, FlipY;
        public float Alpha = 1;
        public float Red = 1, Green = 1, Blue = 1;
        public float RootScaleX = 1, RootScaleY = 1, VisualRotation, Fade = 1, Blur;
        public bool Knockback;
        public NetworkPose Copy() => (NetworkPose)MemberwiseClone();
        // Sequence/time advance even when the visual pose is unchanged.
        // Exact comparison keeps all real movement while stationary art sleeps.
        public bool SameContent(NetworkPose p) => p != null && X == p.X && Y == p.Y && Z == p.Z
            && VelocityX == p.VelocityX && VelocityY == p.VelocityY && Rotation == p.Rotation
            && Sprite == p.Sprite && Material == p.Material && VisualX == p.VisualX && VisualY == p.VisualY
            && VisualScaleX == p.VisualScaleX && VisualScaleY == p.VisualScaleY && FlipX == p.FlipX && FlipY == p.FlipY
            && Alpha == p.Alpha && Red == p.Red && Green == p.Green && Blue == p.Blue
            && RootScaleX == p.RootScaleX && RootScaleY == p.RootScaleY && VisualRotation == p.VisualRotation
            && Fade == p.Fade && Blur == p.Blur && Knockback == p.Knockback;
        public bool IsFinite => !double.IsNaN(SampleTime) && !double.IsInfinity(SampleTime) && SampleTime >= 0
            && Finite(X) && Finite(Y) && Finite(Z) && Finite(VelocityX) && Finite(VelocityY)
            && Finite(Rotation) && Finite(VisualX) && Finite(VisualY) && Finite(VisualScaleX) && Finite(VisualScaleY)
            && Finite(RootScaleX) && Finite(RootScaleY) && Finite(VisualRotation) && Finite(Fade) && Finite(Blur)
            && Finite(Red) && Finite(Green) && Finite(Blue) && Finite(Alpha) && Alpha >= 0 && Alpha <= 1;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) < 1000000;
    }

    [Serializable]
    public sealed class NetworkEntityState
    {
        public NetworkTarget Target;
        public NetworkPeer Owner;
        public uint OwnershipVersion = 1;
        public ulong Revision = 1;
        public string Prefab;
        public bool Boss, Alive = true, Collected;
        public float Health, MaxHealth;
        public uint LifeVersion = 1;
        public bool Downed, Recovering;
        public float DownSecondsRemaining, ReviveProgress;
        public NetworkPose Pose = new NetworkPose();
        // A migration adapter must capture ALL AI timers, attack state and status
        // effects before opting into migration. Shipping Stage1 AI stays on P1.
        public string SimulationState;
        public bool GroundSprite;
        public bool Engaged;
        public int SortingOrder;
        public int SortingLayer;
        public float GroundOffsetX, GroundOffsetY;
        public NetworkEntityState Copy()
        {
            var result = (NetworkEntityState)MemberwiseClone();
            result.Pose = Pose?.Copy();
            return result;
        }
    }

    [Serializable] public sealed class NetworkStateBatch { public NetworkEntityState[] Entities; }
    // The high-rate unordered channel has one JSON document, rather than JSON
    // escaped inside another JSON payload. Durable events keep their envelope.
    [Serializable] public sealed class NetworkStatePacket
    {
        public int Protocol = NetworkMessage.CurrentProtocol;
        public string Session;
        public uint Stage;
        public NetworkPeer Sender;
        public ulong Sequence;
        public NetworkEntityState[] Entities;
    }

    [Serializable] public sealed class NetworkStageStart { public int Seed; public string Scene, ContentHash; }
    [Serializable] public sealed class NetworkHello { public string ContentHash; }
    [Serializable] public sealed class NetworkSessionSignal { public ulong LeaveSequence; }
    [Serializable] public sealed class NetworkReviveHold { public uint Reviver, LifeVersion; public bool Held; }
    [Serializable] public sealed class NetworkSound
    {
        public int Clip, Bus, Priority = 150;
        public NetworkTarget Follower;
        public float X, Y, Volume, Duration, Start, Pitch, Delay;
    }
    [Serializable] public sealed class NetworkHitRequest
    {
        public ulong Attack;
        public uint OwnershipVersion;
        public uint Player;
        public int Damage;
        public float OriginX, OriginY;
        public bool Knockback;
    }
    [Serializable] public sealed class NetworkPickupRequest { public uint Player; }
    [Serializable] public sealed class NetworkPlayerDamage { public int Damage; public bool IgnoreCooldown; public uint Boss; public ulong Request; }
    [Serializable] public sealed class NetworkPlayerDamageResult { public ulong Request; public float Damage; }
    [Serializable] public sealed class NetworkSlowdown { public uint Source; public float Multiplier; public bool Active; }
    [Serializable] public sealed class NetworkDamageCredit { public uint Player; public int Damage; }
    [Serializable] public sealed class NetworkStatusRequest
    { public uint Player, OwnershipVersion; public int Damage; public float Interval, Duration; public bool Poison; }
    [Serializable] public sealed class NetworkAttack { public float X, Y; public ulong Attack; }
    [Serializable] public sealed class NetworkProjectileEnd
    {
        public bool Impact;
        public NetworkTarget HitTarget;
        public float X, Y;
    }
    [Serializable] public sealed class NetworkProjectileStart
    {
        public int Prefab;
        public float X, Y, VelocityX, VelocityY, GroundHeight;
    }
}
