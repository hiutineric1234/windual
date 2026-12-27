@echo off
setlocal
title Luma - Local device usage
echo CPU percentage, available memory in MB, disk read and write bytes per second.
echo Press Ctrl+C to stop.
echo.
set "samples="
if /i "%~1"=="--once" set "samples=-sc 1"
"%SystemRoot%\System32\typeperf.exe" "\Processor(_Total)\%% Processor Time" "\Memory\Available MBytes" "\PhysicalDisk(_Total)\Disk Read Bytes/sec" "\PhysicalDisk(_Total)\Disk Write Bytes/sec" -si 2 %samples%
if errorlevel 1 (
    echo.
    echo Some counters are unavailable. Try the Device view in Luma.
    if not defined samples pause
    exit /b 1
)
endlocal
