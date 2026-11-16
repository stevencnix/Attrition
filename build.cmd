@echo off
rem Builds Attrition.dll (Windows). Double-click it, or run: build.cmd "C:\path\to\7 Days To Die"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
set ERR=%ERRORLEVEL%
rem Keep the window open when double-clicked from Explorer.
echo %CMDCMDLINE% | find /i "/c" >nul && pause
exit /b %ERR%
