using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace FreebieClaimer.Utils;

internal static class AutostartManager
{
    private const string AppName = "FreebieClaimer";
    private const string WindowsRunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    public static void SetEnabled(bool enabled)
    {
        if (OperatingSystem.IsWindows())
        {
            SetWindowsAutostart(enabled);
            return;
        }

        if (OperatingSystem.IsLinux())
        {
            SetLinuxAutostart(enabled);
            return;
        }

        throw new PlatformNotSupportedException("Autostart is supported only on Windows and Linux.");
    }

    [SupportedOSPlatform("windows")]
    private static void SetWindowsAutostart(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(WindowsRunKey)
            ?? throw new InvalidOperationException("Could not open the current-user startup registry key.");
        if (enabled)
        {
            key.SetValue(AppName, BuildWindowsCommand());
        }
        else
        {
            key.DeleteValue(AppName, throwOnMissingValue: false);
        }
    }

    private static string BuildWindowsCommand()
    {
        string processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not determine the application executable.");

        if (Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string assemblyPath = Assembly.GetEntryAssembly()?.Location
                ?? throw new InvalidOperationException("Could not determine the application assembly.");
            return $"\"{processPath}\" \"{assemblyPath}\" --autostart";
        }

        return $"\"{processPath}\" --autostart";
    }

    private static void SetLinuxAutostart(bool enabled)
    {
        string? configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(configHome))
        {
            configHome = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config");
        }
        string autostartDirectory = Path.Combine(configHome, "autostart");
        string desktopFilePath = Path.Combine(autostartDirectory, $"{AppName}.desktop");

        if (!enabled)
        {
            if (File.Exists(desktopFilePath))
                File.Delete(desktopFilePath);
            return;
        }

        Directory.CreateDirectory(autostartDirectory);
        string execCommand = BuildLinuxCommand();
        string desktopEntry =
            "[Desktop Entry]\n" +
            "Type=Application\n" +
            $"Name={AppName}\n" +
            $"Exec={execCommand}\n" +
            "Terminal=false\n" +
            "X-GNOME-Autostart-enabled=true\n";

        File.WriteAllText(desktopFilePath, desktopEntry);
    }

    private static string BuildLinuxCommand()
    {
        string? appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
        if (!string.IsNullOrWhiteSpace(appImagePath))
            return $"{QuoteDesktopArgument(appImagePath)} --autostart";

        string processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not determine the application executable.");

        if (Path.GetFileName(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string assemblyPath = Assembly.GetEntryAssembly()?.Location
                ?? throw new InvalidOperationException("Could not determine the application assembly.");
            return $"{QuoteDesktopArgument("dotnet")} {QuoteDesktopArgument(assemblyPath)} --autostart";
        }

        return $"{QuoteDesktopArgument(processPath)} --autostart";
    }

    private static string QuoteDesktopArgument(string argument) =>
        "\"" + argument.Replace("%", "%%", StringComparison.Ordinal)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal)
            .Replace("$", "\\$", StringComparison.Ordinal) + "\"";
}
