<#
.SYNOPSIS
    Downloads the native runtime dependencies of ClipGoblin (LGPL builds only):
      - ffmpeg.exe / ffprobe.exe  (BtbN/FFmpeg-Builds, win64-lgpl, latest release branch)
      - libmpv-2.dll              (zhongfly/mpv-winbuild, mpv-dev-lgpl-x86_64)
    into deps/win-x64/. Re-run with -Force to update.
#>
[CmdletBinding()]
param(
    [string]$FfmpegMajor = '9.1',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is painfully slow with the progress bar

$root    = Split-Path -Parent $PSScriptRoot
$outDir  = Join-Path $root 'deps/win-x64'
$tmpDir  = Join-Path ([IO.Path]::GetTempPath()) "clipgoblin-deps-$([guid]::NewGuid().ToString('N'))"
$headers = @{ 'User-Agent' = 'clipgoblin-fetch-deps' }
if ($env:GITHUB_TOKEN) { $headers['Authorization'] = "Bearer $env:GITHUB_TOKEN" }

function Get-ReleaseAsset([string]$repo, [string]$pattern) {
    $release = Invoke-RestMethod -Headers $headers "https://api.github.com/repos/$repo/releases/latest"
    $asset = $release.assets | Where-Object { $_.name -match $pattern } | Select-Object -First 1
    if (-not $asset) { throw "No asset matching '$pattern' in latest release of $repo" }
    return $asset
}

function Save-AndExtract($asset, [string]$name) {
    $archive = Join-Path $tmpDir $asset.name
    $extract = Join-Path $tmpDir $name
    Write-Host "  downloading $($asset.name) ($([math]::Round($asset.size / 1MB)) MB)"
    Invoke-WebRequest -Headers $headers -Uri $asset.browser_download_url -OutFile $archive
    New-Item -ItemType Directory -Force $extract | Out-Null
    tar -xf $archive -C $extract       # Windows' bsdtar handles .zip and .7z
    if ($LASTEXITCODE -ne 0) { throw "Extracting $($asset.name) failed" }
    return $extract
}

New-Item -ItemType Directory -Force $outDir, $tmpDir | Out-Null
try {
    $ffmpegDone = (Test-Path "$outDir/ffmpeg.exe") -and (Test-Path "$outDir/ffprobe.exe")
    if ($Force -or -not $ffmpegDone) {
        Write-Host "ffmpeg $FfmpegMajor (LGPL)"
        $pattern = "^ffmpeg-n$([regex]::Escape($FfmpegMajor))-latest-win64-lgpl-$([regex]::Escape($FfmpegMajor))\.zip$"
        $dir = Save-AndExtract (Get-ReleaseAsset 'BtbN/FFmpeg-Builds' $pattern) 'ffmpeg'
        foreach ($exe in 'ffmpeg.exe', 'ffprobe.exe') {
            Get-ChildItem $dir -Recurse -Filter $exe | Select-Object -First 1 | Copy-Item -Destination $outDir -Force
        }
        Get-ChildItem $dir -Recurse -Filter 'LICENSE*' | Select-Object -First 1 |
            Copy-Item -Destination (Join-Path $outDir 'LICENSE.ffmpeg.txt') -Force
    } else { Write-Host 'ffmpeg already present (use -Force to update)' }

    if ($Force -or -not (Test-Path "$outDir/libmpv-2.dll")) {
        Write-Host 'libmpv (LGPL)'
        $dir = Save-AndExtract (Get-ReleaseAsset 'zhongfly/mpv-winbuild' '^mpv-dev-lgpl-x86_64-\d') 'mpv'
        Get-ChildItem $dir -Recurse -Filter 'libmpv-2.dll' | Select-Object -First 1 | Copy-Item -Destination $outDir -Force
    } else { Write-Host 'libmpv already present (use -Force to update)' }

    foreach ($f in 'ffmpeg.exe', 'ffprobe.exe', 'libmpv-2.dll') {
        if (-not (Test-Path "$outDir/$f")) { throw "$f missing after download" }
    }
    Write-Host "Done -> $outDir"
}
finally {
    Remove-Item -Recurse -Force $tmpDir -ErrorAction SilentlyContinue
}
