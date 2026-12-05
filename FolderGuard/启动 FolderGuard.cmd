@echo off
setlocal
set "APP=%LOCALAPPDATA%\Programs\FolderGuard\FolderGuard.exe"
if exist "%APP%" (
    start "" "%APP%"
    exit /b 0
)
echo FolderGuard is not installed yet.
echo Please run "Install FolderGuard.cmd" first.
pause
