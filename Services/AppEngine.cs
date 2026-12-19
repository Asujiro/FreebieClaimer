using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using AngleSharp.Common;
using FreebieClaimer.Interfaces;
using FreebieClaimer.Models;
using FreebieClaimer.Stores;
using FreebieClaimer.Utils;

namespace FreebieClaimer.Services
{
    internal class AppEngine
    {
        public AppSettings Settings { get; private set; } = new();
        public ObservableCollection<GameInfo> AllGames { get; private set; } = new();

        private readonly List<IGameStores> _stores;
        public IReadOnlyList<IGameStores> Stores => _stores;
        public event EventHandler<bool>? IsBusyChanged;
        public event EventHandler<string>? StatusChanged;
        public bool IsBusy { get; private set; }
        public AppEngine(AppSettings settings)
        {
            Settings = settings;
            var gogStore = new GogStore(Settings);
            _stores = new List<IGameStores>
            {
                new SteamStore(Settings),
                new EpicGamesStore(Settings),
                gogStore,
                new Luna(Settings, gogStore),
                new Fab(Settings)
            };
        }

        public async Task InitializeAsync(Func<GameInfo, Task<bool>>? confirmEpicClaimAsync = null)
        {
            try
            {
                SetStatus("Checking store sessions...");
                await checkIfLoggedin();

                SetStatus("Loading saved games...");
                var loadedGames = await StorageManager.LoadGamesAsync();

                foreach (var game in loadedGames)
                {
                    AllGames.Add(game);
                }

                if (Settings.AutoSearchOnStartup)
                {
                    Debug.WriteLine("Scanning stores on startup");
                    await SyncAllStoresAsync();
                }
                else
                {
                    SetStatus("Startup scan disabled in settings.");
                }

                if (Settings.AutoClaimEnabled)
                {
                    var pendingGames = AllGames.Where(g => !g.IsClaimed).ToList();
                    await ClaimAllAvailableGamesAsync(pendingGames, confirmEpicClaimAsync);
                    await StorageManager.SaveGamesAsync(AllGames.ToList());
                    Debug.WriteLine("Saved games.");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error during initialization: {ex.Message}");
                throw;
            }
        }

        public async Task checkIfLoggedin()
        {
            SetBusy(true);
            try
            {
                var enabledStores = _stores.Where(s => Settings.IsStoreEnabled(s.StoreType)).ToList();
                for (int i = 0; i < enabledStores.Count; i++)
                {
                    var store = enabledStores[i];
                    SetStatus($"Checking login: {GetStoreDisplayName(store.StoreType)} ({i + 1}/{enabledStores.Count})...");
                    await store.IsLoggedInAsync();
                    if (!store.IsLoggedIn)
                    {
                        Debug.WriteLine($"⚠️ Not logged in to {store.StoreType}. Please log in.");
                    }
                    else
                    {
                        Debug.WriteLine($"✅ Logged in to {store.StoreType}.");
                    }
                }
            }
            finally
            {
                SetBusy(false);
            }

        }

        public async Task<List<StoreType>> SyncAllStoresAsync()
        {
            List<GameInfo> currentlyAvailableGames = new List<GameInfo>();
            List<StoreType> failedStores = new List<StoreType>();

            SetBusy(true);
            try
            {
                var enabledStores = _stores.Where(s => Settings.IsStoreEnabled(s.StoreType)).ToList();
                for (int i = 0; i < enabledStores.Count; i++)
                {
                    var store = enabledStores[i];
                    SetStatus($"Scanning {GetStoreDisplayName(store.StoreType)} ({i + 1}/{enabledStores.Count})...");
                    try
                    {
                        var storeGames = await store.FetchFreeGamesAsync();
                        currentlyAvailableGames.AddRange(storeGames);
                        SetStatus($"{GetStoreDisplayName(store.StoreType)}: found {storeGames.Count} games.");
                    }
                    catch (Exception ex)
                    {
                        failedStores.Add(store.StoreType);
                        Debug.WriteLine($"[{store.StoreType}] Scan failed: {ex}");
                    }
                }

                // Preserve claim status across refreshes by matching each store/game pair.
                var existingClaimedStatus = AllGames
                    .GroupBy(g => $"{g.StoreName}_{g.Name}", StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Any(g => g.IsClaimed),
                        StringComparer.OrdinalIgnoreCase);

                AllGames.Clear();
                foreach (var game in currentlyAvailableGames)
                {
                    AllGames.Add(game);
                }

                foreach (var game in AllGames)
                {
                    string key = $"{game.StoreName}_{game.Name}";
                    if (existingClaimedStatus.TryGetValue(key, out bool wasClaimed))
                    {
                        game.IsClaimed = wasClaimed;
                    }
                }

                await StorageManager.SaveGamesAsync(AllGames.ToList());
                SetStatus($"Scan complete: found {AllGames.Count} games.");
                return failedStores;
            }
            finally
            {
                SetBusy(false);
            }

        }

        public async Task ClaimAllAvailableGamesAsync(
            List<GameInfo> gamesToClaim,
            Func<GameInfo, Task<bool>>? confirmEpicClaimAsync = null)
        {
            SetBusy(true);
            var epicGamesNotClaimed = new List<string>();
            try
            {
                for (int i = 0; i < gamesToClaim.Count; i++)
                {
                    var game = gamesToClaim[i];
                    SetStatus($"Claiming {i + 1}/{gamesToClaim.Count}: {game.Name}");

                    if (!Settings.IsStoreEnabled(game.Store))
                    {
                        SetStatus($"Skipping {game.Name}: {game.StoreName} is disabled in settings.");
                        continue;
                    }

                    if (game.Store is StoreType.EpicGames or StoreType.Fab)
                    {
                        StoreClaimMode claimMode = game.Store == StoreType.Fab
                            ? Settings.FabClaimMode
                            : Settings.EpicClaimMode;

                        if (claimMode == StoreClaimMode.ScanOnly)
                        {
                            SetStatus($"Skipping {game.Name}: {game.StoreName} is set to scan only.");
                            continue;
                        }

                        bool claimed;
                        if (claimMode == StoreClaimMode.OpenInBrowser)
                        {
                            claimed = confirmEpicClaimAsync is not null && await confirmEpicClaimAsync(game);
                        }
                        else
                        {
                            var targetStore = _stores.FirstOrDefault(s => s.StoreType == game.Store);
                            if (targetStore is null || !targetStore.IsLoggedIn)
                            {
                                SetStatus($"Skipping {game.Name}: not logged in to {game.StoreName}.");
                                continue;
                            }

                            claimed = await targetStore.ClaimGameAsync(game);

                            if (!claimed && game.Store == StoreType.EpicGames && confirmEpicClaimAsync is not null)
                            {
                                claimed = await confirmEpicClaimAsync(game);
                            }
                        }

                        if (claimed)
                        {
                            game.IsClaimed = true;
                            await StorageManager.SaveGamesAsync(AllGames.ToList());
                            Debug.WriteLine($"✅ Claimed: {game.Name} ({game.StoreName})");
                        }
                        else
                        {
                            game.IsClaimed = false;
                            epicGamesNotClaimed.Add(game.Name);
                            Debug.WriteLine($"❌ {game.StoreName} claim did not complete: {game.Name}");
                        }

                        continue;
                    }

                    var store = _stores.FirstOrDefault(s => s.StoreType == game.Store);
                    if (store != null && store.IsLoggedIn)
                    {
                        bool claimResult = await store.ClaimGameAsync(game);
                        if (claimResult)
                        {
                            game.IsClaimed = true;
                            await StorageManager.SaveGamesAsync(AllGames.ToList());
                            Debug.WriteLine($"✅ Successfully claimed: {game.Name} ({game.StoreName})");
                        }
                        else
                        {
                            Debug.WriteLine($"❌ Error claiming: {game.Name} ({game.StoreName})");
                        }
                    }
                    else
                    {
                        SetStatus($"Skipping {game.Name}: not logged in to {game.StoreName}.");
                    }
                }
                await StorageManager.SaveGamesAsync(AllGames.ToList());
                SetStatus(epicGamesNotClaimed.Count == 0
                    ? "Claiming complete."
                    : $"Claiming complete. Not claimed: {string.Join(", ", epicGamesNotClaimed)}.");
            }
            finally
            {
                SetBusy(false);
            }


        }

        public async Task LoginToStoreAsync(StoreType targetStore)
        {
            var store = _stores.FirstOrDefault(s => s.StoreType == targetStore);
            SetBusy(true);
            try
            {
                if (store != null)
                {
                    SetStatus($"Logging in to {GetStoreDisplayName(store.StoreType)}...");
                    bool loginResult = await store.LoginAsync();
                    if (loginResult)
                    {
                        Debug.WriteLine($"✅ Successfully logged in to {store.StoreType}.");

                    }
                    else
                    {
                        Debug.WriteLine($"❌ Error logging in to {store.StoreType}.");
                    }
                    SetStatus(loginResult
                        ? $"Logged in to {GetStoreDisplayName(store.StoreType)}."
                        : $"Login to {GetStoreDisplayName(store.StoreType)} failed.");
                }
                else
                {
                    Debug.WriteLine($"⚠️ Store '{targetStore}' not found.");
                }
            }
            finally
            {
                SetBusy(false);
            }

        }
        private void SetBusy(bool busy)
        {
            IsBusy = busy;
            IsBusyChanged?.Invoke(this, busy);
        }

        private void SetStatus(string status)
        {
            StatusChanged?.Invoke(this, status);
        }

        private static string GetStoreDisplayName(StoreType storeType) =>
            storeType == StoreType.Luna ? "Amazon Luna" : storeType.ToString();
    }
}
