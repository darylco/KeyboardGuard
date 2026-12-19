param(
    [switch]$NoManifest,   # test build: no admin elevation (for diagnostics only)
    [string]$Out
)
# Build KeyboardGuard.exe with the .NET Framework 4.x compiler built into Windows (no SDK needed)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework 4.x) not found' }

$ico = Join-Path $root 'app.ico'
if (-not (Test-Path $ico)) { & (Join-Path $root 'tools\make-icon.ps1') -Path $ico }

if (-not $Out) {
    $dist = Join-Path $root 'dist'
    New-Item -ItemType Directory -Path $dist -Force | Out-Null
    $Out = Join-Path $dist 'KeyboardGuard.exe'
}

$src = @(Get-ChildItem -Path (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName })
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/codepage:65001',
    "/out:$Out", "/win32icon:$ico",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll', '/r:System.Management.dll'
)
if (-not $NoManifest) { $cscArgs += "/win32manifest:$(Join-Path $root 'app.manifest')" }

& $csc @cscArgs @src
if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)" }
Write-Output "Built: $Out"
