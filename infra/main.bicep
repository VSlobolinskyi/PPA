// The API's hosting in one resource group: the web app on a free Linux plan, its database on the free tier, and the
// telemetry workspace. Every id comes from main.bicepparam, which reads it from the environment at deploy time.
targetScope = 'resourceGroup'

@description('The name stem of every resource. The web app and the SQL server, whose names are global, add a suffix unique to the resource group.')
param name string = 'ppa'

@description('The Azure region of every resource, which main.bicepparam sets. It has no default, so a deployment without that file cannot fall back to the resource group\'s region.')
param location string

// The hosting profile. 'free' is the App Service plan F1 and the free-tier database. 'paid' is the plan B1 and a Basic
// (DTU) database with no free allowance, for a period of steady use; it changes those two skus and nothing else.
// Setting it back to 'free' is not how the hosting returns to free: that is a database move (a new free-tier database,
// the schema from the migrations, the data copied across, the app switched over and the old database retired).
@description('The hosting profile: free (F1 plan, free-tier database) or paid (B1 plan, Basic database).')
@allowed([
  'free'
  'paid'
])
param profile string = 'free'

@description('The container image by digest, ghcr.io/<owner>/<name>@sha256:<64 hex digits>. A preview may pass a placeholder of that shape before an image exists.')
param image string

@description('The object id of the Microsoft Entra group that administers the SQL server.')
param sqlAdminGroupId string

@description('The display name of that Microsoft Entra group.')
param sqlAdminGroupName string

// Every name is known before the deployment runs, so no module waits on another's output and a preview can show
// every resource. The web app alone waits, for the Application Insights component whose connection string it is given.
var suffix = uniqueString(resourceGroup().id)
var sqlServerName = 'sql-${name}-${suffix}'
var databaseName = 'sqldb-${name}'
var appInsightsName = 'appi-${name}'

module observability 'modules/observability.bicep' = {
  name: 'observability'
  params: {
    workspaceName: 'log-${name}'
    appInsightsName: appInsightsName
    location: location
  }
}

// The component the observability module creates, read here for its connection string, which goes to the web app as
// a secure value rather than as a module output kept in the deployment's record.
resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: appInsightsName
}

module sql 'modules/sql.bicep' = {
  name: 'sql'
  params: {
    serverName: sqlServerName
    databaseName: databaseName
    location: location
    profile: profile
    adminGroupId: sqlAdminGroupId
    adminGroupName: sqlAdminGroupName
  }
}

module app 'modules/app.bicep' = {
  name: 'app'
  params: {
    planName: 'plan-${name}'
    siteName: 'app-${name}-${suffix}'
    location: location
    profile: profile
    image: image
    sqlServerFqdn: '${sqlServerName}${environment().suffixes.sqlServerHostname}'
    databaseName: databaseName
    appInsightsConnectionString: appInsights.properties.ConnectionString
  }
  dependsOn: [
    observability
  ]
}

@description('The web app\'s default host name.')
output appHostName string = app.outputs.hostName

@description('The SQL server\'s name.')
output sqlServerName string = sqlServerName

@description('The settlement database\'s name.')
output databaseName string = databaseName

@description('The principal id of the web app\'s system-assigned identity, which the deploy workflow makes a database user in a later step; this template creates no database user.')
output appPrincipalId string = app.outputs.principalId
