$ErrorActionPreference = 'Stop'
$file = Join-Path (Split-Path $PSScriptRoot -Parent) 'deploy-split.ps1'
$tokens=$null; $errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($file,[ref]$tokens,[ref]$errors)
if ($errors) { throw 'Deployment script does not parse.' }
$definition=$ast.Find({param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Wait-ConfirmedDeployment'},$true)
if (-not $definition) { throw 'The real deployment read-back function is missing.' }
Invoke-Expression $definition.Extent.Text
$SubscriptionId='00000000-0000-0000-0000-000000000001'
$script:responses=[Collections.Generic.Queue[object]]::new()
$script:reads=0
function az { $global:LASTEXITCODE=0; 'local-test-token' }
function Start-Sleep { param([int]$Seconds) }
function Invoke-WebRequest {
    param($Uri,$Headers,[switch]$SkipHttpErrorCheck,$TimeoutSec)
    $script:reads++
    if ($script:responses.Count -eq 0) { throw 'Unexpected extra read or mutation in the deployment poll.' }
    return $script:responses.Dequeue()
}
function Receipt([int]$Status,[bool]$Complete) {
    [PSCustomObject]@{id='11111111-1111-1111-1111-111111111111';status=$Status;complete=$Complete}
}
function MustFail([scriptblock]$Action,[string]$Message) {
    $failed=$false
    try { & $Action } catch { $failed=$_.Exception.Message.Contains($Message) }
    if (-not $failed) { throw "Expected an explicit failure containing: $Message" }
}
Wait-ConfirmedDeployment 'test-site' (Receipt 4 $true)
if ($script:reads -ne 0) { throw 'Confirmed completion should not poll again.' }
MustFail { Wait-ConfirmedDeployment 'test-site' ([PSCustomObject]@{id='unknown';status=4;complete=$true}) } 'exact deployment ID'
MustFail { Wait-ConfirmedDeployment 'test-site' (Receipt 3 $true) } 'failed deployment'
$script:responses.Enqueue([PSCustomObject]@{StatusCode=504;Content='Gateway timeout'})
$script:responses.Enqueue([PSCustomObject]@{StatusCode=200;Content=((Receipt 4 $true)|ConvertTo-Json)})
Wait-ConfirmedDeployment 'test-site' (Receipt 2 $false)
if ($script:reads -ne 2) { throw 'A transient gateway timeout must retry only the exact read.' }
$script:responses.Enqueue([PSCustomObject]@{StatusCode=403;Content='Denied'})
MustFail { Wait-ConfirmedDeployment 'test-site' (Receipt 2 $false) } 'HTTP 403'
$script:responses.Enqueue([PSCustomObject]@{StatusCode=200;Content=((Receipt 4 $true)|ConvertTo-Json)})
Wait-ConfirmedDeployment 'test-site' ([PSCustomObject]@{location='https://test-site.scm.azurewebsites.net/api/deployments/11111111-1111-1111-1111-111111111111';status=0;complete=$false})
MustFail { Wait-ConfirmedDeployment 'test-site' ([PSCustomObject]@{location='https://other.invalid/api/deployments/latest';status=0;complete=$false}) } 'trusted status location'
MustFail { Wait-ConfirmedDeployment 'test-site' ([PSCustomObject]@{location='http://test-site.scm.azurewebsites.net/api/deployments/latest';status=0;complete=$false}) } 'trusted status location'
Write-Output 'Deployment read-back tests passed: confirmed, pending, transient gateway timeout, failure, unknown ID, and authorization denial.'
