using System;
using System.Linq;
using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Interaction;
using EchoSound.Networking;
using EchoSound.Sound;
using EchoSound.UI;
using UnityEngine;

namespace EchoSound.Testing
{
    internal sealed partial class CrewCombatWorld : MonoBehaviour
    {
        [Serializable]
        private sealed class MonsterPose
        {
            public Vector3 position;
            public Quaternion rotation;
            public int state, imitation;
            public float speed;
            public bool listening, striking, grabbing, finishing;
            public float listenProgress, attackProgress, grabProgress, finishProgress, health, recoil;
            public CreatureGrabStyle grabStyle;
            public CreatureFinisher finisher;
            public MimicController.DisplayPose mimic;
        }

        [Serializable]
        private sealed class DiverState
        {
            public int seat;
            public float health;
            public CrewGrip grab;
            public WoundPose wound;
        }

        [Serializable]
        private sealed class WorldState
        {
            public MonsterPose[] monsters;
            public DiverState[] divers;
            public RescuePose[] rescues;
        }

        private LanSession session;
        private DiveHub hub;
        private FirstPersonPlayer player;
        private ExtractionMission mission;
        private StalkerController[] stalkers;
        private MimicController[] mimics;
        private MonoBehaviour[] monsters, sources;
        private SoundCue[][] trapCues;
        private CrewMechanisms mechanisms;
        private MonsterPose[] targets;
        private bool started, stopped, received;
        private float nextSnapshot;
        private int captureSerial;
        private MonoBehaviour captureOwner;
        private Vector3 capturePosition;
        private bool captureInside;
        internal bool AllFree => !player.IsCaptured &&
            session.Members.All(member => hub.Replicas.GrabTarget(member.seat)?.IsCaptured != true);

        internal void Initialize(DiveHub owner, FirstPersonPlayer diver, LevelGenerator generator)
        {
            hub = owner;
            session = hub.Session;
            player = diver;
            mission = GetComponent<ExtractionMission>();
            Transform root = generator.Current.Rooms[0].transform.parent;
            stalkers = root.GetComponentsInChildren<StalkerController>();
            mimics = root.GetComponentsInChildren<MimicController>();
            monsters = stalkers.Cast<MonoBehaviour>().Concat(mimics).ToArray();
            var thresholds = root.GetComponentsInChildren<ThresholdTrap>();
            var drains = root.GetComponentsInChildren<TentacleTrap>();
            sources = monsters.Concat(thresholds).Concat(drains).ToArray();
            trapCues = thresholds.Select(trap => trap.ReplicaCues).Concat(drains.Select(trap => trap.ReplicaCues)).ToArray();
            mechanisms = new CrewMechanisms(session, root, thresholds);
            BindRescues(thresholds);

            foreach (var actor in sources) actor.enabled = false;
            if (session.IsHost)
            {
                hub.Replicas.EnableCombatTargets();
                foreach (var mimic in mimics) mimic.CrewTargets = FindCrewHealth;
                session.CombatPosition = LockedCrewPosition;
                session.ActionRequested += OnAction;
                SoundBus.OnSoundEmitted += SendEnemyPulse;
            }
            else
            {
                foreach (var stalker in stalkers) stalker.SetNetworkReplica();
                foreach (var mimic in mimics) mimic.SetNetworkReplica();
                player.CrewStruggle = () => session.RequestAction("struggle", captureSerial);
                session.WorldReceived += ReceiveWorld;
                session.EnemyPulseReceived += ReceiveEnemyPulse;
            }
            BindInjuries();
        }

        private HealthComponent[] FindCrewHealth() => session.Members.Where(member => member.arrived)
            .Select(member => hub.Replicas.Health(member.seat)).ToArray();

        private void LateUpdate()
        {
            if (!session || !session.Connected || !hub.InBunker) return;
            TickCrewAid();
            TickRescues();
            if (session.IsHost)
            {
                if (!session.EveryoneArrived) return;
                if (mission.Run.Finished)
                {
                    if (!stopped)
                    {
                        stopped = true;
                        foreach (var actor in sources) actor.enabled = false;
                        PublishNow();
                    }
                    return;
                }
                if (!started)
                {
                    started = true;
                    foreach (var actor in sources) actor.enabled = true;
                }
                if (Time.unscaledTime >= nextSnapshot)
                {
                    nextSnapshot = Time.unscaledTime + .10f;
                    PublishNow();
                }
            }
            else if (received)
            {
                float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 15);
                for (int i = 0; i < monsters.Length; i++)
                {
                    Transform actor = monsters[i].transform;
                    var target = targets[i];
                    if ((actor.position - target.position).sqrMagnitude > 16)
                        actor.SetPositionAndRotation(target.position, target.rotation);
                    else
                        actor.SetPositionAndRotation(Vector3.Lerp(actor.position, target.position, blend),
                            Quaternion.Slerp(actor.rotation, target.rotation, blend));
                }
                if (captureOwner && !captureInside && player.IsCaptured)
                    player.PlaceDuringCrewGrab(Vector3.Lerp(player.transform.position, capturePosition, blend));
            }
        }

