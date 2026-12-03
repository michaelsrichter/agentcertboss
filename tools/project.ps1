[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet("dev", "test", "lint", "deploy")]
    [string]$Command,
    [ValidateSet('issuer','agent')][string]$Component = 'issuer',
    [switch]$SkipWebBuild
)

$ErrorActionPreference = "Stop"
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$solution = Join-Path $repositoryRoot "backend\AgentCertBoss.sln"
$apiProject = Join-Path $repositoryRoot "backend\AgentCertBoss.Api\AgentCertBoss.Api.csproj"

Push-Location $repositoryRoot
try {
    switch ($Command) {
        "dev" {
            if (-not $SkipWebBuild) {
                node .\frontend\build.mjs
                if ($LASTEXITCODE -ne 0) { throw "The web build failed." }
            }
            if ($Component -eq 'agent') {
                $env:AZURE_DEV_USER_AGENT = 'microsoft_foundry_skill'
                $azd = if (Test-Path '.artifacts\azd-1.40.1\azd-windows-amd64.exe') { '.\.artifacts\azd-1.40.1\azd-windows-amd64.exe' } else { 'azd' }
                if (Test-Path '.artifacts\azd-personal-config\config.json') { $env:AZD_CONFIG_DIR = Join-Path $repositoryRoot '.artifacts\azd-personal-config' }
                & $azd ai agent run certificate-agent --no-client --port 8090
            } else {
                dotnet run --project $apiProject
            }
            if ($LASTEXITCODE -ne 0) {
                throw "The API stopped with exit code $LASTEXITCODE."
            }
        }
        "test" {
            Push-Location .\frontend
            try {
                npm run test:coverage
                if ($LASTEXITCODE -ne 0) { throw "The frontend coverage check failed." }
            }
            finally { Pop-Location }
            dotnet test $solution /p:CollectCoverage=true /p:Threshold=70 /p:ThresholdType=line
            if ($LASTEXITCODE -ne 0) {
                throw "The test or coverage check failed with exit code $LASTEXITCODE."
            }
        }
        "lint" {
            Push-Location .\frontend
            try {
                npm run lint
                if ($LASTEXITCODE -ne 0) { throw "The frontend syntax check failed." }
            }
            finally { Pop-Location }
            dotnet format $solution --verify-no-changes --no-restore
            if ($LASTEXITCODE -ne 0) {
                throw "The .NET format check failed with exit code $LASTEXITCODE."
            }
            python .\tools\validate-guidance.py
            if ($LASTEXITCODE -ne 0) {
                throw "The repository guidance check failed with exit code $LASTEXITCODE."
            }
        }
        "deploy" {
            & .\tools\deploy-split.ps1 -DeployHosted
        }
    }
}
finally {
    Pop-Location
}
