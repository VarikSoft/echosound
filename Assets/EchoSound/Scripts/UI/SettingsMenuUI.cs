using System;
using System.Collections.Generic;
using EchoSound.Sound;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoSound.UI
{
    /// <summary>Bind the shared Settings template once. Flush preferences when the sheet closes.</summary>
    internal sealed class SettingsMenuUI
    {
        private const string SensitivityKey = "EchoSound_MouseSensitivity";
        private readonly VisualElement root;
        private readonly Slider master, effects, voice, ambience, sensitivity;
        private readonly AudioManager audio;
        private readonly DropdownField microphone;
        private const string DefaultMicrophone = "System default";
        private Action refresh;

        public SettingsMenuUI(VisualElement root, Action back, Action<float> lookSpeed = null)
        {
            this.root = root;
            audio = AudioManager.Instance;
            master = Bind("master", () => audio.MasterVolume, audio.SetMasterVolume);
            effects = Bind("effects", () => audio.SFXVolume, audio.SetSFXVolume);
            voice = Bind("voice", () => audio.VoiceVolume, audio.SetVoiceVolume);
            ambience = Bind("ambience", () => audio.AmbienceVolume, audio.SetAmbienceVolume);
            sensitivity = Bind("sensitivity", () => PlayerPrefs.GetFloat(SensitivityKey, 2f), value =>
            {
                PlayerPrefs.SetFloat(SensitivityKey, value);
                lookSpeed?.Invoke(value);
            });
            microphone = root.Q<DropdownField>("microphone");
            microphone.RegisterValueChangedCallback(change =>
                PlayerPrefs.SetString(PushToTalkVoice.MicrophonePreference,
                    change.newValue == DefaultMicrophone ? "" : change.newValue));
            refresh += RefreshMicrophones;
            root.Q<Button>("back").clicked += back;
            root.Q<Button>("defaults").clicked += () =>
            {
                master.value = effects.value = voice.value = ambience.value = 1f;
                sensitivity.value = 2f;
                microphone.value = DefaultMicrophone;
                PlayerPrefs.SetString(PushToTalkVoice.MicrophonePreference, "");
            };
        }

        private void RefreshMicrophones()
        {
            var choices = new List<string> { DefaultMicrophone };
            foreach (string device in Microphone.devices)
                if (!choices.Contains(device)) choices.Add(device);
            string saved = PlayerPrefs.GetString(PushToTalkVoice.MicrophonePreference, "");
            microphone.choices = choices;
            if (!string.IsNullOrEmpty(saved) && !choices.Contains(saved))
            {
                PlayerPrefs.SetString(PushToTalkVoice.MicrophonePreference, "");
                saved = "";
            }
            microphone.SetValueWithoutNotify(string.IsNullOrEmpty(saved) ? DefaultMicrophone : saved);
        }

        private Slider Bind(string name, Func<float> read, Action<float> apply)
        {
            var slider = root.Q<Slider>(name);
            var label = root.Q<Label>(name + "-value");
            bool percent = name != "sensitivity";
            void Readout(float value) => label.text = percent ? $"{Mathf.RoundToInt(value * 100f)}%" : value.ToString("F1");
            slider.RegisterValueChangedCallback(change =>
            {
                float steps = percent ? 100f : 10f;
                float value = Mathf.Round(change.newValue * steps) / steps;
                slider.SetValueWithoutNotify(value);
                Readout(value);
                apply(value);
            });
            refresh += () =>
            {
                slider.SetValueWithoutNotify(read());
                Readout(slider.value);
            };
            return slider;
        }

        public void Open()
        {
            refresh();
            root.RemoveFromClassList("hidden");
            master.Focus();
        }
    }
}
