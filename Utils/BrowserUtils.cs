using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Playwright;

namespace FreebieClaimer.Utils
{
    public enum BrowserEngineType
    {
        Unknown,
        Chromium,
        Firefox
    }
    internal class BrowserUtils
    {

        private static IPlaywright? _playwright;
        private static readonly ConcurrentDictionary<IBrowserContext, IBrowser> ContextBrowsers = new();
        private static readonly ConditionalWeakTable<IBrowserContext, object> ClosedContexts = new();
        private static readonly object CloseLock = new();

        public static async Task<IBrowserContext> OpenBrowserAsync(
            string browserPath,
            bool headless = false,
            BrowserEngineType browserEngine = BrowserEngineType.Unknown,
            string? userDataDir = null)
        {
            if (string.IsNullOrWhiteSpace(browserPath))
            {
                throw new ArgumentException("Browser path cannot be null or empty", nameof(browserPath));
            }

            if (Environment.OSVersion.Platform == PlatformID.Unix || Environment.OSVersion.Platform == PlatformID.MacOSX)
            {
                try
                {
                    var fileInfo = new FileInfo(browserPath);
                    if (!fileInfo.Exists)
                    {
                        throw new FileNotFoundException($"Browser executable not found at path: {browserPath}");
                    }
                }
                catch (Exception ex)
                {
                    throw new FileNotFoundException($"Error accessing browser executable at {browserPath}: {ex.Message}", ex);
                }
            }

            if (_playwright == null)
            {
                try
                {
                    _playwright = await Playwright.CreateAsync();
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException("Failed to initialize Playwright: " + ex.Message, ex);
                }
            }

            var effectiveEngine = browserEngine == BrowserEngineType.Unknown ? GetEngineType(browserPath) : browserEngine;

            IBrowserType playwrightEngine = effectiveEngine switch
            {
                BrowserEngineType.Firefox => _playwright.Firefox,
                _ => _playwright.Chromium
            };
            string[] launchArgs = effectiveEngine == BrowserEngineType.Chromium
                ? ["--disable-restore-session-state", "--disable-blink-features=AutomationControlled"]
                : [];

            try
            {
                if (!string.IsNullOrWhiteSpace(userDataDir))
                {
                    return await playwrightEngine.LaunchPersistentContextAsync(
                        userDataDir,
                        new BrowserTypeLaunchPersistentContextOptions
                        {
                            Headless = headless,
                            ExecutablePath = browserPath,
                            Args = launchArgs,
                            ViewportSize = new ViewportSize { Width = 1280, Height = 800 }
                        });
                }

                var browser = await playwrightEngine.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    Headless = headless,
                    ExecutablePath = browserPath,
                    Args = launchArgs
                });

                var context = await browser.NewContextAsync(new BrowserNewContextOptions
                {
                    ViewportSize = new ViewportSize { Width = 1280, Height = 800 }
                });
                ContextBrowsers.TryAdd(context, browser);
                return context;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to launch browser '{browserPath}': {ex.Message}", ex);
            }
        }

        public static async Task<IPage> GetCleanPageAsync(IBrowserContext context)
        {
            foreach (var oldPage in context.Pages.ToArray())
            {
                if (!oldPage.IsClosed)
                    await oldPage.CloseAsync();
            }

            var page = await context.NewPageAsync();
            return page;
        }

        public static async Task CloseBrowserAsync(IBrowserContext context)
        {
            lock (CloseLock)
            {
                if (ClosedContexts.TryGetValue(context, out _))
                    return;

                ClosedContexts.Add(context, new object());
            }

            if (!ContextBrowsers.TryRemove(context, out var browser))
            {
                await context.CloseAsync();
                return;
            }

            try
            {
                await context.CloseAsync();
            }
            finally
            {
                await browser.CloseAsync();
            }
        }

        public static BrowserEngineType GetEngineType(string browserPath)
        {
            if (string.IsNullOrWhiteSpace(browserPath))
                return BrowserEngineType.Unknown;

            var lowerPath = browserPath.ToLowerInvariant();
            if (lowerPath.Contains("chrome")
                || lowerPath.Contains("chromium")
                || lowerPath.Contains("brave")
                || lowerPath.Contains("edge")
                || lowerPath.Contains("msedge"))
                return BrowserEngineType.Chromium;

            if (lowerPath.Contains("firefox"))
                return BrowserEngineType.Firefox;

            return BrowserEngineType.Unknown;
        }

        public static string? ResolveExecutablePath(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return null;

            candidate = Environment.ExpandEnvironmentVariables(candidate.Trim().Trim('"'));
            if (candidate == "~")
                candidate = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            else if (candidate.StartsWith("~/", StringComparison.Ordinal))
                candidate = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    candidate[2..]);

            if (Path.IsPathRooted(candidate) || candidate.Contains(Path.DirectorySeparatorChar) || candidate.Contains(Path.AltDirectorySeparatorChar))
                return File.Exists(candidate) ? Path.GetFullPath(candidate) : null;

            string[] extensions = OperatingSystem.IsWindows()
                ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT")
                    .Split(';', StringSplitOptions.RemoveEmptyEntries)
                : [string.Empty];

            foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                         .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (string extension in extensions)
                {
                    string path = Path.Combine(directory, candidate);
                    if (OperatingSystem.IsWindows() && !Path.HasExtension(path))
                        path += extension;

                    if (File.Exists(path))
                        return Path.GetFullPath(path);
                }
            }

            return null;
        }

    }
}