using System;
using System.Collections.Generic;
using EchoSound.Networking;
using EchoSound.Sound;
using UnityEngine;

namespace EchoSound.Testing
{
    /// <summary>A bounded jitter buffer read by Unity's audio thread and written on the game thread.</summary>
    internal sealed class CrewVoiceBuffer
    {
        private readonly float[] samples = new float[VoiceFrameCodec.Samples * 12];
        private readonly object gate = new();
        private int read, count;
        private bool buffered;

        public void Add(float[] frame)
        {
            lock (gate)
            {
                int overflow = Mathf.Max(0, count + frame.Length - samples.Length);
                read = (read + overflow) % samples.Length;
                count -= overflow;
                int write = (read + count) % samples.Length;
                foreach (float sample in frame)
                {
                    samples[write] = sample;
                    write = (write + 1) % samples.Length;
                }
                count += frame.Length;
            }
        }

        public void Read(float[] output)
        {
            lock (gate)
            {
                Array.Clear(output, 0, output.Length);
                if (!buffered && count < Math.Min(samples.Length, Math.Max(VoiceFrameCodec.Samples * 4, output.Length))) return;
                buffered = true;
                int available = Math.Min(output.Length, count);
                for (int i = 0; i < available; i++)
                {
                    output[i] = samples[read];
                    read = (read + 1) % samples.Length;
                }
                count -= available;
                if (count == 0) buffered = false;
            }
        }

        public void Clear()
        {
            lock (gate) { read = count = 0; buffered = false; }
        }
    }

    internal sealed class CrewVoiceChat : MonoBehaviour
    {
        private sealed class Speaker
        {
            public AudioSource source;
            public AudioClip clip;
            public AudioLowPassFilter filter;
            public AudioHighPassFilter band;
            public AudioDistortionFilter crunch;
            public bool radio;
            public float lastFrame;
            public readonly CrewVoiceBuffer buffer = new();
        }

        private readonly Dictionary<int, Speaker> speakers = new();
        private readonly RaycastHit[] barriers = new RaycastHit[12];
        private LanSession session;
        private DiveHub hub;
        private FirstPersonPlayer player;
        private PushToTalkVoice microphone;
        private float nextOcclusion;
        private int epoch = -1;
        private uint crackle = 0xA341316C;

        internal void Initialize(LanSession link, DiveHub owner, FirstPersonPlayer diver)
        {
            session = link;
            hub = owner;
            player = diver;
            microphone = player.GetComponent<PushToTalkVoice>();
            microphone.PcmFrameCaptured += Send;
            session.VoiceReceived += Receive;
            session.RosterChanged += Reconcile;
            session.VoiceMuteChanged += MuteChanged;
        }

        private void Send(float[] samples, int sampleRate, int channels)
        {
            if (!session || !session.Connected || hub.InBunker != session.InPractice || !player.enabled) return;
            session.PublishVoice(VoiceFrameCodec.Encode(samples, channels), CrewRadio.Live(player));
        }

