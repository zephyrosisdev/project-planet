@echo off
setlocal
set "SERVER_LAUNCHER=%~dp0Builds\WindowsServer\RunServer.bat"
if not exist "%SERVER_LAUNCHER%" (
  echo Server launcher missing. Run BuildServer.bat first.
  pause
  exit /b 1
)
call "%SERVER_LAUNCHER%" %*
exit /b %errorlevel%
