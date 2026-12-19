# Freebie Claimer

A cross-platform desktop application for automatically claiming free games and assets from Epic Games, Steam, GOG, Amazon Luna, and Fab.

## Features

- Cross-platform support (Windows, Linux, macOS)
- Automatic game discovery from major gaming stores
- Automated game claiming with browser automation
- Persistent login sessions
- Tray icon support
- Customizable settings

## Requirements

- A supported web browser (Chrome, Chromium, or Firefox) for automated tasks
- .NET 10 SDK when building from source (not needed for the Linux AppImage)

## Installation

### Windows

1. Download `FreebieClaimer-Setup.exe` from the latest GitHub Release
2. Run the installer
3. Launch the application

### Linux

Download the latest `FreebieClaimer-x86_64.AppImage`, make it executable, and
run it. The AppImage bundles the application and .NET runtime; a supported host
browser (Chrome, Chromium, Firefox, or a compatible browser) is still required
for automated tasks.

```bash
chmod +x FreebieClaimer-x86_64.AppImage
./FreebieClaimer-x86_64.AppImage
```

### macOS

Build from source using the .NET 10 SDK and run with `dotnet`.

## Usage

1. Launch the application
2. Select your preferred browser when prompted
3. The application will automatically check for free games on startup (if enabled in settings)
4. Click "Search" to manually refresh game listings
5. Click "Claim" to attempt automatic claiming of available games

## Building from Source

```bash
dotnet restore
dotnet build -c Release
```

On Linux x86_64, install the .NET 10 SDK and `appimagetool`, then build a
self-contained AppImage with:

```bash
./packaging/build-linux.sh
```

## Roadmap

Planned features and improvements:

- [x] **Fab support** – Discover and claim limited-time free assets from Epic's Fab marketplace
- [ ] **GOG API updates** – Improve game discovery and claiming using APIs where possible instead of browser scraping
- [ ] **Sorting & filtering** – Sort and filter the game list (e.g. by store, status, or title)
- [x] **Per-store toggles** – Enable or disable individual stores during fetching in settings

## License

This project is licensed under the MIT License.