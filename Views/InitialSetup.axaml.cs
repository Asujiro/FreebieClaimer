using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;

namespace FreebieClaimer.Views;

public partial class InitialSetup : Window
{
    public string SelectedBrowserPath { get; private set; } = string.Empty;
    public bool EnableSteam => EnableSteamCheckBox.IsChecked ?? false;
    public bool EnableGog => EnableGogCheckBox.IsChecked ?? false;
    public bool EnableLuna => EnableLunaCheckBox.IsChecked ?? false;
    public bool EnableEpic => EnableEpicCheckBox.IsChecked ?? false;
    public bool EnableFab => EnableFabCheckBox.IsChecked ?? false;

    public InitialSetup() : this(new AppSettings())
    {
    }

    public InitialSetup(AppSettings settings)
    {
        InitializeComponent();
        TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
        EnableSteamCheckBox.IsChecked = settings.EnableSteam;
        EnableGogCheckBox.IsChecked = settings.EnableGog;
        EnableLunaCheckBox.IsChecked = settings.EnableLuna;
        EnableEpicCheckBox.IsChecked = settings.EnableEpic;
        EnableFabCheckBox.IsChecked = settings.EnableFab;
        SetupBrowserDetection();
    }

    private void SetupBrowserDetection()
    {
        string detected = FindChromePath();
        if (string.IsNullOrWhiteSpace(detected))
            detected = FindBravePath();
        if (string.IsNullOrWhiteSpace(detected))
            detected = FindFirefoxPath();

        if (!string.IsNullOrWhiteSpace(detected))
        {
            SelectedBrowserPath = detected;
            CustomPathTextBox.Text = detected;
            StatusText.Text = $"Detected browser: {detected}";
        }
    }

    private void BrowserButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;

        string foundPath = button.Name switch
        {
            "ChromeButton" => FindChromePath(),
            "BraveButton" => FindBravePath(),
            "FirefoxButton" => FindFirefoxPath(),
            _ => string.Empty
        };

        if (!string.IsNullOrWhiteSpace(foundPath))
        {
            SelectedBrowserPath = foundPath;
            CustomPathTextBox.Text = foundPath;
            StatusText.Text = $"Selected: {foundPath}";
        }
        else
        {
            StatusText.Text = "Browser not found automatically. Use Browse or enter the executable path manually.";
        }
    }

    private async void BrowseCustomButton_Click(object sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Browser Executable",
            AllowMultiple = false
        });

        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
        {
            SelectedBrowserPath = path;
            CustomPathTextBox.Text = path;
            StatusText.Text = $"Selected: {path}";
        }
    }

    private void OkButton_Click(object sender, RoutedEventArgs e)
    {
        string inputPath = CustomPathTextBox.Text ?? SelectedBrowserPath;
        string? browserPath = BrowserUtils.ResolveExecutablePath(inputPath);
        if (browserPath is not null && BrowserUtils.GetEngineType(browserPath) != BrowserEngineType.Unknown)
        {
            SelectedBrowserPath = browserPath;
            Close();
        }
        else
        {
            StatusText.Text = "Browser not found or unsupported. Select Firefox, Chrome, Chromium, Brave, or Edge.";
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        SelectedBrowserPath = string.Empty;
        Close();
    }

    private static string FindChromePath()
    {
        if (OperatingSystem.IsWindows())
        {
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
            };

            return candidates.FirstOrDefault(File.Exists)
                ?? BrowserUtils.ResolveExecutablePath("chrome.exe")
                ?? string.Empty;
        }

        var unixPaths = new[]
        {
            "/usr/bin/google-chrome",
            "/usr/bin/google-chrome-stable",
            "/usr/bin/chromium",
            "/opt/google/chrome/chrome",
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
        };

        return unixPaths.FirstOrDefault(File.Exists)
            ?? BrowserUtils.ResolveExecutablePath("google-chrome")
            ?? BrowserUtils.ResolveExecutablePath("chromium")
            ?? string.Empty;
    }

    private static string FindBravePath()
    {
        if (OperatingSystem.IsWindows())
        {
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
            };

            return candidates.FirstOrDefault(File.Exists)
                ?? BrowserUtils.ResolveExecutablePath("brave.exe")
                ?? string.Empty;
        }

        var unixPaths = new[]
        {
            "/usr/bin/brave",
            "/usr/bin/brave-browser",
            "/opt/brave.com/brave/brave",
            "/Applications/Brave Browser.app/Contents/MacOS/Brave Browser"
        };

        return unixPaths.FirstOrDefault(File.Exists)
            ?? BrowserUtils.ResolveExecutablePath("brave")
            ?? BrowserUtils.ResolveExecutablePath("brave-browser")
            ?? string.Empty;
    }

    private static string FindFirefoxPath()
    {
        if (OperatingSystem.IsWindows())
        {
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Mozilla Firefox", "firefox.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Mozilla Firefox", "firefox.exe")
            };

            return candidates.FirstOrDefault(File.Exists)
                ?? BrowserUtils.ResolveExecutablePath("firefox.exe")
                ?? string.Empty;
        }

        var unixPaths = new[]
        {
            "/usr/bin/firefox",
            "/opt/firefox/firefox",
            "/Applications/Firefox.app/Contents/MacOS/firefox"
        };

        return unixPaths.FirstOrDefault(File.Exists)
            ?? BrowserUtils.ResolveExecutablePath("firefox")
            ?? string.Empty;
    }
}
