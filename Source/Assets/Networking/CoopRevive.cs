using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HorsingAround.Networking
{
    /// <summary>Owner-authoritative down timer and a continuously validated teammate hold.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(PlayerHealthFunctionality))]
    public sealed class CoopRevive : MonoBehaviour
    {
        [Header("Co-op rescue (unscaled seconds / world units)")]
        [SerializeField, Range(3, 300)] private float downDuration = 30;
        [SerializeField, Min(.25f)] private float reviveHoldDuration = 3;
        [SerializeField, Min(.5f)] private float reviveRange = 2.8f;
        [SerializeField, Range(.05f, 1)] private float revivedHealthFraction = .4f;
        [SerializeField, Min(.1f)] private float riseDuration = .65f;
        [SerializeField, Min(0)] private float protectionAfterRising = 1.5f;
        [SerializeField] private LayerMask sightObstacles = ~0;
        [Header("Continuous hold validation")]
        [SerializeField, Range(.05f, .2f)] private float holdSendInterval = .1f;
        [SerializeField, Range(.25f, 1)] private float holdTimeout = .4f;
        [Header("Local prompt")]
        [SerializeField, Min(.01f)] private float fadeInDuration = .15f;
        [SerializeField, Min(.01f)] private float fadeOutDuration = .2f;
        [SerializeField, Min(0)] private float promptHeight = 2.25f;

        public bool IsDowned { get; private set; }
        public float HoldDuration => reviveHoldDuration;
        public float RescueWindow => downDuration;
        public bool IsRecovering { get; private set; }
        public uint LifeVersion { get; private set; } = 1;
        public float RemainingSeconds => IsDowned ? Mathf.Max(0, deadline - Time.unscaledTime) : 0;
        public float Progress => IsDowned ? Mathf.Clamp01(heldSeconds / Mathf.Max(.25f, reviveHoldDuration)) : 0;
        private PlayerHealthFunctionality health;
        private PlayerAnimator visual;
        private PlayerMovement movement;
        private PlayerAttack attack;
        private Rigidbody2D body;
        private Collider2D[] colliders;
        private bool[] enabledColliders;
        private NetworkEntity rescuer;
        private uint requestedLife;
        private float deadline, recoverUntil, lastHold, heldSeconds, nextSend;
        private bool sentHold, terminal;
        private RevivePromptView prompt;
        private readonly List<RaycastHit2D> sightHits = new();

        private void Awake()
        {
            health = GetComponent<PlayerHealthFunctionality>(); visual = GetComponent<PlayerAnimator>();
            movement = GetComponent<PlayerMovement>(); attack = GetComponent<PlayerAttack>(); body = GetComponent<Rigidbody2D>();
        }
        public bool TryBeginDown()
        {
            var manager = NetworkManager.Instance; var entity = GetComponent<NetworkEntity>();
            if (!manager || !manager.IsRunning || !entity || !entity.IsOwner || manager.Lobby.LocalInLobby
                || manager.Lobby.State.IsPresent(manager.RemotePeer)) return false;
            if (IsDowned || terminal) return true;
            colliders = GetComponentsInChildren<Collider2D>(); enabledColliders = new bool[colliders.Length];
            for (int i = 0; i < colliders.Length; i++) { enabledColliders[i] = colliders[i].enabled; colliders[i].enabled = false; }
            if (movement) movement.enabled = false;
            if (attack) { attack.CancelAttack(); attack.enabled = false; }
            if (body) { body.linearVelocity = Vector2.zero; body.angularVelocity = 0; body.simulated = false; }
            visual?.BeginDeath();
            IsDowned = true; IsRecovering = terminal = false; ++LifeVersion;
            deadline = Time.unscaledTime + Mathf.Clamp(downDuration, 3, 300);
            heldSeconds = 0; rescuer = null;
            return true;
        }
        internal void ReceiveHold(NetworkEntity helper, uint version, bool held)
        {
            if (!IsDowned || version != LifeVersion || !helper) return;
            if (!held) { if (rescuer == helper) ResetHold(); return; }
            if (rescuer != helper) heldSeconds = 0;
            rescuer = helper; requestedLife = version; lastHold = Time.unscaledTime;
        }
        private void ResetHold() { rescuer = null; heldSeconds = 0; }
        private bool CanHelp(NetworkEntity helper, NetworkEntity patient)
        {
            var manager = NetworkManager.Instance;
            return manager && manager.IsRunning && helper && patient && helper != patient
                && helper.State.Alive && !helper.State.Downed && !helper.State.Recovering
                && !manager.Lobby.State.IsPresent(helper.OwnerId) && !manager.Lobby.State.IsPresent(patient.OwnerId)
                && Vector2.Distance(helper.transform.position, patient.transform.position) <= reviveRange
                && AttackAimAssist.HasLineOfSight(helper.transform.position, patient.transform.position,
                    helper.transform, patient.transform, sightObstacles, sightHits);
        }
        private void Update()
        {
            var manager = NetworkManager.Instance; var entity = GetComponent<NetworkEntity>();
            bool local = entity && entity.IsOwner;
            if (!manager)
            {
                if (IsDowned) BeginRevive();
                if (IsRecovering && Time.unscaledTime >= recoverUntil) FinishRevive();
                SetPrompt(false, false, 0, 0); return;
            }
            if (!manager.IsRunning || manager.IsLeaving || manager.Lobby.LocalInLobby || manager.ApplyingOutcome || PlayerDeathSequence.IsPlaying)
            { StopSending(manager, entity); SetPrompt(false, false, 0, 0); return; }
            if (local)
            {
                if (terminal) { manager.Lobby.ReturnToLobby(); SetPrompt(false, false, 0, 0); return; }
                if (IsDowned)
                {
                    // A teammate already in the lobby cannot return to this run to rescue us.
                    if (manager.Lobby.State.IsPresent(manager.RemotePeer) || Time.unscaledTime >= deadline)
                    {
                        terminal = true; IsDowned = false; ++LifeVersion; ResetHold();
                        manager.Lobby.ReturnToLobby(); SetPrompt(false, false, 0, 0); return;
                    }
                    if (rescuer && requestedLife == LifeVersion && Time.unscaledTime - lastHold <= holdTimeout && CanHelp(rescuer, entity))
                        heldSeconds += Time.unscaledDeltaTime;
                    else ResetHold();
                    if (heldSeconds >= reviveHoldDuration) BeginRevive();
                }
                if (IsRecovering && Time.unscaledTime >= recoverUntil) FinishRevive();
                SetPrompt(IsDowned, true, RemainingSeconds, Progress);
                return;
            }
            bool eligible = entity && entity.State.Downed && CanHelp(manager.LocalPlayer, entity);
            SetPrompt(eligible, false, 0, eligible ? entity.State.ReviveProgress : 0);
            bool holding = eligible && Keyboard.current != null && Keyboard.current.eKey.isPressed && !GameplayInputGate.IsBlocked;
            if (holding && Time.unscaledTime >= nextSend)
            {
                nextSend = Time.unscaledTime + holdSendInterval; sentHold = true;
                manager.Send(NetworkEventKind.ReviveHold, entity.Target,
                    new NetworkReviveHold { Reviver = manager.LocalPlayer.NetworkId, LifeVersion = entity.State.LifeVersion, Held = true });
            }
            else if (!holding) StopSending(manager, entity);
        }
        private void StopSending(NetworkManager manager, NetworkEntity entity)
        {
            if (!sentHold) return;
            sentHold = false; nextSend = 0;
            if (manager && entity && manager.LocalPlayer)
                manager.Send(NetworkEventKind.ReviveHold, entity.Target,
                    new NetworkReviveHold { Reviver = manager.LocalPlayer.NetworkId, LifeVersion = entity.State.LifeVersion, Held = false });
        }
        private void BeginRevive()
        {
            if (!IsDowned) return;
            IsDowned = false; IsRecovering = true; ++LifeVersion; ResetHold();
            health.RestoreAfterRevive(revivedHealthFraction, riseDuration + protectionAfterRising);
            recoverUntil = Time.unscaledTime + Mathf.Max(.1f, riseDuration); visual?.BeginRevive(riseDuration);
        }
        private void FinishRevive()
        {
            IsRecovering = false; ++LifeVersion;
            if (colliders != null)
                for (int i = 0; i < colliders.Length; i++) if (colliders[i]) colliders[i].enabled = enabledColliders[i];
            if (body) { body.simulated = true; body.linearVelocity = Vector2.zero; }
            if (movement) movement.enabled = true;
            if (attack) attack.enabled = true;
        }
        private void SetPrompt(bool show, bool downed, float seconds, float progress)
        {
            if (!prompt && show) prompt = RevivePromptView.Create(gameObject.scene, transform, promptHeight, fadeInDuration, fadeOutDuration);
            if (prompt) prompt.Set(show, downed, seconds, progress);
        }
        private void OnDisable()
        {
            StopSending(NetworkManager.Instance, GetComponent<NetworkEntity>());
            SetPrompt(false, false, 0, 0);
        }
        private void OnDestroy() { if (prompt) Destroy(prompt.gameObject); }
    }
}
