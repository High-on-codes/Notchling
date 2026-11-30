# Notchling installer.
# Run in PowerShell:  irm https://raw.githubusercontent.com/High-on-codes/Notchling/main/install.ps1 | iex
#
# Downloads the latest Notchling.exe from GitHub Releases into %LOCALAPPDATA%\Notchling,
# adds a Start Menu shortcut and starts it. No admin rights needed.
# Uninstall: Quit Notchling from its tray icon, then delete %LOCALAPPDATA%\Notchling and the
# "Notchling" Start Menu shortcut (and untick "Open at Login" first if you turned it on).

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # makes Invoke-WebRequest much faster on Windows PowerShell 5.1
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$url = 'https://github.com/High-on-codes/Notchling/releases/latest/download/Notchling.exe'
$dir = Join-Path $env:LOCALAPPDATA 'Notchling'
$exe = Join-Path $dir 'Notchling.exe'

Write-Host ''
Write-Host '  Notchling installer' -ForegroundColor Magenta
Write-Host ''

New-Item -ItemType Directory -Force -Path $dir | Out-Null

# Close a running copy so the file can be replaced (this is also how you update).
Get-Process -Name 'Notchling', 'WinNotch' -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

# The app used to be called WinNotch: remove the old copy, its shortcut and its login entry.
$oldDir = Join-Path $env:LOCALAPPDATA 'WinNotch'
if (Test-Path $oldDir) { Remove-Item -Recurse -Force $oldDir -ErrorAction SilentlyContinue }
$oldLink = Join-Path ([Environment]::GetFolderPath('Programs')) 'WinNotch.lnk'
if (Test-Path $oldLink) { Remove-Item -Force $oldLink -ErrorAction SilentlyContinue }
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (Get-ItemProperty -Path $run -Name 'WinNotch' -ErrorAction SilentlyContinue) {
    Remove-ItemProperty -Path $run -Name 'WinNotch' -ErrorAction SilentlyContinue
    New-ItemProperty -Path $run -Name 'Notchling' -Value "`"$exe`"" -PropertyType String -Force | Out-Null
}

Write-Host '  Downloading the latest release (about 80 MB)...'
$tmp = "$exe.download"
Invoke-WebRequest -Uri $url -OutFile $tmp -UseBasicParsing
Move-Item -Force $tmp $exe

$programs = [Environment]::GetFolderPath('Programs')
$shortcut = Join-Path $programs 'Notchling.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $dir
$link.Description = 'A living, music-reactive notch'
$link.Save()

Start-Process -FilePath $exe -WorkingDirectory $dir

Write-Host '  Installed to' $dir -ForegroundColor Green
Write-Host '  Notchling is running: look at the top of your screen, and find it in the tray.'
Write-Host '  Tip: right-click the tray icon and choose "Open at Login" to start it with Windows.'
Write-Host ''