        private void OnAction(int seat, LanMessage message)
        {
            if (!session.EveryoneArrived || mission.Run.Finished ||
                session.Find(seat) is not { arrived: true, positioned: true }) return;
            var target = hub.Replicas.GrabTarget(seat);
            if (message.text is "aid-drag" or "aid-revive")
            {
                RequestAid(seat, message.number, message.argument, message.text == "aid-drag" ? Aid.Drag : Aid.Revive);
            }
            else if (message.text == "rescue")
            {
                RefreshRescue(seat, message.number, message.argument);
            }
            else if (message.text == "struggle")
            {
                if (target) target.Struggle(message.number);
            }
            else if (message.text == "mechanism" && target && target.Health.IsAlive && !target.IsCaptured && !IsHelping(seat))
            {
                mechanisms.TryUse(target.GetComponent<Interactor>(), message.number, (InteractionAction)message.argument);
            }
            else if (message.text == "vent" && target && target.Health.IsAlive && !target.IsCaptured && !IsHelping(seat))
            {
                mechanisms.TryOpenVent(target.GetComponent<Interactor>(), message.number);
            }
        }

        private MonsterPose ReadMonster(MonoBehaviour actor)
        {
            var pose = new MonsterPose
            {
                position = actor.transform.position, rotation = actor.transform.rotation,
                health = actor.GetComponent<HealthComponent>().CurrentHealth,
                imitation = -1
            };
            if (actor is StalkerController stalker)
            {
                pose.state = (int)stalker.CurrentState;
                pose.speed = Vector3.ProjectOnPlane(stalker.GetComponent<CharacterController>().velocity, Vector3.up).magnitude;
                pose.listening = stalker.IsListening;
                pose.striking = stalker.IsStriking;
                pose.listenProgress = stalker.ListeningProgress;
                pose.attackProgress = stalker.AttackProgress;
                pose.grabbing = stalker.IsGrabbing;
                pose.finishing = stalker.IsFinishing;
                pose.grabStyle = stalker.GrabStyle;
                pose.finisher = stalker.Finisher;
                pose.grabProgress = stalker.GrabProgress;
                pose.finishProgress = stalker.FinisherProgress;
                pose.recoil = stalker.RescueRecoil;
            }
            else if (actor is MimicController mimic)
            {
                pose.mimic = mimic.ReadPose();
                foreach (var member in session.Members)
                    if (mimic.ImitatedPlayer && hub.Replicas.Health(member.seat)?.transform == mimic.ImitatedPlayer)
                    {
                        pose.imitation = member.seat;
                        break;
                    }
            }
            return pose;
        }

        internal void PublishNow()
        {
            if (!session || !session.IsHost) return;
            mechanisms.Publish();
            var state = new WorldState
            {
                monsters = monsters.Select(ReadMonster).ToArray(),
                divers = session.Members.Select(member => new DiverState
                {
                    seat = member.seat,
                    health = hub.Replicas.Health(member.seat)?.CurrentHealth ?? 0,
                    grab = GripAt(member.seat),
                    wound = WoundAt(member.seat)
                }).ToArray(),
                rescues = RescueSnapshot()
            };
            session.PublishWorld(JsonUtility.ToJson(state));
        }

        private void ReceiveWorld(LanMessage message)
        {
            WorldState state;
            try { state = JsonUtility.FromJson<WorldState>(message.text); }
            catch (ArgumentException) { return; }
            if (state?.monsters == null || state.monsters.Length != monsters.Length || state.divers == null) return;
            targets = state.monsters;
            for (int i = 0; i < monsters.Length; i++)
            {
                var actor = monsters[i];
                var pose = targets[i];
                if (!received) actor.transform.SetPositionAndRotation(pose.position, pose.rotation);
                if (actor is StalkerController stalker)
                {
                    stalker.SetReplicaPose((StalkerController.State)pose.state, pose.speed,
                        pose.listening, pose.listenProgress, pose.striking, pose.attackProgress);
                    stalker.SetReplicaGrip(pose.grabbing, pose.finishing, pose.grabStyle,
                        pose.finisher, pose.grabProgress, pose.finishProgress);
                    stalker.SetReplicaRecoil(pose.recoil);
                }
                else if (actor is MimicController mimic)
                {
                    var avatar = hub.Replicas.Avatar(pose.imitation);
                    mimic.ApplyPose(pose.mimic, avatar ? avatar.transform : null);
                }
                actor.GetComponent<HealthComponent>().ApplyAuthoritativeHealth(pose.health);
            }
            observedDivers = state.divers;
            observedRescues = state.rescues ?? Array.Empty<RescuePose>();
            foreach (var diver in state.divers)
                if (diver.seat == session.LocalSeat)
                {
                    ApplyGrab(diver.grab);
                    player.Health.ApplyAuthoritativeHealth(diver.health);
                    var wound = WoundAt(diver.seat);
                    player.SetCrewDowned(wound != null);
                    if (wound?.expired == true) player.Health.ResolveDeferredDeath();
                }
            received = true;
        }

