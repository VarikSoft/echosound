using System.Collections.Generic;
using UnityEngine;

namespace EchoSound.Sound
{
    /// <summary>Keeps at most one short, released PTT phrase in memory for an enemy that heard its pulse.</summary>
    [RequireComponent(typeof(PushToTalkVoice)), DisallowMultipleComponent]
    public sealed class MimicVoiceMemory : MonoBehaviour
    {
        private const float MaxSeconds = 2.8f;
        private const float LifetimeSeconds = 12f;
        private readonly List<float> samples = new List<float>();
        private PushToTalkVoice microphone;
        private int rate, recordedId, voicedSamples;
        private float expires;
        private bool saved;

        private void OnEnable()
        {
            microphone = GetComponent<PushToTalkVoice>();
            microphone.PcmFrameCaptured += Receive;
            microphone.CaptureFinished += Finish;
        }

        private void OnDisable()
        {
            microphone.PcmFrameCaptured -= Receive;
            microphone.CaptureFinished -= Finish;
            Forget();
        }

        private void Update()
        {
            if (saved && Time.time >= expires) Forget();
        }

        private void Receive(float[] frames, int sampleRate, int channels)
        {
            if (recordedId != microphone.CaptureId)
            {
                Forget();
                recordedId = microphone.CaptureId;
            }
            if (!microphone.IsSpeaking && samples.Count == 0) return;
            rate = sampleRate;
            int count = Mathf.Min(frames.Length / channels, (int)(rate * MaxSeconds) - samples.Count);
            if (microphone.IsSpeaking) voicedSamples += count;
            for (int frame = 0; frame < count; frame++)
            {
                float mono = 0f;
                for (int channel = 0; channel < channels; channel++) mono += frames[frame * channels + channel];
                samples.Add(mono / channels);
            }
        }

        private void Finish(int id, bool released)
        {
            if (recordedId != id) return;
            if (!released || rate == 0 || voicedSamples < rate * .17f)
            {
                Forget();
                return;
            }
            saved = true;
            expires = Time.time + LifetimeSeconds;
        }

        public bool IsRecording(int id) => microphone.IsRecording && microphone.CaptureId == id;

        public bool TryCopy(int id, out float[] phrase, out int sampleRate)
        {
            phrase = null;
            sampleRate = 0;
            if (!saved || recordedId != id || Time.time >= expires) return false;
            phrase = samples.ToArray();
            sampleRate = rate;
            return true;
        }

        public void Forget()
        {
            for (int index = 0; index < samples.Count; index++) samples[index] = 0f;
            samples.Clear();
            voicedSamples = 0;
            saved = false;
        }
    }
}
