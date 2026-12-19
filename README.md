# FrameDeck

A Windows game library, graphics compatibility and performance helper. Runs locally without a service or account. Game telemetry stays on your machine. Independent of NVIDIA and the third-party project.

![FrameDeck library with a sample game and simulated timing data](library-preview.png)

*Sample library and simulated performance data. [See the Launchers page](launchers-preview.png).*

## Download for Windows

[Download FrameDeck.exe](https://github.com/mwmeyers03/framedeck/releases/latest/download/FrameDeck.exe) · [Release notes and SHA-256](https://github.com/mwmeyers03/framedeck/releases/latest)

Keep **FrameDeck.exe** in one permanent folder and point shortcuts there. Exit FrameDeck from its tray menu before replacing that file. Windows may warn about an unsigned download. Verify the release hash before opening it. FrameDeck does not download or run updates in the background.

## Version 58 · Setup health

Open **Health** in the header or **Setup health** in the tray. Search by game, store or issue. **Review** surfaces conflicts and setup problems first. **Play once** identifies games that need a first launch or renderer detection. **Configured** means a saved selection or matched profile. Check the game or session report for actual generated frames. **Other** includes cached titles, manual choices and unsupported setups.

**Check DLSS settings** reads supported preferences across verified offline installations while games are closed. It skips protected games and leaves game files untouched. The list also shows existing LSFG profile matches from the library. Open **Setup** for a particular game or use **Play** where a supported launch route is available.

![FrameDeck Setup health with simulated library data](health-preview.png)

## Build

Download the source ZIP from GitHub, extract it, and run **build.cmd** on 64-bit Windows with .NET Framework 4.x. Open **FrameDeck.exe** as a standard user. The build uses Windows' Framework C# compiler. No third-party binary or mod is included.

Run **build.cmd test** to compile and run the synthetic tests. They use temporary fixtures and never launch a game.

Maintainers can follow the [release procedure](RELEASING.md) to update the same executable with a verified rollback copy.

## Version 57 · See when a second graphics file changes setup

Leave **Game setup** or **Session report** open for an eligible game. After the game closes, FrameDeck checks for changes to all recognized graphics files for that title, including defaults tied to a second file. If two files declare a DLSS FG switch, the page names both files or flags multiple profiles. It withdraws the edit and undo actions until the conflict clears. A session can still show timing without attributing it to a saved request.

* While the game is closed, a quick check looks for newly created settings about every 30 seconds. Known files are checked by metadata first. A change needs two stable checks before automatic readback. This refresh does not edit settings or launch anything.
* The quick check examines up to 512 filenames in the selected game’s supported locations. Use **Check files** for a full check if a new file is beyond that limit. FrameDeck pauses automatic preference edits if it finds more than 24 matching files. **F5** rescans an updated installation.
* This release keeps the existing hardware, eligibility and per-game requirements, including [Rebirth’s experimental Engine.ini override](#version-51--see-what-is-holding-up-a-rebirth-override). A saved switch alone cannot confirm generated frames.

## Version 56 · Keep LSFG checks in sync with JSON and XML settings

When **Use LSFG** would remove a DLSS FG setting that FrameDeck added to a JSON or XML file, FrameDeck previews the file after undo. It checks the expected contents and the game’s default before pausing Lossless Scaling, again during rollback and just before saving the external profile.

* If a default disappears, moves or changes during the switch, FrameDeck stops. A second player profile or a changed XML element can also prevent the switch. Review **Game setup → Check files**. If rollback already happened, check which generator is active before playing.
* An explicit off setting can override a matching default in one player profile. Another active generator still blocks LSFG. FrameDeck now distinguishes recognized upscaler choices such as FSR 3 or XeSS from frame generation, and allows explicitly inactive alternatives.
* **Undo DLSS FG** still works with a matching original and receipt if the game no longer ships its default. FrameDeck leaves unrelated edits in place when the layout still matches. A game without detected defaults can still use external scaling.

These checks read saved settings. They cannot verify frame generation during gameplay or the FPS shown on the display.

## Version 55 · Check what happens when you switch to LSFG

Removing a line from a settings file can turn frame generation back on if a game update changed the default. **Use LSFG** now previews what the game would inherit before it pauses Lossless Scaling or removes an INI or CFG line that FrameDeck added from the game's defaults.

* FrameDeck checks the game and project Config folders for a single matching off setting. It compares the key, section, value format and destination, including the relationship between Unreal’s GameUserSettings.ini and Engine.ini. The switch stops if the declaration disappears, changes or conflicts with another generator. FrameDeck checks again after restoring the preference and before saving the external profile.
* The normal external profile check also looks for active defaults. An explicit off setting can override its own matching default in one profile. It cannot clear a different generator. A game with no detected settings does not require a defaults file just to use external scaling.
* **Undo DLSS FG** remains available with a matching backup even if the default is gone. This action restores the preference and pauses automatic edits. It never starts LSFG. Existing backups remain supported. Rebirth and CONTROL keep their separate checks.

These checks cover recognized settings files. A game can use other settings or ignore a preference. Check the active generator during play before relying on the FPS estimate.

## Version 54 · Add a missing DLSS frame generation setting in XML

With **Game watch** and **Enable DLSS FG in game settings** on, FrameDeck can add a missing XML switch after an eligible game closes. **Game setup → Check files** shows the key and the matching game file. If the game ships `Config/DefaultVideo.xml` with a disabled DLSS FG element, for example, FrameDeck can add just that element to your `Video.xml` and set it to true.

* This requires one player file outside the game folder and one matching default in the game or project. Supported names are Graphics, GraphicsSettings, Video, VideoSettings, Display and Renderer with an `.xml` extension. Both files must select DLSS and share at least two display controls. The parent, sibling order, spelling and value formats must match.
* A switch can use boolean text or a single **value** or **enabled** attribute. Profiles, comments, duplicate fields, competing modes and custom structures prevent insertion. Existing hardware, game eligibility and file checks still apply. FFVII Rebirth keeps its [separate Engine.ini requirements](#version-51--see-what-is-holding-up-a-rebirth-override).
* **Undo DLSS FG** removes the added element and pauses automatic edits. It preserves unrelated value changes when the layout and backup still match. Moving or rewriting the element can prevent automatic undo. Switching to LSFG also requires a current matching default with DLSS FG off.

The saved switch records a request. Check **Session report** after play for evidence that the game generated frames.

## Version 53 · Keep the frame rate chart tied to the right launch

**Overview** and **Performance** now clear old timing and advice when a launch changes or the files disagree. FrameDeck retries automatically. After switching apps you can still see a recent focused sample while the same logs continue to grow.

* **CSV only** means FrameDeck found frame times but could not confirm the launch from Encore’s diagnostic log. The chart omits the display target and focused diagnosis. A conflicting process ID or launch time suppresses the chart entirely. A live badge describes game activity. The rates are software estimates and cannot establish what the monitor displayed.
* Each refresh takes a fixed snapshot of the log lengths and reads complete records in bounded sections. The preview starts with a 256 KiB tail and can expand to 1 MiB per stream, plus up to 384 KiB of diagnostic header. Short, damaged or unusually dense captures may have no chart.
* FrameDeck checks the executable, process ID, start time, file identities, timestamps and samples of the file contents before reusing timing. An in-place rewrite that preserves metadata and sampled bytes can escape detection. The preview never changes graphics settings.

## Version 52 · Check what happened after requesting frame generation

**Game setup** and **Session report** can now show when Encore explicitly reported frame generation off near the end of a focused sample. If an earlier stretch had sustained generation, the report keeps both observations. FPS and hitch statistics cover only qualifying generated intervals. A session with only off evidence shows no FPS estimate.

* FrameDeck requires an off status, consecutive focused samples reporting FG off at 1×, and matching 1× frame records from the same launch. At least 13 seconds must overlap after startup and transition margins. A single live sample, dynamic idle, unknown modes, changing files or missing fields cannot establish a sustained off interval.
* A saved request is linked only when the verified setting still matches and the launch happened later. If the preference changed, FrameDeck shows session history separately. The check cannot tell who changed a setting, whether the game ignored it or what the monitor displayed. Focused samples can include unmarked menus.
* The live card distinguishes an off sample from an unavailable or uncertain state. The report never switches generators or edits settings.

## Version 51 · See what is holding up a Rebirth override

Open **Game setup → Check files** for Final Fantasy VII Rebirth. FrameDeck now explains which requirement is missing for its experimental Engine.ini override. The check distinguishes a different Steam build, an unexpected game or Streamline folder, a missing or ambiguous player profile and an unrecognized or locked FFVIIHook file.

* Only Steam build **23447986** has a recognized layout. FrameDeck checks for an existing 64-bit `xinput1_3.dll` beside the game executable and a matching FFVIIHook marker. It never installs or loads this file. A marker cannot establish compatibility or prove the game read the setting.
* If the reader disappears, a saved override stays on disk. FrameDeck stops linking later timing to that request and keeps **Undo DLSS FG** available when the original backup still matches. An interrupted write with a matching backup can also be undone. An enabled setting still blocks stacking LSFG.
* With **Game setup** or **Session report** visible, the selected game can pick up a newly created Engine.ini, changed defaults, active backup records and the Rebirth reader after play. FrameDeck checks file metadata first and waits for stable results. Other locations or a game update may require **F5**.

## Version 50 · Fill in a missing JSON frame generation setting

With **Game watch** and **Enable DLSS FG in game settings** on, FrameDeck can now add a missing DLSS Frame Generation switch to a matching JSON file when an eligible game closes. **Game setup → Check files** shows the proposed key and the game file that declares it. The existing GPU, offline eligibility, file verification and generator conflict checks still apply.

* For example, a game might ship `Config/DefaultVideo.json` with `"DLSS_FG_Enabled": false` while your `Video.json` omits it. FrameDeck can copy the property's spelling and set it to `true` when both files select DLSS and the other field names and types agree, including at least two display settings. It leaves your resolution and quality choices alone.
* This works with a single flat JSON file named Graphics, GraphicsSettings, Video, VideoSettings, Display or Renderer outside the install folder. The default must be unique. Nested data, profiles, ambiguous modes, conflicting generators, duplicate keys and unfamiliar layouts prevent inference. FFVII Rebirth still uses its separate [Engine.ini checks](#version-43--fill-in-missing-dlss-frame-generation-settings).
* **Undo DLSS FG** removes the added property and pauses automatic preference changes for that game. It preserves later edits to other values if the original layout still matches. A rewritten property, changed schema or mismatched backup can require review. Switching directly to LSFG also requires the game's current default for that property to be off.

A saved setting shows what FrameDeck requested. Confirming generated frames or a particular frame rate requires gameplay evidence.

## Version 49 · Quieter background checks during play

Game watch now postpones periodic library scans when it recognizes a game in the foreground. This works with Steam alone or other launchers enabled, on any graphics adapter, even with automatic tuning off. **Settings → Game watch** shows when checks are waiting. The timer checks again when the window closes and allows about eight seconds for a brief Alt+Tab. A longer switch away can resume scanning while the game stays open.

* FrameDeck compares the foreground process name with known game executables and selected players such as Longshot, Lichii and Eden. The scheduling check reads no window titles or game files. Common launcher shells and generic names are ignored. Menus or unrelated apps with the same name may delay a scan, and unfamiliar games may be missed.
* This pause affects periodic inventory work. Startup, manual scans, live monitoring, renderer learning and Lossless Scaling startup keep their existing rules. If a game opens during a scan, FrameDeck checks for activity again before queued setup. The hint never authorizes a change.
* A pause adds no completed checks or false gaps. After play, the two-minute overdue timer starts again. In `--status`, `playing` indicates a scheduling pause. It cannot confirm actual gameplay or generated frames.

## Version 48 · Fewer repeated settings reads

Game watch checks for new graphics files on every inventory pass. For up to 256 eligible installations, it can reuse a recent result when no edit is due and the files still match. It checks file identity, size, timestamps, access, relevant defaults and active backup records. The cache stays in memory. No file contents or paths are saved to disk by this feature.

* An expired entry gets a fresh check on the next pass. An in-place edit that preserves file metadata can take up to two minutes plus the next poll to appear. **Game setup → Check files** reads the current files immediately. Setup and rollback always use fresh checks.
* In **Settings**, hover over the last Game watch check to see how many results were reused and how many checks ran again. A reused result still involves directory and file metadata checks.
* For supported FFVII Rebirth layouts, FrameDeck searches the existing hook file in small blocks and stops when it finds the identifying marker. This check neither loads nor installs the hook. A matching marker alone cannot confirm activation.

## Version 47 · Automatic refresh after play

Leave **Game setup** or **Session report** open while you play. For a checked, eligible installation, the visible page detects when the game closes, waits for two matching file checks and updates in place. If you hide FrameDeck, checks for this page resume when you return. The report keeps your **Worst** or **Recent** selection. **Refresh** still takes an immediate snapshot during play.

* Game setup shows the latest recognized DLSS FG preference and available undo controls. If the game had no settings file yet, FrameDeck also looks for one periodically while the page is open. This read-only refresh grants no permission to edit files. Game watch and your existing automation preferences govern changes.
* Encore timing can still appear as session history while settings are locked. Linking a report to a saved request requires the matching request, install, settings and later launch. The target stays unverified when FrameDeck did not observe the display for that session. Focused samples may include menus.
* Automatic refresh needs a matching build and graphics files. A similarly named running process can delay the check. Use **F5** to rescan after an update. **Check files** is available for a manual recheck.

## Version 46 · See why a game is waiting

Open **Game setup → Game watch** for an installed game. The status explains what FrameDeck is waiting for, including a first settings file, a supported graphics switch, an idle game, a known GPU or a saved preference. When a global setting is responsible, **Settings** takes you to that control. A newer build gets a separate check.

* After five failed setup attempts, Game watch shows a local retry time. **Check sooner** requests one earlier check for that build. Other games keep their place. The retry still checks permissions, conflicts and whether games are open. Retry details stay in memory for the current session.
* **Resume auto** reconsiders an eligible game even if its current build was already checked. **Allow edits** clears the separate DLSS FG preference pause. If a GPU or plugin change hid the tuning page, **Leave monitor mode** is available from Game setup. Separate safety pauses still apply.
* An inferred setting requires a recognized format or game integration. A saved request alone cannot confirm generated frames. If the graphics file changes outside FrameDeck, **Check files** refreshes the displayed details without launching the game.

## Version 45 · Check what happened after enabling DLSS FG

After playing an eligible Encore game, open **Game setup** or **Session report**. FrameDeck reads the selected game's recent timing files in the background. A library scan no longer reads the timing log for every game.

* **After the saved request** means that a matching game launch started after FrameDeck saved the DLSS FG setting. The recorded multiplier came from a sustained interval in that launch. The setting alone cannot establish that it caused the result.
* **Session history** means FrameDeck found an interval but cannot tie it to a particular settings change. Older installations and manually enabled settings can appear here.
* **Waiting for timing** can mean there was no later launch or that the records were incomplete. FrameDeck leaves your generator alone. A native setup without Encore does not supply these timing files.

The check matches the executable, process ID, launch clock, foreground samples, actual multiplier and frame timing CSV. It excludes the first 15 seconds, cuts out transitions and needs at least 50 matching frames over five continuous seconds. An unmarked menu can still have focus. The reported multiplier describes a past interval and cannot verify displayed FPS or a 240 FPS target.

For a new Encore setting change, FrameDeck stores the UTC time and a digest in a local `fg-request-<id>.txt` record. It checks the installation, setting and backup again before connecting that change to a session. The record contains no paths or raw log data. Undo and the graphics backup work independently of this record.

## Version 44 · Undo DLSS FG for one game

Open **Game setup → Undo DLSS FG** while the game is closed. FrameDeck checks that the saved setting still matches its backup, restores the previous preference and pauses further DLSS FG edits for this title. Other graphics settings, installed mods and generator choices stay in place. This works with supported native and Encore settings. **Allow edits** clears just that pause. Existing Game watch permissions and per-game choices still apply.

* **First launch.** If you picked **Use in-game FG** before the game created a settings file, automatic setup stays paused for this game. After exiting, use **Check files**. When a compatible control appears on supported native hardware, **Enable DLSS FG** requests it once.
* **Interrupted changes.** If a file was locked during insertion, Game watch can retry when the original content and the proposed switch still match. An existing backup, a changed file or an incomplete record can prevent another edit. A failed restore leaves automatic edits paused.
* **Avoiding double generation.** For supported settings, FrameDeck checks for saved in-game generation before adding or updating an LSFG rule. It flags an existing conflicting rule and still allows its removal. Lossless Scaling can apply saved Auto Scale rules independently of FrameDeck. Review existing rules there if a conflict appears.

The checks use saved files. Gameplay logs and measurements are still needed to confirm active generation and frame rate.

## Version 43 · Fill in missing DLSS Frame Generation settings

With **Game watch** and **Enable DLSS FG in game settings** on, FrameDeck can add a missing switch while an eligible game is closed. **Game setup → Check files** shows what it found. A saved request and a log recording generated frames are shown separately. [Encore's native FG route](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/FRAME-GENERATION.md) still depends on the game enabling frame generation.

* **Unreal games** can declare a switch in a loose `Config/DefaultGameUserSettings.ini`. FrameDeck looks for the same section in the player's settings. A matching `DefaultEngine.ini` declaration can also identify the Streamline switch for the player's `Engine.ini`. See [Unreal configuration files](https://dev.epicgames.com/documentation/en-us/unreal-engine/configuration-files-in-unreal-engine).
* **Other INI and CFG games** can supply a matching default file, such as `Config/DefaultVideo.cfg` for `Video.cfg`. FrameDeck requires a single player file, a matching graphics section, at least two shared graphics controls and a recognized DLSS FG boolean or On/Off switch. It copies no other settings.
* **Final Fantasy VII Rebirth** has an experimental rule for Steam build 23447986. It checks the renderer, Streamline location, player settings and a marker for an existing [FFVIIHook installation](https://www.nexusmods.com/finalfantasy7rebirth/mods/4) in the standard location. When those checks pass, FrameDeck can create or update `Engine.ini` beside `GameUserSettings.ini` and request `r.Streamline.DLSSG.Enable=1` in `[ConsoleVariables]`. The marker cannot verify hook compatibility. FrameDeck does not install the hook. Actual activation on this build remains unverified.
* **Rollback** uses a backup or creation marker and a receipt beside the settings file. Removing Encore attempts to undo only FrameDeck's matching edit. If a game resets the setting or you change it, FrameDeck leaves the choice alone. Unknown layouts, conflicting generators and multiple possible switches need review. Games with settings stored only in saves, packed assets or private formats can still lack a usable switch.

## Version 42 · Automatic in-game DLSS FG and LSFG 4

**Settings → Enable DLSS FG in game settings** lets Game watch enable an existing DLSS Frame Generation switch after an eligible offline game closes. Full Encore setup includes this by default. On a native RTX 40 or 50 setup with external profiles only, opt in separately to enable native graphics preferences. Switching this option off pauses future automatic edits. No game launches or menu clicks are required for a file check.

* Open **Game setup → Check files** to see the detected file, switch or reason for skipping. Some games write preferences only after their first session. FrameDeck checks again after play.
* FrameDeck looks for common INI, CFG, JSON and XML files under matching game and Unreal project names in local or roaming app data, Documents, My Games, Saved Games and recognized Saved/Config folders. It accepts explicit controls such as `bEnableDLSSFrameGeneration`. It leaves save data, ambiguous numeric modes and upscaler choices alone. CONTROL keeps its versioned editor.
* Automatic edits require a verified generator, a closed game and no matching active Auto Scale rule. Ambiguous profiles, conflicting settings and unsupported formats stay untouched. The file is checked again before replacement. A nearby `.FrameDeck-DLSSFG-<id>.bak` preserves the original and prevents repeat edits over later choices. Removing Encore attempts to restore just the matching switch. A saved setting cannot confirm gameplay FPS.
* **Lossless Scaling** recognizes both LSFG 3 and LSFG 4 Adaptive. New games inherit the shared profile or the default model. Target edits retain the model and other options. Both versions currently use the same mode and target fields.

## Version 41 · Automatic Streamline updates by component

Enable **Auto setup** with the Encore ZIP and turn on **Game watch** for your game drives. FrameDeck checks offline single-player games for an existing DLSS Frame Generation integration. A game can qualify even if its title and build have never appeared in FrameDeck. **Game setup → Check files** lists the proposed DLLs or explains why the installed set was kept.

1. **Prefer compatible files.** On an RTX 30 series GPU, use the existing signed DLSS FG pair if Encore supports it. On RTX 40 and 50 series cards, prefer the game’s native controls.
2. **Identify the installed components.** Look for a single x64 renderer, the [Streamline core modules](https://github.com/NVIDIA-RTX/Streamline/blob/main/docs/ProgrammingGuide.md#4-distributing-sl-with-your-application), DLSS FG and supported optional plugins. Recognize direct, Streamline subfolder and common Unreal layouts, including a sibling DLSS folder. Verify NVIDIA signatures, internal names, production builds and versions. Skip duplicate copies, incomplete or mixed sets, unknown modules, newer runtimes, conflicting loaders and unsafe or uncertain launch records.
3. **Update only when needed.** Validate the SDK and each replacement, back up the original set, recheck the installation and permissions, then replace only the files that differ. No new Streamline features are added. Compatible optional components stay installed. Protected and multiplayer games stay outside this path. Non-Steam games still require independent offline and launcher evidence.
4. **Recover safely.** Close the game and choose **Restore originals**. FrameDeck checks the original and replacement hashes against the same installation and refuses unrelated changes. Existing v40 backups remain usable. If a launcher patches a managed game, review its files before playing.

This is experimental. A successful file check cannot establish menu support, runtime compatibility or delivered FPS. Individual game settings can still require an in-game switch. Only install mods where permitted.

## Version 40 · Automatic Streamline checks

In v40, with **Auto setup** and **Game watch** enabled, FrameDeck checks for an existing DLSS FG integration on selected drives. On an RTX 30 series GPU, it uses compatible signed plugins as installed. The original updater recognized two exact builds. Version 41 identifies the installed components automatically. Check the versions under **Game setup → Check files**. An update, unknown file, conflicting loader, manual hold or changed permission can stop an installation. Existing custom scaling profiles are preserved.

* **CONTROL Resonant** build 27132321 and **Forgive Me Father 2** build 25253786 have reviewed runtime sets. CONTROL also has a versioned graphics settings editor. Other games may need their own FG option enabled. RTX 40 and 50 series cards can use native DLSS FG in supported games.
* **Ninja Gaiden 4** build 22187166 ships Streamline upscaling alone. Adding newer DLLs cannot supply the engine's [frame inputs](https://github.com/NVIDIA-RTX/Streamline/blob/main/docs/ProgrammingGuideDLSS_G.md). [Encore's added FG path](https://raw.githubusercontent.com/SilyNoMeta/rtx-encore/v2.7.0/docs/GAMES-WITHOUT-DLSS.md) skips games that already ship Streamline. Leave DLSS upscaling available and use LSFG Adaptive when eligible.
* **Auto NR** prepares [Fast Super Resolution](https://raw.githubusercontent.com/SilyNoMeta/rtx-encore/v2.7.0/docs/SUPER-RESOLUTION.md) on new managed RTX 30 setups with signed DLSS 310.9.16. The optimization applies to DirectX 12 presets M and L. K stays the starting preset. Tuning respects a custom refresh target and avoids reducing resolution for an inconclusive GPU bottleneck.

## Version 39 · Check frame generation without launching a game

Open **Game setup → Check files**. FrameDeck shows DLSS upscaling, the DLSS FG library and its matching Streamline plugin separately from any Lossless Scaling profile. For eligible installations it checks local NVIDIA signatures, verified Encore files and supported saved graphics settings. Recent Encore logs can show whether actual generation was observed. A saved target, requested multiplier or inactive menu alone cannot tell you the gameplay frame rate.

- **Auto setup and Game watch** prioritize compatible Encore installations on RTX 30 series before adding LSFG. After two stable observations the full watch also rechecks missed eligible games, including matches on the shared profile. It respects manual choices, exclusions, conflicting loaders, disabled filters and custom rules. External-only mode grants no mod permission.
- **Use in-game FG** lets you select the game's own controls, including on multiplayer titles. It pauses automatic setup for that game and removes only the matching managed LSFG path. Use **Resume auto** to clear the preference. Online and protected games never get an Encore override. A game and GPU must support the selected feature.
- **CONTROL Resonant** has an optional reviewed update for Steam build 27132321. **Update & enable** checks original hashes and NVIDIA signatures, saves the original files and sets DLSS FG on the compatible version 58 graphics profile when DLSS upscaling is selected and FSR FG is off. If the game has yet to write its profile, the full watch checks again after exit. Restore originals backs out the matching edit and preserves unrelated settings. On RTX 40 and 50 series the supported native option needs no mod.
- **Ninja Gaiden 4** Steam build 22187166 has DLSS upscaling. Its existing Streamline integration prevents Encore's experimental added generation path. Use Adaptive LSFG with a windowed or borderless game and keep other generators off.
- **Library artwork** supports modern Steam capsules, Epic portraits, RecompLauncher grids, Xbox assets and local icons. **Choose image** stores a copy under the local FrameDeck artwork folder. **Use automatic** removes the copy. Artwork lookup stays local.

## Version 38 · Keep LSFG for a game

Saving an Adaptive profile in FrameDeck or switching from Encore to LSFG now saves a preference for that game. To keep an existing verified profile, choose **Game setup → Keep LSFG**. This changes only the local preference. Lossless Scaling can stay open. FrameDeck preserves the choice through updates when the store, installation and rendering executable still match.

- **Start Lossless Scaling with games** still works for eligible watched games. For protected games, **Auto LSFG for all games** must also be enabled. Only Lossless Scaling checks the game window. Hardware, drive and conflict checks still apply.
- **Keeping LSFG** means FrameDeck will leave the generator choice alone. The startup panel shows when it can ask Steam to open the app. Check the overlay during gameplay to verify output.
- **Remove profile** pauses automatic setup for that game. Earlier pauses stay in effect. If an executable moves, check the path and save the correct profile again. FrameDeck keeps the pause until you make a choice.
- **Resume auto** lets FrameDeck choose again on a fresh scan. If automatic mod installation is enabled, it may replace the profile with an eligible mod. When Auto setup is off, **Clear choice** forgets the preference and leaves Auto setup off.

The separate option to open Lossless Scaling at FrameDeck startup still applies. Any matching Auto Scale rule in Lossless Scaling can run while the app is open.

## Version 37 · Review shared games

Press **Ctrl+K** and search for **Shared games**, or open **Settings → Libraries & tools → Shared games**. Search by game, executable or folder. **Show only items to check** puts missing paths, ambiguous installs and paused automatic setup in one list. Use **Game setup** for a recognized title. An exact match confirms the saved filter. Check the Lossless Scaling overlay in gameplay to verify output.

- FrameDeck compares filters with the current library scan. It leaves paths outside the scan intact, including excluded drives. Use **Open Lossless Scaling** to review those paths.
- To undo a per-game target override, choose **Shared** with the group's FPS target and save. Settings such as the FPS counter and scaling type are preserved. The game rejoins automatically when all options match.
- External scaling excludes known anti-cheat services and files inside their component folders. A separate game executable can still use a window profile where permitted.
- Custom wildcard filters and disabled rules stay under your control. FrameDeck defers restarting Lossless Scaling if a filter could match a running program or a window title it cannot verify. Exit the helper from its tray when finished to allow edits.
- **Use LSFG** previews the new rule before removing Encore and repeats the check after Lossless Scaling exits. Conflicting or read-only settings stop the switch. If a later change prevents confirmation, FrameDeck shows the backup location and leaves Encore off.
- A saved rule can still work while automatic setup is paused. Open Lossless Scaling directly to keep that choice. **Resume auto** allows FrameDeck to select a generator again.

## Version 36 · One shared games profile

**Auto LSFG for all games** combines matching FrameDeck profiles under **FrameDeck - Games**. It keeps Default unchanged. Lossless Scaling uses [multiple filters in a single profile](https://steamcommunity.com/app/993090/discussions/0/598522105087160797/) to recognize the individual game executables. An unrestricted wildcard would also [match desktop windows](https://steamcommunity.com/app/993090/discussions/0/3825298731246614350/).

- Change the shared FPS target in Lossless Scaling to adjust the group. A different target saved for one game in FrameDeck creates an exception. Removing a game in FrameDeck keeps the rest of the group and pauses automatic setup for the removed title.
- FrameDeck checks the expanded list of rules before replacing the settings file. It keeps a dated backup. Custom rules, disabled filters and conflicting settings stay separate.
- A queued Steam update or an input proxy such as dinput8.dll can still use an existing Auto Scale rule when the exact game executable is present. The external app can reopen on focus. This grants no additional permission to change a game, install a loader or launch a pending build.
- Use [windowed or borderless mode](https://store.steampowered.com/app/993090/) and keep other generation off. A saved rule or an open app cannot prove that LSFG is generating frames.

## Version 35 · Lossless Scaling settings

FrameDeck lets Lossless Scaling write and replace its settings file while checking profiles. It delays background profile refresh during startup and immediately after a save. If a file is empty or changes during a read, FrameDeck discards that snapshot.

## Version 34 · Reopen Lossless Scaling on game focus

With **Auto LSFG for all games** and **Start Lossless Scaling with games** on, FrameDeck can reopen Lossless Scaling if it closed between sessions. For online games using external-only rules, one unique foreground executable name can prompt a request to Steam. Only Lossless Scaling decides whether the full path matches its saved rule. FrameDeck never uses that name to install a mod, change a game file or claim frame generation is active. Closing the helper during a recognized session keeps it closed for that session.

## Version 33 · Automatic LSFG for online and offline games

1. Install [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/) through Steam and save its settings once.
2. In **Settings → General**, enable **Auto setup** and **Watch Steam installs**. Add **Watch non-Steam games** for supported launchers. Choose external profiles only if you want to leave all game files alone.
3. Turn on **Auto LSFG for all games**. FrameDeck opens Lossless Scaling through Steam at startup. It checks existing installations on the watched drives and watches for new ones. For automatic startup at sign-in, enable FrameDeck’s tray startup.

The new option defaults to off. It adds a full-path Auto Scale rule for each verified renderer that needs external generation. Adaptive targets the primary display’s refresh rate, including 240 FPS on a 240 Hz display. DLSS upscaling alone does not provide frame generation. On RTX 30, a game that ships DLSS-G files can still need an external fallback. On RTX 40 and 50, FrameDeck prioritizes native DLSS-G where detected.

Online games can receive external profiles. For protected games, Lossless Scaling matches the game window itself. FrameDeck avoids installing mods and keeps these games out of renderer learning. Existing profiles, global Auto Scale, conflicting generators, unknown loaders, manual exclusions, incomplete installs and ambiguous launchers can prevent new rules. When settings change, FrameDeck saves a backup next to the settings file and verifies the new rules. Lossless Scaling may close and reopen while games are idle.

**Auto Scale** means the rule is saved. Check the Lossless Scaling overlay in borderless or windowed gameplay to verify actual generated FPS. Leave other frame generators off and follow publisher rules. Turning the option off stops this automatic setup and leaves saved profiles in place. Removing a profile in FrameDeck pauses automatic setup for that game.

## Version 32 · Open Lossless Scaling and compare captures

- Click **LSFG** in the top bar, choose **Open Lossless Scaling** from the tray or search with **Ctrl+K**. This asks Steam to open the standalone app, even with an empty library or a game that needs review. A request during a library operation waits for it to finish. If the app is already running, use its tray icon.
- **Settings → General → Open Lossless Scaling with FrameDeck** asks Steam once on startup, including at sign-in. It defaults to off. This works independently of the per-game **Start Lossless Scaling with games** setting. Opening the app does not change game files or grant permission to install a loader. Existing Auto Scale rules can still activate. Check game rules and keep other frame generators off.
- **Ctrl+K → Compare CSV** or **Settings → Libraries & tools → Compare CSV** works without choosing a library game. Load A to inspect a local capture. Choose **Compare CSV** again to add B. Match the executable and timing metric and include one process ID and swap chain in each file. IDs may change between runs. Use the same route, game version and settings except for the setting under test.
- Both captures use A’s hitch threshold and the same frame budget. **240 Hz** and **Apply Hz** change only the report. Percentages describe the share of intervals. A negative difference means B had a lower value for that measure. Check the 99th percentile and hitch share even if the median improves. The report cannot verify hardware, displayed FPS, frame generation or input delay. Closing it discards the comparison.
- The dashboard keeps its chart controls across samples and uses the same dark background throughout the window. Temporary timing read errors mark previous results as stale. RecompLauncher log changes refresh the log card separately.

## Game setup

Choose a game and open **Game setup** for graphics options, frame pacing, external profiles and recovery. Press **Ctrl+K** and type **Benchmark**, **Analyze CSV** or **LSFG** followed by the game name to go straight to the tool.

- **Benchmark** opens Performance on a verified Encore installation, the guided multiplier comparison on an editable SM86 installation, or a local timing report for other installed games. **Analyze CSV** reads a saved PresentMon or compatible CapFrameX export from a single process and swap chain. It summarizes long frames, percentiles and the share of intervals above the reference frame budget. This cannot prove displayed FPS, generated frames, latency or the cause of a hitch.
- **Game art** loads local Steam, Epic and RecompLauncher cache entries, supported Xbox and GOG images, nearby artwork or verified executable icons in the background. FrameDeck draws a matching cover and banner while loading or when art is unavailable. No online artwork lookup is required.
- **Play** now recognizes the Epic v2 installation log, including updates and separate add-ons. Verified RecompLauncher and GOG Galaxy titles use their own clients. Incomplete setup or an unverified location may offer **Open** instead. FrameDeck never runs a setup script or game command from the artwork cache.
- **Lossless Scaling** can store separate 240 FPS Adaptive targets for multiple games, even when the executable filenames match. Select the actual rendering EXE. The target is a request to Lossless Scaling and does not guarantee output or game compatibility.

[Benchmark walkthrough](benchmark-preview.png) · [Sample frame pacing report](report-preview.png)

## Library and settings

- **Play via** sends a verified launch request to the store. **Open** takes you to a launcher where you choose the game. **Find launcher** helps when a shortcut is missing.
- On a managed Encore game, use **Overview**, **Performance**, **Session** or **Auto tune** under the banner. **Ctrl+1** through **Ctrl+4** select those tabs. Overview distinguishes estimated output from frames rendered by the game. Target percentages use software presentation samples and require at least five samples and a verified target.
- In **Settings**, start with **General** for your display and Game watch. **Auto tune** appears for eligible RTX 30 configurations. **Libraries & tools** contains drive selection, app profiles and keyboard shortcuts.
- Press **Ctrl+K** to search actions and games, **Ctrl+F** to search the current library and **Esc** to go back. Click the active filter under search to remove it without losing the search text.

## Browse games by launcher

1. Choose your drives in **Manage libraries**. Select **Include non-Steam games for this session** or use **Launchers → Find games** after your first scan. This searches selected drives for supported stores, local game folders and Steam shortcut targets. No launcher account or automatic graphics setup is required.
2. In **Launchers**, choose **View games** on a store card using its game count. Its count excludes cached entries. Search within that store, use the arrow keys to select a game and press **Enter** on the game list. Press **Esc** to clear the filter.
3. **Play** sends a checked request to Steam, Epic, Ubisoft, GOG Galaxy or RecompLauncher. **Open** starts an available launcher so you can pick the game there. For example, **Ctrl+K → play Astral Chain** can offer **Play via RecompLauncher** after setup. Other titles may require starting the game manually. Opening a launcher cannot confirm a successful game launch or FPS.

**Library only** lasts until you exit FrameDeck. **Refresh games** updates those entries. They stay out of automatic installation, live tuning and automatic Lossless Scaling startup. Existing settings in games and external apps stay in effect. **Watch non-Steam games** is a separate opt-in for ongoing discovery and setup. When that watch is already on, choose **View non-Steam games** instead. **F5** runs the normal library scan, including any existing Auto setup permissions.

After an update, reopen **Launchers** to refresh Windows shortcuts. The app checks both shortcut and launcher locations on selected drives. FrameDeck ignores missing targets and skips conflicting installations. It rechecks the chosen shortcut before opening it. While a launch or graphics check is pending, **Cancel** or **Esc** prevents the action. Switching pages, changing the selected game or minimizing also cancels a pending check. Checks that take 30 seconds or more expire. A cancelled check may take time to finish reading files. Once a request has gone to a launcher, FrameDeck cannot recall it.

**Settings → General → Needs review** also lists interrupted SM86 trials, unverified mods and incomplete runtime updates. Select the game to see the available recovery action. In filter and game menus use **↑**, **↓**, **Home** and **End** to reach options on smaller screens.

## Version 28 · Tune for the game display

* **Settings → Auto tune → Auto DLSS → Follow game display** lets supported offline Encore games target the monitor used for play from 60 to 360 Hz. Earlier Auto DLSS permissions stay limited to 240 Hz until you opt in. New setups ask for the full range. The Longshot and emulator presets have their own limits.
* Auto DLSS and Neural Rendering trials check for a single supported RTX 30, a known driver and an identifiable game monitor. After a driver or hardware change, press **F5**. If Windows cannot identify the output, trials wait. Multi-GPU and ambiguous display setups stay out of automated tuning.
* Each result belongs to its display mode, GPU, driver, output resolution and runtime. If these change, FrameDeck waits for a stable profile, archives prior scores alongside the history file and starts over. A pending edit or applied graphics change can pause the transition. Close the game and use **Restore & pause** before retesting. FrameDeck preserves conflicting manual edits.
* **Performance** shows the observed FPS goal. Sessions without a single known target retain their frame times and FPS readings. FrameDeck keeps monitor identity in memory and saves a one-way fingerprint with the trial instead of a raw device ID. Reloading history alone cannot authorize an automatic settings change.

## Version 27 · Launcher shortcuts and recovery

* Press **Ctrl+K** and type **Open Steam**, **Open RecompLauncher** or another detected launcher name. Games that need you to choose a title inside the app can show **Open RecompLauncher** or **Open GOG Galaxy** on their library card. Reopen **Launchers** to refresh shortcuts after an update.
* **Switch Home Menu** recognizes a Lichii shortcut with exactly `-f -qlaunch`. FrameDeck rechecks the shortcut and supplies those two fixed arguments itself. It never forwards arbitrary shortcut arguments.
* **F5** refreshes GPU detection. **Play** checks managed mods again for protection markers, changed files and GPU compatibility. A changed graphics adapter can move a title into **Needs review**. Use **Remove mod**, **Restore originals** or **Restore trial** as indicated. Clean games can still open through the store.
* If a managed Longshot trial fails compatibility checks, the normal launcher can open without sending Play. Review the installation before starting the game. **Restore backup** now recognizes the default DLSS provider when Longshot omits it during a menu save, while preserving separate control changes.
* An invalid or obsolete Auto setup preference pauses setup until reviewed in **Settings**. Saved requests and capability reports do not establish actual output FPS.

## Version 26 · Play and Launchers

Choose a game and press **Play**, or press **Ctrl+K** and search for **play** followed by its name. FrameDeck checks the installation again before handing the title to Steam, Epic Games Launcher, Ubisoft Connect, GOG Galaxy or RecompLauncher. A missing or ambiguous store record can hide the action. Press F5 after an update.

**Launchers** opens supported apps from recognized Windows shortcuts. It ignores unexpected targets and custom arguments. Use **Open** to choose a game in the launcher, including apps such as Battle.net and Playnite. Run `FrameDeck.exe --list-launchers` with redirected stdout for a read-only inventory.

### Longshot 4× on a desktop RTX 3080

This is an optional compatibility layer for the existing managed Longshot trial described below. It is separate from the default build. It limits discovery of the optional Vulkan present metering extension in the selected game process. In a Longshot 4.1.0 test with Streamline 2.14.16 and MFG Unlocker 1.7.3, this avoided a fallback to 2×. The existing mod guards stay active. No system-wide layer or driver setting is installed.

* To build from source, use an x64 Visual Studio 2022 developer PowerShell, MSVC and [Vulkan-Headers v1.4.321](https://github.com/KhronosGroup/Vulkan-Headers/releases/tag/v1.4.321). Run `./vulkan/build.ps1 -Headers C:\SDK\Vulkan-Headers\include -Destination C:\Builds\FrameDeck4x` with a fresh destination. The script pins the locally compiled DLL and manifest in the resulting app. Keep its Longshot4x folder beside FrameDeck.exe.
* Run `FrameDeck.exe --longshot-check-4x` with redirected stdout to verify compatibility. Select **Play Longshot** or **Open Launcher** in FrameDeck, or use `--longshot-play-4x` and `--longshot-launcher` respectively. Close any previously opened launcher first. A running launcher keeps the environment it started with. Starting the original launcher directly skips the layer.
* In Longshot select DLAA, fixed 4× DLSS FG through Streamline. Close Insert for gameplay. With V-Sync Auto the tested 240 Hz screen ran at 56 × 4. With V-Sync Off the counter reached about 240 FPS from 60 base. Tearing is possible. Output varies with workload and the display. Frame generation does not increase the input sampling rate.
* FrameDeck resolves the current default build every time. Updates to the launcher alone can keep working. If a new game or mod build fails the compatibility checks, FrameDeck can start the normal launcher without the optional layer. This does not remove game-local mods. Restore the trial before changing game builds. Recheck after game, mod or driver updates. Other GPUs and versions have not been verified.

## Version 23 · Longshot monitoring and recovery

Open **Launchers** to compare the saved request, the renderer’s recent game presents and the mod’s last output sample. The sample must match the running process and start time. It expires after 45 seconds. The mod reports FPS periodically, so the game counter can change first. A full window of DLSS-G activity at 60 base FPS can still mean 120 FPS output when the mod limits itself to 2×. FrameDeck never multiplies the base rate to claim an output measurement.

* **Restore Streamline** or `--longshot-repair` backs up the managed trial’s NGX profile and restores fixed 4× through Streamline. Close Longshot before using the button.
* For repeated output buffers on RTX 30, `--longshot-cpu-pacing` tries the mod’s [alternative pacing option](https://github.com/dashdogy/MFG-Unlocker/blob/v1.7.3/docs/troubleshooting.md#rtx-30-pacing). It backs up the default mod INI and leaves the safety limit intact. Pacing can worsen and 4× is not guaranteed. Use `--longshot-reset-pacing` to undo this change alone.
* These three commands wait up to two hours for exit. Leave the command running. A fresh launch is required to test the result. Custom mod preferences are preserved.

## Version 22 · Hardware and display detection

Open **Settings** to see the detected adapter and primary display. Run `FrameDeck.exe --hardware` with redirected stdout for the read-only report. Detection is based on the Windows adapter inventory. Multiple adapters or failed detection pause automatic graphics changes. Press F5 after changing hardware.

* On GeForce RTX 40 and 50, prefer native DLSS Frame Generation where the game supports it. An RTX 5060 can use Multi Frame Generation in supported games. Begin with a playable base rate, compare input response at 2× and increase only as needed. A DLSS-G plugin is a clue, never proof the game has enabled generation.
* Radeon and Arc get FSR and XeSS guidance. Auto setup can use eligible external Lossless Scaling profiles without downloading Encore. Existing game files stay unchanged. Driver-level frame generation must be checked separately before using an external generator.
* The managed Encore and SM86 install paths currently require a single GeForce RTX 30 adapter. The manual SM86 benchmark follows the game monitor, keeps explicit targets and rejects display changes during capture. Existing plans, mods and backups are preserved.
* An existing external profile can independently trigger in Lossless Scaling. Review Auto Scale when changing GPUs.

See [NVIDIA DLSS](https://www.nvidia.com/en-us/geforce/news/dlss4-multi-frame-generation-ai-innovations/), [AMD FSR](https://www.amd.com/en/products/graphics/technologies/fidelityfx/super-resolution.html) and [Intel XeSS](https://www.intel.com/content/www/us/en/developer/topic-technology/gamedev/xess.html).

### Longshot 4.1 · Optional experimental trial

**Launchers** shows the default build's saved provider and any explicit DLSS-G presentation counts in the last launch log. A loaded DLL, selected mode or presentation count cannot establish output FPS. The trial is limited to the default 4.1.0 local profile with DLSS or DLAA, a 240 Hz primary display, a single eligible RTX 30 GPU, default timing, built-in Auto generation, and an already licensed and cached Streamline 2.14.16 set. Other configurations stay unchanged.

If you accept the risk of crashes and only where permitted, obtain the exact [MFG Unlocker 1.7.3 archive](https://github.com/dashdogy/MFG-Unlocker/releases/tag/v1.7.3) separately. No runtime or mod is bundled. Check [Longshot graphics settings](https://longshot.magicbean.dev/settings/) and the [experimental compatibility report](https://git.magicbean.dev/MagicBeanDev/Longshot/pulls/3773).

* `--longshot-check "path to zip"` checks the profile, trusted release hashes and possible conflicts without installing.
* `--longshot-after-exit "path to zip"` opts in for this trial only. It waits up to 12 hours for the game to exit, then checks again, backs up settings, adds the pinned runtime and mod, and requests fixed 4× DLSS FG. The base remains at its default 60 FPS. No game is launched. Keep the command running while waiting.
* `--longshot-cancel` cancels a waiting request. `--longshot-status` reports the active profile. `--longshot-restore` restores trial-owned settings with the game closed. Cancel and Restore are also available on the Launchers page.
* Restore before updating the game or switching builds. Backups are in the local FrameDeck folder under `Longshot-<build ID>`. Changed files may require manual review. If the game crashes, avoid a second launch until the trial is restored.

## Version 21 · Existing LSFG profiles

An Epic folder can contain multiple executables without identifying the game's renderer. FrameDeck can now observe the exact target of an existing, managed Adaptive profile during normal play. The target must pass the same sustained foreground 3D checks as a Steam game. An explicit launcher disagreement still blocks the match. A changed executable needs fresh evidence. This path never grants permission to install Encore.

The external profile check recognizes the Windows Image Helper only when its embedded Microsoft signature and file identity both check out locally. It continues looking for other loaders. A conflicting or unidentified library still stops automatic startup. The installation rules for new mods and profiles are unchanged.

## Version 20 · Game watch health

Open **Settings** for the last completed inventory check, session count and interruptions over two minutes. A deliberate watch pause during a monitored game is excluded. The counters reset on restart. Select a count to view the corresponding games. **Needs review** groups conflicting profiles, failed RecompLauncher reports, uncertain locations and invalid Encore installs. **Needs gameplay** means the game process still needs to be observed. Verified files and matched profiles cannot establish that frames were generated.

### Unattended checks

Run one option at a time. Use a process runner with redirected standard output and wait for the exit code. These commands never open the dashboard or launch a game.

* `--status` reads the same executable’s in-memory session counters. It flags a missing heartbeat after 15 seconds and an overdue inventory after two minutes. It reads no game files. The build number and update field help diagnose a deferred update. A window, busy task, gameplay or watcher issue can block an update. A candidate still needs a fresh check for running games before exit.
* `--check` validates the saved watch scope, Steam inventory and configured store listings. It prints aggregate counts only and does not apply changes. It can read game drives. Skip it if a drive has reported an error. A successful check can include individual titles needing review.
* `--exit-if-idle` requests a normal exit of the same build in the same Windows session. The running instance checks for a hidden, responsive, initialized watcher, pending work and known games. Requests expire after four seconds. If refused, defer the update. This command does not install or restart anything.

Exit code 0 means the requested check or exit succeeded. Code 1 indicates a failed, incomplete or unhealthy check, 2 means disabled configuration or conflicting options, 3 means unavailable or busy, and 4 means timeout. The inventory deadline is 45 seconds. The other commands have a six-second deadline.

## Version 19 · RecompLauncher session evidence

* **RecompLauncher sessions** in the tray or **Ctrl+K → RecompLauncher** opens the latest recorded game. FrameDeck checks local game-output logs in the background. It reads at most the last MiB per changed log. It does not upload logs or keep a second copy.
* For recognized Astral Chain log records the card reports actual resolved frames, input and output sizes, preset, observed generator and GPU time per generated frame. The game’s last timing window and first report are separate. The FPS figure is the game's reported rate. Displayed FPS is not inferred from a multiplier.
* A saved setting can differ from the one used in the previous run. Availability messages alone never confirm activation. A fatal error in the latest log suspends FrameDeck’s automatic setup and helper startup for that game. Existing external Auto Scale rules remain under Lossless Scaling’s control.
* Other RecompLauncher titles may have different output formats or no logs. FrameDeck still checks their installation and displays the game EXE when verified.

## Version 18 · RecompLauncher

* Use **Launchers → Find games** or turn on **Watch non-Steam games**, then choose **Filters → RecompLauncher**. FrameDeck reads local format 4 installation records and the game's start program. It checks selected drives for a generated game EXE. The watch can detect new builds automatically. Use **Refresh games** for library-only entries. Shared or unmanaged locations are listed for review without a directory scan.
* External LSFG requires an eligible executable. Known native generation settings, loader conflicts and protection markers block startup. A launcher entry alone never authorizes a mod. Keep other generators and Lossless Scaling Auto Scale off when using built-in frame generation.
* Astral Chain 1.25.1 can use NVIDIA's signed upscaler with built-in FSR 3 generation. The optional DLSS button uses a pinned NVIDIA SDK archive, checks the runtime signature and hash and saves a local rollback copy. **Restore previous upscaler** restores the two original settings and moves the managed DLL into a backup. This Vulkan profile excludes Encore and the DLSS-G runtime because of an observed startup crash. No game data or runtime is redistributed.

## Version 17 · LSFG startup and diagnostics

* **Settings → Start Lossless Scaling with games** works with Auto setup and Game watch on the selected drives. A foreground Steam or supported non-Steam game with a verified FrameDeck Adaptive profile can now start Lossless Scaling through Steam. Turn the setting off to open it yourself. This switch leaves existing Auto Scale rules in place.
* **Check LSFG** in the tray, library filters or Ctrl+K lists profiles that need a closer look. Open a game to see its target, matched executable, last focus check and any startup problem. You can search for the EXE by name. Settings edits in Lossless Scaling refresh the scanned profiles in the background. Removing a profile through FrameDeck also pauses Auto setup for that game.
* FrameDeck checks the current installation and the saved rule against the scanned game files. Ambiguous Steam launchers can qualify through sustained foreground 3D activity from the exact saved game EXE. Overlapping rules, unverified loaders, conflicting generators and stale paths prevent verified game-triggered startup. The separate external-only option in version 34 can request the standalone app for protected titles. Existing rules remain under Lossless Scaling’s control, even if FrameDeck skips startup.
* Only the installed Steam app 993090 is requested, once per game process during this FrameDeck session. No executable from a profile is run. A manual exit is respected. If Steam takes over 30 seconds, the status shows an unconfirmed launch. Window or process matches cannot verify generated FPS. Use the Lossless Scaling overlay in windowed or borderless mode, with other frame generation switched off.

## Version 16 · Renderer detection and window recovery

Open FrameDeck normally to show the library, including when a copy is already running. **Minimize** keeps the window on the taskbar. **To tray** hides it. Click the tray icon or launch FrameDeck again to restore it. Reserve `--primary-tray` for quiet sign-in. Restore checks the monitor work area and recenters an unreachable window.

* With game watching enabled, FrameDeck can learn a rendering executable for an unresolved game from its focused window, full executable path, process start time and sustained Windows 3D activity. It requires at least six qualifying samples spanning ten seconds, a client area of at least 640 × 360, 5% activity throughout and a peak of at least 12%. Focus changes, unavailable counters, protected titles and ambiguous matches can prevent detection. This is a heuristic. It cannot certify which frames reached a monitor.
* The local record under `%LOCALAPPDATA%\FrameDeck\Renderers` uses the installation's build key, the relative path and the file's size and modification time. A changed file must qualify again. FrameDeck can queue external LSFG setup after the game closes. Existing profiles, manual holds and conflicts still take priority. A GPU reading cannot authorize an Encore DLL installation.
* For a recognized Lantern installation, two matching local session reports can identify the Vulkan presenter before the next launch. FrameDeck checks the exact engine path, presenter initialization, FPS records and process exit. Keep the engine's own frame generation off when using LSFG. A saved external profile does not establish in-game activation.

## Version 15 · Automatic non-Steam discovery

**Settings → Watch non-Steam games** adds installed titles to the same drive selection and background queue as Steam. Enable **Auto setup** and the Steam watch first. The non-Steam switch includes existing games and new installations. Use **Filters → Non-Steam games** or search for a launcher name to see what was detected. Disable the switch to stop further automation. Profiles stay in Lossless Scaling.

* FrameDeck reads GOG and Ubisoft registration, Epic manifests and local store markers, Xbox game configuration, game-like Unity and Unreal installs in common game folders, and executable fields from Steam shortcuts. It skips unrecognized standalone apps, shared download folders, linked folders and ambiguous targets. **Add or remove app** remains available for manual external profiles.
* Encore needs affirmative offline evidence. Known GOG product records for Cyberpunk 2077 and The Witcher 3 must agree with the game metadata and renderer. Other GOG or Epic installations need matching local offline catalog evidence for a reviewed executable, title and relative launch path. No account sign-in or remote library lookup is involved. The signed NVIDIA plugin checks still apply. Protected games are blocked. Store records alone cannot guarantee mod compatibility.
* External LSFG can work without offline metadata. Xbox profiles use a single executable declared by MicrosoftGame.config, without opening locked executables or placing files in the package. A matching profile still requires windowed or borderless play, capture support and other generators turned off. FrameDeck can ask Steam to start the installed Lossless Scaling app once per focused game process when a managed profile matches. It never runs the executable specified by the game record.
* The watch compares two snapshots before setup, pauses changes while it detects gameplay and rechecks the launcher and chosen renderer before editing. It records product build identifiers or available filesystem stamps. Some in-place changes do not update those stamps. Rescan to refresh the inventory. Existing user rules, conflicts, manual holds and unsupported layouts can prevent setup.

## Version 14 · Watch Steam installs

In **Settings**, enable **Auto setup** with the original [Encore 2.7.0 ZIP](https://github.com/SilyNoMeta/rtx-encore/releases/tag/v2.7.0), select your fixed drives, then enable **Watch Steam installs**. Keep FrameDeck running in the tray. The watch is a separate opt-in. Its first pass records completed Steam builds without installing anything. You can turn the watch off without removing game files.

* Every 30 seconds while idle, FrameDeck checks local manifests on approved Steam libraries. Two matching observations of a new completed build are required. Only one queued game is examined per check. Setup waits for recognized games to close. The tray menu opens Settings with the watch scope and latest result.
* For new titles beyond the built-in list, FrameDeck requires an unambiguous x64 Steam launch target, single-player and offline evidence, a compatible or upgradable pair of NVIDIA-signed DLSS-G and Streamline plugins, and a clean folder check. It recognizes direct launches and a matching Unreal shipping binary. Ambiguous launchers, protected games and conflicting loaders need review. Steam flags can be stale or incomplete. Use mods only where permitted.
* Full Auto setup can upgrade eligible older NVIDIA components before installing Encore Dynamic. If a mod does not qualify, FrameDeck checks eligibility for LSFG Adaptive. Check **Performance** for actual activation. Dynamic behavior varies by [plugin version](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/COMPATIBILITY.md). **Encore ready** finds newly recognized candidates in the current library. Games with external profiles explain their selection in **Why this setup**.
* For a non-Steam application, use **Settings → Add or remove app** or search **desktop** with **Ctrl+K**. Exit Lossless Scaling, pick an eligible 64-bit executable on a selected drive and confirm the external profile. Pick the same file again to remove it. This writes only Lossless Scaling settings and a backup. It never installs a mod in a desktop app. Some renderers cannot be captured.
* A completed build is identified by Steam ID, install folder and build number. Reinstalling the same build in the same location can therefore require manual review. Manual removal pauses setup for that game. To inspect an existing title, use the library. A manual rescan can still run Auto setup across the selected libraries.

## Version 13 · Session reports and sustained performance

* **Ctrl+K** understands “spikes” and “FPS” followed by a game title. **Ctrl+1** through **Ctrl+4** open Overview, Performance, Session and Auto tune for a verified Encore game. The tray also opens the session report.
* **Performance** separates estimated output, actual rendered FPS, and the median rate from batches of 300 software presentations. A dashed line marks the observed refresh goal when it is in range. With fresh GPU and Reflex data it compares the median GPU and simulation times with the source budget for that multiplier. A focused 30-second window can stay visible briefly after switching apps. A game's foreground menus may be included. These are observations and suggested tests. They cannot isolate a driver or confirm what reached the monitor.
* **Session** reads the latest matching Encore launch on demand. Switch between **Worst** and **Recent** to inspect intervals of 50 ms or longer. Nearby GPU dips and pacing timeouts are clues. No report is uploaded or saved automatically. The reader checks launch identity and excludes unstable transitions and background periods. It limits each input to 32 MiB and marks truncated reports as partial. A new launch can replace the source logs.
* **Monitor only** suspends new automatic changes without resetting a game's tests or restoring its files. Finish any outstanding test or pending change before switching. Existing safety pauses remain separate. Library scans respect the pause, and failed Encore verification blocks tests. Startup in primary tray mode defers the visual library until opened.
* Auto DLSS now checks the percentage of one-second intervals at goal, using the observed multiplier for each source frame. Legacy results remain readable. Retest to measure sustained coverage. Tuning checks the timing file's identity and contents, watches for focus loss and respects manual NR changes. A severe drop during the second NR pass can trigger a verified return to the original state. A severe drop on a new DLSS candidate can queue the best measured request for normal exit and pause further tests. The guard requires an eight-second sample below 25 rendered FPS and below half a baseline of at least 30 FPS.

## Library and live performance

* Use **Ctrl+K** for quick find. Type a title, initials, **Performance FFVII**, **GTA** or **Settings**, then use the arrow keys and Enter. **Ctrl+F** searches library metadata. **Esc** returns to the previous view or clears filters.
* **Library** uses local covers and banners. Missing artwork falls back to a title-specific illustration. No external artwork requests are made. **Configured** includes LSFG, Encore and SM86 profiles. A cached listing does not verify current game files. **+** adds a library and **F5** rescans the selected drives.
* **Overview** shows rolling 30-second frame timing from Encore’s CSV. **Performance** expands this with 1% lows, P99, input and output dimensions, the configured generation mode and Neural Rendering results. The estimated rate uses each source interval’s logged multiplier. A 1× interval contributes only one frame. Mixed samples are labelled. A live badge identifies an active session, including menus. Prior data is marked separately.
* **Auto tune** shows per-game results, recovery and retests. The ••• menu on the banner groups file and mod management. **Settings** contains the global automation switches. Paused games stay paused. Close the game before restoring or retesting.
* **Launchers** shows renderer reports. **To tray** hides the window and stops chart rendering while the enabled monitors continue. Reopen it from the purple FrameDeck icon. Nothing about the redesign requires reinstallation of the game mods.

## Launcher checks and live graphics trials

Open **Launchers** or the **GTA + Lichii FG** tray shortcut. Each card shows the requested configuration and the renderer’s latest available evidence separately. Close the corresponding apps before configuring or restoring. Use only where permitted. Configuring these profiles does not install renderers or start games.

* **Americas Launcher** uses the VODKA runner’s picture settings. The 4× preset requires a single detected RTX 30 or RTX 50 adapter, the supported mod files and a DLSS Follow report with both maximums at least 4× and no output reuse warning. FrameDeck requests DLSS, a 60 FPS base cap and 4× generation. The runtime status reports the applied multiplier and frames presented. Other runners and GTA V have separate configurations.
* **Lichii** uses its [integrated LSFG setting](https://git.nite07.com/nite/Lichii/src/commit/7088f677d2f65c338a5e72854a693af6ff624608/src/common/settings_enums.h) with Vulkan and a 240 FPS target. An existing Lossless runtime is required. Per-title overrides may take priority. If Lichii links to Eden, changes affect both and require confirmation. The [generation log](https://git.nite07.com/nite/Lichii/commit/faa4bd13a8374ee79fdc4d58658e1608224b434f) can report real and generated FPS separately. Builds without those counters may stay unconfirmed.
* For profiles backed up by FrameDeck, the tray checks for generation while the renderer runs. A positive current session report can trigger one notification per launch. Older logs, targets, idle states and missing evidence never trigger success. Backups stay in `%LOCALAPPDATA%\FrameDeck` as `before-vodka.ini` and `before-lichii.ini`. Restore merges only the changed fields and stops on conflicting edits.
* **Test menu edit** appears for a queued graphics change. To try a same-session comparison, apply just that change in the game menu, then select the button. FrameDeck checks the tracked settings and active profile, asks for permission to manage that edit and times fresh gameplay. Games that only persist changes on exit may require a new session. The monitor never clicks through menus. A saved value alone cannot prove the engine is using it.
* During a native graphics trial, eight seconds of valid foreground timing below 25 rendered FPS and below half the measured baseline stops the trial. FrameDeck schedules rollback on normal exit and pauses tuning for that game. A live switch can still stall the engine. If that happens, save progress and restart the game normally.

## Auto tune for game graphics

Open a managed Encore game in **Auto tune**, or use **Auto tune results** from the tray. Enable **Game graphics** in Settings separately, with Auto NR and auto tuning on. The monitor can stay minimized. By default, native graphics trials apply after a normal exit and are measured over three gameplay windows on a subsequent launch. FrameDeck never closes your game.

* If a measured profile falls short, FrameDeck can test one existing high setting at a time before dropping render resolution. It holds the current DLSS scale, model, output and NR choice steady. No graphics changes are selected for mixed readings, suspected caps or missing load data.
* In 007 First Light it checks existing per-user DWORDs in `HKCU\Software\IO Interactive\007 First Light`. GPU trials consider volumetric fog first and preserve Ultra shadows. CPU tuning only considers a high level of detail. [Performance testing](https://wccftech.com/how-to/007-first-light-pc-performance-analysis-tuning-guide-how-to-get-best-experience-on-pc/) informed the shortlist. FrameDeck uses numeric steps, since preset labels can vary.
* For Expedition 33, Forgive Me Father 2 and Final Fantasy VII Rebirth it checks existing `GameUserSettings.ini` files for [Unreal scalability groups](https://dev.epicgames.com/documentation/unreal-engine/scalability-reference-for-unreal). GPU trials consider shadows and effects. CPU trials consider view distance and foliage. Only a recognized value of 3 or 4 is lowered by one. A missing or unsupported settings file is left alone. Use Retest game after the game has created a new profile.
* Up to two trials are allowed. A candidate must meet the target, gain at least 3% real or estimated FPS, or meaningfully improve lows and P99 together. Regressions in lows, frame time, stalls or throughput can veto it. Weak results queue a rollback on exit. Similar gameplay improves reliability. A stored value can be verified, but games may ignore it and different scenes affect results. Only independent display measurements can confirm delivered FPS.
* **Restore graphics** with the game closed undoes managed edits in reverse order. Backups are local under `%LOCALAPPDATA%\FrameDeck\Benchmarks\Graphics`. Manual changes to tracked values interrupt the trial. To set a new baseline, use **Retest game**. Turning off monitoring suspends automatic follow-up. Textures, output resolution, drivers, clocks and saved games are left alone.

## Live DLSS trials and bottleneck checks

Open **Auto tune** for a managed game. Enable Auto DLSS and **Live DLSS trials** in Settings. Both are optional. Auto NR must also be enabled. FrameDeck uses the saved NR result throughout the DLSS search. Leave the monitor in the tray and play normally. A change may briefly hitch.

* FrameDeck edits only Encore’s SR model and render-scale settings, with a backup. It waits for focused gameplay and checks the game executable, live process, active NR, Dynamic FG, output resolution and runtime context. No keystrokes or clicks are needed for SR trials. A changed settings file is insufficient evidence. Two matching observations must confirm the requested model and both render dimensions before timed samples begin.
* A game can switch models while continuing to use its original render dimensions. When the change is unconfirmed after 18 seconds of elapsed time, FrameDeck tries to restore the request while the game is focused, ends live changes for that session, and prepares the pending trial on a normal exit. Focus loss can delay verification or recovery. Startup-only overrides are checked again next time. FrameDeck never closes or relaunches your game. [Encore’s changelog](https://github.com/SilyNoMeta/rtx-encore/blob/main/CHANGELOG.md) describes live model changes and restrictions on some DirectX 12 paths.
* Live mode aims for up to four scored combinations per search. There are at most four forward live requests per game process. The model-change budget reserves room to return to a previous winner and assumes two prior swaps when joining a long session. The game may impose tighter limits. Turn **Live DLSS trials** in Settings off to use the longer launch-by-launch search.
* Load checks use the [NVIDIA utilization counter](https://docs.nvidia.com/deploy/nvml-api/620/api/structnvmlUtilization__t.html) for a single NVIDIA GPU, VRAM occupancy and CPU time of the busiest individual game thread. They run locally. The live view shows the last available reading. Trial labels use the majority of the three windows. GPU load of at least 95% suggests a GPU limit unless both resources are busy. A thread at 88% or above with GPU load at or below 85% suggests a CPU limit. Lower values on both can reflect a cap or a wait. Live mode avoids blindly reducing detail on these misses.
* These are clues. GPU activity and VRAM usage include other apps. High VRAM occupancy alone does not establish memory pressure. A busy thread can spin while waiting. Scenes and frame caps matter. This feature does not change clocks, drivers, unrelated game files or save data.

## Auto DLSS for the game monitor

Enable **Auto DLSS** in **Settings** and open **Auto tune** for a managed RTX Encore game. Keep Auto NR on and play offline with DLSS and Dynamic Frame Generation active. FrameDeck holds the saved Neural Rendering choice steady while testing different combinations. The tray menu has **Auto tune results**. Tray startup uses the monitored drives when game watching is enabled.

* FrameDeck measures your starting setup first. It checks the reported model and both dimensions of the input and output, with at least 720p output. It uses three separate 30-second foreground timing windows after warm-up. Interrupted samples and unconfirmed overrides do not score. Short sessions can require another launch. Different scenes, menus and caps can influence the result.
* Every window must meet the estimated output target and the rendered FPS floor for at least 90% of measured seconds and on average. The rendered floor is 60 FPS through 240 Hz, then one quarter of the target. For example, 360 Hz requires 90 rendered FPS and 360 estimated FPS. Each window also needs a 1% low of at least 35 FPS, P99 frame time at most 30 ms and at most 1% stalls. Each column shows its weakest value. Encore timing estimates throughput from real frames and reported multipliers. Only independent display measurements can confirm delivered FPS.
* The search steps down after a miss and probes higher detail after a pass. It ranks passing candidates by render scale, from Ultra Performance through Performance, Balanced, Quality, Ultra (75%) and DLAA. It tests J and K on recognized 310.2+ SR libraries in the 310 series and considers M and L on newer builds. It favors K at higher scales, M at Performance and L at Ultra Performance when available, guided by [NVIDIA’s model recommendations](https://www.nvidia.com/en-us/geforce/news/nvidia-app-dlss-4-5-dynamic-multi-frame-generation-available-now/). This is a search heuristic. It can skip combinations and cannot judge artifacts or personal preference. If all tested settings miss, it labels the miss and keeps the best compromise for throughput, pacing and detail.
* When a live trial is unavailable, each normal game exit can prepare one new [Encore preset and render scale](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/SETTINGS.md). Before applying a new setting, FrameDeck needs matching foreground evidence from the last 45 seconds and a matching final game report. If evidence expires, the change waits for another matching session. FrameDeck never restarts a game. Reopen it normally to test the next pair or verify the saved choice. Results stay in `%LOCALAPPDATA%\FrameDeck\Benchmarks\DLSS240-<SteamID>.json`. Nearby `FrameDeck-DLSS-*.bak` files in the game directory preserve the previous settings. **Pause all DLSS trials** leaves the current pair in place. Close the game to **Retest game** or **Restore & pause**. External preset and scale edits take priority.
* Only FrameDeck-managed, verified offline profiles with a verified NR result, working Dynamic FG and live SR telemetry qualify. LSFG, online and protected games are excluded.

## Hands-free Neural Rendering

**Auto NR** is a separate opt-in for FrameDeck-managed RTX Encore games. Close games before enabling it. On a scan, eligible offline games with recognized native DLSS Super Resolution and Frame Generation files get the following setup.

* FrameDeck caches the [Neural Rendering 310.9.16 archive linked by Encore](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/README.md) and verifies the archive and extracted runtime against pinned SHA-256 hashes. Allow about 254 MiB per game and one cached copy. An unrelated file at the destination is left alone. This adds no loader to games using only LSFG.
* On the first setup, FrameDeck saves the original settings beside the loader as `FrameDeck-before-NR.jsonc`, hides the opening menu and stats, and requests SR preset K for the RTX 30 profile on recognized 310.2+ libraries in the 310 series. Custom preset choices are preserved. [NVIDIA explains why K is a useful RTX 30 default](https://www.nvidia.com/en-us/geforce/news/nvidia-app-dlss-4-5-dynamic-multi-frame-generation-available-now/). This request applies through Encore. The driver or game can pick another model. Check **Performance** for any reported preset.
* **Insert** opens or closes the menu. **F7** shows or hides stats. **F8** toggles NR. The former Ctrl + Alt shortcuts also work on default profiles. Existing custom shortcuts take priority. Check **In-game shortcuts** in the tray menu. Before enabling Auto NR, make sure F8 has no other game or system action. FrameDeck can check Encore bindings only.
* **To tray** keeps FrameDeck running. Click the tray icon or reopen the executable to return. Right-click to exit. For optional sign-in launch, a Windows Startup shortcut to the executable with `--primary-tray` starts minimized with only the primary Steam library after initial setup. **Rescan** checks all selected drives.
* [Neural Rendering](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/NEURAL-RENDERING.md) changes the appearance of the reconstructed image and uses GPU time. Installing the runtime leaves the effect off by default. The game may need to prepare the model at launch. Having a file on disk does not establish that the feature is working.

### Automatic comparison

1. Enable **Auto NR** with the game closed. This is a separate choice from Auto setup and from v6's manual comparison. Keep FrameDeck open or minimized and play offline with DLSS and Frame Generation running. No manual toggle is required.
2. FrameDeck waits for a recognized game in the foreground and stable frame timing. It measures 30 seconds per pass with warmup. It sends F8 to switch modes only after checking the game process, current status, shortcut assignment, modifier keys and focus. It checks for a newer report from Encore and a saved NR setting before accepting the change. An unconfirmed switch stops the test. A game, overlay or global shortcut could also respond to F8. Windows or the game can ignore simulated input.
3. FrameDeck keeps NR enabled only when the performance test passes. Otherwise it keeps it off. It sends a second F8 only when needed to return to the winning setting. See **Performance** for both measurements. Similar scenes give better comparisons. The tool measures performance and cannot evaluate the look of the image.
4. An unchanged game profile keeps its result across restarts. Manual changes after the comparison take precedence. **Retest NR** clears the saved choice. A different driver, rendering size, output size, detected model or FG mode can start a new comparison. A change during the second pass cancels that pair. Losing focus breaks the current measurement. An interrupted switch has a local recovery record so FrameDeck can restore the previous NR setting when the game is closed. Results and recovery records stay under `%LOCALAPPDATA%\FrameDeck\Benchmarks`.

The high-refresh heuristic requires average estimated output at least equal to the target, at least 90% target coverage with no more than a five percentage point drop from the off trial, real FPS at least one quarter of target and at least 60 for a 60+ Hz screen, at most 10% real FPS loss, and at most 15% lower 1% lows with a 40 FPS floor at high refresh. It also rejects P99 over 30 ms, P99 degradation over 20% and stall rates over 1%. The target comes from the verified display of the foreground game. Timing history alone cannot identify a display or determine whether NR helped. Earlier logs may span different settings. Only a live pair measures both NR states.

Turning off Auto NR pauses installation and comparison. The shortcut backup is saved beside the loader as `FrameDeck-before-keys.jsonc`. If you want to undo the initial preferences, close the game first, preserve later edits, and copy the saved JSONC back over `rtx-encore.jsonc`. **Remove mod** archives FrameDeck's NR file with the mod if its hash still matches. Previously supplied runtimes stay in place.

## Auto setup

Enable **Auto setup** once with the trusted Encore ZIP. A manual **Rescan** applies setup across the selected libraries. With Game watch, startup skips bulk in-game installations. The optional **Auto LSFG for all games** setting can still add missing external profiles. Check the selected drives first.

* **Encore Dynamic** takes priority for verified offline games with an eligible DLSS-G and Streamline pair. An existing managed LSFG rule can be retired during this switch. Enable DLSS Frame Generation in game and leave Smooth Motion off. Check **Performance** during play for activation, render input, display output, multiplier and estimated FPS. A lower input resolution is normal with upscaling. Neural Rendering is a separate, optional effect.
* **Runtime upgrade** checks installed components across eligible titles on watched drives. FrameDeck downloads the [NVIDIA Streamline 2.14.16 SDK](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.16) from GitHub if missing, checks archive and DLL hashes, saves the originals in `%LOCALAPPDATA%\FrameDeck\RuntimeBackups` and replaces the matched set. This is experimental. A file match cannot guarantee gameplay compatibility. Keep the backup. Close the game and select **Restore originals** before updating, verifying files or uninstalling the game. Recovery refuses to overwrite unrelated changes. DLL swaps cannot add missing game integration.
* **LSFG Adaptive** uses a separate full-path profile when the rendering executable is unambiguous and no conflicting generator is detected. Protected games require the external-only option or an explicit profile. Requires Lossless Scaling with saved settings. Auto setup may ask the running utility to exit normally and restart it to load changes. Turn off in-game generation for these profiles. Keep Lossless Scaling running and play windowed or borderless where external capture is permitted.
* **Skip or keep** covers excluded drives, uncertain installations, existing SM86 installations and custom profiles. Automatic game modifications require offline evidence. LSFG works externally and has separate compatibility requirements. For an installed Encore title that fails in play, exit the game and choose **LSFG Adaptive** to switch on eligible setups. FrameDeck does not infer failure from a temporary menu state. **Resume auto** clears a manual pause and rescans. A settings or profile backup is local to the computer.

## Library status

Use the **Encore installed** and **LSFG profiles** filters to see which route is configured. Full-path Auto Scale filters are read from Lossless Scaling. The app can show matching cached Steam titles and named FrameDeck profiles for Epic, GOG, Twitch and Ubisoft without touching an excluded game drive. Cached entries confirm a profile exists. They do not confirm a current installation or runtime performance.

A fixed multiplier option in the SM86 menu is a configuration choice. It cannot certify that the game supports that multiplier or dynamic changes. FrameDeck checks for a recognized executable, offline evidence, suitable versions of the native DLSS-G and Streamline files, and potential conflicts before offering Encore Dynamic.

For **Expedition 33** using Ultimate ASI Loader, ClairObscurFix and UE4SS, and **FFVII Rebirth** with UE4SS, **Add Encore alongside** is available on recognized layouts after a separate confirmation. Automatic installation never takes that path. The former uses the release's ASI plugin. The latter uses a separate version.dll. Both leave the existing mods in place. These combinations are experimental. Close the game and choose **Remove mod** to back out if they conflict. See [the developer's installation guide](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/INSTALLATION.md).

## Dynamic first

FrameDeck prefers **RTX Encore Dynamic** for eligible offline games with a recent native DLSS-G and Streamline combination. If the runtime accepts it, Encore changes the multiplier during play to follow the display showing the game. This third-party route is experimental. NVIDIA's [official Dynamic MFG override](https://www.nvidia.com/en-us/geforce/news/nvidia-app-dlss-4-5-dynamic-multi-frame-generation-available-now/) is an RTX 50 feature. A target is no guarantee of delivered FPS.

1. Obtain [RTX Encore 2.7.0](https://github.com/SilyNoMeta/rtx-encore/releases/tag/v2.7.0) separately if you trust it. Save the untouched release ZIP beside FrameDeck or in Downloads. FrameDeck checks both archive SHA-256 and loader SHA-256. Matching a release cannot establish safety or permission to mod a game.
2. Close the game. Choose **Install Encore** or **Use Encore** for a managed SM86 install. FrameDeck moves the verified previous setup to a dated backup and installs one loader, a Dynamic configuration and a marker. Manual installation leaves the game's NVIDIA files intact. Unknown conflicts and hand-edited SM86 settings block migration.
3. Use permitted offline play only, in DX12. Enable DLSS Frame Generation in game. Press **Insert → Frame rate** and check Dynamic. The target follows the game monitor. Experimental 5x and 6x are disabled. See [Encore's controls](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/FRAME-GENERATION.md) and [settings reference](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/SETTINGS.md). FrameDeck checks listed versions and a title-specific 2.12.128 combination. Exact builds and each game still need confirmation using the [compatibility guide](https://github.com/SilyNoMeta/rtx-encore/blob/v2.7.0/docs/COMPATIBILITY.md).
4. **Performance** reads the latest local performance CSV from the game's `rtx-encore-logs` folder. Play for at least 30 seconds, and leave the report open. It refreshes automatically and summarizes continuous timing rows, including 1% lows and sustained multipliers. Missing or unsupported rows can leave the result unavailable. A varying multiplier cannot confirm target accuracy. Verify source and output FPS in the overlay. Encore handles adaptation live. This path does not run the separate SM86 tests or change the game's graphics menu.
5. **Restore SM86** brings back a verified previous install. **Remove mod** disables Encore and saves its files and logs to a separate folder. Close the game first. The LSFG Adaptive button can perform the switch for eligible titles. Never run two generators together.

## Optional SM86 benchmark and auto tune

**Benchmark** appears for a verified, editable SM86 installation. Close the game, select its entry and check the target Hz. The primary display supplies the initial rate. When the game has focus, the first capture follows its monitor unless you entered a custom target. Fractional modes reported as 239 Hz are treated as 240. Check the target when using multiple displays or if detection fails.

1. Click **Start benchmark**. Start the game normally or choose **Launch via Steam**. Use the same DX12 offline save, graphics preset, resolution and DLSS Super Resolution setting for every pass. Allow shaders to finish compiling. Keep dynamic resolution off. For the baseline, turn in-game Frame Generation off. The mod loader remains installed for timing.
2. Optional automatic capture starts after 12 seconds of continuous active timing in the focused game. Menus can trigger it. For a precise start, leave automatic capture off and press **Ctrl + Alt + B** in gameplay, or choose **Capture in 8 s** and return to the game. Play through a repeatable section. After a two-second warmup FrameDeck measures 30 seconds. It checks the foreground process and rejects gaps, wrong frame counts and resolution changes. The success chime means the pass is complete. If sound is muted, check the app after about 35 seconds.
3. Exit the game normally after each pass. The next configuration loads on restart. Turn FG on for 2x, 3x and 4x, matching the menu multiplier where available. Use **Skip pass** with the game closed for unsupported modes. If the mod never produces a timing session with DLSS on, use **Stop and restore** before trying **Lossless Scaling**.
4. A fifth pass appears for Streamline 2.11+ within the 2.x series. **Game** sets `MaxGeneratedFrames=0` to let the game and runtime choose. Select **Dynamic** and the target in game if offered. Skip this pass otherwise. Version alone cannot establish support. The test requires at least two different FG multipliers each observed on 3% of real frames. A varying count alone cannot prove the game targets your refresh rate. FrameDeck never forces 6x. See [Streamline modes](https://github.com/NVIDIA-RTX/Streamline/blob/main/docs/ProgrammingGuideDLSS_G.md) and [SM86 options](https://github.com/sdli1995/dlssg_for_sm86/blob/main/docs/INSTALL.en.md).
5. After the final exit FrameDeck restores the original configuration, then applies the best qualifying setting with **Undo** if different. Check the game's own FG menu again. An interrupted trial has **Restore trial** in the library. Use this version to restore before opening earlier versions. A closed game and intact managed files are required.

Real FPS uses the mod's CPU frame intervals. The 1% low is the reciprocal of the mean of the slowest 1% of intervals. P99 shows the upper frame-time tail. Est. FPS adds the logged generated counts. Scanout, image quality and click-to-screen latency are unmeasured. Timing can affect performance. The scene and graphics options are up to you.

The scoring heuristic gives up to 55 points for estimated output capped at the target, 22 for real FPS and 23 for 1% lows. It penalizes spikes and higher multipliers. Generation needs at least 40 real FPS and 25 FPS lows. It loses eligibility for more than 20% degradation in either measure, over 30% worse P99 or a spike increase over one percentage point. A new candidate must beat the current score by over three points. No comparable FG pass means no automatic change. These are tuning preferences, not guarantees. Retest if driver, graphics, or display settings change.

Only the latest comparison per game is stored in `%LOCALAPPDATA%\FrameDeck\Benchmarks`. Old scores are display-only. SM86 appends detailed logs to `dlssg_sm86\logs\frame_timing.txt` inside the game. Logs may contain local paths. Keep them private. Normal profiles disable detailed timing.

## LSFG Adaptive

Use **Game setup → Set up LSFG** with the game and Lossless Scaling closed. Pick **240** or your display rate. Check the EXE, then choose **Save profile**. For games with several executables, FrameDeck favors a unique shipping renderer and excludes common launchers and anti-cheat helpers. Each profile matches a full path. Only the focused game can use the active scaling session.

A local `dinput8.dll` may handle controller input or load another mod. Its name cannot tell FrameDeck what else it loads. FrameDeck preserves the file and flags possible conflicts. Check other mods before setting up external scaling. A detected second generator or an unresolved installation still needs attention.

**Protected and online games** can use **Auto LSFG for all games**, including Fortnite when the rendering EXE is verified. Use it only if permitted, with other frame generation turned off. FrameDeck opens the standalone app at startup and leaves window matching to Lossless Scaling. Check its overlay during play. If a game blocks it, stop. [Epic does not certify third-party tools](https://www.epicgames.com/help/c-34254770/c-40491939/a15028164).

This feature requires a separately installed copy of [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/) with the 3.2.2-style profile schema. Check the mode and shortcut shown. Use a windowed or borderless game and turn off any other frame generation first.

For automatic activation, fully exit the game and Lossless Scaling including the tray icon. Select **Save profile** and confirm the rendering executable. This uses the selected Adaptive target and preserves the configured LSFG 3 or 4 model. It switches managed FG to Off. Restart Lossless Scaling and focus the game. Check its overlay. Auto Scale relies on Lossless Scaling's own filters. Each target stays fixed until updated here. Actual performance depends on hardware and the game.

FrameDeck backs up `settings.xml` beside the original before replacing it. **Remove profile** deletes that FrameDeck entry and pauses automatic setup for the game. Other profiles are preserved. Restart Lossless Scaling after changes. Recognized matching Auto Scale rules block enabling managed FG. Custom filters, manual toggles and in-game FG cannot all be detected. Avoid stacking generators. FrameDeck never force-quits a game or utility.

## Scanning and preferences

Search and display filters leave scan scope unchanged. Previous Auto 2x and Auto Dynamic settings retain their original behavior until upgraded. Turning automation off leaves existing files alone. FrameDeck stores the approved archive path and skipped Steam IDs locally alongside drive preferences. Enable only if you trust the pinned archive and have permission to mod the games.

* **Manage libraries** lists local fixed and removable drive letters. All are selected on first launch. Uncheck a failing drive before scanning. Remembering your selection saves only excluded letters under `%LOCALAPPDATA%\FrameDeck\exclude.txt`. Newly attached drives are included on the next launch unless their letter is excluded. Reopen Drives to pick up a disk attached while FrameDeck is running.
* The scan checks Steam's registered libraries, custom Steam folders at the root of each drive, and common Games, Epic, GOG, Xbox and Ubisoft folders. It does not crawl arbitrary personal directories. **Add library (+)** adds another game parent folder for this session. Network shares, optical drives and directories linked through junctions are unsupported. Missing libraries and some games behind launcher permissions can remain undiscovered.
* **Ctrl+F** searches titles, Steam IDs, modes, features and drive letters. **Esc** clears filters. **F5** rescans. Use the filter for installed games, candidates, detected DLSS, blocked FG titles or cached entries.
* An existing installation displays its actual INI multiplier. Change it with **Apply** and use **Undo** to swap back to the previous setting. The game must be closed. The loader, six payload files, original install marker, configuration and eligibility checks must pass. Manual edits lock the control. These settings do not require the original ZIP.
* The details panel reads the last 512 KiB of the mod log for a matching executable. A runtime redirect means the runtime loaded. It cannot establish actual FPS or frame generation, and old logs can include previous sessions.

## Which option?

* **Super Resolution** works on RTX 30 in supported games. FrameDeck opens NVIDIA App and shows the per-game steps. NVIDIA App controls the actual override. Use preset K for the original DLSS 4 transformer where offered. If no override is available, use the in-game DLSS menu.
* **Frame Generation** on RTX 30 is experimental third-party code. It may cause crashes, visual artifacts or worse input response. Only use in permitted offline single-player games without anti-cheat. Do not use on protected, online or competitive titles. File checks cannot establish permission or safety. Never disable security protections for a mod.

## Library and mode checks

FrameDeck reads Steam's local library index, installed manifests and cached game metadata. It supports binary appinfo v41 and the v42 shard format. Search by title, App ID, mode or feature such as DLSS FG. The list can include demos and utilities. Inventory works offline without accounts or Steam API credentials.

* Keep the Steam client drive selected to read cached modes and names. Libraries on excluded drives can appear as cached entries without inspecting their game files. Enable the non-Steam watch for supported launcher installs or add an external profile individually. Removable drives can be inventoried. Mod installs require a fixed local disk.
* **Offline likely** uses single-player categories and a cached Steam compatibility flag for offline play. These flags are hints, sometimes from Steam Deck or other platforms. They cannot detect the current game session, launcher activation requirements or every anti-cheat system. Some games still need a first online launch. The [007 First Light FAQ](https://ioi.dk/007firstlightgame/faq) explains its offline campaign and online features.
* Encore installation requires a verified Steam ID and rendering path, offline evidence, native FG components and a clean scan. Multiplayer, mixed-mode, unknown, incomplete, linked, conflicting and protected installs are blocked. A game appearing in the library does not imply support. SR means Super Resolution. FG means Frame Generation. Folder checks are limited to 8,000 directories per game.
* Compatibility references include the [Steam appinfo format](https://github.com/SteamDatabase/SteamAppInfo) and [Steam category list](https://github.com/BlueBoxWare/steamdb/blob/main/data/categories). A client update or stale cache can leave games unclassified.

## Optional SM86 mod

1. Close the game. Use only a copy you trust of [SM86 0.4.2 x64](https://github.com/sdli1995/dlssg_for_sm86/releases/tag/0.4.2). Leave the ZIP in Downloads or choose it in the app. SHA-256 must equal `492bbd0c8429af27cf74dabcd51f733c56993d0e2ccf176c503c19ef090b2133`. This identifies a specific build. It does not certify safety.
2. Select a game. **Add library (+)** accepts a Steam library, steamapps or steamapps\common. SM86 uses reviewed layouts. Encore can also identify games by their launcher evidence and plugin inventory. Two existing Frame Generation libraries are required. A match does not confirm the game's menu, renderer, version or mod compatibility. The app rejects several common conflicts and anti-cheat markers. Do not remove those files to get around the check.
3. Choose **2x** first. Confirm the target folder and trust prompt. The app stages the package's version.dll, an English configuration and the six DLLs under dlssg_sm86. It leaves native Super Resolution alone. Installing does not launch the game.
4. Start in DX12 as usual, enable Frame Generation if offered and compare input response. **Rescan** updates the short log summary. Runtime loading alone cannot verify generated frames.
5. Close the game, choose **Remove mod** and confirm. This moves the managed loader, configuration and data directory including logs to a dated FrameDeck-off folder next to the EXE. Backups use disk space. Keep them until satisfied. Remove before updating the game. Settings changes keep a one-step undo file inside the managed mod folder. A changed loader, missing EXE or incomplete install may need manual review.

[Official NVIDIA hardware support and overrides](https://www.nvidia.com/en-us/geforce/news/dlss-4-5-geforce-game-ready-driver/)
