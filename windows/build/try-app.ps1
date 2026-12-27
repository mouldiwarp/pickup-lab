<#
.SYNOPSIS
    Builds the Windows app and opens it with a separate test library, never the real one.

.DESCRIPTION
    Uses its own settings file and library in %LOCALAPPDATA%\PickupLabTest (or -Folder), through PICKUPLAB_CONFIG.
    The test library is kept between runs. Needs Windows and the .NET 10 SDK.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File windows/build/try-app.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File windows/build/try-app.ps1 -Section reports
#>
[CmdletBinding()]
param(
    [string]$Folder = (Join-Path $env:LOCALAPPDATA 'PickupLabTest'),
    [string]$Section
)

$ErrorActionPreference = 'Stop'
$windowsDir = Split-Path -Parent $PSScriptRoot
$project = Join-Path $windowsDir 'src/PickupLab.App/PickupLab.App.csproj'

# The settings file has to name the test library before the first launch: without dataRoot the app uses the real one.
New-Item -ItemType Directory -Force $Folder | Out-Null
$config = Join-Path $Folder 'config.json'
$library = Join-Path $Folder 'library'
if (-not (Test-Path $config)) {
    $json = @{ dataRoot = $library.Replace('\', '/') } | ConvertTo-Json
    [IO.File]::WriteAllText($config, $json)
}
$root = (Get-Content $config -Raw -Encoding UTF8 | ConvertFrom-Json).dataRoot
if (-not $root -or [IO.Path]::GetFullPath($root) -ne [IO.Path]::GetFullPath($library)) {
    throw "$config doesn't point at the test library ($library). Fix or delete that file, then try again."
}

dotnet build $project -c Debug
if ($LASTEXITCODE -ne 0) { throw 'The build failed. If a file is in use, close the earlier test copy of Pickup Lab.' }
$exe = dotnet msbuild $project -getProperty:TargetDir -p:Configuration=Debug
$exe = Join-Path "$exe".Trim() 'PickupLab.exe'
if (-not (Test-Path $exe)) { throw "Can't find the built app at $exe" }

$env:PICKUPLAB_CONFIG = $config
if ($Section) { $env:PICKUPLAB_SECTION = $Section }
try { $p = Start-Process $exe -PassThru }
finally { Remove-Item Env:PICKUPLAB_CONFIG, Env:PICKUPLAB_SECTION -ErrorAction SilentlyContinue }
Write-Host "Pickup Lab is open (process $($p.Id)) with the test library in $library"
