@echo off
setlocal
set "script=%~dp0Pack-Release.ps1"
if not exist "%script%" set "script=%~dp0..\..\tools\Pack-Release.ps1"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%script%"
set "result=%errorlevel%"
if /i not "%~1"=="--no-pause" pause
exit /b %result%
