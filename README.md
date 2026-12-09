# Castlevania Tracker

Unofficial desktop progress tracker for **Castlevania: Belmont's Curse** (Windows).

- **What to do?** — what you can reach right now with your current abilities, region by region, with a zoomed map, how to get each item, requirements and rewards.
- **Save sync** — reads your save file and updates the checklist, map and What to do? every time the game saves.
- **Live location (optional mod)** — a small BepInEx 6 plugin that reports your current room, so the map follows you between rooms and regions and marks what you picked up when you save or go through a door.
- Desktop app with a persistent sidebar, Ctrl+K search, keyboard shortcuts and an "always on top" mode.

Built for game version **1.1.4**.

## Credits

**Guide content by [atma.gg](https://atma.gg/castlevania-belmonts-curse), used with permission.** The interactive map, completion checklist, database pages, item and boss data, map art and icons all come from the atma.gg guide. Please visit and support them.

Tracker, *What to do?*, save reading, live sync, desktop app and the CVLiveTracker mod by [rrafito](https://github.com/rrafito).

> Not affiliated with Konami. *Castlevania* is a trademark of Konami Digital Entertainment. See [NOTICE.md](NOTICE.md).

## Download

Get the installer from [**Releases**](https://github.com/rrafito/castlevania-tracker/releases/latest) (Windows 10/11, x64).

1. Close the game and run `Castlevania-Tracker-Setup-x.y.z.exe`.
2. Optional: keep **"Copy the mod to the game"** checked and choose your game folder (the one with the game's `.exe` and the `BepInEx` folder). You need [BepInEx 6.0.0-be.793 (IL2CPP)](https://builds.bepinex.dev/projects/bepinex_be) installed in the game first.
3. Open **Castlevania Tracker**. Your save is found automatically.

Found a bug or have an idea? [Open an issue](https://github.com/rrafito/castlevania-tracker/issues/new).

## What's in this repo

| Folder | What it is |
|---|---|
| `app/` | Windows desktop app (C#, Win32 + WebView2) and its local server |
| `web/` | The tracker UI: What to do?, app shell, save reader, live map layer |
| `mod/` | `CVLiveTracker` — BepInEx 6 (IL2CPP) plugin for live room tracking |
| `tools/` | Scripts that prepare a local guide copy for the tracker, plus a Python dev server |
| `installer/` | NSIS script for the Windows installer |

## Building from source

This repository contains only the tracker's own code. The guide content is shipped inside the installer (with atma.gg's permission) but is not part of the source tree. To build the full app from source you need a local copy of the guide, placed at:

```
site/castlevania-belmonts-curse/
```

Then:

```bash
python tools/install_wtd.py .   # adds the tracker pages and menu links to your local copy
python tools/build_wtd.py .     # generates the tracker data from your local copy
python tools/build_shell.py .   # generates the app menu / search index
```

(Run them with the folder that contains `castlevania-belmonts-curse/`.) Copy `web/assets/*` into `castlevania-belmonts-curse/assets/` and `web/app/` into `castlevania-belmonts-curse/app/` first.

### Compiling

Requirements: .NET 8 SDK, Python 3, NSIS 3 (for the installer).

```bash
# desktop app
dotnet publish app/win -c Release

# live-location mod (BepInEx 6.0.0-be.793, IL2CPP)
dotnet build mod/src -c Release
```

Installer: put `CVTracker.exe`, `app.ico`, `LEEME.txt`, the `site/` folder and the `mod/` folder in `installer/stage/`, then run `makensis installer/installer.nsi`.

Dev server without the desktop app: `python tools/servidor.py` (serves the site and reads saves from `%USERPROFILE%\AppData\LocalLow\KONAMI\Castlevania Belmont's Curse`).

## Privacy

Everything runs locally. The app reads your save folder and listens only on `127.0.0.1`; nothing is sent anywhere. Your progress is stored in `%LOCALAPPDATA%\CVBelmontsCurseTracker\`.

## The mod

See [`mod/INSTALAR-MOD.txt`](mod/INSTALAR-MOD.txt) (Spanish). The mod only reads game state; it never writes to your save. It is experimental: use it at your own risk.

## License

The code in this repository is MIT-licensed ([LICENSE](LICENSE)). The license covers **only** the original code here — not atma.gg content (used with permission, all rights theirs), not game assets, not trademarks.
