@echo off
setlocal
if not exist "%~dp0Windual.exe" goto build
if not exist "%~dp0WindualRecovery.exe" goto build
if not exist "%~dp0Luma\Luma.exe" goto build
if not exist "%~dp0Luma\windual_glass.dll" goto build
if not exist "%~dp0Capture\WindualCapture.exe" goto build
:launch
start "" /d "%~dp0" "%~dp0Windual.exe"
exit /b %errorlevel%
:build
call "%~dp0Build.cmd" || exit /b 1
goto launch
