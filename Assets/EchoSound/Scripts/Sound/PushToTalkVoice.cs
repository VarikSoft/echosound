using System;
using UnityEngine;

namespace EchoSound.Sound
{
    /// <summary>
    /// Local PTT capture. The microphone is opened only while V is held in focused gameplay.
    /// No loopback or recording to disk. Voice drives the shared sound bus and optional PCM consumers.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("EchoSound/Sound/Push To Talk Voice")]
    public sealed class PushToTalkVoice : MonoBehaviour
    {
        public KeyCode talkKey = KeyCode.V;
        [Tooltip("Empty uses the OS default microphone. Otherwise use an exact Microphone.devices name.")]
        public string microphoneDevice = "";
        public const string MicrophonePreference = "EchoSound_MicrophoneDevice";
        public Transform mouth;
        [Range(-70f, -15f)] public float noiseGateDb = -48f;
        [Range(-35f, -3f)] public float fullLevelDb = -18f;
        [Min(1f)] public float quietRadius = 10f;
        [Min(1f)] public float loudRadius = 26f;
        [Range(0.2f, 0.8f)] public float pulseInterval = 0.35f;
        public bool showIndicator = true;

        public enum CaptureState { Idle, Starting, Listening, Speaking, Unavailable }
        public CaptureState State { get; private set; }
        public bool IsRecording => recording != null;
        public int CaptureId { get; private set; }
        public float Level => activity.Level;
        /// <summary>Whether the noise gate is open for the frame being delivered to PcmFrameCaptured.</summary>
        public bool IsSpeaking => activity.IsSpeaking;
        public string Error { get; private set; }

        /// <summary>
        /// Optional local PCM consumer: interleaved samples, sample rate, channel count.
        /// The buffer is reused; copy it during the callback if it must be retained.
        /// Invoked only while PTT is held, including quiet frames for continuous timing.
        /// </summary>
        public event Action<float[], int, int> PcmFrameCaptured;
        public event Action<int, bool> CaptureFinished;

        private readonly VoiceActivity activity = new VoiceActivity();
        private AudioClip recording;
        private string activeDevice;
        private float[] frame;
        private int frameSamples, readPosition, lastPosition;
        private float startTime, lastDataTime, nextPulse;
        private bool wasHeld, focused = true;

        /// <summary>A raised screen (the camera tablet) frees the cursor for its buttons; talking stays live.</summary>
        public static bool ScreenUp { get; set; }
        private static bool Playing => Cursor.lockState == CursorLockMode.Locked || ScreenUp;

        private void Update()
        {
            bool held = focused && Application.isFocused && Playing
                && Input.GetKey(talkKey) && !Input.GetKey(KeyCode.Escape) && Time.timeScale > 0f;
            if (!held)
            {
                if (IsRecording && focused && Application.isFocused && Playing)
                {
                    try { ReadMicrophone(); }
                    catch (Exception exception) { Fail("Cannot read the end of the phrase. Press V again.", exception); }
                }
                bool released = focused && Application.isFocused && Playing
                    && !Input.GetKey(talkKey) && !Input.GetKey(KeyCode.Escape) && Time.timeScale > 0f;
                if (wasHeld || IsRecording) StopCapture(released);
                wasHeld = false;
                return;
            }
            if (!wasHeld) BeginCapture();
            wasHeld = true;
            if (recording == null) return;
            try { ReadMicrophone(); }
            catch (Exception exception) { Fail("Microphone disconnected. Check input settings and press V again.", exception); }
        }

