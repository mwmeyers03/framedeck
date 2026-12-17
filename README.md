# FrameDeck

An English Windows helper for RTX 30 series gamers. Runs locally without a service, account or telemetry. Independent of NVIDIA and the third-party project.

## Build

Download the source ZIP from GitHub, extract it, and run **build.cmd** on 64-bit Windows with .NET Framework 4.x. Open **FrameDeck.exe** as a standard user. The build uses Windows' Framework C# compiler. No third-party binary or mod is included.

## Version 6 · Neural setup and quiet play

**Neural setup** is a separate opt-in for FrameDeck-managed RTX Encore games. Close games before enabling it. On a scan, eligible offline games with recognized native DLSS Super Resolution and Frame Generation files get the following setup.

* FrameDeck caches the [Neural Rendering 310.9.16 archive linked by Encore](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/README.md) and verifies the archive and extracted runtime against pinned SHA-256 hashes. Allow about 254 MiB per game and one cached copy. An unrelated file at the destination is left alone. This adds no loader to games using only LSFG.
* On the first setup, FrameDeck saves the original settings beside the loader as `FrameDeck-before-NR.jsonc`, hides the opening menu and stats, and requests SR preset K for the RTX 30 profile on recognized 310.2+ libraries in the 310 series. Custom preset choices are preserved. [NVIDIA explains why K is a useful RTX 30 default](https://www.nvidia.com/en-us/geforce/news/nvidia-app-dlss-4-5-dynamic-multi-frame-generation-available-now/). This request applies through Encore. The driver or game can pick another model. Check **Live results / Compare NR** for any reported preset.
* **Insert** opens or closes the Encore menu. **Ctrl + Alt + O** toggles the performance panel. **Ctrl + Alt + N** toggles Neural Rendering. These are defaults. The library displays saved stats and NR keys. **Minimize to tray** hides FrameDeck. Click its tray icon or reopen the executable to return. Right-click to exit. No startup task or service is installed. After selecting drives, the optional `--primary-tray` switch starts with just the primary Steam library, without running setup. Use **Rescan** for all selected drives.
* [Neural Rendering](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/NEURAL-RENDERING.md) changes the appearance of the reconstructed image and uses GPU time. Installing the runtime leaves the effect off by default. The game may need to prepare the model at launch. Having a file on disk does not establish that the feature is working.

### Should I turn NR on?

1. Keep FrameDeck open or in its tray with Neural setup on. Play offline with DLSS and frame generation active. Choose a repeatable scene and stay in the game for about 40 seconds. Only live, recognized NR states contribute to a comparison.
2. At the first chime or tray notice, press **Ctrl + Alt + N** once. Stay in the same scene and keep the same settings for about 40 seconds. On the second notice, check the verdict. Toggle back if desired. FrameDeck never sends keystrokes to a game.
3. **Live results / Compare NR** shows real FPS, 1% lows, P99 frame time and estimated output. **Retest NR** starts over. Only the final summary is saved under `%LOCALAPPDATA%\FrameDeck\Benchmarks`. Focus changes reset an unfinished pass. A changed process, resolution, reported SR preset or FG mode starts a new pair. Finish both passes within four minutes. Results depend on scene similarity and logging. Image quality is subjective.

The high-refresh heuristic requires estimated output at least 95% of target, real FPS at least one quarter of target and at least 60 for a 60+ Hz screen, at most 10% real FPS loss, and at most 15% lower 1% lows with a 40 FPS floor at high refresh. It also rejects P99 degradation over 20%. The target comes from the NVIDIA display query with 240 Hz fallback. Historical advice uses 30-second intervals of continuous generated frames and a 10% headroom allowance. Earlier logs may span different settings. Only a live pair measures both NR states.

Turning off Neural setup pauses installation and comparison. If you want to undo the initial preferences, close the game first, preserve later edits, and copy the saved JSONC back over `rtx-encore.jsonc`. **Remove mod** archives FrameDeck's NR file with the mod if its hash still matches. Previously supplied runtimes stay in place.

## Auto setup

Enable **Auto setup** once with the trusted Encore ZIP. FrameDeck makes a choice for each verified game on startup and on **Rescan**. Library setup runs only during scans. Check the selected drives first.

* **Encore Dynamic** takes priority for reviewed offline Steam layouts with an eligible DLSS-G and Streamline pair. An existing managed LSFG rule can be retired during this switch. Enable DLSS Frame Generation in game and leave Smooth Motion off. Check **Live results / Compare NR** during play for activation, render input, display output, multiplier and estimated FPS. A lower input resolution is normal with upscaling. Neural Rendering is a separate, optional effect.
* **Runtime upgrade** currently covers one exact original nine-file set for Forgive Me Father 2 on Steam. FrameDeck downloads the [NVIDIA Streamline 2.14.16 SDK](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.16) from GitHub if missing, checks archive and DLL hashes, saves the originals in `%LOCALAPPDATA%\FrameDeck\RuntimeBackups` and replaces the matched set. This is experimental. A file match cannot guarantee gameplay compatibility. Keep the backup. Close the game and select **Restore originals** before updating, verifying files or uninstalling the game. Recovery refuses to overwrite unrelated changes. DLL swaps cannot add missing game integration.
* **LSFG Adaptive** uses a separate full-path profile when the rendering executable is unambiguous and no protected launcher or conflicting generator is detected. Requires Lossless Scaling with saved settings. Auto setup may ask the running utility to exit normally and restart it to load changes. Turn off in-game generation for these profiles. Keep Lossless Scaling running and play windowed or borderless where external capture is permitted.
* **Skip or keep** covers excluded drives, protected or uncertain installations, existing SM86 installations and custom profiles. Automatic game modifications require offline evidence. LSFG works externally and has separate compatibility requirements. For an installed Encore title that fails in play, exit the game and choose **LSFG Adaptive** to switch on eligible setups. FrameDeck does not infer failure from a temporary menu state. **Resume auto** clears a manual pause and rescans. A settings or profile backup is local to the computer.

## Library status

Use the **Encore installed** and **LSFG profiles** filters to see which route is configured. Full-path Auto Scale filters are read from Lossless Scaling. The app can show matching cached Steam titles and named FrameDeck profiles for Epic, GOG, Twitch and Ubisoft without touching an excluded game drive. Cached entries confirm a profile exists. They do not confirm a current installation or runtime performance.

A fixed multiplier option in the SM86 menu is a configuration choice. It cannot certify that the game supports that multiplier or dynamic changes. FrameDeck checks for a reviewed executable, offline evidence, suitable versions of the native DLSS-G and Streamline files, and potential conflicts before offering Encore Dynamic.

For **Expedition 33** using Ultimate ASI Loader, ClairObscurFix and UE4SS, and **FFVII Rebirth** with UE4SS, **Add Encore alongside** is available on recognized layouts after a separate confirmation. Automatic installation never takes that path. The former uses the release's ASI plugin. The latter uses a separate version.dll. Both leave the existing mods in place. These combinations are experimental. Close the game and choose **Remove mod** to back out if they conflict. See [the developer's installation guide](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/INSTALLATION.md).

