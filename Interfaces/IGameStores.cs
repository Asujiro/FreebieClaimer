using System;
using System.Collections.Generic;
using System.Text;
using FreebieClaimer.Models;

namespace FreebieClaimer.Interfaces
{
    public interface IGameStores
    {
        StoreType StoreType { get; }
        bool IsLoggedIn { get;  }

        
        Task<List<GameInfo>> FetchFreeGamesAsync();
        Task<bool> ClaimGameAsync(GameInfo game);
        Task<bool> LoginAsync();
        Task<bool> IsLoggedInAsync();

    }
}
