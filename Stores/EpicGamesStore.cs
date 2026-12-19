using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FreebieClaimer.Interfaces;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;
using Microsoft.Playwright;

namespace FreebieClaimer.Stores
{
    /// <summary>Handles game discovery, claiming, and login checks for Epic Games.</summary>
    internal class EpicGamesStore : IGameStores
    {
        private const string apiURL = "https://www.gamerpower.com/api/giveaways?platform=epic-games-store&type=game";
        private const string SidebarBuyButtonSelector = "button[class*='sidebarBuyButton']";
        private const string PurchaseButtonSelector =
            $"{SidebarBuyButtonSelector}, button[data-testid='purchase-cta-button']";
        private const string EnabledClaimButtonSelector =
            $"{SidebarBuyButtonSelector}:not(:disabled), button[data-testid='purchase-cta-button']:not(:disabled)";
        private const string LibraryIconPathSelector =
            "svg[data-eds-icon='true'] path[d^='M8.5 13.25']";
        private const string AgeContinueSelector = "button:has-text('Fortfahren'), button:has-text('Continue')";
        private readonly AppSettings _settings;
        private readonly string _userDataDir;

        public bool IsLoggedIn { get; private set; }

        public StoreType StoreType { get; } = StoreType.EpicGames;

        public EpicGamesStore(AppSettings settings)
        {
            _settings = settings;
            _userDataDir = Path.Combine(StorageManager.GetAppDataDirectory(), "epic_user_data");
            Directory.CreateDirectory(_userDataDir);
        }

        public async Task<List<GameInfo>> FetchFreeGamesAsync()
        {
            List<GameInfo> freeGames = new List<GameInfo>();

            try
            {
                string jsonResponse = await HttpUtils.Client.GetStringAsync(apiURL);
                var jsonDoc = JsonDocument.Parse(jsonResponse);

                Debug.WriteLine($"[EPIC] Number of free games found: {jsonDoc.RootElement.GetArrayLength()}");

                foreach (var giveaway in jsonDoc.RootElement.EnumerateArray())
                {
                    freeGames.Add(new GameInfo
                    {
                        Store = StoreType,
                        Name = giveaway.GetProperty("title").GetString() ?? string.Empty,
                        Url = giveaway.GetProperty("open_giveaway").GetString() ?? string.Empty,
                        IsClaimed = false
                    });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EPIC] Error fetching games: {ex.Message}");
                throw;
            }

            return freeGames;
        }

        public async Task<bool> ClaimGameAsync(GameInfo game)
        {
            if (game == null || string.IsNullOrEmpty(game.Url))
            {
                Debug.WriteLine("[EPIC] Invalid GameInfo or missing URL.");
                return false;
            }

            if (!IsLoggedIn)
            {
                Debug.WriteLine("[EPIC] Error: Not logged in!");
                return false;
            }

            bool claimed = false;
            try
            {
                claimed = await TryClaimAutomaticallyAsync(game);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EPIC] Auto-claim failed for '{game.Name}': {ex.Message}");
            }

            if (claimed)
            {
                game.IsClaimed = true;
                return true;
            }

            Debug.WriteLine($"[EPIC] Automatic claim did not confirm '{game.Name}'.");
            return false;
        }

        public async Task<bool> TryClaimAutomaticallyAsync(GameInfo game)
        {
            return await RunClaimAsync(game, headless: true);
        }

        private async Task<bool> RunClaimAsync(GameInfo game, bool headless)
        {
            IBrowserContext? context = null;
            try
            {
                Debug.WriteLine($"[EPIC] Attempting to claim: {game.Name} (headless={headless})");

                context = await BrowserUtils.OpenBrowserAsync(
                    _settings.CustomBrowserPath,
                    headless: headless,
                    _settings.BrowserEngine,
                    Path.Combine(_userDataDir, "epic"));

                var page = await BrowserUtils.GetCleanPageAsync(context);
                await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                var ageContinueButton = page.Locator(AgeContinueSelector).First;
                if (await ageContinueButton.CountAsync() > 0 && await ageContinueButton.IsVisibleAsync())
                {
                    await ageContinueButton.ClickAsync();
                }

                var purchaseButtons = page.Locator(PurchaseButtonSelector);
                await purchaseButtons.First.WaitForAsync(new()
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 15000
                });

                if (await IsAlreadyClaimedAsync(page))
                {
                    Debug.WriteLine($"[EPIC] '{game.Name}' is already in the library.");
                    game.IsClaimed = true;
                    return true;
                }

                var claimButton = page.Locator(EnabledClaimButtonSelector).First;
                await claimButton.WaitForAsync(new()
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 15000
                });
                await claimButton.ScrollIntoViewIfNeededAsync();
                await claimButton.ClickAsync();

