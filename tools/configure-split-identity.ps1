[CmdletBinding()]
param(
    [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
    [string]$TenantId = 'a695dc2e-a4da-48d4-98e6-a913170f30c0'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
New-Item -ItemType Directory -Path (Join-Path $root '.artifacts') -Force | Out-Null
$account = az account show --subscription $SubscriptionId -o json --only-show-errors | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $account.tenantId -ne $TenantId) { throw 'Select the approved personal Azure tenant.' }
$temporary = Join-Path $root '.artifacts\split-graph-request.json'
$azPython = [IO.Path]::GetFullPath((Join-Path (Split-Path (Get-Command az).Source -Parent) '..\python.exe'))
function Graph([string]$Method, [string]$Path, $Body = $null) {
    $args = @('rest', '--subscription', $SubscriptionId, '--method', $Method, '--url', "https://graph.microsoft.com/v1.0$Path", '--only-show-errors', '-o', 'json')
    if ($null -ne $Body) {
        $Body | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $temporary -Encoding utf8NoBOM
        $args += @('--body', "@$temporary")
    }
    # Invoke Azure CLI's Python directly on Windows. The az.cmd wrapper lets
    # cmd.exe reinterpret Graph's parentheses and percent-encoded URLs.
    $value = & $azPython -IBm azure.cli @args
    if ($LASTEXITCODE -ne 0) { throw "Graph $Method failed. Inspect its result before repeating a write." }
    if ($value) { return $value | ConvertFrom-Json }
}
try {
    $apps = @((Graph GET "/applications?`$filter=displayName%20eq%20'AgentCertBoss%20PKI%20API'").value)
    if ($LASTEXITCODE -ne 0 -or $apps.Count -gt 1) { throw 'The generic PKI API registration is ambiguous.' }
    $manage = 'b8a97382-f0db-4948-afd7-bd45f5320bd6'
    $read = '79733653-8276-43d6-b083-b24f0a13bce2'
    if ($apps.Count -eq 0) {
        $app = Graph POST '/applications' @{
            displayName = 'AgentCertBoss PKI API'
            signInAudience = 'AzureADMyOrg'
            api = @{ requestedAccessTokenVersion = 2 }
            appRoles = @(
                @{ id = $manage; value = 'Certificates.Manage'; displayName = 'Manage demo certificates'; description = 'Issue, renew and retire generic demo certificates.'; allowedMemberTypes = @('Application'); isEnabled = $true },
                @{ id = $read; value = 'Certificates.Read'; displayName = 'Read public demo certificates'; description = 'Read only public certificate records and issuer.'; allowedMemberTypes = @('Application'); isEnabled = $true }
            )
        }
        Graph PATCH "/applications/$($app.id)" @{ identifierUris = @("api://$($app.appId)") } | Out-Null
        $sp = Graph POST '/servicePrincipals' @{ appId = $app.appId }
    } else {
        $app = $apps[0]
        $principals = @((Graph GET "/servicePrincipals?`$filter=appId%20eq%20'$($app.appId)'").value)
        if ($principals.Count -ne 1) { throw 'Expected one PKI API service principal.' }
        $sp = $principals[0]
    }
    $maintenance = Graph GET "/applications(appId='4fa5a946-e230-467d-8715-250a2e351c5d')"
    $bindingRole = '95dd7bb5-9242-4e31-beb8-05993cd83083'
    if (-not ($maintenance.appRoles | Where-Object value -eq 'AgentRuntime.Manage')) {
        $roles = @($maintenance.appRoles) + @{
            id = $bindingRole; value = 'AgentRuntime.Manage'; displayName = 'Manage public certificate bindings'
            description = 'Publish verified public certificate mappings at the target API.'
            allowedMemberTypes = @('Application'); isEnabled = $true
        }
        Graph PATCH "/applications/$($maintenance.id)" @{ appRoles = $roles } | Out-Null
    }
    $maintenanceSp = Graph GET "/servicePrincipals(appId='$($maintenance.appId)')"
    $state = [PSCustomObject]@{
        tenantId = $TenantId; pkiAppId = $app.appId; pkiObjectId = $app.id; pkiSpId = $sp.id
        manageRole = $manage; readRole = $read
        maintenanceAppId = $maintenance.appId; maintenanceSpId = $maintenanceSp.id
        runtimeRole = $bindingRole
    }
    $state | ConvertTo-Json | Set-Content (Join-Path $root '.artifacts\split-identity.json') -Encoding utf8NoBOM
    $state | ConvertTo-Json
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
