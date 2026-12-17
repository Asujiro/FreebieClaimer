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
            try
            {
                Debug.WriteLine($"[EPIC] Attempting to claim: {game.Name}");

                var context = await BrowserUtils.OpenBrowserAsync(
                    _settings.CustomBrowserPath,
                    headless: true,
                    _settings.BrowserEngine,
                    Path.Combine(_userDataDir, "epic"));

                await using (context)
                {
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

                    await page.WaitForSelectorAsync("iframe[src*='purchase']", new()
                    {
                        State = WaitForSelectorState.Attached,
                        Timeout = 30000
                    });

                    var checkoutFrame = page.FrameLocator("iframe[src*='purchase']");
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
                    try
                    {
                        await checkoutAgreementButton.WaitForAsync(new()
                        {
                            State = WaitForSelectorState.Visible,
                            Timeout = 5000
                        });
                        await checkoutAgreementButton.ClickAsync();
                    }
                    catch (TimeoutException)
                    {
                        Debug.WriteLine("[EPIC] No checkout agreement step appeared.");
                    }

                    if (await checkoutButton.CountAsync() > 0
                        && await checkoutButton.IsVisibleAsync()
                        && await checkoutButton.IsEnabledAsync())
                    {
                        await checkoutButton.ClickAsync();
                    }

                    var agreementDialogInFrame = checkoutFrame.Locator(
                        "section[role='dialog']:has-text('Widerrufsrecht'), section[role='dialog']:has-text('withdrawal')");
                    var agreementDialogOnPage = page.Locator(
                        "section[role='dialog']:has-text('Widerrufsrecht'), section[role='dialog']:has-text('withdrawal')");

                    if (await agreementDialogInFrame.CountAsync() > 0
                        && await agreementDialogInFrame.IsVisibleAsync())
                    {
                        var acceptButton = agreementDialogInFrame.Locator(".eds-modal-footer button").Nth(1);
                        await acceptButton.ClickAsync();
                    }
                    else if (await agreementDialogOnPage.CountAsync() > 0
                        && await agreementDialogOnPage.IsVisibleAsync())
                    {
                        var acceptButton = agreementDialogOnPage.Locator(".eds-modal-footer button").Nth(1);
                        await acceptButton.ClickAsync();
                    }

                    bool checkoutCompleted = false;
                    try
                    {
                        await checkoutFrame.Locator("text=/Vielen Dank|Thank you/i")
                            .WaitForAsync(new() { Timeout = 8000 });
                        checkoutCompleted = true;
                    }
                    catch (TimeoutException)
                    {
                        try
                        {
                            await page.WaitForSelectorAsync("#webPurchaseContainer", new()
                            {
                                State = WaitForSelectorState.Detached,
                                Timeout = 10000
                            });
                            checkoutCompleted = true;
                        }
                        catch (TimeoutException)
                        {
                            Debug.WriteLine($"[EPIC] Checkout did not finish for '{game.Name}'.");
                        }
                    }

                    if (!checkoutCompleted)
                    {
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
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[EPIC] Error in TryClaimAutomaticallyAsync: {ex.Message}");
                return false;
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
                        var cookies = await context.CookiesAsync();
                        if (cookies.Any(IsEpicSessionCookie))
                        {
                            Debug.WriteLine("[EPIC] Login successful.");
                            IsLoggedIn = true;
                            return true;
                        }

                        await Task.Delay(2000);
                    }

                    Debug.WriteLine("[EPIC] Login timed out before a session cookie was detected.");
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
                IsLoggedIn = cookies.Any(IsEpicSessionCookie);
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

        private static bool IsEpicSessionCookie(BrowserContextCookiesResult cookie) =>
            !string.IsNullOrWhiteSpace(cookie.Value)
            && (cookie.Name.Equals("EPIC_EG1", StringComparison.OrdinalIgnoreCase)
                || cookie.Name.Equals("EPIC_SESSION_AP", StringComparison.OrdinalIgnoreCase)
                || cookie.Name.Equals("EPIC_BEARER_TOKEN", StringComparison.OrdinalIgnoreCase)
                || cookie.Name.Equals("EPIC_SESSION", StringComparison.OrdinalIgnoreCase)
                || cookie.Name.Equals("EPIC_BEARER_TOKEN_PLAYED", StringComparison.OrdinalIgnoreCase));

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