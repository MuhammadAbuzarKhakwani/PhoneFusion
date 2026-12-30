# Installs what is needed to build the Android side, with no administrator rights and no Android Studio:
#   - a portable JDK 21            -> %LOCALAPPDATA%\PhoneFusionTools\jdk
#   - Gradle (only to create the wrapper) -> %LOCALAPPDATA%\PhoneFusionTools\gradle
#   - Android SDK command-line tools, platform and build tools -> %LOCALAPPDATA%\Android\Sdk
# Safe to run again: finished steps are skipped and interrupted downloads resume.
# Android Studio, if installed later, finds and reuses the same SDK folder.
param(
    [switch]$AcceptLicenses,          # accept the Android SDK licence terms (required to install SDK packages)
    [string]$GradleVersion = '9.9.4',
    [string]$CmdlineToolsBuild = '13114758',
    [string]$Platform = 'android-36',
    [string]$BuildTools = '36.0.0'
)

$ErrorActionPreference = 'Stop'
$tools = Join-Path $env:LOCALAPPDATA 'PhoneFusionTools'
$sdk   = Join-Path $env:LOCALAPPDATA 'Android\Sdk'
$cache = Join-Path $tools 'downloads'
New-Item -ItemType Directory -Force $tools, $sdk, $cache | Out-Null

function Get-File($url, $path) {
    if (Test-Path "$path.done") { return }
    Write-Host "downloading $(Split-Path -Leaf $path)"
    # -C - resumes a partial file; retries cover a flaky link.
    curl.exe -L --fail --silent --show-error --connect-timeout 30 --retry 20 --retry-delay 5 --retry-all-errors -C - -o $path $url
    if ($LASTEXITCODE -ne 0) { throw "download failed: $url (curl exit $LASTEXITCODE)" }
    Set-Content "$path.done" 'ok'
}

# --- JDK ---
$jdk = Join-Path $tools 'jdk'
if (-not (Test-Path (Join-Path $jdk 'bin\java.exe'))) {
    $zip = Join-Path $cache 'jdk21.zip'
    Get-File 'https://api.adoptium.net/v3/binary/latest/21/ga/windows/x64/jdk/hotspot/normal/eclipse' $zip
    $tmp = Join-Path $tools 'jdk-extract'
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    tar.exe -xf $zip -C (New-Item -ItemType Directory -Force $tmp).FullName
    Move-Item (Get-ChildItem $tmp -Directory | Select-Object -First 1).FullName $jdk
    Remove-Item -Recurse -Force $tmp
}
$env:JAVA_HOME = $jdk
$env:Path = "$jdk\bin;$env:Path"
# java prints its version on standard error; going through cmd keeps Windows PowerShell 5.1 from treating that as a failure.
Write-Host "JDK: $(cmd /c "`"$jdk\bin\java.exe`" -version 2>&1" | Select-Object -First 1)"

# --- Android command-line tools ---
$sdkmanager = Join-Path $sdk 'cmdline-tools\latest\bin\sdkmanager.bat'
if (-not (Test-Path $sdkmanager)) {
    $zip = Join-Path $cache 'cmdline-tools.zip'
    Get-File "https://dl.google.com/android/repository/commandlinetools-win-${CmdlineToolsBuild}_latest.zip" $zip
    $tmp = Join-Path $tools 'cmdline-extract'
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    tar.exe -xf $zip -C (New-Item -ItemType Directory -Force $tmp).FullName
    New-Item -ItemType Directory -Force (Join-Path $sdk 'cmdline-tools') | Out-Null
    Move-Item (Join-Path $tmp 'cmdline-tools') (Join-Path $sdk 'cmdline-tools\latest')
    Remove-Item -Recurse -Force $tmp
}

# --- SDK packages ---
$needed = @("platforms;$Platform", "build-tools;$BuildTools", 'platform-tools') | Where-Object {
    -not (Test-Path (Join-Path $sdk ($_ -replace ';', '\')))
}
if ($needed) {
    if (-not $AcceptLicenses) { throw "SDK packages are missing ($($needed -join ', ')). Re-run with -AcceptLicenses to accept the Android SDK licence terms and install them." }
    Write-Host "installing $($needed -join ', ')"
    # sdkmanager reads its answers from standard input; a file redirected through cmd is the form it
    # accepts reliably (a PowerShell pipeline was silently ignored and nothing was installed).
    $yes = Join-Path $cache 'yes.txt'
    Set-Content $yes (('y' + "`r`n") * 60) -Encoding ascii
    cmd /c "`"$sdkmanager`" --sdk_root=`"$sdk`" --licenses < `"$yes`"" | Out-Null
    $packages = ($needed | ForEach-Object { "`"$_`"" }) -join ' '
    cmd /c "`"$sdkmanager`" --sdk_root=`"$sdk`" $packages < `"$yes`"" | Select-Object -Last 3
    $missing = $needed | Where-Object { -not (Test-Path (Join-Path $sdk ($_ -replace ';', '\'))) }
    if ($missing) { throw "SDK packages were not installed: $($missing -join ', ')" }
}

# --- Gradle wrapper ---
$android = Join-Path (Split-Path -Parent $PSScriptRoot) 'android'
if (-not (Test-Path (Join-Path $android 'gradlew.bat'))) {
    $gradleHome = Join-Path $tools "gradle-$GradleVersion"
    if (-not (Test-Path (Join-Path $gradleHome 'bin\gradle.bat'))) {
        $zip = Join-Path $cache "gradle-$GradleVersion-bin.zip"
        Get-File "https://services.gradle.org/distributions/gradle-$GradleVersion-bin.zip" $zip
        tar.exe -xf $zip -C $tools
    }
    # Run in an empty folder so the wrapper is generated without evaluating the Android build.
    $empty = New-Item -ItemType Directory -Force (Join-Path $tools 'wrapper-gen')
    Set-Content (Join-Path $empty 'settings.gradle.kts') 'rootProject.name = "wrapper"'
    Push-Location $empty
    try { & (Join-Path $gradleHome 'bin\gradle.bat') wrapper --gradle-version $GradleVersion --no-daemon -q } finally { Pop-Location }
    Copy-Item (Join-Path $empty 'gradlew'), (Join-Path $empty 'gradlew.bat') $android
    Copy-Item (Join-Path $empty 'gradle') $android -Recurse -Force
}

Set-Content (Join-Path $android 'local.properties') ("sdk.dir=" + ($sdk -replace '\\', '/'))
Write-Host ""
Write-Host "Ready. To build in a new terminal:"
Write-Host "  `$env:JAVA_HOME = '$jdk'"
Write-Host "  cd android; .\gradlew.bat :core:test :app:assembleDebug :agent:assembleDebug"
