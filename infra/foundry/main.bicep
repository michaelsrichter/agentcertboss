targetScope = 'resourceGroup'

param accountName string
param projectName string = 'certboss'
param location string = 'eastus2'
param operatorPrincipalId string
param webPrincipalId string

resource account 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = {
  name: accountName
}

resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' = {
  parent: account
  name: projectName
  location: location
  identity: { type: 'SystemAssigned' }
  properties: {
    displayName: 'Certificate lifecycle demo'
    description: 'Synthetic maintenance agent with certificate-governed Entra Agent ID.'
  }
}

// Foundry User grants data-plane use, not permission to change sibling projects.
var foundryUserRole = '53ca6127-db72-4b80-b1b0-d745d6d5456d'
resource operatorRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(project.id, operatorPrincipalId, foundryUserRole)
  scope: project
  properties: {
    principalId: operatorPrincipalId
    principalType: 'User'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', foundryUserRole)
  }
}

resource webRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(project.id, webPrincipalId, foundryUserRole)
  scope: project
  properties: {
    principalId: webPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', foundryUserRole)
  }
}

output projectId string = project.id
output projectEndpoint string = project.properties.endpoints['AI Foundry API']
