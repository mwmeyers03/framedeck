# Publishing FrameDeck

Use one stable executable name on GitHub and on disk. Keep development builds inside the checkout. The release carries no mod archives, game files, local settings or third-party DLLs.

1. Update the build number and assembly file version together in MonitorHealth.cs. Update the release notes and check the public page. Review all changes including the commits since the previous release.
2. Run `build.cmd test` and `build.cmd` on Windows. Check both exit codes. Verify the release metadata and use `FrameDeck.exe --version` to test the startup path without opening the library.
3. Commit only reviewed source, tests, public illustrations and docs. Push the reviewed commit by fast-forward to main. Use that exact commit for the release. If the remote has moved, reconcile it before publishing.
4. Hash the final artifact. Publish a GitHub release tagged v followed by the build number. Upload **FrameDeck.exe** and **FrameDeck.exe.sha256**. Verify the asset digest and the latest release link before local promotion. Never overwrite a public version with a different binary.
5. For a local install, choose the existing stable folder. Wait for a normal exit if the app is in use. The installer checks the build and hash, stages beside the destination, and uses an atomic replacement with one rollback file. No shortcut changes are needed after initial migration.

```powershell
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath .\FrameDeck.exe).Hash
[IO.File]::WriteAllText("$PWD\FrameDeck.exe.sha256", "$hash  FrameDeck.exe" + [Environment]::NewLine)
# Compare the hash with the published digest before installing.
.\Install-FrameDeck.ps1 -Folder $installFolder -Sha256 $hash
```

Older installations without a FrameDeck product version require an independently verified previous digest via `-PreviousSha256`. For a pre-versioned rollback file, pass its recorded digest via `-BackupSha256`. Do not clear unknown files to make the checks pass.

To roll back, exit FrameDeck and verify **FrameDeck.previous** against the recorded prior release hash. Preserve the current executable before restoring that file as **FrameDeck.exe**. Replacing the app does not restore per-game settings. Use the matching game’s undo controls separately.
