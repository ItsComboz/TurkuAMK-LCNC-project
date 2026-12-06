using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace HorsingAround.Networking
{
    /// <summary>The connection outlives each peer's stage and menu view.</summary>
    [DefaultExecutionOrder(32000)]
    public sealed class NetworkLobby : MonoBehaviour
    {
        [SerializeField, Min(0)] private float deathReturnDelay = 1.15f;
        [SerializeField, Min(.1f)] private float presentationDiscoveryInterval = .5f;
        [Tooltip("Briefly allow an in-flight revive snapshot to arrive before declaring a team defeat.")]
        [SerializeField, Range(.05f, .5f)] private float teamDefeatConfirmationTime = .2f;
        public CoopLobbyState State { get; } = new CoopLobbyState();
        public bool LocalInLobby => State.IsPresent(manager.LocalPeer);
        public bool CanReady => manager.IsPeerValidated && !manager.IsLeaving && State.BothPresent && LocalInLobby && !returning && !SceneTransition.IsTransitioning;
        public bool Returning => returning;
        public bool StageStarting { get; private set; }
        public bool ReadyForDisplay(NetworkPeer peer) => StageStarting || State.IsReady(peer);
        private NetworkManager manager;
        private ulong revision;
        private bool announced, returning, deathPending;
        private readonly List<Behaviour> presentation = new();
        private readonly List<Behaviour> discovery = new();
        private readonly List<GameObject> stageRoots = new();
        private double nextPresentationDiscovery;
        private double teamDownSince = -1;
        private static readonly Unity.Profiling.ProfilerMarker HideMarker = new("Coop.HideStage");

        internal void Initialize(NetworkManager value) { manager = value; SetLocal(true, false); }
        internal void Tick()
        {
            if (!manager.IsPeerValidated) return;
            if (!announced) { announced = true; Announce(); }
            // Only the host ends the shared run. The local down flag is current
            // even before our next snapshot; the partner's flag is owner-authored.
            // A teammate in the lobby is handled by the individual death path.
            bool bothDown = manager.IsHost && manager.IsRunning && !manager.ApplyingOutcome
                && !LocalInLobby && !State.IsPresent(manager.RemotePeer) && !SceneTransition.IsTransitioning
                && manager.LocalPlayer && manager.LocalPlayer.GetComponent<CoopRevive>() is { IsDowned: true }
                && manager.Entities.TryGetValue(new NetworkTarget(NetworkTargetKind.Player, (uint)manager.RemotePeer), out var partner)
                && partner && partner.State.Downed && !partner.State.Recovering;
            if (!bothDown) teamDownSince = -1;
            else if (teamDownSince < 0) teamDownSince = Time.unscaledTimeAsDouble;
            else if (Time.unscaledTimeAsDouble - teamDownSince >= teamDefeatConfirmationTime)
                manager.CompleteStage(false);
            if (manager.IsHost && State.BothReady && !SceneTransition.IsTransitioning) manager.BeginRun();
        }
        public void ReadyUp() { if (CanReady && !State.IsReady(manager.LocalPeer)) SetLocal(true, true); }
        private void SetLocal(bool present, bool ready)
        {
            if (present) StageStarting = false;
            var value = new NetworkLobbyPresence { InLobby = present, Ready = ready, Revision = ++revision };
            State.Apply(manager.LocalPeer, value);
            if (manager.IsPeerValidated) Announce();
            RefreshPlayers(); manager.NotifyLobbyChanged();
        }
        private void Announce() => manager.Send(NetworkEventKind.LobbyPresence, new NetworkTarget(NetworkTargetKind.Session),
            new NetworkLobbyPresence { InLobby = LocalInLobby, Ready = State.IsReady(manager.LocalPeer), Revision = revision });
        internal void Receive(NetworkMessage message)
        {
            var value = JsonUtility.FromJson<NetworkLobbyPresence>(message.Payload);
            if (!State.Apply(message.Sender, value)) return;
            RefreshPlayers(); manager.NotifyLobbyChanged();
        }
        internal void EnterStage()
        {
            StageStarting = true;
            presentation.Clear(); nextPresentationDiscovery = 0;
            State.EnterStage(); returning = deathPending = false; announced = true;
            teamDownSince = -1;
            ++revision; Announce(); manager.NotifyLobbyChanged();
        }
        private void RefreshPlayers()
        {
            foreach (var entity in manager.Entities.Values)
                if (entity && entity.Target.Kind == NetworkTargetKind.Player)
                    entity.gameObject.SetActive(!State.IsPresent(entity.OwnerId));
        }
        public void ReturnAfterDeath()
        {
            if (deathPending || LocalInLobby) return;
            deathPending = true; StartCoroutine(AfterDeath());
        }
        private IEnumerator AfterDeath()
        {
            if (!State.IsPresent(manager.RemotePeer))
                yield return new WaitForSecondsRealtime(deathReturnDelay);
            // A lethal hit can coincide with the end of another transition.
            // Queue the return instead of losing it when LoadScene is busy.
            while (SceneTransition.IsTransitioning) yield return null;
            ReturnToLobby();
        }
        public void ReturnToLobby(Shader blur = null)
        {
            if (LocalInLobby || returning || SceneTransition.IsTransitioning) return;
            returning = true; SetLocal(true, false); Time.timeScale = 1;
            if (!blur) blur = manager.Catalog.TransitionBlur;
            if (!SceneTransition.LoadScene(GameFlow.MainMenuScenePath, blur, .16f, .22f, LoadSceneMode.Additive))
                SceneManager.LoadSceneAsync(GameFlow.MainMenuScenePath, LoadSceneMode.Additive);
        }
        internal void MenuLoaded(Scene scene)
        {
            if (!LocalInLobby) return;
            SceneManager.SetActiveScene(scene); returning = false;
            HideStagePresentation(); manager.NotifyLobbyChanged();
        }
        private void LateUpdate()
        {
            if (!manager || !LocalInLobby || manager.Stage == 0) return;
            HideStagePresentation();
            if (State.BothPresent && !SceneTransition.IsTransitioning) Time.timeScale = 0;
        }
        private void HideStagePresentation()
        {
            using var profile = HideMarker.Auto();
            var scene = SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath);
            if (!scene.isLoaded) return;
            // New projectiles/audio/UI may still be created by the authoritative
            // world. Discover them periodically; never walk thousands of tiles
            // six times per rendered lobby frame.
            if (Time.unscaledTimeAsDouble >= nextPresentationDiscovery)
            {
                nextPresentationDiscovery = Time.unscaledTimeAsDouble + presentationDiscoveryInterval;
                presentation.Clear(); stageRoots.Clear(); scene.GetRootGameObjects(stageRoots);
                foreach (var root in stageRoots)
                {
                    discovery.Clear(); root.GetComponentsInChildren(true, discovery);
                    foreach (var behaviour in discovery)
                        if (behaviour is Camera || behaviour is AudioListener || behaviour is Canvas
                            || behaviour is EventSystem || behaviour is BaseRaycaster || behaviour is AudioSource)
                            presentation.Add(behaviour);
                }
            }
            foreach (var behaviour in presentation)
            {
                if (!behaviour) continue;
                if (behaviour is AudioSource sound) sound.mute = true;
                else behaviour.enabled = false;
            }
        }
        public void Leave()
        {
            if (!LocalInLobby) return;
            manager.LeaveSession();
        }
    }
}
