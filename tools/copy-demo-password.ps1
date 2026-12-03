<#
.SYNOPSIS
  Copies the generated shared demo password to the clipboard without printing it.
.DESCRIPTION
  The initial deployment saves a Windows-DPAPI-protected handoff in ignored state.
  Only the same Windows user on this machine can decrypt it. Do not commit or share
  the file. Clear your clipboard after sharing the password through a secure channel.
#>
[CmdletBinding()]
param(
  [string]$EnvironmentName = 'certboss-personal',
  [ValidateSet('02ae23db-54a4-424b-9ea3-e21903a9211e', '5220f650-c4a2-4634-bac8-1a2d76b89d94', 'fd38bfe4-1b60-405d-bff9-020f3ff54d88')]
  [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$file = Join-Path $root "infra\web-demo\.state\$EnvironmentName-$SubscriptionId.password.xml"
if (-not $IsWindows) { throw 'This handoff is protected with Windows DPAPI.' }
if (-not (Test-Path -LiteralPath $file)) { throw 'No local password handoff exists. Retrieve the shared-demo-password secret through an authorized private Key Vault connection.' }
$credential = Import-Clixml -LiteralPath $file
try {
  Set-Clipboard -Value $credential.GetNetworkCredential().Password
  Write-Host 'Demo password copied. Paste into the login page or share securely; clear the clipboard afterward.'
} finally { $credential = $null }
