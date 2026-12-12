#Requires -RunAsAdministrator
param(
    [Parameter(Mandatory=$true)][string]$PublishDirectory,
    [ValidateSet('etw', 'tshark')][string]$CaptureSource = 'etw',
    [string]$ServerIp = '',
    [string]$CaptureInterface = '',
    [string]$InstallDirectory = 'C:\Program Files\DnsCap',
    [string]$DataDirectory = 'C:\ProgramData\DnsCap',
    [string]$ConfigPath = 'C:\ProgramData\DnsCap\collector.conf',
    [string]$TSharkPath = 'C:\Program Files\Wireshark\tshark.exe',
    [string]$DotnetRoot = '',
    [switch]$Start
)
$ErrorActionPreference = 'Stop'

if ($CaptureSource -eq 'tshark') {
    $parsedIp = $null
    if (-not [System.Net.IPAddress]::TryParse($ServerIp, [ref]$parsedIp)) {
        throw "ServerIp '$ServerIp' is not a valid IP address (required for -CaptureSource tshark)"
    }
    if ([string]::IsNullOrWhiteSpace($CaptureInterface)) {
        throw 'CaptureInterface is required for -CaptureSource tshark (use a \Device\NPF_{...} GUID from tshark -D)'
    }
}
else {
    # ETW reads the Microsoft-Windows-DNSServer analytic provider directly; no Npcap, TShark, or interface GUID needed.
    if (-not (Get-Service DNS -ErrorAction SilentlyContinue)) {
        throw 'DNS Server service not found; -CaptureSource etw requires the Windows DNS Server role'
    }
}
if (-not (Test-Path -LiteralPath $ConfigPath -PathType Leaf)) {
    throw "Config file missing: $ConfigPath (create it with DNSCAP_CRIBL_URL and DNSCAP_CRIBL_TOKEN first)"
}
$configItem = Get-Item -LiteralPath $ConfigPath -Force
if (($configItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
    throw 'Config file symlinks/reparse points are not supported'
}
if (-not (Test-Path -LiteralPath (Join-Path $PublishDirectory 'DnsCap.Service.exe') -PathType Leaf)) {
    throw "Publish output missing DnsCap.Service.exe in $PublishDirectory"
}
if ($CaptureSource -eq 'tshark') {
    if (-not (Test-Path -LiteralPath $TSharkPath -PathType Leaf)) {
        throw "TShark missing at $TSharkPath (install Wireshark/TShark first)"
    }
    if ((Get-Service npcap -ErrorAction Stop).Status -ne 'Running') {
        throw 'Npcap service is not running'
    }
}
if (-not [string]::IsNullOrWhiteSpace($DotnetRoot) -and -not (Test-Path -LiteralPath (Join-Path $DotnetRoot 'dotnet.exe') -PathType Leaf)) {
    throw "DotnetRoot '$DotnetRoot' does not contain dotnet.exe"
}

$service = Get-Service DnsCap -ErrorAction SilentlyContinue
if ($service -and $service.Status -ne 'Stopped') {
    throw 'Stop DnsCap before installing or upgrading (Stop-Service DnsCap)'
}

New-Item -ItemType Directory -Force -Path $InstallDirectory, $DataDirectory | Out-Null

# Restrict data directory and secret config file to SYSTEM and built-in Administrators.
& icacls.exe $DataDirectory /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to set ACL on $DataDirectory" }
& icacls.exe $ConfigPath /inheritance:r /grant:r '*S-1-5-18:F' '*S-1-5-32-544:F' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to set ACL on $ConfigPath" }

$publishedFiles = Get-ChildItem -LiteralPath $PublishDirectory -Force
Copy-Item -LiteralPath $publishedFiles.FullName -Destination $InstallDirectory -Recurse -Force

$exe = Join-Path $InstallDirectory 'DnsCap.Service.exe'
$envSettings = @{
    DNSCAP_CONFIG_PATH      = $ConfigPath
    DNSCAP_CAPTURE_SOURCE   = $CaptureSource
    DNSCAP_QUEUE_PATH       = (Join-Path $DataDirectory 'events.db')
    DNSCAP_AGGREGATION_MODE = 'raw'
}
if ($CaptureSource -eq 'tshark') {
    $envSettings['DNSCAP_SERVER_IP'] = $ServerIp
    $envSettings['DNSCAP_INTERFACE'] = $CaptureInterface
    $envSettings['DNSCAP_TSHARK_PATH'] = $TSharkPath
}
if (-not [string]::IsNullOrWhiteSpace($DotnetRoot)) {
    $envSettings['DOTNET_ROOT'] = $DotnetRoot
}

$binaryPathArg = '"' + $exe + '"'
if (-not $service) {
    New-Service -Name 'DnsCap' -DisplayName 'Cribl DNS Capture' -Description 'Capture DNS requests and responses for Cribl Stream' -BinaryPathName $binaryPathArg -StartupType Automatic | Out-Null
}
else {
    & sc.exe config DnsCap binPath= $binaryPathArg start= auto | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Failed to update DnsCap service binary path' }
}

$envPath = 'HKLM:\SYSTEM\CurrentControlSet\Services\DnsCap'
$envStrings = @($envSettings.GetEnumerator() | Sort-Object Key | ForEach-Object { $_.Key + '=' + $_.Value })
New-ItemProperty -Path $envPath -Name Environment -PropertyType MultiString -Value $envStrings -Force | Out-Null

& sc.exe failure DnsCap reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Failed to configure service recovery' }

if ($Start) { Start-Service DnsCap }
Get-CimInstance Win32_Service -Filter "Name='DnsCap'" | Select-Object Name,State,StartMode,PathName
