<#
.SYNOPSIS
    Registers the Homebase tray app to auto-start on user login.
.DESCRIPTION
    Adds a HKCU Run registry entry for the current user.
    Run without elevation (current user scope).
.PARAMETER InstallDir
    Install root that holds the Tray folder. Default: this script's own folder when the Tray is there, else where
    the Homebase service runs from, else C:\Program Files\Homebase.
.NOTES
    Run this script after install-service.ps1 to enable Tray auto-start.
#>

param(
    [string]$InstallDir = ""
)

if (-not $InstallDir) {
    $InstallDir = "C:\Program Files\Homebase"
    $svc = Get-CimInstance Win32_Service -Filter "Name='Homebase.Agent'" -ErrorAction SilentlyContinue
    if (Test-Path (Join-Path $PSScriptRoot "Tray\Homebase.Tray.exe")) { $InstallDir = $PSScriptRoot }
    elseif ($svc -and $svc.PathName -match '^"?(?<root>.+)\\Agent\\Homebase\.Agent\.exe') { $InstallDir = $Matches['root'] }
}
$TrayExe = Join-Path $InstallDir "Tray\Homebase.Tray.exe"

if (-not (Test-Path $TrayExe)) {
    Write-Error "Tray executable not found: $TrayExe`nInstall Tray first using install.ps1"
    exit 1
}

$current = (Get-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "Homebase.Tray" -ErrorAction SilentlyContinue)."Homebase.Tray"

if ($current) {
    if ($current -eq "`"$TrayExe`"") {
        Write-Host "Tray auto-start already registered." -ForegroundColor Green
    } else {
        Write-Host "Updating Tray path: $current -> $TrayExe"
        New-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "Homebase.Tray" -Value "`"$TrayExe`"" -PropertyType String -Force | Out-Null
    }
} else {
    New-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "Homebase.Tray" -Value "`"$TrayExe`"" -PropertyType String -Force | Out-Null
    Write-Host "Tray auto-start registered for current user." -ForegroundColor Green
}

Write-Host "`nTray will start automatically on next login."
Write-Host "To start now: & `"$TrayExe`""
