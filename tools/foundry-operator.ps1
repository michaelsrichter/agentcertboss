[CmdletBinding()]
param(
  [ValidateSet('Bootstrap', 'Recover', 'Register', 'RetryRegister', 'GraphDiagnostics', 'Remove', 'Verify', 'Call', 'Rotate', 'Retire', 'Status')]
  [string]$Action = 'Status',
  [string]$CertificateId,
  [string]$SignerCertificateId,
  [ValidateSet('02ae23db-54a4-424b-9ea3-e21903a9211e', '5220f650-c4a2-4634-bac8-1a2d76b89d94', 'fd38bfe4-1b60-405d-bff9-020f3ff54d88')]
  [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
  [string]$EnvironmentName = 'certboss-personal'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$stateRoot = Join-Path $root 'infra\web-demo\.state'
$state = Get-Content (Join-Path $stateRoot "$EnvironmentName-$SubscriptionId.json") -Raw | ConvertFrom-Json
$foundry = Get-Content (Join-Path $stateRoot "foundry-$SubscriptionId.json") -Raw | ConvertFrom-Json
$account = az account show -o json --only-show-errors | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $account.id -ne $SubscriptionId -or
    $account.tenantId -ne $foundry.tenantId -or $state.subscriptionId -ne $SubscriptionId) {
  throw 'Select the matching approved subscription and tenant before running this helper.'
}
$hostName = $state.outputs.siteHostName.value
if ($hostName -notmatch '^app-[a-z0-9-]+\.azurewebsites\.net$') { throw 'Unexpected deployment hostname.' }
$password = Import-Clixml (Join-Path $stateRoot "$EnvironmentName-$SubscriptionId.password.xml")
$handler = [Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.BaseAddress = [Uri]"https://$hostName"
$client.Timeout = [TimeSpan]::FromSeconds(240)
function Request($method, $path, $body = $null) {
  $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($method), $path)
  if ($null -ne $body) {
    $request.Content = [Net.Http.StringContent]::new(($body | ConvertTo-Json -Depth 12), [Text.Encoding]::UTF8, 'application/json')
  }
  try {
    $response = $client.SendAsync($request).GetAwaiter().GetResult()
    try {
      $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
      if (-not $response.IsSuccessStatusCode) { throw "Demo HTTP $([int]$response.StatusCode): $text" }
      return $text | ConvertFrom-Json
    } finally { $response.Dispose() }
  } finally { $request.Dispose() }
}
try {
  $login = $client.GetAsync('/login').GetAwaiter().GetResult()
  try { $html = $login.Content.ReadAsStringAsync().GetAwaiter().GetResult() } finally { $login.Dispose() }
  $match = [regex]::Match($html, 'name="__RequestVerificationToken" value="([^"]+)"')
  if (-not $match.Success) { throw 'Demo sign-in form is unavailable.' }
  $fields = [Collections.Generic.Dictionary[string,string]]::new()
  $fields.Add('__RequestVerificationToken', [Net.WebUtility]::HtmlDecode($match.Groups[1].Value))
  $fields.Add('password', $password.GetNetworkCredential().Password)
  $form = [Net.Http.FormUrlEncodedContent]::new($fields)
  try { $loggedIn = $client.PostAsync('/login', $form).GetAwaiter().GetResult() } finally { $form.Dispose(); $fields.Clear(); $password = $null }
  try { if ([int]$loggedIn.StatusCode -ne 302) { throw "Demo password sign-in failed (HTTP $([int]$loggedIn.StatusCode)). Reload the form, check rate limits and the protected password handoff." } } finally { $loggedIn.Dispose() }
  $status = Request GET '/v1/foundry/status'
  if (-not $status.enabled -or $status.agentIdentityId -ne $foundry.agentIdentityId -or
      $status.agentIdentityBlueprintId -ne $foundry.blueprintId) { throw 'The deployed Foundry identity differs from operator state.' }
  switch ($Action) {
    'Status' {
      foreach ($credential in $status.credentials) {
        $record = Request GET "/v1/certificates/$($credential.certificateId)"
        $credential | Add-Member -NotePropertyName certificateStatus -NotePropertyValue $record.status
        $credential | Add-Member -NotePropertyName notAfter -NotePropertyValue $record.notAfter
      }
      $status | ConvertTo-Json -Depth 10
    }
    'Recover' {
      # The server refuses this while any certificate is active; recovery never writes Graph.
      $issued = Request POST '/v1/foundry/enroll' @{}
      [pscustomobject]@{
        certificateId = $issued.certificate.certificateId
        registration = $issued.credential.registration
        graphKeyId = $issued.credential.graphKeyId
        nextStep = 'Register this exact public key with the operator Register action, then Verify.'
      } | ConvertTo-Json
    }
    { $_ -in 'Bootstrap', 'Register', 'Remove' } {
      if ($Action -ne 'Bootstrap' -and -not $CertificateId) { throw 'Specify the exact CertificateId for operator reconciliation.' }
      if ($status.credentials.Count -eq 0) {
        if ($Action -ne 'Bootstrap') { throw 'No runtime credential exists to reconcile.' }
        $issued = Request POST '/v1/foundry/enroll' @{}
        $CertificateId = $issued.certificate.certificateId
      } elseif (-not $CertificateId) {
        $CertificateId = $status.credentials[0].certificateId
      }
      $public = Request GET "/v1/foundry/$CertificateId/public"
      if ($Action -eq 'Register' -and $public.credential.registration -ne 'pending-registration') {
        throw 'Register only reconciles an explicitly pending credential.'
      }
      if ($Action -eq 'Remove' -and ($public.credential.registration -ne 'removal-pending' -or
          $public.certificate.status -notin 'retired', 'revoked')) {
        throw 'Retire the exact credential locally before removing its Graph key.'
      }
      $token = az account get-access-token --resource-type ms-graph --query accessToken -o tsv --only-show-errors
      if ($LASTEXITCODE -ne 0) { throw 'Operator Graph authentication failed.' }
      try {
        $headers = @{ Authorization = "Bearer $token"; 'OData-Version' = '4.0' }
        $base = 'https://graph.microsoft.com/beta'
        $blueprint = Invoke-RestMethod "$base/applications/$($foundry.blueprintId)?`$select=id,appId,keyCredentials" -Headers $headers
        $identity = Invoke-RestMethod "$base/servicePrincipals/$($foundry.agentIdentityId)?`$select=id,agentIdentityBlueprintId" -Headers $headers
        if ($blueprint.'@odata.type' -ne '#microsoft.graph.agentIdentityBlueprint' -or
            $identity.'@odata.type' -ne '#microsoft.graph.agentIdentity' -or
            $identity.agentIdentityBlueprintId -ne $blueprint.appId) { throw 'Graph did not confirm the real Agent ID / parent blueprint relationship.' }
        $keys = @($blueprint.keyCredentials)
        $matching = @($keys | Where-Object keyId -eq $public.credential.graphKeyId)
        $remove = $Action -eq 'Remove'
        if (($remove -and $matching.Count -eq 1) -or (-not $remove -and $matching.Count -eq 0)) {
          if ($Action -eq 'Bootstrap' -and $keys.Count -ne 0) { throw 'Bootstrap will not overwrite existing blueprint certificates. Use Register with an exact pending certificate ID.' }
          if (@($keys | Where-Object { -not $_.key }).Count -ne 0) { throw 'Graph did not return every existing public key. Refusing to replace the credential collection.' }
          $expected = if ($remove) { @($keys | Where-Object keyId -ne $public.credential.graphKeyId) } else { @($keys) + @($public.publicKey) }
          if ($remove -and $expected.Count -eq 0) { throw 'Refusing to remove the last blueprint certificate. Verify a replacement first.' }
          if ($remove -and @($status.credentials | Where-Object {
                $_.certificateId -ne $CertificateId -and $_.registration -eq 'verified'
              }).Count -eq 0) { throw 'No verified runtime replacement exists.' }
          $patch = @{ keyCredentials = @($expected) } | ConvertTo-Json -Depth 8
          Invoke-RestMethod "$base/applications/$($foundry.blueprintId)" -Headers $headers -Method Patch -ContentType application/json -Body $patch
        } else {
          $expected = $keys
        }
        $confirmed = Invoke-RestMethod "$base/applications/$($foundry.blueprintId)?`$select=keyCredentials" -Headers $headers
        $key = @($confirmed.keyCredentials | Where-Object keyId -eq $public.credential.graphKeyId)
        if (@($confirmed.keyCredentials).Count -ne $expected.Count) { throw 'Graph credential count changed; reconcile concurrent operator changes.' }
        foreach ($preserved in $expected) {
          $readBack = @($confirmed.keyCredentials | Where-Object keyId -eq $preserved.keyId)
          if ($readBack.Count -ne 1 -or $readBack[0].key -ne $preserved.key) { throw 'Graph read-back did not preserve the expected public credentials.' }
        }
        if ($remove) {
          if ($key.Count -ne 0) { throw 'Graph still contains the retired public key.' }
          Write-Host "Graph confirmed removal of $CertificateId; all remaining public keys are preserved. Runtime removal-pending remains until its self-service reconciliation succeeds; this operator read-back is the removal evidence."
        } else {
          if ($key.Count -ne 1 -or $key[0].key -ne $public.publicKey.key) { throw 'Graph public-certificate read-back does not match the issued certificate.' }
          Write-Host "Graph confirmed real Agent ID, parent blueprint and public certificate $CertificateId. Run Verify after directory propagation."
        }
      } finally { $token = $null; $headers = $null }
    }
    default {
      if (-not $CertificateId) { throw 'Specify the exact CertificateId for this action.' }
      $result = switch ($Action) {
        'Verify' { Request POST "/v1/foundry/$CertificateId/verify" @{} }
        'Call' { Request POST '/v1/foundry/call' @{ certificateId = $CertificateId; assetId = 'P-103' } }
        'Rotate' { Request POST "/v1/foundry/$CertificateId/renew" @{} }
        'GraphDiagnostics' { Request POST "/v1/foundry/$CertificateId/graph-diagnostics" @{} }
        'RetryRegister' {
          if (-not $SignerCertificateId) { throw 'Specify the exact verified SignerCertificateId for registration proof.' }
          Request POST "/v1/foundry/$CertificateId/register" @{ signerCertificateId = $SignerCertificateId }
        }
        'Retire' { Request POST "/v1/certificates/$CertificateId/revoke" @{ reason = 'test_cleanup' } }
      }
      $result | ConvertTo-Json -Depth 14
    }
  }
} finally {
  $password = $null
  $client.Dispose()
  $handler.Dispose()
}
