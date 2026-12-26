using System;

namespace EchoSound.Networking
{
    /// <summary>One 20 ms, 16 kHz, mono PCM16 frame per network message.</summary>
    public static class VoiceFrameCodec
    {
        public const int SampleRate = 16000;
        public const int Samples = SampleRate / 50;
        public const int Bytes = Samples * 2;
        public const int EncodedLength = ((Bytes + 2) / 3) * 4;

        public static string Encode(float[] interleaved, int channels)
        {
            if (interleaved == null || channels < 1 || channels > 8 || interleaved.Length < channels) return null;
            int frames = interleaved.Length / channels;
            var bytes = new byte[Bytes];
            for (int i = 0; i < Samples; i++)
            {
                float index = i * (frames - 1f) / (Samples - 1);
                int first = (int)index;
                int second = Math.Min(frames - 1, first + 1);
                float fraction = index - first;
                float sample = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    float a = interleaved[first * channels + channel];
                    float b = interleaved[second * channels + channel];
                    sample += a + (b - a) * fraction;
                }
                sample /= channels;
                if (float.IsNaN(sample) || float.IsInfinity(sample)) sample = 0;
                short value = (short)(Math.Clamp(sample, -1, 1) * 32767);
                bytes[i * 2] = (byte)value;
                bytes[i * 2 + 1] = (byte)(value >> 8);
            }
            return Convert.ToBase64String(bytes);
        }

        public static bool TryDecode(string packet, out float[] samples)
        {
            samples = null;
            if (packet == null || packet.Length != EncodedLength) return false;
            byte[] bytes;
            try { bytes = Convert.FromBase64String(packet); }
            catch (FormatException) { return false; }
            if (bytes.Length != Bytes) return false;
            samples = new float[Samples];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = (short)(bytes[i * 2] | bytes[i * 2 + 1] << 8) / 32768f;
            return true;
        }
    }
}
