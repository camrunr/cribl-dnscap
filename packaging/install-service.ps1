#Requires -RunAsAdministrator
param(
    [Parameter(Mandatory=$true)][string]$PublishDirectory,
    [Parameter(Mandatory=$true)][string]$ServerIp,
    [Parameter(Mandatory=$true)][string]$CaptureInterface,
    [string]$InstallDirectory = 'C:\Program Files\DnsCap',
    [string]$DataDirectory = 'C:\ProgramData\DnsCap',
    [string]$ConfigPath = 'C:\dnscap.txt',
    [string]$DotnetRoot = 'C:\dnscap-tools\dotnet',
    [switch]$Start
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $ConfigPath)) { throw 'Config file missing' }
if (-not (Test-Path -LiteralPath (Join-Path $PublishDirectory 'DnsCap.Service.exe'))) { throw 'Publish output missing service executable' }
if (-not (Test-Path -LiteralPath 'C:\Program Files\Wireshark\tshark.exe')) { throw 'TShark missing' }
if ((Get-Service npcap -ErrorAction Stop).Status -ne 'Running') { throw 'Npcap is not running' }
$service = Get-Service DnsCap -ErrorAction SilentlyContinue
if ($service -and $service.Status -ne 'Stopped') { throw 'Stop DnsCap before installing or upgrading' }
New-Item -ItemType Directory -Force -Path $InstallDirectory, $DataDirectory | Out-Null
$publishedFiles = Get-ChildItem -LiteralPath $PublishDirectory -Force
Copy-Item -LiteralPath $publishedFiles.FullName -Destination $InstallDirectory -Recurse -Force
$exe = Join-Path $InstallDirectory 'DnsCap.Service.exe'
$envSettings = @{
    DNSCAP_CONFIG_PATH=$ConfigPath
    DNSCAP_SERVER_IP=$ServerIp
    DNSCAP_INTERFACE=$CaptureInterface
    DNSCAP_QUEUE_PATH=(Join-Path $DataDirectory 'events.db')
    DNSCAP_AGGREGATION_MODE='raw'
    DOTNET_ROOT=$DotnetRoot
}
if (-not $service) {
    New-Service -Name 'DnsCap' -DisplayName 'Cribl DNS Capture' -Description 'Capture DNS requests and responses for Cribl Stream' -BinaryPathName ('"'+$exe+'"') -StartupType Automatic | Out-Null
}
$envPath = 'HKLM:\SYSTEM\CurrentControlSet\Services\DnsCap'
$envStrings = @($envSettings.GetEnumerator() | Sort-Object Key | ForEach-Object { $_.Key + '=' + $_.Value })
New-ItemProperty -Path $envPath -Name Environment -PropertyType MultiString -Value $envStrings -Force | Out-Null
& sc.exe failure DnsCap reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Failed to configure service recovery' }
if ($Start) { Start-Service DnsCap }
Get-CimInstance Win32_Service -Filter "Name='DnsCap'" | Select-Object Name,State,StartMode,PathName
