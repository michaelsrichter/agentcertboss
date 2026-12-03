[CmdletBinding()]
param(
    [ValidateSet('02ae23db-54a4-424b-9ea3-e21903a9211e', '5220f650-c4a2-4634-bac8-1a2d76b89d94')]
    [string]$SubscriptionId = '02ae23db-54a4-424b-9ea3-e21903a9211e',
    [string]$ResourceGroup = 'rg-certboss-web',
    [string[]]$Regions = @(
        'eastus2', 'centralus', 'eastus', 'westus2', 'southcentralus',
        'canadacentral', 'australiaeast', 'southeastasia', 'japaneast',
        'westus3', 'uksouth', 'swedencentral', 'germanywestcentral',
        'koreacentral', 'centralindia', 'brazilsouth', 'southafricanorth'
    )
)

$ErrorActionPreference = 'Stop'
$templateFile = [IO.Path]::GetTempFileName()
try {
    foreach ($region in $Regions) {
        $template = @{
            '$schema' = 'https://schema.management.azure.com/schemas/2019-04-01/deploymentTemplate.json#'
            contentVersion = '1.0.0.0'
            resources = @(@{
                type = 'Microsoft.Web/serverfarms'
                apiVersion = '2023-12-01'
                name = 'certboss-region-capacity-check'
                location = $region
                kind = 'linux'
                sku = @{ name = 'B1'; capacity = 1 }
                properties = @{ reserved = $true }
            })
        }
        [IO.File]::WriteAllText($templateFile, ($template | ConvertTo-Json -Depth 10))
        Write-Host "Checking Linux B1 in $region (validation only)..."
        $result = & az deployment group validate --subscription $SubscriptionId --resource-group $ResourceGroup `
            --name "certboss-capacity-$region" --template-file $templateFile --only-show-errors -o json 2>&1
        if ($LASTEXITCODE -eq 0) {
            Write-Host "Linux B1 validation succeeded in $region. No resources were created."
            return $region
        }
        $detail = $result | Out-String
        if ($detail -match 'SubscriptionIsOverQuotaForSku|RequestDisallowedByAzure|SkuNotAvailable|LocationNotAvailableForResourceType') {
            Write-Host "Unavailable: $region - $($Matches[0])"
        }
        else {
            throw "Region validation failed for a reason other than regional capacity: $detail"
        }
    }
    throw 'No checked region accepted Linux B1. No resources were created.'
}
finally {
    Remove-Item -LiteralPath $templateFile -Force
}
