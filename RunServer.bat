@echo off
setlocal
set "SERVER_EXE=%~dp0Builds\WindowsServer\SyntheticFrontServer.exe"
set "SERVER_CONFIG=%~1"
set "HUNGER_ARG="
if /I "%~2"=="-EnableHunger" set "HUNGER_ARG=-EnableHunger"
if /I "%~1"=="-EnableHunger" (
  set "HUNGER_ARG=-EnableHunger"
  set "SERVER_CONFIG="
)
if not defined SERVER_CONFIG set "SERVER_CONFIG=%~dp0Builds\WindowsServer\server.json"
if not exist "%SERVER_EXE%" (
  echo Server build missing. Run BuildServer.bat first.
  exit /b 2
)
if not exist "%SERVER_CONFIG%" (
  echo Server config missing: %SERVER_CONFIG%
  exit /b 2
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Tools\MultiplayerChecks\RunServerLargeWorld.ps1" -Config "%SERVER_CONFIG%" -ServerExe "%SERVER_EXE%" %HUNGER_ARG%
exit /b %errorlevel%
