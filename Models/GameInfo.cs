using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FreebieClaimer.Models
{
    public enum StoreType
    {
        EpicGames,
        Gog,
        Luna,
        Steam,
        Fab,
    }

    public enum SubStoreType
    {
        Other,
        Luna,
        Ubisoft,
        Gog,
        Ea,
        Epic
    }

    public class GameInfo : INotifyPropertyChanged
    {
        private bool _isClaimed;

        public event PropertyChangedEventHandler? PropertyChanged;

        public StoreType Store { get; set; }
        public SubStoreType SubStore { get; set; } = SubStoreType.Other;
        public string Name { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;

        public bool IsClaimed
        {
            get => _isClaimed;
            set
            {
                if (_isClaimed == value) return;
                _isClaimed = value;
                OnPropertyChanged();
            }
        }

        public string StoreName => Store switch
        {
            StoreType.EpicGames => "Epic Games",
            StoreType.Gog => "GOG",
            StoreType.Luna => "Amazon Luna",
            StoreType.Steam => "Steam",
            StoreType.Fab => "Fab",
            _ => Store.ToString()
        };

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
