@echo off
setlocal
pushd "%~dp0" || exit /b 1
if /i "%~1"=="test" goto test
call "%~dp0Luma\Build.cmd" || goto failed
call "%~dp0HardwareBar\Build.cmd" || goto failed
call "%~dp0Capture\Build.cmd" || goto failed
echo Windual is ready. Windual.cmd starts the desktop and toolbar. Capture opens on demand.
goto done
:test
call "%~dp0Luma\Build.cmd" test || goto failed
call "%~dp0HardwareBar\Build.cmd" test || goto failed
call "%~dp0Capture\Build.cmd" test || goto failed
:done
popd
exit /b 0
:failed
popd
exit /b 1
