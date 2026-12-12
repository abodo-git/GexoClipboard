# GexoClipboard uninstall: removes the program from its folder, and asks about the store.
# Run it from the folder the app was unzipped into. Nothing is deleted before you answer.
param(
    [string]$StoreRoot = (Join-Path $env:LOCALAPPDATA "GexoClipboard"),
    [switch]$KeepStore
)

$ErrorActionPreference = "Stop"
Write-Host "GexoClipboard uninstall"
Write-Host "Store folder: $StoreRoot"

# Stop the running app first, otherwise the executable is locked and the store is in use.
$running = Get-Process -Name "GexoClipboard" -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Stopping the running app..."
    $running | Stop-Process -Force
    Start-Sleep -Seconds 1
}

$storeExists = Test-Path $StoreRoot
if ($storeExists -and -not $KeepStore) {
    $bytes = (Get-ChildItem -Path $StoreRoot -Recurse -File -ErrorAction SilentlyContinue |
              Measure-Object -Property Length -Sum).Sum
    $mb = [math]::Round(($bytes / 1MB), 1)
    Write-Host "The store holds $mb MB of history, including images."
    $answer = Read-Host "Delete the store as well? Type YES to delete it, anything else to keep it"
    if ($answer -eq "YES") {
        Remove-Item -Path $StoreRoot -Recurse -Force
        Write-Host "Store deleted."
    }
    else {
        Write-Host "Store kept at $StoreRoot. Delete that folder yourself whenever you want it gone."
    }
}

# Remove the program files, but not this script's own folder if the store lives inside it.
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $here "GexoClipboard.exe"
if (Test-Path $exe) {
    Remove-Item -Path $exe -Force
    Write-Host "Removed GexoClipboard.exe."
}

Write-Host "Done. If you had it starting with Windows, remove that shortcut from"
Write-Host "  $env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup"
