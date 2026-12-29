# Downloads the pinned scrcpy release into /engine and verifies its checksum.
# The engine is shipped unmodified (Apache 2.0). To upgrade: change $Version, run, re-run the test matrix.
param([string]$Version = '5.2')

$ErrorActionPreference = 'Stop'
$root   = Split-Path -Parent $PSScriptRoot
$engine = Join-Path $root 'engine'
$name   = "scrcpy-win64-v$Version"
$zip    = Join-Path $engine "$name.zip"
$base   = "https://github.com/Genymobile/scrcpy/releases/download/v$Version"

New-Item -ItemType Directory -Force $engine | Out-Null
# curl.exe ships with Windows 10 and later; Invoke-WebRequest stalls on large downloads in Windows PowerShell 5.1.
curl.exe -L --fail --silent --show-error --connect-timeout 20 --max-time 600 -o $zip "$base/$name.zip"
if ($LASTEXITCODE -ne 0) { throw "Download failed (curl exit code $LASTEXITCODE)" }
$sums = (curl.exe -L --fail --silent --show-error --connect-timeout 20 --max-time 60 "$base/SHA256SUMS.txt") -join "`n"
if ($LASTEXITCODE -ne 0) { throw "Checksum download failed (curl exit code $LASTEXITCODE)" }

$expected = ($sums -split "`n" | Where-Object { $_ -match [regex]::Escape("$name.zip") }) -replace '\s.*$', ''
$actual   = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
if (-not $expected -or $expected.Trim().ToLower() -ne $actual) {
    Remove-Item $zip
    throw "Checksum mismatch for $name.zip (expected '$expected', got '$actual')"
}

$target = Join-Path $engine 'win64'
if (Test-Path $target) { Remove-Item -Recurse -Force $target }
Expand-Archive $zip -DestinationPath $engine
Rename-Item (Join-Path $engine $name) $target
Remove-Item $zip
Set-Content (Join-Path $engine 'VERSION') $Version -Encoding ascii
"Engine $Version ready in $target (sha256 $actual)"
