@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "fw=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "meta=%WINDIR%\System32\WinMetadata"
if not exist "%fw%\csc.exe" (
  echo The Windows x64 .NET Framework compiler is required.
  goto failed
)
set opts=/nologo /platform:x64 /optimize+ /warnaserror /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xaml.dll /win32icon:HardwareBar.ico
set opts=%opts% /r:"%fw%\System.Runtime.dll" /r:"%fw%\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"%fw%\System.Runtime.InteropServices.dll" /r:"%fw%\System.Threading.Tasks.dll" /r:"%fw%\System.Collections.dll"
set opts=%opts% /r:"%meta%\Windows.Foundation.winmd" /r:"%meta%\Windows.Media.winmd" /r:"%meta%\Windows.Storage.winmd" /r:"%fw%\WPF\WindowsBase.dll" /r:"%fw%\WPF\PresentationCore.dll"
set opts=%opts% /r:"%fw%\WPF\UIAutomationClient.dll" /r:"%fw%\WPF\UIAutomationTypes.dll" /resource:ColorStyles.txt,HardwareBar.ColorStyles.txt
set opts=%opts% /resource:Sounds\Glass.wav,HardwareBar.Glass.wav /resource:Sounds\Wood.wav,HardwareBar.Wood.wav /resource:Sounds\Open.wav,HardwareBar.Open.wav /resource:Sounds\Back.wav,HardwareBar.Back.wav /resource:Sounds\Pin.wav,HardwareBar.Pin.wav
if /i "%~1"=="test" goto test
set "target=%CD%\HardwareBar.exe"
if /i "%~1"=="suite" set "target=%~dp0..\Windual.exe"
"%fw%\csc.exe" %opts% /target:winexe /out:"%target%" *.cs || goto failed
"%fw%\csc.exe" /nologo /platform:x64 /optimize+ /warnaserror /codepage:65001 /r:System.Windows.Forms.dll /win32icon:HardwareBar.ico /target:winexe /out:"%~dp0..\WindualRecovery.exe" WindowsTaskbar.cs Recovery\Main.cs || goto failed
echo Built "%target%" and WindualRecovery.exe
goto done
:test
set "out=%TEMP%\Windual\HardwareBar-Checks"
if not exist "%out%" mkdir "%out%" || goto failed
"%fw%\csc.exe" %opts% /target:exe /main:Check /out:"%out%\Check.exe" *.cs Tests\*.cs || goto failed
"%out%\Check.exe" "%out%" --render-only || goto failed
:done
popd
exit /b 0
:failed
popd
exit /b 1
