using System;
using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

namespace FreebieClaimer.Utils;

internal sealed record UpdateInfo(string LatestVersion, string ReleaseUrl);

internal static class UpdateChecker
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/Asujiro/FreebieClaimer/releases/latest";
    private const string FallbackReleasesUrl = "https://github.com/Asujiro/FreebieClaimer/releases/latest";

    public static string CurrentVersion
    {
        get
        {
            string? raw = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;

            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            int plusIndex = raw.IndexOf('+');
            return plusIndex >= 0 ? raw[..plusIndex].Trim() : raw.Trim();
        }
    }

    public static async Task<UpdateInfo?> CheckForUpdateAsync()
    {
        string current = CurrentVersion;

        // Release builds embed the GitHub release tag (e.g. "v2026.12.22-abc1234").
        // Skip local dev builds ("1.0.0") so the banner does not trigger during development.
        if (string.IsNullOrWhiteSpace(current) || !current.StartsWith('v'))
            return null;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var response = await HttpUtils.Client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return null;

            string json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string latestTag = root.TryGetProperty("tag_name", out var tagEl)
                ? tagEl.GetString()?.Trim() ?? string.Empty
                : string.Empty;

            if (string.IsNullOrWhiteSpace(latestTag)
                || string.Equals(latestTag, current, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string releaseUrl = root.TryGetProperty("html_url", out var urlEl)
                ? urlEl.GetString() ?? FallbackReleasesUrl
                : FallbackReleasesUrl;

            return new UpdateInfo(latestTag, releaseUrl);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[UpdateChecker] Failed to check for updates: {ex.Message}");
            return null;
        }
    }
}
