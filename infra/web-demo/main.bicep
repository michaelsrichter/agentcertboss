// Web demo hosting: one Linux App Service (single worker) running the .NET API.
// Resource-group scope. Created by tools/deploy-web.ps1, not by `azd`.
//
// Why App Service: the API keeps real mutual TLS (mTLS) on a loopback-only
// Kestrel port inside the container, and the demo calls it at 127.0.0.1:8443.
// The public front end of App Service ends TLS itself, so outside callers never
// reach that listener. The public HTTPS site uses app-owned shared-password
// sessions; visitors do not need an Entra account.
targetScope = 'resourceGroup'

@description('Short environment name used to build resource names.')
@minLength(2)
@maxLength(20)
param environmentName string

param location string = resourceGroup().location

@description('Tags on every resource (demo, owner, partner, cost-center).')
param tags object

@description('Tenant used for managed identity and Key Vault, not visitor sign-in.')
param tenantId string

@description('Object ID of the person running the deployment; gets Key Vault Secrets Officer so the script can store the CA password.')
param deployerPrincipalId string

@description('Optional operator IP ranges (CIDR). Empty means the site is reachable from the internet but still behind sign-in.')
param allowedOperatorCidrs array = []

@allowed(['B1', 'B2', 'P0v3'])
param skuName string = 'B1'

@description('Monthly budget alert (USD), NOT a spending cap. B1 has a fixed charge even when idle.')
param monthlyBudgetUsd int = 50

param budgetContactEmail string

param budgetStartDate string = utcNow('yyyy-MM-01')

@description('Turns on the synthetic runtime demo (CERT_DEMO_ENABLED). Off by default.')
param demoEnabled bool = false

@description('Verified Foundry deployment metadata supplied from ignored, subscription-scoped operator state.')
param foundry object = {}

@minValue(1)
@maxValue(1000)
param monthlyFoundryCalls int = 1000

var token = uniqueString(resourceGroup().id)
var appName = 'app-${environmentName}-${take(token, 6)}'
var kvName = 'kv-${take(environmentName, 10)}-${take(token, 8)}'
var caSecretName = 'cert-ca-password'
var sharedPasswordSecretName = 'shared-demo-password'
var dataDir = '/home/data/certboss'

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-${environmentName}-${take(token, 6)}'
  location: location
  tags: tags
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
    workspaceCapping: { dailyQuotaGb: json('0.05') }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'appi-${environmentName}-${take(token, 6)}'
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
    DisableLocalAuth: true
  }
}

// One identity reads the CA and shared access passwords from Key Vault.
resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${environmentName}-${take(token, 6)}'
  location: location
  tags: tags
}

module telemetryAccess 'monitor-access.bicep' = {
  name: 'request-monitor-access'
  params: {
    componentName: appInsights.name
    workspaceName: logAnalytics.name
    identityName: identity.name
  }
  dependsOn: [appInsights, logAnalytics, identity]
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: kvName
  location: location
  tags: tags
  properties: {
    tenantId: tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
    publicNetworkAccess: 'Disabled'
  }
}

var secretsUserRole = '4633458b-17de-408a-b874-0445c86b69e6'
var secretsOfficerRole = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

resource appSecretsUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, identity.id, secretsUserRole)
  scope: vault
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsUserRole)
  }
}

resource deployerSecretsOfficer 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, deployerPrincipalId, secretsOfficerRole)
  scope: vault
  properties: {
    principalId: deployerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsOfficerRole)
  }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: 'plan-${environmentName}-${take(token, 6)}'
  location: location
  tags: tags
  kind: 'linux'
  sku: { name: skuName, capacity: 1 }
  properties: { reserved: true }
}

var restrictions = [
  for (cidr, i) in allowedOperatorCidrs: {
    name: 'operator-${i}'
    action: 'Allow'
    priority: 100 + i
    ipAddress: cidr
  }
]

resource network 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: 'vnet-${environmentName}-${take(token, 6)}'
  location: location
  tags: tags
  properties: {
    addressSpace: { addressPrefixes: ['10.61.0.0/16'] }
    subnets: [
      {
        name: 'app-integration'
        properties: {
          addressPrefix: '10.61.0.0/26'
          delegations: [{
            name: 'web'
            properties: { serviceName: 'Microsoft.Web/serverFarms' }
          }]
        }
      }
      {
        name: 'private-endpoints'
        properties: {
          addressPrefix: '10.61.1.0/27'
          privateEndpointNetworkPolicies: 'Disabled'
        }
      }
    ]
  }
}

resource vaultDns 'Microsoft.Network/privateDnsZones@2020-06-01' = {
  name: 'privatelink.vaultcore.azure.net'
  location: 'global'
  tags: tags
}

resource vaultDnsLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2020-06-01' = {
  parent: vaultDns
  name: 'app-network'
  location: 'global'
  properties: {
    registrationEnabled: false
    virtualNetwork: { id: network.id }
  }
}

resource vaultEndpoint 'Microsoft.Network/privateEndpoints@2024-05-01' = {
  name: 'pe-${environmentName}-vault'
  location: location
  tags: tags
  properties: {
    subnet: { id: '${network.id}/subnets/private-endpoints' }
    privateLinkServiceConnections: [{
      name: 'vault'
      properties: {
        privateLinkServiceId: vault.id
        groupIds: ['vault']
      }
    }]
  }
}

resource vaultEndpointDns 'Microsoft.Network/privateEndpoints/privateDnsZoneGroups@2024-05-01' = {
  parent: vaultEndpoint
  name: 'vault'
  properties: {
    privateDnsZoneConfigs: [{
      name: 'vault'
      properties: { privateDnsZoneId: vaultDns.id }
    }]
  }
}

