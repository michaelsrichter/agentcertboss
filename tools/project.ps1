[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet("dev", "test", "lint", "deploy")]
    [string]$Command
)

$ErrorActionPreference = "Stop"
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$solution = Join-Path $repositoryRoot "backend\AgentCertBoss.sln"
$apiProject = Join-Path $repositoryRoot "backend\AgentCertBoss.Api\AgentCertBoss.Api.csproj"

Push-Location $repositoryRoot
try {
    switch ($Command) {
        "dev" {
            node .\frontend\build.mjs
            if ($LASTEXITCODE -ne 0) { throw "The web build failed." }
            dotnet run --project $apiProject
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
            & .\tools\deploy-web.ps1 -EnableDemo
        }
    }
}
finally {
    Pop-Location
}
