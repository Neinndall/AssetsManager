using Microsoft.Extensions.DependencyInjection;
using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Shared;
using AssetsManager.Views.Settings;

namespace AssetsManager.Views
{
    public class SettingsChangedEventArgs : EventArgs
    {
        public bool WasResetToDefaults { get; set; }
    }

    public partial class SettingsWindow : Window
    {
        private readonly AppSettings _appSettings;
        private readonly CustomMessageBoxService _customMessageBoxService;
        private readonly GeneralSettingsView _generalSettingsView;
        private readonly DefaultPathsSettingsView _defaultPathsSettingsView;
        private readonly AdvancedSettingsView _advancedSettingsView;
        private readonly SettingsModel _settingsModel;
        private readonly Button[] _navButtons;

        public event EventHandler<SettingsChangedEventArgs> SettingsChanged;

        public SettingsWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public SettingsWindow(
            AppSettings appSettings,
            GeneralSettingsView generalSettingsView,
            DefaultPathsSettingsView defaultPathsSettingsView,
            AdvancedSettingsView advancedSettingsView,
            CustomMessageBoxService customMessageBoxService)
        {
            InitializeComponent();

            _appSettings = appSettings;
            _customMessageBoxService = customMessageBoxService;
            _settingsModel = new SettingsModel { Settings = _appSettings };

            _generalSettingsView = generalSettingsView;
            _defaultPathsSettingsView = defaultPathsSettingsView;
            _advancedSettingsView = advancedSettingsView;

            _generalSettingsView.DataContext = _settingsModel;
            _defaultPathsSettingsView.DataContext = _settingsModel;
            _advancedSettingsView.DataContext = _settingsModel;

            _navButtons = new[] { NavGeneralButton, NavPathsButton, NavAdvancedButton };
            SelectTab(NavGeneralButton, _generalSettingsView);
        }

        private void SelectTab(Button activeButton, UserControl view)
        {
            foreach (var btn in _navButtons)
            {
                if (btn == activeButton)
                {
                    if (!btn.Classes.Contains("active")) btn.Classes.Add("active");
                }
                else
                {
                    btn.Classes.Remove("active");
                }
            }

            SettingsContentArea.Content = view;
            SettingsScrollViewer?.ScrollToHome();
        }

        private void NavGeneral_Click(object sender, RoutedEventArgs e) => SelectTab(NavGeneralButton, _generalSettingsView);
        private void NavPaths_Click(object sender, RoutedEventArgs e) => SelectTab(NavPathsButton, _defaultPathsSettingsView);
        private void NavAdvanced_Click(object sender, RoutedEventArgs e) => SelectTab(NavAdvancedButton, _advancedSettingsView);
        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private async void BtnResetDefaults_Click(object sender, RoutedEventArgs e)
        {
            bool? result = await _customMessageBoxService.ShowYesNoAsync(
                "Confirm Reset",
                "Are you sure you want to reset all settings to default values?",
                this);

            if (result == true)
            {
                _appSettings.ResetToDefaults();
                _appSettings.Save();
                _settingsModel.Settings = _appSettings;
                SettingsChanged?.Invoke(this, new SettingsChangedEventArgs { WasResetToDefaults = true });
                await _customMessageBoxService.ShowInfoAsync("Settings Reset", "Settings have been reset to default values.", this);
            }
        }

        private async void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            _appSettings.Save();
            SettingsChanged?.Invoke(this, new SettingsChangedEventArgs { WasResetToDefaults = false });
            await _customMessageBoxService.ShowSuccessAsync("Settings Saved", "Settings have been saved successfully.", this);
        }
    }
}
