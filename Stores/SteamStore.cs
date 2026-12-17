using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime;
using System.Text;
using System.Text.Json;
using FreebieClaimer.Interfaces;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;
using Microsoft.Playwright;

namespace FreebieClaimer.Stores
{
    /// <summary>Handles game discovery, claiming, and login checks for Steam.</summary>
    internal class SteamStore : IGameStores
    {

        public bool IsLoggedIn { get; private set; }

        public StoreType StoreType { get; } = StoreType.Steam;
        private readonly string loginUrl = "https://store.steampowered.com/login";
        private readonly string apiURL = "https://www.gamerpower.com/api/giveaways?platform=steam&type=game";
        private readonly string _userDataDir;
        private readonly AppSettings _settings;
        public SteamStore(AppSettings settings)
        {
            _settings = settings;
            _userDataDir = Path.Combine(StorageManager.GetAppDataDirectory(), "steam_user_data");
            Directory.CreateDirectory(_userDataDir);

        }


        public async Task<bool> ClaimGameAsync(GameInfo game)
        {
            var context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, _userDataDir);

            var page = await BrowserUtils.GetCleanPageAsync(context);

            try
            {
                await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                var claimButton = await page.QuerySelectorAsync("div.game_area_purchase_game_wrapper:not(.demo_above_purchase) div.btn_addtocart a");

                string? href = claimButton is not null
                    ? await claimButton.GetAttributeAsync("href")
                    : null;

                if (!string.IsNullOrEmpty(href) && href.StartsWith("steam://run/"))
                {
                    Debug.WriteLine($"[STEAM] Game '{game.Name}' is already in the library.");
                    game.IsClaimed = true;
                    return true;
                }

                string? discountText = await page.TextContentAsync(".discount_pct");
                Debug.WriteLine($"[STEAM] Discount Text: {discountText}");

                if (claimButton != null && !string.IsNullOrEmpty(discountText) && discountText.Contains("-100%"))
                {
                    await claimButton.ClickAsync();
                    await Task.Delay(2000);
                    bool success = await page.Locator("div.add_free_content_success_area").IsVisibleAsync();

                    if (success)
                    {
                        Debug.WriteLine($"[STEAM] Game '{game.Name}' successfully claimed!");
                        game.IsClaimed = true;
                        return true;
                    }
                    else
                    {
                        Debug.WriteLine($"[STEAM] Failed to claim game '{game.Name}'.");
                        game.IsClaimed = false;
                        return false;
                    }

                }
                Debug.WriteLine($"[STEAM] Failed to claim game '{game.Name}'.");
                game.IsClaimed = false;
                return false;
            }
            catch(Exception ex) 
            {
                Debug.WriteLine($"[STEAM] Claim error: {ex.Message}");
                game.IsClaimed = false;
                return false;
            }
            finally
            {
                await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        public async Task<List<GameInfo>> FetchFreeGamesAsync()
        {
            List<GameInfo> freeGames = new List<GameInfo>();
            try
            {
                string jsonResponse = await HttpUtils.Client.GetStringAsync(apiURL);
                var candidates = new List<(string Title, string OpenUrl)>();

                using (var jsonDoc = JsonDocument.Parse(jsonResponse))
                {
                    foreach (var item in jsonDoc.RootElement.EnumerateArray())
                    {
                        string title = item.GetProperty("title").GetString() ?? "";
                        string claimUrl = item.GetProperty("open_giveaway_url").GetString() ?? "";

                        if (!string.IsNullOrWhiteSpace(claimUrl))
                        {
                            candidates.Add((title, claimUrl));
                        }
                    }
                }

                using var semaphore = new SemaphoreSlim(4);
                var tasks = candidates.Select(async candidate =>
                {
                    await semaphore.WaitAsync();
                    try
                    {
                        string? steamUrl = await ResolveDirectSteamUrlAsync(candidate.OpenUrl);
                        if (steamUrl != null)
                        {
                            return new GameInfo
                            {
                                Store = StoreType,
                                Name = candidate.Title,
                                Url = steamUrl,
                                IsClaimed = false
                            };
                        }
                        return null;
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                });

                var resolvedGames = await Task.WhenAll(tasks);
                freeGames.AddRange(resolvedGames.Where(g => g != null)!);

                return freeGames;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[STEAM] Fetch error: {ex.Message}");
                throw;
            }
        }

        private static async Task<string?> ResolveDirectSteamUrlAsync(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var currentUri))
                return null;

            const int maxRedirects = 5;
            for (int i = 0; i < maxRedirects; i++)
            {
                if (IsDirectSteamStoreUri(currentUri))
                    return currentUri.AbsoluteUri;

                if (!currentUri.Host.EndsWith("gamerpower.com", StringComparison.OrdinalIgnoreCase))
                    return null;

                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                    using var response = await HttpUtils.NoRedirectClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

                    int statusCode = (int)response.StatusCode;
                    if (statusCode < 300 || statusCode >= 400 || response.Headers.Location == null)
                        return null;

                    var location = response.Headers.Location;
                    currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[STEAM] Redirect check failed for '{currentUri}': {ex.Message}");
                    return null;
                }
            }

            return IsDirectSteamStoreUri(currentUri) ? currentUri.AbsoluteUri : null;
        }

        private static bool IsDirectSteamStoreUri(Uri uri)
        {
            return uri.Host.Equals("store.steampowered.com", StringComparison.OrdinalIgnoreCase) &&
                   (uri.AbsolutePath.StartsWith("/app/", StringComparison.OrdinalIgnoreCase) ||
                    uri.AbsolutePath.StartsWith("/sub/", StringComparison.OrdinalIgnoreCase));
        }

        public async Task<bool> LoginAsync()
        {
            IBrowserContext? context = null;
            try
            {
                context = await BrowserUtils.OpenBrowserAsync(
                    _settings.CustomBrowserPath,
                    headless: false,
                    _settings.BrowserEngine,
                    _userDataDir);
                var page = await BrowserUtils.GetCleanPageAsync(context);
                await page.GotoAsync(loginUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                for (int i = 0; i < 180; i++)
                {
                    var cookies = await context.CookiesAsync();
                    if (cookies.Any(cookie => cookie.Name == "steamLoginSecure" || cookie.Name == "steamDidLoginRefresh"))
                    {
                        IsLoggedIn = true;
                        Debug.WriteLine("[STEAM] User is now logged in");
                        return true;
                    }

                    await Task.Delay(2000);
                }

                Debug.WriteLine("[STEAM] Login timed out before a session cookie was detected.");
                IsLoggedIn = false;
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[STEAM] Login error: {ex.Message}");
                IsLoggedIn = false;
                return false;
            }
            finally
            {
                if (context is not null)
                    await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        public async Task<bool> IsLoggedInAsync()
        {

            var context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, _userDataDir);

            var page = await BrowserUtils.GetCleanPageAsync(context);

            try
            {

                await page.GotoAsync(loginUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                var cookies = await context.CookiesAsync();
                bool hasSessionCookies = cookies.Any(c => c.Name == "steamLoginSecure" || c.Name == "steamDidLoginRefresh");

                if (hasSessionCookies)
                {
                    Debug.WriteLine("[STEAM] User is already logged in");
                    await Task.Delay(1000);
                    IsLoggedIn = true;
                    return true;
                }

                IsLoggedIn = false;
                return false;

            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[STEAM] IsLoggedIn error: {ex.Message}");
                IsLoggedIn = false;
                return false;
            }
            finally
            {
                await BrowserUtils.CloseBrowserAsync(context);
            }
            
        }
    }
}
