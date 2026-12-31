# Builds the deck and exports it to PDF (and, with -Images, one PNG per slide into _render\).
#   powershell -ExecutionPolicy Bypass -File build.ps1 [-Images] [-ScreenshotsFrom <folder>] [-Name <file name without extension>]
# -Name writes the deck under another name, for when the usual file is open in PowerPoint.
# Needs Node.js. The PDF and the images need PowerPoint; without it only the .pptx is written.
# -ScreenshotsFrom copies the PNG/JPEG files found in that folder into assets\app\. A copied file is
# only used once screenshots.json marks it "reviewed": true and gives it callouts (see that file).
param([switch]$Images, [string]$ScreenshotsFrom, [string]$Name = 'PhoneFusion-OS-presentation')

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here

if ($ScreenshotsFrom -and (Test-Path $ScreenshotsFrom)) {
    New-Item -ItemType Directory -Force "$here\assets\app" | Out-Null
    Get-ChildItem $ScreenshotsFrom -File | Where-Object { $_.Extension -match '^\.(png|jpe?g)$' } |
        ForEach-Object { Copy-Item $_.FullName "$here\assets\app\" -Force }
}

if (-not $env:NODE_PATH -and -not (Test-Path "$here\node_modules\pptxgenjs")) { npm install --no-audit --no-fund }
$env:PF_DECK_NAME = $Name
node build-deck.js
if ($LASTEXITCODE -ne 0) { throw "build-deck.js failed" }

$pptx = Join-Path $here "$Name.pptx"
$pdf = Join-Path $here "$Name.pdf"
$wasRunning = [bool](Get-Process POWERPNT -ErrorAction SilentlyContinue)
try { $app = New-Object -ComObject PowerPoint.Application } catch { Write-Host 'PowerPoint not found: no PDF written.'; exit 0 }
try {
    # Open(FileName, ReadOnly, Untitled, WithWindow)
    $deck = $app.Presentations.Open($pptx, -1, 0, 0)
    $deck.SaveAs($pdf, 32)   # 32 = ppSaveAsPDF
    if ($Images) {
        $out = Join-Path $here '_render'
        if (Test-Path $out) { Remove-Item $out -Recurse -Force }
        New-Item -ItemType Directory $out | Out-Null
        foreach ($slide in $deck.Slides) { $slide.Export((Join-Path $out ('slide-{0:d2}.png' -f $slide.SlideIndex)), 'PNG', 1600, 900) }
    }
    $deck.Close()
    Write-Host "wrote $pdf"
}
finally {
    # Only close PowerPoint if this script started it.
    if (-not $wasRunning) { $app.Quit() }
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($app)
}
