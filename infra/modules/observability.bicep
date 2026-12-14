// Log Analytics and the workspace-based Application Insights that writes to it.

@description('The Log Analytics workspace\'s name.')
param workspaceName string

@description('The Application Insights component\'s name.')
param appInsightsName string

@description('The Azure region of both resources.')
param location string

// The first 5 GB a month that a workspace ingests cost nothing. A daily cap of 0.16 GB keeps a 31-day month at
// 4.96 GB at most, inside that allowance: past the cap the workspace stops collecting until the next day.
var dailyQuotaGb = '0.16'

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: workspaceName
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
    workspaceCapping: {
      dailyQuotaGb: json(dailyQuotaGb)
    }
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: appInsightsName
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: workspace.id
  }
}
