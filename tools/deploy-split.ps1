[CmdletBinding()]
param(
    [switch]$DeployHosted,
    [switch]$BuildOnly,
    [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
    [string]$ResourceGroup = 'rg-certboss-personal-web'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
if (-not $BuildOnly -and (git status --porcelain)) {
    throw 'Commit the reviewed source changes before release so the portal code tours identify the deployed revision.'
}
if (Test-Path '.artifacts\azure-personal-context\azureProfile.json') {
    $env:AZURE_CONFIG_DIR = Join-Path $root '.artifacts\azure-personal-context'
}
$account = az account show --subscription $SubscriptionId -o json --only-show-errors | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $account.tenantId -ne 'a695dc2e-a4da-48d4-98e6-a913170f30c0') { throw 'The approved personal tenant is not selected.' }
node .\frontend\build.mjs
if ($LASTEXITCODE -ne 0) { throw 'The two-portal documentation build failed.' }
foreach ($project in @('AgentCertBoss.Api','CertificateAgent')) {
    $output = Join-Path $root ".artifacts\split-release-$project"
    dotnet publish "backend\$project\$project.csproj" -c Release --no-restore -o $output --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw "$project did not publish." }
    Compress-Archive -Path "$output\*" -DestinationPath "$output.zip" -Force
}
if ($BuildOnly) { Write-Output 'Both independent release packages are ready.'; return }
$azd = if (Test-Path '.artifacts\azd-1.40.1\azd-windows-amd64.exe') { Join-Path $root '.artifacts\azd-1.40.1\azd-windows-amd64.exe' } else { (Get-Command azd).Source }
$env:AZURE_DEV_USER_AGENT = 'microsoft_foundry_skill'
if (Test-Path '.artifacts\azd-personal-config\config.json') { $env:AZD_CONFIG_DIR = Join-Path $root '.artifacts\azd-personal-config' }
if ($DeployHosted) {
    $defaultSubscription = az account show --query id -o tsv --only-show-errors
    if ($LASTEXITCODE -ne 0 -or $defaultSubscription -ne $SubscriptionId) {
        throw 'azd uses the Azure CLI default account. Select the personal subscription in an isolated AZURE_CONFIG_DIR before hosted deployment; do not change another session''s global account.'
    }
    & $azd deploy certificate-agent --no-prompt
    if ($LASTEXITCODE -ne 0) { throw 'Foundry deployment did not complete. Inspect its version before retrying.' }
}
$hosted = & $azd ai agent show certificate-agent --output json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $hosted.status -ne 'active') { throw 'An active real hosted agent is required; no prompt-agent fallback is supported.' }
& .\tools\configure-split-access.ps1 -HostedPrincipalId $hosted.instance_identity.principal_id

# This operator-only smoke call proves the deployed runtime. Its session must
# NOT be passed to the portal: Foundry binds sessions to their caller identity.
$token = az account get-access-token --subscription $SubscriptionId --resource https://ai.azure.com --query accessToken -o tsv --only-show-errors
if ($LASTEXITCODE -ne 0) { throw 'Operator Foundry authentication failed.' }
try {
    $response = Invoke-WebRequest $hosted.agent_endpoints.invocations -Method Post `
        -Headers @{Authorization="Bearer $token"} -ContentType application/json -Body '{"operation":"status"}' -TimeoutSec 120
    $status = $response.Content | ConvertFrom-Json
    if ($status.hostingMode -ne 'foundry-hosted-agent-framework' -or $status.agentVersion -ne $hosted.version) { throw 'The hosted runtime did not confirm the intended version.' }
    $sessionId = [string]$response.Headers['x-agent-session-id']
    if ($sessionId -notmatch '^[A-Za-z0-9_-]{16,128}$') { throw 'Foundry did not return a valid assigned session handle.' }
    $sessionId | Set-Content .artifacts\split-operator-probe-session-id.txt -NoNewline
} finally { $token=$null }
$identity = Get-Content .artifacts\split-identity.json -Raw | ConvertFrom-Json
$deployer = az ad signed-in-user show --query id -o tsv --only-show-errors
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve the deployment principal.' }
$deployment = az deployment group create --subscription $SubscriptionId -g $ResourceGroup -n split-certificate-agent `
    --template-file infra\web-demo\split-apps.bicep --parameters pkiAudience=$($identity.pkiAppId) `
    deployerPrincipalId=$deployer hostedPrincipalId=$($hosted.instance_identity.principal_id) `
    hostedAgentVersion=$($hosted.version) -o json --only-show-errors | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw 'The split-site infrastructure update failed.' }
$deployment.properties.outputs | ConvertTo-Json -Depth 6 | Set-Content .artifacts\split-azure.json -Encoding utf8NoBOM

$issuer = 'app-certboss-personal-xdpj7n'
az webapp config appsettings set --subscription $SubscriptionId -g $ResourceGroup -n $issuer --settings `
    CERT_API_TENANT_ID=$($identity.tenantId) CERT_API_AUDIENCE=$($identity.pkiAppId) `
    "CERT_API_CALLER_IDS=$($hosted.instance_identity.principal_id),$($deployment.properties.outputs.targetPrincipalId.value)" -o none --only-show-errors
