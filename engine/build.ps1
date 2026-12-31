# Builds the engine and runs its offline checks. Installs and registers nothing.
$ErrorActionPreference = 'Stop'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Visual Studio 2022 Build Tools with C++ are required.' }
& "$vs\Common7\Tools\Launch-VsDevShell.ps1" -Arch amd64 -HostArch amd64 -SkipAutomaticLocation | Out-Null
# The microphone chain. Remapped paths keep the build PC's folder names out of the DLL.
& "$PSScriptRoot\fetch.ps1"
$repo = Split-Path $PSScriptRoot
$cargoHome = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { "$env:USERPROFILE\.cargo" }
$env:CARGO_ENCODED_RUSTFLAGS = @('-Ctarget-feature=+crt-static', "--remap-path-prefix=$cargoHome=cargo", "--remap-path-prefix=$repo=monoeq") -join [char]0x1f
$env:CARGO_BUILD_JOBS = [Math]::Max(1, [int]([Environment]::ProcessorCount / 2))
Push-Location "$PSScriptRoot\dsp"
try {
	cargo build --release --locked
	if ($LASTEXITCODE) { exit $LASTEXITCODE }
	cargo test --release --locked
	if ($LASTEXITCODE) { exit $LASTEXITCODE }
} finally { Pop-Location }
$tools = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake"
$cmake = "$tools\CMake\bin\cmake.exe"
$build = "$PSScriptRoot\build"
# Ninja, because MSBuild compiles the many FFTW files one at a time. Half the cores keep the PC usable.
$jobs = [Math]::Max(1, [int]([Environment]::ProcessorCount / 2))
& $cmake -S $PSScriptRoot -B $build -G Ninja "-DCMAKE_MAKE_PROGRAM=$tools\Ninja\ninja.exe" -DCMAKE_BUILD_TYPE=Release -DCMAKE_C_COMPILER=cl -DCMAKE_CXX_COMPILER=cl
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $cmake --build $build --target Benchmark --parallel $jobs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& "$build\Benchmark.exe"
exit $LASTEXITCODE
