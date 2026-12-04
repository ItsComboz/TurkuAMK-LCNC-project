using System.Collections;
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
        public CoopLobbyState State { get; } = new CoopLobbyState();
        public bool LocalInLobby => State.IsPresent(manager.LocalPeer);
        public bool CanReady => manager.IsPeerValidated && State.BothPresent && LocalInLobby && !returning && !SceneTransition.IsTransitioning;
        public bool Returning => returning;
        private NetworkManager manager;
        private ulong revision;
        private bool announced, returning, deathPending;

        internal void Initialize(NetworkManager value) { manager = value; SetLocal(true, false); }
        internal void Tick()
        {
            if (!manager.IsPeerValidated) return;
            if (!announced) { announced = true; Announce(); }
            if (manager.IsHost && State.BothReady && !SceneTransition.IsTransitioning) manager.BeginRun();
        }
        public void ReadyUp() { if (CanReady && !State.IsReady(manager.LocalPeer)) SetLocal(true, true); }
        private void SetLocal(bool present, bool ready)
        {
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
            State.EnterStage(); returning = deathPending = false; announced = true;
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
            yield return new WaitForSecondsRealtime(deathReturnDelay);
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
            var scene = SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath);
            if (!scene.isLoaded) return;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var camera in root.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
                foreach (var listener in root.GetComponentsInChildren<AudioListener>(true)) listener.enabled = false;
                foreach (var canvas in root.GetComponentsInChildren<Canvas>(true)) canvas.enabled = false;
                foreach (var events in root.GetComponentsInChildren<EventSystem>(true)) events.enabled = false;
                foreach (var raycaster in root.GetComponentsInChildren<BaseRaycaster>(true)) raycaster.enabled = false;
                foreach (var sound in root.GetComponentsInChildren<AudioSource>(true)) sound.mute = true;
            }
        }
        public void Leave()
        {
            if (!LocalInLobby) return;
            manager.StopSession();
            // The hidden authoritative stage is no longer needed after leaving the agreement.
            var stage = SceneManager.GetSceneByPath(GameFlow.FirstStageScenePath);
            if (stage.isLoaded) SceneManager.UnloadSceneAsync(stage);
        }
    }
}