resource site 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  tags: tags
  kind: 'app,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientCertEnabled: false
    keyVaultReferenceIdentity: identity.id
    virtualNetworkSubnetId: '${network.id}/subnets/app-integration'
    siteConfig: {
      vnetRouteAllEnabled: true
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: true
      numberOfWorkers: 1
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      http20Enabled: true
      scmMinTlsVersion: '1.2'
      ipSecurityRestrictionsDefaultAction: empty(allowedOperatorCidrs) ? 'Allow' : 'Deny'
      scmIpSecurityRestrictionsUseMain: true
      ipSecurityRestrictions: restrictions
      appSettings: concat([
        { name: 'WEBSITES_PORT', value: '8080' }
        { name: 'WEBSITES_CONTAINER_START_TIME_LIMIT', value: '600' }
        { name: 'WEBSITES_ENABLE_APP_SERVICE_STORAGE', value: 'true' }
        { name: 'CERT_ACCESS_MODE', value: 'shared-password' }
        { name: 'CERT_LISTEN_ADDRESS', value: '0.0.0.0' }
        { name: 'CERT_HTTP_PORT', value: '8080' }
        { name: 'CERT_MTLS_PORT', value: '8443' }
        { name: 'CERT_DATA_DIR', value: dataDir }
        { name: 'CERT_DEMO_ENABLED', value: demoEnabled ? '1' : '0' }
        { name: 'CERT_CA_PASSWORD', value: '@Microsoft.KeyVault(VaultName=${vault.name};SecretName=${caSecretName})' }
        { name: 'CERT_SHARED_PASSWORD', value: '@Microsoft.KeyVault(VaultName=${vault.name};SecretName=${sharedPasswordSecretName})' }
        { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsights.properties.ConnectionString }
        { name: 'CERT_MONITOR_ENABLED', value: empty(foundry) ? '0' : '1' }
        { name: 'CERT_MONITOR_WORKSPACE_ID', value: logAnalytics.properties.customerId }
        { name: 'OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT', value: 'false' }
        { name: 'AZURE_TRACING_GEN_AI_CONTENT_RECORDING_ENABLED', value: 'false' }
      ], empty(foundry) ? [] : [
        { name: 'FOUNDRY_ENABLED', value: '1' }
        { name: 'FOUNDRY_PROJECT_ENDPOINT', value: foundry.projectEndpoint }
        { name: 'FOUNDRY_AGENT_NAME', value: foundry.agentName }
        { name: 'FOUNDRY_AGENT_VERSION', value: foundry.agentVersion }
        { name: 'FOUNDRY_MONTHLY_CALL_LIMIT', value: string(monthlyFoundryCalls) }
        { name: 'FOUNDRY_BLUEPRINT_ID', value: foundry.blueprintId }
        { name: 'FOUNDRY_REGISTRATION_BLOCKER', value: foundry.?registrationBlocker ?? '' }
        { name: 'FOUNDRY_CALLER_CLIENT_ID', value: identity.properties.clientId }
        { name: 'ENTRA_TENANT_ID', value: tenantId }
        { name: 'ENTRA_ALLOWED_AGENT_ID', value: foundry.agentIdentityId }
        { name: 'ENTRA_API_AUDIENCE', value: foundry.apiAudience }
      ])
    }
  }
  dependsOn: [appSecretsUser]
}

// Turn off basic-auth (user name and password) publishing; deployment uses Entra.
resource ftpPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: site
  name: 'ftp'
  properties: { allow: false }
}

resource scmPolicy 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2023-12-01' = {
  parent: site
  name: 'scm'
  properties: { allow: false }
}

// Authentication is enforced by the app; no visitor Entra registration is used.
resource auth 'Microsoft.Web/sites/config@2023-12-01' = {
  parent: site
  name: 'authsettingsV2'
  properties: {
    platform: { enabled: false }
  }
}

resource siteDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'to-log-analytics'
  scope: site
  properties: {
    workspaceId: logAnalytics.id
    logs: [
      { category: 'AppServiceHTTPLogs', enabled: false }
      { category: 'AppServiceConsoleLogs', enabled: false }
      { category: 'AppServiceAuthenticationLogs', enabled: false }
      { category: 'AppServiceAuditLogs', enabled: true }
    ]
    metrics: [{ category: 'AllMetrics', enabled: true }]
  }
}

resource vaultDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'to-log-analytics'
  scope: vault
  properties: {
    workspaceId: logAnalytics.id
    logs: [{ category: 'AuditEvent', enabled: true }]
  }
}

resource budget 'Microsoft.Consumption/budgets@2023-05-01' = {
  name: 'budget-${resourceGroup().name}'
  properties: {
    category: 'Cost'
    amount: monthlyBudgetUsd
    timeGrain: 'Monthly'
    timePeriod: { startDate: budgetStartDate }
    notifications: {
      actual_80pct: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 80
        thresholdType: 'Actual'
        contactEmails: [budgetContactEmail]
      }
      forecasted_100pct: {
        enabled: true
        operator: 'GreaterThan'
        threshold: 100
        thresholdType: 'Forecasted'
        contactEmails: [budgetContactEmail]
      }
    }
  }
}

output siteName string = site.name
output siteHostName string = site.properties.defaultHostName
output identityPrincipalId string = identity.properties.principalId
output identityClientId string = identity.properties.clientId
output keyVaultName string = vault.name
output caSecretName string = caSecretName
output sharedPasswordSecretName string = sharedPasswordSecretName
