# Run ONCE in an administrator PowerShell, while connected to your home Wi-Fi.
# 1. Marks the Wi-Fi network as "Private".
# 2. Opens the two MeshCep ports, only for devices in the same local subnet.
#Requires -RunAsAdministrator
param([string]$InterfaceAlias = 'Wi-Fi')
$ErrorActionPreference = 'Stop'

Set-NetConnectionProfile -InterfaceAlias $InterfaceAlias -NetworkCategory Private

Get-NetFirewallRule -DisplayName 'MeshCep' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName 'MeshCep' -Direction Inbound -Action Allow -Protocol TCP `
    -LocalPort 7080, 7443 -RemoteAddress LocalSubnet -Profile Private | Out-Null

Write-Host "Done. Network '$InterfaceAlias' is Private, ports 7080 and 7443 are open for the local subnet."
