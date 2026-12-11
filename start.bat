@echo off
setlocal
pushd "%~dp0" || exit /b 1
if exist "native\KeyHook.exe" goto start

powershell -ExecutionPolicy Bypass -File "native\build.ps1"
if errorlevel 1 goto build_failed
if not exist "native\KeyHook.exe" goto build_failed

:start
call npx.cmd electron .
set "keypulseExitCode=%errorlevel%"
popd
exit /b %keypulseExitCode%

:build_failed
popd
exit /b 1
