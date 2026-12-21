using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using FreebieClaimer.Models;
using FreebieClaimer.Services;
using FreebieClaimer.Utils;

namespace FreebieClaimer.Views;

public partial class MainWindow : Window
{
    private static readonly HttpClient StoreIconClient = new();
    private readonly AppEngine _appEngine;
    private static readonly SemaphoreSlim _actionLock = new SemaphoreSlim(1, 1);
    private TrayIcon? _trayIcon;
    private bool _isExiting;
    private string? _latestReleaseUrl;
    internal bool HasTrayIcon => _trayIcon is not null;
    public ObservableCollection<GameInfo> FreeGames => _appEngine.AllGames;

    public MainWindow() : this(new AppEngine(StorageManager.LoadSettings()))
    {
    }

    internal MainWindow(AppEngine appEngine)
    {
        _appEngine = appEngine;
        InitializeComponent();
        Icon = CreateAppIcon();
        TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
        DataContext = this;
        SetupTrayIcon();

        _appEngine.IsBusyChanged += OnEngineIsBusyChanged;
        _appEngine.StatusChanged += OnEngineStatusChanged;
        _ = LoadStoreIconsAsync();
        if (_appEngine.Settings.CheckForUpdatesOnStartup)
            _ = CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        var update = await UpdateChecker.CheckForUpdateAsync();
        if (update is null)
            return;

        _latestReleaseUrl = update.ReleaseUrl;
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            UpdateBannerText.Text = $"Update available: {update.LatestVersion}";
            UpdateBanner.IsVisible = true;
        });
    }

    private void OpenUpdateUrl_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_latestReleaseUrl))
            TryOpenUrl(_latestReleaseUrl);
    }

    private void DismissUpdateBanner_Click(object sender, RoutedEventArgs e)
    {
        UpdateBanner.IsVisible = false;
    }

    private void OnEngineIsBusyChanged(object? sender, bool isBusy)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            ClaimButton.Content = isBusy ? "Working..." : "Claim All Games";
            ClaimButton.IsEnabled = !isBusy;
            SearchButton.IsEnabled = !isBusy;
            SettingsButton.IsEnabled = !isBusy;
            SteamLoginButton.IsEnabled = !isBusy;
            GogLoginButton.IsEnabled = !isBusy;
            LunaLoginButton.IsEnabled = !isBusy;
            EpicLoginButton.IsEnabled = !isBusy;
            FabLoginButton.IsEnabled = !isBusy;
            WorkProgressBar.IsVisible = isBusy;
        });
    }

    private void OnEngineStatusChanged(object? sender, string status)
    {
        Dispatcher.UIThread.InvokeAsync(() => StatusText.Text = status);
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        if (!await _actionLock.WaitAsync(0)) return;

        try
        {
            SetStatus("Scanning stores...");
            var failedStores = await _appEngine.SyncAllStoresAsync();
            if (failedStores.Count > 0)
            {
                SetStatus($"Found {FreeGames.Count} games. Failed: {string.Join(", ", failedStores)}.");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SCAN ERROR] {ex.Message}");
            SetStatus($"Scan failed: {ex.Message}");
        }
        finally
        {
            _actionLock.Release();
        }
    }

    private async void ClaimAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (!await _actionLock.WaitAsync(0)) return;

        try
        {
            var gamesToClaim = _appEngine.AllGames.Where(g => !g.IsClaimed).ToList();
            if (gamesToClaim.Count == 0)
            {
                SetStatus("No unclaimed games to process.");
                return;
            }

            await _appEngine.ClaimAllAvailableGamesAsync(gamesToClaim, ConfirmEpicClaimAsync);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[CLAIM ERROR] {ex.Message}");
            SetStatus($"Claim failed: {ex.Message}");
        }
        finally
        {
            _actionLock.Release();
        }
    }

    private async void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        if (!await _actionLock.WaitAsync(0)) return;

        try
        {
            var clickedButton = sender as Button;
            if (clickedButton == null) return;

            StoreType? selectedStoreType = clickedButton.Name switch
            {
                "SteamLoginButton" => StoreType.Steam,
                "GogLoginButton" => StoreType.Gog,
                "LunaLoginButton" => StoreType.Luna,
                "EpicLoginButton" => StoreType.EpicGames,
                "FabLoginButton" => StoreType.Fab,
                _ => null
            };

            if (selectedStoreType == null)
            {
                Debug.WriteLine("No Button match");
                return;
            }

            await _appEngine.LoginToStoreAsync(selectedStoreType.Value);
            UpdateLoginButtonColors();
        }
        finally
        {
            _actionLock.Release();
        }
    }

    private void OptionsButton_Click(object sender, RoutedEventArgs e)
    {
        Settings settingsWindow = new Settings(_appEngine.Settings);
        settingsWindow.Show();
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        _isExiting = true;
        Close();
    }

    private void SetupTrayIcon()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            return;

        try
        {
            var trayIcon = new TrayIcon
            {
                Icon = CreateAppIcon(),
                ToolTipText = "Freebie Claimer",
                IsVisible = true,
                Menu = new NativeMenu()
            };

            var openItem = new NativeMenuItem("Open");
            openItem.Click += (_, _) => ShowMainWindow();

            var quitItem = new NativeMenuItem("Quit");
            quitItem.Click += (_, _) =>
            {
                _isExiting = true;
                Close();
            };

            trayIcon.Menu.Items.Add(openItem);
            trayIcon.Menu.Items.Add(quitItem);
            trayIcon.Clicked += (_, _) => ShowMainWindow();

            TrayIcon.SetIcons(Avalonia.Application.Current!, new TrayIcons { trayIcon });
            _trayIcon = trayIcon;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TRAY ICON ERROR] {ex}");
            SetStatus($"Could not create tray icon: {ex.Message}");
        }
    }

    private static WindowIcon CreateAppIcon()
    {
        using var stream = AssetLoader.Open(
            new Uri("avares://FreebieClaimer/Assets/app_icon.ico"));
        return new WindowIcon(stream);
    }

    private void ShowMainWindow()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_isExiting
            && e.CloseReason == WindowCloseReason.WindowClosing
            && _appEngine.Settings.KeepInTrayWhenClosing
            && _trayIcon is not null)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private async void OpenGameUrl_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameInfo game })
            return;

        if (game.IsClaimed || !_appEngine.Settings.ConfirmUnclaimedGameOpen)
        {
            TryOpenGameUrl(game);
            return;
        }

        if (!await _actionLock.WaitAsync(0))
            return;

        try
        {
            if (!TryOpenGameUrl(game))
                return;

            if (await ShowEpicDialogAsync(
                    "Confirm Claim",
                    $"Did you claim \"{game.Name}\" on {game.StoreName} in your browser?",
                    "Yes, claimed",
                    "Not yet",
                    "The offer page was opened in your default browser."))
            {
                game.IsClaimed = true;
                await StorageManager.SaveGamesAsync(_appEngine.AllGames.ToList());
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[EPIC CLAIM CONFIRM ERROR] {ex}");
            SetStatus($"Could not save claim status: {ex.Message}");
        }
        finally
        {
            _actionLock.Release();
        }
    }

    private bool TryOpenGameUrl(GameInfo game)
    {
        return TryOpenUrl(game.Url);
    }

    private bool TryOpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            SetStatus("This URL is invalid.");
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[OPEN URL ERROR] {ex}");
            SetStatus($"Could not open offer: {ex.Message}");
            return false;
        }
    }

    internal async Task<bool> ConfirmEpicClaimAsync(GameInfo game)
    {
        if (!IsVisible)
            Show();

        WindowState = WindowState.Normal;
        Activate();

        if (!TryOpenGameUrl(game))
            return false;

        return await ShowEpicDialogAsync(
            $"Confirm {game.StoreName} Claim",
            $"Did you claim \"{game.Name}\" in your browser?",
            "Yes, claimed",
            "Not yet",
            "The offer page was opened in your default browser.");
    }

    private async Task<bool> ShowEpicDialogAsync(
        string title,
        string message,
        string confirmText = "Continue",
        string cancelText = "Cancel",
        string detail = "",
        string? openUrl = null)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 500,
            Height = 205,
            MinWidth = 500,
            MinHeight = 205,
            MaxWidth = 500,
            MaxHeight = 205,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Topmost = true,
            Background = new SolidColorBrush(Color.Parse("#FF0C0D10")),
            Foreground = new SolidColorBrush(Color.Parse("#FFE7ECF5"))
        };

        dialog.Opened += (_, _) => dialog.Activate();

        var claimedButton = new Button
        {
            Content = confirmText,
            MinWidth = 120,
            Height = 36,
            Background = new SolidColorBrush(Color.Parse("#FF1769D2")),
            BorderBrush = new SolidColorBrush(Color.Parse("#FF287CE4"))
        };
        claimedButton.Click += (_, _) => dialog.Close(true);

        var notClaimedButton = new Button
        {
            Content = cancelText,
            MinWidth = 100,
            Height = 36
        };
        notClaimedButton.Click += (_, _) => dialog.Close(false);

        var buttonPanel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 10,
            Children = { notClaimedButton, claimedButton }
        };

        if (openUrl is not null)
        {
            var openOfferButton = new Button
            {
                Content = "Open offer",
                MinWidth = 100,
                Height = 36
            };
            openOfferButton.Click += (_, _) => TryOpenUrl(openUrl);
            buttonPanel.Children.Insert(0, openOfferButton);
        }

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(22),
            Spacing = 14,
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    FontSize = 15,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = detail,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.Parse("#FF89909E")),
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                buttonPanel
            }
        };

        return await dialog.ShowDialog<bool>(this);
    }

    public void UpdateLoginButtonColors()
    {
        foreach (var store in _appEngine.Stores)
        {
            var targetButton = store.StoreType switch
            {
                StoreType.EpicGames => EpicLoginButton,
                StoreType.Steam => SteamLoginButton,
                StoreType.Gog => GogLoginButton,
                StoreType.Luna => LunaLoginButton,
                StoreType.Fab => FabLoginButton,
                _ => null
            };

            if (targetButton != null)
            {
                var stateText = store.StoreType switch
                {
                    StoreType.Steam => SteamLoginState,
                    StoreType.Gog => GogLoginState,
                    StoreType.Luna => LunaLoginState,
                    StoreType.EpicGames => EpicLoginState,
                    StoreType.Fab => FabLoginState,
                    _ => null
                };

                if (stateText is not null)
                {
                    stateText.Text = store.IsLoggedIn ? "Online" : "Offline";
                    stateText.Foreground = new SolidColorBrush(
                        store.IsLoggedIn ? Color.Parse("#FF76D39B") : Color.Parse("#FFE58C8C"));
                }

                targetButton.Background = new SolidColorBrush(
                    store.IsLoggedIn
                        ? Color.Parse("#FF17251F")
                        : Color.Parse("#FF17191F"));
                targetButton.BorderBrush = new SolidColorBrush(
                    store.IsLoggedIn
                        ? Color.Parse("#FF28543B")
                        : Color.Parse("#FF2A2D35"));
            }
        }
    }

    private Task LoadStoreIconsAsync()
    {
        return Task.WhenAll(
            LoadStoreIconAsync(SteamStoreIcon, SteamIconFallback,
                "https://store.steampowered.com/favicon.ico",
                "https://www.google.com/s2/favicons?domain=store.steampowered.com&sz=64"),
            LoadStoreIconAsync(GogStoreIcon, GogIconFallback,
                "https://www.gog.com/favicon.ico",
                "https://www.google.com/s2/favicons?domain=gog.com&sz=64"),
            LoadStoreIconAsync(LunaStoreIcon, LunaIconFallback,
                "https://luna.amazon.com/favicon.ico",
                "https://www.google.com/s2/favicons?domain=luna.amazon.com&sz=64"),
            LoadStoreIconAsync(EpicStoreIcon, EpicIconFallback,
                "https://www.google.com/s2/favicons?domain=store.epicgames.com&sz=64",
                "https://store.epicgames.com/favicon.ico"),
            LoadStoreIconAsync(FabStoreIcon, FabIconFallback,
                "https://www.google.com/s2/favicons?domain=fab.com&sz=64",
                "https://www.fab.com/favicon.ico"));
    }

    private static async Task LoadStoreIconAsync(Image image, TextBlock fallback, params string[] iconUrls)
    {
        foreach (string iconUrl in iconUrls)
        {
            try
            {
                byte[] data = await StoreIconClient.GetByteArrayAsync(iconUrl);
                using var stream = new MemoryStream(data);
                var bitmap = new Bitmap(stream);

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    image.Source = bitmap;
                    image.IsVisible = true;
                    fallback.IsVisible = false;
                });
                return;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Could not load store icon from {iconUrl}: {ex.Message}");
            }
        }
    }

    public void SetStatus(string message)
    {
        Dispatcher.UIThread.InvokeAsync(() => StatusText.Text = message);
    }

    protected override void OnClosed(EventArgs e)
    {
        _trayIcon?.Dispose();
        base.OnClosed(e);
    }
}