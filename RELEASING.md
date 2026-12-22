# Publishing FrameDeck

Use one stable executable name on GitHub and on disk. Keep development builds inside the checkout. The release carries no mod archives, game files, local settings or third-party DLLs.

## Local updates

Run the process check and installer in the interactive user's Windows session with normal visibility of desktop processes. A sandbox can report no matching processes even with a visible window. The installer also checks the single-instance event before staging and immediately before promotion. It defers if the event exists or its state is inaccessible. These checks cannot prevent a new launch in the final interval before replacement.

If the running build in **--status** differs from the release on disk, **update=unknown** means wait for normal exit. Preserve the tested candidate and verify both destination hashes again on retry. A sharing or replacement failure also calls for rechecking all three files before retrying. Never force the process to exit. Run **Install-FrameDeck.ps1 -TestSessionGuard** to exercise an isolated, randomly named event without launching FrameDeck or accessing the installation.

For an authorized local build, complete the version, review, test and commit checks below. Record the final commit and SHA-256 locally. Use that exact artifact with the installer in step 5, independently of public release timing. Check the installed file version and hash, then verify that **FrameDeck.previous** matches the former installation. If the app is in use, keep the tested artifact in the checkout and retry when idle. Reuse the same artifact on retry. Do not rebuild a previously assigned release number with different contents.

## Public releases

1. Match the product version in MonitorHealth.cs, VERSIONS.md, README.md and index.html. Advance the installer counter for a new candidate and keep the third field of the Windows file version and the executable description in sync. Review every change against the last public release, including build inputs and the public page.
2. Run `build.cmd test` and `build.cmd` on Windows. Check both exit codes. Verify the release metadata and use `FrameDeck.exe --version` to test the startup path without opening the library.
3. Commit only reviewed source, tests, public illustrations and docs. Push the reviewed commit by fast-forward to main. Use that exact commit for the release. If the remote has moved, reconcile it before publishing.
4. Hash the final artifact. Tag the reviewed commit with `v` followed by the product version, such as `v2.6.0`. Upload **FrameDeck.exe** and **FrameDeck.exe.sha256** to that release. Verify the asset digest, tag target and latest release link before local promotion. Never overwrite a released version with a different binary.
5. For a local install, choose the existing stable folder. Wait for a normal exit if the app is in use. The installer checks the build and hash, stages beside the destination, and uses an atomic replacement with one rollback file. No shortcut changes are needed after initial migration.

```powershell
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath .\FrameDeck.exe).Hash
[IO.File]::WriteAllText("$PWD\FrameDeck.exe.sha256", "$hash  FrameDeck.exe" + [Environment]::NewLine)
# Compare the hash with the published digest before installing.
# For an upgrade, supply the independently verified installed and backup digests.
# Omit -BackupSha256 only if there is no backup.
.\Install-FrameDeck.ps1 -Folder $installFolder -Source .\FrameDeck.exe -Sha256 $hash -PreviousSha256 $currentHash -BackupSha256 $olderHash
```

Older installations without a FrameDeck product version require an independently verified previous digest via `-PreviousSha256`. For a pre-versioned rollback file, pass its recorded digest via `-BackupSha256`. Do not clear unknown files to make the checks pass.

To roll back, exit FrameDeck and finish any game session. Verify **FrameDeck.previous** against the release to restore (`$restoreHash`) and **FrameDeck.exe** against the current release. Run `Install-FrameDeck.ps1 -Rollback -Folder $installFolder -Sha256 $restoreHash -PreviousSha256 $currentHash` with those verified digests. The displaced executable becomes the backup. Use the game’s undo controls separately for settings changes.

## Admitting a new portable Lichii frontend

1. Review the exact source revision and portable changes. Confirm the separate user directory, command-line contract, renderer inputs, process-only pacing, log format, shutdown and compatibility with the existing profile. A successful source patch check alone is insufficient.
2. In an isolated test profile on the target desktop RTX 3080, verify one generator, focused real and generated counters, clean exit and repeat launch. Record the titles and durations tested. The requested multiplier and Home Menu alone cannot establish performance in games.
3. Verify the built executable and all 13 support hashes independently. If only the executable changes, append its full uppercase SHA-256 as another argument to `FourReleases.Frontends(FourFiles(), …)` in `ApprovedFour`. Keep earlier entries for rollback. Different runtime sets require a separate review and cannot use this switch path. Never accept a hash merely because it was found locally.
4. Run the full suite including the two-edition update and interruption fixtures. Test the local update directory and rollback with disposable copies. Update the catalog description in the release notes and record the verification limits. Exclude all emulator files and profiles from the release.

## Local review of managed Lichii updates

For the private build-715 integration test, set `FRAMEDECK_TEST_LICHII_PACK` to the original bundled archive. Set `FRAMEDECK_TEST_LICHII_EARLIER` and `FRAMEDECK_TEST_LICHII_REVIEW` to two different reviewed delivery directories for this Windows account, in ascending order. Each must contain one numbered review and its matching package. Use builds with distinct application or switches hashes. Run `build.cmd test --lichii-ports` for a focused check and `build.cmd test` for the complete suite.

The fixture copies the deliveries to a temporary folder. It checks initial preparation, two upgrades, missing delivery storage, rollback, resume and component repair. Seven simulated handoffs check the actual executable selection and process environment. The runtime components and preferences are synthetic. The test starts no emulator and makes no measurement of generated frames. Keep all three inputs and test outputs private.
