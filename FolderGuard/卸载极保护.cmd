@echo off
setlocal
tasklist /FI "IMAGENAME eq FolderGuard.exe" 2>nul | find /I "FolderGuard.exe" >nul
if not errorlevel 1 (
    echo Please exit FolderGuard first (tray icon -^> Exit), then run this again.
    pause
    exit /b 1
)

echo Updating program files...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath '%~dp0dist\FolderGuard-win-x64.zip' -DestinationPath $env:LOCALAPPDATA\Programs -Force"
if errorlevel 1 (
    echo Failed to update program files.
    pause
    exit /b 1
)

echo Removing extreme protection (requires administrator approval)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath \"$env:LOCALAPPDATA\Programs\FolderGuard\FolderGuard.exe\" -ArgumentList '--uninstall-protection' -Verb RunAs -Wait"
pause
