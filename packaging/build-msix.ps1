<#
  Builds the Microsoft Store package (MSIX) for Notchling.

    pwsh packaging/build-msix.ps1 -Version 1.0.1

  Output: artifacts/Notchling_<version>_x64.msix (unsigned; the Store signs it on upload).
  The package identity comes from packaging/store-identity.json (copy it from Partner Center).
  Needs the Windows 10/11 SDK (makeappx.exe, makepri.exe), which GitHub's windows-latest runners have.
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$OutDir = "artifacts"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

# Store versions are a.b.c.0: the last part must be 0.
$parts = $Version.Split('.')
while ($parts.Count -lt 3) { $parts += '0' }
$msixVersion = "$($parts[0]).$($parts[1]).$($parts[2]).0"

$id = Get-Content packaging/store-identity.json -Raw | ConvertFrom-Json
if ($id.name -like '*PLACEHOLDER*') {
    Write-Warning "packaging/store-identity.json still has placeholders: fine for testing, but the Store will reject this package."
}

$work = Join-Path $repo "obj/msix"
$root = Join-Path $work "root"
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $root, $OutDir | Out-Null

Write-Host "Publishing Notchling $Version (self-contained, x64)..."
dotnet publish src/Notchling/Notchling.csproj -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=false -p:Version=$Version -o $root
if ($LASTEXITCODE) { throw "dotnet publish failed" }

Copy-Item -Recurse packaging/Assets (Join-Path $root "Assets")

$manifest = (Get-Content packaging/AppxManifest.template.xml -Raw).
    Replace('{{NAME}}', $id.name).
    Replace('{{PUBLISHER}}', [Security.SecurityElement]::Escape($id.publisher)).
    Replace('{{PUBLISHER_DISPLAY}}', [Security.SecurityElement]::Escape($id.publisherDisplayName)).
    Replace('{{VERSION}}', $msixVersion)
$manifestPath = Join-Path $root "AppxManifest.xml"
Set-Content -Path $manifestPath -Value $manifest -Encoding UTF8

# Windows SDK tools (newest installed version).
$kits = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
$bin = Get-ChildItem $kits -Directory | Where-Object { $_.Name -match '^10\.' } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object { Join-Path $_.FullName 'x64' } |
    Where-Object { Test-Path (Join-Path $_ 'makeappx.exe') } | Select-Object -First 1
if (-not $bin) { throw "makeappx.exe not found. Install the Windows 10/11 SDK." }
$makeappx = Join-Path $bin 'makeappx.exe'
$makepri = Join-Path $bin 'makepri.exe'

# resources.pri lets Windows pick the right logo size for each scale/taskbar size.
# Index only the Assets folder so the .pri stays small.
$priSrc = Join-Path $work "pri"
New-Item -ItemType Directory -Force $priSrc | Out-Null
Copy-Item -Recurse packaging/Assets (Join-Path $priSrc "Assets")
Copy-Item $manifestPath $priSrc
$priConfig = Join-Path $work "priconfig.xml"
& $makepri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o | Out-Null
& $makepri new /pr $priSrc /cf $priConfig /mn (Join-Path $priSrc "AppxManifest.xml") /of (Join-Path $root "resources.pri") /o
if ($LASTEXITCODE) { Write-Warning "makepri failed; packaging without resources.pri (logos use their default size)." }

$msix = Join-Path (Resolve-Path $OutDir).Path "Notchling_$($msixVersion)_x64.msix"
& $makeappx pack /d $root /p $msix /o
if ($LASTEXITCODE) { throw "makeappx pack failed" }

Write-Host "Built $msix" -ForegroundColor Green
if ($env:GITHUB_OUTPUT) { "msix=$msix" | Out-File -Append $env:GITHUB_OUTPUT -Encoding utf8 }
