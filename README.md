# FrameDeck

A Windows game library, graphics compatibility and performance helper. Runs locally without a service or account. Game telemetry stays on your machine. Independent of NVIDIA and the third-party project.

![Play with a synthetic Steam library](play-preview.png)

*Sample library and simulated performance data. [See the Launchers page](launchers-preview.png).*

## Download for Windows

[Download FrameDeck.exe](https://github.com/mwmeyers03/framedeck/releases/latest/download/FrameDeck.exe) · [Release notes and SHA-256](https://github.com/mwmeyers03/framedeck/releases/latest)

Keep **FrameDeck.exe** in one permanent folder and point shortcuts there. Exit FrameDeck from its tray menu before replacing that file. Windows may warn about an unsigned download. Verify the release hash before opening it. FrameDeck does not download or run updates in the background.

## FrameDeck 2.6.0

### Review a game before you change it

- **Play and Setup health** separate LSFG rules linked to a game from profiles that still need a manual check. Choose a group in Coverage to see the games. A profile or target cannot confirm capture or generated frames. Native NVIDIA DLSS FG needs a supported game switch and hardware. Lossless Scaling uses an optical-flow fallback.
- **Launch checks** hold conflicting store registrations and recheck the selected installation before dispatch. If two stores claim the same folder, confirm their install locations and rescan. A cached listing is never launch authorization.
- **Scan details** shows the slowest folder check and time spent waiting for each launcher index. When both drive groups have folder timings, compare the system drive with other drives. Their checks can overlap. A repeat scan can start one long local check earlier if the previous scan showed that group finishing later.
- **Sessions** compares compatible runs side by side. Review which build a sample belongs to and what the counters measured. Frame time, displayed output, generated frames and input latency are different quantities.
- **Safer changes** recheck the renderer and previously reviewed files before applying supported changes. If Play preferences change or become unreadable, history pauses. Choose **Reload preferences** to read the current pins and choice. A recoverable interrupted save keeps history off until you choose otherwise.
- **Incomplete scans** now distinguish missing, linked, offline and inaccessible folders when the cause is known. Review the affected games in Play or Setup health. After correcting the problem, choose **Rescan (F5)** from the partial report. This repeats the ordinary library scan using your existing automatic setup preferences.
- **Compare starts** in Scan details separates the first available controls from the full Play callback and cover loading. Compare similar starts with the same library size and scan status. These timings cannot tell you when a game finished launching.
- **Manage libraries** keeps exclusions for disconnected drives. Clear **Save drive choices on this PC** for a one-time scan that leaves your saved choices intact. Auto setup rechecks the reviewed settings before saving.
- **Timing checks** reject drifting frame timestamps and repeated samples. If you lose focus, the dashboard can show the last focused reading. Play waits for a new focused sample. A software presentation rate cannot establish generated FPS or display output.

### Return to a game and check the evidence

- **Show in Play** takes you from the library to the selected installation. Reopening an already loaded Play page from the tray keeps your search and game cards.
- **Scan details** separates reopening Play from a new startup. If the last cover takes a while, you can see how long it waited for the worker, lookup and decoding, and delivery to the interface. The times cover work inside FrameDeck and exclude screen presentation.
- **Launch checks** recheck recognized in-game settings and competing generators before starting a game with a matched automatic optical-flow rule. If the check stops a launch, review the in-game setting and Lossless Scaling rule, then press **F5**. Missing files and unreadable locations need different attention.
- **Sessions** shows when FrameDeck last checked the foreground game and when it last accepted a sample. A changed history file pauses saving. Choose **Review file** to compare the counts before reloading. Reopen a report preview if its source changed.
- **Renderer readings** expire independently of the next poll. For a log without a reliable sample timestamp, the check time tells you when FrameDeck read it. A fresh check alone cannot establish current output.

If FrameDeck reports an interrupted settings save, close the app. Keep both the settings file and its pending copy. Review the choices in both before restoring a file. Recheck Auto setup, Game watch and the selected drives after recovery. Rolling back the executable does not undo preference changes.

### Find a launch and investigate a delay

1. In **Play**, choose **Last launch timing** within five minutes of a launch request. Look for time spent checking the installation, waiting for Play or handing the request to Windows. A launcher can open before you select a game. FrameDeck reports game and helper activity only when it can link those events to the request.
2. In **Sessions**, press **Ctrl+F** and enter a title, store, installation number or local date (YYYY-MM-DD). Use **Comparable** to find runs with an earlier match. Clear the search to return to the full list. Short runs, excluded readings and unlinked records have separate filters.
3. If two frame generators appear to be active, open **Output check** from the game card. Check the in-game switch and the scaling profile before keeping one generator. FrameDeck withdraws conflicting rates from comparisons and reports. A launch request, helper window or presentation rate alone cannot prove generated frames.

**While loading**, use **Ctrl+F** to search. A cached or incoming title fills the search field. Only **Check & play** starts a fresh launch check. For Steam, FrameDeck checks the chosen library for games sharing the same folder and checks other selected libraries for the same Steam ID. If a move is in progress, let Steam finish, check Storage in Steam and press **F5**. Press **Esc** to cancel a pending check before dispatch. A request already sent to a launcher cannot be recalled.

**Output check** can preview a local text report. When the current sample matches the game and route, the preview can show software render and presentation rates, frame times and long intervals. It identifies separate or uncertain sampling windows and leaves generated FPS, display output and latency unknown without a suitable measurement.

**Game setup** previews what resuming automatic graphics checks will allow. Removing a pause leaves the game settings and shared scaling profile untouched. For a proposed automatic generator change, FrameDeck checks the chosen executable again before writing. An executable over 128 MiB needs manual review on this path. If a switch fails and the old rule cannot be restored safely, check Game setup and the current scaling profile before enabling one generator.

Keep your existing settings and shortcuts. Resolve interrupted history or preference saves before downgrading. An earlier release may rebuild the cached library preview. [Rolling back the executable](#update-or-roll-back-in-the-same-folder) does not undo settings changes.

## FrameDeck 2.5.1

### Check the right installation

Play checks Steam, Epic Games and Ubisoft Connect records again before handing off a game. If a store update, moved installation or conflicting record interrupts a launch, finish the update in the launcher and rescan with **F5**. The scan report separates unavailable drives, incomplete entries and cached games outside the scan. Other launcher folders can be inspected in parallel when eligible.

Covers stay attached to the installation that requested them. When a local source offers several matching images, FrameDeck prefers a clearer cover over a thumbnail. Sessions and local reports now apply the same checks to software timing and renderer samples. Changed settings, conflicting counters, future timestamps and short samples withhold rates and explain what to check next.

### Start with Play

Pin a game or search with **Ctrl+F**. Use **Ctrl+K** to jump between games, tools and settings. On eligible Steam starts, search and **Check & play** are available while other launchers are still loading. Provisional matches can change. FrameDeck checks the selected install and its launch conditions again before dispatch.

### Check what actually happened

- Open a game's output check to see its saved setup, launch observations and the next useful check. A target is a preference. It cannot confirm capture, generated FPS or latency.
- A supported in-game NVIDIA path and external optical-flow scaling are different options. Use one generator at a time. An open helper or a scaling surface alone does not establish that either produced frames.
- For supported sessions, inspect the render average and software presentation median. FrameDeck flags unmatched windows and withdraws expired readings. These rates use different statistics, so subtracting one from the other cannot count generated frames.
- Preview the local text report before saving it. The report leaves out game names, paths, identifiers and raw logs. FrameDeck does not upload it.

### Keep control of changes

Review a scaling target before applying it. For a reversible target edit, FrameDeck checks that the current file and backup still match before offering confirmation, then checks again during undo. If a file has changed, review the newer setup first. Manual choices and holds remain in force. Background startup asks Lossless Scaling to stay minimized. Third-party windows can still appear.

*The screenshots use synthetic games and timing examples.*

[Early Play](early-play.png) · [Example output report](output-preview.png) · [Release history](VERSIONS.md)

## FrameDeck 2.3.0 preview

Play opens with a persistent sidebar, a featured game and its setup or latest sample. Use the view button next to search to switch between covers and a two-column list. The star pins a game. Hide the spotlight to fit more cards, then select artwork to bring it back. Page Up and Page Down move between pages. When paging from a card, keyboard focus moves to the preview so an accidental second key press cannot launch the next game. Ctrl+F searches the current page, Ctrl+K finds pages and games, and Escape cancels a pending launch check.

On a normal start with Game watch enabled, FrameDeck accepts search while it checks the Steam catalog. Cached names are search hints only. Your query carries over when full Play opens. **Check & play** appears for eligible Steam titles before the full library is ready. Choose one to verify the current installation and request a Steam launch. This step checks the selected game again and defers automatic profile changes during the check. A changed installation, conflicting settings or a manual hold can require review in the complete library. Other stores and rescans keep the normal verification path.

**Background only** uses the helper's registered minimized start. FrameDeck also checks for a settings window that opened in the first 100 ms before its window listener was attached. FrameDeck leaves existing sessions and manual opens alone. A brief flash remains possible.

## FrameDeck 2.2.0

The library reads the Steam app index in batches and keeps search controls mounted as unchanged titles move between scan stages. Game watch requests a second observation after four seconds for a newly seen installation or an eligible pending FG setting. Busy sessions, retry deadlines, launch checks and manual holds still apply. The four seconds start at first detection.

For a verified minimized Lossless Scaling launch, FrameDeck can ask the first matching settings window to minimize without activation. The check is limited to the new process and expires after four seconds. A brief flash remains possible. Opening the helper yourself bypasses this check.

On a verified managed Longshot 4× setup, Game watch can carry the existing choice to compatible stable builds. It checks the launcher records, renderer, graphics components, backups, GPU, other generators and saved game preferences. Unsupported or changed inputs stay on hold. A saved 4× choice does not establish presentation rates. Check the live session report after an update.

Settings has separate controls for build carryover and the Start menu launcher link. Shortcut recovery first needs to observe an existing managed link. It only restores it after a matching stock rewrite with the prior launcher still available. Deleting or customizing the link retires the saved choice. A preserved stock copy sits beside a repaired link with a unique backup suffix. Undo for a carried installation checks ownership and moves matching additions into the backup, preserving shared settings.

## FrameDeck 2.1.1

A rescan immediately shows searchable names from the previous list, marked out of date. Select a name to filter while the fresh scan runs. Launch and setup stay locked until the checks finish. File verification uses Windows CNG and independent graphics checks share the bounded folder worker pool.

If an Encore game has no supported settings file, the guide shows what to check in game. Missing settings cannot establish whether the game has been launched. A missing FFVIIHook installation blocks the optional Rebirth override. Check the in-game FG setting first. Keep other generators off and verify output in motion.

FrameDeck skips optional profile grouping while Lossless Scaling is running. Existing profiles can still start automatically. The title and tray show the release version. Hover over the version below the logo for the exact file identity and path.

## FrameDeck 2.1.0

Play, Library and Health distinguish Encore installations from verified saved FG requests. Select the Encore breakdown to inspect every installation, the saved subset or games that still need a check. Each row keeps its reason and next step. Library’s Configured filter follows the same saved routes as Play. The broader inventory remains under Filters → Mods and profiles. A saved request does not establish generated output. Failed settings checks stay visible across navigation until a successful check or a fresh scan.

### Build 150

**Settings → General → Background only for Lossless Scaling** is on by default. Matching games still request automatic FG with **Start Lossless Scaling with games** enabled. FrameDeck uses the installed Steam helper’s verified minimized command. If it cannot verify a quiet start it leaves the helper closed. Use the LSFG button or tray menu for a manual request. The helper may briefly show its window before minimizing. Leave it in the tray to avoid repeated starts. FrameDeck does not force-hide windows or override an explicit open. A running process cannot confirm capture or generated FPS.

The same default applies to **Open Lossless Scaling with FrameDeck**, which remains a separate opt-in. **Auto LSFG for all games** manages profiles independently. Profile edits wait while the helper is open or starting. FrameDeck leaves existing sessions alone. To allow a Steam window fallback, turn off background only and confirm. FrameDeck leaves the helper’s own Windows startup and tray settings unchanged.

### Release identity · Review build 148

Find the running version below the logo, on the window title or in the tray. Hover over the version for the executable path. In Explorer, open **Properties → Details → Product version**. The Windows file version keeps the installer build number in its third field. Run `FrameDeck.exe --version` with redirected output to identify a file without opening the app. See the [version history](VERSIONS.md) for earlier builds.

### Output and recovery · Review build 147

**Play → Verify output** opens a per-game check. A card can also point to a hold, conflicting generators, or an incomplete install. In-game DLSS FG, external LSFG interpolation and an Encore request are distinct paths. Keep only one generator active. With recent games enabled, a matched active Encore sample up to ten seconds old can show **Timing**. The check is a timestamped snapshot. Reopen it to refresh. Open it to compare rendered average FPS, median software presentation FPS and rendered frame times. The sampled rates do not measure generated-only FPS or what reached the display. Last sample in the spotlight is historical.

**Game setup → Lossless Scaling** previews the executable, old and new target, shared membership and preference before saving. **Undo target** is available in the same editor for an existing Keep LSFG rule when the binding stays unchanged. Review other changes using the available backups. A changed install, preference or profile can block the operation. Exit the game and Lossless Scaling before editing.

### Coverage and discovery · Review build 146

**Play** shows saved in-game FG, matched Lossless Scaling (LSFG) profiles, Encore requests and unverified setups. Select a group to open Health. In a short window, use **Coverage**. **Manual** overlaps these groups and includes saved preferences and pauses. A match, a target or a plugin file cannot confirm generated frames.

**Health → Guide** explains the evidence for each game, what to check next and how to verify output during play. **Check LSFG** compares existing matches against the saved Auto Scale rules, target, executable and overlaps. It runs locally without saving profiles or starting the helper. **Check DLSS settings** checks supported preferences separately. Review changes before rescanning. F5 runs your existing automation.

**Pause setup** saves a per-title FrameDeck hold for eligible installations without removing anything. Existing scaling rules can still run. Use **Game setup → Resume auto** or **Clear choice** to reverse it. Graphics preference and tuning pauses are independent.

You can search provisional titles during a scan. Launch and setup stay locked until checks finish. **Scan report** shows stage times and warnings for the latest scan. Discovery overlaps independent folder reads with a three-worker limit. Secondary drives share one sequential reader.

## FrameDeck 2.0.0 · Build 145

FrameDeck starts GPU detection while the interface loads. Large Steam libraries on the Windows drive use up to three concurrent manifest readers. Game Watch reuses parsed records only when their contents still match, checks the game folder again and performs a fresh install check before changes. Other drives stay sequential. A slow hardware query can hold automatic changes until detection succeeds.

The renderer report follows a single running standalone Lichii in a sibling `Lichii-<build>-Direct` folder, even when you use its taskbar shortcut. The directory name can survive upgrades. FrameDeck uses it only to locate the report. It does not install or launch that copy. The executable, mod marker and log directory must be present. Ambiguous processes, linked paths and stale readings cannot confirm output.

The portable report separates experimental generation from DLSS upscaling and identifies optical flow when the renderer explicitly reports it. Three consecutive base-only intervals can now identify missing generation even after a 4× request is reduced to 2×. If the current mod reports startup failure 170 with a restart required, save your progress, exit Lichii completely and open it again. Returning to the library keeps the same process. A restart is a retry, with no guarantee of recovery.

At 30 real FPS, 4× produces at most 120 FPS. At 60 real FPS it can reach 240. A display target alone cannot establish the achieved frame rate. Check motion, image quality and input response. On supported GPUs prefer native DLSS Frame Generation where the game provides it. Use only one generator. If Lossless Scaling still shows **Unscale** for your game after an emulator reset and the overlay has disappeared, unscale once and refocus the borderless game for ten seconds. Check both counters again. No automatic hotkeys or profile edits are used for this check.

## Version 143 · Follow the Lichii build that is playing

When a reviewed update arrives during play, the renderer report follows the running edition. It identifies the edition selected for the next launch separately. If several Lichii processes are open or FrameDeck cannot match the running program to a reviewed edition, the live report waits. The library and update choices stay in place.

## Version 142 · Recover Lichii updates and explain DLSS-G retries

Choose **Launchers → Lichii 4× → Shortcuts → Add Lichii 4× to desktop** to open your selected library directly. **Lichii 4x - FrameDeck** points to this FrameDeck.exe and follows reviewed updates when you keep the app in place. The same menu offers game shortcuts and Explorer’s Send to entry. Existing shortcuts and the stock taskbar icon stay unchanged.

When the retained Lichii 4× archive is missing, FrameDeck can use an identical reviewed delivery beside the app to restore it. Your library selection and rollback choice stay in effect. A damaged file is never silently replaced.

The renderer report can now explain a rejected setting, an unconfirmed presentation, a small window, missing inputs or failed Reflex startup in compatible editions. If the renderer rejects the initial 4× options and accepts a temporary 2× request, the report distinguishes that retry from a hardware cap. Only fresh renderer counts establish the actual multiplier.

## Version 141 · See when Lichii is ready

FrameDeck can now confirm when a compatible Lichii 4× window reaches your game list. The renderer report distinguishes a scan, visible titles, no visible results, paused play and a game waiting for measurements. A library launch alone cannot confirm generated frames. Older editions still report the launch handoff and use their renderer logs.

The optional signal stays in Windows session memory. It contains only process and timing identifiers and a screen state. FrameDeck discards measurements that cross a reported pause or a new session. Output still comes from the selected renderer’s presentation records.

## Version 140 · See which Lichii build will open

**Play** and the tray show the selected 4× library and reviewed build. The standard launcher stays available. A mismatch warning means standard Lichii may be using a portable folder or a redirected profile. The current 4× build uses the Windows roaming Lichii library, including a configured Eden junction. If a package is missing, **Check library and build** takes you to the choices. FrameDeck won’t open the old separate profile automatically.

**Launchers → Lichii 4× → Add 4× update…** keeps the verified pair in `%LOCALAPPDATA%\FrameDeck\Lichii4x\reviews`. The first 4× launch also retains a reviewed delivery from `Lichii-ports` beside FrameDeck. Moving FrameDeck afterwards preserves that retained release. Keep the original numbered pair for recovery and keep `Lichii-715.fdpack` beside FrameDeck for the bundled fallback. A complete installation from 139 can retain just its review if its archive was lost. Use the original pair to restore missing components. Removing retained reviews can change which build wins. Choose **Use bundled Build 715** for an explicit rollback. The application and support files are checked before the choice changes.

New editions can reuse a matching signed NVIDIA upscaling model from an older local cache. Actual frame generation still depends on the renderer and driver. The report checks for advancing measurements even if Windows delays a log timestamp. See the [Vulkan loader layer filters](https://github.com/KhronosGroup/Vulkan-Loader/blob/main/docs/LoaderLayerInterface.md#layer-filtering) if a custom filter blocks pacing. FrameDeck leaves those overrides in place.

## Version 139 · Keep your Lichii library through 4× upgrades

**Launchers → Lichii 4×** compares the standard emulator’s build number with the selected 4× edition. When a reviewed update is ready, close Lichii and Eden, choose **Add 4× update…** and select either numbered file from the pair. Keep the .fdreview and .fdpack together. FrameDeck checks both files before activating the update. Repeating an interrupted import reuses intact files. The next 4× launch prepares the newest reviewed edition in its own folder and carries forward existing mod preferences. **Use bundled Build 715** pins the original preview until you choose **Resume upgrades**. These choices preserve the separate-library option.

This private upgrade path accepts builds reviewed locally under the same Windows account. Windows protects the review record for that account. Other programs running as that user can create records too. Use only your own reviewed builds. An ordinary Lichii update never authorizes a new renderer. A compatible source port and build are still required, and the stock taskbar shortcut continues to open stock Lichii. File verification alone cannot confirm generated frames.

## Version 138 · Lichii 4× with your existing games

On an RTX 3080 with the reviewed local Build 715 package, open **Lichii 4×**. The package defaults to the build-715 interface and regular Lichii profile, including a configured Eden junction. Games, settings, saves and caches stay in place. The emulator can update that shared profile during normal use. **Play → Choose 4× library → Use separate library** switches back to the older portable setup without deleting either profile. Use **Use my library** to return. The choice also applies to the tray, Home Menu and FrameDeck 4× shortcuts. Ordinary Lichii shortcuts remain stock.

The preview uses an existing local MFG runtime and requests Vulkan DLSS-G 4× for this process. Games without motion data use experimental fallback inputs that may cause artifacts. A request, a missing reading, or a 60 FPS game counter alone cannot establish output FPS. Check the renderer report while playing. There is no LSFG fallback in this mode. Close Lichii and Eden before switching. Check files verifies the archive before first launch or the staged application afterwards. Reviewed builds have separate folders. A stock update or unknown ZIP cannot silently replace the renderer.

The private build uses SDL controller support. The optional Switch 2 Bluetooth bridge requires WinRT headers matching the bundled Qt library and is omitted from this preview.

## Version 137 · Read frame generation counters from the build 715 port

FrameDeck understands the frame counters emitted by the experimental Lichii 715 port as well as the earlier portable renderer. It distinguishes a 2× renderer cap from the requested 4× mode and explains missing frame inputs or a too-small output window. Stock 715 does not emit these portable measurements. Reading the format does not install the port or verify output.

## Version 136 · Go from a portable launch to the next check

After opening Lichii 4× inside FrameDeck, use **Renderer report** on the message bar to check measured output. A failed handoff links to **Files and recovery**. A slow check stays unconfirmed. The links open the relevant section without retrying the launch or repairing files. Dismissing a message keeps late results from replacing it.

## Version 135 · See measured Lichii output first on Play

The portable Lichii line on **Play** prefers two adjacent measured intervals, with total FPS, measured multiplier, real and generated rates, then the configured multiplier. A single reading is labeled **Latest interval**. Two intervals averaging 2× with a 4× request or three confirmed intervals without extra frames appear in amber. Hover or use a screen reader for the full reading. Values expire after 12 seconds and cannot prove panel output.

## Version 134 · Jump straight from the tray to portable updates or your last sample

Right-click the FrameDeck tray icon and open **Lichii 4×**. **Updates and rollback** and **Files and recovery** take you to the matching controls. **Last sample in Sessions** appears when a recent-games recap is in memory. Opening a section never starts the emulator or switches builds.

## Version 133 · Find a faster display and check pacing after play

When a recent 240-target Lichii 4× or VODKA check finds the window on a slower screen, FrameDeck looks for an active display at nominal 240 Hz or higher and suggests its resolution and refresh rate. It never moves the window. The portable **Sessions** recap can also show the largest reported wait from a recent 300-present batch when both slow base intervals and timing counters support it. Overlapping waits cannot identify the CPU or GPU as the cause.

## Version 132 · Play through Lichii 4× from File Explorer

Choose **Launchers → Lichii 4× → Add Send to shortcut** once. In Windows 11, right-click one local XCI, NSP or NRO, then choose **Show more options → Send to → Lichii 4x**. The shortcut points to your stable FrameDeck.exe and contains no game path. Each launch checks the current portable build and scaling conflicts. This leaves file associations alone. To remove it, open `shell:sendto` in File Explorer and delete the Lichii 4x shortcut.

## Version 131 · See the last display and 2× limit after play

The Lichii sample in **Sessions** includes the resolution and refresh rate of the display containing the Lichii window when available at the check. It distinguishes a fixed 2× mod override from a repeated-frame limit when the fresh renderer and mod counters agree. The display reading covers one check, even if you moved the window during play. No monitor identifiers are saved.

## Version 130 · Drop a Lichii update onto Check a build

Drag a ZIP or `lichii.exe` onto **Check a build…** under **Lichii updates**. Alternatively, save one file named `lichii.zip` or `lichii.exe` in `%LOCALAPPDATA%\FrameDeck\Lichii4x.update` and open Launchers. With both present, choose one explicitly. The check never starts the emulator and the switch still requires confirmation. Game drop targets continue to accept only XCI, NSP and NRO files.

## Version 129 · Check a portable Lichii ZIP directly

Choose **Lichii updates → Check a build…** and select a local ZIP or `lichii.exe`. A standard single-volume ZIP up to 512 MiB may contain one `lichii.exe` up to 128 MiB at the root or one folder down. Use the executable directly for ZIP64, commented or unusually large packages. Only a reviewed frontend with your existing runtime is eligible. FrameDeck ignores other archive files, verifies the executable again after confirmation and keeps rollback independent of the archive. The catalog still recognizes only **B4EEC1ED**. A stock ZIP does not become a 4× build.

## Version 128 · Page through Quick Find results

Use **Page Up** and **Page Down** to move by one screen while typing. Arrow keys still move one result at a time. FrameDeck prepares the visual details of results as you scroll, keeping keyboard actions and screen reader names available immediately.

## Version 127 · Faster search after a library scan

Quick Find can now open before Library has built its full filters. It prepares only the initial title choices until you search for games. Exact launcher commands such as **Lichii updates** skip the remaining titles. Searching still includes the entire list and preserves numbered installations.

## Version 126 · Keep staged builds out of your standard shortcuts

Ordinary launcher shortcuts skip the portable update folder as well as the active and recovery folders. Use long directory names when a DOS alias could point into one of those locations. A staged executable cannot supply a live Lichii reading through these paths. Use **Lichii updates** to check an edition and **Lichii 4×** to open the verified portable copy.

## Version 125 · Retry a portable switch and go back in one place

A busy emulator or a changed local update file leaves **Retry check** under Portable updates. Retrying runs the checks again and requires a fresh confirmation. After a successful switch, **Switch back to** identifies the previous edition. Recovery from an unfinished switch takes priority. Only approved portable builds are eligible.

## Version 124 · Find portable updates and recovery without launching Lichii

Type **Lichii updates** or **Lichii repair** in Play or Ctrl+K to jump to the relevant section. You can also search for **Lichii rollback** or **Lichii backup**. The links open the controls without starting an emulator, switching builds or repairing files.

## Version 123 · Keep a later pause separate from earlier 4× results

After three adjacent, valid intervals with 4× configured and no added frames, a check with the portable emulator in focus can leave a dated note in **Sessions**. An earlier measured stretch in the same process is labeled separately. A menu or focus change may explain the pause. The note stays in memory and never counts as evidence of frame generation.

## Version 122 · See why 4× can miss 240 FPS

The Lichii recap in **Sessions** and **Launchers** separates the configured multiplier from the measured average. It counts time below 237.6 FPS by checking each interval against full 4×, then the configured multiplier, then actual output. At 56 real FPS even full 4× produces 224 FPS. At 60 real FPS, 2× measured with 4× configured points to a generation shortfall. These calculations use interval averages. They cannot establish a CPU or GPU bottleneck, input latency or monitor delivery.

## Version 121 · Discover local portable updates

**Launchers → Lichii 4×** checks the exact file `%LOCALAPPDATA%\FrameDeck\Lichii4x.update\lichii.exe` alongside the installed edition. A different reviewed frontend with matching support files gets a switch button. FrameDeck verifies both copies again and asks before switching. Use **Check files** to refresh or **Check a build…** to choose another location. Discovery leaves files in place and works offline. Only **B4EEC1ED** is reviewed today. Standard Lichii updates stay independent.

## Version 120 · Find the latest Lichii reading in Sessions

Open **Play → Sessions → All games** for the last measured Lichii 4× stretch, even with no other history. **Renderer report** goes to Launchers. **Clear sample** forgets the reading and chart without removing game history or CSV sets. New readings can appear during play. FrameDeck keeps this sample in memory only, even with local saving enabled. It may include menus and is never attributed to a particular title.

## Version 119 · Check 4× results after leaving Lichii

Open **Launchers → Lichii 4×** after play to see the last continuous sample FrameDeck observed. It shows average real and generated FPS, how often the renderer reported four frames, and the share of measured time in intervals averaging at least 240 FPS. The live chart covers up to one minute. The recap can cover a longer uninterrupted stretch. Gaps start a new sample. The renderer counters cannot verify physical display output. Coverage may include only part of a game. The summary stays in memory until a newer one replaces it, you clear or disable recent games, or FrameDeck exits.

## Version 118 · Drop a game onto Lichii 4×

On **Play**, drop one local XCI, NSP or NRO onto **Lichii 4×** to play it. You can also drop it onto **Play a file…** in Launchers or type **Lichii file** in Quick Find to use the file picker. The file stays where it is. The same guarded launch checks run for each route. Windows may block dropping from an app running at a different privilege level.

## Version 117 · See when 4× is configured but no extra frames are arriving

The portable tray can show one early hint if three consecutive intervals report 4× configured and zero generated frames. This requires a matching foreground process at check time and at least 15 real FPS in each interval. A menu or lost focus can explain the result. Pauses after a positive report stay quiet. Two fresh positive intervals can still trigger the usual measured reading.

## Version 116 · Faster access to Quick Find

Quick Find opens without preparing every game’s actions. Typing a partial name builds the tool list for fuzzy search. Pasting an exact Lichii shortcut skips that step. Tool labels are reused across searches until the inventory changes. Play routes, review decisions and launcher selections are still checked separately.

## Version 115 · Check a new Lichii build and keep a way back

In **Launchers → Lichii 4× → Check a build…**, choose a local `lichii.exe`. The check is read-only. Switching requires a separate confirmation and a reviewed portable build that uses exactly the same 13 supporting files. The catalog currently includes **B4EEC1ED** only. A stock update can stay in its own folder. Existing shortcuts keep opening your reviewed portable edition.

## Version 114 · Recover portable files even when both local copies are incomplete

If **Repair copies** cannot find a program file, choose **Launchers → Lichii 4× → Recover from backup…** and select `lichii.exe` in a complete local copy of the same reviewed portable package. FrameDeck checks all 14 file hashes before adding missing files. It leaves existing files alone and skips unrelated files, settings and saves. This requires your existing portable profile. Keep the emulator closed until recovery finishes.

## Version 113 · Create game shortcuts without a temporary .lnk

FrameDeck now builds and checks a Windows shortcut in memory before saving it to your desktop. The Lichii 4× shortcut action no longer requires Windows Script Host or a writable Temp folder. Existing shortcuts are preserved.

## Version 112 · See why Lichii is below target in the tray

The portable Lichii tray reading can now explain a fixed 2× mod setting or a repeated-frame limit when fresh MFG Unlocker counters agree with the renderer. With full 4× and two slow base intervals, it suggests checking the game’s base cap. The same samples drive the tray and Launchers. No new polling or automatic settings changes.

## Version 111 · Where time went between presents

When two recent 4× samples show a slow base rate, Launchers → Lichii 4× can show the largest reported delay per frame and the average interval between presents. This requires matching timing reports 300 presents apart in the current session. Waits can overlap and do not establish a CPU or GPU bottleneck. Only measured renderer counters contribute to generated FPS.

## Version 110 · Get a fresh reading when switching Lichii games

You can return to the library and start another game without restarting Lichii or FrameDeck. When the standard or portable frontend logs a new game start, the tray can report measured output again, even at the same multiplier. Portable alerts still need two complete intervals. FrameDeck uses the start time and discards the game name and ID. A missing start record keeps the previous notification limit.

## Version 109 · Choose the right Lichii setup for your GPU

**Launchers** separates game controls from **Files and recovery**. The portable edition offers a direct link to standard Lichii setup when available. A detected RTX 5060 gets native 4× guidance for supported titles. RTX 40 gets 2× guidance. The experimental portable launcher stays specific to the desktop RTX 3080. FrameDeck never substitutes one edition for the other.

## Version 108 · Put a game on your desktop with Lichii 4×

On **Launchers → Lichii 4×**, choose **Create desktop shortcut…** and select a local game. Open the new shortcut to start directly with the portable renderer. It points to your stable FrameDeck.exe, so the usual package, hardware and scaling checks still run. FrameDeck never overwrites an existing shortcut. The shortcut contains your game’s name and path and may sync if your desktop is synced. Delete it to undo. Move the game or FrameDeck and you’ll need to recreate it.

## Version 107 · Find launch conflicts and missing files together

The Lichii 4× check reports hardware requirements, custom launch overrides, external Auto Scale conflicts and package issues together. FrameDeck displays only recognized environment variable names. A blocked launch can still get a read-only file check. Repair and launch keep their original safeguards.

## Version 106 · Keep portable 4× launch settings consistent

The dedicated Lichii 4× launch ignores twelve inherited Lichii debug flags that can switch off DLSS-G or change pacing. This affects only the new portable process. Both Longshot and portable Lichii stop on custom implicit Vulkan layer paths or an explicit pacing-layer disable. Only portable Lichii also checks `VK_LAYER_PATH`, `VK_INSTANCE_LAYERS` and `EDEN_STREAMLINE_DIR`. Each launch targets its own renderer. Standard Lichii, your system environment and saved preferences stay unchanged.

## Version 105 · Catch the 60 Hz screen before changing graphics settings

Recent Lichii and VODKA reports can show the desktop resolution and refresh rate of the display containing the main window. The game can render at a different resolution. A 240 FPS renderer sample on a 60 Hz display still reads 240 FPS. For portable Lichii and the 4× VODKA profile, FrameDeck flags displays below nominal 240 Hz. It does not measure panel output or move the window.

## Version 104 · See when Lichii caps a 4× request

The portable renderer may reduce a 4× request before it counts frames. FrameDeck now shows **2× configured · last reported request 4× (capped)** when the renderer reports that limit and the next interval agrees. A preference change can go unreported if it leaves the effective mode unchanged. Otherwise the report shows the configured multiplier alongside measured output. Missing plugins, unavailable Vulkan features and manual switch-offs clear old readings and get specific explanations.

## Version 103 · Play a local game directly in Lichii 4×

Select **Play a file…** under **Launchers → Lichii 4×** or its tray menu. Choose one local XCI, NSP or NRO on a fixed drive. FrameDeck passes it to the verified portable emulator with the usual 4× setup. The same command works in a Windows shortcut, for example `FrameDeck.exe --lichii-4x "C:\Games\Example.nro"`. The path is visible to Windows and Lichii. FrameDeck does not store it in the library. You still need your own working portable profile. Opening a file cannot confirm compatibility or output.

## Version 102 · Keep the right Lichii files together

FrameDeck can recognize multiple reviewed portable builds from the executable and select the matching files automatically during launch, verification and repair. **Check files** shows a short package ID. This release recognizes the original **B4EEC1ED** build. Standard Lichii updates stay separate. New portable builds need review and their own complete file hashes before FrameDeck can use them.

## Version 101 · Catch missing recovery files before you need them

**Launchers → Lichii 4×** flags missing backup files during its automatic package check. Choose **Check files** to verify the contents of both local copies without making changes. The report counts missing files in each direction. **Repair copies** checks again before filling gaps. Stock updates belong in the standard Lichii folder.

## Version 100 · Understand dips below 240 FPS

The **Lichii 4×** chart explains whether dips came with fewer than 59.4 real FPS, incomplete 4× generation or both. Full 4× requires 60 real FPS to reach 240. Small misses within 1% still count below the exact target, but do not trigger troubleshooting advice in the chart. It also recognizes 240 FPS achieved at lower multipliers. These are interval averages. They cannot diagnose a CPU or GPU bottleneck.

## Version 99 · Faster Quick Find in large libraries

Quick Find reuses visible rows as you type, caps partial matches and checks every command for an exact match. It still clears a selection if a shortcut changes underneath it. Play, Health and Library also reuse the installation labels until a title, location, ID or library order changes.

## Version 98 · Keep the selected renderer report in view

Jump to a renderer from Quick Find, the tray or Launchers. FrameDeck leaves room for the report and its details, then keeps the report in place while delayed shortcuts, charts and setup checks finish loading. Scrolling or moving to another control releases the position.

## Version 97 · Keep your place through library updates

Game watch updates an existing game in place in the library order. Rescanning keeps a unique matching installation selected and can return you to Game setup. If the selected copy disappears or becomes ambiguous, choose another row before acting. Search and store filters stay in place. Press Enter in Library search to focus the selected exact match.

## Version 96 · See how often portable Lichii holds 240 FPS

Open **Launchers → Lichii 4×** during play. The live chart covers up to 60 seconds of verified renderer intervals. Each bar represents a complete interval. Its height compares average output to 240 FPS. Read the time at or above target, lowest interval average, and base versus generated rates. These are software counters. They cannot establish panel scanout or individual frame pacing. The chart uses the existing samples in memory while recent games are enabled.

## Version 95 · Start portable Lichii from the system tray

Right-click the FrameDeck tray icon and choose **Lichii 4×**. Open the portable library, start Home Menu or jump to the renderer report. When recent games are enabled, the menu can show the last measured two-interval result with its check time. The shortcut uses the same package, GPU and Auto Scale checks as Play.

## Version 94 · Catch short bursts of 4× that settle back to 2×

Portable Lichii tray notices wait for two consecutive measured intervals. They show configured and measured multipliers, base FPS and generated FPS. If a 4× request later settles at a 2× average or returns to full 4×, FrameDeck can send up to two corrections per recognized game session. Launchers still shows individual readings and the longer rolling average.

## Version 93 · Repair the portable Lichii package and its backup

On **Launchers → Lichii 4×**, close both emulators and select **Repair copies**. FrameDeck checks the 14 pinned program files in both local folders, restores missing files in either direction and verifies the result without launching anything. It never copies profile data or replaces an existing file. If a file has changed or both copies are missing, repair stops. A partial repair can be retried. The ordinary Open button still checks and restores only the components needed to launch.

## Version 92 · Open the Lichii edition you asked for

Search **Lichii 4x** or **Home Menu 4x** in Ctrl+K for the portable library or menu. **Lichii** and **Switch Home Menu** use standard shortcuts. Each exact command stays with that edition if a shortcut or package disappears, even when another app or game has a similar name. On Play, Enter on an exact Lichii search focuses its button so you can confirm the edition. You can still reach a game with the same name through Library.

## Version 91 · Tell matching installations apart

Library, Health and Quick Find now use the same installation numbers as Play. Look for the number, drive and numeric store ID when two games share a title. Search **Benchmark** or **Game setup** with the full title, then use ↓ to choose a copy. Numbers follow library order and can change after a scan. You can search for **#2** in Library or Health.

## Version 90 · Keep the two Lichii editions separate

In Quick Find, **Lichii** and **Home Menu** select the standard shortcuts. If a shortcut is missing or loading, Enter cannot open the portable edition by mistake. Use **Lichii 4x** or **Home Menu 4x** for the portable edition.

## Version 89 · Go straight to a renderer report

On **Launchers**, use **Jump to** to reach your apps or a renderer report. In **Ctrl+K**, search **Lichii 4x FPS**, **stock Lichii FPS**, **GTA output** or **Longshot FPS** when available. Selecting a report opens the relevant section without launching a game. The welcome page also offers portable Lichii and its report before you select game libraries.

## Version 88 · Faster page changes for large libraries

Play, Health and Quick Find reuse the same game and build identifiers while the installation details match. A change of store, folder, ID or build invalidates the cached identifiers. Settings, launcher commands and permission to launch are checked separately.

## Version 87 · Choose the right installation

Full titles come first in Play, Library and Health searches, except in chronological Recent checks. If your Play filter hides the exact title, press **Enter** to reveal it in All. When multiple installations match, choose a numbered card or use **↓** in Quick Find. The numbers follow library order. Hover over a matching cover to see its folder. **Ctrl+Enter** on Play focuses an exact launcher name before partial matches, so **Lichii** and **Lichii 4x** go to different buttons.

## Version 86 · Consistent launch checks in Quick Find

In **Ctrl+K**, type **play** followed by the full title. Exact title commands take priority over longer names. Games that need review open Game setup. A review result cannot turn into a launch while the search is open. Play, Quick Find and Library check again for changed settings and launch routes after preparing a request. The Library still lets you explicitly launch a reviewed game when the existing safety checks allow it. Standalone launcher shortcuts remain separate.

## Version 85 · Explain a portable 2× result

When Lichii requests 4× and two consecutive intervals each average 2×, **Launchers** can check the local mod status for a fixed override or a repeated-frame limit. It needs a matching process and time window, a base rate within 10% of the last interval and at least 1.9× measured output under the 2× limit. Missing or conflicting status leaves the ordinary renderer report in place. FrameDeck leaves your mod settings alone. Lichii, VODKA and Longshot reject status files that change between two reads.

## Version 84 · Refresh setup advice as eligibility changes

Play and Health update when the same game gains or loses a verified DLSS layout, offline status or Encore upgrade option. Search results follow changes to preference errors. Unchanged rows reuse their identity checks. Starting a game still rechecks the current installation.

## Version 83 · Check launcher output on Play

Play shows a timestamped line below the launcher buttons when a tray check finds measured output for portable Lichii, standard Lichii or VODKA. The line uses existing checks, clears after 12 seconds or a missed reading and stays off when recent games are disabled. Open **Launchers** for details or historical logs. No extra polling or history files are needed.

## Version 82 · See whether 4× holds up

On **Launchers**, the portable Lichii report shows both the last interval and a rolling average over two to five consecutive intervals. It adds up reported frames and divides by total sample time. **4× on 540 of 720 presents** means 180 presents fell short. The report includes base-only intervals and clears the average after a gap, mode change or restart. At 30 real FPS even full 4× gives 120 FPS. Keep the game focused when comparing results. These are renderer counters, which cannot measure physical display output.

## Version 81 · Open the portable Switch Home Menu directly

On **Launchers**, choose **Home Menu 4×**. In Play or Quick Find, search **Home Menu 4x**. This uses the separate RTX 3080 profile and requires system files in that profile. The original **Switch Home Menu** shortcut still opens standard Lichii. Use full paths for standard shortcuts. FrameDeck rejects DOS short directory names and destinations in the portable and recovery folders. A launch request does not confirm generated frames.

## Version 80 · Faster Health and search

Health builds its search index as you filter. Play, Library and Quick Find also defer abbreviation matching until a query needs it. You can still type **FFVII**, **Lichii 4x** or a retry reason. Health updates all tab counts together and refreshes search results as Game watch changes a game’s status.

## Version 79 · Pick up launcher changes automatically

With **Play** or **Launchers** visible, FrameDeck periodically checks the supported local shortcuts on selected drives. A background check is due every 90 seconds. It waits during detected gameplay, launch checks and interaction with the shortcuts. An unchanged list keeps the same buttons. A new launch still rechecks the selected drive scope and the actual shortcut target. Use **Refresh launcher shortcuts** on Launchers for an immediate check.

## Version 78 · Find any detected launcher from Play

Select **All apps** to expand the launcher shortcuts on **Play**. **Ctrl+F** searches all detected shortcuts, including ones outside the compact row. Try **Lichii 4x**, **stock Lichii**, **Switch Home Menu**, **GTA**, **Recomp** or **Uplay**. Shortcut paths stay out of the search index. Game filters still apply to games.

**Ctrl+Enter** focuses the first matching app. When the search finds apps alone, **Enter** also focuses the first match. Choose a shortcut and press **Enter** to open it. If games match, plain **Enter** uses the featured game’s action. **Esc** clears the search. Opening a store or emulator can still require choosing a game in its library.

## Version 77 · Protect settings while saving

**Configure FG** for VODKA and **Change FG only** for Lichii now use the same locked write as Streamline setup. FrameDeck checks for profile changes since confirmation and keeps a recovery copy when restoring. Active wildcard Auto Scale rules can block either setup because they may match the renderer. **Ctrl+K** can open the portable Lichii edition directly with a search for **Lichii 4x** and routes pending Longshot changes to their status.

## Version 76 · Keep launcher checks off the window thread

Renderer checks for Longshot, Americas Launcher and both Lichii editions now run in the background. The Launchers page and the tray share a single read when their checks coincide. A slow result cannot re-enable an old Streamline action. The portable Lichii card can also report a recent measured interval through the tray.

## Version 75 · See measured output from Americas Launcher

**Launchers → Americas Launcher** shows VODKA’s measured base and output FPS when the running renderer provides matching counters. A fixed 2× override, a pending change or a disagreement between the selected and presented counts gets a separate explanation. The card, tray and Longshot use the same checks for current readings.

## Version 74 · Repair portable Lichii on open

**Launchers** checks the installed portable package in the background. If files or entire pacing and Streamline folders are missing, **Open Lichii 4×** can restore them using the local recovery copy. A game SDK update in FrameDeck leaves this package on its original runtime versions.

## Version 73 · Check what Lichii actually generated

Open **Launchers** for separate [Lichii 4× and standard Lichii reports](#lichii-and-nvidia-streamline). The portable card shows average output, real and generated FPS, and how consistently the renderer achieved 4×. The standard card distinguishes a fixed request from an adaptive target, including when the game switches to optical flow. Both retire old results on a new game. Stock Streamline verification runs in the background and can be canceled before saving.

## Version 67 · Follow changes made during a scan

**Health → Recent checks** now distinguishes automatic changes made during a **Library scan** from individual **Game watch** attempts. Search those labels to see each source. For watched builds, a scan reports new shared LSFG rules after readback and automatic Encore or Auto Scale setup after the route finishes. An unexpected generator or an unconfirmed profile calls for review. An unchanged scan leaves the previous result in place.

Scan results appear when the new inventory is accepted, with the time they were added. The list covers automatic setup for watched games. Manual changes, profile consolidation and ordinary inventory refreshes do not create results. The recording preference and 64-build limit apply to both sources.

## Version 66 · Keep your place during setup

During a single automatic Game watch setup, Play and Health keep the current page on screen. Controls pause until the check finishes. Health updates changed cards and keeps matching rows in place. The status above the filters shows when the last inventory check finished and flags overdue or failed checks. If you are pointing at a row or using its keyboard controls, **Refresh** shows pending changes without starting a new scan.

Full library scans, switching pages and changes to the graphics adapter can still rebuild the page. Sessions refreshes its title list when the library changes. The watch status describes inventory checks. Open **Recent checks** for individual setup results.

The developer test **build.cmd test --probe-cost** compares a full Health rebuild with updating one visible result in a synthetic 768-game library. It measures object creation and updates offscreen, excluding layout, drawing, real game discovery and gameplay.

## Version 65 · See what automatic setup did

Open **Health → Recent checks** or search **Recent checks** with **Ctrl+K**. This view shows the latest automatic setup result for each matching library build, newest first. Search by game or result. An incomplete attempt can stay visible after it leaves the queue. If a later attempt succeeds, the entry includes the number of preceding incomplete attempts. **Watch queue** shows work still pending.

New games waiting for store details appear only after they join the library. Missing, ambiguous and replaced builds have no visible history. A manual request to reconsider the setup clears the previous result for that build.

A restored rule means FrameDeck checked the saved Lossless Scaling rule. A saved DLSS FG request means the setting was read back. Neither establishes that a game used the setting or generated frames. The current setup appears above the dated result. A check can also preserve a manual choice or stop because the files changed.

The list keeps up to 64 builds in memory while Game watch and recent games are enabled. Each entry uses the installation digest, time and a predefined result description. Clearing recent games clears the list. Stopping Game watch, exiting FrameDeck or turning off recent games also clears it. This view covers automatic setup attempts in the current watch session. Manual changes, inventory polls and settings audits do not create entries.

## Version 64 · Watch progress on Play

Play shows the number of games under review and in the watch queue. These counts can overlap. Select the count to open **Review** when a game needs checking or **Watch queue** when only queued work remains. These shortcuts clear previous Health filters. Longshot has its own status in Launchers.

Search Play for **queued** or a retry reason. The spotlight links to the queue while a check is pending. Launch and performance updates take priority. Use **Ctrl+K** to find **Watch queue** or **Play once** from any page.

## Version 63 · Follow setup from Health

**Health → Watch queue** collects pending Game watch checks, repairs, waits for exit and scheduled retries. It includes games from other groups, so a saved profile can appear under both **Configured** and **Watch queue**. Press **Ctrl+F** to search by title, launcher, status or retry reason and **Esc** to clear. A cleared queue alone cannot confirm a repair or generated frames.

For eligible **Play once** and **Configured** games, choose **Play** to send a checked request to the store or **Open** to choose the title in a supported launcher. You stay in Health. FrameDeck checks the setup when you click and again before handoff. If a profile, shortcut or installation changes, review the refreshed action. Game watch can pick up eligible renderer and settings changes after normal play.

## Version 62 · Find stutter in a recording

Open **Compare CSV** with a local frame timing export from any GPU. A single capture opens its timeline directly. In a set, use **Inspect A** or **Inspect B** to see where slow intervals clustered. Select a row to see the peak and its neighboring intervals. **Back to set** preserves your comparison and reference rate.

A hitch exceeds both 1/30 second and twice the baseline median. Changing A recalculates both timelines. Hitches separated by up to 250 ms of other intervals form a burst. FrameDeck ranks the five groups with the most total time in hitch intervals and shows the slowest interval separately if needed. The span includes gaps within a group. Times in minutes and seconds start at the first accepted interval and sum the selected stream's timings. Use the time percentage to compare recordings of different lengths and repeat the same route for at least 30 seconds.

The report keeps the ordered intervals in memory with the capture. It cannot establish generated FPS, actual display timing or the cause of a hitch.

## Version 61 · Sessions and launch recovery

**Play → Sessions** shows how far each supported launch has progressed toward a comparison. It explains missing evidence and separates measured rates from pending Longshot changes. **Compare CSV** works across GPU brands with up to eight recordings. Play also keeps matching cards in place during updates and lets you recheck delayed launches without sending a second request.

## Version 60 · Play

FrameDeck opens on **Play**. Select a cover to feature a game, star it to keep it at the front, or choose **Play** to send a checked request directly to its store. **Open** takes you to a launcher where you choose the game. **Review** opens the relevant setup details when an installation or generator needs attention. The Play page uses the same setup assessment as Health and checks the current launch record again before sending a request. Longshot has a dedicated checked launch path.

- **Ctrl+Home** returns to Play. **Ctrl+F** searches games, stores and setup states. **Enter** uses the highlighted result. **Ctrl+K** also finds actions and settings. The star is available in a game’s Library menu too.
- **Direct play** lists titles with a launch route. **Play once** lists games waiting for settings or a renderer. **Review** collects issues and pending repairs. The top row also opens installed launchers.
- Game watch can pick up eligible foreground games started elsewhere. Only an exact, unambiguous executable can create a recent entry. Protected games, uncertain matches and a launcher window alone do not count. A detected exit brings forward the next ordinary watch check when enabled. Existing consent, rechecks and holds still apply.
- Play can summarize a focused Encore sample, including presentation rate, target hits, hitches and likely limits. Longshot uses its own mod counters. These measurements are local software reports, not measurements at the display. A saved LSFG target and an open helper cannot establish actual generated FPS.
- **Play → …** lets you clear recents or stop remembering games. Up to 32 recent entries and 128 pins are stored in `%LOCALAPPDATA%\FrameDeck\play-shelf-v1.txt` as hashed game identifiers, pin flags and timestamps. The Play page keeps performance samples in memory. Rescanning a different build invalidates its sample. A pin persists across game updates at the same location.

### Smoother Play updates in the local review build

Search results and recent games keep matching cards on screen as they move. Switching games updates the spotlight. Longshot status text can change in place without replacing a measured sample. If a store is still fetching a cover, the visible card retries up to three times after the first attempt.

Play keeps the grid still while you point at a card or use its keyboard controls. If a launch option becomes stale, **Setup changed** disables that action. Select the cover and choose **Refresh setup** in the spotlight to see the latest action without launching anything. Moving focus and the pointer away also lets Play refresh. FrameDeck checks the current setup again before sending a Play request or opening a game's launcher.

Developers can run **build.cmd test --probe-cost** to measure foreground checks and offscreen Play updates against 768 synthetic games. Each result reports the median time of three warmed batches and average current-thread allocations per cycle where available. This excludes discovery and index construction, WPF layout and painting, real processes and gameplay. Use **build.cmd test** for the correctness checks. No timing threshold gates the build.

### Understanding live performance in the local review build

Play and the game's dashboard can share one verified Encore reading when both ask for the same game at once. A live presentation rate needs a focused 30-second window, matching render timings, at least five presentation batches and a consistent multiplier. **Waiting for a sample** explains what is missing. FrameDeck checks again automatically. **Rendered FPS only** shows measured render intervals without adding generated frames. **Last focused** shows an older paired window, with the sample time. **CSV only** identifies estimates without a matching launch record.

When a check fails, Play clears the previous reading. If the display or graphics setup changes, FrameDeck can still show measured rates while excluding that launch from comparisons. The next compatible launch starts a new comparison opportunity.

FrameDeck keeps one recent preview in memory. It checks the installation, GPU, process, timing files and status before reuse. Content checks cover the parser's bounded header and tail regions. They cannot make continuously changing files an atomic snapshot. Run **build.cmd test --timing-evidence** for isolated correctness checks or **build.cmd test --preview-cost** to compare separate reads and a shared handoff on synthetic files.

### When a launcher takes a while in the local review build

After you select **Play**, FrameDeck checks the current installation again before sending the request. For a game it can observe, a row on Play shows the title and store. Bring the game window to the foreground when it opens. A match needs the expected renderer, installation and a process that started at or after the request. Longshot uses the renderer path for the selected default build. No launch check can prove that a game reached gameplay or generated frames.

- **Start unconfirmed** appears after 90 seconds without a match. Check the store for sign-in, updates or prompts. FrameDeck keeps checking for a late start for up to five minutes in total, then pauses. An independently enabled Game watch can still recognize eligible games.
- **Check again** starts another observation period for the original request. It never sends a second request. You can switch to the game even if it opened while the check was paused.
- **Dismiss** removes the check without closing the launcher or game. Check the launcher before pressing Play again. If the installation changed, refresh the library with **F5** and review the current game. An obsolete check cannot be resumed.
- **Open** takes you to a launcher where you pick a title. It creates no game request. Protected or uncertain games and requests made while remembering is off have only a 90-second duplicate guard. FrameDeck does not try to confirm those requests.

Launch checks stay in memory. Clearing recent games preserves pending checks and the separate guards for open games. Turning off remembering stops collection and clears the checks. The oldest inactive checks may be discarded when there are more than 32 requests. The guards apply inside this FrameDeck instance. A separate launcher can still start a game between checks. Passive Longshot detection requires non-Steam coverage and a selected drive. A direct Play request can be checked without enabling Game watch.

### Comparing sessions in the local review build

Select **Session status** on a supported running game to see what FrameDeck has observed, even before it has a summary. **Sessions** shows the last time it saw the game in the foreground, the reason for any wait, and progress toward a baseline. The span starts at the first accepted sample and advances only on another accepted sample. One focused window starts at zero seconds of span. Time spent waiting in a launcher does not count.

If a previous launch used a different multiplier or target, the new baseline explains the difference. When only the stored setup identifier differs, FrameDeck lists possible differences without guessing which setting changed. Pending Longshot changes and disagreements between applied and presented frame counts clear the previous FPS reading. A fixed 2× override can also show a **Follow game** suggestion when Longshot requested 4×.

Native and unmanaged Longshot installations keep **Launcher details** and can use **Compare CSV**. A supported managed RTX 30 trial waits for matching counters. If a multiplier change pauses comparisons, the latest counter warning remains visible. Run **build.cmd test --session-progress** to exercise these transitions with synthetic data.

Open **Play → Sessions**, search for **Sessions** with **Ctrl+K**, or select **Compare sessions** on a featured game. Select a game name to filter the list. **All games** clears the filter and **Esc** returns to Play. The newest launches appear first. Each card shows the measured output, rendered FPS, multiplier and progress toward the display refresh goal. The comparison gives the earlier launch time and the change in both rates.

Start the game from Play or use Game watch and keep the game in focus. Automatic history currently requires a single identified RTX 30 series adapter, its driver and a matched display. It uses telemetry from a verified Encore installation with a known build or a managed Longshot renderer. A detected game alone cannot provide these readings. For other hardware or titles, use **Compare CSV**. Imported files stay separate from automatic history. This view never adjusts settings or starts a benchmark.

- **Encore** uses separate focused 30-second windows with timing and presentation data, a stable multiplier and repeated observations of the same graphics profile. Output averages the median software presentation rates for those windows. P99 averages their 99th-percentile frame times. The mean hit rate gives each window equal weight regardless of its number of presentation batches.
- **Where to look first** appears as a timing hint when at least three Encore windows and a strict majority of the launch’s windows agree. The base frame budget is the multiplier divided by the target FPS, expressed in milliseconds. High GPU utilization and GPU time above budget suggest a GPU limit. Simulation time above budget with GPU headroom suggests simulation pressure. Both timings can also exceed budget. These observations cannot identify a particular CPU thread or the cause of a hitch.
- **Longshot** uses fresh MFG output and base counter readings at least five seconds apart. FrameDeck checks the current renderer process, applied request and presented multiplier. The percentage counts readings that reached the refresh goal. These snapshots cannot measure P99 or confirm what reached the panel.
- **Comparison** needs at least three accepted samples spanning a minute in each launch. The reference is the most recent earlier qualifying launch with matching game, build, driver, display, observed profile, target and multiplier. A detected switch during collection can leave only the initial readings visible and disable comparison. FrameDeck flags a P99 increase of at least 20% and 2 ms, a base or output drop of at least 10%, or a hit rate drop over 15 percentage points. Sampling cannot catch every settings change. Replay a similar scene to check a difference before tuning.

Summaries stay in memory by default. **Keep across restarts** asks before saving existing and future summaries for up to 64 launches. The local file `%LOCALAPPDATA%\FrameDeck\performance-v1.txt` contains hashed identifiers, timestamps and numerical observations, without game names, paths or raw logs. **Saving locally** lets you erase the summaries and turn off retention. **Clear recent games** leaves the summaries alone. **Stop remembering games** clears recent games and summaries and stops collection while keeping pins.

FrameDeck checks the saved file under an exclusive lock before updating it in place. A crash can truncate this optional cache or lose recent observations. A locked, changed or damaged file can also prevent erasure. FrameDeck keeps recent games disabled if re-enabling them could restore old summaries after a failed erase. If you see **File unavailable**, exit FrameDeck, check the file above and move it aside or delete it if you want to discard the history. Restarting without it returns to memory-only storage. No backup of this cache is created.

### Compare captures from any GPU in the local review build

Open **Play → Sessions → Compare CSV** even before adding a library. Select up to eight local recordings together or use **Add CSVs**. The first file sets baseline **A** and the last file becomes **B**. Select A or B on any row to change the comparison. **Inspect A** opens the baseline chart. **Back to set** restores the comparison. The × button removes a row from the report without deleting the file. A failed batch leaves the previous report intact.

Use one UTF-8 CSV per recording, up to 32 MiB and 250,000 rows each. Export at least 100 intervals spanning one second. Use the same millisecond timing column, game, build, route and capture settings across recordings. Include the application, process ID and swap chain for comparisons. The importer rejects duplicate timing sequences, conflicting executable paths, mixed sessions and multiple renderer streams. Process IDs and swap chains may differ between recordings.

For an export that also contains a launcher or overlay, open **Game setup → Analyze CSV** for the title. When FrameDeck identifies a renderer and the stream columns are present, it excludes other executable names with distinct process IDs and reports how many rows it skipped. This only filters text in the selected file. It never attaches to the game. A filename alone cannot identify an installation. Use a single-stream export when the renderer is uncertain or several processes share its name.

The strips use a common vertical scale with peak intervals in capture order. They do not align scenes by clock time. **Hitch share** counts intervals over A’s threshold. **Time in hitches** counts their full duration as a percentage of total capture time, so a rare long stall can stand out even if P99 improves. **Over goal** counts the share exceeding the selected interval budget. With at least 30 seconds in each recording, the report finds the highest whole reference from 30 to 600 Hz that at least 95% of intervals in every recording fit. Applying it changes only the report. It cannot establish a supported display mode, actual generated frames, input delay, or an optimal frame cap.

Closing the dialog discards unsaved edits. **Keep in Sessions** retains one set in memory until exit. It includes filenames, executable names, process IDs, timing data and hashed identifiers. **Open set** edits a copy. **Update Sessions** or **Replace in Sessions** replaces the retained copy. **Clear set** removes it. Turning off recent games clears the set and disables retention. Even when automatic history is saved locally, CSV sets never enter its file.

## Version 59 · Automatic Health repairs

With **Game watch** and **Auto LSFG for all games** enabled, FrameDeck revisits installed builds even after their first setup. Two matching observations queue a missing eligible Auto Scale rule. FrameDeck checks the current installation and display, restores the rule and reads it back. It uses the existing shared target when available. A manual removal through FrameDeck puts the game on hold. Deleting a filter directly in Lossless Scaling can cause the rule to return while automatic coverage is enabled.

With **Enable DLSS FG in game settings** also enabled, eligible offline games can move from an exact shared FrameDeck rule to a supported in-game switch. FrameDeck checks the GPU, signed files, installed generator and saved setting before removing just that game's filter. It leaves dedicated and overlapping profiles, holds, unresolved mods, incomplete scans and linked or offline paths alone. If the switch fails, it restores the rule only when it can still establish the same disabled setting and unchanged LS profile. Otherwise it keeps the backup and leaves the rule detached to avoid stacking generators.

Game watch waits for games and active scaling to close. It checks running processes again just before the profile write. **A game can still start immediately after that check.** The check does not block launches. A busy file defers the repair for a later check. Some games must create their graphics settings on first exit or reveal a renderer during play. Missing third-party loaders and ambiguous controls still require review. The local `--health` command prints a diagnostic report including game titles without applying repairs.

The diagnostic lists cached and incomplete entries from inventory even when their paths cannot be inspected. Its Health counts exclude helper applications. The total inventory count can therefore be higher. A successful check can still contain issues for review. For verified offline games with shared profiles, Game watch can detect conflicting saved settings even when automatic graphics edits are paused. The pause remains in effect. Checks rotate through changed games so a failed read cannot block the rest of the library.

### Recovering Lossless Scaling settings

FrameDeck holds an exclusive handle to `settings.xml` across comparison, writing and readback. Before writing it flushes and verifies the original bytes in a backup beside the live file. The backup pattern is `%LOCALAPPDATA%\Lossless Scaling\settings.xml.FrameDeck-yyyyMMdd-HHmmss-<id>.bak`. A rollback verifies that backup and the expected live contents under lock. **The live write is in place. A crash or power loss during a save or rollback can leave a partial XML file even when the backup was flushed successfully.**

1. Close games. Quit FrameDeck and Lossless Scaling from their trays. Confirm both are closed in Task Manager.
2. In File Explorer, open `%LOCALAPPDATA%\Lossless Scaling` and enable file name extensions. Copy the current XML and backups to a separate folder for safekeeping. Leave the original backups intact.
3. Choose the most recent intact backup from before the problem. Check a copy in an XML viewer for a complete `Settings` document, `GameProfiles`, your default profile and expected filters. If uncertain, leave the files alone until you can identify a good copy.
4. Rename the damaged `settings.xml` to an unused name such as `settings.xml.damaged`. Copy the verified backup into place as `settings.xml`. Check the extension carefully.
5. Open Lossless Scaling alone. Check the target and filters, especially for any game whose own frame generation may now be on. Remove any duplicate Auto Scale rule before playing. Reopen FrameDeck after confirming the settings. If validation fails, close Lossless Scaling and try an earlier intact copy.

## Version 58 · Setup health

Open **Health** in the header or **Setup health** in the tray. Search by game, store or issue. **Review** surfaces conflicts and setup problems first. **Play once** identifies games that need a first launch or renderer detection. **Configured** means a saved selection or matched profile. Check the game or session report for actual generated frames. **Other** includes cached titles, manual choices and unsupported setups.

**Check DLSS settings** reads supported preferences across verified offline installations while games are closed. It skips protected games and leaves game files untouched. The list also shows existing LSFG profile matches from the library. Open **Setup** for a particular game or use **Play** where a supported launch route is available.

![FrameDeck Setup health with simulated library data](health-preview.png)

## Update or roll back in the same folder

Exit FrameDeck from its tray menu and finish any game session before changing files. Run the local `Install-FrameDeck.ps1` with PowerShell in your desktop user session. Use SHA-256 digests from the release and your verified installation records. A digest taken only from an unexpected file cannot establish its origin.

- **Upgrade** with `-Folder $app -Source $candidate -Sha256 $newHash -PreviousSha256 $currentHash -BackupSha256 $olderHash`. Here `$app` is the existing application directory and `$candidate` is the reviewed executable elsewhere. Omit the backup digest only when no backup exists. The former executable becomes `FrameDeck.previous`.
- **Roll back** with `-Rollback -Folder $app -Sha256 $previousHash -PreviousSha256 $currentHash`. The first digest identifies the older release you want to restore. The second identifies the current executable. The displaced version becomes the backup. Normal upgrades refuse downgrades.
- **Recover a stopped move** only after checking the files. When the executable is missing, the old executable should be at `FrameDeck.previous`. If only the backup moved, the executable should still be in place. Use `-Recover -Folder $app -Sha256 $originalHash` and include `-BackupSha256 $originalBackupHash` when `FrameDeck.previous.pending` holds the original backup. If all three files exist after a completed move, verify each digest first. Use `-Recover -Folder $app -Sha256 $installedHash -BackupSha256 $previousHash -RetiredSha256 $pendingHash` only to retire that exact pending file.

The installer locks individual files and moves them without overwriting occupied destinations. Multiple moves leave a brief interval when the executable may be absent. An interruption can leave a staging file. Preserve unexpected files for review. No command launches the game or app, downloads a release or rolls back user data. Finish any pending session history recovery in the newer version before reverting to an older reader.

## Build

Download the source ZIP from GitHub, extract it, and run **build.cmd** on 64-bit Windows with .NET Framework 4.x. Open **FrameDeck.exe** as a standard user. The build uses Windows' Framework C# compiler. No third-party binary or mod is included.

Run **build.cmd test** to compile and run the synthetic tests. They use temporary fixtures and never launch a game.

**build.cmd test --repairs** runs just the repair fixtures. They use an isolated temporary Steam library, LSFG 4 XML, a simulated 240 Hz display and a Windows junction whose target is inside the same fixture. Windows must allow junction creation. The test binary skips real Lossless Scaling process control. Unsigned mock plugins must fail production validation. The subsequent switch transaction is exercised separately with synthetic settings.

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
- Custom wildcard filters and disabled rules stay under your control. FrameDeck leaves Lossless Scaling running. Exit it from the tray when convenient, then rescan to retry pending profile edits. Exit the helper from its tray when finished to allow edits.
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

Game watch rereads the profile bytes on each enabled check. When they match, it can reuse one bounded, read-only XML snapshot. Large shared groups use a sorted path lookup while preserving filter order, custom matches and overlapping rules. A failed read clears the snapshot. Repairs always reopen the file and validate the current game and settings before writing.

## Version 34 · Reopen Lossless Scaling on game focus

With **Auto LSFG for all games** and **Start Lossless Scaling with games** on, FrameDeck can reopen Lossless Scaling if it closed between sessions. For online games using external-only rules, one unique foreground executable name can prompt a helper request. Only Lossless Scaling decides whether the full path matches its saved rule. FrameDeck never uses that name to install a mod, change a game file or claim frame generation is active. Closing the helper during a recognized session keeps it closed for that session.

## Version 33 · Automatic LSFG for online and offline games

1. Install [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/) through Steam and save its settings once.
2. In **Settings → General**, enable **Auto setup** and **Watch Steam installs**. Add **Watch non-Steam games** for supported launchers. Choose external profiles only if you want to leave all game files alone.
3. Turn on **Auto LSFG for all games**. Profile creation and helper startup have separate controls. It checks existing installations on the watched drives and watches for new ones. For automatic startup at sign-in, enable FrameDeck’s tray startup.

The new option defaults to off. It adds a full-path Auto Scale rule for each verified renderer that needs external generation. Adaptive targets the primary display’s refresh rate, including 240 FPS on a 240 Hz display. DLSS upscaling alone does not provide frame generation. On RTX 30, a game that ships DLSS-G files can still need an external fallback. On RTX 40 and 50, FrameDeck prioritizes native DLSS-G where detected.

Online games can receive external profiles. For protected games, Lossless Scaling matches the game window itself. FrameDeck avoids installing mods and keeps these games out of renderer learning. Existing profiles, global Auto Scale, conflicting generators, unknown loaders, manual exclusions, incomplete installs and ambiguous launchers can prevent new rules. When settings change, FrameDeck saves a backup next to the settings file and verifies the new rules. Profile edits wait for Lossless Scaling to exit.

**Auto Scale** means the rule is saved. Check the Lossless Scaling overlay in borderless or windowed gameplay to verify actual generated FPS. Leave other frame generators off and follow publisher rules. Turning the option off stops this automatic setup and leaves saved profiles in place. Removing a profile in FrameDeck pauses automatic setup for that game.

## Version 32 · Open Lossless Scaling and compare captures

- Click **LSFG** in the top bar, choose **Open Lossless Scaling** from the tray or search with **Ctrl+K**. This asks Steam to open the standalone app, even with an empty library or a game that needs review. A request during a library operation waits for it to finish. If the app is already running, use its tray icon.
- **Settings → General → Open Lossless Scaling with FrameDeck** requests startup once, including at sign-in. Background only requires a verified minimized command and a watched installation. It defaults to off. This works independently of the per-game **Start Lossless Scaling with games** setting. Opening the app does not change game files or grant permission to install a loader. Existing Auto Scale rules can still activate. Check game rules and keep other frame generators off.
- **Ctrl+K → Compare CSV** or **Settings → Libraries & tools → Compare CSV** works without choosing a library game. Choose two captures with the same executable and timing metric. Include one process ID and swap chain in each file. IDs may change between runs. Use the same route, game version and settings except for the setting under test.
- Both captures use A’s hitch threshold and the same frame budget. **240 Hz** and **Apply Hz** change only the report. A negative difference means B had a lower value for that measure. Check the 99th percentile and hitch share even if the median improves. The report cannot verify hardware, displayed FPS, frame generation or input delay.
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

The optional 4× launch check also recognizes the matching Longshot 4.2.0 renderer on an existing managed trial. It checks the renderer hash separately for each supported version. The original 4.1-only install, edit and restore commands retain their version checks. Opening a second launcher cannot change the first launcher's environment. Close the old launcher before using the FrameDeck launcher shortcut after an update.

If Longshot requests fixed 4× but the mod reports fixed 2×, open MFG Unlocker and select **Frame generation → MFG mode → Follow game**. A mod override can take precedence over the game. The default FrameDeck trial uses F8 for this menu. Wait for the change to apply and return to active gameplay. A reported safety limit after repeated frames is a different condition. FrameDeck preserves that protection and reports the observed presentation count and output FPS when available.

This is an optional compatibility layer for the existing managed Longshot trial described below. It is separate from the default build. It limits discovery of the optional Vulkan present metering extension in the selected game process. In a Longshot 4.1.0 test with Streamline 2.14.16 and MFG Unlocker 1.7.3, this avoided a fallback to 2×. The existing mod guards stay active. No system-wide layer or driver setting is installed.

* To build from source, use an x64 Visual Studio 2022 developer PowerShell, MSVC and [Vulkan-Headers v1.4.321](https://github.com/KhronosGroup/Vulkan-Headers/releases/tag/v1.4.321). Run `./vulkan/build.ps1 -Headers C:\SDK\Vulkan-Headers\include -Destination C:\Builds\FrameDeck4x` with a fresh destination. The script pins the locally compiled DLL and manifest in the resulting app. Keep its Longshot4x folder beside FrameDeck.exe.
* Run `FrameDeck.exe --longshot-check-4x` with redirected stdout to verify compatibility. Select **Play Longshot** or **Open Launcher** in FrameDeck, or use `--longshot-play-4x` and `--longshot-launcher` respectively. Close any previously opened launcher first. A running launcher keeps the environment it started with. Starting the original launcher directly skips the layer.
* In Longshot select DLAA, fixed 4× DLSS FG through Streamline. Close Insert for gameplay. With V-Sync Auto the tested 240 Hz screen ran at 56 × 4. With V-Sync Off the counter reached about 240 FPS from 60 base. Tearing is possible. Output varies with workload and the display. Frame generation does not increase the input sampling rate.
* FrameDeck resolves the current default build every time. Updates to the launcher alone can keep working. If a new game or mod build fails the compatibility checks, FrameDeck can start the normal launcher without the optional layer. This does not remove game-local mods. Restore the trial before changing game builds. Recheck after game, mod or driver updates. Other GPUs and versions have not been verified.

## Version 23 · Longshot monitoring and recovery

Open **Launchers** to compare the saved request, the renderer’s recent game presents and the mod’s last output sample. The sample must match the running process and start time. The current reading expires after nine seconds. The mod reports FPS periodically, so the game counter can change first. A full window of DLSS-G activity at 60 base FPS can still mean 120 FPS output when the mod limits itself to 2×. FrameDeck never multiplies the base rate to claim an output measurement.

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

* **Settings → Start Lossless Scaling with games** works with Auto setup and Game watch on the selected drives. A foreground Steam or supported non-Steam game with a verified FrameDeck Adaptive profile can request Lossless Scaling on focus. Turn the setting off to open it yourself. This switch leaves existing Auto Scale rules in place.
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
* External LSFG can work without offline metadata. Xbox profiles use a single executable declared by MicrosoftGame.config, without opening locked executables or placing files in the package. A matching profile still requires windowed or borderless play, capture support and other generators turned off. FrameDeck can request the installed Lossless Scaling app once per focused game process when a managed profile matches. It never runs the executable specified by the game record.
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

* **Americas Launcher** uses the VODKA runner’s picture settings. The 4× preset requires a single detected RTX 30 or RTX 50 adapter, the supported mod files and a DLSS Follow report with both maximums at least 4× and no output reuse warning. FrameDeck requests DLSS, a 60 FPS base cap and 4× generation. Other runners and GTA V have separate configurations.
* **VODKA and Longshot** show measured FPS only for a recent DLSS output counter from the matching executable, process ID and start time. The sample must be at most 1.5 seconds old at the mod’s heartbeat and at most nine seconds old at the check. Inconsistent applied and presented counts, pending switches and impossible rates suppress the FPS reading. FrameDeck allows up to 0.05 FPS above the theoretical maximum for small differences between counters. Older Longshot averages outside the accepted range stay in the archive and are excluded from comparisons. The runtime can report an applied multiplier before it reports measured output. These samples cannot verify monitor scanout.
* **Lichii** offers a Streamline profile based on your GPU. **Change FG only** selects [integrated LSFG](https://git.nite07.com/nite/Lichii/src/commit/7088f677d2f65c338a5e72854a693af6ff624608/src/common/settings_enums.h) at a 240 FPS target and preserves your existing upscaler. If Lichii links to Eden, changes affect both and require confirmation.
* The tray checks VODKA and standard Lichii profiles backed up by FrameDeck, plus the dedicated portable Lichii edition while its renderer runs. VODKA reports once per process. Lichii can report again after a new frontend game start, even in the same process. Positive portable readings require a matching process and log, with two adjacent positive intervals. A separate startup hint can report three consecutive base-only intervals. Up to two follow-ups use separate intervals showing a change to either full 4× or a 2× average on a 4× request. Late responses and missing counters stay quiet. The original launcher controls use `before-vodka.ini` and `before-lichii.ini` in `%LOCALAPPDATA%\FrameDeck`.

### Recovering VODKA or Lichii FG-only settings

Close the launcher and the renderer before applying or restoring a profile. FrameDeck checks for running processes again just before writing. Another process can still start immediately afterward. The settings and original backup are locked through readback. The write is in place. A crash or power interruption can leave a partial file even after the original has been flushed to disk.

If the settings are readable, use **Restore backup** on the matching launcher card. FrameDeck restores the FG fields it changed and leaves unrelated edits in place. It refuses conflicting FG changes. Repeating a successful restore leaves the file alone.

For an interrupted write, close both apps and save separate copies of the current INI and all candidate backups. Under `%LOCALAPPDATA%\FrameDeck`, the first apply uses `before-vodka.ini` or `before-lichii.ini`. A later apply with an existing backup or a restore saves its exact preimage as `vodka-*.recovery` or `lichii-*.recovery`. Compare dates and contents, especially if there are several recovery files. Replace only the affected INI with the matching intact preimage. VODKA uses `%LOCALAPPDATA%\larp\data\7952987A\settings.ini`. Lichii uses `config\qt-config.ini` in its roaming folder or the confirmed shared Eden folder. Whole-file recovery reverts unrelated edits since that copy. Keep the copies until you confirm your settings. Streamline setup uses a separate backup described below.

### Lichii and NVIDIA Streamline

#### Portable Lichii 4× on the tested RTX 3080

If the separate local package is installed, select **Lichii 4×** on Play or **Open Lichii 4×** on Launchers. The **Lichii 4×** desktop shortcut calls the same FrameDeck command. Choose a game in the portable library. The first time, set up your own game folders and any required system files in that library. FrameDeck never imports keys, firmware, saves or accounts. **Lichii** and **Switch Home Menu** in the ordinary launcher list still open the stock application.

This experimental build uses [Lichii PR 1291](https://github.com/zortos293/Lichii/pull/1291) with MFG Unlocker 1.7.3, a local Vulkan pacing layer and a portable-only frontend. On each game start the portable launch sets the DLSS-G request to 4× after title settings load, with built-in FG off. Keep the mod on **Follow game** and external scaling off. For games without motion data, the generic path gives Streamline constant motion and depth inputs. Artifacts, tearing, slowdowns or crashes are possible. Stay focused on the game. Read the three-second FPS breakdown and measured multiplier in its status bar. An idle window can return to the base rate. Streamline counters cannot establish display scanout. A 30 FPS game at 4× would reach 120 FPS.

The desktop shortcut invokes `FrameDeck.exe --lichii-4x`. **Home Menu 4×** invokes `FrameDeck.exe --lichii-4x-home` and requests the portable Switch Home Menu directly. Both routes check the GPU, other emulator processes, external Auto Scale conflicts and the installed package before starting. They pass settings only to the child. `FrameDeck.exe --lichii-4x-check` checks the files, adapter and Auto Scale rules without repair or launch. It requires all components in place. It does not check running emulators, profile preferences, mods loaded at runtime or generated frames.

**Check files** verifies the contents of both copies and shows the first eight characters of the portable executable’s SHA-256. The automatic preview checks the files needed to start and looks for gaps in recovery. Neither starts an emulator or changes files. Select **Open Lichii 4×** to recheck the files and restore missing components. The portable application lives in `%LOCALAPPDATA%\FrameDeck\Lichii4x`. The adjacent `Lichii4x.recovery` copy can supply missing files and the contents of the `pacing` and `user\streamline` directories. FrameDeck checks every required source before the first repair. If interrupted, open again to finish the remaining files. It cannot rebuild a missing user profile. Altered binaries, unexpected loaders or linked component folders block launch. Recovery preserves the existing configuration. The build does not contain games, system files or runtime downloads.

On **Launchers**, the portable **Renderer report** reads only the portable log. A clean three- to four-second interval with 180 real frames and 720 shown in three seconds yields 60 real + 180 generated FPS. **4× throughout** means every present in that interval reported four frames. A 4× request with 360 shown instead would show 120 FPS at 2× average. Invalid, incomplete or inconsistent counters cannot establish output. **Recent sample** requires the portable executable, a single matching process, a fresh log and a positive sample within eight seconds. **Recent check** can show three consecutive intervals with no additional frames while the portable window is in front at check time. This does not count as successful generation. **Last log** can be historical. Losing focus can reduce generation. These counters describe software reports and cannot measure physical scanout.

**Repair copies** verifies the entire program and recovery set against the embedded hashes. It can rebuild a missing recovery folder from the intact portable program. It never recreates a missing profile, replaces conflicting files, imports a different version or starts an emulator. It rechecks for running emulators during repair. A launch immediately after a check is still possible. If interrupted, close both emulators and retry. Verification of both copies covers the program files only. Open still checks for Auto Scale conflicts before launch.

During repair, FrameDeck keeps the staged file open exclusively and uses [Windows handle-based rename](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_rename_info) with replacement disabled. An interruption or cleanup failure can leave a uniquely named `.partial` file. FrameDeck ignores those files and retries from verified program components.

Regular Lichii updates can proceed in their own folder. The portable edition stays on its reviewed renderer. Moving the feature to a different renderer requires a source port, rebuild, new file hashes and a fresh test. To go back to stock, close the portable edition and open the usual Lichii shortcut. Keep both profiles if they contain saves.

The **Portable updates** section works with local builds listed in this release. It never downloads or patches an executable. A future compatible build needs its own reviewed hash and identical runtime files. Close Lichii and Eden, back up saves, then choose **Check a build…**. After you confirm, FrameDeck switches only the two copies of `lichii.exe`. It parks both previous executables as non-launchable `*.bin` files in `%LOCALAPPDATA%\FrameDeck\Lichii4x.recovery`. Choose **Use build** with the old ID to switch back, even without the original download. Both versions use the same profile, so rolling back the program cannot revert a game save or a settings migration.

These individual file moves do not form a single atomic operation. An interruption can leave either copy incomplete. FrameDeck blocks launch and ordinary repair while `FrameDeck.switch` is present. Leave that record and the recovery files in place. Reopen **Launchers** and choose **Finish** or **Restore**. Unknown or changed files stop the operation. A process check before each move cannot prevent a manual start immediately afterward. Keep the emulators closed throughout and verify output in the renderer report after switching.

#### Stock Lichii

Under **Launchers**, use **Streamline setup** on the Lichii or Switch Home Menu tile. FrameDeck automatically previews the changes on the Lichii card. It checks Vulkan, local x64 runtimes, matching Streamline plugin versions and external Auto Scale conflicts. It checks the selected NVIDIA files’ embedded signatures against Windows’ local trust data without fetching certificates. The integrated Lossless runtime is separate and gets no NVIDIA signature check. Before applying settings, FrameDeck compares the selected files against the preview by path and SHA-256 and holds them open through the write. This cannot predict what a game will load later. Use **Check again** after changing a file. If the saved settings already match, the DLSS button disappears.

To apply a suggested profile, close Lichii and Eden, then choose the DLSS button. After confirmation, FrameDeck rechecks runtime files and the graphics adapter in the background. Press **Esc** during this check to cancel. Changing settings, leaving the page or minimizing the window before the final check can cancel the save. Choose **Check again** for a fresh preview. The final locked settings write runs on the UI thread.

FrameDeck preserves model and quality choices. It does not install plugins or change a driver. Use Lichii’s own Graphics panel to obtain the NVIDIA files. Reopen Lichii normally or use **Open** on the shortcut tile. If the renderer reports a multiplier cap or falls back, the card can explain common causes without showing paths or game identifiers.

| Detected adapter | Requested profile |
| --- | --- |
| RTX 20 or 30 | Streamline DLSS where supported, plus Lichii’s integrated LSFG targeting 240 FPS. Requires the local Lossless runtime. |
| RTX 40 | Streamline DLSS with native DLSS-G 2× |
| RTX 50 | Streamline DLSS with native DLSS-G 4× |
| Multiple, unknown or non-RTX | No Streamline setup |

[NVIDIA’s hardware table](https://www.nvidia.com/en-eu/geforce/technologies/dlss/) distinguishes DLSS image reconstruction from generation. [Lichii needs game-specific inputs at launch](https://git.nite07.com/nite/Lichii/commits/branch/capy/native-home-settings-scratch/src/common?page=2). Build 715 lists native DLSS-G only for Ocarina of Time in docked mode using DLSS, with hardware-accelerated GPU scheduling enabled and scRGB output off. Other titles and setups may use optical flow. A per-title override can also change the result. Fixed 4× has no guaranteed output rate.

**Configuration** shows the saved request. **Renderer report** reads the latest available log. A DLSS evaluation, the selected multiplier and a fallback notice alone cannot establish frame generation. Look for a reported shown FPS with real and shown frame counts, or a [real and generated FPS sample](https://git.nite07.com/nite/Lichii/commit/faa4bd13a8374ee79fdc4d58658e1608224b434f). The tray requires a timestamped positive sample within 30 seconds and one matching Lichii process. Log detection is best effort. Truncated logs, different message formats, multiple running emulators or a missing sample can leave output unconfirmed.

An optical flow or LSFG report sums the rounded real and generated rates. For example, 60 real + 87 generated is about 147 FPS, even with a 4× request. Lichii can log these samples only when the ratio changes. A quiet log can age out during play. Closing a game retires the current result even if the library stays open. The standard card excludes portable processes with a separate user directory.

**Restore Streamline backup** restores only the fields changed by this profile. It checks the backup against the original location and mode and stops on conflicting edits. The backup is a separate `%LOCALAPPDATA%\FrameDeck\before-lichii-streamline-*.ini` file. Applying or restoring takes an exclusive lock and flushes the preimage before writing in place. A crash can still leave a partial INI. A final process check cannot prevent a subsequent start.

If a write is interrupted, close both emulators and copy the current INI and backups to a safe folder. For an interrupted setup, use the matching pre-setup INI. For an interrupted restore, use the matching `lichii-*.recovery` preimage in the same backup folder. Compare timestamps and contents before replacing the affected `config\qt-config.ini` under `%APPDATA%\lichii` or the confirmed shared `%APPDATA%\eden` folder. A whole-file recovery reverts unrelated settings made since that copy. Keep both copies until you have checked your settings. Files ending in `.restored` are archived originals.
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
* **LSFG Adaptive** uses a separate full-path profile when the rendering executable is unambiguous and no conflicting generator is detected. Protected games require the external-only option or an explicit profile. Requires Lossless Scaling with saved settings. Auto setup leaves the running utility alone. Exit it from the tray before editing profiles. Turn off in-game generation for these profiles. Keep Lossless Scaling running and play windowed or borderless where external capture is permitted.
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

**Protected and online games** can use **Auto LSFG for all games**, including Fortnite when the rendering EXE is verified. Use it only if permitted, with other frame generation turned off. FrameDeck leaves window matching to Lossless Scaling and can request startup on game focus. Check its overlay during play. If a game blocks it, stop. [Epic does not certify third-party tools](https://www.epicgames.com/help/c-34254770/c-40491939/a15028164).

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
