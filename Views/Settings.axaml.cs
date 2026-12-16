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
        BrowserStatusText.Text = "The running Firefox session is not reused; Playwright launches a separate browser profile.";
        AutostartCheckBox.IsChecked = _settings.Autostart;
        StartMinimizedCheckBox.IsChecked = false;
        KeepInTrayWhenClosingCheckBox.IsChecked = _settings.KeepInTrayWhenClosing;
        AutoSearchCheckBox.IsChecked = _settings.AutoSearchOnStartup;
        AutoClaimCheckBox.IsChecked = _settings.AutoClaimEnabled;
        ConfirmUnclaimedGameOpenCheckBox.IsChecked = _settings.ConfirmUnclaimedGameOpen;
        EpicAutoOpenOfferCheckBox.IsChecked = _settings.EpicAutoOpenOffer;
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
        _settings.StartMinimizedToTray = false;
        _settings.KeepInTrayWhenClosing = KeepInTrayWhenClosingCheckBox.IsChecked ?? false;
        _settings.AutoSearchOnStartup = AutoSearchCheckBox.IsChecked ?? false;
        _settings.AutoClaimEnabled = AutoClaimCheckBox.IsChecked ?? false;
        _settings.ConfirmUnclaimedGameOpen = ConfirmUnclaimedGameOpenCheckBox.IsChecked ?? false;
        _settings.EpicAutoOpenOffer = EpicAutoOpenOfferCheckBox.IsChecked ?? false;
        StorageManager.SaveSettings(_settings);
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}