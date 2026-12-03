[CmdletBinding()]
param([int]$HttpPort = 18088, [int]$MtlsPort = 18443)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$directory = Join-Path ([IO.Path]::GetTempPath()) "certboss-smoke-$([Guid]::NewGuid().ToString('N'))"
$null = [IO.Directory]::CreateDirectory($directory)
$settings = @{
    CERT_DATA_DIR = $directory
    CERT_CA_PASSWORD = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    CERT_DEMO_ENABLED = '1'
    CERT_LISTEN_ADDRESS = '127.0.0.1'
    CERT_HTTP_PORT = "$HttpPort"
    CERT_MTLS_PORT = "$MtlsPort"
    ASPNETCORE_ENVIRONMENT = 'Development'
    CERT_STATE_DIR = (Join-Path $directory 'client')
    AGENT_CERT_PFX_PASSWORD = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
}
$original = @{}
$process = $null
$base = "http://127.0.0.1:$HttpPort"
function Request([string]$Path, $Body = $null) {
    if ($null -eq $Body) { return Invoke-RestMethod "$base$Path" }
    return Invoke-RestMethod "$base$Path" -Method Post -ContentType 'application/json' -Body ($Body | ConvertTo-Json)
}
function Check($Condition, [string]$Message) {
    if (-not $Condition) { throw "Smoke check failed: $Message" }
    Write-Host "PASS $Message"
}
try {
    foreach ($name in $settings.Keys) {
        $original[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $settings[$name])
    }
    Push-Location $root
    try {
        & node .\frontend\build.mjs
        if ($LASTEXITCODE -ne 0) { throw 'Web build failed.' }
        & dotnet build .\backend\AgentCertBoss.Api --no-restore --verbosity quiet
        if ($LASTEXITCODE -ne 0) { throw 'API build failed.' }
        $dll = Join-Path $root 'backend\AgentCertBoss.Api\bin\Debug\net10.0\AgentCertBoss.Api.dll'
        $process = Start-Process dotnet -ArgumentList @("`"$dll`"", '--contentRoot', "`"$(Join-Path $root 'backend\AgentCertBoss.Api')`"") -PassThru -NoNewWindow `
            -RedirectStandardOutput (Join-Path $directory 'stdout.log') -RedirectStandardError (Join-Path $directory 'stderr.log')
    }
    finally { Pop-Location }
    $ready = $false
    for ($i = 0; $i -lt 40; $i++) {
        try { $ready = (Request '/health').status -eq 'ok'; if ($ready) { break } }
        catch { Start-Sleep -Milliseconds 500 }
    }
    Check $ready 'API started'
    foreach ($page in @('/', '/agent', '/about', '/status', '/reference')) {
        $response = Invoke-WebRequest "$base$page"
        Check ($response.Content -match 'AgentCertBoss') "Page $page serves the web app"
        Check ($response.Headers['Content-Security-Policy'] -match "default-src 'self'") "Page $page enforces content policy"
    }
    $cli = Join-Path $root 'tools\agent-cert.ps1'
    $issuedByCli = & $cli -Command bootstrap -ServiceUrl $base -AgentName cli-smoke-agent `
        -AgentIdentityId synthetic-cli-agent -BlueprintObjectId synthetic-cli-blueprint -SponsorAlias demo-operator
    Check ($issuedByCli.status -eq 'issued') 'PowerShell client bootstraps an encrypted PFX'
    $renewedByCli = & $cli -Command renew -ServiceUrl $base -CertificateId $issuedByCli.certificateId
    Check ($renewedByCli.status -eq 'renewed') 'PowerShell client rotates its key and certificate'
    $cliState = Get-Content -LiteralPath (Join-Path $settings.CERT_STATE_DIR 'agent-cert-state.json') -Raw | ConvertFrom-Json
    $entry = $cliState.certificates | Where-Object certificateId -eq $renewedByCli.certificateId
    $pfx = [Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile(
        $entry.pfxPath, $settings.AGENT_CERT_PFX_PASSWORD,
        [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    try { Check $pfx.HasPrivateKey 'PowerShell client keeps a usable private key outside source' }
    finally { $pfx.Dispose() }
    $cliInventory = @(& $cli -Command inventory -ServiceUrl $base)
    Check ($cliInventory.Count -eq 2) 'PowerShell inventory lists both CLI certificates'
    foreach ($id in @($issuedByCli.certificateId, $renewedByCli.certificateId)) {
        $retiredByCli = & $cli -Command revoke -ServiceUrl $base -CertificateId $id
        Check ($retiredByCli.status -eq 'retired') 'PowerShell client retirement works'
    }
    $first = Request '/v1/demo/enroll' @{}
    $call = Request '/v1/demo/call' @{ certificateId = $first.certificateId; assetId = 'P-103' }
    Check ($call.statusCode -eq 200 -and $call.transport -eq 'real-mtls') 'Certificate authorizes a real mTLS call'
    Check ($call.responseBody -match 'Entra registration is not verified') 'Response does not claim verified Entra registration'
    $next = Request "/v1/demo/$($first.certificateId)/renew" @{}
    foreach ($id in @($first.certificateId, $next.certificateId)) {
        Check ((Request '/v1/demo/call' @{ certificateId = $id; assetId = 'P-103' }).statusCode -eq 200) 'Both certificates work during rotation overlap'
    }
    $null = Request "/v1/certificates/$($first.certificateId)/revoke" @{ reason = 'test_cleanup' }
    Check ((Request '/v1/demo/call' @{ certificateId = $first.certificateId; assetId = 'P-103' }).statusCode -eq 403) 'Retired certificate is denied over real mTLS'
    $response = Invoke-WebRequest "$base/v1/demo/reset" -Method Post -ContentType 'application/json' -Body '{}' -Headers @{ Origin = 'https://untrusted.invalid' } -SkipHttpErrorCheck
    Check ($response.StatusCode -eq 403) 'Cross-origin management writes are denied'
    $response = Invoke-WebRequest "$base/maintenance/actions-mtls?assetId=P-103" -SkipHttpErrorCheck
    Check ($response.StatusCode -eq 401) 'A missing certificate is denied'
    $download = Request "/v1/certificates/$($next.certificateId)/download" @{ format = 'pem'; includeChain = $true }
    Check ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($download.contentBase64)) -match 'BEGIN CERTIFICATE') 'Public certificate download works'
    $null = Request '/v1/demo/reset' @{}
    Check ((Request '/v1/demo/status').credentialIds.Count -eq 0) 'Reset forgets runtime keys'
    Check ((Request "/v1/certificates/$($next.certificateId)").status -eq 'retired') 'Reset retires remaining active runtime certificates'
    $response = Invoke-WebRequest "$base/v1/demo/call" -Method Post -ContentType 'application/json' -Body (@{ certificateId = $next.certificateId; assetId = 'P-103' } | ConvertTo-Json) -SkipHttpErrorCheck
    Check ($response.StatusCode -eq 404) 'A forgotten runtime key cannot be used'
}
catch {
    if (Test-Path (Join-Path $directory 'stderr.log')) { Get-Content (Join-Path $directory 'stderr.log') | Write-Host }
    throw
}
finally {
    if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    foreach ($name in $original.Keys) { [Environment]::SetEnvironmentVariable($name, $original[$name]) }
    Remove-Item -LiteralPath $directory -Recurse -Force
}