        private void ApplyGrab(CrewGrip grip)
        {
            bool held = grip != null && grip.held && grip.owner >= 0 && grip.owner < sources.Length;
            if (captureOwner && (!held || grip.serial != captureSerial))
            {
                player.ReleaseGrab(captureOwner);
                if (grip != null) player.PlaceDuringCrewGrab(grip.position);
                if (captureOwner is TentacleTrap previous) previous.SetReplicaVictim(null);
                captureOwner = null;
                captureInside = false;
            }
            if (!held) return;
            MonoBehaviour owner = sources[grip.owner];
            if (!captureOwner)
            {
                player.PlaceDuringCrewGrab(grip.position);
                if (!player.TryGrab(owner, Vector3.zero, grip.look, grip.roll, (CreatureGrabStyle)grip.style, grip.duration)) return;
                captureSerial = grip.serial;
                captureOwner = owner;
            }
            capturePosition = grip.position;
            player.AimGrab(owner, grip.look);
            player.SetCrewEscapeProgress(grip.presses);
            if (grip.swallowed && owner is TentacleTrap drain)
            {
                if (!captureInside)
                {
                    captureInside = player.StartSwallow(drain);
                    drain.SetReplicaVictim(player);
                }
                player.PushIntoDrain(drain, grip.position, grip.look, grip.progress);
            }
            if (grip.finishing) player.PoseFinisher(owner, (CreatureFinisher)grip.finisher, grip.progress, grip.look);
        }

        private void SendEnemyPulse(SoundEvent sound)
        {
            if (!hub.InBunker || !sound.Source || sound.IsReflection) return;
            int index = Array.FindIndex(sources, source => source.gameObject == sound.Source);
            if (index < 0) return;
            bool listening = sources[index] is StalkerController stalker && stalker.IsListening;
            int cue = index < monsters.Length || sound.Tag is not SoundCue clip
                ? -1 : Array.IndexOf(trapCues[index - monsters.Length], clip);
            session.PublishEnemyPulse(index, sound.Position, sound.Radius, sound.Intensity, listening, (int)sound.Type, cue);
        }

        private void ReceiveEnemyPulse(LanMessage message)
        {
            int index = message.number;
            if (index < 0 || index >= sources.Length || !hub.InBunker) return;
            var type = (SoundType)message.argument;
            switch (sources[index])
            {
                case StalkerController stalker:
                    stalker.PlayReplicaPulse(message.position, message.radius, message.intensity, message.flag);
                    break;
                case MimicController mimic:
                    mimic.PlayReplicaPulse(message.position, message.radius, message.intensity, type);
                    break;
                default:
                    var cues = trapCues[index - monsters.Length];
                    if (message.seat >= 0 && message.seat < cues.Length && cues[message.seat])
                        AudioManager.Instance.Play(cues[message.seat], message.position);
                    SoundBus.Emit(message.position, message.radius, message.intensity, type, sources[index].gameObject);
                    break;
            }
        }

        private void OnDestroy()
        {
            SoundBus.OnSoundEmitted -= SendEnemyPulse;
            mechanisms?.Dispose();
            if (captureOwner is TentacleTrap drain && drain) drain.SetReplicaVictim(null);
            if (player)
            {
                if (captureOwner) player.ReleaseGrab(captureOwner);
                player.CrewStruggle = null;
                player.CrewDragging = player.CrewReviving = false;
                if (player.Health) player.Health.DeferDeath = false;
                if (player.TryGetComponent<PlayerStatsHUD>(out var hud)) hud.MissionOwnsDefeat = false;
            }
            if (!session) return;
            if (session.IsHost) session.CombatPosition = null;
            session.ActionRequested -= OnAction;
            session.WorldReceived -= ReceiveWorld;
            session.EnemyPulseReceived -= ReceiveEnemyPulse;
        }
    }
}
