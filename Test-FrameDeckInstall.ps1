# Disposable version-resource DLLs only. No application or installer download.
$ErrorActionPreference = 'Stop'
$installer = Join-Path $PSScriptRoot 'Install-FrameDeck.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) ('FD-upgrade-' + [guid]::NewGuid().ToString('N'))
function Test-ReleaseCondition($Value,[string]$Label) {
    if (!$Value) { throw "Installer regression - $Label" }
}
function Test-ReleaseHold([scriptblock]$Action,[string]$Label) {
    try { & $Action | Out-Null } catch { return }
    throw "Installer accepted $Label"
}
function Get-ReleaseDigest($Path) {
    $inputStream = [IO.File]::OpenRead($Path)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { [BitConverter]::ToString($sha.ComputeHash($inputStream)).Replace('-','') }
        finally { $sha.Dispose() }
    } finally { $inputStream.Dispose() }
}
function New-ReleaseInput([int]$Revision) {
    $file = Join-Path $root "sample$Revision.dll"
    $type = 'Fixture' + [guid]::NewGuid().ToString('N')
    $code = @"
[assembly:System.Reflection.AssemblyProduct("FrameDeck")]
[assembly:System.Reflection.AssemblyFileVersion("2.5.$Revision.0")]
public sealed class $type {}
"@
    # PowerShell 7 Add-Type can emit a DLL without the Windows version resource.
    # Use the same framework toolchain for both hosts and check the actual PE below.
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
        $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    $inputCode = Join-Path $root "$type.cs"
    [IO.File]::WriteAllText($inputCode,$code,[Text.Encoding]::ASCII)
    & $compiler /nologo /noconfig /target:library "/out:$file" $inputCode | Out-Null
    Test-ReleaseCondition ($LASTEXITCODE -eq 0) 'compile versioned fixture'
    Test-ReleaseCondition (([Diagnostics.FileVersionInfo]::GetVersionInfo($file)).FileBuildPart -eq $Revision) 'version fixture'
    return $file
}
function Test-ReleasePair([string]$Current,[string]$Saved) {
    Test-ReleaseCondition ((Get-ReleaseDigest $exe) -eq $Current) 'wrong current file'
    Test-ReleaseCondition ((Get-ReleaseDigest $previous) -eq $Saved) 'wrong rollback file'
    Test-ReleaseCondition (!(Test-Path -LiteralPath $pending)) 'retired file left behind'
    Test-ReleaseCondition (@(Get-ChildItem -LiteralPath $folder -Filter '*.stage').Count -eq 0) 'staged file left behind'
    Test-ReleaseCondition ((Get-ReleaseDigest $choices) -eq $choicesHash -and (Get-ReleaseDigest $companion) -eq $companionHash) 'unrelated state changed'
}
$null = New-Item -ItemType Directory -Path $root
try {
    & $installer -TestSessionGuard | Out-Null
    $one = New-ReleaseInput 157
    $two = New-ReleaseInput 158
    $three = New-ReleaseInput 159
    $h1 = Get-ReleaseDigest $one
    $h2 = Get-ReleaseDigest $two
    $h3 = Get-ReleaseDigest $three
    $folder = (New-Item -ItemType Directory -Path (Join-Path $root 'app')).FullName
    $exe = Join-Path $folder 'FrameDeck.exe'
    $previous = Join-Path $folder 'FrameDeck.previous'
    $pending = Join-Path $folder 'FrameDeck.previous.pending'
    $choices = Join-Path $folder 'preferences.txt'
    $companion = Join-Path $folder 'local-helper.bin'
    [IO.File]::WriteAllText($choices,"hold=1,auto=0")
    [IO.File]::WriteAllText($companion,"retained")
    $choicesHash = Get-ReleaseDigest $choices
    $companionHash = Get-ReleaseDigest $companion
    $base = @{Folder=$folder;Source=$three;Sha256=$h3;PreviousSha256=$h2;BackupSha256=$h1}
    Test-ReleaseHold { & $installer @base } 'missing previous files'
    & $installer -Folder $folder -Source $one -Sha256 $h1 | Out-Null
    & $installer -Folder $folder -Source $two -Sha256 $h2 -PreviousSha256 $h1 | Out-Null
    Test-ReleasePair $h2 $h1
    Test-ReleaseHold { & $installer -Folder $folder -Source $three -Sha256 $h2 } 'wrong source'
    Test-ReleaseHold { & $installer -Rollback -Folder $folder -Sha256 $h1 -PreviousSha256 $h3 } 'changed current version'
    Test-ReleaseHold { & $installer -Rollback -Folder $folder -Sha256 $h3 -PreviousSha256 $h2 } 'wrong previous digest'
    $watch = [IO.File]::Open($previous,'Open','Read','Read')
    try { Test-ReleaseHold { & $installer @base } 'contended backup' } finally { $watch.Dispose() }
    Test-ReleasePair $h2 $h1
    $lock = [FrameDeck.ReleaseFileV1]::new($previous,$h1)
    try {
        Test-ReleaseHold { [IO.File]::WriteAllText($previous,'later') } 'writer after verification'
        Test-ReleaseHold { [IO.File]::Move($previous,$pending) } 'rename after verification'
        Test-ReleaseHold { $lock.Move($exe) } 'occupied destination'
    } finally { $lock.Dispose() }
    Test-ReleasePair $h2 $h1
    $when = [IO.File]::GetLastWriteTimeUtc($previous)
    $edit = [IO.File]::ReadAllBytes($previous)
    $edit[$edit.Length-1] = $edit[$edit.Length-1] -bxor 1
    [IO.File]::WriteAllBytes($previous,$edit)
    [IO.File]::SetLastWriteTimeUtc($previous,$when)
    $editedHash = Get-ReleaseDigest $previous
    Test-ReleaseHold { & $installer @base } 'same-length same-time backup edit'
    Test-ReleaseHold { [FrameDeck.ReleaseFileV1]::new($previous,$h1) } 'stale verification'
    Test-ReleasePair $h2 $editedHash
    [IO.File]::Copy($one,$previous,$true)
    & $installer @base | Out-Null
    Test-ReleasePair $h3 $h2
    Test-ReleaseHold { & $installer -Folder $folder -Source $two -Sha256 $h2 } 'implicit downgrade'
    & $installer -Rollback -Folder $folder -Sha256 $h2 -PreviousSha256 $h3 | Out-Null
    Test-ReleasePair $h2 $h3
    Write-Output 'PASS Installer session guard, verified upgrade, contention, changed bytes, same-path rollback and preserved companions'

    # Simulate interruption at each rename and after commit before retirement.
    [IO.File]::Move($previous,$pending)
    Test-ReleaseHold { & $installer -Folder $folder -Source $three -Sha256 $h3 } 'unreviewed interrupted update'
    & $installer -Recover -Folder $folder -Sha256 $h2 -BackupSha256 $h3 | Out-Null
    Test-ReleasePair $h2 $h3
    [IO.File]::Move($previous,$pending)
    [IO.File]::Move($exe,$previous)
    Test-ReleaseHold { & $installer -Recover -Folder $folder -Sha256 $h3 -BackupSha256 $h2 } 'wrong recovery order'
    [IO.File]::WriteAllText($exe,'external change')
    Test-ReleaseHold { & $installer -Recover -Folder $folder -Sha256 $h2 -BackupSha256 $h3 } 'new external destination'
    Test-ReleaseCondition ([IO.File]::ReadAllText($exe) -eq 'external change') 'external file overwritten'
    [IO.File]::Delete($exe)
    & $installer -Recover -Folder $folder -Sha256 $h2 -BackupSha256 $h3 | Out-Null
    Test-ReleasePair $h2 $h3
    [IO.File]::Copy($one,$pending)
    Test-ReleaseHold { & $installer -Recover -Folder $folder -Sha256 $h2 -BackupSha256 $h3 -RetiredSha256 $h2 } 'unverified retirement'
    & $installer -Recover -Folder $folder -Sha256 $h2 -BackupSha256 $h3 -RetiredSha256 $h1 | Out-Null
    Test-ReleasePair $h2 $h3
    [IO.File]::Delete($previous)
    [IO.File]::Move($exe,$previous)
    & $installer -Recover -Folder $folder -Sha256 $h2 | Out-Null
    Test-ReleaseCondition ((Get-ReleaseDigest $exe) -eq $h2 -and !(Test-Path -LiteralPath $previous)) 'single file recovery'
    Write-Output 'PASS Installer interruption recovery, exact retirement receipts and occupied paths'
} finally {
    $full = [IO.Path]::GetFullPath($root)
    if ([IO.Path]::GetDirectoryName($full) -ne [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -or
        [IO.Path]::GetFileName($full) -notmatch '^FD-upgrade-[0-9a-f]{32}$' -or
        ((Get-Item -LiteralPath $full -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected temporary folder. Review before cleanup.'
    }
    Remove-Item -LiteralPath $full -Recurse -Force
}
