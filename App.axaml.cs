using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using FreebieClaimer.Models;
using FreebieClaimer.Services;
using FreebieClaimer.Utils;
using FreebieClaimer.Views;

namespace FreebieClaimer;

public partial class App : Application
{
    internal AppEngine Engine { get; set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            AppSettings loadedSettings = StorageManager.LoadSettings();
            Engine = new AppEngine(loadedSettings);

            var mainWindow = new MainWindow(Engine);
            desktop.MainWindow = mainWindow;

            base.OnFrameworkInitializationCompleted();
            InitializeDesktopAsync(desktop, mainWindow);
            return;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async void InitializeDesktopAsync(
        IClassicDesktopStyleApplicationLifetime desktop,
        MainWindow mainWindow)
    {
        try
        {
            bool needsBrowserSelection = Engine.Settings.IsFirstRun
                || !Engine.Settings.HasValidBrowserPath
                || Engine.Settings.BrowserEngine == BrowserEngineType.Unknown;

            if (needsBrowserSelection)
            {
                mainWindow.WindowState = WindowState.Normal;
                mainWindow.Show();

                var pickBrowser = new PickBrowser();
                await pickBrowser.ShowDialog(mainWindow);

                if (string.IsNullOrWhiteSpace(pickBrowser.SelectedBrowserPath))
                {
                    desktop.Shutdown();
                    return;
                }

                Engine.Settings.CustomBrowserPath = pickBrowser.SelectedBrowserPath;
                Engine.Settings.BrowserEngine = BrowserUtils.GetEngineType(pickBrowser.SelectedBrowserPath);
                Engine.Settings.IsFirstRun = false;
                StorageManager.SaveSettings(Engine.Settings);
            }
            else
            {
                mainWindow.Show();
            }

            await Engine.InitializeAsync(mainWindow.ConfirmEpicClaimAsync);
            mainWindow.UpdateLoginButtonColors();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Application startup failed: {ex}");
            Console.Error.WriteLine($"Application startup failed: {ex}");
            mainWindow.SetStatus($"Startup failed: {ex.Message}");
        }
    }
}