using System;

namespace HorsingAround.Networking
{
    [Serializable]
    public sealed class NetworkLobbyPresence
    {
        public bool InLobby, Ready;
        public ulong Revision;
    }

    /// <summary>Each peer owns its presence. Readiness is valid only while both are in the lobby.</summary>
    public sealed class CoopLobbyState
    {
        private readonly NetworkLobbyPresence[] peers = { null, new NetworkLobbyPresence(), new NetworkLobbyPresence() };
        public bool BothPresent => peers[1].InLobby && peers[2].InLobby;
        public bool BothReady => BothPresent && peers[1].Ready && peers[2].Ready;
        public bool IsPresent(NetworkPeer peer) => peers[(int)peer].InLobby;
        public bool IsReady(NetworkPeer peer) => BothPresent && peers[(int)peer].Ready;
        public bool Apply(NetworkPeer peer, NetworkLobbyPresence incoming)
        {
            if ((peer != NetworkPeer.Player1 && peer != NetworkPeer.Player2) || incoming == null || incoming.Revision <= peers[(int)peer].Revision) return false;
            var previous = peers[(int)peer];
            if (previous.InLobby != incoming.InLobby) { peers[1].Ready = false; peers[2].Ready = false; }
            peers[(int)peer] = new NetworkLobbyPresence { InLobby = incoming.InLobby, Ready = incoming.InLobby && incoming.Ready, Revision = incoming.Revision };
            return true;
        }
        public void EnterStage() { for (int i = 1; i <= 2; i++) { peers[i].InLobby = false; peers[i].Ready = false; } }
    }
}
