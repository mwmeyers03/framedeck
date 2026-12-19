# Promote one explicitly verified build. Never download or launch a program.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Folder,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$Sha256,
    [string]$Source = (Join-Path $PSScriptRoot 'FrameDeck.exe'),
    [string]$PreviousSha256,
    [string]$BackupSha256
)
$ErrorActionPreference = 'Stop'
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
    if (Get-Process -Name FrameDeck -ErrorAction SilentlyContinue | Where-Object { !$_.Path -or $_.Path -eq $live }) {
        throw 'FrameDeck is running. Retry after normal exit.'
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
        [IO.File]::Replace($stage,$live,$backup)
    } else {
        [IO.File]::Move($stage,$live)
    }
    if ((Get-DeckHash $live) -ne $Sha256) { throw 'Installed hash mismatch. Review the rollback file.' }
    if ($upgrade -and (Get-DeckHash $backup) -ne $old) { throw 'Rollback verification failed.' }
    Write-Output "Verified FrameDeck $($info.FileBuildPart) at $live"
} finally {
    if ([IO.File]::Exists($stage)) { [IO.File]::Delete($stage) }
}
