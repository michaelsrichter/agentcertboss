<#
.SYNOPSIS
  Publishes the password-protected demo to an explicitly approved subscription.
.DESCRIPTION
  Creates no visitor Entra app. Passwords are generated once in Key Vault.
  Never prints passwords, tokens or app settings. Local state is subscription-scoped.
#>
[CmdletBinding()]
param(
  [ValidateSet('02ae23db-54a4-424b-9ea3-e21903a9211e', '5220f650-c4a2-4634-bac8-1a2d76b89d94', 'fd38bfe4-1b60-405d-bff9-020f3ff54d88')]
  [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
  [string]$EnvironmentName = 'certboss-personal',
  [string]$Location = 'centralus',
  [string]$Partner = 'keyfactor',
  [ValidateSet('B1', 'B2', 'P0v3')][string]$Sku = 'B1',
  [int]$MonthlyBudgetUsd = 40,
  [switch]$EnableDemo,
  [switch]$SkipPublish,
  [switch]$ValidateOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$bicep = Join-Path $root 'infra\web-demo\main.bicep'
$project = Join-Path $root 'backend\AgentCertBoss.Api\AgentCertBoss.Api.csproj'
$publishDir = Join-Path $root '.artifacts\web-demo'
$rg = "rg-$EnvironmentName-web"
$stateDir = Join-Path $root 'infra\web-demo\.state'
$stateFile = Join-Path $stateDir "$EnvironmentName-$SubscriptionId.json"

function Step($message) { Write-Host "==> $message" -ForegroundColor Cyan }
function Invoke-AzCli {
  $out = & az @args --only-show-errors 2>&1
  if ($LASTEXITCODE -ne 0) { throw "az $($args[0..1] -join ' ') failed: $($out | Out-String)" }
  $out
}
function Save-State { $state | ConvertTo-Json -Depth 8 | Set-Content $stateFile }
function Ensure-Secret($vault, $name) {
  # ARM metadata never returns secret values and works with a private-only vault.
  $secretResource = "https://management.azure.com/subscriptions/$SubscriptionId/resourceGroups/$rg/providers/Microsoft.KeyVault/vaults/$vault/secrets/$name"
  $result = & az rest --method get --url "$secretResource`?api-version=2023-07-01" -o none --only-show-errors 2>&1
  if ($LASTEXITCODE -eq 0) { return }
  if (($result | Out-String) -notmatch 'SecretNotFound|ResourceNotFound') {
    throw "Secret metadata read failed; no password generated: $($result | Out-String)"
  }
  $bytes = New-Object byte[] 32
  [Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
  $secretFile = [IO.Path]::GetTempFileName()
  try {
    if (-not $IsWindows) {
      [IO.File]::SetUnixFileMode($secretFile, [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite)
    }
    $password = [Convert]::ToBase64String($bytes)
    if ($name -eq 'shared-demo-password') {
      if (-not $IsWindows) { throw 'Initial password handoff requires Windows DPAPI. Run this deployment on Windows.' }
      $handoff = Join-Path $stateDir "$EnvironmentName-$SubscriptionId.password.xml"
      $credential = [PSCredential]::new('demo', (ConvertTo-SecureString $password -AsPlainText -Force))
      $credential | Export-Clixml -LiteralPath $handoff
    }
    [IO.File]::WriteAllText($secretFile, (@{ properties = @{ value = $password; attributes = @{ enabled = $true } } } | ConvertTo-Json -Depth 4))
    # Secret creation is an ARM control-plane write; the vault data plane stays private.
    Invoke-AzCli rest --method put --url "$secretResource`?api-version=2023-07-01" --body "@$secretFile" --headers 'Content-Type=application/json' -o none
  } finally {
    $password = $null; $credential = $null
    [Array]::Clear($bytes)
    Remove-Item -LiteralPath $secretFile -Force
  }
}
function Assert-PasswordBoundary {
  for ($attempt = 0; $attempt -lt 18; $attempt++) {
    try {
      $login = Invoke-WebRequest "https://$siteHost/login" -TimeoutSec 30
      $api = Invoke-WebRequest "https://$siteHost/v1/certificates" -SkipHttpErrorCheck -TimeoutSec 30
      $agent = Invoke-WebRequest "https://$siteHost/v1/demo/status" -SkipHttpErrorCheck -TimeoutSec 30
      if ($login.StatusCode -eq 200 -and $login.Content -match 'Shared demo password' -and
          $api.StatusCode -eq 401 -and $agent.StatusCode -eq 401 -and
          $api.Content -match 'password_required') { return }
      $detail = "login=$($login.StatusCode), inventory=$($api.StatusCode), runtime=$($agent.StatusCode)"
    } catch { $detail = $_.Exception.Message }
    if ($attempt -lt 17) { Start-Sleep -Seconds 10 }
  }
  throw "Hosted shared-password boundary did not become ready: $detail"
}

Step 'Checking approved subscription and tools'
Invoke-AzCli account set --subscription $SubscriptionId
$acct = Invoke-AzCli account show --subscription $SubscriptionId -o json | ConvertFrom-Json
$expectedTenant = if ($SubscriptionId -eq 'fd38bfe4-1b60-405d-bff9-020f3ff54d88') {
  'a695dc2e-a4da-48d4-98e6-a913170f30c0'
} else { '16b3c013-d300-468d-ac64-7eda0820b6d3' }
if ($acct.tenantId -ne $expectedTenant) { throw 'Subscription/tenant ownership mismatch; no writes performed.' }
if ($SubscriptionId -eq 'fd38bfe4-1b60-405d-bff9-020f3ff54d88' -and ($Sku -ne 'B1' -or $MonthlyBudgetUsd -gt 50)) {
  throw 'Personal demo must use B1 and a budget of at most USD 50.'
}
Invoke-AzCli bicep build --file $bicep --stdout | Out-Null
$me = Invoke-AzCli ad signed-in-user show --query '{id:id,upn:userPrincipalName}' -o json | ConvertFrom-Json
Write-Host "Subscription: $($acct.name); group: $rg; region: $Location; SKU: $Sku; access: shared password"
if ($ValidateOnly) { Write-Host 'Validated tools, approved account and Bicep. No resources changed.'; return }
$alertsProvider = (Invoke-AzCli provider show --subscription $SubscriptionId --namespace Microsoft.AlertsManagement --query registrationState -o tsv).Trim()
if ($alertsProvider -ne 'Registered') {
  Step 'Registering the monitoring alert provider'
  Invoke-AzCli provider register --subscription $SubscriptionId --namespace Microsoft.AlertsManagement --wait -o none
}
New-Item -ItemType Directory -Force $stateDir | Out-Null
if (Test-Path $stateFile) {
  $state = Get-Content $stateFile -Raw | ConvertFrom-Json -AsHashtable
  if ($state.subscriptionId -ne $SubscriptionId -or $state.tenantId -ne $acct.tenantId) { throw 'State ownership mismatch.' }
} else {
  $state = @{ subscriptionId = $SubscriptionId; tenantId = $acct.tenantId; resourceGroup = $rg; location = $Location }
  Save-State
}
$tags = @{ demo = 'true'; owner = 'mrichter'; partner = $Partner; 'cost-center' = 'eps-ai-demos' }
$tagArgs = $tags.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }
if ((Invoke-AzCli group exists --subscription $SubscriptionId -n $rg -o tsv).Trim() -ne 'true') {
  Invoke-AzCli group create --subscription $SubscriptionId -n $rg -l $Location --tags @tagArgs -o none
}

Step 'Deploying isolated infrastructure'
$params = @{
  environmentName = $EnvironmentName; location = $Location; tags = $tags; tenantId = $acct.tenantId
  deployerPrincipalId = $me.id; skuName = $Sku; monthlyBudgetUsd = $MonthlyBudgetUsd
  budgetContactEmail = $acct.user.name; demoEnabled = [bool]$EnableDemo
}
$foundryFile = Join-Path $stateDir "foundry-$SubscriptionId.json"
if (Test-Path $foundryFile) {
  $foundry = Get-Content $foundryFile -Raw | ConvertFrom-Json -AsHashtable
  if ($foundry.tenantId -ne $acct.tenantId -or $foundry.subscriptionId -ne $SubscriptionId) {
    throw 'Foundry state does not belong to the selected subscription and tenant.'
  }
  $params.foundry = $foundry
}
$paramDoc = @{ '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#'; contentVersion = '1.0.0.0'; parameters = @{} }
foreach ($key in $params.Keys) { $paramDoc.parameters[$key] = @{ value = $params[$key] } }
$paramFile = Join-Path $root '.artifacts\web-demo.parameters.json'
New-Item -ItemType Directory -Force (Split-Path $paramFile) | Out-Null
$paramDoc | ConvertTo-Json -Depth 6 | Set-Content $paramFile
try {
  $dep = Invoke-AzCli deployment group create --subscription $SubscriptionId -g $rg -f $bicep -p "@$paramFile" --query properties.outputs -o json | ConvertFrom-Json
} catch {
  $state.lastError = "$_"; Save-State
  throw
} finally { Remove-Item -LiteralPath $paramFile }
$state.outputs = $dep; $state.location = $Location; Save-State
$site = $dep.siteName.value; $siteHost = $dep.siteHostName.value; $kv = $dep.keyVaultName.value

Step 'Preparing Key Vault passwords'
Ensure-Secret $kv $dep.caSecretName.value
Ensure-Secret $kv $dep.sharedPasswordSecretName.value
$resource = "https://management.azure.com/subscriptions/$SubscriptionId/resourceGroups/$rg/providers/Microsoft.Web/sites/$site"
$resolved = $false
for ($attempt = 0; $attempt -lt 12; $attempt++) {
  try {
    Invoke-AzCli rest --method post --url "$resource/config/configreferences/appsettings/refresh?api-version=2023-12-01" -o none
  } catch {
    if ("$_" -notmatch 'Conflict.*another operation is in progress' -or $attempt -eq 11) { throw }
    Write-Host 'Site configuration is still applying; waiting before refreshing references.'
    Start-Sleep -Seconds 20
    continue
  }
  $references = Invoke-AzCli rest --method get --url "$resource/config/configreferences/appsettings?api-version=2023-12-01" -o json | ConvertFrom-Json
  $unresolved = @('CERT_CA_PASSWORD', 'CERT_SHARED_PASSWORD' | Where-Object {
    $reference = @($references.value | Where-Object name -eq $_)
    $reference.Count -ne 1 -or $reference[0].properties.status -ne 'Resolved'
  })
  if ($unresolved.Count -eq 0) { $resolved = $true; break }
  if ($attempt -lt 11) { Start-Sleep -Seconds 20 }
}
if (-not $resolved) {
  throw "Unresolved private Key Vault references: $($unresolved -join ', '). Refusing publication."
}
$authResponse = Invoke-AzCli webapp auth show --subscription $SubscriptionId -g $rg -n $site -o json | ConvertFrom-Json
$auth = if ($authResponse.properties) { $authResponse.properties } else { $authResponse }
if ($auth.platform.enabled) { throw 'Visitor Entra authentication is unexpectedly enabled.' }

if (-not $SkipPublish) {
  Step 'Building and publishing password-protected application'
  & node (Join-Path $root 'frontend\build.mjs')
  if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed.' }
  if (Test-Path $publishDir) { Remove-Item -LiteralPath $publishDir -Recurse -Force }
  & dotnet publish $project -c Release -o $publishDir --nologo -v quiet
  if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
  $zip = Join-Path $root '.artifacts\web-demo.zip'
  if (Test-Path $zip) { Remove-Item -LiteralPath $zip -Force }
  Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zip
  Step 'Stopping the single worker before replacing loaded assemblies'
  Invoke-AzCli webapp stop --subscription $SubscriptionId -g $rg -n $site -o none
  try {
    Invoke-AzCli webapp deploy --subscription $SubscriptionId -g $rg -n $site --src-path $zip --type zip --restart false --track-status false --timeout 600000 -o none
  } finally {
    try { Invoke-AzCli webapp start --subscription $SubscriptionId -g $rg -n $site -o none }
    finally { Remove-Item -LiteralPath $zip -ErrorAction SilentlyContinue }
  }
  Step 'Verifying live shared-password access'
  Assert-PasswordBoundary
  $state.lastVerifiedAt = [DateTimeOffset]::UtcNow.ToString('o'); Save-State
  Write-Host "Published: https://$siteHost"
} else {
  Write-Host 'Infrastructure prepared. Application not published.'
}
Write-Host "Shared password: Key Vault $kv, secret $($dep.sharedPasswordSecretName.value). Retrieve privately in Azure portal."
