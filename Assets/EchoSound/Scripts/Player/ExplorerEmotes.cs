using EchoSound.Puzzles;
using UnityEngine;

namespace EchoSound
{
    public enum ExplorerEmote { None, SixSeven, DefaultStep, TocToc, Floss, Wave, Phew, Flinch }

    /// <summary>One state per diver. Only the local player reads input. Preview and crew use Play directly.</summary>
    public sealed class ExplorerEmotes
    {
        public static System.Collections.Generic.IReadOnlyList<ExplorerEmote> Choices { get; } =
            System.Array.AsReadOnly(new[] { ExplorerEmote.SixSeven, ExplorerEmote.DefaultStep, ExplorerEmote.TocToc,
                ExplorerEmote.Floss, ExplorerEmote.Wave });
        public static string Label(ExplorerEmote move) => move switch
        {
            ExplorerEmote.SixSeven => "6–7",
            ExplorerEmote.DefaultStep => "Default Step",
            ExplorerEmote.TocToc => "Toc Toc",
            _ => move.ToString()
        };
        public ExplorerEmote Active { get; private set; }
        public ExplorerEmote Selected => Choices[selectedIndex];
        public ExplorerEmote Highlighted => Choices[hoverIndex];
        public bool Choosing => holding && (scrolled || Time.unscaledTime - choiceStart >= .18f);
        public bool CanChoose { get; private set; }
        public bool Dancing => IsDance(Active);
        public static bool IsDance(ExplorerEmote move) => move is ExplorerEmote.SixSeven or ExplorerEmote.DefaultStep
            or ExplorerEmote.TocToc or ExplorerEmote.Floss;
        private float start, end, release, choiceStart;
        private int selectedIndex, hoverIndex;
        private bool holding, scrolled;
        private Transform threat;
        private Vector3 startledAt;
        private float safeAfter, expires;
        private bool brokeFree;

        public static float Duration(ExplorerEmote move) => move switch
        {
            ExplorerEmote.Flinch => .55f,
            ExplorerEmote.Phew => 2.12f,
            ExplorerEmote.Wave => 1.86f,
            _ => float.PositiveInfinity
        };

        public static float PreviewLength(ExplorerEmote move) => move switch
        {
            ExplorerEmote.SixSeven => 4 * 60 / ExplorerChoreography.Tempo(move),
            ExplorerEmote.DefaultStep => 8 * 60 / ExplorerChoreography.Tempo(move),
            ExplorerEmote.TocToc => 6 * 60 / ExplorerChoreography.Tempo(move),
            ExplorerEmote.Floss => 3 * 60 / ExplorerChoreography.Tempo(move),
            _ => Duration(move) + .55f
        };

        // A preview or another diver can join a dance partway through its cycle.
        public void Play(ExplorerEmote move, float elapsed = 0)
        {
            if (move == ExplorerEmote.None) { Stop(); return; }
            Active = move;
            start = Time.time - Mathf.Max(0, elapsed);
            end = start + Duration(move);
            release = move == ExplorerEmote.Flinch ? .26f : .32f;
        }

        public void Stop()
        {
            if (Active == ExplorerEmote.None || end <= Time.time + .15f) return;
            release = .15f;
            end = Time.time + release;
        }

        internal void Reset()
        {
            Active = ExplorerEmote.None;
            CanChoose = holding = brokeFree = false;
            threat = null;
        }

        internal void Incoming(Transform attacker, Vector3 position)
        {
            Reset();
            Play(ExplorerEmote.Flinch);
            threat = attacker;
            startledAt = position;
            safeAfter = Time.time + 1.05f;
            expires = Time.time + 5;
        }

        internal void Escaped()
        {
            Reset();
            // The camera is still returning from the grab. Wait for it and for a safe landing.
            brokeFree = true;
            safeAfter = Time.time + .52f;
            expires = Time.time + 3;
        }

        internal void Tick(FirstPersonPlayer player, bool grounded)
        {
            CanChoose = false;
            if (Time.time >= end) Active = ExplorerEmote.None;
            if (player == null) return;
            if (!player.isActiveAndEnabled || player.IsCaptured || (player.Health && !player.Health.IsAlive))
            {
                Reset();
                return;
            }
            bool available = player.ViewAttached && !RoomRecord.OpenRecord && !player.MapOpen;
            if (brokeFree || threat)
            {
                if (Time.time > expires) { brokeFree = false; threat = null; }
                else if (available && grounded && Time.time >= safeAfter &&
                    (brokeFree || ClearedStrike(player.transform.position)))
                {
                    threat = null;
                    brokeFree = false;
                    Play(ExplorerEmote.Phew);
                }
            }

            if (!available || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetKeyDown(KeyCode.G))
            {
                holding = false;
                if (Dancing || Active == ExplorerEmote.Wave) Stop();
                return;
            }
            if (Cursor.lockState != CursorLockMode.Locked || Active == ExplorerEmote.Flinch || brokeFree)
            {
                holding = false;
                return;
            }
            CanChoose = true;
            if (ReadInput() is ExplorerEmote move) Play(move);
        }

        // null keeps the current animation. None is an explicit stop.
        internal ExplorerEmote? ReadInput() => HandleInput(Input.GetKeyDown(KeyCode.B), Input.GetKey(KeyCode.B),
            Input.GetKeyUp(KeyCode.B), Input.mouseScrollDelta.y);

        private ExplorerEmote? HandleInput(bool pressed, bool held, bool released, float scroll)
        {
            if (pressed)
            {
                choiceStart = Time.unscaledTime;
                hoverIndex = selectedIndex;
                holding = true;
                scrolled = false;
            }
            if (!holding) return null;
            if (scroll != 0)
            {
                hoverIndex = (hoverIndex + (scroll > 0 ? -1 : 1) + Choices.Count) % Choices.Count;
                scrolled = true;
            }
            if (released)
            {
                bool stop = !Choosing && (Dancing || Active == ExplorerEmote.Wave);
                holding = false;
                selectedIndex = hoverIndex;
                return stop ? ExplorerEmote.None : Selected;
            }
            if (!held) holding = false;
            return null;
        }

        private bool ClearedStrike(Vector3 position)
        {
            // Moving away matters. Dodging in place and the monster retreating alone do not count.
            Vector3 travel = Vector3.ProjectOnPlane(position - startledAt, Vector3.up);
            return travel.sqrMagnitude >= 1.5f * 1.5f && (position - threat.position).sqrMagnitude >= 3.2f * 3.2f;
        }

        internal void Pose(Transform root, Transform[] bones, bool firstPerson, float tuck, float footwork,
            float pitch, float drop)
        {
            if (Active == ExplorerEmote.None) return;
            float age = Time.time - start;
            float attack = Active == ExplorerEmote.Flinch ? .125f : .21f;
            float weight = Mathf.SmoothStep(0, 1, Mathf.Min(age / attack, (end - Time.time) / release));
            if (weight > 0)
                ExplorerChoreography.Apply(root, bones, Active, age, weight, firstPerson, tuck, footwork, pitch, drop);
        }
    }
}
