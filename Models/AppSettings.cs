using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FreebieClaimer.Utils;

namespace FreebieClaimer.Models
{
   
    public class AppSettings
    {


        public bool IsFirstRun { get; set; } = true;
        public bool Autostart { get; set; } = true;
        public bool StartMinimizedToTray { get; set; } = false;
        public bool KeepInTrayWhenClosing { get; set; } = true;
        public bool AutoSearchOnStartup { get; set; } = true;
        public bool AutoClaimEnabled { get; set; } = true;
        public bool ConfirmUnclaimedGameOpen { get; set; } = true;
        public bool EpicAutoOpenOffer { get; set; }

        public string CustomBrowserPath { get; set; } = string.Empty;
        public bool HasValidBrowserPath => !string.IsNullOrWhiteSpace(CustomBrowserPath) && System.IO.File.Exists(CustomBrowserPath);
        
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public BrowserEngineType BrowserEngine { get; set; } = BrowserEngineType.Unknown;

    }
}
