
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using FreebieClaimer.Interfaces;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;
using Microsoft.Playwright;


namespace FreebieClaimer.Stores
{
    /// <summary>Handles game discovery, claiming, and login checks for Amazon Luna offers.</summary>
    internal class TwitchPrime : IGameStores
    {

        private readonly GogStore _gogStore;
        private readonly AppSettings _settings;
        public bool IsLoggedIn { get; private set; }

        public StoreType StoreType => StoreType.AmazonPrime;
        private readonly string _userDataDir;
        private string _domainEnding;
        private readonly string _claimBtnLocator = "button[data-a-target=\"buy-box_call-to-action\"]";
        public TwitchPrime(AppSettings settings, GogStore gogStore)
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
            string url = "https://luna.amazon.com/claims/home";
            string baseUrl = "https://luna.amazon.com";
            var context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, null);

            try
            {
                var page = await BrowserUtils.GetCleanPageAsync(context);
                await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                try
                {
                    var offerBtnSelector = "button[data-a-target='offer-filter-button-Game']";
                    var offerBtn = page.Locator(offerBtnSelector).Filter(new() { Has = page.Locator("visible=true") }).First;
                    await offerBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 6000 });
                    await offerBtn.ScrollIntoViewIfNeededAsync();
                    await offerBtn.ClickAsync();
                    Debug.WriteLine("[Twitch] Button clicked!");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Twitch] Can't click offer button: {ex.Message}");
                }

                var offerGridSelector = "div[data-a-target='offer-list-FGWP_FULL']";
                var offerGrid = page.Locator(offerGridSelector).First;
                await offerGrid.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 6000 });

                var cards = await offerGrid.Locator(".offer-list__content__grid > .tw-block").AllAsync();

                foreach (var card in cards)
                {
                    await card.ScrollIntoViewIfNeededAsync();
                    var title = await card.Locator("h3").First.InnerTextAsync();
                    var partUrl = await card.Locator("a").First.GetAttributeAsync("href");

                    var currentUri = new Uri(page.Url);
                    string activeTld = currentUri.Host.Split('.').Last();

                    string targetGameUrl = Regex.Replace(
                        baseUrl,
                        @"amazon\.(com\.[a-z]{2}|co\.[a-z]{2}|[a-z]{2,3})",
                        $"amazon.{activeTld}"
                    );

                    string localizedGameUrl = NormalizeUrlToTld(targetGameUrl + partUrl, _domainEnding);
                    Debug.WriteLine($"[Twitch] Navigating to: {localizedGameUrl}");

                    freeGames.Add(new GameInfo
                    {
                        Store = StoreType,
                        Name = title,
                        Url = localizedGameUrl,
                        IsClaimed = false
                    });
                }

                return freeGames;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Twitch] Error fetching games: {ex}");
                throw;
            }
            finally
            {
                await BrowserUtils.CloseBrowserAsync(context);
            }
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

                var match = await DetectPrimeStoreTypeAsync(page);
                
                switch (match)
                {
                    case "epic games":
                        await claimBtn.ClickAsync(new() { Timeout = 5000 });
                        await page.WaitForTimeoutAsync(3000);
                        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

                        return await VerifyClaimAsync(page, game, doReload: true);

                    case "gog.com":
                        

                        if (!_gogStore.IsLoggedIn)
                        {
                            Debug.WriteLine("[Twitch] Not Logged in to gog cant claim the Game");
                            game.IsClaimed = false;
                            return false;
                        }
                        await claimBtn.ClickAsync(new() { Timeout = 5000 });
                        await page.WaitForTimeoutAsync(3000);
                        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

                        var claimLink = page.Locator("a[data-a-target='claim-code']");
                        await claimLink.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
                        string? redirectUrl = await claimLink.GetAttributeAsync("href");

                        
                        await BrowserUtils.CloseBrowserAsync(context);

                        return await ClaimGogAsync(redirectUrl, game);

                    case "legacy games":
                        Console.WriteLine("[Twitch] Legacy Games claims are not automated yet.");
                        await BrowserUtils.CloseBrowserAsync(context);
                        game.IsClaimed = false;
                        return false;

                    case "amazon games":
                        await claimBtn.ClickAsync(new() { Timeout = 5000 });
                        await page.WaitForTimeoutAsync(3000);
                        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
                        return await VerifyClaimAsync(page, game, doReload: true);

                    default:
                        Debug.WriteLine("[Twitch] No known shop found on the page.");
                        await BrowserUtils.CloseBrowserAsync(context);
                        return false;
                }
            }catch(Exception ex)
            {
                Debug.WriteLine($"[TWITCH] Claim error: {ex.Message}");
                game.IsClaimed = false;
                return false;
            }
            finally
            {
                await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        private async static Task<string> DetectPrimeStoreTypeAsync(IPage page)
        {
            var descriptionElement = page.Locator("div[data-a-target=\"DescriptionItemDetailsTitle\"]");
            await descriptionElement.ScrollIntoViewIfNeededAsync();
            string? descriptionText = await descriptionElement.Locator("p").GetAttributeAsync("title") ?? string.Empty;
            var shopRegex = new Regex(@"Epic Games|GOG\.com|Legacy Games|Amazon Games", RegexOptions.IgnoreCase);
    
            return shopRegex.Match(descriptionText).Value.ToLower();
        }

        private async Task<bool> VerifyClaimAsync(IPage page, GameInfo game, bool doReload = true)
        {
            if (doReload)
            {
                Debug.WriteLine($"[Twitch] Reloading page to verify claim for '{game.Name}'...");
                await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            }

            var claimBtn = page.Locator(_claimBtnLocator);
            await claimBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });

            if (await claimBtn.IsDisabledAsync())
            {
                Debug.WriteLine($"[Twitch] '{game.Name}' is in library / claimed.");
                game.IsClaimed = true;
                return true;
            }

            game.IsClaimed = false;
            return false;
        }

        private async Task<bool> ClaimGogAsync(string redirectUrl, GameInfo game)
        {

            if (string.IsNullOrEmpty(redirectUrl))
            {
                Debug.WriteLine("[Twitch] Failed to retrieve GOG redirection URL.");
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

                Debug.WriteLine($"[Twitch] Successfully opened GOG! Current URL: {pageGog.Url}");

                var continueBtn = pageGog.Locator("button[aria-label=\"Proceed to the next step\"]");
                await continueBtn.ClickAsync();
                await pageGog.WaitForTimeoutAsync(2000);

                var redeemBtn = pageGog.Locator("button[aria-label=\"Redeem the code\"]");
                await redeemBtn.ClickAsync();
                await pageGog.WaitForTimeoutAsync(2000);

                var successMsg = pageGog.Locator("div.success-message");

                if (await successMsg.IsVisibleAsync())
                {
                    Debug.WriteLine($"[Twitch] '{game.Name}' successfully added to the GOG library!");
                    await BrowserUtils.CloseBrowserAsync(browserContextGog);
                    game.IsClaimed = true;
                    return true;
                }
                else
                {
                    Debug.WriteLine($"[Twitch] Error adding '{game.Name}' to the GOG library.");
                    await BrowserUtils.CloseBrowserAsync(browserContextGog);
                    game.IsClaimed = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Twitch] Error adding '{game.Name}' to the GOG library: {ex.Message}");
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
                Debug.WriteLine("[Twitch] Opening Amazon Luna...");
                await page.GotoAsync("https://luna.amazon.com", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                _domainEnding = await DetectActiveAmazonTldAsync(context);
                Debug.WriteLine($"[Twitch] Detected logged-in TLD: .{_domainEnding}");

                if (IsLoggedIn)
                {
                    Debug.WriteLine("[Twitch] Already logged in. Skipping login process.");
                    IsLoggedIn = true;
                    return true;
                }

                Debug.WriteLine("[Twitch] No session found. Searching for login button...");
                bool buttonClicked = false;

                try
                {
                    var loginBtnSelector = "#item_secondary_nav_button_sign_in, " +
                                           "button[data-navigation-id='basic_button_buttonprimarynav'], " +
                                           "button:has-text('Anmelden'), a:has-text('Anmelden')";

                    var loginBtn = page.Locator(loginBtnSelector).First;
                    await loginBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 6000 });
                    await loginBtn.ClickAsync();
                    Debug.WriteLine("[Twitch] Login button clicked!");
                    buttonClicked = true;
                }
                catch
                {
                    Debug.WriteLine("[Twitch] Login button not directly clickable. Starting fallback navigation...");
                }


                if (!buttonClicked && !page.Url.Contains("signin") && !page.Url.Contains("openid"))
                {
                    string fallbackLoginUrl = "https://www.amazon.de/ap/signin?openid.pape.max_auth_age=0&openid.return_to=https%3A%2F%2Fluna.amazon.de%2F&openid.identity=http%3A%2F%2Fspecs.openid.net%2Fauth%2F2.0%2Fidentifier_select&openid.assoc_handle=amzn_luna_de&openid.mode=checkid_setup&openid.claimed_id=http%3A%2F%2Fspecs.openid.net%2Fauth%2F2.0";
                    await page.GotoAsync(fallbackLoginUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                }

                Debug.WriteLine("[Twitch] Please log in now in the opened browser...");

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
                        string currentUrl = page.Url.ToLower();

                        var profileCard = page.Locator("div[data-navigation-id*='profile'], button[aria-label*='Profil'], div[class*='profileCard']").First;
                        if (await profileCard.IsVisibleAsync())
                        {
                            Debug.WriteLine("[Twitch] Profile selection detected! Choosing main profile...");
                            await profileCard.ClickAsync();
                            await Task.Delay(2500);
                        }


                        bool leftAuthPage = !currentUrl.Contains("signin") &&
                                             !currentUrl.Contains("openid") &&
                                             !currentUrl.Contains("mfa") &&
                                             !currentUrl.Contains("ap/");

                        var currentCookies = await context.CookiesAsync();
                        bool hasAuthCookie = currentCookies.Any(c =>
                            (c.Name.Contains("at-main") ||
                             c.Name.Contains("sess-at-main") ||
                             c.Name.Contains("ubid-main") ||
                             c.Name.Contains("session-id")) &&
                            c.Domain.Contains("amazon"));

                        bool isOnDashboard = currentUrl.Contains("luna.amazon") && !currentUrl.Contains("profiles");

                        if (leftAuthPage && hasAuthCookie && isOnDashboard)
                        {
                            Debug.WriteLine($"[Twitch] Login successful! Active URL: {page.Url}");
                            loginSuccessful = true;
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (page.IsClosed)
                        {
                            Debug.WriteLine("[Twitch] Login browser was closed before login completed.");
                            break;
                        }

                        Debug.WriteLine($"[Twitch] Notice in loop: {ex.Message}");
                    }
                }

                if (loginSuccessful)
                {
                    Debug.WriteLine("[Twitch] Saving session cookies to disk...");
                    await Task.Delay(5000);
                    IsLoggedIn = true;
                    return true;
                }

                Debug.WriteLine(page.IsClosed
                    ? "[Twitch] Login browser was closed before login completed."
                    : "[Twitch] Timeout: Login did not complete in time.");
                IsLoggedIn = false;
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Twitch] Critical error: {ex.Message}");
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
                        Debug.WriteLine($"[Twitch] Error closing login browser context: {ex.Message}");
                    }
                }
            }
        }

        public async Task<bool> IsLoggedInAsync()
        {


            var context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, _userDataDir);
            var page = await BrowserUtils.GetCleanPageAsync(context);

            Debug.WriteLine("[Twitch] Opening Amazon Luna...");

            await page.GotoAsync("https://luna.amazon.com", new PageGotoOptions { WaitUntil = WaitUntilState.Load });


            await page.WaitForTimeoutAsync(2000);


            var signInBtn = page.Locator("a[href*='signin'], button:has-text('Sign In'), button:has-text('Anmelden'), a:has-text('Anmelden')").First;

            bool isSignInVisible = await signInBtn.CountAsync() > 0 && await signInBtn.IsVisibleAsync();

            if (isSignInVisible)
            {
                Debug.WriteLine("[Twitch] Not logged in: 'Sign In' button found on the page.");
                await BrowserUtils.CloseBrowserAsync(context);
                IsLoggedIn = false;
                return false;
            }


            var userProfileElement = page.Locator("#nav-link-accountList, button[aria-label*='Profile'], div[class*='avatar']").First;

            _domainEnding = await DetectActiveAmazonTldAsync(context);
            Debug.WriteLine($"[Twitch] Detected logged-in TLD: .{_domainEnding}");
            Debug.WriteLine("[Twitch] Logged in! No sign-in button visible & profile UI loaded.");

            await BrowserUtils.CloseBrowserAsync(context);
            IsLoggedIn = true;
            return true;
        }

        // Amazon redirects are region-specific, so derive the user's TLD from session cookies.
        private async Task<string> DetectActiveAmazonTldAsync(IBrowserContext context)
        {
            var cookies = await context.CookiesAsync();

            var authCookie = cookies.FirstOrDefault(c =>
                c.Domain.Contains("amazon.") &&
                (c.Name.StartsWith("at-") || c.Name.StartsWith("ubid-") || c.Name.StartsWith("sess-at-"))
            );

            var targetCookie = authCookie ?? cookies.FirstOrDefault(c => c.Domain.Contains("amazon."));

            if (targetCookie != null)
            {
                var match = Regex.Match(targetCookie.Domain, @"amazon\.(com\.[a-z]{2}|co\.[a-z]{2}|[a-z]{2,3})$", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    string detectedTld = match.Groups[1].Value;
                    Debug.WriteLine($"[Twitch] Detected TLD from cookie '{targetCookie.Name}' ({targetCookie.Domain}): .{detectedTld}");
                    return detectedTld;
                }
            }

            Debug.WriteLine("[Twitch] No specific TLD found, using fallback: .com");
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
