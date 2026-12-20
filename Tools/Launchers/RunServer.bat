@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0RunServer.ps1" -DisableHunger -DisableThirst -EnableTestClock %*
set "SERVER_RESULT=%errorlevel%"
if not "%SERVER_RESULT%"=="0" pause
exit /b %SERVER_RESULT%
