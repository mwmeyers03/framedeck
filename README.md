# FrameDeck

An English Windows helper for RTX 30 series gamers. Runs locally without a service, account or telemetry. Independent of NVIDIA and the third-party project.

## Build

Download the source ZIP from GitHub, extract it, and run **build.cmd** on 64-bit Windows with .NET Framework 4.x. Open **FrameDeck.exe** as a standard user. The build uses Windows' Framework C# compiler. No third-party binary or mod is included.

## Version 3

**Auto 2x** is optional. On first launch, choose the drives to scan, check **Auto-install 2x for eligible single-player games** and accept the archive trust prompt once. You can also use the Auto 2x button later. The next scan runs immediately. Subsequent launches and rescans automatically install 2x on newly eligible titles, including games on newly connected selected drives. Search and display filters do not narrow this scope. The app never runs in the background after you close it.

The same file, game ID, mode, running process, protection and conflict checks apply to automatic and manual installs. Existing installations and manually removed games are skipped. To opt a removed game back in, install it manually. Turning automatic mode off leaves existing files alone. The app stores the approved archive path and skipped Steam IDs locally alongside drive preferences. Enable only if you trust the pinned archive and have permission to mod those games.

* **Drives** lists local fixed and removable drive letters. All are selected on first launch. Uncheck a failing drive before scanning. Remembering your selection saves only excluded letters under `%LOCALAPPDATA%\FrameDeck\exclude.txt`. Newly attached drives are included on the next launch unless their letter is excluded. Reopen Drives to pick up a disk attached while FrameDeck is running.
* The scan checks Steam's registered libraries, custom Steam folders at the root of each drive, and common Games, Epic, GOG, Xbox and Ubisoft folders. It does not crawl arbitrary personal directories. **Add library** adds another game parent folder for this session. Network shares, optical drives and directories linked through junctions are unsupported. Missing libraries and some games behind launcher permissions can remain undiscovered.
* **Ctrl+F** searches titles, Steam IDs, modes, features and drive letters. **Esc** clears filters. **F5** rescans. Use the filter for installed games, candidates, detected DLSS, blocked FG titles or cached entries.
* An existing installation displays its actual INI multiplier. Change it with **Apply** and use **Undo** to swap back to the previous setting. The game must be closed. The loader, six payload files, original install marker, configuration and eligibility checks must pass. Manual edits lock the control. These settings do not require the original ZIP.
* The details panel reads the last 512 KiB of the mod log for a matching executable. A runtime redirect means the runtime loaded. It cannot establish actual FPS or frame generation, and old logs can include previous sessions.

## Which option?

* **Super Resolution** works on RTX 30 in supported games. FrameDeck opens NVIDIA App and shows the per-game steps. NVIDIA App controls the actual override. Use preset K for the original DLSS 4 transformer where offered. If no override is available, use the in-game DLSS menu.
* **Frame Generation** on RTX 30 is experimental third-party code. It may cause crashes, visual artifacts or worse input response. Only use in permitted offline single-player games without anti-cheat. Do not use on protected, online or competitive titles. File checks cannot establish permission or safety. Never disable security protections for a mod.

## Library and mode checks

FrameDeck reads Steam's local library index, installed manifests and cached game metadata. It supports binary appinfo v41 and the v42 shard format. Search by title, App ID, mode or feature such as DLSS FG. The list can include demos and utilities. No accounts, network calls or Steam API credentials are required.

* Keep the Steam client drive selected to read cached modes and names. Libraries on excluded drives can appear as cached entries without inspecting their game files. Other launchers are inventory-only. Removable drives can be inventoried. Mod installs require a fixed local disk.
* **Offline likely** uses single-player categories and a cached Steam compatibility flag for offline play. These flags are hints, sometimes from Steam Deck or other platforms. They cannot detect the current game session, launcher activation requirements or every anti-cheat system. Some games still need a first online launch. The [007 First Light FAQ](https://ioi.dk/007firstlightgame/faq) explains its offline campaign and online features.
* Installation requires a reviewed Steam ID and rendering path, offline evidence, native FG components and a clean scan. Multiplayer, mixed-mode, unknown, incomplete, linked, conflicting and protected installs are blocked. A game appearing in the library does not imply support. SR means Super Resolution. FG means Frame Generation. Folder checks are limited to 8,000 directories per game.
* Compatibility references include the [Steam appinfo format](https://github.com/SteamDatabase/SteamAppInfo) and [Steam category list](https://github.com/BlueBoxWare/steamdb/blob/main/data/categories). A client update or stale cache can leave games unclassified.

## Optional mod

1. Close the game. Use only a copy you trust of [SM86 0.4.2 x64](https://github.com/sdli1995/dlssg_for_sm86/releases/tag/0.4.2). Leave the ZIP in Downloads or choose it in the app. SHA-256 must equal `492bbd0c8429af27cf74dabcd51f733c56993d0e2ccf176c503c19ef090b2133`. This identifies a specific build. It does not certify safety.
2. Select a game. **Add library** accepts a Steam library, steamapps or steamapps\common. Only reviewed layouts in FrameDeck.cs qualify for installs. Two existing Frame Generation libraries are required. A match does not confirm the game's menu, renderer, version or mod compatibility. The app rejects several common conflicts and anti-cheat markers. Do not remove those files to get around the check.
3. Choose **2x** first. Confirm the target folder and trust prompt. The app stages the package's version.dll, an English configuration and the six DLLs under dlssg_sm86. It leaves native Super Resolution alone. It never launches the game.
4. Start in DX12 as usual, enable Frame Generation if offered and compare input response. **Rescan** updates the short log summary. Runtime loading alone cannot verify generated frames.
5. Close the game, choose **Remove mod** and confirm. This moves the managed loader, configuration and data directory including logs to a dated FrameDeck-off folder next to the EXE. Backups use disk space. Keep them until satisfied. Remove before updating the game. Settings changes keep a one-step undo file inside the managed mod folder. A changed loader, missing EXE or incomplete install may need manual review.

[Official NVIDIA hardware support and overrides](https://www.nvidia.com/en-us/geforce/news/dlss-4-5-geforce-game-ready-driver/)
