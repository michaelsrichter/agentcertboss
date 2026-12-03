targetScope = 'resourceGroup'

param location string = 'centralus'
param foundryLocation string = 'eastus2'
param planName string = 'plan-certboss-personal-xdpj7n'
param existingVaultName string = 'kv-certboss-p-xdpj7nhm'
param portalName string = 'app-certagent-personal-xdpj7n'
param targetName string = 'app-certagent-target-xdpj7n'
param stateVaultName string = 'kv-certagent-xdpj7n'
param pkiAudience string
param tenantId string = tenant().tenantId
param deployerPrincipalId string
param hostedPrincipalId string = ''
param provisionHostedSecretRole bool = false
param hostedAgentVersion string = '1'
param sharedSessionId string
param pkiUrl string = 'https://app-certboss-personal-xdpj7n.azurewebsites.net'
param projectEndpoint string = 'https://certboss-personal-foundry.services.ai.azure.com/api/projects/certboss'
param modelDeployment string = 'gpt-4.1-mini'
param workspaceName string = 'log-certboss-personal-xdpj7n'
param appInsightsName string = 'appi-certboss-personal-xdpj7n'

var tags = { demo: 'true', owner: 'demo-operator', partner: 'none', 'cost-center': 'eps-ai-demos' }
var workloadId = '9155d9f7-1d04-456b-a92d-9be9e7664872'
var blueprintId = '03e793c6-eae3-40a5-b09b-43874bdc065c'
var audience = '4fa5a946-e230-467d-8715-250a2e351c5d'
var secretsUserRole = '4633458b-17de-408a-b874-0445c86b69e6'
var secretsOfficerRole = 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7'

resource plan 'Microsoft.Web/serverfarms@2023-12-01' existing = { name: planName }
resource passwordVault 'Microsoft.KeyVault/vaults@2023-07-01' existing = { name: existingVaultName }
resource passwordSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' existing = {
  parent: passwordVault
  name: 'shared-demo-password'
}
resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = { name: workspaceName }
resource insights 'Microsoft.Insights/components@2020-02-02' existing = { name: appInsightsName }
resource network 'Microsoft.Network/virtualNetworks@2024-05-01' existing = { name: 'vnet-certboss-personal-xdpj7n' }

resource portalIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-certagent-portal-xdpj7n'
  location: location
  tags: tags
}
resource targetIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-certagent-target-xdpj7n'
  location: location
  tags: tags
}
resource portalPasswordAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(passwordSecret.id, portalIdentity.id, secretsUserRole)
  scope: passwordSecret
  properties: {
    principalId: portalIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsUserRole)
  }
}

// Hosted Foundry cannot reach the existing private vault without extra network
// setup. This agent-only vault uses public HTTPS plus exact-secret Entra RBAC.
// The documented network gap does not expose a secret without authorization.
resource stateVault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: stateVaultName
  location: foundryLocation
  tags: tags
  properties: {
    tenantId: tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
    publicNetworkAccess: 'Enabled'
  }
}
resource deployerSecretAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(stateVault.id, deployerPrincipalId, secretsOfficerRole)
  scope: stateVault
  properties: {
    principalId: deployerPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsOfficerRole)
  }
}
resource agentSecret 'Microsoft.KeyVault/vaults/secrets@2023-07-01' existing = {
  parent: stateVault
  name: 'certificate-agent-state'
}
resource hostedSecretAccess 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(hostedPrincipalId) && provisionHostedSecretRole) {
  name: guid(agentSecret.id, hostedPrincipalId, secretsOfficerRole)
  scope: agentSecret
  properties: {
    principalId: hostedPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', secretsOfficerRole)
  }
}

