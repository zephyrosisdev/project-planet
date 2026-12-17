@echo off
setlocal
call "%~dp0BuildClient.bat"
set "CLIENT_RESULT=%errorlevel%"
if not "%CLIENT_RESULT%"=="0" exit /b %CLIENT_RESULT%

call "%~dp0BuildServer.bat"
exit /b %errorlevel%
