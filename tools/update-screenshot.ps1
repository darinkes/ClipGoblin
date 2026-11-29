<#
.SYNOPSIS
    Takes a new screenshot of the library for the website (docs/screenshot.jpg).
.DESCRIPTION
    Run it after bigger UI changes, on a published build (./tools/publish.ps1).

    The app is pointed at a temporary library of hard links to the game recordings in the replay
    folder, so nothing is copied or moved, and removing the links afterwards leaves the recordings
    untouched. Only files with NVIDIA's game naming ("Game 2026.11.29 - 10.00.00...") are linked.
    Desktop and tool captures are skipped, because they can show private windows such as a browser.

    The window is captured at the size the website reserves for the image, and the website's link to
    the image gets a new version query so browsers load the new file. Check the result before
    committing it: it is published as is.
#>
[CmdletBinding()]
param(
    # The folder with the recordings; NVIDIA's default is the Videos folder.
    [string]$ReplayFolder = [Environment]::GetFolderPath('MyVideos'),
    [string]$Exe,
    # Time for the thumbnails of the whole library to load.
    [int]$WaitSeconds = 40
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# The website's <img> declares this size; keep them in sync.
$imageWidth = 1456
$imageHeight = 912

# Captures that aren't games and may show private screens.
$excludedSources = @('Desktop', 'Captures', 'Notepad', 'Windows Terminal', 'NVIDIA', 'Base Profile',
    'EA Desktop', 'EA Link', 'StreamDeck', 'SteelSeries Moments', 'RED Launcher Service',
    'Resolve Project Backups', 'CacheClip')
$nvidiaName = [regex]'^(?<game>.+?) \d{4}\.\d{2}\.\d{2} - \d{2}\.\d{2}\.\d{2}'

if (-not $Exe) {
    $Exe = Join-Path $root 'publish/win-x64/ClipGoblin.exe'
}
if (-not (Test-Path $Exe)) {
    throw "$Exe not found. Publish first with ./tools/publish.ps1."
}

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class ScreenshotWindow {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect rect, int size);

    // The visible frame, without the invisible resize borders that GetWindowRect includes.
    public static Rect VisibleBounds(IntPtr window) {
        Rect rect;
        DwmGetWindowAttribute(window, 9, out rect, Marshal.SizeOf(typeof(Rect)));
        return rect;
    }
}
"@
[ScreenshotWindow]::SetProcessDPIAware() | Out-Null

function New-LinkedLibrary([string]$source, [string]$target) {
    $count = 0
    $videos = Get-ChildItem $source -Recurse -File -Include '*.mp4', '*.mkv'
    foreach ($video in $videos) {
        $match = $nvidiaName.Match($video.Name)
        if (-not $match.Success -or $excludedSources -contains $match.Groups['game'].Value) {
            continue
        }

        $relative = $video.FullName.Substring($source.Length).TrimStart('\', '/')
        $link = Join-Path $target $relative
        New-Item -ItemType Directory -Force (Split-Path -Parent $link) | Out-Null
        New-Item -ItemType HardLink -Path $link -Target $video.FullName | Out-Null
        $count++
    }
    return $count
}

function Set-VisibleSize([IntPtr]$window, [int]$width, [int]$height) {
    $outer = New-Object ScreenshotWindow+Rect
    [ScreenshotWindow]::GetWindowRect($window, [ref]$outer) | Out-Null
    $visible = [ScreenshotWindow]::VisibleBounds($window)
    $extraWidth = ($outer.Right - $outer.Left) - ($visible.Right - $visible.Left)
    $extraHeight = ($outer.Bottom - $outer.Top) - ($visible.Bottom - $visible.Top)
    [ScreenshotWindow]::MoveWindow($window, 40, 40, $width + $extraWidth, $height + $extraHeight, $true) | Out-Null
}

function Save-WindowImage([IntPtr]$window, [string]$path) {
    $bounds = [ScreenshotWindow]::VisibleBounds($window)
    $bitmap = New-Object System.Drawing.Bitmap ($bounds.Right - $bounds.Left), ($bounds.Bottom - $bounds.Top)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bitmap.Size)
    $jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
    $quality = New-Object System.Drawing.Imaging.EncoderParameters 1
    $quality.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 90L
    $bitmap.Save($path, $jpeg, $quality)
    $graphics.Dispose()
    $bitmap.Dispose()
    return "$($bounds.Right - $bounds.Left)x$($bounds.Bottom - $bounds.Top)"
}

$library = Join-Path ([IO.Path]::GetTempPath()) 'ClipGoblinScreenshot'
if (Test-Path $library) {
    Remove-Item $library -Recurse -Force
}
New-Item -ItemType Directory $library | Out-Null

$app = $null
try {
    $linked = New-LinkedLibrary -source (Resolve-Path $ReplayFolder).Path -target $library
    if ($linked -eq 0) {
        throw "No game recordings with NVIDIA's naming found in $ReplayFolder."
    }
    Write-Host "Linked $linked recordings from $ReplayFolder."

    $app = Start-Process -FilePath $Exe -ArgumentList @('--folder', "`"$library`"") -PassThru
    while ($app.MainWindowHandle -eq [IntPtr]::Zero -and -not $app.HasExited) {
        Start-Sleep -Milliseconds 200
        $app.Refresh()
    }

    $window = $app.MainWindowHandle
    Set-VisibleSize $window $imageWidth $imageHeight

    # Windows only lets a process bring a window to the front right after a key press.
    [ScreenshotWindow]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [ScreenshotWindow]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    [ScreenshotWindow]::SetForegroundWindow($window) | Out-Null

    # The mouse away from the window, so no card shows its hover state.
    [ScreenshotWindow]::SetCursorPos(0, 0) | Out-Null
    Start-Sleep -Seconds $WaitSeconds

    $size = Save-WindowImage $window (Join-Path $root 'docs/screenshot.jpg')
    Write-Host "Saved docs/screenshot.jpg ($size)."
}
finally {
    if ($app -and -not $app.HasExited) {
        $app.CloseMainWindow() | Out-Null
        if (-not $app.WaitForExit(10000)) {
            $app.Kill()
        }
    }

    # Removes only the hard links; the recordings stay where they are.
    Remove-Item $library -Recurse -Force -ErrorAction SilentlyContinue
}

# A new version query makes browsers load the new image instead of a cached one.
$page = Join-Path $root 'docs/index.html'
$version = Get-Date -Format 'yyyyMMddHHmm'
$html = [IO.File]::ReadAllText($page)
$html = [regex]::Replace($html, 'screenshot\.jpg(\?v=\d+)?', "screenshot.jpg?v=$version")
[IO.File]::WriteAllText($page, $html)
Write-Host "Updated the image version in docs/index.html. Check the screenshot before committing."
