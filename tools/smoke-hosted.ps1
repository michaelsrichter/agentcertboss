[CmdletBinding()]
param(
  [ValidateSet('02ae23db-54a4-424b-9ea3-e21903a9211e', '5220f650-c4a2-4634-bac8-1a2d76b89d94', 'fd38bfe4-1b60-405d-bff9-020f3ff54d88')]
  [string]$SubscriptionId = 'fd38bfe4-1b60-405d-bff9-020f3ff54d88',
  [string]$EnvironmentName = 'certboss-personal'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$stateRoot = Join-Path $root 'infra\web-demo\.state'
$state = Get-Content (Join-Path $stateRoot "$EnvironmentName-$SubscriptionId.json") -Raw | ConvertFrom-Json
if ($state.subscriptionId -ne $SubscriptionId) { throw 'Deployment state subscription mismatch.' }
$hostName = $state.outputs.siteHostName.value
if ($hostName -notmatch '^app-[a-z0-9-]+\.azurewebsites\.net$') { throw 'Unexpected deployment hostname.' }
$credential = Import-Clixml (Join-Path $stateRoot "$EnvironmentName-$SubscriptionId.password.xml")
$handler = [Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.BaseAddress = [Uri]"https://$hostName"
$client.Timeout = [TimeSpan]::FromSeconds(45)
$issued = [Collections.Generic.List[string]]::new()
function Request($method, $path, $content = $null) {
  $request = [Net.Http.HttpRequestMessage]::new([Net.Http.HttpMethod]::new($method), $path)
  $request.Content = $content
  try {
    $response = $client.SendAsync($request).GetAwaiter().GetResult()
    try {
      return @{ Status = [int]$response.StatusCode; Body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult() }
    } finally { $response.Dispose() }
  } finally { $request.Dispose() }
}
function Json($value) { [Net.Http.StringContent]::new(($value | ConvertTo-Json -Depth 5), [Text.Encoding]::UTF8, 'application/json') }
function Form($token, $password) {
  $fields = [Collections.Generic.Dictionary[string,string]]::new()
  $fields.Add('__RequestVerificationToken', $token)
  $fields.Add('password', $password)
  return [Net.Http.FormUrlEncodedContent]::new($fields)
}
function Assert-Status($response, $status, $label) {
  if ($response.Status -ne $status) { throw "$label returned HTTP $($response.Status), expected $status." }
  Write-Host "$label -> HTTP $status"
}
function Token($html) {
  $match = [regex]::Match($html, 'name="__RequestVerificationToken" value="([^"]+)"')
  if (-not $match.Success) { throw 'Antiforgery field missing.' }
  return [Net.WebUtility]::HtmlDecode($match.Groups[1].Value)
}
try {
  Assert-Status (Request GET '/') 302 'Anonymous web view'
  Assert-Status (Request GET '/v1/certificates') 401 'Anonymous inventory'
  Assert-Status (Request GET '/v1/foundry/status') 401 'Anonymous Foundry management'
  Assert-Status (Request GET '/reference/docs/code-tour.html') 302 'Anonymous HTML documentation'
  $login = Request GET '/login'
  Assert-Status $login 200 'Public password form'
  $token = Token $login.Body
  Assert-Status (Request POST '/login' (Form $token 'incorrect-test-password')) 401 'Incorrect password'
  Assert-Status (Request POST '/login' (Form $token $credential.GetNetworkCredential().Password)) 302 'Correct shared password'
  foreach ($path in @('/', '/agent', '/foundry', '/status', '/about', '/reference', '/reference/known-issues.txt', '/reference/docs/architecture/diagram.html', '/reference/docs/architecture/foundry-benefits.html', '/reference/docs/code-tour.html', '/reference/docs/cost/README.html', '/health')) {
    Assert-Status (Request GET $path) 200 "Authenticated $path"
  }
  $documentation = Request GET '/reference/web-demo.txt'
  if ($documentation.Status -ne 200 -or $documentation.Body -notmatch 'personal cloud journey includes real Foundry certificate authentication') {
    throw 'Current personal deployment documentation is not published.'
  }
  $enroll = Request POST '/v1/demo/enroll' (Json @{})
  Assert-Status $enroll 200 'Hosted enrollment'
  $first = $enroll.Body | ConvertFrom-Json
  $issued.Add($first.certificateId)
  $call = Request POST '/v1/demo/call' (Json @{ certificateId=$first.certificateId; assetId='P-103' })
  Assert-Status $call 200 'Hosted call request'
  $allowed = $call.Body | ConvertFrom-Json
  if ($allowed.statusCode -ne 200 -or $allowed.transport -ne 'real-mtls') { throw 'Real hosted mTLS did not allow the active certificate.' }
  Write-Host 'Real hosted mTLS -> HTTP 200'
  $renew = Request POST "/v1/demo/$($first.certificateId)/renew" (Json @{})
  Assert-Status $renew 200 'Hosted rotation'
  $replacement = $renew.Body | ConvertFrom-Json
  $issued.Add($replacement.certificateId)
  foreach ($id in $issued) {
    $overlap = Request POST '/v1/demo/call' (Json @{ certificateId=$id; assetId='P-103' })
    if ($overlap.Status -ne 200 -or ($overlap.Body | ConvertFrom-Json).statusCode -ne 200) { throw 'Hosted rotation overlap failed.' }
  }
  Assert-Status (Request POST "/v1/certificates/$($first.certificateId)/revoke" (Json @{reason='test_cleanup'})) 200 'Retirement'
  $denied = Request POST '/v1/demo/call' (Json @{certificateId=$first.certificateId; assetId='P-103'})
  if ($denied.Status -ne 200 -or ($denied.Body | ConvertFrom-Json).statusCode -ne 403) { throw 'Retired certificate was not denied over hosted mTLS.' }
  Write-Host 'Retired hosted mTLS certificate -> HTTP 403'
  $issued.Remove($first.certificateId) | Out-Null
  foreach ($id in $issued) {
    Assert-Status (Request POST "/v1/certificates/$id/revoke" (Json @{reason='test_cleanup'})) 200 'Smoke credential cleanup'
  }
  $issued.Clear()
  $logout = Request GET '/logout'
  Assert-Status (Request POST '/logout' (Form (Token $logout.Body) '')) 302 'Sign out'
  Assert-Status (Request GET '/v1/certificates') 401 'Inventory after sign out'
  Write-Host 'Hosted password and real-mTLS lifecycle smoke passed. No passwords were printed.'
} finally {
  foreach ($id in $issued) {
    $cleanup = Request POST "/v1/certificates/$id/revoke" (Json @{reason='test_cleanup'})
    if ($cleanup.Status -ne 200) { Write-Warning "Cleanup for smoke credential $id returned HTTP $($cleanup.Status)." }
  }
  $credential = $null
  $client.Dispose()
  $handler.Dispose()
}
