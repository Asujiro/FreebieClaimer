
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using FreebieClaimer.Interfaces;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;
using Microsoft.Playwright;


namespace FreebieClaimer.Stores
{
    /// <summary>Handles game discovery, claiming, and login checks for Amazon Luna offers.</summary>
    internal class Luna : IGameStores
    {

        private readonly GogStore _gogStore;
        private readonly AppSettings _settings;
        public bool IsLoggedIn { get; private set; }
        private readonly string apiURL = "https://api.asujiro.com/luna/games"; 
        public StoreType StoreType => StoreType.Luna;
        private readonly string _userDataDir;
        private string _domainEnding;
        private readonly string _claimBtnLocator = "button[data-a-target=\"buy-box_call-to-action\"]";
        public Luna(AppSettings settings, GogStore gogStore)
        {
            _gogStore = gogStore;
            _settings = settings;
            _userDataDir = Path.Combine(StorageManager.GetAppDataDirectory(), "twitch_user_data");
            Directory.CreateDirectory(_userDataDir);

            _domainEnding = "com";
        }

        public async Task<List<GameInfo>> FetchFreeGamesAsync()
        {
            List<GameInfo> freeGames = new List<GameInfo>();
            var candidates = new List<(string Title, string url, string SubStore)>();

            try
            {
                
                string jsonResponse = await HttpUtils.Client.GetStringAsync(apiURL);



                using (var jsonDoc = JsonDocument.Parse(jsonResponse))
                {
                    var root = jsonDoc.RootElement;

                    foreach (var game in root.EnumerateArray())
                    {
                        string title = game.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
                        string openUrl = game.TryGetProperty("url", out var urlElement) ? urlElement.GetString() ?? string.Empty : string.Empty;
                        string subStore = game.TryGetProperty("store", out var storeElement) ? storeElement.GetString() ?? "Other" : "Other";

                        candidates.Add((title, openUrl, subStore));
                    }
                }
                


                foreach (var candidate in candidates)
                {

                    string localizedGameUrl = NormalizeUrlToTld(candidate.url, _domainEnding);

                    freeGames.Add(new GameInfo
                    {
                        Store = StoreType,
                        Name = candidate.Title,
                        Url = localizedGameUrl,
                        IsClaimed = false,
                        SubStore = ParseSubStore(candidate.SubStore)
                    });
                }

                return freeGames;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Luna] Error fetching games: {ex}");
                throw;
            }
            finally
            {
                Debug.WriteLine($"[Luna] Fetched {freeGames.Count} free games.");
            }
        }

        public SubStoreType ParseSubStore(string subStore)
        {
            return subStore.ToLower() switch
            {
                "luna" => SubStoreType.Luna,
                "ubisoft" => SubStoreType.Ubisoft,
                "gog" => SubStoreType.Gog,
                "ea" => SubStoreType.Ea,
                "epic" => SubStoreType.Epic,
                _ => SubStoreType.Other
            };
        }
        public async Task<bool> ClaimGameAsync(GameInfo game)
        {
            var context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, _userDataDir);
            var page = await BrowserUtils.GetCleanPageAsync(context);