if ($LASTEXITCODE -ne 0) { throw 'PKI machine authentication was not configured.' }
$settings = az webapp config appsettings list --subscription $SubscriptionId -g $ResourceGroup -n $issuer -o json --only-show-errors | ConvertFrom-Json
$obsolete = @($settings | Where-Object { $_.name -match '^(FOUNDRY_|ENTRA_|MTLS_)|^CERT_(DEMO_ENABLED|MTLS_PORT|MONITOR_)' } | ForEach-Object name)
if ($obsolete.Count -gt 0) {
    az webapp config appsettings delete --subscription $SubscriptionId -g $ResourceGroup -n $issuer --setting-names @obsolete -o none --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Legacy agent configuration could not be removed from the generic issuer.' }
}
$settings=$null

function Wait-ConfirmedDeployment([string]$Site, $Receipt) {
    if ($Receipt.id -match '^[a-fA-F0-9-]{36}$') {
        $url = "https://$Site.scm.azurewebsites.net/api/deployments/$($Receipt.id)"
    } elseif ($Receipt.location -and
        [Uri]::IsWellFormedUriString($Receipt.location,[UriKind]::Absolute) -and
        ([Uri]$Receipt.location).Scheme -eq 'https' -and
        ([Uri]$Receipt.location).Host -eq "$Site.scm.azurewebsites.net" -and
        ([Uri]$Receipt.location).AbsolutePath -match '^/api/deployments/[A-Za-z0-9._-]+$') {
        $url = $Receipt.location
    } else { throw 'Azure did not return an exact deployment ID or trusted status location. Inspect the site before repeating the upload.' }
    $deadline = [DateTimeOffset]::UtcNow.AddMinutes(10)
    $token = az account get-access-token --subscription $SubscriptionId --resource https://management.azure.com/ --query accessToken -o tsv --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Cannot authenticate the deployment read-back.' }
    try {
        do {
            if ($Receipt.status -eq 4 -and $Receipt.complete) { return }
            if ($Receipt.status -eq 3) { throw "Kudu reported a failed deployment for $Site. Inspect its deployment log." }
            Start-Sleep -Seconds 10
            try {
                $read = Invoke-WebRequest $url -Headers @{Authorization="Bearer $token"} -SkipHttpErrorCheck -TimeoutSec 30
                if ($read.StatusCode -eq 200) { $Receipt = $read.Content | ConvertFrom-Json }
                elseif ($read.StatusCode -notin 502,503,504) { throw "Deployment read-back returned HTTP $($read.StatusCode)." }
            } catch [System.Net.Http.HttpRequestException] {
                Write-Warning 'Deployment read-back connection is not ready; the upload is not repeated.'
            } catch [System.OperationCanceledException] {
                Write-Warning 'Deployment read-back timed out; the upload is not repeated.'
            }
        } while ([DateTimeOffset]::UtcNow -lt $deadline)
        throw "The deployment state for $Site remains uncertain. No successful publication is assumed."
    } finally { $token=$null }
}

function Send-AsynchronousZip([string]$Site,[string]$Package) {
    $token = az account get-access-token --subscription $SubscriptionId --resource https://management.azure.com/ --query accessToken -o tsv --only-show-errors
    if ($LASTEXITCODE -ne 0) { throw 'Cannot authenticate the package upload.' }
    $handler=[Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect=$false
    $client=[Net.Http.HttpClient]::new($handler)
    $client.Timeout=[TimeSpan]::FromMinutes(2)
    try {
        $client.DefaultRequestHeaders.Authorization=[Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer',$token)
        $stream=[IO.File]::OpenRead([IO.Path]::GetFullPath($Package))
        try {
            $content=[Net.Http.StreamContent]::new($stream)
            $content.Headers.ContentType=[Net.Http.Headers.MediaTypeHeaderValue]::new('application/zip')
            $response=$client.PostAsync("https://$Site.scm.azurewebsites.net/api/zipdeploy?isAsync=true&deployer=AgentCertBoss",$content).GetAwaiter().GetResult()
        } finally { $stream.Dispose() }
        if ([int]$response.StatusCode -notin 200,202 -or -not $response.Headers.Location) {
            throw "Kudu did not confirm asynchronous acceptance (HTTP $([int]$response.StatusCode)). Inspect before sending another upload."
        }
        $location=[Uri]::new([Uri]"https://$Site.scm.azurewebsites.net",$response.Headers.Location)
        return [PSCustomObject]@{location=$location.AbsoluteUri;status=0;complete=$false}
    } finally { $token=$null;$client.Dispose();$handler.Dispose() }
}

foreach ($site in @($issuer,'app-certagent-target-xdpj7n','app-certagent-personal-xdpj7n')) {
    $project = if ($site -eq $issuer) { 'AgentCertBoss.Api' } else { 'CertificateAgent' }
    $publicationConfirmed = $false
    try {
        az webapp stop --subscription $SubscriptionId -g $ResourceGroup -n $site --only-show-errors
        if ($LASTEXITCODE -ne 0) { throw "Could not stop $site safely." }
        if ($site -eq $issuer) { & .\tools\migrate-pki-inventory.ps1 }
        $receipt = Send-AsynchronousZip $site ".artifacts\split-release-$project.zip"
        Wait-ConfirmedDeployment $site $receipt
        $publicationConfirmed = $true
    } finally {
        if ($publicationConfirmed) {
            az webapp start --subscription $SubscriptionId -g $ResourceGroup -n $site --only-show-errors
            if ($LASTEXITCODE -ne 0) { throw "Restart failed for $site." }
        } else {
            Write-Warning "$site remains stopped until its deployment is reconciled. This avoids starting against files that may still be changing."
        }
    }
}
Write-Output 'Three web roles published. Verify each real endpoint, both hosted flows, cloud rows and source revision before declaring release success.'
