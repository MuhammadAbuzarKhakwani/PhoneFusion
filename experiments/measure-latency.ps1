# Measures the mirror's round-trip delay for several engine settings, using the phone app's measuring
# screen and desktop/PhoneFusion.Experiments "latency". See LatencyProbe.cs for exactly what is timed.
#
# Before running: the phone is unlocked, PhoneFusion is running (it owns the ADB server) with its phone
# window CLOSED, and nothing covers the middle of the screen. Do not touch the mouse while it runs.
param([Parameter(Mandatory)][string]$Serial, [int]$Samples = 25)

$root = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $root 'engine\win64'
$adb = "$dir\adb.exe"
$log = (Get-ChildItem "$env:LOCALAPPDATA\PhoneFusion\logs" | Sort-Object LastWriteTime | Select-Object -Last 1).FullName
$env:ANDROID_ADB_SERVER_PORT = [regex]::Match((Get-Content $log | Select-String 'private ADB server on port' | Select-Object -Last 1).Line, 'port (\d+)').Groups[1].Value
$env:ADB = $adb
$probe = Join-Path $root 'desktop\PhoneFusion.Experiments\bin\Debug\net10.0\PhoneFusion.Experiments.exe'

$configs = [ordered]@{
    'Balanced: 1920, 60 fps, 8M'        = @('--max-size=1920', '--max-fps=60', '--video-bit-rate=8M')
    'Balanced without audio'            = @('--max-size=1920', '--max-fps=60', '--video-bit-rate=8M', '--no-audio')
    '1280, 60 fps, 8M'                  = @('--max-size=1280', '--max-fps=60', '--video-bit-rate=8M')
    '1280, phone frame rate, 8M'        = @('--max-size=1280', '--video-bit-rate=8M')
    '1024, phone frame rate, 4M'        = @('--max-size=1024', '--video-bit-rate=4M')
    'Game: full size, phone frame rate' = @('--video-bit-rate=12M')
}

& $adb -s $Serial shell "input keyevent KEYCODE_WAKEUP; am start -n com.phonefusion.companion/.LatencyActivity" | Out-Null
Start-Sleep 2
foreach ($name in $configs.Keys) {
    $p = Start-Process "$dir\scrcpy.exe" -ArgumentList (@("--serial=$Serial", '--window-title=PF-latency', '--stay-awake', '--always-on-top', '--window-x=40', '--window-y=40', '--window-height=700') + $configs[$name]) -WindowStyle Hidden -PassThru
    $w = $null
    foreach ($i in 1..60) { Start-Sleep -Milliseconds 250; $w = Get-Process -Id $p.Id -ErrorAction SilentlyContinue | Where-Object MainWindowTitle -eq 'PF-latency'; if ($w) { break } }
    if (-not $w) { "${name}: window did not open"; continue }
    # Bring the measuring screen back to the front for every setting, and say so if it is not there.
    & $adb -s $Serial shell "input keyevent KEYCODE_WAKEUP; am start -n com.phonefusion.companion/.LatencyActivity" | Out-Null
    Start-Sleep 3
    $focus = ((& $adb -s $Serial shell "dumpsys window | grep mCurrentFocus | tail -n 1") -join '').Trim()
    if ($focus -notmatch 'LatencyActivity') { "${name}: measuring screen is not in front ($focus)" }
    & $probe latency PF-latency $Samples $name
    Stop-Process -Id $p.Id -Force
    Start-Sleep 2
}
& $adb -s $Serial shell "input keyevent KEYCODE_HOME" | Out-Null
