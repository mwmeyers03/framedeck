# FrameDeck 3.0.0

FrameDeck 3.0.0 makes it easier to find a game, check its installation and launch it while the rest of the library loads.

## Download for Windows

Use **FrameDeck.exe** in the release assets. This is a portable, unsigned x64 application for Windows with .NET Framework 4.x. Compare its SHA-256 with **FrameDeck.exe.sha256** before running it. Exit FrameDeck normally before updating and keep a rollback copy.

## What changed

- **Play** puts the selected game, cover shelf and main action together. Utilities have a separate place in the Library. Focus a long title to see its full name.
- **Library** searches across stores. Press Ctrl+F to search, then broaden a filtered result without retyping. Sources & Encore explains missing locations and incomplete scans. Local installs do not establish account ownership.
- **Check & play** verifies an uncertain installation before dispatch. The launcher rechecks the target and holds conflicting or stale entries. A verified installation can be playable without a verified graphics profile.
- **Last launch timing** separates app checks from the Windows store call. Launch-only requests explain why FrameDeck did not monitor the game.
- **Output** distinguishes native NVIDIA DLSS Frame Generation from Lossless Scaling optical flow. A profile, target FPS or running helper cannot establish generated FPS.

## Verification and limits

The isolated Windows regression suite, upgrade and rollback fixtures, and desktop search and Steam menu launch checks passed. Full scans can still take several seconds. Missing folders can leave the scan partial. Open the scan report for the affected entry. Live generated FPS and latency were not verified. A cold start of Lossless Scaling was not tested.

The tag contains the release guide, sample screenshots and checksum. GitHub’s automatic source archives contain those materials only. Use the executable asset for the app.

**FrameDeck.exe SHA-256**

`B4CACA13ED788CD8CACEBF138CD97455E1EA1F276FD76AD39665C8B78F86C482`

## Sample library

![Play with sample games](play.png)

![Library with sample games](library.png)
