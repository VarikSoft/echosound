using System;
using EchoSound.Rooms;
using EchoSound.Sound;
using EchoSound.VFX;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>Jump directly into the hand-authored rooms used by the level generator.</summary>
    public sealed class RoomSecretsPlayground : MonoBehaviour
    {
        [Serializable]
        private struct Stop
        {
            public RoomTemplate room;
            public Vector3 spawn;
            public float heading;
        }

        [SerializeField] private FirstPersonPlayer player;
        [SerializeField] private Stop[] stops;
        private RoomTemplate currentRoom;
        private int currentStop;

        private void Start() => Enter(0);

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) Enter(0);
            if (Input.GetKeyDown(KeyCode.Alpha2)) Enter(1);
            if (Input.GetKeyDown(KeyCode.Alpha3)) Enter(2);
            if (Input.GetKeyDown(KeyCode.T) || player.transform.position.y < -3f) Enter(currentStop);
        }

        private void Enter(int index)
        {
            if (index >= stops.Length) return;
            currentStop = index;
            if (currentRoom != null)
            {
                currentRoom.gameObject.SetActive(false);
                Destroy(currentRoom.gameObject);
            }

            var stop = stops[index];
            currentRoom = Instantiate(stop.room, Vector3.zero, Quaternion.identity);
            SoundBus.ClearPending();
            if (EcholocationManager.Instance != null) EcholocationManager.Instance.ClearAllPulses();
            player.Teleport(stop.spawn);
            player.transform.rotation = Quaternion.Euler(0, stop.heading, 0);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            SoundBus.Emit(stop.spawn + Vector3.up, 12f, .8f, SoundType.Interaction);
        }

        private void OnGUI()
        {
            if (currentRoom == null || Event.current.type != EventType.Repaint) return;
            var panel = new Rect(24, 21, Mathf.Min(535, Screen.width - 48), 76);
            GUI.Box(panel, GUIContent.none);
            GUI.Label(new Rect(panel.x + 14, panel.y + 9, panel.width - 28, 22), currentRoom.displayName);
            GUI.Label(new Rect(panel.x + 14, panel.y + 36, panel.width - 28, 22),
                "1  Moon register    2  Dispatch    3  Salt flats    T  Restart    LMB  Use");
        }
    }
}
