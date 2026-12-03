[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$HostedPrincipalId,
    [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
    [string]$ResourceGroup = 'rg-certboss-personal-web'
)
$ErrorActionPreference = 'Stop'
$parsedPrincipal = [Guid]::Empty
if (-not [Guid]::TryParse($HostedPrincipalId, [ref]$parsedPrincipal)) { throw 'Pass the actual hosted runtime principal returned by Foundry.' }
$root = Split-Path $PSScriptRoot -Parent
$identity = Get-Content (Join-Path $root '.artifacts\split-identity.json') -Raw | ConvertFrom-Json
$sites = Get-Content (Join-Path $root '.artifacts\split-azure.json') -Raw | ConvertFrom-Json
$azPython = [IO.Path]::GetFullPath((Join-Path (Split-Path (Get-Command az).Source -Parent) '..\python.exe'))
$bodyPath = Join-Path $root '.artifacts\split-access-body.json'
function Graph([string]$Method, [string]$Path, $Body = $null) {
    $args = @('rest','--subscription',$SubscriptionId,'--method',$Method,'--url',"https://graph.microsoft.com/v1.0$Path",'--only-show-errors','-o','json')
    if ($null -ne $Body) { $Body | ConvertTo-Json -Depth 10 | Set-Content $bodyPath -Encoding utf8NoBOM; $args += @('--body',"@$bodyPath") }
    $result = & $azPython -IBm azure.cli @args
    if ($LASTEXITCODE -ne 0) { throw "Graph $Method failed. Reconcile this grant before repeating a write." }
    if ($result) { $result | ConvertFrom-Json }
}
function AppRole([string]$Principal, [string]$Resource, [string]$Role) {
    $existing = @((Graph GET "/servicePrincipals/$Principal/appRoleAssignments").value)
    if (-not ($existing | Where-Object { $_.resourceId -eq $Resource -and $_.appRoleId -eq $Role })) {
        Graph POST "/servicePrincipals/$Principal/appRoleAssignments" @{
            principalId=$Principal;resourceId=$Resource;appRoleId=$Role
        } | Out-Null
    }
}
function AzureRole([string]$Principal, [string]$Role, [string]$Scope) {
    $existing = az role assignment list --subscription $SubscriptionId --scope $Scope `
        --query "[?principalId=='$Principal' && roleDefinitionName=='$Role'].id" -o json --only-show-errors | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { throw 'Could not reconcile Azure role assignments.' }
    if (-not $existing) {
        az role assignment create --subscription $SubscriptionId --assignee-object-id $Principal `
            --assignee-principal-type ServicePrincipal --role $Role --scope $Scope -o none --only-show-errors
        if ($LASTEXITCODE -ne 0) { throw "Could not grant $Role at its exact resource." }
    }
}
try {
    $account = az account show --subscription $SubscriptionId -o json --only-show-errors | ConvertFrom-Json
    if ($account.tenantId -ne $identity.tenantId) { throw 'Wrong tenant for this refactor.' }
    AppRole $HostedPrincipalId $identity.pkiSpId $identity.manageRole
    AppRole $sites.targetPrincipalId.value $identity.pkiSpId $identity.readRole
    AppRole $HostedPrincipalId $identity.maintenanceSpId $identity.runtimeRole
    $graph = Graph GET "/servicePrincipals(appId='00000003-0000-0000-c000-000000000000')"
    $credentialRole = @($graph.appRoles | Where-Object value -eq 'AgentIdentityBlueprint.AddRemoveCreds.All')
    if ($credentialRole.Count -ne 1) { throw 'The documented credential-only Graph permission was not found.' }
    AppRole $HostedPrincipalId $graph.id $credentialRole[0].id
    $base = "/subscriptions/$SubscriptionId/resourceGroups/$ResourceGroup/providers"
    AzureRole $HostedPrincipalId 'Key Vault Secrets Officer' "$base/Microsoft.KeyVault/vaults/kv-certagent-xdpj7n/secrets/certificate-agent-state"
    AzureRole $HostedPrincipalId 'Monitoring Metrics Publisher' "$base/Microsoft.Insights/components/appi-certboss-personal-xdpj7n"
    AzureRole $HostedPrincipalId 'Foundry User' "$base/Microsoft.CognitiveServices/accounts/certboss-personal-foundry"
    AzureRole $sites.portalPrincipalId.value 'Foundry Agent Consumer' "$base/Microsoft.CognitiveServices/accounts/certboss-personal-foundry/projects/certboss"
    AzureRole $sites.portalPrincipalId.value 'Log Analytics Reader' "$base/Microsoft.OperationalInsights/workspaces/log-certboss-personal-xdpj7n"
    Write-Output 'Exact-role grants reconciled. The Graph credential permission is tenant-wide, not blueprint-scoped.'
} finally {
    if (Test-Path -LiteralPath $bodyPath) { Remove-Item -LiteralPath $bodyPath }
}
