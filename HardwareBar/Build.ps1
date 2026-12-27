param([switch]$Test)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fw=Split-Path $compiler
    $metadata=Join-Path $env:WINDIR 'System32\WinMetadata'
    $mediaRefs=@("/r:$fw\System.Runtime.dll","/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$fw\System.Runtime.InteropServices.dll","/r:$fw\System.Threading.Tasks.dll","/r:$fw\System.Collections.dll","/r:$metadata\Windows.Foundation.winmd","/r:$metadata\Windows.Media.winmd","/r:$metadata\Windows.Storage.winmd","/r:$fw\WPF\WindowsBase.dll","/r:$fw\WPF\PresentationCore.dll")
    $mediaRefs+=@("/r:$fw\WPF\UIAutomationClient.dll","/r:$fw\WPF\UIAutomationTypes.dll")
    $extras=@('/resource:ColorStyles.txt,HardwareBar.ColorStyles.txt','/resource:Sounds\Glass.wav,HardwareBar.Glass.wav','/resource:Sounds\Wood.wav,HardwareBar.Wood.wav','/resource:Sounds\Open.wav,HardwareBar.Open.wav','/resource:Sounds\Back.wav,HardwareBar.Back.wav','/resource:Sounds\Pin.wav,HardwareBar.Pin.wav')
    $common=@('/nologo','/platform:x64','/optimize+','/warnaserror','/codepage:65001','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Xaml.dll','/win32icon:HardwareBar.ico')+$mediaRefs+$extras
    if ($Test) {
        $folder = Join-Path $env:TEMP 'Windual\HardwareBar-Checks'
        [void][IO.Directory]::CreateDirectory($folder)
        & $compiler @common /target:exe /main:Check "/out:$folder\Check.exe" *.cs Tests\*.cs
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
        & "$folder\Check.exe" $folder
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    } else {
        & $compiler @common /target:winexe /out:HardwareBar.exe *.cs
        if ($LASTEXITCODE -ne 0) { throw 'Build failed. Exit Hardware Bar before rebuilding.' }
        & $compiler /nologo /platform:x64 /optimize+ /warnaserror /codepage:65001 /r:System.Windows.Forms.dll /win32icon:HardwareBar.ico /target:winexe /out:..\WindualRecovery.exe WindowsTaskbar.cs Recovery\Main.cs
        if ($LASTEXITCODE -ne 0) { throw 'Recovery helper build failed.' }
    }
} finally { Pop-Location }
