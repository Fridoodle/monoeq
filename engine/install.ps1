# Attaches the built engine to one headset and one mic, or restores both. Needs admin rights, restarts Windows audio.
param(
	[Parameter(Mandatory, ParameterSetName = 'Install')][ValidatePattern('^\{[0-9a-fA-F-]{36}\}$')][string]$Headset,
	[Parameter(Mandatory, ParameterSetName = 'Install')][ValidatePattern('^\{[0-9a-fA-F-]{36}\}$')][string]$Mic,
	# Slot 6 should give the microphone one engine for all apps, slot 5 gives it one per app.
	[Parameter(ParameterSetName = 'Install')][ValidateSet(5, 6)][int]$MicSlot = 6,
	[Parameter(ParameterSetName = 'Install')][switch]$Trace,
	[Parameter(Mandatory, ParameterSetName = 'Restore')][switch]$Restore
)
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'

$appKey = 'SOFTWARE\monoeq'
$app = "HKLM:\$appKey"
$audio = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Audio'
$devices = 'SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio'
$files = "$env:ProgramFiles\monoeq"
$config = "$env:ProgramData\monoeq"
$preMix = '{CF98FB58-6959-422A-91F6-4FD09ED29C65}'
$postMix = '{559F8AF8-7DF3-4B6E-8D8B-5D51369582D7}'
$fx = 'FxProperties\{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}'
$modes = 'FxProperties\{d3993a3f-99c2-4402-b5ec-a92a0367664b}'
$defaultMode = '{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}'
$enhancementsOff = 'FxProperties\{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5'
# The effect pack chosen under "Audio enhancements" in Windows Settings, and the id of "Device Default Effects".
# With another pack, such as Voice Clarity on microphones, Windows never loads the engine.
$effectPack = 'Properties\{c876062a-a276-4ed6-b15b-3962e69007f8},2'
$deviceDefault = '{00D5B26C-4D0F-4A83-BB69-C2F12DC5FB10}'

