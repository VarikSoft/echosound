using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using EchoSound.Sound;

namespace EchoSound.Interaction
{
    /// <summary>
    /// A sliding door that fills a doorway. While closed it blocks bodies and carves the NavMesh,
    /// so agents plan routes around it. Opening slides the panel sideways into the wall.
    /// Emits audible SoundCues and acoustic propagation pulses into SoundBus.
    /// </summary>
    public sealed class Door : Interactable
    {
        private static readonly InteractionAction[] actions = { InteractionAction.Open, InteractionAction.Close };

        public Transform panel;
        [Min(0.5f)] public float width = 3;
        [Min(0.5f)] public float height = 2.6f;
        [Min(0.1f)] public float slideSpeed = 2.5f;
        [Tooltip("Distance from the doorway to the spot where an agent stands to use the door.")]
        [Min(0.5f)] public float standDistance = 1.1f;
        [SerializeField] private bool startOpen;
        [Tooltip("A locked door cannot be used by hand; a mechanism such as DoorLock unlocks it.")]
        [SerializeField] private bool locked;

        [Header("Door Audio & Acoustics")]
        [Tooltip("Sound cue played when door starts opening.")]
        public SoundCue openCue;

        [Tooltip("Sound cue played when door starts closing.")]
        public SoundCue closeCue;

        [Tooltip("Sound cue played when door is blocked and cannot move.")]
        public SoundCue blockedCue;

        [Tooltip("Acoustic wave radius emitted to SoundBus for echolocation VFX and AI listeners.")]
        [Min(1f)] public float acousticRadius = 14f;

        [Header("Material Tuning")]
        [Tooltip("The acoustic material kind of this door (Metal, Wood, Concrete, etc.). If Unmarked, auto-detected from panel material or AcousticSurface.")]
        public AcousticMaterialKind materialKind = AcousticMaterialKind.Unmarked;

        [Tooltip("Optional direct reference to an AcousticMaterial profile.")]
        public AcousticMaterial acousticMaterial;

        private NavMeshObstacle obstacle;
        // 0 means closed, 1 means fully open.
        private float openAmount;

        public bool IsOpen { get; private set; }
        public bool IsReplica { get; set; }
        public bool IsLocked
        {
            get => locked;
            set => locked = value;
        }
        public override string Kind => "door";
        public override string State => IsBusy ? (IsOpen ? "opening" : "closing")
            : IsOpen ? "open" : locked ? "locked" : "closed";
        public override IReadOnlyList<InteractionAction> Actions => actions;
        public override InteractionAction PrimaryAction => IsOpen ? InteractionAction.Close : InteractionAction.Open;
        public override bool IsBusy => openAmount != (IsOpen ? 1 : 0);

        public override IEnumerable<Vector3> StandPoints
        {
            get
            {
                yield return transform.position + transform.forward * standDistance;
                yield return transform.position - transform.forward * standDistance;
            }
        }

        private void Awake()
        {
            obstacle = GetComponent<NavMeshObstacle>();
            IsOpen = startOpen;
            openAmount = startOpen ? 1 : 0;
            ApplyOpenAmount();
            EnsureDefaultCues();
        }

        /// <summary>
        /// Resolves the effective acoustic material kind of the door.
        /// </summary>
        public AcousticMaterialKind GetEffectiveMaterialKind()
        {
            if (materialKind != AcousticMaterialKind.Unmarked)
                return materialKind;

            if (acousticMaterial != null && acousticMaterial.kind != AcousticMaterialKind.Unmarked)
                return acousticMaterial.kind;

            var surface = panel != null ? AcousticSurface.Find(panel) : AcousticSurface.Find(this);
            if (surface != null && surface.profile != null && surface.profile.kind != AcousticMaterialKind.Unmarked)
                return surface.profile.kind;

            if (panel != null)
            {
                var renderer = panel.GetComponent<Renderer>();
                if (renderer != null && renderer.sharedMaterial != null)
                {
                    string matName = renderer.sharedMaterial.name.ToLowerInvariant();
                    if (matName.Contains("wood")) return AcousticMaterialKind.Wood;
                    if (matName.Contains("metal") || matName.Contains("steel") || matName.Contains("iron")) return AcousticMaterialKind.Metal;
                    if (matName.Contains("concrete") || matName.Contains("stone")) return AcousticMaterialKind.Concrete;
                }
            }

            return AcousticMaterialKind.Metal;
        }

        /// <summary>
        /// Ensures default door audio cues from Resources matching the door's material if not explicitly assigned in the Inspector.
        /// </summary>
        public void EnsureDefaultCues()
        {
            AcousticMaterialKind kind = GetEffectiveMaterialKind();
            if (openCue == null)
            {
                openCue = LoadMaterialCue(kind, "Open");
            }
            if (closeCue == null)
            {
                closeCue = LoadMaterialCue(kind, "Close");
            }
            if (blockedCue == null)
            {
                blockedCue = LoadMaterialCue(kind, "Blocked");
            }
        }

        private static SoundCue LoadMaterialCue(AcousticMaterialKind kind, string action)
        {
            string materialPrefix = kind == AcousticMaterialKind.Wood ? "Door_Wood_" : "Door_Metal_";
            var cue = Resources.Load<SoundCue>($"Audio/Doors/{materialPrefix}{action}");
            if (cue == null)
            {
                cue = Resources.Load<SoundCue>($"Audio/Doors/Door_{action}_Default");
            }
            return cue;
        }

