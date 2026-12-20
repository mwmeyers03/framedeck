# Promote one explicitly verified build. Never download or launch a program.
[CmdletBinding(DefaultParameterSetName='Install')]
param(
    [Parameter(Mandatory,ParameterSetName='Install')][string]$Folder,
    [Parameter(Mandatory,ParameterSetName='Install')][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$Sha256,
    [Parameter(ParameterSetName='Install')][string]$Source = (Join-Path $PSScriptRoot 'FrameDeck.exe'),
    [Parameter(ParameterSetName='Install')][string]$PreviousSha256,
    [Parameter(ParameterSetName='Install')][string]$BackupSha256,
    [Parameter(Mandatory,ParameterSetName='GuardTest')][switch]$TestSessionGuard
)
$ErrorActionPreference = 'Stop'
# A restricted process list can omit the desktop app. The single-instance
# event is held for the entire UI lifetime, including older builds in the tray.
# Only open it. Waiting or setting it can consume or send an activation.
function Assert-DeckSessionClosed([string]$EventName) {
    $handle = $null
    try {
        $active = [Threading.EventWaitHandle]::TryOpenExisting($EventName,[ref]$handle)
    } catch {
        throw 'Cannot verify the FrameDeck session. Retry in the desktop user session.'
    } finally {
        if ($handle) { $handle.Dispose() }
    }
    if ($active) { throw 'FrameDeck is running. Retry after normal exit.' }
}
function Assert-DeckIdle([string]$Destination) {
    if (Get-Process -Name FrameDeck -ErrorAction SilentlyContinue | Where-Object { !$_.Path -or $_.Path -eq $Destination }) {
        throw 'FrameDeck is running. Retry after normal exit.'
    }
    Assert-DeckSessionClosed 'Local\FrameDeck7.Open'
}
if ($PSCmdlet.ParameterSetName -eq 'GuardTest') {
    $fixture = 'Local\FrameDeck.InstallerTest.' + [guid]::NewGuid().ToString('N')
    Assert-DeckSessionClosed $fixture
    $created = $false
    $owner = [Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::AutoReset,$fixture,[ref]$created)
    try {
        if (!$created) { throw 'Unexpected session fixture collision.' }
        foreach ($signaled in @($false,$true)) {
            if ($signaled) { [void]$owner.Set() }
            $blocked = $false
            try { Assert-DeckSessionClosed $fixture }
            catch { if ($_.Exception.Message -notlike 'FrameDeck is running.*') { throw }; $blocked = $true }
            if (!$blocked -or $owner.WaitOne(0) -ne $signaled) { throw 'Guard missed or altered the session event.' }
        }
    } finally { $owner.Dispose() }
    Assert-DeckSessionClosed $fixture
    Write-Output 'PASS isolated session guard, open, pending activation, normal exit and handle release'
    return
}
function Get-DeckHash([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}
function Assert-DeckFile([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Expected a regular file.'
    }
}
$directory = Get-Item -LiteralPath $Folder -Force
if (!$directory.PSIsContainer -or $directory.FullName.StartsWith('\\') -or $directory.PSProvider.Name -ne 'FileSystem') {
    throw 'Choose a local installation folder.'
}
for ($part = $directory; $part; $part = $part.Parent) {
    if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Choose a folder without links.' }
}
Assert-DeckFile $Source
$inputFile = (Get-Item -LiteralPath $Source).FullName
$live = Join-Path $directory.FullName 'FrameDeck.exe'
$backup = Join-Path $directory.FullName 'FrameDeck.previous'
$stage = Join-Path $directory.FullName ('FrameDeck.' + [guid]::NewGuid().ToString('N') + '.stage')
if ((Get-DeckHash $inputFile) -ne $Sha256) { throw 'Build hash does not match.' }
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($inputFile)
if ($info.ProductName -ne 'FrameDeck' -or $info.FileBuildPart -lt 58) { throw 'Unrecognized FrameDeck release.' }
$upgrade = Test-Path -LiteralPath $live
if ($upgrade) {
    Assert-DeckFile $live
    $old = Get-DeckHash $live
    if ($old -eq $Sha256) { Write-Output "Already installed build $($info.FileBuildPart)"; return }
    $prior = [Diagnostics.FileVersionInfo]::GetVersionInfo($live)
    if ($PreviousSha256) {
        if ($old -ne $PreviousSha256) { throw 'Unexpected previous build.' }
    } elseif ($prior.ProductName -ne 'FrameDeck' -or $prior.FileBuildPart -lt 58) {
        throw 'Unrecognized destination. Verify the previous release hash before migration.'
    }
    if ($prior.ProductName -eq 'FrameDeck' -and $prior.FileBuildPart -ge $info.FileBuildPart) {
        throw 'Refusing to downgrade or replace a different build with the same release number.'
    }
    $hadBackup = Test-Path -LiteralPath $backup
    if ($BackupSha256 -and !$hadBackup) { throw 'Expected backup is missing.' }
    if ($hadBackup) {
        Assert-DeckFile $backup
        $savedHash = Get-DeckHash $backup
        $saved = [Diagnostics.FileVersionInfo]::GetVersionInfo($backup)
        if ($BackupSha256) {
            if ($savedHash -ne $BackupSha256) { throw 'Backup hash mismatch.' }
        } elseif ($saved.ProductName -ne 'FrameDeck' -or $saved.FileBuildPart -lt 58) {
            throw 'Unexpected backup. Preserve it before updating.'
        }
    }
}
Assert-DeckIdle $live
[IO.File]::Copy($inputFile,$stage,$false)
try {
    if ((Get-DeckHash $stage) -ne $Sha256) { throw 'Staged build verification failed.' }
    if ($upgrade) {
        if ((Get-DeckHash $live) -ne $old) { throw 'Destination changed during update.' }
        if ($hadBackup -ne (Test-Path -LiteralPath $backup)) { throw 'Backup changed during update.' }
        if ($hadBackup) {
            Assert-DeckFile $backup
            if ((Get-DeckHash $backup) -ne $savedHash) { throw 'Rollback file changed during update.' }
        }
        Assert-DeckIdle $live
        [IO.File]::Replace($stage,$live,$backup)
    } else {
        Assert-DeckIdle $live
        [IO.File]::Move($stage,$live)
    }
    if ((Get-DeckHash $live) -ne $Sha256) { throw 'Installed hash mismatch. Review the rollback file.' }
    if ($upgrade -and (Get-DeckHash $backup) -ne $old) { throw 'Rollback verification failed.' }
    Write-Output "Verified FrameDeck $($info.FileBuildPart) at $live"
} finally {
    if ([IO.File]::Exists($stage)) { [IO.File]::Delete($stage) }
}
