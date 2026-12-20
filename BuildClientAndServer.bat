@echo off
setlocal
call "%~dp0BuildClient.bat"
set "CLIENT_RESULT=%errorlevel%"
if not "%CLIENT_RESULT%"=="0" exit /b %CLIENT_RESULT%

call "%~dp0BuildServer.bat"
set "SERVER_RESULT=%errorlevel%"
if not "%SERVER_RESULT%"=="0" exit /b %SERVER_RESULT%

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Tools\PackageSurvivalPlaytest.ps1" -ClientSource "%~dp0Builds\WindowsClient" -ServerSource "%~dp0Builds\WindowsServer"
exit /b %errorlevel%
