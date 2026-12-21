using System;
using System.Linq;
using Avalonia.Platform.Storage;
using Avalonia.Controls;
using Avalonia.Interactivity;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;

namespace FreebieClaimer.Views;

public partial class Settings : Window
{
    private readonly AppSettings _settings;

    public Settings() : this(new AppSettings())
    {
    }

    public Settings(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        LoadSettings();
    }

    private void LoadSettings()
    {
        BrowserPathTextBox.Text = _settings.CustomBrowserPath;
        BrowserStatusText.Text = "Freebie Claimer uses isolated browser profiles and does not touch your personal browser session.";
        AutostartCheckBox.IsChecked = _settings.Autostart;
        KeepInTrayWhenClosingCheckBox.IsChecked = _settings.KeepInTrayWhenClosing;
        AutoSearchCheckBox.IsChecked = _settings.AutoSearchOnStartup;
        AutoClaimCheckBox.IsChecked = _settings.AutoClaimEnabled;
        ConfirmUnclaimedGameOpenCheckBox.IsChecked = _settings.ConfirmUnclaimedGameOpen;
        CheckForUpdatesCheckBox.IsChecked = _settings.CheckForUpdatesOnStartup;
        EpicClaimModeComboBox.SelectedIndex = (int)_settings.EpicClaimMode;
        FabClaimModeComboBox.SelectedIndex = (int)_settings.FabClaimMode;
        EnableSteamCheckBox.IsChecked = _settings.EnableSteam;
        EnableGogCheckBox.IsChecked = _settings.EnableGog;
        EnableLunaCheckBox.IsChecked = _settings.EnableLuna;
        EnableEpicCheckBox.IsChecked = _settings.EnableEpic;
        EnableFabCheckBox.IsChecked = _settings.EnableFab;
    }

    private void BrowserButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;

        string foundPath = button.Name switch
        {
            "ChromeButton" => BrowserUtils.FindChromePath(),
            "BraveButton" => BrowserUtils.FindBravePath(),
            "FirefoxButton" => BrowserUtils.FindFirefoxPath(),
            _ => string.Empty
        };

        if (!string.IsNullOrWhiteSpace(foundPath))
        {
            BrowserPathTextBox.Text = foundPath;
            BrowserStatusText.Text = $"Selected: {foundPath}";
        }
        else
        {
            BrowserStatusText.Text = "Browser not found automatically. Use Browse or enter the executable path manually.";
        }
    }

    private async void BrowseBrowserPathButton_Click(object sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select browser executable",
            AllowMultiple = false
        });

        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            BrowserPathTextBox.Text = path;
            BrowserStatusText.Text = $"Selected: {path}";
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        string? browserPath = BrowserUtils.ResolveExecutablePath(BrowserPathTextBox.Text ?? string.Empty);
        if (browserPath is null)
        {
            BrowserStatusText.Text = "Browser executable not found. Enter a full path or a command available on PATH.";
            return;
        }

        BrowserEngineType browserEngine = BrowserUtils.GetEngineType(browserPath);
        if (browserEngine == BrowserEngineType.Unknown)
        {
            BrowserStatusText.Text = "Only Firefox, Chrome, Chromium, and compatible Chromium browsers are supported.";
            return;
        }

        bool autostartEnabled = AutostartCheckBox.IsChecked ?? false;
        try
        {
            AutostartManager.SetEnabled(autostartEnabled);
        }
        catch (Exception ex)
        {
            AutostartStatusText.Text = $"Could not update autostart: {ex.Message}";
            return;
        }

        _settings.CustomBrowserPath = browserPath;
        _settings.BrowserEngine = browserEngine;
        _settings.Autostart = autostartEnabled;
        _settings.KeepInTrayWhenClosing = KeepInTrayWhenClosingCheckBox.IsChecked ?? false;
        _settings.AutoSearchOnStartup = AutoSearchCheckBox.IsChecked ?? false;
        _settings.AutoClaimEnabled = AutoClaimCheckBox.IsChecked ?? false;
        _settings.ConfirmUnclaimedGameOpen = ConfirmUnclaimedGameOpenCheckBox.IsChecked ?? false;
        _settings.CheckForUpdatesOnStartup = CheckForUpdatesCheckBox.IsChecked ?? false;
        _settings.EpicClaimMode = EpicClaimModeComboBox.SelectedIndex is >= 0 and <= 2
            ? (StoreClaimMode)EpicClaimModeComboBox.SelectedIndex
            : StoreClaimMode.Auto;
        _settings.FabClaimMode = FabClaimModeComboBox.SelectedIndex is >= 0 and <= 2
            ? (StoreClaimMode)FabClaimModeComboBox.SelectedIndex
            : StoreClaimMode.Auto;
        _settings.EnableSteam = EnableSteamCheckBox.IsChecked ?? false;
        _settings.EnableGog = EnableGogCheckBox.IsChecked ?? false;
        _settings.EnableLuna = EnableLunaCheckBox.IsChecked ?? false;
        _settings.EnableEpic = EnableEpicCheckBox.IsChecked ?? false;
        _settings.EnableFab = EnableFabCheckBox.IsChecked ?? false;
        StorageManager.SaveSettings(_settings);
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}