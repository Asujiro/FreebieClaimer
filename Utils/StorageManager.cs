using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using FreebieClaimer.Models;

namespace FreebieClaimer.Utils
{
    internal static class StorageManager
    {
        private static readonly string FolderPath = GetAppDataDirectory();
        private static readonly string GamesFilePath = Path.Combine(FolderPath, "games.json");
        private static readonly string SettingsFilePath = Path.Combine(FolderPath, "settings.json");
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        internal static string GetAppDataDirectory()
        {
            if (OperatingSystem.IsLinux())
            {
                string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                if (string.IsNullOrWhiteSpace(dataHome))
                {
                    dataHome = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".local",
                        "share");
                }

                return Path.Combine(dataHome, "FreebieClaimer");
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FreebieClaimer");
        }

        public static async Task SaveGamesAsync(List<GameInfo> games)
        {
            Directory.CreateDirectory(FolderPath);
            var json = JsonSerializer.Serialize(games, JsonOptions);
            var tempFilePath = $"{GamesFilePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllTextAsync(tempFilePath, json);
                File.Move(tempFilePath, GamesFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempFilePath))
                    File.Delete(tempFilePath);
            }
        }

        public static async Task<List<GameInfo>> LoadGamesAsync()
        {
            if (!File.Exists(GamesFilePath))
            {
                return new List<GameInfo>();
            }

            var json = await File.ReadAllTextAsync(GamesFilePath);
            return JsonSerializer.Deserialize<List<GameInfo>>(json, JsonOptions) ?? new List<GameInfo>();
        }


        public static AppSettings LoadSettings()
        {
            if (!File.Exists(SettingsFilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(SettingsFilePath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }

        public static void SaveSettings(AppSettings settings)
        {
            Directory.CreateDirectory(FolderPath);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }


        public static Task SaveSettingsAsync(AppSettings settings)
    => Task.Run(() => SaveSettings(settings));

    }
}