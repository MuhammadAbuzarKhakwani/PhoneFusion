# Builds the PhoneFusion release package: one folder and one zip under dist\ that run on a Windows
# computer with nothing installed.
#
#   powershell -ExecutionPolicy Bypass -File scripts\package.ps1 [-Version 0.1.0]
#
# What goes in:
#   app\        the program, published self-contained for 64-bit Windows (carries its own .NET runtime)
#   engine\     scrcpy and ADB exactly as fetched by fetch-engine.ps1
#   phone\      companion.apk and agent.apk, taken from the Android build outputs (this script does
#               not run Gradle: build the android folder first)
#   licenses\   licences and notices of everything bundled
#   tools\      the per-user install and uninstall scripts
#   Read me first.txt, Compatibility.txt, VERSION.txt and the four .cmd starters
#
# Three decisions worth knowing:
#   - Everything is built into dist\_build, never into the projects' own bin and obj folders. A
#     PhoneFusion that is running from a development build keeps those locked, and a release must not
#     depend on what happens to be lying in them.
#   - The package is checked for personal data before it is zipped. The developer's own settings file
#     holds a phone's serial number and network addresses; those strings, the Windows user name, the
#     computer name and the git identity are searched for in every packaged file (inside the APKs
#     too) and the script fails if one is found.
#   - The finished program is started once with --preflight, which writes its start-up checks to a
#     file and exits without taking the one-copy lock or starting ADB. The package is only accepted
#     if that report says the program found its own engine and phone packages.
param(
    [string]$Version = '0.1.0',
    [string]$OutputFolder,
    [switch]$NoZip,
    [switch]$NoSelfCheck
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputFolder) { $OutputFolder = Join-Path $root 'dist' }
$name   = "PhoneFusion-$Version-win-x64"
$stage  = Join-Path $OutputFolder $name
$build  = Join-Path $OutputFolder '_build\package'
$zip    = Join-Path $OutputFolder "$name.zip"
$pack   = Join-Path $root 'packaging'

function Step($text) { Write-Host "== $text" }

# Asks git a question and returns the answer, or nothing if git is absent or this is not a checkout.
# (Windows PowerShell turns anything a program writes to its error stream into a script error once
# that stream is redirected, so the question is asked with errors relaxed.)
function Ask-Git {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $answer = & git -C $root @args 2>$null; if ($LASTEXITCODE -eq 0) { return $answer } }
    catch { }
    finally { $ErrorActionPreference = $previous }
}

# ---- 1. What must already exist ----
$engine = Join-Path $root 'engine\win64'
if (-not ((Test-Path (Join-Path $engine 'scrcpy.exe')) -and (Test-Path (Join-Path $engine 'adb.exe')))) {
    Step 'Engine files missing: fetching them'
    & (Join-Path $PSScriptRoot 'fetch-engine.ps1')
}
$engineVersion = (Get-Content (Join-Path $root 'engine\VERSION') -ErrorAction SilentlyContinue | Select-Object -First 1)

# A signed release build of each Android package is preferred; the debug build is the fallback and
# is recorded as such in VERSION.txt.
function Find-Apk($module, $base) {
    $release = Join-Path $root "android\$module\build\outputs\apk\release\$base-release.apk"
    $debug   = Join-Path $root "android\$module\build\outputs\apk\debug\$base-debug.apk"
    if (Test-Path $release) { return @{ Path = $release; Kind = 'release' } }
    if (Test-Path $debug)   { return @{ Path = $debug;   Kind = 'debug' } }
    throw "No built package for android\$module. Build the android folder first (gradlew :app:assembleDebug :agent:assembleDebug)."
}
$companion = Find-Apk 'app' 'app'
$agent     = Find-Apk 'agent' 'agent'

# ---- 2. A clean stage ----
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
if (Test-Path $zip)   { Remove-Item -Force $zip }
New-Item -ItemType Directory -Force $stage | Out-Null

# ---- 3. The program ----
Step "Publishing PhoneFusion $Version (self-contained, win-x64)"
# --artifacts-path moves every intermediate file, including the restore output, out of the projects.
# DebugType=none keeps the build machine's folder names out of the program files.
# SatelliteResourceLanguages=en leaves out a dozen folders of translated framework messages.
dotnet publish (Join-Path $root 'desktop\PhoneFusion.App\PhoneFusion.App.csproj') -nologo -v:q `
    -c Release -r win-x64 --self-contained true `
    --artifacts-path $build -o (Join-Path $stage 'app') `
    "-p:Version=$Version" -p:DebugType=none -p:DebugSymbols=false -p:SatelliteResourceLanguages=en `
    -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)" }
Get-ChildItem (Join-Path $stage 'app') -Recurse -Include *.pdb | Remove-Item -Force

