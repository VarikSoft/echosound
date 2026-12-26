using System;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Combat
{
    /// <summary>One greeting per encounter, with room for a reply in the diver's own voice.</summary>
    [Serializable]
    internal sealed class MimicLure
    {
        [Serializable]
        private struct Lines
        {
            public AudioClip steps, impact, mechanism, voice;

            public AudioClip For(SoundType sound) => sound switch
            {
                SoundType.Interaction => mechanism,
                SoundType.Voice => voice,
                SoundType.FootstepWalk or SoundType.FootstepRun => steps,
                _ => impact
            };
        }

        [SerializeField] private Lines english, russian;
        private MimicVoiceMemory memory;
        private int capture;
        private float heardAt = float.NegativeInfinity;
        private SoundType context;
        private Vector3 contextPosition;
        private float contextAt = float.NegativeInfinity;
        private AudioClip replay;
        private float finishAt, pulseAt;
        private int calls;

        public bool Speaking => Time.time < finishAt;
        public bool Distracted(Vector3 player) => Time.time - contextAt < 1.15f &&
            (contextPosition - player).sqrMagnitude <= 4f * 4f;
        public bool ReadyToReveal => calls > 0 && Time.time >= finishAt + .65f;

        public SoundType Prompt { get; private set; }

        public void Hear(in SoundEvent sound, bool rememberSpeech = true)
        {
            if (sound.Type is SoundType.Interaction or SoundType.Impact or SoundType.Land &&
                sound.Timestamp >= contextAt)
            {
                context = sound.Type;
                contextPosition = sound.Position;
                contextAt = sound.Timestamp;
            }
            if (!rememberSpeech || sound.Type != SoundType.Voice || sound.Tag is not int id || sound.Source == null ||
                sound.Timestamp < heardAt || !sound.Source.TryGetComponent(out MimicVoiceMemory source)) return;
            memory = source;
            capture = id;
            heardAt = sound.Timestamp;
        }

        public void Tick(AudioSource mouth, GameObject owner, float contactTime, bool watching)
        {
            if (Speaking)
            {
                if (Time.time >= pulseAt) Pulse(mouth, owner);
                return;
            }
            if (replay != null) Stop(mouth);
            if (contactTime < .65f || calls >= 2) return;
            bool heardSpeech = memory != null && Time.time - heardAt < 12f;
            // Let the player finish. Holding V must never keep the mimic docile forever.
            if (heardSpeech && contactTime < 3f && (memory.IsRecording(capture) || Time.time - heardAt < .45f)) return;
            if (calls > 0 && (!heardSpeech || Time.time < finishAt + .85f || Time.time - heardAt < .45f ||
                memory.IsRecording(capture))) return;

            AudioClip clip = CopyPhrase();
            if (clip == null)
            {
                if (calls > 0) return;
                Prompt = heardSpeech ? SoundType.Voice : Time.time - contextAt < 4f ? context :
                    watching ? SoundType.Impact : SoundType.FootstepWalk;
                clip = Line(Prompt);
            }
            calls++;
            if (mouth == null || clip == null) return;
            mouth.outputAudioMixerGroup = AudioManager.Instance.voiceGroup;
            mouth.pitch = clip == replay ? .96f : 1f;
            mouth.clip = clip;
            mouth.Play();
            finishAt = Time.time + clip.length / mouth.pitch;
            Pulse(mouth, owner);
        }

        private AudioClip Line(SoundType prompt) =>
            (Application.systemLanguage == SystemLanguage.Russian ? russian : english).For(prompt);

        public void PlayReplicaLine(AudioSource mouth, SoundType prompt)
        {
            if (!mouth) return;
            mouth.outputAudioMixerGroup = AudioManager.Instance.voiceGroup;
            mouth.pitch = 1;
            mouth.clip = Line(prompt);
            if (mouth.clip) mouth.Play();
        }

        private void Pulse(AudioSource mouth, GameObject owner)
        {
            pulseAt = Time.time + .4f;
            SoundBus.Emit(mouth.transform.position, 13f, .72f, SoundType.Voice, owner);
        }

        public AudioClip CopyPhrase()
        {
            if (memory == null || Time.time - heardAt >= 12f || memory.IsRecording(capture)) return null;
            var source = memory;
            memory = null;
            if (!source.TryCopy(capture, out float[] phrase, out int rate) || phrase.Length == 0) return null;
            int length = Mathf.Min(phrase.Length, rate * 2);
            if (length < phrase.Length) Array.Resize(ref phrase, length);
            float peak = 0f;
            for (int i = 0; i < length; i++) peak = Mathf.Max(peak, Mathf.Abs(phrase[i]));
            // Bring soft speech closer to the recorded lines without raising room noise indefinitely.
            float gain = Mathf.Min(4f, .78f / Mathf.Max(.001f, peak));
            for (int i = 0; i < length; i++) phrase[i] *= gain;
            int fade = Mathf.Min(length, rate / 40);
            for (int i = 0; i < fade; i++) phrase[length - 1 - i] *= (float)i / fade;
            replay = AudioClip.Create("Mimic voice", length, 1, rate, false);
            replay.SetData(phrase, 0);
            Array.Clear(phrase, 0, length);
            return replay;
        }

        public void Stop(AudioSource mouth)
        {
            if (mouth != null)
            {
                mouth.Stop();
                mouth.clip = null;
                mouth.pitch = 1f;
            }
            if (replay != null) UnityEngine.Object.Destroy(replay);
            replay = null;
            // Keep the end time of a completed phrase for the beat of silence.
            finishAt = Mathf.Min(finishAt, Time.time);
        }

        public void Reset(AudioSource mouth)
        {
            Stop(mouth);
            finishAt = 0f;
            memory = null;
            heardAt = contextAt = float.NegativeInfinity;
            calls = 0;
        }
    }
}
