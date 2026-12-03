[CmdletBinding()]
param(
  [ValidateSet('02ae23db-54a4-424b-9ea3-e21903a9211e', '5220f650-c4a2-4634-bac8-1a2d76b89d94', 'fd38bfe4-1b60-405d-bff9-020f3ff54d88')]
  [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
  [string]$AccountName = 'certboss-personal-foundry',
  [string]$ResourceGroup = 'rg-certboss-personal-web',
  [string]$ProjectName = 'certboss',
  [string]$ModelDeployment,
  [string]$EnvironmentName = 'certboss-personal'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$stateRoot = Join-Path $root 'infra\web-demo\.state'
$statePath = Join-Path $stateRoot "foundry-$SubscriptionId.json"
function AzJson {
  $text = & az @args --only-show-errors -o json
  if ($LASTEXITCODE -ne 0) { throw 'Azure operation failed. No automatic resource adoption or permission escalation was attempted.' }
  return $text | ConvertFrom-Json
}
$account = AzJson account show
$expectedTenant = if ($SubscriptionId -eq 'fd38bfe4-1b60-405d-bff9-020f3ff54d88') {
  'a695dc2e-a4da-48d4-98e6-a913170f30c0'
} else { '16b3c013-d300-468d-ac64-7eda0820b6d3' }
if ($account.id -ne $SubscriptionId -or $account.tenantId -ne $expectedTenant) {
  throw 'Select the requested approved subscription and matching tenant before provisioning.'
}
$web = Get-Content (Join-Path $stateRoot "$EnvironmentName-$SubscriptionId.json") -Raw | ConvertFrom-Json
if ($web.subscriptionId -ne $SubscriptionId) { throw 'Web deployment state mismatch.' }
$me = AzJson ad signed-in-user show
$scope = "/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroup/providers/Microsoft.CognitiveServices/accounts/$AccountName"
$foundryAccount = AzJson rest --method get --url "https://management.azure.com${scope}?api-version=2025-06-01"
if ($foundryAccount.properties.publicNetworkAccess -eq 'Disabled') {
  throw 'This Foundry account is private. Use an approved private connection; this helper does not change network policy.'
}
if (-not (Test-Path $statePath)) {
  $null = AzJson deployment group create --subscription $SubscriptionId -g $ResourceGroup `
    --name certboss-foundry --template-file (Join-Path $root 'infra\foundry\main.bicep') `
    --parameters "accountName=$AccountName" "projectName=$ProjectName" "location=$($foundryAccount.location)" `
    "operatorPrincipalId=$($me.id)" "webPrincipalId=$($web.outputs.identityPrincipalId.value)"
}
$state = if (Test-Path $statePath) { Get-Content $statePath -Raw | ConvertFrom-Json -AsHashtable } else {
  @{ subscriptionId = $SubscriptionId; tenantId = $account.tenantId }
}
if ($state.subscriptionId -ne $SubscriptionId -or $state.tenantId -ne $account.tenantId) { throw 'Foundry state ownership mismatch.' }
$endpoint = "https://$AccountName.services.ai.azure.com/api/projects/$ProjectName"
if ($state.projectEndpoint -and $state.projectEndpoint -ne $endpoint) { throw 'State points to another project; select its explicit state rather than adopting by name.' }
function Save-State { $state | ConvertTo-Json -Depth 8 | Set-Content $statePath }
$state.projectEndpoint = $endpoint
$state.agentName = 'agentcertboss-maintenance-agent'
Save-State
$model = (Get-Content (Join-Path $root 'config\models.json') -Raw | ConvertFrom-Json).roles.maintenance
$deployment = if ($ModelDeployment) { $ModelDeployment } else { $model.deployment }
$definition = @{
  kind = 'prompt'; model = $deployment
  instructions = Get-Content (Join-Path $root $model.prompt.systemFile) -Raw
  tools = @(@{
    type = 'function'; name = 'check_maintenance'
    description = 'Check synthetic maintenance using the Agent ID certificate.'
    strict = $true
    parameters = @{ type = 'object'; properties = @{ assetId = @{ type = 'string' } }
      required = @('assetId'); additionalProperties = $false }
  })
}
$token = & az account get-access-token --resource https://ai.azure.com --query accessToken -o tsv --only-show-errors
if ($LASTEXITCODE -ne 0) { throw 'Foundry authentication failed.' }
try {
  $headers = @{ Authorization = "Bearer $token"; 'Foundry-Features' = 'AgentEndpoints=V1Preview' }
  $current = $null
  if ($state.agentVersion) {
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
      $response = Invoke-WebRequest "$endpoint/agents/$($state.agentName)/versions/$($state.agentVersion)?api-version=2025-11-15-preview" -Headers $headers -SkipHttpErrorCheck -TimeoutSec 60
      if ($response.StatusCode -eq 200) { $current = $response.Content | ConvertFrom-Json; break }
      if ($response.StatusCode -ne 404 -or $attempt -eq 11) { throw "Saved agent lookup failed (HTTP $($response.StatusCode)): $($response.Content)" }
      Write-Host 'Project update is propagating; waiting before reading the saved agent version.'
      Start-Sleep 20
    }
  }
  if ($null -eq $current -or $current.definition.model -ne $definition.model -or
      $current.definition.instructions -ne $definition.instructions) {
    $body = @{ definition = $definition } | ConvertTo-Json -Depth 12
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
      $response = Invoke-WebRequest "$endpoint/agents/$($state.agentName)/versions?api-version=2025-11-15-preview" `
        -Method Post -Headers $headers -ContentType application/json -Body $body -SkipHttpErrorCheck -TimeoutSec 120
      if ($response.StatusCode -eq 200) { $current = $response.Content | ConvertFrom-Json; break }
      if ($response.StatusCode -ne 404 -or $attempt -eq 11) { throw "Agent creation failed (HTTP $($response.StatusCode)): $($response.Content)" }
      Write-Host 'New project is still propagating to the agent data plane; waiting.'
      Start-Sleep 20
    }
  }
  if (-not $current.instance_identity.client_id -or -not $current.blueprint.client_id) {
    throw 'Foundry did not provide a distinct agent identity and blueprint. A normal app registration is not a substitute.'
  }
  $state.agentVersion = $current.version
  $state.modelDeployment = $deployment
  $state.agentIdentityId = $current.instance_identity.client_id
  $state.blueprintId = $current.blueprint.client_id
  Save-State
} finally { $token = $null; $headers = $null }
$token = & az account get-access-token --resource-type ms-graph --query accessToken -o tsv --only-show-errors
if ($LASTEXITCODE -ne 0) { throw 'Operator Graph authentication failed.' }
try {
  $headers = @{ Authorization = "Bearer $token" }
  if (-not $state.apiAudience) {
    $state.apiRoleId = [guid]::NewGuid().ToString()
    $body = @{
      displayName = 'AgentCertBoss maintenance API'; signInAudience = 'AzureADMyOrg'
      api = @{ requestedAccessTokenVersion = 2 }
      appRoles = @(@{ id = $state.apiRoleId; allowedMemberTypes = @('Application')
        displayName = 'Execute simulated maintenance'; description = 'Read synthetic maintenance actions in the AgentCertBoss demo.'
        isEnabled = $true; value = 'Maintenance.Execute' })
    } | ConvertTo-Json -Depth 8
    $application = Invoke-RestMethod 'https://graph.microsoft.com/v1.0/applications' -Method Post -Headers $headers -ContentType application/json -Body $body
    $state.apiAudience = $application.appId
    $state.apiApplicationObjectId = $application.id
    Save-State
  }
  Invoke-RestMethod "https://graph.microsoft.com/v1.0/applications/$($state.apiApplicationObjectId)" -Method Patch -Headers $headers `
    -ContentType application/json -Body (@{ identifierUris = @("api://$($state.apiAudience)") } | ConvertTo-Json)
  if (-not $state.apiServicePrincipalId) {
    $sp = Invoke-RestMethod 'https://graph.microsoft.com/v1.0/servicePrincipals' -Method Post -Headers $headers `
      -ContentType application/json -Body (@{ appId = $state.apiAudience } | ConvertTo-Json)
    $state.apiServicePrincipalId = $sp.id
    Save-State
  }
  $assignments = Invoke-RestMethod "https://graph.microsoft.com/v1.0/servicePrincipals/$($state.agentIdentityId)/appRoleAssignments" -Headers $headers
  if (-not ($assignments.value | Where-Object { $_.resourceId -eq $state.apiServicePrincipalId -and $_.appRoleId -eq $state.apiRoleId })) {
    $body = @{ principalId = $state.agentIdentityId; resourceId = $state.apiServicePrincipalId; appRoleId = $state.apiRoleId } | ConvertTo-Json
    $null = Invoke-RestMethod "https://graph.microsoft.com/v1.0/servicePrincipals/$($state.agentIdentityId)/appRoleAssignments" `
      -Method Post -Headers $headers -ContentType application/json -Body $body
  }
} finally { $token = $null; $headers = $null }
Write-Host "Configured real agent $($state.agentName):$($state.agentVersion) in $endpoint."
Write-Host 'Deploy the website, then bootstrap the public certificate. Tenant issuer policies remain enforced.'