# ---- 4. Engine and phone packages ----
Step "Adding the engine (scrcpy $engineVersion) and the phone packages ($($companion.Kind), $($agent.Kind))"
New-Item -ItemType Directory -Force (Join-Path $stage 'engine') | Out-Null
Copy-Item $engine (Join-Path $stage 'engine\win64') -Recurse
Copy-Item (Join-Path $root 'engine\VERSION') (Join-Path $stage 'engine\VERSION')
New-Item -ItemType Directory -Force (Join-Path $stage 'phone') | Out-Null
Copy-Item $companion.Path (Join-Path $stage 'phone\companion.apk')
Copy-Item $agent.Path     (Join-Path $stage 'phone\agent.apk')

# ---- 5. Licences ----
Step 'Adding licences and notices'
$licenses = New-Item -ItemType Directory -Force (Join-Path $stage 'licenses')
Copy-Item (Join-Path $pack 'licenses\*') $licenses
Copy-Item (Join-Path $engine 'LICENSE.txt') (Join-Path $licenses 'scrcpy-LICENSE.txt')
# The .NET licence and notices come from the SDK that built the program, so they match its version.
$dotnetRoot = Split-Path -Parent (Get-Command dotnet).Source
foreach ($file in 'LICENSE.txt', 'ThirdPartyNotices.txt') {
    $from = Join-Path $dotnetRoot $file
    if (-not (Test-Path $from)) { throw "The .NET $file was not found in $dotnetRoot; the package would lack its licence." }
    Copy-Item $from (Join-Path $licenses "dotnet-$file")
}

# ---- 6. What the user reads and clicks ----
# Text the user opens in Notepad or runs with cmd gets Windows line endings whatever git checked out.
function Copy-Text($from, $to) {
    $text = [IO.File]::ReadAllText($from) -replace "`r`n", "`n" -replace "`n", "`r`n"
    [IO.File]::WriteAllText($to, $text, (New-Object Text.UTF8Encoding($false)))
}
Copy-Text (Join-Path $pack 'Read me first.txt') (Join-Path $stage 'Read me first.txt')
Copy-Text (Join-Path $root 'docs\COMPATIBILITY.md') (Join-Path $stage 'Compatibility.txt')
Get-ChildItem $pack -Filter *.cmd | ForEach-Object { Copy-Text $_.FullName (Join-Path $stage $_.Name) }
New-Item -ItemType Directory -Force (Join-Path $stage 'tools') | Out-Null
Get-ChildItem (Join-Path $pack 'tools') -Filter *.ps1 | ForEach-Object { Copy-Text $_.FullName (Join-Path $stage "tools\$($_.Name)") }

# ---- 7. Version stamp ----
$commit = Ask-Git rev-parse --short HEAD
if (-not $commit) { $commit = 'unknown' }
elseif (Ask-Git status --porcelain) { $commit += ' plus uncommitted changes' }
$runtime = (Get-Item (Join-Path $stage 'app\System.Private.CoreLib.dll')).VersionInfo.ProductVersion -replace '[-+].*$', ''
function Sha($path) { (Get-FileHash $path -Algorithm SHA256).Hash.ToLower() }
$stamp = @(
    "PhoneFusion $Version"
    "Built:            $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm')) UTC"
    "Source commit:    $commit"
    "For:              Windows 10 version 2004 or later, and Windows 11, 64-bit (x64)"
    ".NET runtime:     $runtime (included)"
    "Mirroring engine: scrcpy $engineVersion, unmodified (included)"
    "Phone packages:   companion $($companion.Kind) build, agent $($agent.Kind) build"
    ''
    'SHA-256 of the main files:'
    "  app\PhoneFusion.exe        $(Sha (Join-Path $stage 'app\PhoneFusion.exe'))"
    "  app\PhoneFusion.dll        $(Sha (Join-Path $stage 'app\PhoneFusion.dll'))"
    "  engine\win64\scrcpy.exe    $(Sha (Join-Path $stage 'engine\win64\scrcpy.exe'))"
    "  engine\win64\adb.exe       $(Sha (Join-Path $stage 'engine\win64\adb.exe'))"
    "  phone\companion.apk        $(Sha (Join-Path $stage 'phone\companion.apk'))"
    "  phone\agent.apk            $(Sha (Join-Path $stage 'phone\agent.apk'))"
)
[IO.File]::WriteAllText((Join-Path $stage 'VERSION.txt'), ($stamp -join "`r`n") + "`r`n", (New-Object Text.UTF8Encoding($false)))

