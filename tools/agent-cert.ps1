[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("bootstrap", "renew", "revoke", "inventory")]
    [string]$Command,

    [string]$ServiceUrl = "http://127.0.0.1:8088",
    [string]$AgentName,
    [string]$AgentIdentityId,
    [string]$BlueprintObjectId,
    [string]$SponsorAlias = "demo-sponsor",
    [string]$CertificateId,
    [ValidateSet("scheduled_rotation", "key_rotation", "policy_change")]
    [string]$RenewalReason = "scheduled_rotation",
    [ValidateSet("key_compromise", "cessation_of_operation", "superseded", "privilege_withdrawn", "test_cleanup")]
    [string]$RevocationReason = "test_cleanup"
)

$ErrorActionPreference = "Stop"

function Get-StateDirectory {
    $configuredPath = $env:CERT_STATE_DIR
    if ([string]::IsNullOrWhiteSpace($configuredPath)) {
        $basePath = $env:LOCALAPPDATA
        if ([string]::IsNullOrWhiteSpace($basePath)) {
            $basePath = Join-Path $HOME ".local\share"
        }
        $configuredPath = Join-Path $basePath "AgentCertBoss\client"
    }

    $resolved = [IO.Path]::GetFullPath($configuredPath)
    $repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
    $relative = [IO.Path]::GetRelativePath($repository, $resolved)
    if (-not $relative.StartsWith("..", [StringComparison]::Ordinal) -and
        -not [IO.Path]::IsPathRooted($relative)) {
        throw "CERT_STATE_DIR must be outside the repository so private keys cannot be committed."
    }

    [IO.Directory]::CreateDirectory($resolved) | Out-Null
    return $resolved
}

function Get-ServiceUri {
    $uri = [Uri]$ServiceUrl
    if (-not $uri.IsLoopback -or $uri.Scheme -notin @("http", "https")) {
        throw "The local certificate client only sends enrollment data to a loopback HTTP or HTTPS service."
    }
    return $uri
}

function Invoke-LocalApi {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [string]$Method = "GET",
        [object]$Body
    )

    $uri = [Uri]::new((Get-ServiceUri), $Path)
    $parameters = @{
        Uri = $uri
        Method = $Method
        Headers = @{ Accept = "application/json" }
        MaximumRedirection = 0
    }
    if ($null -ne $Body) {
        $parameters.ContentType = "application/json"
        $parameters.Body = $Body | ConvertTo-Json -Depth 10 -Compress
    }

    try {
        return Invoke-RestMethod @parameters
    }
    catch {
        $statusCode = $_.Exception.Response.StatusCode
        if ($statusCode) {
            throw "The local API returned HTTP $([int]$statusCode). Check the API error response and try again."
        }
        throw "Could not reach the local certificate API. Check ServiceUrl and confirm the service is running."
    }
}

function Read-State {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return [pscustomobject]@{ certificates = @() }
    }
    return Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
}

function Write-State {
    param(
        [string]$Path,
        [object]$State
    )

    $temporaryPath = "$Path.$([Guid]::NewGuid().ToString('N')).tmp"
    try {
        $json = $State | ConvertTo-Json -Depth 10
        [IO.File]::WriteAllText($temporaryPath, $json, [Text.UTF8Encoding]::new($false))
        Move-Item -LiteralPath $temporaryPath -Destination $Path -Force
    }
    finally {
        if (Test-Path -LiteralPath $temporaryPath) {
            Remove-Item -LiteralPath $temporaryPath
        }
    }
}