        private void Receive(int seat, string packet, bool sentByRadio)
        {
            if (session.IsMuted(seat) || hub.InBunker != session.InPractice ||
                !VoiceFrameCodec.TryDecode(packet, out var samples)) return;
            var avatar = hub.Replicas.Avatar(seat);
            if (!avatar || !avatar.gameObject.activeInHierarchy) return;
            // Speech goes through the handset only when both radios are on; otherwise it is plain room speech.
            player.TryGetComponent<CrewRadio>(out var handset);
            bool radio = sentByRadio && handset && handset.On;
            if (!radio && Vector3.Distance(avatar.transform.position, player.transform.position) > 25f) return;
            if (!speakers.TryGetValue(seat, out var speaker))
            {
                var mouth = new GameObject("Crew voice");
                mouth.transform.SetParent(avatar.transform, false);
                mouth.transform.localPosition = Vector3.up * 1.5f;
                var source = mouth.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = true;
                source.spatialBlend = 1;
                source.dopplerLevel = 0;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 1.3f;
                source.maxDistance = 25f;
                source.outputAudioMixerGroup = AudioManager.Instance.voiceGroup;
                speaker = new Speaker { source = source, filter = mouth.AddComponent<AudioLowPassFilter>() };
                speaker.filter.cutoffFrequency = 22000;
                speaker.band = mouth.AddComponent<AudioHighPassFilter>();
                speaker.band.cutoffFrequency = 380;
                speaker.band.enabled = false;
                speaker.crunch = mouth.AddComponent<AudioDistortionFilter>();
                speaker.crunch.distortionLevel = .35f;
                speaker.crunch.enabled = false;
                speaker.clip = AudioClip.Create($"Crew voice {seat}", VoiceFrameCodec.SampleRate,
                    1, VoiceFrameCodec.SampleRate, true, speaker.buffer.Read);
                source.clip = speaker.clip;
                speakers.Add(seat, speaker);
            }
            if (!speaker.source) return;
            if (speaker.radio != radio) Route(speaker, radio);
            if (radio)
            {
                CrewRadio.Degrade(samples, ref crackle);
                handset.Heard();
            }
            speaker.lastFrame = Time.unscaledTime;
            speaker.buffer.Add(samples);
            if (!speaker.source.isPlaying) speaker.source.Play();
        }

        private static void Route(Speaker speaker, bool radio)
        {
            speaker.radio = radio;
            speaker.source.spatialBlend = radio ? 0 : 1;
            speaker.band.enabled = speaker.crunch.enabled = radio;
            speaker.filter.cutoffFrequency = radio ? 3200 : 22000;
            speaker.source.volume = 1;
        }

        private void MuteChanged(int seat)
        {
            if (!speakers.TryGetValue(seat, out var speaker)) return;
            speaker.buffer.Clear();
            if (speaker.source) speaker.source.Stop();
        }

        private void Reconcile()
        {
            var removed = new List<int>();
            foreach (var pair in speakers)
                if (session.Find(pair.Key) == null)
                {
                    Dispose(pair.Value);
                    removed.Add(pair.Key);
                }
            foreach (int seat in removed) speakers.Remove(seat);
        }

        private void Update()
        {
            if (!session || !session.Connected) return;
            if (epoch != session.Epoch)
            {
                epoch = session.Epoch;
                foreach (var speaker in speakers.Values)
                {
                    speaker.buffer.Clear();
                    if (speaker.source) speaker.source.Stop();
                }
            }
            if (Time.unscaledTime < nextOcclusion) return;
            nextOcclusion = Time.unscaledTime + .12f;
            Vector3 ear = player.view.transform.position;
            foreach (var pair in speakers)
            {
                var speaker = pair.Value;
                if (!speaker.source || !speaker.source.isPlaying) continue;
                if (Time.unscaledTime - speaker.lastFrame > .6f)
                {
                    speaker.source.Stop();
                    speaker.buffer.Clear();
                    continue;
                }
                if (speaker.radio) continue;
                Vector3 ray = speaker.source.transform.position - ear;
                bool blocked = false;
                int count = Physics.RaycastNonAlloc(ear, ray.normalized, barriers, ray.magnitude,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    Transform hit = barriers[i].collider.transform;
                    if (hit.IsChildOf(player.transform) || hit.IsChildOf(speaker.source.transform.parent)) continue;
                    blocked = true;
                    break;
                }
                speaker.filter.cutoffFrequency = blocked ? 900 : 22000;
                speaker.source.volume = blocked ? .40f : 1f;
            }
        }

        private static void Dispose(Speaker speaker)
        {
            speaker.buffer.Clear();
            if (speaker.source) Destroy(speaker.source.gameObject);
            if (speaker.clip) Destroy(speaker.clip);
        }

        private void OnDestroy()
        {
            if (microphone) microphone.PcmFrameCaptured -= Send;
            if (session)
            {
                session.VoiceReceived -= Receive;
                session.RosterChanged -= Reconcile;
                session.VoiceMuteChanged -= MuteChanged;
            }
            foreach (var speaker in speakers.Values) Dispose(speaker);
        }
    }
}
