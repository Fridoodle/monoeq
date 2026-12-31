# Fetches the pinned sources of the noise models into bench\third_party. Used by build.ps1 and bench\run.sh.
$ErrorActionPreference = 'Stop'
$target = "$PSScriptRoot\..\bench\third_party"
function Get-Source([string]$name, [string]$url, [string]$commit) {
	if (-not (Test-Path "$target\$name")) { git clone -q $url "$target\$name"; if ($LASTEXITCODE) { throw "Cannot fetch $name." } }
	git -C "$target\$name" checkout -q $commit
	if ($LASTEXITCODE) { throw "Cannot check out $name." }
}
Get-Source deepfilternet https://github.com/Rikorose/DeepFilterNet 7b14b895fe7fc42cab72b4a4c1e49c982bd6404b
Get-Source rnnoise-xiph https://github.com/xiph/rnnoise 70f1d256acd4b34a572f999a05c87bf00b67730d
$rnnoise = "$target\rnnoise-xiph"
if (-not (Test-Path "$rnnoise\src\rnnoise_data_little.c")) {
	$hash = (Get-Content "$rnnoise\model_version" -Raw).Trim()
	$file = "$rnnoise\weights.tar.gz"
	curl.exe -fsSo $file "https://media.xiph.org/rnnoise/models/rnnoise_data-$hash.tar.gz"
	if ($LASTEXITCODE) { throw 'Cannot fetch the RNNoise weights.' }
	if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $hash) { throw 'The RNNoise weights do not match their hash.' }
	& "$env:SystemRoot\System32\tar.exe" -xmf $file -C $rnnoise src
	if ($LASTEXITCODE) { throw 'Cannot unpack the RNNoise weights.' }
	Remove-Item $file
}
