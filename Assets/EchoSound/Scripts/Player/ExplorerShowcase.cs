using EchoSound.Sound;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound
{
    /// <summary>Inspect both views without starting a mission, opening the microphone or simulating a second player.</summary>
    public sealed class ExplorerShowcase : MonoBehaviour
    {
        public ExplorerAvatar diver;
        public ExplorerAvatar partnerPrefab;
        public GameObject dockPrefab;
        public Camera turntable;
        public GameObject plinth;

        private readonly string[] states = { "Idle", "Walk", "Run", "Jump", "Fall", "Land" };
        private static readonly (KeyCode key, ExplorerEmote move, string label)[] Moves =
        {
            (KeyCode.Alpha7, ExplorerEmote.DefaultStep, "7  Default Step"),
            (KeyCode.Alpha8, ExplorerEmote.TocToc, "8  Toc Toc"),
            (KeyCode.Alpha9, ExplorerEmote.Floss, "9  Floss"),
            (KeyCode.None, ExplorerEmote.SixSeven, "6–7"),
            (KeyCode.Z, ExplorerEmote.Wave, "Z  Wave"),
            (KeyCode.X, ExplorerEmote.Phew, "X  Phew"),
            (KeyCode.R, ExplorerEmote.Flinch, "R  Flinch")
        };
        private GameObject dock;
        private ExplorerAvatar partner;
        private EcholocationManager manager;
        private EcholocationEffect echo;
        private int selected;
        private float elapsed, drop, pitch = 17;
        private bool rotate = true, firstPerson, crouch;
        private Quaternion displayAngle;

        private void Update()
        {
            for (int i = 0; i < states.Length; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) Select(i);
            if (Input.GetKeyDown(KeyCode.F)) SwitchView();
            foreach (var item in Moves)
                if (item.key != KeyCode.None && Input.GetKeyDown(item.key)) Perform(item.move);
            if (diver.Emotes.ReadInput() is ExplorerEmote move) Perform(move, false);
            if (firstPerson)
            {
                if (Input.GetKeyDown(KeyCode.E)) ToggleEcho();
                else if (echo && echo.enabled && Input.GetKeyDown(KeyCode.Space))
                    Pulse(Input.GetKey(KeyCode.LeftShift) ? partner : diver);
                if (Input.GetKeyDown(KeyCode.C)) crouch = !crouch;
                if (Input.GetMouseButton(1)) pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * 3, -85, 85);
                drop = Mathf.Lerp(drop, crouch ? .55f : 0, Time.deltaTime * 10);
                var eye = diver.ownerCamera.transform;
                eye.localPosition = Vector3.up * (1.6f - drop);
                eye.localRotation = Quaternion.Euler(pitch, 0, 0);
            }
            else
            {
                if (Input.GetKeyDown(KeyCode.Space)) rotate = !rotate;
                if (rotate) diver.transform.Rotate(0, Time.deltaTime * 18, 0);
            }
            elapsed += Time.deltaTime;
            if (selected >= 3 && elapsed > 1.6f) Select(selected);
        }

        private void LateUpdate()
        {
            if (Time.deltaTime <= 0) return;
            float footwork = selected == 0 && (!firstPerson || !crouch) ? 1 : 0;
            if (firstPerson) diver.PoseBody(pitch, drop, true, footwork);
            else if (diver.Emotes.Active != ExplorerEmote.None) diver.PoseBody(0, 0, false, footwork);
        }

        private void ToggleEcho()
        {
            if (!echo)
            {
                manager = EcholocationManager.Instance;
                if (!manager) manager = gameObject.AddComponent<EcholocationManager>();
                echo = diver.ownerCamera.gameObject.AddComponent<EcholocationEffect>();
            }
            else echo.enabled = !echo.enabled;
            if (echo.enabled) Pulse(diver);
            else if (manager.gameObject == gameObject) manager.ClearAllPulses();
        }

        // A single visual footstep, with enough silence to inspect the fade.
        private void Pulse(ExplorerAvatar source) => manager.HandleSoundEmitted(
            new SoundEvent(source.transform.position, 14, .65f, SoundType.FootstepWalk, source.gameObject));

        private void SwitchView()
        {
            if (!dock)
            {
                dock = Instantiate(dockPrefab, transform);
                dock.transform.rotation = Quaternion.Euler(0, 180f, 0);
                dock.transform.position -= dock.transform.Find("Crew 1").position;
                partner = Instantiate(partnerPrefab, new Vector3(.42f, 0, 2.4f), Quaternion.Euler(0, 193, 0), dock.transform);
                partner.SetCrewColor(new Color(.18f, .87f, .96f));
            }
            firstPerson = !firstPerson;
            if (!firstPerson && echo && echo.enabled) ToggleEcho();
            dock.SetActive(firstPerson);
            plinth.SetActive(!firstPerson);
            turntable.enabled = !firstPerson;
            diver.ownerCamera.enabled = firstPerson;
            if (firstPerson) displayAngle = diver.transform.rotation;
            diver.transform.rotation = firstPerson ? Quaternion.identity : displayAngle;
            Select(selected);
        }

        private void Select(int index)
        {
            if (index != 1 && index != 2)
            {
                diver.Emotes.Stop();
                if (partner) partner.Emotes.Stop();
            }
            selected = index;
            elapsed = 0;
            diver.animator.Play(states[index], 0, 0);
        }

        private void Perform(ExplorerEmote move, bool toggle = true)
        {
            if (toggle && diver.Emotes.Dancing && diver.Emotes.Active == move) move = ExplorerEmote.None;
            if (selected >= 3) Select(0);
            diver.Emotes.Play(move);
            if (firstPerson) partner.Emotes.Play(move);
        }

        private void OnGUI()
        {
            GUI.Box(new Rect(18, 18, 345, firstPerson ? 292 : 262), "ECHO / FIELD EXPLORER");
            if (GUI.Button(new Rect(30, 43, 320, 27), firstPerson ? "F   /   Turntable" : "F   /   First person + crew")) SwitchView();
            GUI.Label(new Rect(34, 73, 320, 24), firstPerson ? "Right drag to look up or down     C  Crouch" : "Space  Rotate     1–6  Select animation");
            for (int i = 0; i < states.Length; i++)
            {
                GUI.backgroundColor = i == selected ? new Color(.3f, .94f, .88f) : Color.white;
                if (GUI.Button(new Rect(30 + i % 3 * 108, 100 + i / 3 * 36, 104, 30), states[i])) Select(i);
            }
            for (int i = 0; i < Moves.Length; i++)
            {
                var item = Moves[i];
                var highlighted = diver.Emotes.Choosing ? diver.Emotes.Highlighted : diver.Emotes.Active;
                GUI.backgroundColor = highlighted == item.move ? new Color(.3f, .94f, .88f) : Color.white;
                var rect = i < 3 ? new Rect(30 + i * 108, 172, 104, 30) : new Rect(30 + (i - 3) * 81, 208, 77, 30);
                if (GUI.Button(rect, item.label)) Perform(item.move);
            }
            GUI.backgroundColor = Color.white;
            GUI.Label(new Rect(34, 244, 320, 24), diver.Emotes.Choosing
                ? $"Scroll to choose    /    Release B for {ExplorerEmotes.Label(diver.Emotes.Highlighted)}"
                : "B  Play or stop     Hold B + scroll to select");
            if (firstPerson && GUI.Button(new Rect(30, 275, 320, 25), echo && echo.enabled
                ? "E   /   Dock lighting        Shift + Space   /   Crew pulse" : "E   /   Test echolocation")) ToggleEcho();
        }
    }
}