## Dynamic first

FrameDeck prefers **RTX Encore Dynamic** for eligible offline games with a recent native DLSS-G and Streamline combination. If the runtime accepts it, Encore changes the multiplier during play to follow the display showing the game. This third-party route is experimental. NVIDIA's [official Dynamic MFG override](https://www.nvidia.com/en-us/geforce/news/nvidia-app-dlss-4-5-dynamic-multi-frame-generation-available-now/) is an RTX 50 feature. A target is no guarantee of delivered FPS.

1. Obtain [RTX Encore 2.7.0](https://github.com/SilyNoMeta/rtx-encore/releases/tag/v2.7.0) separately if you trust it. Save the untouched release ZIP beside FrameDeck or in Downloads. FrameDeck checks both archive SHA-256 and loader SHA-256. Matching a release cannot establish safety or permission to mod a game.
2. Close the game. Choose **Install Encore** or **Use Encore** for a managed SM86 install. FrameDeck moves the verified previous setup to a dated backup and installs one loader, a Dynamic configuration and a marker. Manual installation leaves the game's NVIDIA files intact. Unknown conflicts and hand-edited SM86 settings block migration.
3. Use permitted offline play only, in DX12. Enable DLSS Frame Generation in game. Press **Insert → Frame rate** and check Dynamic. The target follows the game monitor. Experimental 5x and 6x are disabled. See [Encore's controls](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/FRAME-GENERATION.md) and [settings reference](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/SETTINGS.md). FrameDeck checks listed versions and a title-specific 2.12.128 combination. Exact builds and each game still need confirmation using the [compatibility guide](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/COMPATIBILITY.md).
4. **Live results / Compare NR** reads the latest local performance CSV from the game's `rtx-encore-logs` folder. Play for at least 30 seconds, then refresh. It summarizes continuous DLSS-G timing rows, including 1% lows and sustained multipliers. Missing or unsupported rows can leave the result unavailable. A varying multiplier cannot confirm target accuracy. Verify source and output FPS in the overlay. Encore handles adaptation live. This path does not run the separate SM86 tests or change the game's graphics menu.
5. **Restore SM86** brings back a verified previous install. **Remove mod** disables Encore and saves its files and logs to a separate folder. Close the game first. The LSFG Adaptive button can perform the switch for eligible titles. Never run two generators together.

## Optional SM86 benchmark and auto tune

**Benchmark** appears for a verified, editable SM86 installation. Close the game, select its entry and check the target Hz. The first active NVIDIA adapter supplies a suggested rate, preferring the RTX 3080. Fractional modes reported as 239 Hz are treated as 240. Check the target when using multiple displays or if detection fails.

1. Click **Start auto tune**. Start the game normally or choose **Play via Steam**. Use the same DX12 offline save, graphics preset, resolution and DLSS Super Resolution setting for every pass. Allow shaders to finish compiling. Keep dynamic resolution off. For the baseline, turn in-game Frame Generation off. The mod loader remains installed for timing.
2. In gameplay press **Ctrl + Alt + B**, or choose **Capture in 8 s** and return to the game. Play through a repeatable section. After a two-second warmup FrameDeck measures 30 seconds. It checks the foreground process and rejects gaps, wrong frame counts and resolution changes. The success chime means the pass is complete. If sound is muted, check the app after about 35 seconds.
3. Exit the game normally after each pass. The next configuration loads on restart. Turn FG on for 2x, 3x and 4x, matching the menu multiplier where available. Use **Skip pass** with the game closed for unsupported modes. If the mod never produces a timing session with DLSS on, use **Stop + restore** or **LSFG fallback**.
4. A fifth pass appears for Streamline 2.11+ within the 2.x series. **Game** sets `MaxGeneratedFrames=0` to let the game and runtime choose. Select **Dynamic** and the target in game if offered. Skip this pass otherwise. Version alone cannot establish support. The test requires at least two different FG multipliers each observed on 3% of real frames. A varying count alone cannot prove the game targets your refresh rate. FrameDeck never forces 6x. See [Streamline modes](https://github.com/NVIDIA-RTX/Streamline/blob/main/docs/ProgrammingGuideDLSS_G.md) and [SM86 options](https://github.com/sdli1995/dlssg_for_sm86/blob/main/docs/INSTALL.en.md).
5. After the final exit FrameDeck restores the original configuration, then applies the best qualifying setting with **Undo** if different. Check the game's own FG menu again. An interrupted trial has **Restore trial** in the library. Use this version to restore before opening earlier versions. A closed game and intact managed files are required.

Real FPS uses the mod's CPU frame intervals. The 1% low is the reciprocal of the mean of the slowest 1% of intervals. P99 shows the upper frame-time tail. Est. FPS adds the logged generated counts. Scanout, image quality and click-to-screen latency are unmeasured. Timing can affect performance. The scene and graphics options are up to you.

The scoring heuristic gives up to 55 points for estimated output capped at the target, 22 for real FPS and 23 for 1% lows. It penalizes spikes and higher multipliers. Generation needs at least 40 real FPS and 25 FPS lows. It loses eligibility for more than 20% degradation in either measure, over 30% worse P99 or a spike increase over one percentage point. A new candidate must beat the current score by over three points. No comparable FG pass means no automatic change. These are tuning preferences, not guarantees. Retest if driver, graphics, or display settings change.

Only the latest comparison per game is stored in `%LOCALAPPDATA%\FrameDeck\Benchmarks`. Old scores are display-only. SM86 appends detailed logs to `dlssg_sm86\logs\frame_timing.txt` inside the game. Logs may contain local paths. Keep them private. Normal profiles disable detailed timing.

## LSFG Adaptive fallback

If the mod fails, select **LSFG Adaptive**. Requires a separately installed copy of [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/) with the 3.2.2-style profile schema. Check the mode and shortcut shown. Use a windowed or borderless game and turn off any other frame generation first.

For automatic activation, fully exit the game and Lossless Scaling including the tray icon. Select **Save Auto Scale** and confirm the rendering executable. This creates a per-game adaptive LSFG 3 profile using the selected target and no additional spatial upscaling. It switches managed FG to Off. Restart Lossless Scaling and focus the game. Check its overlay. Auto Scale relies on Lossless Scaling's own filters. Each target stays fixed until updated here. Actual performance depends on hardware and the game.

FrameDeck backs up `settings.xml` beside the original before replacing it. **Remove profile** removes the matching FrameDeck entry and can allow automatic installation again. Other profiles are preserved. Restart Lossless Scaling after changes. Recognized matching Auto Scale rules block enabling managed FG. Custom filters, manual toggles and in-game FG cannot all be detected. Avoid stacking generators. FrameDeck never force-quits a game or utility.

## Scanning and preferences

Search and display filters leave scan scope unchanged. Previous Auto 2x and Auto Dynamic settings retain their original behavior until upgraded. Turning automation off leaves existing files alone. FrameDeck stores the approved archive path and skipped Steam IDs locally alongside drive preferences. Enable only if you trust the pinned archive and have permission to mod the games.

* **Drives** lists local fixed and removable drive letters. All are selected on first launch. Uncheck a failing drive before scanning. Remembering your selection saves only excluded letters under `%LOCALAPPDATA%\FrameDeck\exclude.txt`. Newly attached drives are included on the next launch unless their letter is excluded. Reopen Drives to pick up a disk attached while FrameDeck is running.
* The scan checks Steam's registered libraries, custom Steam folders at the root of each drive, and common Games, Epic, GOG, Xbox and Ubisoft folders. It does not crawl arbitrary personal directories. **Add library** adds another game parent folder for this session. Network shares, optical drives and directories linked through junctions are unsupported. Missing libraries and some games behind launcher permissions can remain undiscovered.
* **Ctrl+F** searches titles, Steam IDs, modes, features and drive letters. **Esc** clears filters. **F5** rescans. Use the filter for installed games, candidates, detected DLSS, blocked FG titles or cached entries.
* An existing installation displays its actual INI multiplier. Change it with **Apply** and use **Undo** to swap back to the previous setting. The game must be closed. The loader, six payload files, original install marker, configuration and eligibility checks must pass. Manual edits lock the control. These settings do not require the original ZIP.
* The details panel reads the last 512 KiB of the mod log for a matching executable. A runtime redirect means the runtime loaded. It cannot establish actual FPS or frame generation, and old logs can include previous sessions.

## Which option?

* **Super Resolution** works on RTX 30 in supported games. FrameDeck opens NVIDIA App and shows the per-game steps. NVIDIA App controls the actual override. Use preset K for the original DLSS 4 transformer where offered. If no override is available, use the in-game DLSS menu.
* **Frame Generation** on RTX 30 is experimental third-party code. It may cause crashes, visual artifacts or worse input response. Only use in permitted offline single-player games without anti-cheat. Do not use on protected, online or competitive titles. File checks cannot establish permission or safety. Never disable security protections for a mod.

## Library and mode checks

FrameDeck reads Steam's local library index, installed manifests and cached game metadata. It supports binary appinfo v41 and the v42 shard format. Search by title, App ID, mode or feature such as DLSS FG. The list can include demos and utilities. Inventory works offline without accounts or Steam API credentials.

* Keep the Steam client drive selected to read cached modes and names. Libraries on excluded drives can appear as cached entries without inspecting their game files. Other launchers are inventory-only. Removable drives can be inventoried. Mod installs require a fixed local disk.
* **Offline likely** uses single-player categories and a cached Steam compatibility flag for offline play. These flags are hints, sometimes from Steam Deck or other platforms. They cannot detect the current game session, launcher activation requirements or every anti-cheat system. Some games still need a first online launch. The [007 First Light FAQ](https://ioi.dk/007firstlightgame/faq) explains its offline campaign and online features.
* Installation requires a reviewed Steam ID and rendering path, offline evidence, native FG components and a clean scan. Multiplayer, mixed-mode, unknown, incomplete, linked, conflicting and protected installs are blocked. A game appearing in the library does not imply support. SR means Super Resolution. FG means Frame Generation. Folder checks are limited to 8,000 directories per game.
* Compatibility references include the [Steam appinfo format](https://github.com/SteamDatabase/SteamAppInfo) and [Steam category list](https://github.com/BlueBoxWare/steamdb/blob/main/data/categories). A client update or stale cache can leave games unclassified.

## Optional SM86 mod

1. Close the game. Use only a copy you trust of [SM86 0.4.2 x64](https://github.com/sdli1995/dlssg_for_sm86/releases/tag/0.4.2). Leave the ZIP in Downloads or choose it in the app. SHA-256 must equal `492bbd0c8429af27cf74dabcd51f733c56993d0e2ccf176c503c19ef090b2133`. This identifies a specific build. It does not certify safety.
2. Select a game. **Add library** accepts a Steam library, steamapps or steamapps\common. Only reviewed layouts in FrameDeck.cs qualify for installs. Two existing Frame Generation libraries are required. A match does not confirm the game's menu, renderer, version or mod compatibility. The app rejects several common conflicts and anti-cheat markers. Do not remove those files to get around the check.
3. Choose **2x** first. Confirm the target folder and trust prompt. The app stages the package's version.dll, an English configuration and the six DLLs under dlssg_sm86. It leaves native Super Resolution alone. Installing does not launch the game.
4. Start in DX12 as usual, enable Frame Generation if offered and compare input response. **Rescan** updates the short log summary. Runtime loading alone cannot verify generated frames.
5. Close the game, choose **Remove mod** and confirm. This moves the managed loader, configuration and data directory including logs to a dated FrameDeck-off folder next to the EXE. Backups use disk space. Keep them until satisfied. Remove before updating the game. Settings changes keep a one-step undo file inside the managed mod folder. A changed loader, missing EXE or incomplete install may need manual review.

[Official NVIDIA hardware support and overrides](https://www.nvidia.com/en-us/geforce/news/dlss-4-5-geforce-game-ready-driver/)
