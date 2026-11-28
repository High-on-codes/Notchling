# WinNotch installer.
# Run in PowerShell:  irm https://raw.githubusercontent.com/High-on-codes/WinNotch/main/install.ps1 | iex
#
# Downloads the latest WinNotch.exe from GitHub Releases into %LOCALAPPDATA%\WinNotch,
# adds a Start Menu shortcut and starts it. No admin rights needed.
# Uninstall: Quit WinNotch from its tray icon, then delete %LOCALAPPDATA%\WinNotch and the
# "WinNotch" Start Menu shortcut (and untick "Open at Login" first if you turned it on).

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # makes Invoke-WebRequest much faster on Windows PowerShell 5.1
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$url = 'https://github.com/High-on-codes/WinNotch/releases/latest/download/WinNotch.exe'
$dir = Join-Path $env:LOCALAPPDATA 'WinNotch'
$exe = Join-Path $dir 'WinNotch.exe'

Write-Host ''
Write-Host '  WinNotch installer' -ForegroundColor Magenta
Write-Host ''

New-Item -ItemType Directory -Force -Path $dir | Out-Null

# Close a running copy so the file can be replaced (this is also how you update).
Get-Process -Name 'WinNotch' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

Write-Host '  Downloading the latest release (about 80 MB)...'
$tmp = "$exe.download"
Invoke-WebRequest -Uri $url -OutFile $tmp -UseBasicParsing
Move-Item -Force $tmp $exe

$programs = [Environment]::GetFolderPath('Programs')
$shortcut = Join-Path $programs 'WinNotch.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $dir
$link.Description = 'A living, music-reactive notch'
$link.Save()

Start-Process -FilePath $exe -WorkingDirectory $dir

Write-Host '  Installed to' $dir -ForegroundColor Green
Write-Host '  WinNotch is running: look at the top of your screen, and find it in the tray.'
Write-Host '  Tip: right-click the tray icon and choose "Open at Login" to start it with Windows.'
Write-Host ''