function New-AgentCsr {
    param([string]$Name)

    $rsa = [Security.Cryptography.RSA]::Create(2048)
    $subjectName = [Security.Cryptography.X509Certificates.X500DistinguishedName]::new("CN=$Name")
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new(
        $subjectName,
        $rsa,
        [Security.Cryptography.HashAlgorithmName]::SHA256,
        [Security.Cryptography.RSASignaturePadding]::Pkcs1
    )
    $sanBuilder = [Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
    $sanBuilder.AddUri([Uri]::new("agentid://$Name"))
    $request.CertificateExtensions.Add($sanBuilder.Build())
    return [pscustomobject]@{
        Key = $rsa
        Subject = $subjectName.Name
        CsrBase64 = [Convert]::ToBase64String($request.CreateSigningRequest())
        San = @("URI:agentid://$Name")
    }
}

function Get-EnrollmentContext {
    param(
        [string]$Mode,
        [object]$State
    )

    if ($Mode -eq "bootstrap") {
        foreach ($value in @($AgentName, $AgentIdentityId, $BlueprintObjectId, $SponsorAlias)) {
            if ([string]::IsNullOrWhiteSpace($value)) {
                throw "Bootstrap requires AgentName, AgentIdentityId, BlueprintObjectId, and SponsorAlias."
            }
        }
        if ($AgentName -notmatch "^[a-zA-Z0-9-]{1,128}$" -or $SponsorAlias.Contains("@")) {
            throw "Use a short agent name and a non-identifying sponsor alias."
        }
        return [pscustomobject]@{
            AgentName = $AgentName
            AgentIdentityId = $AgentIdentityId
            BlueprintObjectId = $BlueprintObjectId
            SponsorAlias = $SponsorAlias
        }
    }

    if ([string]::IsNullOrWhiteSpace($CertificateId)) {
        throw "Renew and revoke require CertificateId."
    }
    $old = $State.certificates | Where-Object { $_.certificateId -eq $CertificateId } | Select-Object -First 1
    if (-not $old) {
        throw "CertificateId was not found in the local state file."
    }
    return $old
}

$stateDirectory = Get-StateDirectory
$statePath = Join-Path $stateDirectory "agent-cert-state.json"
$state = Read-State -Path $statePath

if ($Command -eq "inventory") {
    $records = Invoke-LocalApi -Path "/v1/certificates"
    $records | Select-Object certificateId, status, thumbprintSha256, notAfter
    return
}

$context = Get-EnrollmentContext -Mode $Command -State $state
if ($Command -eq "revoke") {
    $result = Invoke-LocalApi -Path "/v1/certificates/$CertificateId/revoke" -Method "POST" -Body @{
        reason = $RevocationReason
    }
    $localRecord = $state.certificates | Where-Object { $_.certificateId -eq $CertificateId } | Select-Object -First 1
    if ($localRecord) {
        $localRecord.status = $result.status
        Write-State -Path $statePath -State $state
    }
    $result | Select-Object certificateId, status, thumbprintSha256
    return
}

$pfxPassword = $env:AGENT_CERT_PFX_PASSWORD
if ([string]::IsNullOrWhiteSpace($pfxPassword)) {
    throw "Set AGENT_CERT_PFX_PASSWORD before creating a local encrypted PFX."
}

$csr = New-AgentCsr -Name $context.AgentName
$newPfxPath = $null
try {
    if ($Command -eq "bootstrap") {
        $requestBody = @{
            csrBase64 = $csr.CsrBase64
            subject = $csr.Subject
            san = $csr.San
            agent = @{
                agentName = $context.AgentName
                agentIdentityId = $context.AgentIdentityId
                agentIdentityBlueprintId = $context.BlueprintObjectId
                sponsor = $context.SponsorAlias
            }
            policy = @{
                template = "EntraAgentClientAuth"
                keyType = "RSA"
                keyLength = 2048
                validityDays = 30
                exportablePrivateKey = $false
            }
            metadata = @{
                environment = "local-demo"
                workloadType = "FoundryAgent"
            }
        }
        $issued = Invoke-LocalApi -Path "/v1/certificates/enroll/csr" -Method "POST" -Body $requestBody
    }
    else {
        $issued = Invoke-LocalApi -Path "/v1/certificates/$CertificateId/renew" -Method "POST" -Body @{
            csrBase64 = $csr.CsrBase64
            subject = $csr.Subject
            san = $csr.San
            reason = $RenewalReason
        }
    }

    $certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPem(
        [string]$issued.certificatePem
    )
    $certificateWithKey = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::CopyWithPrivateKey(
        $certificate,
        $csr.Key
    )
    try {
        $newPfxPath = Join-Path $stateDirectory "$($issued.certificateId).pfx"
        $pfxBytes = $certificateWithKey.Export(
            [Security.Cryptography.X509Certificates.X509ContentType]::Pkcs12,
            $pfxPassword
        )
        [IO.File]::WriteAllBytes($newPfxPath, $pfxBytes)
    }
    finally {
        $certificateWithKey.Dispose()
        $certificate.Dispose()
    }

    $localEntry = [pscustomobject]@{
        certificateId = $issued.certificateId
        status = $issued.status
        agentName = $context.AgentName
        agentIdentityId = $context.AgentIdentityId
        blueprintObjectId = $context.BlueprintObjectId
        thumbprintSha1 = $issued.thumbprintSha1
        thumbprintSha256 = $issued.thumbprintSha256
        notAfter = $issued.notAfter
        pfxPath = $newPfxPath
    }
    $state.certificates = @($state.certificates) + $localEntry
    Write-State -Path $statePath -State $state
    $issued | Select-Object certificateId, status, thumbprintSha1, thumbprintSha256, notAfter
}
catch {
    if ($newPfxPath -and (Test-Path -LiteralPath $newPfxPath)) {
        Remove-Item -LiteralPath $newPfxPath
    }
    throw
}
finally {
    $csr.Key.Dispose()
}
