// Resource-group-scoped guardrails: budget + observability. Add compute
// (Static Web Apps + Functions, Container Apps, etc.) and data services here
// once the demo's stack is chosen — see AGENTS.md / eps-demo-architecture.
//
// When you add the first Azure resource with data-plane RBAC (storage,
// Cosmos, AI Foundry, ...): add a `principalId` / `principalType` /
// `grantDeveloperAccess` param trio here and on main.bicep (wire from
// AZURE_PRINCIPAL_ID — already derived by infra/hooks/preprovision.*), plus a
// shared role-assignment module invoked once for the app's managed identity
// and once for the developer principal, so the two grants can never drift
// (eps-demo-architecture). Keep Private Link opt-in by default on whatever
// you add (docs/adr/0003-private-link-opt-in-by-default.md).
targetScope = 'resourceGroup'

@description('Location for all resources.')
param location string

@description('Tags applied to every resource (demo/owner/partner/cost-center + azd-env-name).')
param tags object

@description('Monthly budget (USD) for this resource group.')
param monthlyBudgetUsd int

@description('Email for budget + cost alerts.')
param budgetContactEmail string

@description('Start date for the budget period (first of month). Left as a param so it is computed once at first deploy, not recomputed (and invalidated) on every redeploy.')
param budgetStartDate string = utcNow('yyyy-MM-01')

var resourceToken = uniqueString(resourceGroup().id)
var appInsightsName = 'appi-${resourceToken}'
var logAnalyticsName = 'log-${resourceToken}'

// ------------------------------------------------------------------ Budget
// Cost guardrail per eps-demo-cost-security — wired up regardless of what
// else this demo needs.
resource budget 'Microsoft.Consumption/budgets@2023-05-01' = {
  name: 'budget-${resourceGroup().name}'
  properties: {
    category: 'Cost'
    amount: monthlyBudgetUsd
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: budgetStartDate
    }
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

// ------------------------------------------------------------ Observability
// App Insights + Log Analytics are compute-agnostic — point whatever compute
// gets added (Functions, Container Apps, App Service, ...) at these
// (eps-demo-repo-hygiene: "App Insights with PII scrubbed").
resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: logAnalyticsName
  location: location
  tags: tags
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  kind: 'web'
  tags: tags
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

// -------------------------------------------------------------- Dashboards
// Starter Azure Workbook (free). infra/dashboards/*.workbook.json is the one
// canonical source: export portal edits back into that file
// (eps-demo-observability). When you add Azure resources, also give each one a
// diagnostic setting that points at logAnalytics.
var workbookJson = replace(
  replace(loadTextContent('dashboards/demo-overview.workbook.json'), '__APP_INSIGHTS_ID__', appInsights.id),
  '__LOG_ANALYTICS_ID__',
  logAnalytics.id
)

resource overviewWorkbook 'Microsoft.Insights/workbooks@2023-06-01' = {
  name: guid(resourceGroup().id, 'demo-overview-workbook')
  location: location
  tags: tags
  kind: 'shared'
  properties: {
    displayName: 'Demo overview'
    category: 'workbook'
    sourceId: appInsights.id
    serializedData: workbookJson
    version: '1.0'
  }
}

output appInsightsConnectionString string = appInsights.properties.ConnectionString
output logAnalyticsWorkspaceId string = logAnalytics.id
output overviewWorkbookId string = overviewWorkbook.id
