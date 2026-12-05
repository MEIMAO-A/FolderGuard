@echo off
setlocal
tasklist /FI "IMAGENAME eq FolderGuard.exe" 2>nul | find /I "FolderGuard.exe" >nul
if not errorlevel 1 (
    echo Please exit FolderGuard first (tray icon -^> Exit), then run this again.
    pause
    exit /b 1
)

set "ZIP=%LOCALAPPDATA%\FolderGuard\updates\FolderGuard-win-x64.zip"
if not exist "%ZIP%" (
    echo Update package not found. Use "About -^> Check for updates" to download it first.
    pause
    exit /b 1
)

echo Installing update...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath '%ZIP%' -DestinationPath $env:LOCALAPPDATA\Programs -Force"
if errorlevel 1 (
    echo Update failed.
    pause
    exit /b 1
)

start "" "%LOCALAPPDATA%\Programs\FolderGuard\FolderGuard.exe"
