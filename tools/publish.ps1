<#
.SYNOPSIS
    Native-AOT publish of ClipGoblin into publish/<rid>/ (native deps included, no .pdb files).
#>
[CmdletBinding()]
param(
    [string]$Runtime = 'win-x64',
    [string]$Configuration = 'Release',
    # Overrides <Version> from Directory.Build.props, e.g. from a release tag.
    [string]$Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if ($IsWindows -or $env:OS -eq 'Windows_NT') {
    & (Join-Path $PSScriptRoot 'fetch-deps.ps1')

    # The ILCompiler's MSVC lookup calls vswhere.exe via PATH, which a normal VS install doesn't set.
    $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if ((Test-Path "$installer\vswhere.exe") -and -not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
        $env:PATH = "$installer;$env:PATH"
    }
}

$out = Join-Path $root "publish/$Runtime"
# Typed as an array: an if-expression unrolls a one-element array into a plain string, and
# splatting a string passes it to dotnet one character at a time.
[string[]]$versionArgument = if ($Version) { "-p:Version=$Version" } else { @() }
dotnet publish (Join-Path $root 'src/ClipGoblin.App') -c $Configuration -r $Runtime -o $out -p:DebugType=none -nologo @versionArgument
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
Get-ChildItem $out -Filter *.pdb | Remove-Item

Write-Host "Published to $out"
