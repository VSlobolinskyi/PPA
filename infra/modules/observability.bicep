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

// One saved query, under the workspace's saved searches: each route's requests per hour over the last 24 whole hours,
// with how many failed and the 95th-percentile duration. The hour under way is left out, and the last hour is taken
// only 10 minutes after it ends, since requests reach the workspace a few minutes late; one that arrives later still is
// missing from its hour until it lands. AppRequests is the table workspace-based Application Insights writes requests to; a route is named by its
// template (GET /t/{key}/customers), so each tenant's requests count together. The health check's requests are not
// traced, so they do not appear.
resource requestsPerRoute 'Microsoft.OperationalInsights/workspaces/savedSearches@2023-09-01' = {
  parent: workspace
  name: 'requests-per-route-hourly'
  properties: {
    category: 'API requests'
    displayName: 'Requests per route per hour, the last 24 whole hours: count, failures, p95 duration'
    version: 2
    query: '''
AppRequests
| where TimeGenerated >= bin(now() - 10m, 1h) - 24h and TimeGenerated < bin(now() - 10m, 1h)
| summarize Requests = count(), Failures = countif(Success == false), P95DurationMs = round(percentile(DurationMs, 95), 1)
    by Route = Name, Hour = bin(TimeGenerated, 1h)
| order by Hour desc, Route asc
'''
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

// Secure, so the deployment's record of its outputs keeps no copy; the web app reads it as an app setting.
@description('The connection string the API sends its telemetry to Application Insights with.')
@secure()
output appInsightsConnectionString string = appInsights.properties.ConnectionString
