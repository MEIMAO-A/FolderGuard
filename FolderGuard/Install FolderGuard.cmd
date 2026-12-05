@echo off
setlocal
set "ZIP=%~dp0dist\FolderGuard-win-x64.zip"
if not exist "%ZIP%" (
    echo Package not found: "%ZIP%"
    pause
    exit /b 1
)

tasklist /FI "IMAGENAME eq FolderGuard.exe" 2>nul | find /I "FolderGuard.exe" >nul
if not errorlevel 1 (
    echo FolderGuard is running. Please exit it from the tray first.
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath '%ZIP%' -DestinationPath $env:LOCALAPPDATA\Programs -Force"
if errorlevel 1 (
    echo Install failed.
    pause
    exit /b 1
)

start "" "%LOCALAPPDATA%\Programs\FolderGuard\FolderGuard.exe"
