// Copyright (c) Meta Platforms, Inc. and affiliates.
// Use of the material below is subject to the terms of the MIT License
// https://github.com/oculus-samples/Unity-UltimateGloveBall/tree/main/Assets/UltimateGloveBall/LICENSE

using System.Collections.Generic;
using Meta.XR.Samples;
using TMPro;
using UltimateGloveBall.App;
using UnityEngine;
using UnityEngine.UI;

namespace UltimateGloveBall.MainMenu
{
    /// <summary>
    /// Keeps reference of the element for the settings menu.
    /// Handle settings menu actions through unity events.
    /// Set GameSettings through sliders and toggle buttons.
    /// Shows the current version of the application. 
    /// </summary>
    [MetaCodeSample("UltimateGloveBall")]
    public class SettingsMenu : BaseMenuController
    {
        [SerializeField] private Slider m_musicVolumeSlider;
        [SerializeField] private TMP_Text m_musicVolumeValueText;

        [SerializeField] private Toggle m_snapBlackoutToggle;
        [SerializeField] private Toggle m_freeLocomotionToggle;
        [SerializeField] private Toggle m_locomotionVignetteToggle;

        [SerializeField] private TMP_Dropdown m_regionDropDown;

        [SerializeField] private TMP_Text m_versionText;

        private void Awake()
        {
            var audioController = AudioController.Instance;
            m_musicVolumeSlider.value = audioController.MusicVolume;
            m_musicVolumeValueText.text = audioController.MusicVolumePct.ToString("N0") + "%";
            var settings = GameSettings.Instance;
            m_snapBlackoutToggle.isOn = settings.UseBlackoutOnSnap;
            m_freeLocomotionToggle.isOn = !settings.IsFreeLocomotionDisabled;
            m_locomotionVignetteToggle.isOn = settings.UseLocomotionVignette;

            m_musicVolumeSlider.onValueChanged.AddListener(OnMusicSliderChanged);
            m_snapBlackoutToggle.onValueChanged.AddListener(OnSnapBlackoutChanged);
            m_freeLocomotionToggle.onValueChanged.AddListener(OnFreeLocomotionChanged);
            m_locomotionVignetteToggle.onValueChanged.AddListener(OnLocomotionVignetteChanged);

            // Edgegap places each server near its players, so there is no region to pick.
            m_regionDropDown.gameObject.SetActive(false);

            m_versionText.text = $"version: {Application.version}";
        }

        private void OnMusicSliderChanged(float val)
        {
            var audioController = AudioController.Instance;
            audioController.SetMusicVolume(val);
            m_musicVolumeValueText.text = audioController.MusicVolumePct.ToString("N0") + "%";
        }

        private void OnSnapBlackoutChanged(bool val)
        {
            GameSettings.Instance.UseBlackoutOnSnap = val;
        }

        private void OnFreeLocomotionChanged(bool val)
        {
            GameSettings.Instance.IsFreeLocomotionDisabled = !val;
        }

        private void OnLocomotionVignetteChanged(bool val)
        {
            GameSettings.Instance.UseLocomotionVignette = val;
        }
    }
}