var commonSettings = [
  { name: 'PORT', value: '8080' }
  { name: 'WEBSITES_PORT', value: '8080' }
  { name: 'WEBSITES_CONTAINER_START_TIME_LIMIT', value: '600' }
  { name: 'WEBSITES_ENABLE_APP_SERVICE_STORAGE', value: 'true' }
  { name: 'CERTAGENT_DATA_DIR', value: '/home/data/certagent' }
  { name: 'CERTAGENT_TENANT_ID', value: tenantId }
  { name: 'CERTAGENT_ID', value: workloadId }
  { name: 'CERTAGENT_BLUEPRINT_ID', value: blueprintId }
  { name: 'CERTAGENT_BLUEPRINT_OBJECT_ID', value: blueprintId }
  { name: 'CERTAGENT_API_AUDIENCE', value: audience }
  { name: 'CERTAGENT_PKI_AUDIENCE', value: pkiAudience }
  { name: 'CERTAGENT_PKI_URL', value: pkiUrl }
  { name: 'CERTAGENT_MAINTENANCE_URL', value: 'https://${targetName}.azurewebsites.net' }
  { name: 'CERTAGENT_VAULT_URL', value: stateVault.properties.vaultUri }
  { name: 'CERTAGENT_NAME', value: 'certificate-agent' }
  { name: 'CERTAGENT_VERSION', value: hostedAgentVersion }
  { name: 'CERTAGENT_SESSION_ID', value: sharedSessionId }
  { name: 'CERTAGENT_HOST_PRINCIPAL_ID', value: hostedPrincipalId }
  { name: 'AZURE_AI_PROJECT_ENDPOINT', value: projectEndpoint }
  { name: 'AZURE_AI_MODEL_DEPLOYMENT_NAME', value: modelDeployment }
  { name: 'CERTAGENT_WORKSPACE_RESOURCE_ID', value: workspace.id }
  { name: 'CERT_MONITOR_WORKSPACE_ID', value: workspace.properties.customerId }
  { name: 'CERT_MONITOR_ENABLED', value: '1' }
  { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: insights.properties.ConnectionString }
  { name: 'OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT', value: 'false' }
  { name: 'AZURE_TRACING_GEN_AI_CONTENT_RECORDING_ENABLED', value: 'false' }
]

resource portal 'Microsoft.Web/sites@2023-12-01' = {
  name: portalName
  location: location
  kind: 'app,linux'
  tags: tags
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${portalIdentity.id}': {} } }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientCertEnabled: false
    keyVaultReferenceIdentity: portalIdentity.id
    virtualNetworkSubnetId: '${network.id}/subnets/app-integration'
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      appCommandLine: 'dotnet /home/site/wwwroot/CertificateAgent.dll'
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      vnetRouteAllEnabled: true
      appSettings: concat(commonSettings, [
        { name: 'CERTAGENT_MODE', value: 'portal' }
        { name: 'AZURE_CLIENT_ID', value: portalIdentity.properties.clientId }
        { name: 'CERT_SHARED_PASSWORD', value: '@Microsoft.KeyVault(VaultName=${passwordVault.name};SecretName=shared-demo-password)' }
      ])
    }
  }
  dependsOn: [portalPasswordAccess]
}
resource target 'Microsoft.Web/sites@2023-12-01' = {
  name: targetName
  location: location
  kind: 'app,linux'
  tags: tags
  identity: { type: 'UserAssigned', userAssignedIdentities: { '${targetIdentity.id}': {} } }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    clientCertEnabled: true
    clientCertMode: 'Optional'
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      appCommandLine: 'dotnet /home/site/wwwroot/CertificateAgent.dll'
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      appSettings: concat(commonSettings, [
        { name: 'CERTAGENT_MODE', value: 'target' }
        { name: 'AZURE_CLIENT_ID', value: targetIdentity.properties.clientId }
      ])
    }
  }
}

resource portalDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'to-log-analytics'
  scope: portal
  properties: {
    workspaceId: workspace.id
    logAnalyticsDestinationType: 'Dedicated'
    logs: [ { category: 'AppServiceAuditLogs', enabled: true } ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}
resource targetDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'to-log-analytics'
  scope: target
  properties: {
    workspaceId: workspace.id
    logAnalyticsDestinationType: 'Dedicated'
    logs: [ { category: 'AppServiceAuditLogs', enabled: true } ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}
resource vaultDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'to-log-analytics'
  scope: stateVault
  properties: {
    workspaceId: workspace.id
    logs: [ { category: 'AuditEvent', enabled: true } ]
    metrics: [ { category: 'AllMetrics', enabled: true } ]
  }
}
output portalUrl string = 'https://${portal.properties.defaultHostName}'
output targetUrl string = 'https://${target.properties.defaultHostName}'
output stateVaultUrl string = stateVault.properties.vaultUri
output portalPrincipalId string = portalIdentity.properties.principalId
output targetPrincipalId string = targetIdentity.properties.principalId
output portalClientId string = portalIdentity.properties.clientId
output targetClientId string = targetIdentity.properties.clientId
