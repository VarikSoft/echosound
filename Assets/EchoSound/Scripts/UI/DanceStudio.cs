using UnityEngine;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.UI
{
    /// <summary>Third-person inspection using the same rig and gesture solver as the player.</summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class DanceStudio : MonoBehaviour
    {
        public ExplorerAvatar diver;
        public Camera cameraRig;
        public Renderer platform;
        public AnimationClip[] strides;

        private static readonly ExplorerEmote[] Moves =
        {
            ExplorerEmote.DefaultStep, ExplorerEmote.TocToc, ExplorerEmote.Floss,
            ExplorerEmote.SixSeven, ExplorerEmote.Wave, ExplorerEmote.Phew, ExplorerEmote.Flinch
        };
        private static readonly float[] Rates = { 1, .5f, .25f };
        private MaterialPropertyBlock shadows;
        private readonly Button[] choices = new Button[Moves.Length];
        private Button[] motion, views;
        private Button play, speed;
        private VisualElement controls;
        private Slider timeline;
        private Transform[] bones;
        private int selected, gait, rate;
        private bool paused, orbit;
        private float clock, duration, yaw, elevation = 8, distance = 4.65f;

        private void Start()
        {
            RuntimePanelInput.Ensure(gameObject);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            diver.animator.enabled = false;
            bones = diver.suitRenderer.bones;
            shadows = new MaterialPropertyBlock();
            controls = GetComponent<UIDocument>().rootVisualElement.Q("studio");
            var list = controls.Q("routines");
            for (int i = 0; i < Moves.Length; i++)
            {
                int index = i;
                var button = choices[i] = new Button(() => Select(index)) { focusable = false };
                button.AddToClassList("routine");
                button.Add(EmoteMenu.PoseIcon(Moves[i]));
                button.Add(new Label(ExplorerEmotes.Label(Moves[i])));
                var key = new Label((i + 1).ToString());
                key.AddToClassList("mono");
                button.Add(key);
                list.Add(button);
            }
            views = Bind("angles", View);
            motion = Bind("motion", Gait);
            play = controls.Q<Button>("play");
            speed = controls.Q<Button>("speed");
            play.clicked += TogglePause;
            speed.clicked += ChangeRate;
            controls.Query<Button>().ForEach(button => button.focusable = false);
            timeline = controls.Q<Slider>("timeline");
            timeline.focusable = false;
            timeline.RegisterValueChangedCallback(evt =>
            {
                clock = evt.newValue * duration;
                if (!paused) TogglePause();
            });
            Gait(0);
            View(0);
            Select(0);
        }

        private Button[] Bind(string group, System.Action<int> select)
        {
            var buttons = controls.Q(group).Query<Button>().ToList().ToArray();
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                buttons[i].clicked += () => select(index);
            }
            return buttons;
        }

        private static void Highlight(Button[] buttons, int index)
        {
            for (int i = 0; i < buttons.Length; i++)
                buttons[i].EnableInClassList("selected", i == index);
        }

        private void Select(int index)
        {
            selected = index;
            duration = ExplorerEmotes.PreviewLength(Moves[index]);
            clock = 0;
            if (paused) TogglePause();
            Highlight(choices, index);
        }

        private void Gait(int index)
        {
            gait = index;
            Highlight(motion, index);
        }

        private void View(int index)
        {
            orbit = index == 3 && !orbit;
            if (index != 3)
            {
                yaw = index * 90f;
                elevation = 8;
                distance = 4.65f;
            }
            Highlight(views, index == 3 && !orbit ? -1 : index);
        }

        private void TogglePause()
        {
            paused = !paused;
            play.text = paused ? "Play" : "Pause";
        }

        private void ChangeRate()
        {
            rate = (rate + 1) % Rates.Length;
            speed.text = Rates[rate].ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x";
        }

        private void Update()
        {
            for (int i = 0; i < Moves.Length; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) Select(i);
            if (Input.GetKeyDown(KeyCode.LeftArrow)) Select((selected + Moves.Length - 1) % Moves.Length);
            if (Input.GetKeyDown(KeyCode.RightArrow)) Select((selected + 1) % Moves.Length);
            if (Input.GetKeyDown(KeyCode.Space)) TogglePause();
            if (Input.GetKeyDown(KeyCode.H)) controls.ToggleInClassList("hidden");
            if (Input.GetKeyDown(KeyCode.R)) View(0);
            if (Input.GetKeyDown(KeyCode.S)) ChangeRate();
            if (Input.GetMouseButton(1))
            {
                orbit = false;
                Highlight(views, -1);
                yaw -= Input.GetAxisRaw("Mouse X") * 3;
                elevation = Mathf.Clamp(elevation + Input.GetAxisRaw("Mouse Y") * 2, -4, 58);
            }
            if (orbit) yaw += 24 * Time.unscaledDeltaTime;
            distance = Mathf.Clamp(distance - Input.mouseScrollDelta.y * .32f, 2.25f, 7);
            if (!paused) clock = Mathf.Repeat(clock + Time.unscaledDeltaTime * Rates[rate], duration);
            timeline.SetValueWithoutNotify(clock / duration);
        }

        private void LateUpdate()
        {
            // Always start with a clean pose, even when scrubbing backwards or paused.
            var clip = strides[gait];
            float repeats = Mathf.Max(1, Mathf.Round(duration / clip.length));
            clip.SampleAnimation(diver.gameObject, clock / duration * repeats * clip.length);
            var move = Moves[selected];
            diver.Emotes.Play(move, clock + (ExplorerEmotes.IsDance(move) ? duration : 0));
            diver.PoseBody(0, 0, false, gait == 0 ? 1 : 0);

            shadows.SetVector("_LeftBoot", bones[12].position);
            shadows.SetVector("_RightBoot", bones[15].position);
            platform.SetPropertyBlock(shadows);

            var rotation = Quaternion.Euler(elevation, 180 + yaw, 0);
            bool hidden = controls.ClassListContains("hidden");
            float focus = Mathf.Lerp(1.32f, hidden ? .90f : .80f, Mathf.InverseLerp(2.25f, 4.65f, distance));
            float offset = hidden ? 0 : .055f * cameraRig.aspect * distance;
            var target = diver.transform.position + Vector3.up * focus;
            cameraRig.transform.SetPositionAndRotation(target - rotation * new Vector3(offset, 0, distance), rotation);
        }
    }
}
