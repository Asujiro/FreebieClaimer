using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FreebieClaimer.Utils;

namespace FreebieClaimer.Models
{
    public enum StoreClaimMode
    {
        Auto,
        OpenInBrowser,
        ScanOnly
    }

    public class AppSettings
    {
        public bool IsFirstRun { get; set; } = true;
        public bool Autostart { get; set; } = true;
        public bool KeepInTrayWhenClosing { get; set; } = true;
        public bool AutoSearchOnStartup { get; set; } = true;
        public bool AutoClaimEnabled { get; set; } = true;
        public bool ConfirmUnclaimedGameOpen { get; set; } = true;
        public bool CheckForUpdatesOnStartup { get; set; } = true;

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public StoreClaimMode EpicClaimMode { get; set; } = StoreClaimMode.Auto;

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public StoreClaimMode FabClaimMode { get; set; } = StoreClaimMode.Auto;

        public bool EnableSteam { get; set; } = true;
        public bool EnableGog { get; set; } = true;
        public bool EnableLuna { get; set; } = true;
        public bool EnableEpic { get; set; } = true;
        public bool EnableFab { get; set; } = false;

        public bool IsStoreEnabled(StoreType storeType) => storeType switch
        {
            StoreType.Steam => EnableSteam,
            StoreType.Gog => EnableGog,
            StoreType.Luna => EnableLuna,
            StoreType.EpicGames => EnableEpic,
            StoreType.Fab => EnableFab,
            _ => true
        };

        public string CustomBrowserPath { get; set; } = string.Empty;
        public bool HasValidBrowserPath => !string.IsNullOrWhiteSpace(CustomBrowserPath) && System.IO.File.Exists(CustomBrowserPath);
        
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public BrowserEngineType BrowserEngine { get; set; } = BrowserEngineType.Unknown;

    }
}
