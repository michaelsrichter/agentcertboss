targetScope = 'resourceGroup'

// This refactor reuses the already running Foundry account and model. The web
// sites and key storage are managed by ../web-demo/split-apps.bicep instead.
param accountName string = 'certboss-personal-foundry'
param projectName string = 'certboss'

resource account 'Microsoft.CognitiveServices/accounts@2025-06-01' existing = { name: accountName }
resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' existing = {
  parent: account
  name: projectName
}
output AZURE_AI_PROJECT_ID string = project.id
output AZURE_AI_PROJECT_ENDPOINT string = project.properties.endpoints['AI Foundry API']
