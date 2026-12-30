# Installs PhoneFusion for the current user only.
#
# What it does, and nothing else:
#   1. copies this folder to %LOCALAPPDATA%\Programs\PhoneFusion (replacing an older copy there);
#   2. clears the "downloaded from the internet" mark on the copied files, so Windows asks once
#      (for this installer) and not again for every program inside the folder;
#   3. adds a "PhoneFusion" shortcut to the Start menu;
#   4. starts PhoneFusion.
# No administrator rights, no services, no drivers, nothing outside the user's own account.
# Settings and logs live in %LOCALAPPDATA%\PhoneFusion and are left alone, so installing a newer
# version over an older one keeps them.
#
# The parameters exist so the script can be tried against a scratch folder.
param(
    [string]$Target = (Join-Path $env:LOCALAPPDATA 'Programs\PhoneFusion'),
    [string]$ShortcutFolder = [Environment]::GetFolderPath('Programs'),
    [switch]$NoShortcut,
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$exe    = Join-Path $source 'app\PhoneFusion.exe'

if (-not (Test-Path $exe)) {
    Write-Host 'PhoneFusion.exe was not found. Extract the whole zip first (right-click, Extract All), then run the installer from the extracted folder.'
    exit 1
}
if ([Environment]::OSVersion.Version.Build -lt 19041) {
    Write-Host "This Windows (build $([Environment]::OSVersion.Version.Build)) is older than Windows 10 version 2004. PhoneFusion may not work here. Installing anyway."
}

$source = (Resolve-Path $source).Path.TrimEnd('\')
$Target = [IO.Path]::GetFullPath($Target).TrimEnd('\')

# A running copy keeps its files open, and replacing them under it would fail half way.
# It is never stopped from here: it may be in the middle of something.
$running = @(Get-Process PhoneFusion -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Target + '\', [StringComparison]::OrdinalIgnoreCase) })
if ($running.Count -gt 0) {
    Write-Host 'PhoneFusion is running from the installed folder. Right-click its icon in the notification area, choose Exit PhoneFusion, then run this installer again.'
    exit 1
}

if ($source -ne $Target) {
    Write-Host "Copying PhoneFusion to $Target"
    New-Item -ItemType Directory -Force $Target | Out-Null
    # Only the program's own folders are replaced; anything else the user put there is left alone.
    foreach ($name in 'app', 'engine', 'phone', 'licenses', 'tools') {
        $old = Join-Path $Target $name
        if (Test-Path $old) { Remove-Item -Recurse -Force $old }
    }
    Copy-Item -Path (Join-Path $source '*') -Destination $Target -Recurse -Force
}
Get-ChildItem $Target -Recurse -File | Unblock-File

if (-not $NoShortcut) {
    New-Item -ItemType Directory -Force $ShortcutFolder | Out-Null
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path $ShortcutFolder 'PhoneFusion.lnk'))
    $link.TargetPath = Join-Path $Target 'app\PhoneFusion.exe'
    $link.WorkingDirectory = Join-Path $Target 'app'
    $link.Description = 'Use your Android phone from this computer'
    $link.Save()
    Write-Host 'Added PhoneFusion to the Start menu.'
}

Write-Host ''
Write-Host 'PhoneFusion is installed.'
Write-Host 'Next: switch on USB debugging on the phone and plug it in. "Read me first.txt" has the steps,'
Write-Host 'and the PhoneFusion status window shows what is still missing.'
Write-Host "To remove it later: `"Uninstall PhoneFusion`" in $Target"

if (-not $NoStart) { Start-Process (Join-Path $Target 'app\PhoneFusion.exe') }