        protected override bool CanPerform(InteractionAction action, out string problem)
        {
            bool open = action == InteractionAction.Open;
            problem = null;
            if (locked)
            {
                problem = "it is locked";
            }
            else if (IsOpen == open)
            {
                problem = open ? "it is already open" : "it is already closed";
            }
            else if (!open && IsDoorwayBlocked())
            {
                problem = "something is standing in the doorway";
            }
            return problem == null;
        }

        protected override void OnUseDenied(InteractionAction action)
        {
            if (action != PrimaryAction) return;
            EnsureDefaultCues();
            if (blockedCue != null) AudioManager.Instance.Play(blockedCue, transform.position);
        }

        // Starts sliding; Update moves the panel.
        protected override void Perform(Interactor user, InteractionAction action)
        {
            StartSlide(action == InteractionAction.Open);
            SoundBus.Emit(transform.position, acousticRadius, 0.8f, SoundType.Interaction, gameObject);
        }

        private void StartSlide(bool open)
        {
            if (IsOpen == open) return;
            IsOpen = open;
            if (!Application.isPlaying) return;
            EnsureDefaultCues();
            SoundCue cue = open ? openCue : closeCue;
            if (cue != null) AudioManager.Instance.Play(cue, transform.position);
        }

        /// <summary>
        /// Opens or closes the door without a user, for mechanisms. Ignores the lock but never
        /// closes on someone standing in the doorway. Returns false if the door could not close.
        /// </summary>
        public bool SetOpen(bool open)
        {
            if (IsReplica) return true;
            if (!open && IsOpen && IsDoorwayBlocked()) return false;
            if (open == IsOpen) return true;
            StartSlide(open);
            // Same gameplay sound as a door used by hand, so echo and hearing see mechanism doors too.
            if (Application.isPlaying)
                SoundBus.Emit(transform.position, acousticRadius, .8f, SoundType.Interaction, gameObject);
            return true;
        }

        public void ApplyCrewState(bool open, bool isLocked)
        {
            locked = isLocked;
            if (open == IsOpen) return;
            StartSlide(open);
            SoundBus.Emit(transform.position, acousticRadius, .8f, SoundType.Interaction, gameObject);
        }

        private void Update()
        {
            if (!IsBusy) return;
            openAmount = Mathf.MoveTowards(openAmount, IsOpen ? 1 : 0, slideSpeed / width * Time.deltaTime);
            ApplyOpenAmount();
        }

        private void ApplyOpenAmount()
        {
            if (panel != null) panel.localPosition = new Vector3(openAmount * width, height * 0.5f, 0);
            // Routes through the doorway exist only while the panel is fully out of the way.
            if (obstacle != null) obstacle.enabled = openAmount < 1;
        }

        private bool IsDoorwayBlocked()
        {
            // Slightly smaller than the opening, so walls, floor and lintel around it do not count.
            Vector3 centre = transform.TransformPoint(new Vector3(0, height * 0.5f, 0));
            var halfExtents = new Vector3(width * 0.5f - 0.2f, height * 0.5f - 0.2f, 0.1f);
            foreach (var actor in Interactor.Active)
            {
                Vector3 p = transform.InverseTransformPoint(actor.transform.position);
                if (Mathf.Abs(p.x) < width * .5f && Mathf.Abs(p.z) < .32f && p.y < height && p.y > -.8f) return true;
            }
            foreach (Collider hit in Physics.OverlapBox(centre, halfExtents, transform.rotation, ~0, QueryTriggerInteraction.Ignore))
            {
                if (!hit.transform.IsChildOf(transform)) return true;
            }
            return false;
        }

        /// <summary>Builds a door from primitives, so generated levels need no door prefab.</summary>
        public static Door Create(string id, Transform parent, Vector3 position, Quaternion rotation,
            float width, float height, Material material, bool open, bool locked = false)
        {
            var root = new GameObject("Door " + id);
            // Stay inactive until configured, so Awake sees the final settings.
            root.SetActive(false);
            root.transform.SetPositionAndRotation(position, rotation);
            root.transform.SetParent(parent, true);

            GameObject panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            panel.name = "Panel";
            panel.transform.SetParent(root.transform, false);
            panel.transform.localScale = new Vector3(width, height, 0.12f);
            if (material != null) panel.GetComponent<Renderer>().sharedMaterial = material;

            var obstacle = root.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = new Vector3(0, height * 0.5f, 0);
            obstacle.size = new Vector3(width, height, 0.3f);
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;

            var door = root.AddComponent<Door>();
            door.id = id;
            door.panel = panel.transform;
            door.width = width;
            door.height = height;
            // Usable from anywhere in front of the opening, including its edges.
            door.useDistance = width * 0.5f + 1;
            door.startOpen = open;
            door.locked = locked;

            if (material != null)
            {
                string matName = material.name.ToLowerInvariant();
                if (matName.Contains("wood")) door.materialKind = AcousticMaterialKind.Wood;
                else if (matName.Contains("concrete") || matName.Contains("stone")) door.materialKind = AcousticMaterialKind.Concrete;
                else door.materialKind = AcousticMaterialKind.Metal;
            }

            door.EnsureDefaultCues();
            root.SetActive(true);
            return door;
        }
    }
}
