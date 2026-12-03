[CmdletBinding()]
param(
    [ValidateSet('Status','Enroll','Register','Verify','Rotate','Retire','Run')]
    [string]$Action = 'Status',
    [string]$CertificateId,
    [ValidateSet('both','token','mtls')][string]$Flow = 'both',
    [string]$BaseUrl = 'https://app-certagent-personal-xdpj7n.azurewebsites.net'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$passwordPath = Join-Path $root 'infra\web-demo\.state\certboss-personal-fd38bfe4-1b60-405d-bff9-020f3ff54d88.password.xml'
$credential = Import-Clixml $passwordPath
$handler = [Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.BaseAddress = [Uri]$BaseUrl
$client.Timeout = [TimeSpan]::FromMinutes(5)
try {
    $html = $client.GetStringAsync('/login').GetAwaiter().GetResult()
    $match = [regex]::Match($html, 'name="__RequestVerificationToken" value="([^"]+)"')
    if (-not $match.Success) { throw 'The separate agent sign-in form is not ready.' }
    $fields = [Collections.Generic.Dictionary[string,string]]::new()
    $fields.Add('__RequestVerificationToken',[Net.WebUtility]::HtmlDecode($match.Groups[1].Value))
    $fields.Add('password',$credential.GetNetworkCredential().Password)
    $login = $client.PostAsync('/login',[Net.Http.FormUrlEncodedContent]::new($fields)).GetAwaiter().GetResult()
    $fields.Clear();$credential=$null
    if ([int]$login.StatusCode -ne 302) { throw 'The agent portal rejected sign-in.' }
    $path = switch ($Action) {
        'Status' { '/v1/agent/status' }
        'Enroll' { '/v1/agent/enroll' }
        'Register' { "/v1/agent/$CertificateId/register" }
        'Verify' { "/v1/agent/$CertificateId/verify" }
        'Rotate' { "/v1/agent/$CertificateId/renew" }
        'Retire' { "/v1/agent/$CertificateId/retire" }
        'Run' { '/v1/agent/run' }
    }
    if ($Action -notin 'Status','Enroll' -and $CertificateId -notmatch '^cert_[a-f0-9]{32}$') { throw 'Pass the exact certificate ID.' }
    $request = [Net.Http.HttpRequestMessage]::new($(if ($Action -eq 'Status') { [Net.Http.HttpMethod]::Get } else { [Net.Http.HttpMethod]::Post }),$path)
    if ($Action -ne 'Status') {
        $body = if ($Action -eq 'Run') { @{certificateId=$CertificateId;assetId='P-103';flow=$Flow} } else { @{} }
        $request.Content = [Net.Http.StringContent]::new(($body|ConvertTo-Json),[Text.Encoding]::UTF8,'application/json')
    }
    $response = $client.SendAsync($request).GetAwaiter().GetResult()
    $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    if (-not $response.IsSuccessStatusCode) { throw "Agent portal HTTP $([int]$response.StatusCode): $text" }
    $text
} finally {
    $credential=$null
    $client.Dispose()
    $handler.Dispose()
}
