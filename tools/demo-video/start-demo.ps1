<#
.SYNOPSIS
    Sets up and starts the demo for Google's OAuth verification video (see design/google-verification.md).
.DESCRIPTION
    Builds a small demo library of hard links to real recordings (the originals stay untouched), a fresh data
    folder with the English UI, then starts the published ClipGoblin on them with CLIPGOBLIN_LOG on, and the
    caption bar. Run tools/publish.ps1 first.
#>
[CmdletBinding()]
param(
    # Where the demo library, data folder and log go; deleted and made again on every run.
    [string]$WorkFolder = (Join-Path $env:TEMP 'ClipGoblin-demo'),
    # Game folders in the Videos folder; the smallest recording over 10 MB of each is linked.
    [string[]]$Games = @('Call of Duty  Modern Warfare 2019', 'Battlefield 2042 Open Beta', 'Battlefield V', 'Fortnite')
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$exe = Join-Path $root 'publish\win-x64\ClipGoblin.exe'
if (-not (Test-Path $exe)) { throw "Publish ClipGoblin first: ./tools/publish.ps1" }

$library = Join-Path $WorkFolder 'library'
$data = Join-Path $WorkFolder 'data'
if (Test-Path $WorkFolder) { Remove-Item $WorkFolder -Recurse -Force }
New-Item -ItemType Directory $library, $data | Out-Null
'{ "Language": "en" }' | Set-Content (Join-Path $data 'settings.json')

# Hard links: same file name and size as the original, which is what ClipGoblin matches YouTube uploads by.
$videos = [Environment]::GetFolderPath('MyVideos')
foreach ($game in $Games) {
    $source = Get-ChildItem (Join-Path $videos $game) -File -Filter *.mp4 |
        Where-Object { $_.Length -gt 10MB } | Sort-Object Length | Select-Object -First 1
    if (-not $source) { Write-Warning "No recording found for $game"; continue }
    New-Item -ItemType Directory (Join-Path $library $game) -Force | Out-Null
    New-Item -ItemType HardLink -Path (Join-Path $library "$game\$($source.Name)") -Target $source.FullName | Out-Null
    Write-Host "Linked $game\$($source.Name)"
}

$env:CLIPGOBLIN_LOG = Join-Path $WorkFolder 'clipgoblin.log'
Start-Process $exe -ArgumentList @('--folder', "`"$library`"", '--data', "`"$data`"") -WindowStyle Maximized
Start-Process pwsh -WindowStyle Hidden -ArgumentList @(
    '-NoProfile', '-File', "`"$PSScriptRoot\caption-bar.ps1`"", '-CaptionFile', "`"$PSScriptRoot\captions.txt`"")
Write-Host "Started. Library: $library"
Write-Host "Log: $env:CLIPGOBLIN_LOG"