        private void BeginCapture()
        {
            StopCapture();
            Error = null;
            try
            {
                string[] devices = Microphone.devices;
                if (devices.Length == 0) { Fail("No microphone. Check Windows input and microphone access."); return; }
                string selected = PlayerPrefs.GetString(MicrophonePreference, microphoneDevice);
                activeDevice = string.IsNullOrWhiteSpace(selected) ? null : selected;
                if (activeDevice != null && Array.IndexOf(devices, activeDevice) < 0)
                { Fail("Selected microphone is unavailable. Check Push To Talk Voice settings."); return; }
                Microphone.GetDeviceCaps(activeDevice, out int minRate, out int maxRate);
                int sampleRate = maxRate == 0 ? 24000 : Mathf.Clamp(24000, Mathf.Max(1, minRate), maxRate);
                recording = Microphone.Start(activeDevice, true, 2, sampleRate);
                if (recording == null) { Fail("Cannot open microphone. Allow microphone access in Windows settings."); return; }
                CaptureId++;
                frameSamples = Mathf.Max(1, recording.frequency / 50); // 20 ms per channel
                frame = new float[frameSamples * recording.channels];
                readPosition = lastPosition = 0;
                startTime = lastDataTime = Time.realtimeSinceStartup;
                nextPulse = Time.time;
                State = CaptureState.Starting;
            }
            catch (Exception exception) { Fail("Cannot open microphone. Check input settings and press V again.", exception); }
        }

        private void ReadMicrophone()
        {
            float now = Time.realtimeSinceStartup;
            int position = Microphone.GetPosition(activeDevice);
            if (position < 0 || !Microphone.IsRecording(activeDevice))
            {
                if (now - startTime > 2f) Fail("Microphone did not start. Check access and press V again.");
                return;
            }
            if (position == lastPosition)
            {
                if (now - lastDataTime > 2f) Fail("No microphone data. Check the device and press V again.");
                return;
            }
            // After a stalled frame, skip old audio rather than emitting a burst of stale speech.
            if (now - lastDataTime > 0.25f)
                readPosition = (position - frameSamples + recording.samples) % recording.samples;
            lastPosition = position;
            lastDataTime = now;
            int available = (position - readPosition + recording.samples) % recording.samples;
            if (available > frameSamples * 12)
            {
                readPosition = (position - frameSamples * 12 + recording.samples) % recording.samples;
                available = frameSamples * 12;
            }
            while (available >= frameSamples)
            {
                if (!recording.GetData(frame, readPosition)) { Fail("Cannot read microphone samples."); return; }
                readPosition = (readPosition + frameSamples) % recording.samples;
                available -= frameSamples;
                activity.Process(frame, (float)frameSamples / recording.frequency, noiseGateDb, fullLevelDb, recording.channels);
                if (PcmFrameCaptured != null)
                    foreach (Action<float[], int, int> consumer in PcmFrameCaptured.GetInvocationList())
                        try { consumer(frame, recording.frequency, recording.channels); }
                        catch (Exception exception) { Debug.LogException(exception); }
            }
            State = activity.IsSpeaking ? CaptureState.Speaking : CaptureState.Listening;
            if (activity.IsSpeaking && activity.Level > 0.025f && Time.time >= nextPulse)
            {
                nextPulse = Time.time + Mathf.Max(0.2f, pulseInterval);
                float radius = Mathf.Lerp(quietRadius, Mathf.Max(quietRadius, loudRadius), activity.Level);
                Vector3 origin = mouth != null ? mouth.position : transform.position + Vector3.up * 1.6f;
                SoundBus.Emit(origin, radius, Mathf.Lerp(0.45f, 1.35f, activity.Level), SoundType.Voice, gameObject, CaptureId);
            }
        }

        private void Fail(string message, Exception exception = null)
        {
            StopCapture();
            Error = message;
            State = CaptureState.Unavailable;
            Debug.LogWarning("Push to talk: " + message + (exception == null ? "" : " " + exception.Message), this);
        }

        public void StopCapture() => StopCapture(false);

        private void StopCapture(bool released)
        {
            bool hadRecording = recording != null;
            if (hadRecording)
            {
                try { Microphone.End(activeDevice); } catch (Exception) { /* Device may have been removed. */ }
                Destroy(recording);
            }
            recording = null;
            frame = null;
            activity.Reset();
            if (State != CaptureState.Unavailable) State = CaptureState.Idle;
            if (hadRecording) CaptureFinished?.Invoke(CaptureId, released);
        }

        private void OnDisable() { StopCapture(); wasHeld = false; }
        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            if (!hasFocus) { StopCapture(); wasHeld = false; }
        }
        private void OnApplicationPause(bool paused)
        {
            if (paused) { StopCapture(); wasHeld = false; }
        }
    }
}
