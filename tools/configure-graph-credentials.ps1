[CmdletBinding()]
param(
  [switch]$Apply,
  [switch]$Remove
)
$ErrorActionPreference = 'Stop'
if ($Apply -and $Remove) { throw 'Choose Apply or Remove, not both.' }
$subscription = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88'
$tenant = 'a695dc2e-a4da-48d4-98e6-a913170f30c0'
$blueprintId = '03e793c6-eae3-40a5-b09b-43874bdc065c'
$principalId = '9dcf5ba0-d51e-40b7-91fb-bde3b4922271'
$clientId = '678b14b8-9dc0-4446-88ad-0c679291c638'
$permission = 'AgentIdentityBlueprint.AddRemoveCreds.All'
$account = az account show --only-show-errors -o json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $account.id -ne $subscription -or $account.tenantId -ne $tenant) {
  throw 'Select the approved personal subscription and tenant. No directory changes performed.'
}
$token = az account get-access-token --resource-type ms-graph --query accessToken -o tsv --only-show-errors
if ($LASTEXITCODE -ne 0) { throw 'Operator Graph authentication failed.' }
try {
  $headers = @{ Authorization = "Bearer $token" }
  $base = 'https://graph.microsoft.com/v1.0'
  $principal = Invoke-RestMethod "$base/servicePrincipals/$principalId" -Headers $headers
  if ($principal.appId -ne $clientId -or $principal.servicePrincipalType -ne 'ManagedIdentity') {
    throw 'The target is not the expected hosting managed identity.'
  }
  $graph = Invoke-RestMethod "$base/servicePrincipals?`$filter=appId eq '00000003-0000-0000-c000-000000000000'" -Headers $headers
  if (@($graph.value).Count -ne 1) { throw 'Expected exactly one Microsoft Graph resource principal.' }
  $resource = $graph.value[0]
  $role = @($resource.appRoles | Where-Object {
      $_.value -eq $permission -and $_.isEnabled -and 'Application' -in $_.allowedMemberTypes
    })
  if ($role.Count -ne 1) { throw 'The documented credential-only Graph application permission is unavailable.' }
  $assignments = Invoke-RestMethod "$base/servicePrincipals/$principalId/appRoleAssignments" -Headers $headers
  $existing = @($assignments.value | Where-Object { $_.resourceId -eq $resource.id -and $_.appRoleId -eq $role[0].id })
  if ($existing.Count -gt 1) { throw 'Duplicate permission assignments require explicit reconciliation.' }
  if ($Apply -and $existing.Count -eq 0) {
    Write-Host "Granting $permission to the personal hosting managed identity. This credential-only permission is tenant-wide, not object-scoped."
    $body = @{ principalId = $principalId; resourceId = $resource.id; appRoleId = $role[0].id } | ConvertTo-Json
    $null = Invoke-RestMethod "$base/servicePrincipals/$principalId/appRoleAssignments" -Headers $headers -Method Post -ContentType application/json -Body $body -HttpVersion 1.1
  } elseif ($Remove -and $existing.Count -eq 1) {
    Invoke-RestMethod "$base/servicePrincipals/$principalId/appRoleAssignments/$($existing[0].id)" -Headers $headers -Method Delete
  }
  $confirmed = Invoke-RestMethod "$base/servicePrincipals/$principalId/appRoleAssignments" -Headers $headers
  $grant = @($confirmed.value | Where-Object { $_.resourceId -eq $resource.id -and $_.appRoleId -eq $role[0].id })
  if (($Apply -and $grant.Count -ne 1) -or ($Remove -and $grant.Count -ne 0)) { throw 'Graph permission read-back did not match the requested state.' }
  [pscustomobject]@{
    tenantId = $tenant
    blueprintId = $blueprintId
    principalId = $principalId
    permission = $permission
    scope = 'tenant-wide credential management; runtime targets one fixed blueprint'
    granted = $grant.Count -eq 1
    assignmentId = if ($grant.Count) { $grant[0].id } else { $null }
  } | ConvertTo-Json
} finally {
  $token = $null
  $headers = $null
}
