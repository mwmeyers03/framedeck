# FrameDeck

An English Windows helper for RTX 30 series gamers. Runs locally without a service, account or telemetry. Independent of NVIDIA and the third-party project.

## Build

Download the source ZIP from GitHub, extract it, and run **build.cmd** on 64-bit Windows with .NET Framework 4.x. Open **FrameDeck.exe** as a standard user. The build uses Windows' Framework C# compiler. No third-party binary or mod is included.

## Which option?

* **Super Resolution** works on RTX 30 in supported games. FrameDeck opens NVIDIA App and shows the per-game steps. NVIDIA App controls the actual override. Use preset K for the original DLSS 4 transformer where offered. If no override is available, use the in-game DLSS menu.
* **Frame Generation** on RTX 30 is experimental third-party code. It may cause crashes, visual artifacts or worse input response. Only use in permitted offline single-player games without anti-cheat. Do not use on protected, online or competitive titles. File checks cannot establish permission or safety. Never disable security protections for a mod.

## Optional mod

1. Close the game. Use only a copy you trust of [SM86 0.4.2 x64](https://github.com/sdli1995/dlssg_for_sm86/releases/tag/0.4.2). Leave the ZIP in Downloads or choose it in the app. SHA-256 must equal `492bbd0c8429af27cf74dabcd51f733c56993d0e2ccf176c503c19ef090b2133`. This identifies a specific build. It does not certify safety.
2. Select a game. **Find library** accepts the parent of the game folders, usually steamapps\common. Only the candidate layouts in FrameDeck.cs are checked. Two existing Frame Generation libraries are required. A match does not confirm the game's menu, renderer, version or mod compatibility. The app rejects several common conflicts and anti-cheat markers. Do not remove those files to get around the check.
3. Choose **2x** first. Confirm the target folder and trust prompt. The app stages the package's version.dll, an English configuration and the six DLLs under dlssg_sm86. It leaves native Super Resolution alone. It never launches the game.
4. Start in DX12 as usual, enable Frame Generation if offered and compare input response. **Read mod log** checks configuration history. Runtime loading alone cannot verify generated frames.
5. Close the game, choose **Remove mod** and confirm. This moves the managed loader, configuration and data directory including logs to a dated FrameDeck-off folder next to the EXE. Backups use disk space. Keep them until satisfied. Remove before changing multiplier or updating the game. A changed loader, missing EXE or incomplete install may need manual review.

[Official NVIDIA hardware support and overrides](https://www.nvidia.com/en-us/geforce/news/dlss-4-5-geforce-game-ready-driver/)

