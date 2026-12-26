using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using EchoSound.Companion;
using EchoSound.Networking;
using EchoSound.Sound;

namespace EchoSound.Editor.Tests
{
    public static class VoiceChecks
    {
        [MenuItem("EchoSound/Checks/Validate voice activity")]
        public static void Validate()
        {
            CheckNetworkEncoding();
            var activity = new VoiceActivity();
            var pcm = new float[480];
            activity.Process(pcm, 0.02f, -48, -18);
            Require(!activity.IsSpeaking && activity.Level == 0, "Silence must not open the gate.");
            for (int i = 0; i < pcm.Length; i++) pcm[i] = 0.3f;
            activity.Process(pcm, 0.02f, -48, -18);
            Require(!activity.IsSpeaking, "DC input must not be mistaken for voice.");
            for (int i = 0; i < pcm.Length; i++) pcm[i] = i % 2 == 0 ? 0.3f : -0.3f;
            activity.Process(pcm, 0.02f, -48, -18, 2);
            Require(!activity.IsSpeaking, "Opposite channel DC offsets must not open the voice gate.");
            Fill(pcm, 0.001f);
            for (int i = 0; i < 10; i++) activity.Process(pcm, 0.02f, -48, -18);
            Require(!activity.IsSpeaking, "Noise below the gate must remain silent.");
            Fill(pcm, 0.02f);
            for (int i = 0; i < 10; i++) activity.Process(pcm, 0.02f, -48, -18);
            float quiet = activity.Level;
            Require(activity.IsSpeaking && quiet > 0, "Quiet speech must open the gate.");
            Fill(pcm, 0.2f);
            for (int i = 0; i < 10; i++) activity.Process(pcm, 0.02f, -48, -18);
            Require(activity.Level > quiet + 0.25f, "Louder speech must produce a stronger level.");
            Array.Clear(pcm, 0, pcm.Length);
            activity.Process(pcm, 0.02f, -48, -18);
            Require(activity.IsSpeaking, "Short pauses must not chatter the gate.");
            for (int i = 0; i < 50; i++) activity.Process(pcm, 0.02f, -48, -18);
            Require(!activity.IsSpeaking && activity.Level < 0.001f, "Silence must close the gate and release the meter.");
            Fill(pcm, 0.2f);
            activity.Process(pcm, 0.02f, -48, -18);
            activity.Reset();
            Require(!activity.IsSpeaking && activity.Level == 0, "PTT release must clear the detector immediately.");
            var go = new GameObject("Voice lifecycle check");
            try
            {
                var voice = go.AddComponent<PushToTalkVoice>();
                Require(!voice.IsRecording && voice.State == PushToTalkVoice.CaptureState.Idle, "Adding the component must not open the microphone.");
                voice.StopCapture();
                voice.enabled = false;
                Require(!voice.IsRecording, "Stopping an idle recorder must be safe.");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
            Debug.Log("Voice checks: all tests passed (synthetic PCM; microphone was not opened).");
        }

        private static void CheckNetworkEncoding()
        {
            var stereo = new float[960];
            for (int i = 0; i < stereo.Length / 2; i++)
            {
                stereo[i * 2] = .5f * Mathf.Sin(i * .15f);
                stereo[i * 2 + 1] = stereo[i * 2];
            }
            string packet = VoiceFrameCodec.Encode(stereo, 2);
            Require(packet != null && packet.Length == VoiceFrameCodec.EncodedLength &&
                VoiceFrameCodec.TryDecode(packet, out var decoded) &&
                decoded.Length == VoiceFrameCodec.Samples && Mathf.Abs(decoded[30]) > .05f &&
                !VoiceFrameCodec.TryDecode("invalid", out _), "LAN voice must encode a bounded, audible mono frame and reject malformed packets.");
        }

        [MenuItem("EchoSound/Checks/Validate voice orders")]
        public static void ValidateOrders()
        {
            Require(WhisperClient.AudioContext(16000, 16000) == 512, "Short PTT phrases use a bounded padded window.");
            Require(WhisperClient.AudioContext(20 * 16000, 16000) >= 1100, "Long phrases must keep all audio plus the margin.");
            Require(WhisperClient.AudioContext(40 * 16000, 16000) == 1500, "Do not exceed the model's context.");
            float[] padded = WhisperClient.PadForRecognition(new[] { 0.25f, -0.25f });
            Require(padded.Length == 32002 && padded[16000] == 0.25f && padded[16001] == -0.25f
                && padded[0] == 0 && padded[32001] == 0, "Padding must preserve the exact original PCM.");
            var level = new float[4800];
            for (int i = 0; i < level.Length; i++) level[i] = 0.5f;
            float[] down = WhisperClient.Resample(level, 48000, 16000);
            Require(down.Length == 1600 && Mathf.Approximately(down[800], 0.5f), "Downsampling must keep the duration and level.");
            Require(WhisperClient.Resample(new float[2400], 24000, 16000).Length == 1600, "A non-integer rate ratio must keep the duration.");
            Require(WhisperClient.Resample(new float[800], 8000, 16000).Length == 1600, "Upsampling must keep the duration.");
            Require(ReferenceEquals(WhisperClient.Resample(level, 16000, 16000), level), "A matching rate needs no resampling.");

            byte[] wav = WhisperClient.EncodeWav(new[] { 0f, 1f, -1f, 2f }, 16000);
            Require(wav.Length == 44 + 8, "A WAV file is a 44-byte header and two bytes per sample.");
            Require(Encoding.ASCII.GetString(wav, 0, 4) == "RIFF" && Encoding.ASCII.GetString(wav, 8, 8) == "WAVEfmt ", "The WAV header must be valid.");
            Require(BitConverter.ToInt32(wav, 4) == wav.Length - 8 && BitConverter.ToInt32(wav, 40) == 8, "The WAV sizes must match its contents.");
            Require(BitConverter.ToInt16(wav, 22) == 1 && BitConverter.ToInt32(wav, 24) == 16000 && BitConverter.ToInt16(wav, 34) == 16, "The WAV format must be mono 16-bit at the given rate.");
            Require(BitConverter.ToInt16(wav, 46) == short.MaxValue && BitConverter.ToInt16(wav, 50) == short.MaxValue, "Samples above full scale must clip.");

            Require(WhisperClient.CleanTranscript(" Open the door.\n") == "Open the door.", "Speech must survive cleaning.");
            Require(WhisperClient.CleanTranscript(" [BLANK_AUDIO]\n") == "", "Blank audio markers are not speech.");
            Require(WhisperClient.CleanTranscript(" (music) *coughs* ") == "", "Sound descriptions are not speech.");
            Require(WhisperClient.CleanTranscript(" ...\n") == "", "Punctuation alone is not speech.");
            Require(WhisperClient.CleanTranscript(null) == "", "A missing transcript is empty.");
            Debug.Log("Voice order checks: all tests passed (no microphone or server needed).");
        }

        private static void Fill(float[] pcm, float amplitude)
        {
            for (int i = 0; i < pcm.Length; i++) pcm[i] = amplitude * Mathf.Sin(2 * Mathf.PI * 200 * i / 24000f);
        }
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Voice check: " + message);
        }
    }
}
