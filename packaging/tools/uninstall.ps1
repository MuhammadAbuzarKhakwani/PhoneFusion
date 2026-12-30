# Removes PhoneFusion from the current user's account.
#
# What it removes:
#   1. the "Start with Windows" entry, if it points at this copy;
#   2. the Start menu shortcut;
#   3. the PhoneFusion folder itself;
#   4. if you agree, %LOCALAPPDATA%\PhoneFusion (settings, logs, this computer's identity and the
#      encrypted PIN for fingerprint unlock).
# It cannot reach the phone. What to undo there is printed at the end.
#
# "Uninstall PhoneFusion.cmd" runs a copy of this script from the temporary folder, because the
# script deletes the folder it is shipped in.
param(
    [Parameter(Mandatory = $true)][string]$Target,
    [string]$ShortcutFolder = [Environment]::GetFolderPath('Programs'),
    [string]$DataFolder = (Join-Path $env:LOCALAPPDATA 'PhoneFusion'),
    [string]$RunKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run',
    [switch]$RemoveData,   # delete settings and logs without asking
    [switch]$KeepData,     # keep them without asking
    [switch]$Yes           # do not ask before removing the program folder
)

$ErrorActionPreference = 'Stop'
$Target = [IO.Path]::GetFullPath($Target).TrimEnd('\')

# Refuse anything that is not a PhoneFusion folder: this script deletes what it is pointed at.
if (-not (Test-Path (Join-Path $Target 'app\PhoneFusion.exe'))) {
    Write-Host "$Target does not contain PhoneFusion (no app\PhoneFusion.exe). Nothing was removed."
    exit 1
}

# A running copy is never stopped from here. It may be holding a session, and its Exit also
# closes the phone connection cleanly.
$running = @(Get-Process PhoneFusion -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($Target + '\', [StringComparison]::OrdinalIgnoreCase) })
if ($running.Count -gt 0) {
    Write-Host 'PhoneFusion is still running. Right-click its icon in the notification area, choose Exit PhoneFusion, then run this again.'
    Write-Host '(If you use fingerprint unlock, choose "Turn off and forget PIN" in that menu first.)'
    exit 1
}

if (-not $Yes) {
    $answer = Read-Host "Remove PhoneFusion from $Target ? (y/n)"
    if ($answer -notmatch '^[yY]') { Write-Host 'Nothing was removed.'; exit 0 }
}

# 1. Start with Windows: only if the entry starts this copy. Another copy's entry is not ours to remove.
$entry = (Get-ItemProperty -Path $RunKey -Name PhoneFusion -ErrorAction SilentlyContinue).PhoneFusion
if ($entry -and $entry.ToLower().Contains($Target.ToLower() + '\')) {
    Remove-ItemProperty -Path $RunKey -Name PhoneFusion
    Write-Host 'Removed the "Start with Windows" entry.'
}

# 2. The Start menu shortcut, again only if it leads to this copy.
$shortcut = Join-Path $ShortcutFolder 'PhoneFusion.lnk'
if (Test-Path $shortcut) {
    $leadsTo = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut).TargetPath
    if ($leadsTo -and $leadsTo.StartsWith($Target + '\', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -Force $shortcut
        Write-Host 'Removed the Start menu shortcut.'
    }
}

# 3. The program folder.
Set-Location $env:TEMP
Remove-Item -Recurse -Force $Target
Write-Host "Removed $Target"

# 4. Settings and logs.
if (Test-Path $DataFolder) {
    $remove = $RemoveData
    if (-not $RemoveData -and -not $KeepData) {
        $remove = (Read-Host "Also delete your PhoneFusion settings, logs and saved PIN in $DataFolder ? (y/n)") -match '^[yY]'
    }
    if ($remove) { Remove-Item -Recurse -Force $DataFolder; Write-Host "Removed $DataFolder" }
    else { Write-Host "Kept $DataFolder" }
}

Write-Host ''
Write-Host 'PhoneFusion is removed from this computer. On the phone, to undo the rest:'
Write-Host '  1. Uninstall the app "PhoneFusion Companion" like any other app.'
Write-Host '  2. Settings, Developer options: tap "Revoke USB debugging authorisations", then switch USB debugging off.'
Write-Host '  3. Restart the phone. This closes the Wi-Fi connection PhoneFusion had opened.'
Write-Host 'One small helper file (about 1.5 MB) stays in the phone''s temporary folder. It does nothing by itself.'
