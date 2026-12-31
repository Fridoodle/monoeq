# Builds the release: the program folder and the setup program in dist\. Run engine\build.ps1 first. Installs nothing.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$sdk = "$env:LOCALAPPDATA\MonoClipBuild\dotnet\dotnet.exe"
if (-not (Test-Path $sdk)) { $sdk = (Get-Command dotnet).Source }
if (-not (Test-Path engine\build\monoeq-engine.dll)) { throw 'Build the engine first with engine\build.ps1.' }
& $sdk run --project tests/Monoeq.Tests
if ($LASTEXITCODE) { throw 'Tests failed.' }

$out = "$PSScriptRoot\dist\monoeq"
if (Test-Path dist) { Remove-Item dist -Recurse -Force }
& $sdk publish src/Monoeq -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -p:DebugType=none -o $out
if ($LASTEXITCODE) { throw 'Publish failed.' }
Copy-Item engine\build\monoeq-engine.dll, engine\install.ps1 $out

# Licences: our own notice, then the text of everything that is linked in or shipped.
$notices = [System.Text.StringBuilder]::new()
function Add-Licence([string]$name, [string[]]$files) {
	if (-not $files) { throw "No licence file for $name." }
	[void]$notices.AppendLine("`r`n$('=' * 80)`r`n$name`r`n$('=' * 80)")
	foreach ($file in $files) { [void]$notices.AppendLine([IO.File]::ReadAllText((Resolve-Path $file))) }
}
[void]$notices.AppendLine([IO.File]::ReadAllText("$PSScriptRoot\installer\notice.txt"))
Add-Licence 'GNU General Public License, version 3' installer\GPL-3.0.txt
Add-Licence 'GNU General Public License, version 2 (Equalizer APO, FFTW)' engine\License.txt
Add-Licence 'FFTW' engine\build\_deps\fftw-src\COPYRIGHT
Add-Licence 'RNNoise' bench\third_party\rnnoise-xiph\COPYING
Add-Licence 'DeepFilterNet' bench\third_party\deepfilternet\LICENSE, bench\third_party\deepfilternet\LICENSE-MIT
$dotnet = Split-Path $sdk
Add-Licence '.NET' "$dotnet\LICENSE.txt", "$dotnet\ThirdPartyNotices.txt"
Push-Location engine\dsp
try {
	$packages = (cargo metadata --locked --format-version 1 --filter-platform x86_64-pc-windows-msvc | ConvertFrom-Json).packages
	$linked = cargo tree --locked -e normal --target x86_64-pc-windows-msvc --prefix none -f '{p}' | ForEach-Object { ($_ -split ' ')[0..1] -join ' ' } | Sort-Object -Unique
	if ($LASTEXITCODE) { throw 'Cannot list the Rust packages.' }
} finally { Pop-Location }
foreach ($p in $packages | Where-Object { $_.source -and $linked -contains "$($_.name) v$($_.version)" } | Sort-Object name) {
	$files = Get-ChildItem (Split-Path $p.manifest_path) -File | Where-Object Name -match '^(licen[cs]e|copying|notice)' | ForEach-Object FullName
	$title = "$($p.name) $($p.version) ($($p.license))"
	# Some packages only name their licence. Its text is then printed with other packages.
	if ($files) { Add-Licence $title $files } else { [void]$notices.AppendLine("`r`n$title, by $($p.authors -join ', '), $($p.repository). Ships without a licence text."); "No licence text: $title" }
}
[IO.File]::WriteAllText("$out\LICENSE.txt", $notices)

$version = ([xml](Get-Content src\Monoeq\Monoeq.csproj)).Project.PropertyGroup.Version
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is required for the setup program.' }
& $iscc /Q "/DVersion=$version" installer\monoeq.iss
if ($LASTEXITCODE) { throw 'The setup program failed.' }
"Setup: dist\monoeq-$version-setup.exe ($([Math]::Round((Get-Item "dist\monoeq-$version-setup.exe").Length / 1MB)) MB), installed $([Math]::Round((Get-ChildItem $out -Recurse | Measure-Object Length -Sum).Sum / 1MB)) MB"
