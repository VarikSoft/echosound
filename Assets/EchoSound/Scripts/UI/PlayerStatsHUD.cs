using EchoSound.Combat;
using EchoSound.Sound;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Cursor = UnityEngine.Cursor;

namespace EchoSound.UI
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class PlayerStatsHUD : MonoBehaviour
    {
        public HealthComponent health;
        public StaminaComponent stamina;
        public PlayerDecoyThrower decoyThrower;
        public bool showHUD = true;

        [Header("Death Redirect")]
        public bool redirectOnDeath = true;
        public string mainMenuSceneName = "MainMenu";
        [Min(0.2f)] public float deathRedirectDelay = 2f;
        public bool MissionOwnsDefeat { get; set; }

        private VisualElement live, hud, damage, death, decoys, exhausted;
        private Label count;
        private Gauge hp, energy;
        private readonly VisualElement[] trace = new VisualElement[35];
        private readonly float[] history = new float[35];
        private Label soundLevel;
        private ExplorerAvatar suit;
        private VisualElement traceIcon;
        private float intensity, nextSample;
        private int samplesLeft;
        private Color traceColor;
        private PlayerPrompts prompts;
        private float flash, deathTimer;
        private bool dead;
        private int lastCount = -1, lastLimit = -1;
        private VisorHUD visor;
        private float noisePeak;

        /// <summary>The in-helmet instruments, created with the HUD for the local diver.</summary>
        public VisorHUD Visor => visor;

        private void OnEnable()
        {
            RuntimePanelInput.Ensure(gameObject);
            if (health == null) health = GetComponentInParent<HealthComponent>();
            if (stamina == null) stamina = GetComponentInParent<StaminaComponent>();
            if (decoyThrower == null) decoyThrower = GetComponentInParent<PlayerDecoyThrower>();
            if (health != null) health.OnDamageTaken += HandleDamageTaken;

            var root = GetComponent<UIDocument>().rootVisualElement;
            live = root.Q("live");
            hud = root.Q("hud");
            damage = root.Q("damage");
            death = root.Q("death");
            death.Q("returning").EnableInClassList("hidden", !redirectOnDeath);
            death.Q("retry").EnableInClassList("hidden", redirectOnDeath);
            hp = new Gauge(hud, "health", "hp", health != null);
            energy = new Gauge(hud, "stamina", "energy", stamina != null);
            exhausted = hud.Q("exhausted");
            hud.Q("vitals").EnableInClassList("hidden", health == null && stamina == null);
            decoys = hud.Q("decoys");
            count = decoys.Q<Label>("count");
            lastCount = -1;
            decoys.EnableInClassList("hidden", decoyThrower == null);
            if (decoyThrower != null)
            {
                decoys.Q<Label>("throw-key").text = decoyThrower.throwKey.ToString();
                decoys.Q("right-click").EnableInClassList("hidden", !decoyThrower.allowRightClick);
            }
            prompts = new PlayerPrompts(root, gameObject);
            var view = GetComponent<FirstPersonPlayer>() is { view: { } camera } ? camera : GetComponentInChildren<Camera>();
            if (!visor && view) visor = VisorHUD.Create(view, transform);
            if (visor && decoyThrower != null) visor.SetDecoyKeys(decoyThrower.throwKey, decoyThrower.allowRightClick);
            suit = GetComponentInChildren<ExplorerAvatar>();
            var scope = hud.Q("sound-monitor");
            scope.EnableInClassList("hidden", !suit);
            if (suit)
            {
                traceIcon = scope.Q(className: "small-signal");
                soundLevel = scope.Q<Label>("sound-level");
                var rail = scope.Q("sound-history");
                rail.Clear();
                for (int i = 0; i < trace.Length; i++)
                {
                    trace[i] = new VisualElement();
                    rail.Add(trace[i]);
                    history[i] = 0;
                }
                samplesLeft = 1;
                intensity = nextSample = 0;
                SoundBus.OnSoundEmitted += TrackSound;
            }
        }

        private void OnDisable()
        {
            if (health != null) health.OnDamageTaken -= HandleDamageTaken;
            SoundBus.OnSoundEmitted -= TrackSound;
            live?.AddToClassList("hidden");
            death?.AddToClassList("hidden");
            if (visor) visor.Show(false);
        }

        // A short history of outgoing suit noise. Reflections, other crew and decoys
        // must never light up the local diver's instrument.
        private void TrackSound(SoundEvent sound)
        {
            if (!showHUD || sound.IsReflection || !sound.Source || !sound.Source.transform.IsChildOf(transform)) return;
            if (sound.Type is not (SoundType.FootstepWalk or SoundType.FootstepRun or
                SoundType.Jump or SoundType.Land or SoundType.Voice)) return;
            intensity = Mathf.Max(intensity, Mathf.Clamp01(sound.Intensity));
            samplesLeft = history.Length + 12;
        }

        private void RefreshTrace()
        {
            if (!suit || Time.time < nextSample) return;
            nextSample = Time.time + .04f;
            Color tint = suit.EchoColor;
            if (samplesLeft <= 0 && traceColor == tint) return;
            traceColor = tint;
            samplesLeft--;
            for (int i = 1; i < history.Length; i++) history[i - 1] = history[i];
            history[^1] = intensity;
            intensity = Mathf.MoveTowards(intensity, 0, .107f);
            float peak = 0;
            for (int i = 0; i < trace.Length; i++)
            {
                float value = history[i];
                float amplitude = value * (.61f + .39f * Mathf.Abs(Mathf.Cos(i * 2.17f)));
                trace[i].style.height = 2 + 31 * amplitude;
                trace[i].style.backgroundColor = Color.Lerp(new Color(.37f,.48f,.47f), tint, Mathf.Clamp01(value * 3));
                if (i >= trace.Length - 8) peak = Mathf.Max(peak, value);
            }
            noisePeak = peak;
            traceIcon.style.unityBackgroundImageTintColor = tint;
            soundLevel.text = peak > .7f ? "LOUD" : peak > .01f ? "ACTIVE" : "QUIET";
            soundLevel.style.color = peak > .7f ? new Color(1f, .68f, .29f) : Color.Lerp(Color.gray, Color.white, .4f);
        }

        private void HandleDamageTaken(DamageInfo _) => flash = 0.4f;

        private void LateUpdate()
        {
            bool died = !MissionOwnsDefeat && health != null && !health.IsAlive;
            if (visor) visor.Show(showHUD && !died && Time.timeScale > 0f);
            live.EnableInClassList("hidden", died || Time.timeScale <= 0f);
            death.EnableInClassList("hidden", !died);
            if (died)
            {
                if (!dead)
                {
                    dead = true;
                    deathTimer = deathRedirectDelay;
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                if (redirectOnDeath && (deathTimer -= Time.unscaledDeltaTime) <= 0f)
                {
                    Time.timeScale = 1f;
                    SceneManager.LoadScene(mainMenuSceneName);
                }
                return;
            }

            dead = false;
            if (Time.timeScale <= 0f) return;
            hud.EnableInClassList("hidden", !showHUD);
            flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 1.4f);
            damage.style.opacity = showHUD ? flash : 0f;
            prompts.Refresh();
            if (!showHUD) return;

            RefreshTrace();
            if (visor)
            {
                visor.noise = noisePeak;
                visor.damage = health != null ? 1f - health.HealthPercent : 0f;
                visor.stamina = stamina != null ? stamina.StaminaPercent : 1f;
                visor.decoys = decoyThrower != null ? decoyThrower.CurrentDecoys : 0;
                RefreshVoice();
            }
            if (health != null)
                hp.Set(health.CurrentHealth, health.MaxHealth, health.HealthPercent, health.HealthPercent <= .25f);
            if (stamina != null)
            {
                energy.Set(stamina.CurrentStamina, stamina.MaxStamina, stamina.StaminaPercent, stamina.IsExhausted);
                energy.Amount.EnableInClassList("hidden", stamina.IsExhausted);
                exhausted.EnableInClassList("hidden", !stamina.IsExhausted);
            }
            if (decoyThrower != null && (lastCount != decoyThrower.CurrentDecoys || lastLimit != decoyThrower.MaxDecoys))
            {
                lastCount = decoyThrower.CurrentDecoys;
                lastLimit = decoyThrower.MaxDecoys;
                count.text = $"{lastCount} / {lastLimit}";
            }
        }

        private PushToTalkVoice voice;

        private void RefreshVoice()
        {
            if (voice == null) TryGetComponent(out voice);
            bool visible = voice != null && voice.isActiveAndEnabled && voice.showIndicator;
            if (!visible) { visor.SetVoice("", KeyCode.V, false); return; }
            string state = voice.State switch
            {
                PushToTalkVoice.CaptureState.Starting => "Comms: connecting",
                PushToTalkVoice.CaptureState.Listening => "Comms: listening",
                PushToTalkVoice.CaptureState.Speaking => "Comms: on air",
                PushToTalkVoice.CaptureState.Unavailable => "Microphone unavailable",
                _ => "Comms: silent"
            };
            visor.SetVoice(state, voice.talkKey, true);
        }

        private void OnDestroy()
        {
            if (visor) Destroy(visor.gameObject);
        }

        private sealed class Gauge
        {
            public readonly Label Amount;
            private readonly VisualElement row, bar;
            private int previous = -1, limit = -1;

            public Gauge(VisualElement hud, string name, string fill, bool present)
            {
                row = hud.Q(name);
                bar = row.Q(fill);
                Amount = row.Q<Label>(name + "-amount");
                row.EnableInClassList("hidden", !present);
            }

            public void Set(float current, float maximum, float fraction, bool critical)
            {
                row.EnableInClassList("critical", critical);
                bar.style.width = Length.Percent(fraction * 100f);
                int number = Mathf.CeilToInt(current), max = Mathf.CeilToInt(maximum);
                if (previous == number && limit == max) return;
                previous = number;
                limit = max;
                Amount.text = $"{number} / {max}";
            }
        }
    }
}