# ---- 8. No personal data ----
Step 'Checking the package for personal data'
$secrets = New-Object System.Collections.Generic.List[string]
function Add-Secret($value) { if ($value -and "$value".Trim().Length -ge 4) { $secrets.Add("$value".Trim()) } }
$settings = Join-Path $env:LOCALAPPDATA 'PhoneFusion\settings.json'
if (Test-Path $settings) {
    # Read only to learn which strings must not appear. The file itself is never copied.
    $saved = Get-Content $settings -Raw | ConvertFrom-Json
    Add-Secret $saved.WirelessPhoneSerial
    Add-Secret $saved.WirelessAddress
    foreach ($address in @($saved.WirelessKnownAddresses)) { Add-Secret $address; Add-Secret ("$address" -replace ':\d+$', '') }
}
Add-Secret (Ask-Git config user.name)
Add-Secret (Ask-Git config user.email)
# A computer name is only searched for when it is particular to this machine (DESKTOP-4F2K9Q). A plain
# word such as LAPTOP is in every manual and names nobody.
if ($env:COMPUTERNAME -match '[\d-]') { Add-Secret $env:COMPUTERNAME }
Add-Secret $env:USERPROFILE
Add-Secret ($env:USERPROFILE -replace '\\', '/')
$secrets = @($secrets | Sort-Object -Unique)

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
# Program files hold text both as single bytes and as two-byte characters; Latin-1 keeps every byte,
# so one decoded string can be searched for both forms.
$latin = [Text.Encoding]::GetEncoding(28591)
function Find-In([byte[]]$bytes, $label) {
    $haystack = $latin.GetString($bytes)
    foreach ($secret in $secrets) {
        $wide = $latin.GetString([Text.Encoding]::Unicode.GetBytes($secret))
        if ($haystack.IndexOf($secret, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $haystack.IndexOf($wide, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            "$label contains '$($secret.Substring(0, [Math]::Min(3, $secret.Length)))...' ($($secret.Length) characters)"
        }
    }
}
$leaks = @()
foreach ($file in Get-ChildItem $stage -Recurse -File) {
    $label = $file.FullName.Substring($stage.Length + 1)
    $leaks += Find-In ([IO.File]::ReadAllBytes($file.FullName)) $label
    if ($file.Extension -eq '.apk') {
        # An APK is a zip: its contents are compressed, so they are searched entry by entry.
        $archive = [IO.Compression.ZipFile]::OpenRead($file.FullName)
        try {
            foreach ($entry in $archive.Entries) {
                $memory = New-Object IO.MemoryStream
                $stream = $entry.Open(); $stream.CopyTo($memory); $stream.Dispose()
                $leaks += Find-In $memory.ToArray() "$label!$($entry.FullName)"
            }
        } finally { $archive.Dispose() }
    }
}
if ($leaks.Count -gt 0) { throw "Personal data found in the package. Nothing was zipped.`n" + ($leaks -join "`n") }
"   searched $((Get-ChildItem $stage -Recurse -File).Count) files for $($secrets.Count) strings: none found"

# ---- 9. Does the packaged program find its own pieces? ----
if (-not $NoSelfCheck) {
    Step 'Starting the packaged program once with --preflight'
    $report = Join-Path $OutputFolder "_build\preflight-$Version.txt"
    if (Test-Path $report) { Remove-Item -Force $report }
    $check = Start-Process (Join-Path $stage 'app\PhoneFusion.exe') -ArgumentList "`"--preflight=$report`"" -Wait -PassThru
    if (-not (Test-Path $report)) { throw "The packaged program wrote no pre-flight report (exit code $($check.ExitCode))." }
    $text = Get-Content $report -Raw
    $text
    $stageEngine = Join-Path $stage 'engine\win64'
    if ($text -notmatch [regex]::Escape("Mirroring engine:     $stageEngine")) { throw 'The packaged program did not find the engine inside the package.' }
    if ($text -notmatch [regex]::Escape("Phone-side packages:  $(Join-Path $stage 'phone')")) { throw 'The packaged program did not find the phone packages inside the package.' }
    if ($check.ExitCode -ne 0) { throw "The pre-flight check reported a problem on this computer (exit code $($check.ExitCode)). See the report above." }
}

# ---- 10. Zip ----
$files = Get-ChildItem $stage -Recurse -File
$size  = ($files | Measure-Object Length -Sum).Sum
if (-not $NoZip) {
    Step 'Zipping'
    # Entry names are written with forward slashes, as the zip format requires. (Windows PowerShell's
    # one-call "zip this folder" writes backslashes, which only Windows' own tools read as folders.)
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            $entry = "$name/" + $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $archive.Dispose() }
    $hash = Sha $zip
    [IO.File]::WriteAllText("$zip.sha256", "$hash  $name.zip`r`n")
    "Package: $zip"
    "         {0:N1} MB zipped, {1:N1} MB unpacked, {2} files, sha256 {3}" -f ((Get-Item $zip).Length / 1MB), ($size / 1MB), $files.Count, $hash
} else {
    "Package folder: $stage ({0:N1} MB, {1} files)" -f ($size / 1MB), $files.Count
}
