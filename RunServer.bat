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
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Tools\MultiplayerChecks\RunServerLargeWorld.ps1" -Config "%SERVER_CONFIG%" -ServerExe "%SERVER_EXE%" %HUNGER_ARG%
set "SERVER_RESULT=%errorlevel%"
if not "%SERVER_RESULT%"=="0" pause
exit /b %SERVER_RESULT%
