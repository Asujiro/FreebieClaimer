using System.Diagnostics;
using System.IO;
using System.Text.Json;
using FreebieClaimer.Interfaces;
using FreebieClaimer.Models;
using FreebieClaimer.Utils;
using Microsoft.Playwright;

namespace FreebieClaimer.Stores;

/// <summary>Handles asset discovery, claiming, and login checks for Fab.</summary>
public class Fab : IGameStores
{
    private const string OwnedSelector = "h2:has-text('Saved in My Library')";
    private const string FreePriceSelector =
        "div.fabkit-Text--bold:has-text('Free'), div.fabkit-Text--bold:has-text('Kostenlos'), div.fabkit-Badge-label:has-text('-100%')";
    private const string BuyButtonSelector =
        "button.fabkit-Button--primary:has-text('Buy now'), button.fabkit-Button--primary:has-text('Add to My Library')";

    private readonly AppSettings _settings;
    private readonly string _userDataDir;
    private readonly string apiURL = "https://api.asujiro.com/fab/assets";

    public StoreType StoreType => StoreType.Fab;
    public bool IsLoggedIn { get; private set; }

    public Fab(AppSettings settings)
    {
        _settings = settings;
        _userDataDir = Path.Combine(StorageManager.GetAppDataDirectory(), "fab_user_data");
        Directory.CreateDirectory(_userDataDir);
    }

    // ------------------------------------------------------------------
    // Asset discovery
    // ------------------------------------------------------------------

