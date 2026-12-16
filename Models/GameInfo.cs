using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FreebieClaimer.Models
{
    public enum StoreType
    {
        EpicGames,
        Gog,
        AmazonPrime,
        Steam
    }

    public class GameInfo : INotifyPropertyChanged
    {
        private StoreType _store;
        private string _name = string.Empty;
        private string _url = string.Empty;
        private bool _isClaimed;

        public event PropertyChangedEventHandler? PropertyChanged;

        public StoreType Store
        {
            get => _store;
            set
            {
                if (_store == value) return;
                _store = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StoreName));
            }
        }

        public string Name
        {
            get => _name;
            set
            {
                if (_name == value) return;
                _name = value;
                OnPropertyChanged();
            }
        }

        public string Url
        {
            get => _url;
            set
            {
                if (_url == value) return;
                _url = value;
                OnPropertyChanged();
            }
        }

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
            StoreType.Gog => "GOG.com",
            StoreType.AmazonPrime => "Twitch Prime",
            StoreType.Steam => "Steam",
            _ => Store.ToString()
        };

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
