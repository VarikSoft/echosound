using System;
using System.Collections;
using EchoSound.Combat;
using EchoSound.Generation;
using EchoSound.Networking;
using EchoSound.Rooms;
using EchoSound.Sound;
using EchoSound.UI;
using EchoSound.VFX;
using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.Testing
{
    /// <summary>The dry dock and the generated floor share one player and one inventory.</summary>
    [RequireComponent(typeof(LevelGenerator), typeof(ExtractionMission))]
    public sealed class DiveHub : MonoBehaviour
    {
        internal enum Station { None, Supply, Crew, Charts, Lift, Sonar }

        [SerializeField] private GameObject dockPrefab;
        [SerializeField] private GameObject trainingRoom;
        [SerializeField] private GameObject crewTrainingRoom;
        [SerializeField] private AudioClip ambience, seal, winch;
        public CrewManifest Crew { get; } = new();
        public bool InBunker { get; private set; }
        public bool IsTraining { get; private set; }
        public bool DeepRecovery { get; private set; }
        public bool IsCrewPractice => IsTraining && Session != null && Session.Connected;
        public bool IsCrewDive => Session && Session.Connected && Session.InPractice;
        public bool IsCrewCombat => IsCrewDive && !IsTraining;
        internal LanSession Session { get; private set; }
        internal CrewReplicas Replicas { get; private set; }
        internal CrewCombatWorld CombatWorld { get; private set; }
        // Keep the contract number independent of the sector, even after a manual regeneration.
        internal int ContractSeed => unchecked(generator.seed - sectorOffset);

        private FirstPersonPlayer player;
        private LevelGenerator generator;
        private PlayerStatsHUD stats;
        private PauseMenuController pause;
        private PlayerInteractor hands;
        private PlayerDecoyThrower decoys;
        private EcholocationEffect echo;
        private Camera eye;
        private Transform deck, left, right;
        private Renderer[] cabinSurfaces;
        private MaterialPropertyBlock lights;
        private AudioSource hum;
        private DockView view;
        private DockCurrent ocean;
        private Station panel;
        private bool travelling;
        private int sectorOffset;
        private float normalFov;

        private static readonly Quaternion FacingOut = Quaternion.Euler(0, 180f, 0);
        private static readonly Vector3 Inside = new(0, 1.6f, 5.94f);

        internal void Open(FirstPersonPlayer diver)
        {
            generator = GetComponent<LevelGenerator>();
            generator.Clear();
            player = diver;
            eye = player.view;
            normalFov = eye.fieldOfView;
            echo = eye.GetComponent<EcholocationEffect>();
            stats = player.GetComponent<PlayerStatsHUD>();
            pause = player.GetComponent<PauseMenuController>();
            hands = player.GetComponent<PlayerInteractor>();
            decoys = player.GetComponent<PlayerDecoyThrower>();
            stats.showHUD = hands.enabled = decoys.enabled = echo.enabled = false;
            eye.fieldOfView = 70f;

            // Keep the staging area beyond the gameplay camera's far plane.
            deck = Instantiate(dockPrefab, Vector3.up * 1000f, Quaternion.identity).transform;
            ocean = deck.GetComponentInChildren<DockCurrent>();
            ocean.Observe(eye, deck.Find("Deck"));
            left = deck.Find("LeafL");
            right = deck.Find("LeafR");
            cabinSurfaces = new[] { left.GetComponent<Renderer>(), right.GetComponent<Renderer>(),
                deck.Find("Cabin").GetComponent<Renderer>() };
            lights = new MaterialPropertyBlock();
            hum = deck.gameObject.AddComponent<AudioSource>();
            hum.playOnAwake = false;
            hum.outputAudioMixerGroup = AudioManager.Instance.ambienceGroup;
            hum.clip = ambience;
            hum.loop = true;
            hum.volume = .18f;
            hum.Play();

            Session = LanSession.Instance && LanSession.Instance.Connected ? LanSession.Instance : null;
            int seat;
            if (Session)
            {
                seat = Session.LocalSeat;
                SyncCrew();
                Session.RosterChanged += SyncCrew;
                Session.DiveStarted += StartCrewDive;
                Session.ReturnedToDock += ReturnCrewToDock;
                Replicas = gameObject.AddComponent<CrewReplicas>();
                Replicas.Initialize(Session, this, player);
                gameObject.AddComponent<CrewVoiceChat>().Initialize(Session, this, player);
            }
            else
            {
                seat = Crew.Join("You");
                Crew.SetReady("You", true);
            }
            var mission = GetComponent<ExtractionMission>();
            view = new DockView(player.GetComponent<UIDocument>(), deck, Crew, Session ? 60 : mission.Quota,
                OpenPanel, ClosePanel, ConfirmDive, ConfirmTraining, trainingRoom != null, Session);
            if (mission.ReturningToDock && !Session)
            {
                player.Teleport(deck.position + Vector3.forward * Inside.z + Vector3.up * .05f, FacingOut);
                StartCoroutine(Ascend());
            }
            else
            {
                Doors(1f);
                player.Teleport(SpawnPoint(seat), FacingOut);
                StartCoroutine(Board());
            }
        }

        private IEnumerator Board()
        {
            Hold();
            var rest = eye.transform.localPosition;
            yield return Animate(.95f, t =>
            {
                float glide = Mathf.SmoothStep(1, 0, t);
                eye.transform.localPosition = rest + Vector3.back * (.68f * glide);
                view.Fade = Mathf.SmoothStep(1, 0, t * 1.4f);
            });
            Release();
        }

        public Vector3 SpawnPoint(int seat) => deck.Find($"Crew {seat + 1}").position;

        private void SyncCrew() => Crew.Sync(Session.Members);

        private void Update()
        {
            if (view == null || InBunker || travelling) return;
            view.Visible = !pause.IsPaused;
            if (pause.IsPaused) return;
            if (panel != Station.None)
            {
                view.RefreshNetworkPanel();
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.E) ||
                    panel == Station.Charts && Input.GetKeyDown(KeyCode.M)) ClosePanel();
                return;
            }
            Station near = Nearby();
            Vector3 lift = player.transform.InverseTransformPoint(deck.TransformPoint(0, 0, Inside.z));
            view.Guide(lift, near == Station.Lift, ocean.WatchingSea);
            bool atSonar = near == Station.Sonar && ocean.FacingSonar;
            view.Prompt(near switch
            {
                Station.Lift => Session ? "Crew expedition and readiness" : Crew.CanDepart ? "Choose depth and descend" : "Crew readiness",
                Station.Sonar when atSonar => ocean.SonarPrompt,
                Station.Supply => "Shop for equipment",
                Station.Crew => "Change suit and check crew",
                _ => null
            });
            if (Cursor.lockState != CursorLockMode.Locked) return;
            if (Input.GetKeyDown(KeyCode.E) || Input.GetMouseButtonDown(0) ||
                near == Station.Lift && Input.GetKeyDown(KeyCode.M))
            {
                if (near == Station.Lift) OpenPanel(Session || Crew.CanDepart ? Station.Charts : Station.Crew);
                else if (atSonar) ocean.Ping();
                else if (near is Station.Crew or Station.Supply) OpenPanel(near);
            }
        }

        private void ConfirmDive() => ConfirmDeparture(false);

        private void ConfirmTraining() => ConfirmDeparture(true);

        private void ConfirmDeparture(bool training)
        {
            if (travelling || panel != Station.Charts) return;
            if (Session)
            {
                if (training && Session.CanDepart && crewTrainingRoom && trainingRoom)
                    Session.StartPractice(generator.seed);
                else if (!training && Session.CanDepart && SectorProgress.IsUnlocked(view.CrewCombatSector))
                    Session.StartDive(generator.seed, view.CrewCombatSector);
                return;
            }
            if (Nearby() != Station.Lift) return;
            if (training && (!trainingRoom || !generator.spawnRoom)) return;
            if (!training && !SectorProgress.IsUnlocked(view.SectorIndex + 1)) return;
            if (!Crew.CanDepart)
            {
                OpenPanel(Station.Crew);
                return;
            }
            IsTraining = training;
            DeepRecovery = !training && view.DeepRecovery;
            ClosePanel();
            StartCoroutine(Descend());
        }

        private void StartCrewDive(int seed, int sector)
        {
            if (travelling || InBunker) return;
            if (pause.IsPaused) pause.SetPaused(false);
            if (panel != Station.None) ClosePanel();
            IsTraining = sector == 0;
            DeepRecovery = false;
            generator.seed = seed;
            StartCoroutine(Descend());
        }

        private void ReturnCrewToDock() => GetComponent<ExtractionMission>().ReplayFromCrew();

        private Station Nearby()
        {
            Vector3 p = deck.InverseTransformPoint(player.transform.position);
            if (Mathf.Abs(p.x) < 1.46f && p.z > 4.12f) return Station.Lift;
            if (Mathf.Abs(p.z + 1.69f) < 3.61f && p.z > -3.76f)
            {
                if (p.x > 6.75f) return Station.Supply;
                if (p.x < -6.75f) return Station.Crew;
            }
            if (Mathf.Abs(p.x - 3.28f) < 1.87f && p.z > -10.37f && p.z < -7.34f) return Station.Sonar;
            return Station.None;
        }

        private void OpenPanel(Station page)
        {
            if (page == Station.Charts && Nearby() != Station.Lift) return;
            ocean.PanelOpen = true;
            panel = page;
            pause.enabled = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            view.Show(page);
        }

        private void ClosePanel()
        {
            ocean.PanelOpen = false;
            panel = Station.None;
            view.Show(panel);
            pause.enabled = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Doors(float fraction)
        {
            right.localPosition = Vector3.right * (fraction * 1.57f);
            left.localPosition = -right.localPosition;
        }

        private void Hold()
        {
            travelling = true;
            player.GetComponent<PushToTalkVoice>().StopCapture();
            pause.enabled = player.enabled = false;
            Cursor.visible = false;
            Time.timeScale = 0f;
        }

        private void LateUpdate()
        {
            if (travelling && echo && echo.enabled && EcholocationManager.Instance)
                EcholocationManager.Instance.AdvanceWhileHeld(Mathf.Min(.06f, Time.unscaledDeltaTime));
        }

        private void Release()
        {
            travelling = false;
            Time.timeScale = 1f;
            pause.enabled = player.enabled = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void Play(AudioClip clip) =>
            AudioManager.Instance.PlayClip(clip, eye.transform.position, .6f, spatialBlend: 0f);

        internal void PlaySeal(LiftLanding landing)
        {
            Vector3 gate = landing.transform.TransformPoint(0, 1.5f, 3.65f);
            AudioManager.Instance.PlayClip(seal, gate, .7f, minDistance: 3f, maxDistance: 18f);
            // Mechanical echoes do not issue a second AI hearing event while the player has no control.
            if (EcholocationManager.Instance)
                EcholocationManager.Instance.HandleSoundEmitted(new SoundEvent(gate, 7f, .52f, SoundType.Land));
        }

        private void ThresholdStep(SoundCue boots, Vector3 feet)
        {
            if (boots)
                AudioManager.Instance.PlayClip(boots.SelectClip(), feet, .31f, minDistance: 2f, maxDistance: 8f);
            if (EcholocationManager.Instance)
                EcholocationManager.Instance.HandleSoundEmitted(
                    new SoundEvent(feet, 6f, .29f, SoundType.FootstepWalk, player.gameObject, "Crouch"));
        }

        private IEnumerator Travel(bool down)
        {
            bool training = down ? IsTraining : GetComponent<ExtractionMission>().ReturningFromTraining;
            view.Lift(down, training, IsCrewCombat ? Session.Sector : 0);
            Play(winch);
            Vector3 rest = deck.position + Inside;
            yield return Animate(2.55f, t =>
            {
                float amount = Mathf.SmoothStep(0f, 1f, t);
                // Strips of light in the shaft pass the cabin in the opposite direction to travel.
                float depth = down ? amount : 1f - amount;
                lights.SetFloat("_Power", Mathf.Lerp(1f, .34f, Mathf.SmoothStep(0, 1, depth * 2f)));
                lights.SetFloat("_Shaft", depth * 3f);
                foreach (var surface in cabinSurfaces) surface.SetPropertyBlock(lights);
                float vibration = .012f * Mathf.Sin(t * 130f) * Mathf.Sin(t * Mathf.PI);
                eye.transform.position = rest + Vector3.up * vibration;
                view.Travel(amount, down);
                view.Fade = down ? Mathf.SmoothStep(.05f, 1f, Mathf.InverseLerp(.58f, .97f, t))
                    : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0, .45f, t));
            });
            eye.transform.position = rest;
        }

        private IEnumerator Descend()
        {
            Hold();
            var camera = eye.transform;
            Vector3 start = camera.position;
            Quaternion look = camera.rotation;
            view.Visible = false;
            yield return Animate(.73f, t =>
            {
                float blend = Mathf.SmoothStep(0, 1, t);
                camera.SetPositionAndRotation(Vector3.Lerp(start, deck.position + Inside, blend),
                    Quaternion.Slerp(look, FacingOut, blend));
            });
            Play(seal);
            yield return Animate(.96f, t => Doors(Mathf.SmoothStep(1, 0, t)));
            yield return Travel(true);

            // Generate only under a closed shutter. No enemies simulate during the briefing or the ride.
            camera.localPosition = Vector3.up * Inside.y;
            if (IsTraining)
            {
                TrainingDive.Configure(generator, trainingRoom, IsCrewPractice ? crewTrainingRoom : null);
                sectorOffset = 0;
            }
            else
            {
                if (IsCrewCombat)
                {
                    generator.fixedRooms.Clear();
                    generator.bunkerSector = Session.Sector;
                    sectorOffset = (Session.Sector - 1) * 10000;
                    DockOutfitter.Prepare(player);
                }
                else
                {
                    DockOutfitter.Prepare(player);
                    generator.bunkerSector = view.SectorIndex + 1;
                    sectorOffset = view.SectorIndex * 10000;
                }
            }
            generator.Generate(unchecked(generator.seed + sectorOffset));
            if (IsCrewCombat)
            {
                CombatWorld = gameObject.AddComponent<CrewCombatWorld>();
                CombatWorld.Initialize(this, player, generator);
            }
            var startRoom = generator.Current.Rooms[0];
            echo.enabled = true;
            hum.Stop();
            deck.gameObject.SetActive(false);
            var landing = startRoom.GetComponent<LiftLanding>();
            if (landing)
            {
                camera.SetPositionAndRotation(landing.transform.TransformPoint(Inside), landing.transform.rotation * FacingOut);
            }
            else
            {
                Vector3 toDoor = startRoom.GetComponentInChildren<RoomDoor>().transform.position - startRoom.AnchorPosition;
                player.Teleport(generator.Current.Spawn + Vector3.up * .1f, Quaternion.LookRotation(toDoor.normalized));
            }
            yield return Animate(.3f, t => view.Fade = 1f - t);
            view.Visible = false;
            if (landing)
            {
                // Clear the sill before closing. No simulation or input until the diver is outside.
                PlaySeal(landing);
                yield return Animate(.88f, landing.SetAperture);
                var room = landing.transform;
                Vector3 from = camera.position;
                Vector3 to = generator.Current.Spawn + Vector3.up * Inside.y;
                var emitter = player.GetComponent<PlayerSoundEmitter>();
                var boots = emitter && emitter.surfaceAudio ? emitter.surfaceAudio.GetCrouchCue(AcousticMaterialKind.Metal) : null;
                int step = 0;
                yield return Animate(2.15f, t =>
                {
                    float turn = Mathf.SmoothStep(180f, 0, Mathf.InverseLerp(.4f, 1f, t));
                    camera.SetPositionAndRotation(Vector3.Lerp(from, to, Mathf.SmoothStep(0, 1, t)),
                        room.rotation * Quaternion.Euler(0, turn, 0));
                    eye.fieldOfView = Mathf.SmoothStep(70f, normalFov, t);
                    if (step < 4 && t >= .12f + step * .227f)
                    {
                        ThresholdStep(boots, camera.position - Vector3.up * Inside.y);
                        step++;
                    }
                });
                Vector3 spawn = generator.Current.Spawn + Vector3.up * .04f;
                if (IsCrewDive)
                    spawn += room.right * ((Session.LocalSeat % 2 == 0 ? -1 : 1) * .65f) +
                        room.forward * (.9f * (Session.LocalSeat / 2));
                player.Teleport(spawn, room.rotation);
                camera.localPosition = Vector3.up * Inside.y;
                PlaySeal(landing);
                yield return Animate(.95f, t => landing.SetAperture(1f - t));
            }
            eye.fieldOfView = normalFov;
            stats.showHUD = hands.enabled = decoys.enabled = true;
            InBunker = true;
            Release();
            if (IsCrewDive) Session.Arrive();
            // A short echo at the closing doors, without flooding the whole floor on arrival.
            if (landing)
                SoundBus.Emit(landing.transform.TransformPoint(0, 1.5f, 3.65f), 4.2f, .28f, SoundType.Land);
        }

        internal IEnumerator SealExit(LiftLanding landing)
        {
            Hold();
            var camera = eye.transform;
            Vector3 from = camera.position;
            Quaternion look = camera.rotation;
            var room = landing.transform;
            yield return Animate(.72f, t =>
            {
                float blend = Mathf.SmoothStep(0, 1, t);
                camera.SetPositionAndRotation(Vector3.Lerp(from, room.TransformPoint(Inside), blend),
                    Quaternion.Slerp(look, room.rotation * FacingOut, blend));
            });
            PlaySeal(landing);
            yield return Animate(.95f, t => landing.SetAperture(1f - t));
            Cursor.visible = true;
        }

        private IEnumerator Ascend()
        {
            Hold();
            Doors(0);
            view.Fade = 1f;
            eye.transform.SetPositionAndRotation(deck.position + Inside, FacingOut);
            yield return Travel(false);
            Play(seal);
            view.Visible = false;
            yield return Animate(1.1f, t => Doors(Mathf.SmoothStep(0, 1, t)));
            eye.transform.localPosition = Vector3.up * Inside.y;
            view.Show(Station.None);
            Release();
        }

        private static IEnumerator Animate(float duration, Action<float> sample)
        {
            for (float elapsed = 0; elapsed < duration; elapsed += Mathf.Min(.06f, Time.unscaledDeltaTime))
            {
                sample(elapsed / duration);
                yield return null;
            }
            sample(1f);
        }

        private void OnDestroy()
        {
            if (Session)
            {
                Session.RosterChanged -= SyncCrew;
                Session.DiveStarted -= StartCrewDive;
                Session.ReturnedToDock -= ReturnCrewToDock;
            }
            view?.Dispose();
        }

        private void OnDisable()
        {
            if (travelling) Time.timeScale = 1f;
        }
    }
}
