<#
.SYNOPSIS
    Builds the Windows release zips of Pickup Lab.

.DESCRIPTION
    Publishes the WPF app as a self-contained, single-file PickupLab.exe (no .NET install needed) for
    x64 and Arm64 Windows, and zips each one:

        windows/publish/PickupLab-Windows-x64-<version>.zip
        windows/publish/PickupLab-Windows-arm64-<version>.zip

    and copies each to the same name without the version (PickupLab-Windows-x64.zip), which a full release
    also uploads so the website's releases/latest/download links keep working.

    The version comes from windows/Directory.Build.props unless -Version is given (the release workflow
    passes the tag, e.g. 0.2.0 for v0.2.0, or 0.3.2-preview.1 for a preview build's v0.3.2-preview.1).
    A preview label shows in the app's sidebar; Windows' file version keeps only x.y.z.
    Runs on Windows with the .NET 10 SDK; nothing is signed.

.EXAMPLE
    pwsh windows/build/build-windows.ps1
.EXAMPLE
    pwsh windows/build/build-windows.ps1 -Version 0.2.0 -SkipTests
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string[]]$Runtimes = @('win-x64', 'win-arm64'),
    [string]$Configuration = 'Release',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$windowsDir = Split-Path -Parent $PSScriptRoot
$project = Join-Path $windowsDir 'src/PickupLab.App/PickupLab.App.csproj'
$solution = Join-Path $windowsDir 'PickupLab.slnx'
$outRoot = Join-Path $windowsDir 'publish'

if (-not $Version) {
    [xml]$props = Get-Content (Join-Path $windowsDir 'Directory.Build.props')
    $Version = ($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
    if (-not $Version) { throw 'No <Version> in windows/Directory.Build.props; pass -Version.' }
}
$Version = $Version.TrimStart('v')
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$') { throw "Version '$Version' is not x.y.z or x.y.z-label." }
Write-Host "Pickup Lab for Windows $Version"

if (-not $SkipTests) {
    dotnet test $solution -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

New-Item -ItemType Directory -Force -Path $outRoot | Out-Null
foreach ($rid in $Runtimes) {
    $arch = $rid -replace '^win-', ''
    $dir = Join-Path $outRoot $rid
    $zip = Join-Path $outRoot "PickupLab-Windows-$arch-$Version.zip"
    $latest = Join-Path $outRoot "PickupLab-Windows-$arch.zip"
    if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    Get-ChildItem $outRoot -Filter "PickupLab-Windows-$arch*.zip" | Remove-Item -Force

    Write-Host "Publishing $rid"
    dotnet publish $project -c $Configuration -r $rid --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:Version=$Version `
        -o $dir
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $rid." }

    # The app itself, its Help folder (the bundled help pages) and any leftover native files the single-file
    # bundle couldn't take go in the zip.
    Get-ChildItem $dir -Filter '*.pdb' | Remove-Item -Force
    Compress-Archive -Path (Join-Path $dir '*') -DestinationPath $zip
    $size = '{0:N1} MB' -f ((Get-Item $zip).Length / 1MB)
    Copy-Item $zip $latest
    Write-Host "  $zip ($size), copied to $latest"
}
