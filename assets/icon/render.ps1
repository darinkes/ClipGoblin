<#
.SYNOPSIS
    Renders the ClipGoblin icon from its SVG sources: PNGs, the multi-size Windows .ico, the website
    copies in docs/ and the social preview image.
.DESCRIPTION
    Uses headless Microsoft Edge as the SVG renderer, so nothing extra has to be installed on Windows.
    Each size comes from the SVG drawn for it:
      clipgoblin.svg        48 px and up
      clipgoblin-small.svg  20 to 32 px (simplified)
      clipgoblin-16.svg     16 px (drawn on the pixel grid)
.EXAMPLE
    ./assets/icon/render.ps1
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$iconDir = $PSScriptRoot
$assetsDir = Split-Path -Parent $iconDir
$root = Split-Path -Parent $assetsDir
$docsDir = Join-Path $root 'docs'

$edge = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) {
    throw 'Microsoft Edge not found; it renders the SVGs.'
}

# Which SVG each size is rendered from.
$sources = [ordered]@{
    512 = 'clipgoblin.svg'
    256 = 'clipgoblin.svg'
    64  = 'clipgoblin.svg'
    48  = 'clipgoblin.svg'
    32  = 'clipgoblin-small.svg'
    24  = 'clipgoblin-small.svg'
    20  = 'clipgoblin-small.svg'
    16  = 'clipgoblin-16.svg'
}
$icoSizes = @(16, 20, 24, 32, 48, 64, 256)

$workDir = Join-Path ([IO.Path]::GetTempPath()) "clipgoblin-icon-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $workDir | Out-Null

function Invoke-EdgeScreenshot([string]$Page, [string]$Output, [int]$Width, [int]$Height, [switch]$Transparent) {
    $url = 'file:///' + ($Page -replace '\\', '/')
    $arguments = @(
        '--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=1',
        "--user-data-dir=$workDir\edge-profile", '--allow-file-access-from-files',
        '--virtual-time-budget=3000', "--window-size=$Width,$Height", "--screenshot=$Output"
    )
    if ($Transparent) {
        $arguments += '--default-background-color=00000000'
    }
    & $edge @arguments $url 2>&1 | Out-Null
    # Edge returns before the file is always on disk.
    for ($attempt = 0; $attempt -lt 50 -and -not (Test-Path $Output); $attempt++) {
        Start-Sleep -Milliseconds 200
    }
    if (-not (Test-Path $Output)) {
        throw "Edge did not render $Page"
    }
}

# Writes an .ico with a 32-bit BMP entry per size and PNG for 256 px, the layout Windows expects.
function Write-Ico([string]$Path, [hashtable]$Bitmaps, [int[]]$Sizes) {
    $images = foreach ($size in $Sizes) {
        $bitmap = $Bitmaps[$size]
        $stream = [IO.MemoryStream]::new()
        if ($size -ge 256) {
            $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
        }
        else {
            $writer = [IO.BinaryWriter]::new($stream)
            # BITMAPINFOHEADER; the height counts the colour rows and the AND mask rows.
            $writer.Write([int]40); $writer.Write([int]$size); $writer.Write([int]($size * 2))
            $writer.Write([int16]1); $writer.Write([int16]32); $writer.Write([int]0)
            $writer.Write([int]0); $writer.Write([int]0); $writer.Write([int]0)
            $writer.Write([int]0); $writer.Write([int]0)
            # Colour rows bottom-up as BGRA.
            for ($y = $size - 1; $y -ge 0; $y--) {
                for ($x = 0; $x -lt $size; $x++) {
                    $pixel = $bitmap.GetPixel($x, $y)
                    $writer.Write([byte]$pixel.B); $writer.Write([byte]$pixel.G)
                    $writer.Write([byte]$pixel.R); $writer.Write([byte]$pixel.A)
                }
            }
            # AND mask, all zero: the alpha channel decides transparency. Rows pad to 4 bytes.
            $maskRowBytes = [int]([math]::Ceiling($size / 32) * 4)
            $writer.Write([byte[]]::new($maskRowBytes * $size))
            $writer.Flush()
        }
        [pscustomobject]@{ Size = $size; Data = $stream.ToArray() }
    }

    $file = [IO.File]::Create($Path)
    try {
        $writer = [IO.BinaryWriter]::new($file)
        $writer.Write([int16]0); $writer.Write([int16]1); $writer.Write([int16]$images.Count)
        $offset = 6 + 16 * $images.Count
        foreach ($image in $images) {
            # Width and height 0 mean 256.
            $dimension = if ($image.Size -ge 256) { 0 } else { $image.Size }
            $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
            $writer.Write([byte]0); $writer.Write([byte]0)
            $writer.Write([int16]1); $writer.Write([int16]32)
            $writer.Write([int]$image.Data.Length); $writer.Write([int]$offset)
            $offset += $image.Data.Length
        }
        foreach ($image in $images) {
            $writer.Write($image.Data)
        }
        $writer.Flush()
    }
    finally {
        $file.Dispose()
    }
}

try {
    # All sizes side by side on one transparent page, then cut apart.
    $gap = 8
    $x = 0
    $placements = foreach ($entry in $sources.GetEnumerator()) {
        [pscustomobject]@{ Size = [int]$entry.Key; Source = $entry.Value; X = $x }
        $x += [int]$entry.Key + $gap
    }
    $images = ($placements | ForEach-Object {
        $source = 'file:///' + ((Join-Path $iconDir $_.Source) -replace '\\', '/')
        "<img src=`"$source`" style=`"position:absolute;left:$($_.X)px;top:0;width:$($_.Size)px;height:$($_.Size)px`">"
    }) -join "`n"
    $page = Join-Path $workDir 'sheet.html'
    Set-Content $page "<!doctype html><html><body style=`"margin:0;background:transparent`">$images</body></html>"
    $sheetPath = Join-Path $workDir 'sheet.png'
    Invoke-EdgeScreenshot -Page $page -Output $sheetPath -Width $x -Height 512 -Transparent

    $sheet = [System.Drawing.Bitmap]::new($sheetPath)
    $bitmaps = @{}
    foreach ($placement in $placements) {
        $area = [System.Drawing.Rectangle]::new($placement.X, 0, $placement.Size, $placement.Size)
        $bitmaps[$placement.Size] = $sheet.Clone($area, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    }
    $sheet.Dispose()

    $bitmaps[512].Save((Join-Path $iconDir 'clipgoblin-512.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmaps[256].Save((Join-Path $iconDir 'clipgoblin-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Ico -Path (Join-Path $iconDir 'clipgoblin.ico') -Bitmaps $bitmaps -Sizes $icoSizes
    foreach ($bitmap in $bitmaps.Values) {
        $bitmap.Dispose()
    }

    # The website uses the master SVG plus a PNG fallback.
    Copy-Item (Join-Path $iconDir 'clipgoblin.svg') $docsDir
    Copy-Item (Join-Path $iconDir 'clipgoblin-256.png') $docsDir

    # The social preview page shows the icon, so it is rendered again too.
    $socialPreview = Join-Path $assetsDir 'social-preview.png'
    Remove-Item $socialPreview -ErrorAction SilentlyContinue
    Invoke-EdgeScreenshot -Page (Join-Path $assetsDir 'social-preview.html') -Output $socialPreview -Width 1280 -Height 640
    Copy-Item $socialPreview $docsDir

    Write-Host "Rendered the icon into $iconDir, $docsDir and the social preview."
}
finally {
    Remove-Item $workDir -Recurse -Force -ErrorAction SilentlyContinue
}
