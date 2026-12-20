@echo off
setlocal
pushd "%~dp0" || exit /b 1
"%~dp0SyntheticFront.exe" %*
set "RESULT=%errorlevel%"
popd
exit /b %RESULT%
