using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Input;
using FreebieClaimer.Interfaces;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;
using Microsoft.Playwright;

namespace FreebieClaimer.Stores
{
    /// <summary>Handles game discovery, claiming, and login checks for GOG.</summary>
    internal class GogStore : IGameStores
    {
        

        public bool IsLoggedIn { get; private set; }

        public StoreType StoreType { get; } = StoreType.Gog;

        private readonly string _userDataDir;
        private readonly AppSettings _settings;


        public GogStore(AppSettings settings)
        {
            _settings = settings;
            _userDataDir = Path.Combine(StorageManager.GetAppDataDirectory(), "gog_user_data");
            Directory.CreateDirectory(_userDataDir);

        }

        public async Task<bool> ClaimGameAsync(GameInfo game)
        {
            return await RunClaimProcessAsync(game, isHeadless: true);
        }

        private async Task<bool> RunClaimProcessAsync(GameInfo game, bool isHeadless)
        {

            var context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, isHeadless, _settings.BrowserEngine, _userDataDir);

            var page = await BrowserUtils.GetCleanPageAsync(context);

            try
            {
                await page.GotoAsync("https://www.gog.com/de", new PageGotoOptions
                {
                    WaitUntil = WaitUntilState.DOMContentLoaded
                });

                if (await IsCaptchaPresentAsync(page))
                {
                    if (isHeadless)
                    {
                        Console.WriteLine("[GOG] Captcha detected in headless mode! Restarting browser in visible mode...");
                        await BrowserUtils.CloseBrowserAsync(context);

                        // Retry visibly so the user can solve the CAPTCHA.
                        return await RunClaimProcessAsync(game, isHeadless: false);
                    }
                    else
                    {
                        await HandleManualCaptchaAsync(page);
                    }
                }

                var giveawayContainer = page.Locator("#giveaway").First;

                if (await giveawayContainer.CountAsync() == 0 || !await giveawayContainer.IsVisibleAsync())
                {
                    Console.WriteLine("[GOG] No active giveaway found.");
                    return false;
                }

                await giveawayContainer.ScrollIntoViewIfNeededAsync();
                var claimButton = giveawayContainer.Locator("button.button-primary.giveaway__button, [selenium-id='giveawayButton']").First;

                if (await claimButton.CountAsync() > 0 && await claimButton.IsVisibleAsync())
                {
                    string initialUrl = page.Url;

                    await claimButton.ClickAsync();
                    await page.WaitForTimeoutAsync(3000);

                    if (await IsCaptchaPresentAsync(page))
                    {
                    if (isHeadless)
                    {
                        Console.WriteLine("[GOG] Click triggered captcha! Restarting browser in visible mode...");
                        await BrowserUtils.CloseBrowserAsync(context);

                        // Retry visibly so the user can solve the CAPTCHA.
                        return await RunClaimProcessAsync(game, isHeadless: false);
                    }
                        else
                        {
                            await HandleManualCaptchaAsync(page);
                        }
                    }

                    // GOG may confirm a claim by redirecting or by changing the claim button.
                    if (page.Url != initialUrl)
                    {
                        Console.WriteLine($"[GOG] '{game.Name}' claimed! (redirect)");
                        game.IsClaimed = true;
                        return true;
                    }

                    bool buttonIsGone = await claimButton.CountAsync() == 0;
                    bool buttonIsHidden = !buttonIsGone && !await claimButton.IsVisibleAsync();
                    bool buttonIsDisabled = !buttonIsGone && await claimButton.IsDisabledAsync();

                    if (buttonIsGone || buttonIsHidden || buttonIsDisabled)
                    {
                        Console.WriteLine($"[GOG] '{game.Name}' claimed!");
                        game.IsClaimed = true;
                        return true;
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[GOG Error] Error: {ex.Message}");
                return false;
            }
            finally
            {
                await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        private async Task<bool> IsCaptchaPresentAsync(IPage page)
        {
            var captchaSelectors = new[]
            {
        "iframe[src*='challenges.cloudflare.com']",
        "iframe[src*='recaptcha']",
        "iframe[src*='hcaptcha']",
        "#cf-please-wait",
        ".g-recaptcha"
    };

            foreach (var selector in captchaSelectors)
            {
                var element = page.Locator(selector).First;
                if (await element.CountAsync() > 0 && await element.IsVisibleAsync())
                {
                    return true;
                }
            }

            return false;
        }

        private async Task HandleManualCaptchaAsync(IPage page)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("\n[CAPTCHA] Please solve the captcha now in the opened window!");
            Console.ResetColor();

            await page.BringToFrontAsync();

            // Wait for manual resolution before continuing the claim flow.
            while (await IsCaptchaPresentAsync(page))
            {
                await page.WaitForTimeoutAsync(1500);
            }

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("[CAPTCHA] Solved! Continuing...\n");
            Console.ResetColor();
        }


        public async Task<List<GameInfo>> FetchFreeGamesAsync()
        {
            List<GameInfo> freeGames = new List<GameInfo>();
            string url = "https://www.gog.com";
            var context = await BrowserUtils.OpenBrowserAsync(_settings.CustomBrowserPath, headless: true, _settings.BrowserEngine, null);

            try
            {
                var page = await BrowserUtils.GetCleanPageAsync(context);
                await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                var giveawayContainer = page.Locator("#giveaway").First;
                if (giveawayContainer != null && await giveawayContainer.IsVisibleAsync())
                {
                    var linkElement = giveawayContainer.Locator("[selenium-id='giveawayOverlayLink']").First;
                    string fullUrl = await linkElement.GetAttributeAsync("href") ?? "";
                    string slug = System.IO.Path.GetFileName(fullUrl.TrimEnd('/'));
                    string title = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(slug.Replace("_", " "));

                    freeGames.Add(new GameInfo
                    {
                        Store = StoreType,
                        Name = title,
                        Url = url,
                        IsClaimed = false
                    });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[GOG] Error fetching free games: " + ex.Message);
                throw;
            }
            finally
            {
                await BrowserUtils.CloseBrowserAsync(context);
            }

            return freeGames;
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
                await page.GotoAsync("https://www.gog.com", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                if (await HasLoginCookieAsync(context))
                {
                    IsLoggedIn = true;
                    Debug.WriteLine("[GOG] User is already logged in.");
                    return true;
                }

                try
                {
                    var loginBtnSelector = "button[gog-menu-v3-auth-action='login'], " +
                                           "button[gog-track-event*='\"login\"'], " +
                                           "a[hook-test='menuLogin']";
                    var loginBtn = page.Locator(loginBtnSelector).First;
                    await loginBtn.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible, Timeout = 6000 });
                    await loginBtn.ClickAsync(new LocatorClickOptions { Force = true });
                    Debug.WriteLine("[GOG] Login button clicked!");
                }
                catch (PlaywrightException ex)
                {
                    Debug.WriteLine($"[GOG] Could not automatically open the login form: {ex.Message}");
                }

                for (int i = 0; i < 180; i++)
                {
                    if (await HasLoginCookieAsync(context))
                    {
                        IsLoggedIn = true;
                        Debug.WriteLine("[GOG] Login successful!");
                        return true;
                    }

                    await Task.Delay(2000);
                }

                Debug.WriteLine("[GOG] Login timed out before a session cookie was detected.");
                IsLoggedIn = false;
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GOG] Login failed: {ex.Message}");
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
            IBrowserContext? context = null;
            try
            {
                context = await BrowserUtils.OpenBrowserAsync(
                    _settings.CustomBrowserPath,
                    headless: true,
                    _settings.BrowserEngine,
                    _userDataDir);
                var page = await BrowserUtils.GetCleanPageAsync(context);
                await page.GotoAsync("https://www.gog.com", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                IsLoggedIn = await HasLoginCookieAsync(context);
                return IsLoggedIn;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GOG] Error checking login session: {ex.Message}");
                IsLoggedIn = false;
                return false;
            }
            finally
            {
                if (context is not null)
                    await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        private static async Task<bool> HasLoginCookieAsync(IBrowserContext context)
        {
            var cookies = await context.CookiesAsync();
            return cookies.Any(cookie =>
                cookie.Name == "gog-al" && !string.IsNullOrEmpty(cookie.Value));
        }
    }
}
