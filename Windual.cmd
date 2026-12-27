@echo off
setlocal
if not exist "%~dp0HardwareBar\HardwareBar.exe" goto build
if not exist "%~dp0Luma\Luma.exe" goto build
if not exist "%~dp0Capture\WindualCapture.exe" goto build
:launch
start "" /d "%~dp0HardwareBar" "%~dp0HardwareBar\HardwareBar.exe" --windual
exit /b %errorlevel%
:build
call "%~dp0Build.cmd" || exit /b 1
goto launch
