# Promote one explicitly verified build. Never download or launch a program.
[CmdletBinding(DefaultParameterSetName='Install')]
param(
    [Parameter(Mandatory,ParameterSetName='Install')][Parameter(Mandatory,ParameterSetName='Rollback')][Parameter(Mandatory,ParameterSetName='Recover')][string]$Folder,
    [Parameter(Mandatory,ParameterSetName='Install')][Parameter(Mandatory,ParameterSetName='Rollback')][Parameter(Mandatory,ParameterSetName='Recover')][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$Sha256,
    [Parameter(ParameterSetName='Install')][string]$Source = (Join-Path $PSScriptRoot 'FrameDeck.exe'),
    [Parameter(ParameterSetName='Install')][Parameter(Mandatory,ParameterSetName='Rollback')]
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$PreviousSha256,
    [Parameter(ParameterSetName='Install')][Parameter(ParameterSetName='Recover')]
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$BackupSha256,
    [Parameter(Mandatory,ParameterSetName='Rollback')][switch]$Rollback,
    [Parameter(Mandatory,ParameterSetName='Recover')][switch]$Recover,
    [Parameter(ParameterSetName='Recover')][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$RetiredSha256,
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
    $inputStream = [IO.File]::OpenRead($Path)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { [BitConverter]::ToString($sha.ComputeHash($inputStream)).Replace('-','') }
        finally { $sha.Dispose() }
    } finally { $inputStream.Dispose() }
}
function Assert-DeckFile([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Expected a regular file.'
    }
}
# Lock the exact file being verified. A rename by handle does not reopen its
# source by path, and never replaces an occupied destination.
if (!('FrameDeck.ReleaseFileV1' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace FrameDeck {
    public sealed class ReleaseFileV1 : IDisposable {
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, IntPtr data, uint bytes);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoData data);
        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoData {
            internal uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow,
                WriteHigh, Serial, LengthHigh, LengthLow, Links, IndexHigh, IndexLow;
        }
        readonly FileStream stream;
        readonly string folder;
        public ReleaseFileV1(string path, string expected) {
            folder=Path.GetDirectoryName(Path.GetFullPath(path));
            // Read and DELETE access, no sharing, OPEN_EXISTING, OPEN_REPARSE_POINT.
            var handle=CreateFile(path,0x80010000,0,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
            try {
                if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                FileInfoData info;
                if(!GetFileInformationByHandle(handle,out info))throw new Win32Exception(Marshal.GetLastWin32Error());
                if(info.Links!=1||(info.Attributes&0x410)!=0)throw new IOException("Expected one regular, unlinked file.");
                stream=new FileStream(handle,FileAccess.Read);
                using(var hash=SHA256.Create()){
                    var actual=BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
                    if(!String.Equals(expected,actual,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("The file changed before the update could lock it.");
                }
            } catch {
                if(stream!=null)stream.Dispose();else handle.Dispose();
                throw;
            }
        }
        public void Move(string destination) {
            string target=Path.GetFullPath(destination);
            if(!String.Equals(folder,Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Release files must stay in the same folder.");
            byte[] name=System.Text.Encoding.Unicode.GetBytes(target);
            int length=2*IntPtr.Size, offset=length+4, size=offset+name.Length+2;
            IntPtr data=Marshal.AllocHGlobal(size);
            try {
                // FILE_RENAME_INFO. ReplaceIfExists is false and RootDirectory is NULL.
                Marshal.WriteIntPtr(data,IntPtr.Zero);
                Marshal.WriteIntPtr(data,IntPtr.Size,IntPtr.Zero);
                Marshal.WriteInt32(data,length,name.Length);
                Marshal.Copy(name,0,IntPtr.Add(data,offset),name.Length);
                Marshal.WriteInt16(data,offset+name.Length,0);
                if(!SetFileInformationByHandle(stream.SafeFileHandle,3,data,(uint)size))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            } finally { Marshal.FreeHGlobal(data); }
        }
        public void Retire() {
            IntPtr data=Marshal.AllocHGlobal(4);
            try {
                Marshal.WriteInt32(data,1);
                if(!SetFileInformationByHandle(stream.SafeFileHandle,4,data,4))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            } finally { Marshal.FreeHGlobal(data); }
        }
        public void Dispose() {stream.Dispose();}
    }
}
'@
}
function Open-DeckRelease([string]$Path,[string]$Digest) {
    if (!$Digest) { throw 'A verified digest is required for each existing file.' }
    Assert-DeckFile $Path
    [FrameDeck.ReleaseFileV1]::new($Path,$Digest)
}

$directory = Get-Item -LiteralPath $Folder -Force
if (!$directory.PSIsContainer -or $directory.FullName.StartsWith('\\') -or $directory.PSProvider.Name -ne 'FileSystem') {
    throw 'Choose a local installation folder.'
}
for ($part = $directory; $part; $part = $part.Parent) {
    if ($part.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Choose a folder without links.' }
}
$live = Join-Path $directory.FullName 'FrameDeck.exe'
$backup = Join-Path $directory.FullName 'FrameDeck.previous'
$stage = Join-Path $directory.FullName ('FrameDeck.' + [guid]::NewGuid().ToString('N') + '.stage')
$pending = Join-Path $directory.FullName 'FrameDeck.previous.pending'
$upgrade = Test-Path -LiteralPath $live
$hadBackup = Test-Path -LiteralPath $backup
$unfinished = Test-Path -LiteralPath $pending
if ($Recover) {
    # Restore the pre-change pair after a stopped move. Never guess which
    # file an operator intended, fill an occupied path or launch anything.
    Assert-DeckIdle $live
    $runningFile = $priorFile = $retiredFile = $null
    try {
        if ($RetiredSha256) {
            if (!$upgrade -or !$hadBackup -or !$unfinished -or !$BackupSha256) { throw 'Expected three verified files.' }
            $runningFile = Open-DeckRelease $live $Sha256
            $priorFile = Open-DeckRelease $backup $BackupSha256
            $retiredFile = Open-DeckRelease $pending $RetiredSha256
            Assert-DeckIdle $live
            $retiredFile.Retire()
        } else {
            if ($upgrade -eq $hadBackup -or ($upgrade -and !$unfinished) -or ($unfinished -ne [bool]$BackupSha256)) {
                throw 'Unexpected recovery layout. Preserve all files and check their digests.'
            }
            $from = if ($upgrade) { $live } else { $backup }
            Assert-DeckFile $from
            $recoverInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($from)
            if ($recoverInfo.ProductName -ne 'FrameDeck' -or $recoverInfo.FileBuildPart -lt 58) { throw 'Unrecognized recovery release.' }
            $runningFile = Open-DeckRelease $from $Sha256
            if ($unfinished) { $priorFile = Open-DeckRelease $pending $BackupSha256 }
            Assert-DeckIdle $live
            if (!$upgrade) { $runningFile.Move($live) }
            if ($unfinished) { $priorFile.Move($backup) }
        }
    } finally {
        foreach ($locked in @($runningFile,$priorFile,$retiredFile)) { if ($locked) { $locked.Dispose() } }
    }
    if ((Get-DeckHash $live) -ne $Sha256 -or ($BackupSha256 -and (Get-DeckHash $backup) -ne $BackupSha256)) {
        throw 'The recovered files changed. Review the folder before opening FrameDeck.'
    }
    Write-Output 'Verified same-path recovery.'
    return
}
if ($unfinished) { throw 'An interrupted change needs review. Check all three file hashes before using -Recover.' }
if (!$upgrade -and ($PreviousSha256 -or $BackupSha256 -or $hadBackup)) {
    throw 'The expected executable is missing. Check the folder and use -Recover if needed.'
}
if ($Rollback) {
    if (!$hadBackup) { throw 'The previous release is missing.' }
    $Source = $backup
    $BackupSha256 = $Sha256
}
Assert-DeckFile $Source
$inputFile = (Get-Item -LiteralPath $Source).FullName
if ((Get-DeckHash $inputFile) -ne $Sha256) { throw 'Build hash does not match.' }
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($inputFile)
if ($info.ProductName -ne 'FrameDeck' -or $info.FileBuildPart -lt 58) { throw 'Unrecognized FrameDeck release.' }
if ($upgrade) {
    Assert-DeckFile $live
    $old = Get-DeckHash $live
    if ($old -eq $Sha256) { Write-Output "Already installed $($info.ProductVersion)"; return }
    $prior = [Diagnostics.FileVersionInfo]::GetVersionInfo($live)
    if ($PreviousSha256) {
        if ($old -ne $PreviousSha256) { throw 'Unexpected previous build.' }
    } elseif ($prior.ProductName -ne 'FrameDeck' -or $prior.FileBuildPart -lt 58) {
        throw 'Unrecognized destination. Verify the previous release hash before migration.'
    }
    if ($Rollback) {
        if ($prior.ProductName -ne 'FrameDeck' -or $prior.FileBuildPart -le $info.FileBuildPart) {
            throw 'Rollback requires a verified older release.'
        }
    } elseif ($prior.ProductName -eq 'FrameDeck' -and $prior.FileBuildPart -ge $info.FileBuildPart) {
        throw 'Refusing to downgrade or replace a different build with the same release number.'
    }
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
$incoming = $current = $savedFile = $null
$committed = $parked = $moved = $false
try {
    if (!$Rollback) {
        [IO.File]::Copy($inputFile,$stage,$false)
        $incoming = Open-DeckRelease $stage $Sha256
    }
    if ($upgrade) { $current = Open-DeckRelease $live $old }
    if ($hadBackup) { $savedFile = Open-DeckRelease $backup $savedHash }
    if ((Test-Path -LiteralPath $pending) -or (!$hadBackup -and (Test-Path -LiteralPath $backup))) {
        throw 'Rollback files changed during the update.'
    }
    Assert-DeckIdle $live
    try {
        if ($savedFile) { $savedFile.Move($pending); $parked = $true }
        if ($current) { $current.Move($backup); $moved = $true }
        if ($Rollback) { $savedFile.Move($live) } else { $incoming.Move($live) }
        $committed = $true
    } finally {
        if (!$committed) {
            if ($moved) { $current.Move($live) }
            if ($parked) { $savedFile.Move($backup) }
        }
    }
    if ($savedFile -and !$Rollback) { $savedFile.Retire() }
} finally {
    try {
        if (!$committed -and $incoming) { $incoming.Retire() }
    } finally {
        foreach ($locked in @($incoming,$current,$savedFile)) { if ($locked) { $locked.Dispose() } }
    }
}
if ((Get-DeckHash $live) -ne $Sha256) { throw 'Installed hash mismatch. Review the rollback file.' }
if ($upgrade -and (Get-DeckHash $backup) -ne $old) { throw 'Rollback verification failed.' }
Write-Output "Verified FrameDeck $($info.ProductVersion) at $live"
