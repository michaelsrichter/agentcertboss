[CmdletBinding()]
param(
    [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
    [string]$ResourceGroup = 'rg-certboss-personal-web',
    [string]$SiteName = 'app-certboss-personal-xdpj7n'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$siteState = az webapp show --subscription $SubscriptionId -g $ResourceGroup -n $SiteName --query state -o tsv --only-show-errors
if ($LASTEXITCODE -ne 0 -or $siteState -ne 'Stopped') { throw 'Stop the issuer site before migrating its public inventory.' }
$token = az account get-access-token --subscription $SubscriptionId --resource https://management.azure.com/ --query accessToken -o tsv --only-show-errors
if ($LASTEXITCODE -ne 0) { throw 'Deployment authentication is unavailable.' }
try {
    $url = "https://$SiteName.scm.azurewebsites.net/api/vfs/data/certboss/inventory.json"
    $headers = @{ Authorization="Bearer $token" }
    $response = Invoke-WebRequest $url -Headers $headers -TimeoutSec 30
    $state = $response.Content | ConvertFrom-Json
    $needsMigration = @($state.certificates | Where-Object { $_.PSObject.Properties.Name -contains 'agent' })
    if ($needsMigration.Count -eq 0) { Write-Output 'Inventory already uses generic certificate owners.'; return }
    $stamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ')
    $response.Content | Set-Content (Join-Path $root ".artifacts\public-inventory-before-split-$stamp.json") -Encoding utf8NoBOM
    $references = @{}
    foreach ($record in $state.certificates) {
        $reference = "legacy-$($record.certificateId)"
        $references[$record.certificateId] = $reference
        $name = $record.subject -replace '^CN=', ''
        $record | Add-Member -NotePropertyName owner -NotePropertyValue @{
            name=$name;useCase='automation';reference=$reference
        } -Force
        $record.PSObject.Properties.Remove('agent')
        $record.metadata = @{environment='azure-demo';workloadType='automation'}
    }
    foreach ($event in $state.events) {
        $event | Add-Member -NotePropertyName ownerReference -NotePropertyValue $references[$event.certificateId] -Force
        $event.PSObject.Properties.Remove('agentIdentityId')
    }
    if ($response.Headers.ETag) { $headers['If-Match'] = [string]$response.Headers.ETag }
    else { throw 'The inventory did not provide an ETag. Refusing an unguarded overwrite.' }
    $body = $state | ConvertTo-Json -Depth 20
    Invoke-WebRequest $url -Method Put -Headers $headers -ContentType application/json -Body ([Text.Encoding]::UTF8.GetBytes($body)) -TimeoutSec 30 | Out-Null
    $confirmed = Invoke-RestMethod $url -Headers @{Authorization="Bearer $token"} -TimeoutSec 30
    if ($confirmed.certificates.Count -ne $state.certificates.Count -or
        ($confirmed | ConvertTo-Json -Depth 20) -match '"agent(IdentityId)?"\s*:') {
        throw 'Public inventory read-back did not confirm the generic schema.'
    }
    Write-Output "Preserved $($state.certificates.Count) public certificates and $($state.events.Count) events with generic owners. CA material was not changed."
} finally { $token=$null }
