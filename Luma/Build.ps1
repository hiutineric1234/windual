param(
    [switch]$Test,
    [switch]$Offline,
    [switch]$BuildOnly,
    [string]$ToolchainRoot
)

$ErrorActionPreference='Stop'
$keys=@('PATH','CARGO_HOME','CARGO_TARGET_DIR','CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER','CC_x86_64_pc_windows_gnu','CARGO_BUILD_JOBS')
$previous=@{}
foreach ($key in $keys) { $previous[$key]=[Environment]::GetEnvironmentVariable($key,'Process') }
Push-Location -LiteralPath $PSScriptRoot
try {
    # A normal Rust installation is sufficient. A portable GNU toolchain can
    # also be supplied. Its compiler and downloaded packages stay read-only.
    if (!$ToolchainRoot -and !(Get-Command cargo.exe -ErrorAction SilentlyContinue)) {
        $localTools=Join-Path $PSScriptRoot '..\.windual-toolchain'
        $roots=@($env:WINDUAL_TOOLCHAIN,'.\.tools')
        if(Test-Path -LiteralPath $localTools){$roots+=(Get-Content -LiteralPath $localTools -First 1)}
        foreach ($root in $roots) {
            if (!$root) {continue}
            if (Test-Path -LiteralPath (Join-Path $root 'rust\bin\cargo.exe')) {
                $ToolchainRoot=$root
                break
            }
        }
    }
    if ($ToolchainRoot) {
        $tools=(Resolve-Path -LiteralPath $ToolchainRoot).Path
        $linker=Join-Path $tools 'llvm\bin\x86_64-w64-mingw32-gcc.exe'
        if (!(Test-Path -LiteralPath $linker)) { throw 'Portable toolchain needs LLVM-MinGW in llvm\bin.' }
        $env:PATH="$tools\rust\bin;$tools\llvm\bin;$tools\rust\lib\rustlib\x86_64-pc-windows-gnu\bin\self-contained;$env:PATH"
        $env:CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=$linker
        $env:CC_x86_64_pc_windows_gnu='x86_64-w64-mingw32-clang'
        if (!$env:CARGO_HOME -or $env:CARGO_HOME -eq "$tools\cargo") {
            $env:CARGO_HOME=Join-Path $env:LOCALAPPDATA 'LumaBuild\cargo'
        }
        if ($Offline) {
            foreach ($part in @('cache','index')) {
                $source=Join-Path $tools "cargo\registry\$part"
                $destination=Join-Path $env:CARGO_HOME "registry\$part"
                if ((Test-Path -LiteralPath $source) -and !(Test-Path -LiteralPath $destination)) {
                    [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
                    Copy-Item -LiteralPath $source -Destination $destination -Recurse
                }
            }
        }
    }
    if (!(Get-Command cargo.exe -ErrorAction SilentlyContinue)) {
        throw 'Install Rust and the Windows SDK, or supply -ToolchainRoot with a portable Rust GNU and LLVM-MinGW distribution.'
    }
    if (!$env:CARGO_BUILD_JOBS) { $env:CARGO_BUILD_JOBS='4' }
    if (!$env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR=Join-Path $PSScriptRoot 'target' }
    $flags=@('--locked')
    if ($Offline) { $flags+='--offline' }
    if ($Test) {
        & cargo.exe test @flags
        if ($LASTEXITCODE) { throw 'Launcher tests failed.' }
        return
    }
    & cargo.exe build --release @flags
    if ($LASTEXITCODE) { throw 'Release compilation failed.' }
    $built=Join-Path $env:CARGO_TARGET_DIR 'release\luma.exe'
    $dest=Join-Path $PSScriptRoot 'Luma.exe'
    if ($BuildOnly) { Write-Output $built; return }
    if (Get-Process -Name 'Luma' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $dest }) {
        Write-Output "Build completed at $built. Close Luma and run the build again to replace the running copy."
        return
    }
    Copy-Item -LiteralPath (Join-Path $env:CARGO_TARGET_DIR 'release\windual_glass.dll') -Destination $PSScriptRoot -Force
    Copy-Item -LiteralPath $built -Destination $dest -Force
    Write-Output $dest
}
finally {
    foreach($key in $keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
    Pop-Location
}