            try
            {

                await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });


                if (await VerifyClaimAsync(page, game, doReload: false))
                {
                    return true;
                }

                var claimBtn = page.Locator(_claimBtnLocator);
                
                switch (game.SubStore)
                {
                    case SubStoreType.Epic:
                        await claimBtn.ScrollIntoViewIfNeededAsync();
                        await claimBtn.ClickAsync(new() { Timeout = 5000 });
                        await page.WaitForTimeoutAsync(3000);
                        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

                        return await VerifyClaimAsync(page, game, doReload: true);

                    case SubStoreType.Gog:
                        

                        if (!_gogStore.IsLoggedIn)
                        {
                            Debug.WriteLine("[Luna] Not Logged in to gog cant claim the Game");
                            game.IsClaimed = false;
                            return false;
                        }
                        await claimBtn.ScrollIntoViewIfNeededAsync();
                        await claimBtn.ClickAsync(new() { Timeout = 5000 });
                        await page.WaitForTimeoutAsync(3000);
                        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

                        var claimLink = page.Locator("a[data-a-target='claim-code']");
                        await claimLink.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
                        string? redirectUrl = await claimLink.GetAttributeAsync("href");

                        
                        await BrowserUtils.CloseBrowserAsync(context);

                        return await ClaimGogAsync(redirectUrl, game);

                    case SubStoreType.Luna:
                        await claimBtn.ScrollIntoViewIfNeededAsync();
                        await claimBtn.ClickAsync(new() { Timeout = 5000 });
                        await page.WaitForTimeoutAsync(3000);
                        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
                        return await VerifyClaimAsync(page, game, doReload: true);

                    default:
                        Debug.WriteLine($"[Luna] SubStore '{game.SubStore}' is not supported for auto-claiming.");
                        game.IsClaimed = false;
                        return false;
                }
            }catch(Exception ex)
            {
                Console.WriteLine($"[Luna] Claim error for '{game.Name}': {ex.Message}");
                Debug.WriteLine($"[LUNA] Claim error: {ex.Message}");
                game.IsClaimed = false;
                return false;
            }
            finally
            {
                await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        private async Task<bool> VerifyClaimAsync(IPage page, GameInfo game, bool doReload = true)
        {
            if (doReload)
            {
                Debug.WriteLine($"[Luna] Reloading page to verify claim for '{game.Name}'...");
                await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            }

            var claimBtn = page.Locator(_claimBtnLocator);
            await claimBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });

            if (await claimBtn.IsDisabledAsync())
            {
                Debug.WriteLine($"[Luna] '{game.Name}' is in library / claimed.");
                game.IsClaimed = true;
                return true;
            }

            game.IsClaimed = false;
            return false;
        }

        private async Task<bool> ClaimGogAsync(string? redirectUrl, GameInfo game)
        {

            if (string.IsNullOrEmpty(redirectUrl))
            {
                Debug.WriteLine("[Luna] Failed to retrieve GOG redirection URL.");
                game.IsClaimed = false;
                return false;
            }

            var userDataDirGog = Path.Combine(StorageManager.GetAppDataDirectory(), "gog_user_data");

            IBrowserContext? browserContextGog = null;

            try
            { 
                browserContextGog = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, userDataDirGog);

                var pageGog = await BrowserUtils.GetCleanPageAsync(browserContextGog);

                await pageGog.GotoAsync(redirectUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                Debug.WriteLine($"[Luna] Successfully opened GOG! Current URL: {pageGog.Url}");

                var continueBtn = pageGog.Locator("button[aria-label=\"Proceed to the next step\"]");
                await continueBtn.ClickAsync();
                await pageGog.WaitForTimeoutAsync(2000);

                var redeemBtn = pageGog.Locator("button[aria-label=\"Redeem the code\"]");
                await redeemBtn.ClickAsync();
                await pageGog.WaitForTimeoutAsync(2000);

                var successMsg = pageGog.Locator("div.success-message");

                if (await successMsg.IsVisibleAsync())
                {
                    Debug.WriteLine($"[Luna] '{game.Name}' successfully added to the GOG library!");
                    await BrowserUtils.CloseBrowserAsync(browserContextGog);
                    game.IsClaimed = true;
                    return true;
                }
                else
                {
                    Debug.WriteLine($"[Luna] Error adding '{game.Name}' to the GOG library.");
                    await BrowserUtils.CloseBrowserAsync(browserContextGog);
                    game.IsClaimed = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Luna] Error adding '{game.Name}' to the GOG library: {ex.Message}");
                game.IsClaimed = false;
                return false;
            }
            finally
            {
                if (browserContextGog != null)
                {
                    await BrowserUtils.CloseBrowserAsync(browserContextGog);
                }
            }

            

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
                _domainEnding = await DetectActiveAmazonTldAsync(context);
                Debug.WriteLine($"[Luna] Opening Amazon Luna (.{_domainEnding})...");
                await page.GotoAsync($"https://luna.amazon.{_domainEnding}", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.WaitForTimeoutAsync(1500);

                var initialCookies = await context.CookiesAsync();
                if (HasAmazonAuthCookie(initialCookies) && !await IsSignInButtonVisibleAsync(page))
                {
                    _domainEnding = await DetectActiveAmazonTldAsync(context);
                    Debug.WriteLine($"[Luna] Already logged in (.{_domainEnding}). Skipping login process.");
                    IsLoggedIn = true;
                    return true;
                }

                Debug.WriteLine("[Luna] No active session found. Searching for login button...");
                bool buttonClicked = false;

                try
                {
                    var loginBtnSelector = "#item_secondary_nav_button_sign_in, " +
                                           "button[data-navigation-id='basic_button_buttonprimarynav'], " +
                                           "a[href*='signin'], " +
                                           "button:has-text('Sign In'), a:has-text('Sign In'), " +
                                           "button:has-text('Anmelden'), a:has-text('Anmelden')";

                    var loginBtn = page.Locator(loginBtnSelector).First;
                    await loginBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 6000 });
                    await loginBtn.ClickAsync();
                    Debug.WriteLine("[Luna] Login button clicked!");
                    buttonClicked = true;
                }
                catch
                {
                    Debug.WriteLine("[Luna] Login button not directly clickable. Starting fallback navigation...");
                }

                if (!buttonClicked && !page.Url.Contains("signin") && !page.Url.Contains("openid"))
                {
                    string activeTld = ExtractTldFromUrl(page.Url) ?? _domainEnding;
                    string fallbackLoginUrl = $"https://luna.amazon.{activeTld}/claims/home";
                    await page.GotoAsync(fallbackLoginUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                }

                Debug.WriteLine("[Luna] Please log in now in the opened browser...");

                bool loginSuccessful = false;

                for (int i = 0; i < 180; i++) // 6-minute window for login/2FA
                {
                    if (page.IsClosed)
                        break;

                    await Task.Delay(2000);

                    if (page.IsClosed)
                        break;

                    try
                    {
                        string currentUrl = page.Url.ToLowerInvariant();

                        var profileCard = page.Locator("div[data-navigation-id*='profile'], button[aria-label*='Profil'], button[aria-label*='Profile'], div[class*='profileCard']").First;
                        if (await profileCard.CountAsync() > 0 && await profileCard.IsVisibleAsync())
                        {
                            Debug.WriteLine("[Luna] Profile selection detected! Choosing main profile...");
                            await profileCard.ClickAsync();
                            await Task.Delay(2500);
                        }

                        bool leftAuthPage = !currentUrl.Contains("signin") &&
                                            !currentUrl.Contains("openid") &&
                                            !currentUrl.Contains("mfa") &&
                                            !currentUrl.Contains("ap/");

                        var currentCookies = await context.CookiesAsync();
                        bool hasAuthCookie = HasAmazonAuthCookie(currentCookies);
                        bool isOnDashboard = currentUrl.Contains("luna.amazon") && !currentUrl.Contains("profiles");

                        if (leftAuthPage && hasAuthCookie && isOnDashboard && !await IsSignInButtonVisibleAsync(page))
                        {
                            Debug.WriteLine($"[Luna] Login successful! Active URL: {page.Url}");
                            loginSuccessful = true;
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (page.IsClosed)
                        {
                            Debug.WriteLine("[Luna] Login browser was closed before login completed.");
                            break;
                        }

                        Debug.WriteLine($"[Luna] Notice in loop: {ex.Message}");
                    }
                }

                if (loginSuccessful)
                {
                    Debug.WriteLine("[Luna] Saving session cookies to disk...");
                    await Task.Delay(3000);
                    _domainEnding = await DetectActiveAmazonTldAsync(context);
                    IsLoggedIn = true;
                    return true;
                }

                Debug.WriteLine(page.IsClosed
                    ? "[Luna] Login browser was closed before login completed."
                    : "[Luna] Timeout: Login did not complete in time.");
                IsLoggedIn = false;
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Luna] Critical error: {ex.Message}");
                IsLoggedIn = false;
                return false;
            }
            finally
            {
                if (context is not null)
                {
                    try
                    {
                        await BrowserUtils.CloseBrowserAsync(context);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[Luna] Error closing login browser context: {ex.Message}");
                    }
                }
            }
        }

        public async Task<bool> IsLoggedInAsync()
        {
            IBrowserContext? context = null;
            try
            {
                context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, _userDataDir);

                var cookies = await context.CookiesAsync();
                if (!HasAmazonAuthCookie(cookies))
                {
                    Debug.WriteLine("[Luna] Not logged in: no valid Amazon auth cookie found.");
                    IsLoggedIn = false;
                    return false;
                }

                _domainEnding = await DetectActiveAmazonTldAsync(context);
                Debug.WriteLine($"[Luna] Logged in (.{_domainEnding}).");
                IsLoggedIn = true;
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Luna] Error checking login session: {ex.Message}");
                IsLoggedIn = false;
                return false;
            }
            finally
            {
                if (context is not null)
                    await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        private static bool HasAmazonAuthCookie(IReadOnlyList<BrowserContextCookiesResult> cookies)
        {
            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return cookies.Any(c =>
                !string.IsNullOrWhiteSpace(c.Value) &&
                (c.Expires <= 0 || c.Expires > nowUnix) &&
                c.Domain.Contains("amazon.", StringComparison.OrdinalIgnoreCase) &&
                (c.Name.StartsWith("at-", StringComparison.OrdinalIgnoreCase) ||
                 c.Name.StartsWith("sess-at-", StringComparison.OrdinalIgnoreCase)));
        }

        private static async Task<bool> IsSignInButtonVisibleAsync(IPage page)
        {
            var signInBtn = page.Locator("a[href*='signin'], button:has-text('Sign In'), a:has-text('Sign In'), button:has-text('Anmelden'), a:has-text('Anmelden')").First;
            return await signInBtn.CountAsync() > 0 && await signInBtn.IsVisibleAsync();
        }

        private static string? ExtractTldFromUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return null;

            var match = Regex.Match(uri.Host, @"amazon\.(com\.[a-z]{2}|co\.[a-z]{2}|[a-z]{2,3})$", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }

        // Amazon redirects are region-specific, so derive the user's TLD from session cookies.
        private async Task<string> DetectActiveAmazonTldAsync(IBrowserContext context)
        {
            var cookies = await context.CookiesAsync();
            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            var authCookie = cookies.FirstOrDefault(c =>
                !string.IsNullOrWhiteSpace(c.Value) &&
                (c.Expires <= 0 || c.Expires > nowUnix) &&
                c.Domain.Contains("amazon.", StringComparison.OrdinalIgnoreCase) &&
                (c.Name.StartsWith("at-", StringComparison.OrdinalIgnoreCase) ||
                 c.Name.StartsWith("sess-at-", StringComparison.OrdinalIgnoreCase)));

            var targetCookie = authCookie ?? cookies.FirstOrDefault(c =>
                c.Domain.Contains("amazon.", StringComparison.OrdinalIgnoreCase));

            if (targetCookie != null)
            {
                var match = Regex.Match(targetCookie.Domain, @"amazon\.(com\.[a-z]{2}|co\.[a-z]{2}|[a-z]{2,3})$", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    string detectedTld = match.Groups[1].Value;
                    Debug.WriteLine($"[Luna] Detected TLD from cookie '{targetCookie.Name}' ({targetCookie.Domain}): .{detectedTld}");
                    return detectedTld;
                }
            }

            Debug.WriteLine("[Luna] No specific TLD found, using fallback: .com");
            return "com";
        }

        private string NormalizeUrlToTld(string originalUrl, string targetTld)
        {
            if (string.IsNullOrEmpty(originalUrl)) return originalUrl;

            // Use the authenticated region so Amazon links match the user's session.
            return Regex.Replace(
                originalUrl,
                @"amazon\.(com\.[a-z]{2}|co\.[a-z]{2}|[a-z]{2,3})",
                $"amazon.{targetTld}"
            );
        }


    }

}
