# Compares engine settings on the connected phone: time from process start to first frame, and
# frame rate and skipped frames while the phone's screen is kept moving with scripted swipes.
# A quick tuning aid for the quality presets; the controlled measurements are experiments E1, E3 and E4.
# Usage: close PhoneFusion first, then  powershell -File experiments\tune-engine.ps1 -Serial <serial>
param([Parameter(Mandatory)][string]$Serial, [int]$Port = 5599, [int]$MotionSeconds = 8)

$dir = Join-Path (Split-Path -Parent $PSScriptRoot) 'engine\win64'
$env:ANDROID_ADB_SERVER_PORT = $Port
$env:ADB = "$dir\adb.exe"
& $env:ADB devices | Out-Null
foreach ($i in 1..30) { if ((& $env:ADB devices) -match "$Serial\s+device") { break }; Start-Sleep -Milliseconds 500 }
if ((& $env:ADB -s $Serial shell "dumpsys window | grep isKeyguardShowing") -match 'isKeyguardShowing=true') { throw 'The phone is locked. Unlock it and run again.' }
$size = (& $env:ADB -s $Serial shell wm size) -replace '.*: ', '' -split 'x'
# Motion: fling a long list (the Settings screen) up and down.
$x = [int]([int]$size[0] * 0.5); $y1 = [int]([int]$size[1] * 0.75); $y2 = [int]([int]$size[1] * 0.25)
& $env:ADB -s $Serial shell "am start -a android.settings.SETTINGS" | Out-Null

$configs = [ordered]@{
    'native size, uncapped, audio'   = @()
    'max 1280, 60 fps, audio'        = @('--max-size=1280', '--max-fps=60')
    'max 1280, 60 fps, no audio'     = @('--max-size=1280', '--max-fps=60', '--no-audio')
    'max 1280, uncapped, audio'      = @('--max-size=1280')
    'max 1024, 60 fps, 4 Mbps'       = @('--max-size=1024', '--max-fps=60', '--video-bit-rate=4M')
}

$rows = foreach ($name in $configs.Keys) {
    $out = Join-Path $env:TEMP "pf-tune-$([guid]::NewGuid().ToString('N')).txt"
    $args = @("--serial=$Serial", '--window-title=PF-tune', '--print-fps', '--stay-awake', '--keyboard=uhid') + $configs[$name]
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $p = Start-Process "$dir\scrcpy.exe" -ArgumentList $args -RedirectStandardOutput $out -RedirectStandardError "$out.err" -WindowStyle Hidden -PassThru
    $first = $null
    while ($watch.Elapsed.TotalSeconds -lt 25 -and -not $first) {
        Start-Sleep -Milliseconds 50
        if ((Get-Content $out -ErrorAction SilentlyContinue) -match 'Texture') { $first = $watch.Elapsed.TotalSeconds }
    }
    Start-Sleep 2
    $before = @(Get-Content $out).Count
    $until = (Get-Date).AddSeconds($MotionSeconds)
    while ((Get-Date) -lt $until) {
        & $env:ADB -s $Serial shell "input swipe $x $y1 $x $y2 200; input swipe $x $y2 $x $y1 200" | Out-Null
    }
    Start-Sleep 1
    $fps = @(Get-Content $out | Select-Object -Skip $before | ForEach-Object {
        if ($_ -match 'INFO: (\d+) fps(?: \(\+(\d+) frames skipped\))?') { [pscustomobject]@{ Fps = [int]$Matches[1]; Skipped = [int]("0" + $Matches[2]) } }
    })
    $cpu = (Get-Process -Id $p.Id).CPU
    $texture = ((Get-Content $out) -match 'Texture' | Select-Object -First 1) -replace '.*: ', ''
    Stop-Process -Id $p.Id -Force
    Start-Sleep 2
    Remove-Item $out, "$out.err" -ErrorAction SilentlyContinue
    [pscustomobject]@{
        Config        = $name
        FirstFrameS   = if ($first) { [math]::Round($first, 1) } else { 'none' }
        Decoded       = $texture
        MeanFps       = if ($fps) { [math]::Round(($fps | Measure-Object Fps -Average).Average) } else { 0 }
        SkippedPerS   = if ($fps) { [math]::Round(($fps | Measure-Object Skipped -Average).Average, 1) } else { 0 }
        ClientCpuS    = [math]::Round($cpu, 1)
    }
}
$rows | Format-Table -AutoSize
$csv = Join-Path $PSScriptRoot 'tune\engine-settings.csv'
New-Item -ItemType Directory -Force (Split-Path $csv) | Out-Null
$rows | Export-Csv $csv -NoTypeInformation
"CSV written to $csv"
& $env:ADB -s $Serial shell "input keyevent KEYCODE_HOME" | Out-Null
Get-CimInstance Win32_Process -Filter "Name='adb.exe'" | Where-Object { $_.CommandLine -match "$Port" } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
