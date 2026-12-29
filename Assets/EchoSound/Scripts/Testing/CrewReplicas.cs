using System.Collections.Generic;
using EchoSound.Combat;
using EchoSound.Interaction;
using EchoSound.Networking;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>Remote divers use the shared avatar rig without input, a camera or a microphone.</summary>
    internal sealed class CrewReplicas : MonoBehaviour
    {
        private LanSession session;
        private DiveHub hub;
        private FirstPersonPlayer player;
        private ExplorerAvatar local;
        private readonly Dictionary<int, ExplorerAvatar> avatars = new();
        private readonly Dictionary<int, int> emotes = new();
        private readonly Dictionary<int, GameObject> tablets = new();
        private float nextPose;

        internal void Initialize(LanSession link, DiveHub owner, FirstPersonPlayer diver)
        {
            session = link;
            hub = owner;
            player = diver;
            local = player.GetComponentInChildren<ExplorerAvatar>();
            session.RosterChanged += Reconcile;
            session.PulseReceived += PlayPulse;
            SoundBus.OnSoundEmitted += SendPulse;
            Reconcile();
        }

        internal ExplorerAvatar Avatar(int seat) => seat == session.LocalSeat ? local :
            avatars.TryGetValue(seat, out var avatar) ? avatar : null;

        internal HealthComponent Health(int seat)
        {
            if (seat == session.LocalSeat) return player.Health;
            var avatar = Avatar(seat);
            return avatar ? avatar.GetComponent<HealthComponent>() : null;
        }

        internal CrewGrabTarget GrabTarget(int seat)
        {
            var avatar = Avatar(seat);
            return avatar && avatar.TryGetComponent(out CrewGrabTarget target) ? target : null;
        }

        internal void EnableCombatTargets()
        {
            if (!session.IsHost) return;
            foreach (var avatar in avatars.Values)
            {
                var health = avatar.GetComponent<HealthComponent>();
                if (!health) health = avatar.gameObject.AddComponent<HealthComponent>();
                health.maxHealth = player.Health.MaxHealth;
                health.currentHealth = health.maxHealth;
                if (!avatar.TryGetComponent<Interactor>(out _)) avatar.gameObject.AddComponent<Interactor>();
                avatar.gameObject.AddComponent<CrewGrabTarget>().Initialize(health, player);
            }
        }

        private void Reconcile()
        {
            var removed = new List<int>();
            foreach (var pair in avatars)
                if (session.Find(pair.Key) == null)
                {
                    if (pair.Value) Destroy(pair.Value.gameObject);
                    removed.Add(pair.Key);
                }
            foreach (int seat in removed) { avatars.Remove(seat); emotes.Remove(seat); }
            foreach (var member in session.Members)
            {
                if (member.seat == session.LocalSeat || avatars.ContainsKey(member.seat)) continue;
                var remote = Instantiate(local, transform);
                remote.gameObject.SetActive(false);
                remote.ownerCamera = null;
                remote.name = $"Crew {member.seat + 1} - {member.name}";
                avatars.Add(member.seat, remote);
                emotes.Add(member.seat, 0);
            }
        }

        private void LateUpdate()
        {
            if (!session || !session.Connected || !local) return;
            bool stageReady = hub.InBunker == session.InPractice && player.isActiveAndEnabled;
            if (stageReady && Time.unscaledTime >= nextPose)
            {
                nextPose = Time.unscaledTime + .075f;
                session.PublishPose(new LanMember
                {
                    position = player.transform.position,
                    yaw = player.transform.eulerAngles.y,
                    pitch = Mathf.DeltaAngle(0, player.view.transform.localEulerAngles.x),
                    crouched = player.IsCrouching,
                    fabric = local.UniformFabric,
                    trim = local.crewColor,
                    emote = (int)local.Emotes.Active,
                    tablet = CameraTablet.LocalHeld
                });
            }
            foreach (var pair in avatars)
            {
                var member = session.Find(pair.Key);
                var avatar = pair.Value;
                bool visible = stageReady && member != null && member.positioned &&
                    (!session.InPractice || member.arrived);
                if (!visible)
                {
                    if (avatar.gameObject.activeSelf) avatar.gameObject.SetActive(false);
                    continue;
                }
                Quaternion rotation = Quaternion.Euler(0, member.yaw, 0);
                Vector3 position = (hub.CombatWorld ? hub.CombatWorld.InjuryPosition(member.seat) : null) ?? member.position;
                if (!avatar.gameObject.activeSelf || (!avatar.TryGetComponent<CrewGrabTarget>(out _) &&
                    (avatar.transform.position - position).sqrMagnitude > 36))
                {
                    avatar.transform.SetPositionAndRotation(position, rotation);
                    avatar.gameObject.SetActive(true);
                    avatar.ResetMotion();
                    emotes[pair.Key] = 0;
                }
                else
                {
                    float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 18);
                    if (avatar.TryGetComponent(out CrewGrabTarget target))
                        target.ObservePose(member.position, member.crouched, Time.unscaledDeltaTime);
                    else avatar.transform.position = Vector3.Lerp(avatar.transform.position, position, blend);
                    avatar.transform.rotation = Quaternion.Slerp(avatar.transform.rotation, rotation, blend);
                }
                if (avatar.UniformFabric != member.fabric || avatar.crewColor != member.trim)
                    avatar.SetUniform(member.fabric, member.trim);
                avatar.SetRemotePose(member.pitch, member.crouched);
                if (emotes[pair.Key] != member.emote)
                {
                    emotes[pair.Key] = member.emote;
                    avatar.Emotes.Play((ExplorerEmote)member.emote);
                }
                // A teammate's camera tablet: the same prop in their hands, with a blank screen.
                tablets.TryGetValue(pair.Key, out var prop);
                bool holding = prop && prop.activeSelf && avatar.Carry.Held == prop;
                if (member.tablet && !holding && !avatar.Carry.Holding) tablets[pair.Key] = TabletProp.Raise(avatar, null, prop);
                else if (!member.tablet && holding) TabletProp.Lower(avatar, prop);
            }
        }

        private void SendPulse(SoundEvent sound)
        {
            if (!session || !hub.InBunker || !sound.Source || sound.IsReflection) return;
            bool decoy = sound.Type == SoundType.Impact && sound.Source.TryGetComponent<DecoyProjectile>(out var projectile) &&
                projectile.Owner == player.gameObject;
            bool local = sound.Source.transform.IsChildOf(player.transform) &&
                sound.Type is SoundType.FootstepWalk or SoundType.FootstepRun or SoundType.Jump or SoundType.Land or SoundType.Voice;
            // A ping from this diver's camera tablet. Replays carry no tag, so they are not sent back.
            bool tablet = sound.Type == SoundType.CameraPing && Equals(sound.Tag, CameraTablet.PingTag);
            if (local || decoy || tablet)
                session.PublishPulse((int)sound.Type, sound.Radius, sound.Intensity, Equals(sound.Tag, "Crouch"), sound.Position);
        }

        private void PlayPulse(LanMessage message)
        {
            if (!hub.InBunker) return;
            var avatar = Avatar(message.seat);
            var member = session.Find(message.seat);
            if (!avatar || member == null || !member.positioned) return;
            var type = (SoundType)message.number;
            Vector3 position = message.position;
            if (type == SoundType.Impact)
            {
                SoundBus.Emit(position, message.radius, message.intensity, type, null);
                var impact = player.GetComponent<PlayerDecoyThrower>().impactCue;
                if (!impact) impact = Resources.Load<SoundCue>("Audio/Player/Decoy_Keys_Impact");
                if (impact) AudioManager.Instance.Play(impact, position);
                return;
            }
            SoundBus.Emit(position, message.radius, message.intensity, type, avatar.gameObject, message.flag ? "Crouch" : null);
            var profile = player.GetComponent<PlayerSoundEmitter>().surfaceAudio;
            if (!profile || type == SoundType.Voice) return;
            var surface = AcousticSurface.FindGround(member.position, avatar.transform);
            AcousticMaterialKind kind = surface ? surface.profile.kind : AcousticMaterialKind.Unmarked;
            var cue = type switch
            {
                SoundType.FootstepWalk when message.flag => profile.GetCrouchCue(kind),
                SoundType.FootstepWalk => profile.GetFootstepCue(kind, false),
                SoundType.FootstepRun => profile.GetFootstepCue(kind, true),
                SoundType.Jump => profile.GetJumpCue(kind),
                SoundType.Land => profile.GetLandCue(kind),
                _ => null
            };
            if (cue) AudioManager.Instance.Play(cue, position);
        }

        private void OnDestroy()
        {
            if (session)
            {
                session.RosterChanged -= Reconcile;
                session.PulseReceived -= PlayPulse;
            }
            SoundBus.OnSoundEmitted -= SendPulse;
        }
    }
}
