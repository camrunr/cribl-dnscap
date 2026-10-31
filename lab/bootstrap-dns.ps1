$ErrorActionPreference = 'Stop'
$clientIp = '172.31.24.89'
$zone = 'collector.test'
$recordIp = '172.31.19.60'
Install-WindowsFeature DNS -IncludeManagementTools | Out-String | Write-Output
if (-not (Get-DnsServerZone -Name $zone -ErrorAction SilentlyContinue)) {
  Add-DnsServerPrimaryZone -Name $zone -ZoneFile 'collector.test.dns'
}
if (-not (Get-DnsServerResourceRecord -ZoneName $zone -Name 'dns' -RRType A -ErrorAction SilentlyContinue)) {
  Add-DnsServerResourceRecordA -ZoneName $zone -Name 'dns' -IPv4Address $recordIp
}
foreach ($protocol in @('UDP','TCP')) {
  $name = "Cribl DNSCap lab $protocol from client"
  if (-not (Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName $name -Direction Inbound -Action Allow -Protocol $protocol -LocalPort 53 -RemoteAddress $clientIp -Profile Any | Out-Null
  }
}
Get-Service DNS | Select-Object Name,Status | Format-List | Out-String | Write-Output
Resolve-DnsName -Name "dns.$zone" -Server 127.0.0.1 -Type A | Select-Object Name,Type,IPAddress | Format-List | Out-String | Write-Output