function Open-Part([string]$device, [string]$part) {
	# Administrators may set values here but not create keys, so ask for no more than that.
	[Microsoft.Win32.Registry]::LocalMachine.OpenSubKey("$devices\$device\$part",
		[Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
		[System.Security.AccessControl.RegistryRights]'QueryValues, SetValue')
}

# Values are named 'part\name', for example 'Properties\{...},2'. Setting $null deletes the value.
function Get-Value([string]$device, [string]$value) {
	$part, $name = $value -split '\\', 2
	$key = Open-Part $device $part
	try { , $key.GetValue($name) } finally { $key.Close() }
}

function Set-Value([string]$device, [string]$value, $data, $kind = 'String') {
	$part, $name = $value -split '\\', 2
	$key = Open-Part $device $part
	try { if ($null -eq $data) { $key.DeleteValue($name, $false) } else { $key.SetValue($name, $data, $kind) } }
	finally { $key.Close() }
}

function Stop-Audio {
	$script:dependents = @((Get-Service AudioEndpointBuilder).DependentServices | Where-Object Status -eq Running)
	Stop-Service AudioEndpointBuilder -Force
	# The engine DLL stays locked and the old signature setting stays active until this process is gone.
	Get-Process audiodg -ErrorAction SilentlyContinue | Stop-Process -Force
	Start-Sleep 1
}

function Start-Audio {
	Start-Service AudioEndpointBuilder, Audiosrv
	$script:dependents | Start-Service -ErrorAction SilentlyContinue
}

function Restore-Device([string]$device) {
	$backup = Get-Item "$app\Backup\$device"
	if (-not (Test-Path "HKLM:\$devices\$device\FxProperties")) {
		Write-Warning "$device no longer exists, nothing to restore."
		return
	}
	# An interrupted install can leave a backup without this list. That device was not changed yet.
	if (-not $backup.GetValue('Touched')) { return }
	$attached = Get-Value $device $backup.GetValue('Slot')
	if ($attached -and $attached -notin $preMix, $postMix) {
		Write-Warning "$device now has another effect attached. Left as it is."
		return
	}
	foreach ($value in $backup.GetValue('Touched')) {
		if ($backup.GetValueNames() -contains "old $value") {
			Set-Value $device $value $backup.GetValue("old $value") $backup.GetValueKind("old $value")
		} else { Set-Value $device $value $null }
	}
}

function Restore-All {
	$state = Get-Item $app
	Stop-Audio
	try {
		foreach ($type in 'Render', 'Capture') {
			Get-ChildItem "$app\Backup\$type" -ErrorAction SilentlyContinue |
				ForEach-Object { Restore-Device "$type\$($_.PSChildName)" }
		}
		# Official Equalizer APO needs the same setting, so keep it if that was installed in the meantime.
		$official = (Get-ItemProperty 'HKLM:\SOFTWARE\EqualizerAPO' -ErrorAction SilentlyContinue).InstallPath
		if ($state.GetValueNames() -contains 'OldDisableProtectedAudioDG') {
			Set-ItemProperty $audio DisableProtectedAudioDG $state.GetValue('OldDisableProtectedAudioDG') -Type DWord
		} elseif (-not ($official -and (Test-Path "$official\EqualizerAPO.dll"))) {
			Remove-ItemProperty $audio DisableProtectedAudioDG -ErrorAction SilentlyContinue
		}
	} finally { Start-Audio }
	if (Test-Path "$files\monoeq-engine.dll") {
		$p = Start-Process regsvr32 "/s /u `"$files\monoeq-engine.dll`"" -Wait -PassThru
		if ($p.ExitCode) { throw "Unregistering failed with code $($p.ExitCode). Devices are restored; run this again." }
		Remove-Item $files -Recurse -Force
	}
	Remove-Item $app -Recurse -Force
}

if ($Restore) {
	if (-not (Test-Path $app)) { throw 'monoeq is not installed.' }
	Restore-All
	"Restored. Your settings are still in $config."
	return
}

if (Test-Path $app) { throw 'monoeq is already installed. Run with -Restore first.' }
$dll = "$PSScriptRoot\build\monoeq-engine.dll"
if (-not (Test-Path $dll)) { throw 'Build the engine first with build.ps1.' }

# Combined Bluetooth devices ignore the endpoint slot (7), so they get the mode slot (6).
$combined = (Get-Item "HKLM:\$devices\Render\$Headset\Properties").GetValue('{b3f8fa53-0004-438e-9003-51a46e139bfc},41')
$headsetSlot = if ($null -ne $combined) { 6 } else { 7 }
$targets = @(
	@{ Device = "Render\$Headset"; Slot = $headsetSlot; Class = $postMix }
	@{ Device = "Capture\$Mic"; Slot = $MicSlot; Class = $preMix }
)

# shortcut: a device with an effect of its own, or without FxProperties, is refused. Extend when a real device needs it.
foreach ($t in $targets) {
	if (-not (Test-Path "HKLM:\$devices\$($t.Device)\FxProperties")) {
		throw "$($t.Device) does not exist or has no FxProperties."
	}
	foreach ($n in 1, 2, 5, 6, 7, 13, 14, 15) {
		if (@(Get-Value $t.Device "$fx,$n") -match '[1-9a-fA-F]') {
			throw "$($t.Device) already has an effect in slot $n. Nothing was changed."
		}
	}
}

[Microsoft.Win32.Registry]::LocalMachine.CreateSubKey($appKey).Close()
try {
	$old = (Get-Item $audio).GetValue('DisableProtectedAudioDG')
	if ($null -ne $old) { New-ItemProperty $app OldDisableProtectedAudioDG -Value $old -PropertyType DWord | Out-Null }
	New-ItemProperty $app ConfigPath -Value $config | Out-Null
	if ($Trace) { New-ItemProperty $app EnableTrace -Value 'true' | Out-Null }

	# Program Files, because any user able to replace the DLL could run code in the audio engine.
	New-Item $files, $config -ItemType Directory -Force | Out-Null
	Copy-Item $dll, "$PSScriptRoot\License.txt" $files -Force
	icacls $config /grant '*S-1-5-32-545:(OI)(CI)M' | Out-Null
	if ($LASTEXITCODE) { throw 'Could not make the config folder writable.' }
	$p = Start-Process regsvr32 "/s `"$files\monoeq-engine.dll`"" -Wait -PassThru
	if ($p.ExitCode) { throw "Registering the engine failed with code $($p.ExitCode)." }
	Set-ItemProperty $audio DisableProtectedAudioDG 1 -Type DWord

	foreach ($t in $targets) {
		$slot = "$fx,$($t.Slot)"
		$mode = "$modes,$($t.Slot)"
		$touched = $slot, $mode, $enhancementsOff, $effectPack
		$backup = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey("$appKey\Backup\$($t.Device)")
		try {
			foreach ($value in $touched) {
				$part, $name = $value -split '\\', 2
				$key = Open-Part $t.Device $part
				if ($key.GetValueNames() -contains $name) {
					$backup.SetValue("old $value", $key.GetValue($name), $key.GetValueKind($name))
				}
				$key.Close()
			}
			$backup.SetValue('Slot', $slot)
			$backup.SetValue('Touched', [string[]]$touched)
		} finally { $backup.Close() }
		if ($null -eq (Get-Value $t.Device $mode)) {
			Set-Value $t.Device $mode ([string[]]$defaultMode) MultiString
		}
		Set-Value $t.Device $slot $t.Class
		Set-Value $t.Device $enhancementsOff $null
		Set-Value $t.Device $effectPack $deviceDefault
	}
	Stop-Audio
	Start-Audio
} catch {
	$failure = $_
	Write-Warning "Install failed, restoring: $failure"
	Restore-All
	throw $failure
}
"Installed. Settings folder: $config."
