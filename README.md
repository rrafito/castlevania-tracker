# Castlevania Tracker

Unofficial desktop progress tracker for **Castlevania: Belmont's Curse** (Windows), inspired by the Hyrule Tracker.

- **What to do?** — what you can reach right now with your current abilities, region by region, with a zoomed map, how to get each item, requirements and rewards.
- **Save sync** — reads your save file and updates the checklist, map and What to do? every time the game saves.
- **Live location (optional mod)** — a small BepInEx 6 plugin that reports your current room, so the map follows you between rooms and regions.
- Desktop app with a persistent sidebar, Ctrl+K search, keyboard shortcuts and an "always on top" mode.

> ⚠️ **Not affiliated with, endorsed by or sponsored by atma.gg, Konami or anyone involved with the game.**
> This repository contains **only original code**. It does **not** include any guide content, text, images, maps or styling from [atma.gg](https://atma.gg/castlevania-belmonts-curse), nor any game files or assets. See [NOTICE.md](NOTICE.md).

## What's in this repo

| Folder | What it is |
|---|---|
| `app/` | Windows desktop app (C#, Win32 + WebView2) and its local server |
| `web/` | The tracker UI: What to do?, app shell, save reader, live map layer |
| `mod/` | `CVLiveTracker` — BepInEx 6 (IL2CPP) plugin for live room tracking |
| `tools/` | Scripts that prepare a local guide copy for the tracker, plus a Python dev server |
| `installer/` | NSIS script for the Windows installer |

## Guide data is not included

The tracker UI is designed to sit on top of the atma.gg Belmont's Curse guide. That content belongs to atma.gg and **is not distributed here**. To build the full app you need your own local copy for personal use, placed at:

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

Do not redistribute the generated `cv-wtd-data.js`, `cv-shell-data.js` or the site copy.

## Building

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

See [`mod/INSTALAR-MOD.txt`](mod/INSTALAR-MOD.txt) (Spanish). The mod only reads game state; it never writes to your save. Use at your own risk — it is experimental and an earlier version crashed the game on load.

## License

The code in this repository is MIT-licensed ([LICENSE](LICENSE)). The license covers **only** the original code here — not atma.gg content, not game assets, not trademarks.
