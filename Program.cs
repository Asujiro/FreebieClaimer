using Avalonia;

namespace FreebieClaimer;

class Program
{
    // Initialization code. Do not move or remove.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    static void Main(string[] args)
    {
        try
        {
            var app = BuildAvaloniaApp();
            app.StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Application error: {ex.Message}");
            System.Console.WriteLine($"Application error: {ex.Message}");
            throw;
        }
    }
}