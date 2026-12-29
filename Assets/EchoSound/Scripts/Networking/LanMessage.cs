using System;
using UnityEngine;

namespace EchoSound.Networking
{
    [Serializable]
    public sealed class LanMember
    {
        public int seat;
        public string name;
        public bool ready;
        public bool arrived;
        public bool positioned;
        public Vector3 position;
        public float yaw;
        public float pitch;
        public bool crouched;
        public Color fabric;
        public Color trim;
        public int emote;
        public bool tablet;
    }

    [Serializable]
    public sealed class LanMessage
    {
        public string type;
        public string text;
        public int seat;
        public int number;
        public int argument;
        public int epoch;
        public int version;
        public int sector;
        public bool flag;
        public Vector3 position;
        public float radius;
        public float intensity;
        public LanMember member;
        public LanMember[] members;
    }
}