                var purchaseIframe = page.Locator("iframe[src*='purchase']").First;
                await purchaseIframe.WaitForAsync(new()
                {
                    State = WaitForSelectorState.Attached,
                    Timeout = 30000
                });

                var checkoutFrame = purchaseIframe.ContentFrame;
                var checkoutButton = checkoutFrame
                    .Locator("button[type='button']")
                    .Filter(new() { Has = checkoutFrame.Locator("span") })
                    .Last;
                await checkoutButton.WaitForAsync(new()
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 20000
                });
                await checkoutButton.ClickAsync();

                var checkoutAgreementButton = checkoutFrame.Locator(".eds-modal-footer button").Last;
                var agreementDialogInFrame = checkoutFrame.Locator(
                    "section[role='dialog']:has-text('Widerrufsrecht'), section[role='dialog']:has-text('withdrawal')");
                var agreementDialogOnPage = page.Locator(
                    "section[role='dialog']:has-text('Widerrufsrecht'), section[role='dialog']:has-text('withdrawal')");
                var captchaInFrame = checkoutFrame
                    .Locator("iframe[src*='hcaptcha'], iframe[src*='arkoselabs'], iframe[src*='funcaptcha'], iframe[src*='talon'], iframe[src*='challenges.cloudflare.com'], iframe[title*='hCaptcha'], iframe[title*='challenge'], iframe[id*='talon']")
                    .First;
                var thankYouInFrame = checkoutFrame.Locator("text=/Vielen Dank|Thank you/i").First;

                bool checkoutCompleted = false;
                bool captchaPrompted = false;
                int maxChecks = headless ? 16 : 360;

                for (int i = 0; i < maxChecks; i++)
                {
                    if (page.IsClosed)
                        return false;

                    if (await purchaseIframe.CountAsync() == 0
                        || (await thankYouInFrame.CountAsync() > 0 && await thankYouInFrame.IsVisibleAsync()))
                    {
                        checkoutCompleted = true;
                        break;
                    }

                    if (await agreementDialogInFrame.CountAsync() > 0 && await agreementDialogInFrame.IsVisibleAsync())
                    {
                        await agreementDialogInFrame.Locator(".eds-modal-footer button").Last.ClickAsync();
                    }
                    else if (await agreementDialogOnPage.CountAsync() > 0 && await agreementDialogOnPage.IsVisibleAsync())
                    {
                        await agreementDialogOnPage.Locator(".eds-modal-footer button").Last.ClickAsync();
                    }
                    else if (await checkoutAgreementButton.CountAsync() > 0 && await checkoutAgreementButton.IsVisibleAsync())
                    {
                        await checkoutAgreementButton.ClickAsync();
                    }

                    if (await captchaInFrame.CountAsync() > 0 && await captchaInFrame.IsVisibleAsync())
                    {
                        if (headless)
                        {
                            Debug.WriteLine($"[EPIC] CAPTCHA detected in headless mode for '{game.Name}', retrying visibly.");
                            await BrowserUtils.CloseBrowserAsync(context);
                            context = null;
                            return await RunClaimAsync(game, headless: false);
                        }

                        if (!captchaPrompted)
                        {
                            await page.BringToFrontAsync();
                            captchaPrompted = true;
                        }
                    }

                    await page.WaitForTimeoutAsync(500);
                }

                if (!checkoutCompleted)
                {
                    if (headless)
                    {
                        Debug.WriteLine($"[EPIC] Checkout did not finish in headless mode for '{game.Name}', retrying visibly.");
                        await BrowserUtils.CloseBrowserAsync(context);
                        context = null;
                        return await RunClaimAsync(game, headless: false);
                    }

                    game.IsClaimed = false;
                    return false;
                }

                await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator(PurchaseButtonSelector).First.WaitForAsync(new()
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 15000
                });

                bool claimed = await IsAlreadyClaimedAsync(page);
                Debug.WriteLine($"[EPIC] Reloaded offer; claimed state for '{game.Name}': {claimed}");
                game.IsClaimed = claimed;
                return claimed;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EPIC] Error in RunClaimAsync: {ex.Message}");
                return false;
            }
            finally
            {
                if (context is not null)
                    await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        public async Task<bool> LoginAsync()
        {
            try
            {
                if (await IsLoggedInAsync())
                {
                    Debug.WriteLine("[EPIC] Existing login session detected.");
                    return true;
                }

                var context = await BrowserUtils.OpenBrowserAsync(
                    _settings.CustomBrowserPath,
                    headless: false,
                    _settings.BrowserEngine,
                    Path.Combine(_userDataDir, "epic"));

                await using (context)
                {
                    var page = await BrowserUtils.GetCleanPageAsync(context);

                    await page.GotoAsync(
                        "https://store.epicgames.com/login",
                        new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

                    for (int i = 0; i < 180; i++)
                    {
                        if (page.IsClosed)
                            break;

                        await Task.Delay(2000);

                        if (page.IsClosed)
                            break;

                        var cookies = await context.CookiesAsync();
                        bool leftLoginPage = !page.Url.Contains("/id/login", StringComparison.OrdinalIgnoreCase)
                            && !page.Url.Contains("/login", StringComparison.OrdinalIgnoreCase);

                        if (leftLoginPage && cookies.Any(IsValidEpicSessionCookie))
                        {
                            await Task.Delay(2000);
                            Debug.WriteLine("[EPIC] Login successful.");
                            IsLoggedIn = true;
                            return true;
                        }
                    }

                    Debug.WriteLine("[EPIC] Login timed out or browser was closed before login completed.");
                    IsLoggedIn = false;
                    return false;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EPIC] Error in LoginAsync: {ex.Message}");
                IsLoggedIn = false;
                return false;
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
                    Path.Combine(_userDataDir, "epic"));

                var cookies = await context.CookiesAsync();
                if (cookies.Any(IsValidEpicSessionCookie))
                {
                    IsLoggedIn = true;
                    return true;
                }

                if (!cookies.Any(c => c.Domain.Contains("epicgames.com", StringComparison.OrdinalIgnoreCase)))
                {
                    IsLoggedIn = false;
                    return false;
                }

                var page = await BrowserUtils.GetCleanPageAsync(context);
                await page.GotoAsync("https://store.epicgames.com", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.WaitForTimeoutAsync(2500);

                cookies = await context.CookiesAsync();
                IsLoggedIn = cookies.Any(IsValidEpicSessionCookie);
                return IsLoggedIn;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EPIC] Error checking login session: {ex.Message}");
                IsLoggedIn = false;
                return false;
            }
            finally
            {
                if (context is not null)
                    await BrowserUtils.CloseBrowserAsync(context);
            }
        }

        private static bool IsValidEpicSessionCookie(BrowserContextCookiesResult cookie)
        {
            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return !string.IsNullOrWhiteSpace(cookie.Value)
                && (cookie.Expires <= 0 || cookie.Expires > nowUnix)
                && (cookie.Name.Equals("EPIC_EG1", StringComparison.OrdinalIgnoreCase)
                    || cookie.Name.Equals("EPIC_SESSION_AP", StringComparison.OrdinalIgnoreCase)
                    || cookie.Name.Equals("EPIC_BEARER_TOKEN", StringComparison.OrdinalIgnoreCase)
                    || cookie.Name.Equals("EPIC_SESSION", StringComparison.OrdinalIgnoreCase)
                    || cookie.Name.Equals("EPIC_BEARER_TOKEN_PLAYED", StringComparison.OrdinalIgnoreCase));
        }

        private static async Task<bool> IsAlreadyClaimedAsync(IPage page)
        {
            var sidebarButtons = page.Locator(SidebarBuyButtonSelector);
            int sidebarButtonCount = await sidebarButtons.CountAsync();
            for (int i = 0; i < sidebarButtonCount; i++)
            {
                var button = sidebarButtons.Nth(i);
                if (!await button.IsVisibleAsync() || !await button.IsDisabledAsync())
                    continue;

                if (await button.Locator(LibraryIconPathSelector).CountAsync() > 0)
                    return true;
            }

            var purchaseButtons = page.Locator("button[data-testid='purchase-cta-button']");
            int purchaseButtonCount = await purchaseButtons.CountAsync();
            for (int i = 0; i < purchaseButtonCount; i++)
            {
                var button = purchaseButtons.Nth(i);
                if (await button.IsVisibleAsync() && await button.IsDisabledAsync())
                    return true;
            }

            return false;
        }
    }
}