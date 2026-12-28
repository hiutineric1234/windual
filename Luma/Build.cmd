@echo off
setlocal
set "here=%~dp0"
pushd "%here%" || exit /b 1
rem A normal Rust install works. Fall back to the local portable toolchain.
where cargo.exe >nul 2>nul && goto ready
set "tools=%here%.tools"
if defined WINDUAL_TOOLCHAIN set "tools=%WINDUAL_TOOLCHAIN%"
if not defined WINDUAL_TOOLCHAIN if exist "%here%..\.windual-toolchain" set /p "tools="<"%here%..\.windual-toolchain"
if not exist "%tools%\rust\bin\cargo.exe" (
  echo Install Rust and the Windows SDK to build Luma.
  goto failed
)
set "PATH=%tools%\rust\bin;%tools%\llvm\bin;%tools%\rust\lib\rustlib\x86_64-pc-windows-gnu\bin\self-contained;%PATH%"
set "CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=%tools%\llvm\bin\x86_64-w64-mingw32-gcc.exe"
set "CC_x86_64_pc_windows_gnu=x86_64-w64-mingw32-clang"
if not defined CARGO_HOME set "CARGO_HOME=%LOCALAPPDATA%\LumaBuild\cargo"
if not exist "%CARGO_HOME%\registry\cache" if exist "%tools%\cargo\registry\cache" (
  xcopy "%tools%\cargo\registry\cache" "%CARGO_HOME%\registry\cache\" /E /I /Q /Y >nul
  xcopy "%tools%\cargo\registry\index" "%CARGO_HOME%\registry\index\" /E /I /Q /Y >nul
)
:ready
if not defined CARGO_BUILD_JOBS set "CARGO_BUILD_JOBS=4"
if not defined CARGO_TARGET_DIR set "CARGO_TARGET_DIR=%here%target"
if /i "%~1"=="test" (
  cargo.exe test --locked --manifest-path "%here%..\Optics\Cargo.toml" || goto failed
  cargo.exe test --locked || goto failed
  goto done
)
cargo.exe build --release --locked || goto failed
echo Built "%CARGO_TARGET_DIR%\release\luma.exe"
if /i "%~1"=="build-only" goto done
copy /y "%CARGO_TARGET_DIR%\release\windual_glass.dll" "%here%windual_glass.dll" >nul || goto failed
copy /y "%CARGO_TARGET_DIR%\release\luma.exe" "%here%Luma.exe" >nul
if errorlevel 1 (
  echo Close Luma before replacing the running copy. The release build remains in the target directory.
  goto failed
)
:done
popd
exit /b 0
:failed
popd
exit /b 1