    public async Task<List<GameInfo>> FetchFreeGamesAsync()
    {
        List<GameInfo> freeAssets = new List<GameInfo>();
        var candidates = new List<(string Title, string url)>();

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

                    candidates.Add((title, openUrl));
                }
            }

            foreach (var candidate in candidates)
            {
                freeAssets.Add(new GameInfo
                {
                    Store = StoreType,
                    Name = candidate.Title,
                    Url = candidate.url,
                    IsClaimed = false,
                });
            }

            return freeAssets;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Fab] Error fetching games: {ex}");
            throw;
        }
        finally
        {
            Debug.WriteLine($"[Fab] Fetched {freeAssets.Count} free games.");
        }
    }

    // ------------------------------------------------------------------
    // Claiming
    // ------------------------------------------------------------------

    public async Task<bool> ClaimGameAsync(GameInfo game)
    {
        if (game == null || string.IsNullOrWhiteSpace(game.Url))
            return false;

        return await RunClaimAsync(game, headless: true);
    }

    private async Task<bool> RunClaimAsync(GameInfo game, bool headless)
    {
        Debug.WriteLine($"[Fab] Starting claim for '{game.Name}' (headless={headless})");
        IBrowserContext? context = null;
        try
        {
            context = await BrowserUtils.OpenBrowserAsync(
                _settings.CustomBrowserPath,
                headless: headless,
                _settings.BrowserEngine,
                _userDataDir);

            var page = await BrowserUtils.GetCleanPageAsync(context);
            await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

            await EnsureEnglishAsync(page);

            await page.WaitForFunctionAsync(
                @"() => {
                    const owned = Array.from(document.querySelectorAll('h2'))
                        .some(h => h.innerText && h.innerText.toLowerCase().includes('saved in my library'));
                    if (owned) return true;
                    const el = document.querySelector('#license-select');
                    return el !== null && !el.innerText.includes('XXX');
                }",
                null,
                new PageWaitForFunctionOptions { Timeout = 15000 });

            if (await IsAlreadyInLibraryAsync(page))
            {
                Debug.WriteLine($"[Fab] '{game.Name}' is already in My Library.");
                game.IsClaimed = true;
                return true;
            }

            var licenseSelect = page.Locator("#license-select").First;
            if (await licenseSelect.CountAsync() > 0 && await licenseSelect.IsVisibleAsync())
            {
                string currentText = await licenseSelect.InnerTextAsync();
                if (!currentText.Contains("Professional", StringComparison.OrdinalIgnoreCase))
                {
                    await licenseSelect.ClickAsync();

                    var professionalOption = page
                        .Locator("ul[role='listbox'][aria-label='Select a license'] li[role='option'][aria-disabled='false']")
                        .Filter(new() { HasTextString = "Professional" })
                        .First;

                    await professionalOption.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

                    if (await professionalOption.Locator(FreePriceSelector).CountAsync() == 0)
                    {
                        Debug.WriteLine($"[Fab] Professional license for '{game.Name}' is not free, skipping.");
                        return false;
                    }

                    await professionalOption.ClickAsync();
                }
                else if (await licenseSelect.Locator(FreePriceSelector).CountAsync() == 0)
                {
                    Debug.WriteLine($"[Fab] Selected license for '{game.Name}' is not free, skipping.");
                    return false;
                }
            }

            var buyButton = page.Locator(BuyButtonSelector).First;
            await buyButton.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
            await buyButton.ScrollIntoViewIfNeededAsync();
            await buyButton.ClickAsync();

            var purchaseIframe = page.Locator("iframe[src*='/payment/web/purchase']").First;
            try
            {
                await purchaseIframe.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 10000 });

                var checkoutFrame = purchaseIframe.ContentFrame;
                var placeOrderButton = checkoutFrame
                    .Locator("button:has-text('Add to Library'), button:has-text('Place Order')")
                    .First;

                await placeOrderButton.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 20000 });
                await placeOrderButton.ClickAsync();

                var acceptButton = checkoutFrame
                    .Locator("section[role='dialog'] .eds-modal-footer button:has-text('I accept')")
                    .First;
                var captchaInFrame = checkoutFrame
                    .Locator("iframe[src*='hcaptcha'], iframe[src*='arkoselabs'], iframe[src*='funcaptcha'], iframe[src*='talon'], iframe[src*='challenges.cloudflare.com'], iframe[title*='hCaptcha'], iframe[title*='challenge'], iframe[id*='talon']")
                    .First;

                bool iframeClosed = false;
                bool acceptClicked = false;
                bool captchaPrompted = false;
                int maxChecks = headless ? 16 : 360;

                for (int i = 0; i < maxChecks; i++)
                {
                    if (page.IsClosed)
                        return false;

                    if (await purchaseIframe.CountAsync() == 0)
                    {
                        iframeClosed = true;
                        break;
                    }

                    if (!acceptClicked && await acceptButton.CountAsync() > 0 && await acceptButton.IsVisibleAsync())
                    {
                        await acceptButton.ClickAsync();
                        acceptClicked = true;
                    }

                    if (await captchaInFrame.CountAsync() > 0 && await captchaInFrame.IsVisibleAsync())
                    {
                        if (headless)
                        {
                            Debug.WriteLine($"[Fab] CAPTCHA detected in headless mode for '{game.Name}', retrying visibly.");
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

                if (!iframeClosed)
                {
                    if (headless)
                    {
                        Debug.WriteLine($"[Fab] Checkout did not finish in headless mode for '{game.Name}', retrying visibly.");
                        await BrowserUtils.CloseBrowserAsync(context);
                        context = null;
                        return await RunClaimAsync(game, headless: false);
                    }

                    Debug.WriteLine($"[Fab] Checkout iframe did not close in time for '{game.Name}'.");
                    game.IsClaimed = false;
                    return false;
                }
            }
            catch (TimeoutException)
            {
                Debug.WriteLine("[Fab] No payment iframe appeared; checking direct library confirmation.");
            }

            try
            {
                await page.Locator(OwnedSelector)
                    .First
                    .WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 8000 });
            }
            catch (TimeoutException)
            {
                await page.GotoAsync(game.Url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator(OwnedSelector)
                    .First
                    .WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 8000 });
            }

            Debug.WriteLine($"[Fab] Successfully claimed '{game.Name}'.");
            game.IsClaimed = true;
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Fab] Claim error for '{game.Name}': {ex.Message}");
            game.IsClaimed = false;
            return false;
        }
        finally
        {
            if (context is not null)
                await BrowserUtils.CloseBrowserAsync(context);
        }
    }

    // ------------------------------------------------------------------
    // Login
    // ------------------------------------------------------------------

    public async Task<bool> LoginAsync()
    {
        IBrowserContext? context = null;
        try
        {
            if (await IsLoggedInAsync())
            {
                Debug.WriteLine("[Fab] Existing login session detected.");
                return true;
            }

            context = await BrowserUtils.OpenBrowserAsync(
                _settings.CustomBrowserPath,
                headless: false,
                _settings.BrowserEngine,
                _userDataDir);

            var page = await BrowserUtils.GetCleanPageAsync(context);
            await page.GotoAsync("https://www.fab.com/login", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

            for (int i = 0; i < 180; i++)
            {
                if (page.IsClosed)
                    break;

                await Task.Delay(2000);

                if (page.IsClosed)
                    break;

                var cookies = await context.CookiesAsync();
                bool backOnFab = Uri.TryCreate(page.Url, UriKind.Absolute, out var uri)
                    && uri.Host.EndsWith("fab.com", StringComparison.OrdinalIgnoreCase)
                    && !uri.AbsolutePath.Contains("/login", StringComparison.OrdinalIgnoreCase)
                    && !uri.AbsolutePath.Contains("/social/complete", StringComparison.OrdinalIgnoreCase);

                if (backOnFab && HasFabSessionCookie(cookies) && HasEpicSessionCookie(cookies))
                {
                    await Task.Delay(2000);
                    Debug.WriteLine("[Fab] Login successful.");
                    IsLoggedIn = true;
                    return true;
                }
            }

            Debug.WriteLine("[Fab] Login timed out or browser was closed before login completed.");
            IsLoggedIn = false;
            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Fab] Error in LoginAsync: {ex.Message}");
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

            var cookies = await context.CookiesAsync();
            if (!HasFabSessionCookie(cookies))
            {
                Debug.WriteLine("[Fab] IsLoggedIn: false (no fab_sessionid cookie).");
                IsLoggedIn = false;
                return false;
            }

            var page = await BrowserUtils.GetCleanPageAsync(context);
            await page.GotoAsync("https://www.fab.com", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

            await page.Locator("button:has(i.edsicon-globe)").First
                .WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });

            bool signInVisible = await IsSignInVisibleAsync(page);
            IsLoggedIn = !signInVisible;
            Debug.WriteLine(IsLoggedIn
                ? "[Fab] IsLoggedIn: true."
                : "[Fab] IsLoggedIn: false (Sign In button visible).");
            return IsLoggedIn;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Fab] IsLoggedIn error: {ex.Message}");
            IsLoggedIn = false;
            return false;
        }
        finally
        {
            if (context is not null)
                await BrowserUtils.CloseBrowserAsync(context);
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static async Task EnsureEnglishAsync(IPage page)
    {
        var globeBtn = page.Locator("button:has(i.edsicon-globe)").First;
        try
        {
            await globeBtn.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 10000 });
        }
        catch (TimeoutException)
        {
            Debug.WriteLine("[Fab] Language button did not appear within 10s.");
            return;
        }

        string? docLang = await page.Locator("html").GetAttributeAsync("lang");
        if (!string.IsNullOrEmpty(docLang) && docLang.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            return;

        await globeBtn.HoverAsync();
        var englishOption = page.Locator("button[role='menuitemradio'][lang='en']").First;
        await englishOption.WaitForAsync(new() { State = WaitForSelectorState.Visible, Timeout = 5000 });

        if (await englishOption.GetAttributeAsync("aria-checked") != "true")
        {
            await englishOption.ClickAsync();
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        }
    }

    private static async Task<bool> IsAlreadyInLibraryAsync(IPage page)
    {
        var ownedHeading = page.Locator(OwnedSelector).First;
        return await ownedHeading.CountAsync() > 0 && await ownedHeading.IsVisibleAsync();
    }

    private static async Task<bool> IsSignInVisibleAsync(IPage page)
    {
        var signIn = page.Locator("a[href*='/login'], button:has-text('Sign in'), a:has-text('Sign in'), button:has-text('Sign In'), a:has-text('Sign In'), button:has-text('Anmelden'), a:has-text('Anmelden')").First;
        return await signIn.CountAsync() > 0 && await signIn.IsVisibleAsync();
    }

    private static bool HasEpicSessionCookie(IReadOnlyList<BrowserContextCookiesResult> cookies)
    {
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return cookies.Any(c =>
            !string.IsNullOrWhiteSpace(c.Value) &&
            (c.Expires <= 0 || c.Expires > nowUnix) &&
            (c.Name.Equals("EPIC_EG1", StringComparison.OrdinalIgnoreCase) ||
             c.Name.Equals("EPIC_SESSION_AP", StringComparison.OrdinalIgnoreCase) ||
             c.Name.Equals("EPIC_BEARER_TOKEN", StringComparison.OrdinalIgnoreCase) ||
             c.Name.Equals("EPIC_SESSION", StringComparison.OrdinalIgnoreCase) ||
             c.Name.Equals("EPIC_BEARER_TOKEN_PLAYED", StringComparison.OrdinalIgnoreCase)));
    }

    private static bool HasFabSessionCookie(IReadOnlyList<BrowserContextCookiesResult> cookies)
    {
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return cookies.Any(c =>
            !string.IsNullOrWhiteSpace(c.Value) &&
            (c.Expires <= 0 || c.Expires > nowUnix) &&
            c.Domain.Contains("fab.com", StringComparison.OrdinalIgnoreCase) &&
            (c.Name.Equals("fab_sessionid", StringComparison.OrdinalIgnoreCase) ||
             c.Name.Equals("sessionid", StringComparison.OrdinalIgnoreCase)));
    }
}
