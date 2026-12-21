// The hosting in one resource group: the API's web app on a free Linux plan, its database on the free tier, the
// telemetry workspace, the alert at half the database's free monthly allowance, a Key Vault holding one demonstration
// value the web app reads, and the page's Static Web App on the Free plan. Every id comes from main.bicepparam, which
// reads it from the environment at deploy time.
targetScope = 'resourceGroup'

@description('The name stem of every resource. The web app, the SQL server and the Key Vault, whose names are global, add a suffix unique to the resource group. At most 7 characters, so the vault\'s name, kv-<name>-<13-character suffix>, stays within its 24. deploy.yml finds the web app by the stem app-ppa-, so a copy that changes it changes deploy.yml too.')
@maxLength(7)
param name string = 'ppa'

@description('The Azure region of every resource but the page\'s Static Web App, which main.bicepparam sets. It has no default, so a deployment without that file cannot fall back to the resource group\'s region.')
param location string

@description('The Azure region of the page\'s Static Web App, which main.bicepparam sets, with no default for the same reason. Static Web Apps offers fewer regions than the other resources, and its region holds only the managed Functions, which the page does not use.')
param pageLocation string

// The hosting profile. 'free' is the App Service plan F1 and the free-tier database. 'paid' is the plan B1 and a Basic
// (DTU) database with no free allowance, for a period of steady use; it changes those two skus and nothing else.
// Setting it back to 'free' would not return the hosting to free, since an existing database cannot be made free: the
// way back would be a database move from the Basic database to a new free one, which is not built, since this profile
// is never applied. The database move that is built (db-move.yml) runs from the free tier to the free tier.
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

@secure()
@description('The address the alerts write to, the owner\'s. Secure, so a deployment\'s record keeps no copy of it.')
param alertEmail string

// The databases are two parameters, read from Azure before each deployment by the deploy and the database move
// workflows: the server's databases, and the one the web app's connection setting names. A deployment therefore
// declares every database that exists and keeps the app on the one it uses, so a deploy after a database move stays
// on the moved-to database. The move adds its new database to the first list, then switches the second.
@description('The free-tier databases that exist on the SQL server, each declared on the free tier so a deployment keeps it. A database the list lacks, one of another tier among them, is not deleted: the deployment is incremental. The first deployment names the one it creates.')
param databaseNames array

@description('The database the web app uses, its connection setting\'s Database. Declared even when databaseNames lacks it.')
@minLength(1)
@maxLength(128)
param appDatabaseName string

// Every name is known before the deployment runs, so a preview can show every resource, on a new resource group too.
// Three values come from another module's output, which a preview shows as not yet known: the Application Insights
// connection string, a secure output of the observability module, which the web app waits for; the page's host name,
// which Azure assigns when it creates the Static Web App and the web app's CORS origin is built from, so the web app
// waits for the page too; and the web app's identity, its principal id, which the vault module waits for to give it
// the vault's read role.
var suffix = uniqueString(resourceGroup().id)
var sqlServerName = 'sql-${name}-${suffix}'
var siteName = 'app-${name}-${suffix}'
// A vault's name is global too, of 3 to 24 characters: 'kv-', the stem, '-' and the 13-character suffix, 20 for 'ppa'.
var vaultName = 'kv-${name}-${suffix}'
var demoSecretName = 'demo-value'

module observability 'modules/observability.bicep' = {
  name: 'observability'
  params: {
    workspaceName: 'log-${name}'
    appInsightsName: 'appi-${name}'
    location: location
  }
}

module sql 'modules/sql.bicep' = {
  name: 'sql'
  params: {
    serverName: sqlServerName
    databaseNames: databaseNames
    appDatabaseName: appDatabaseName
    location: location
    profile: profile
    adminGroupId: sqlAdminGroupId
    adminGroupName: sqlAdminGroupName
  }
}

module page 'modules/page.bicep' = {
  name: 'page'
  params: {
    pageName: 'stapp-${name}'
    location: pageLocation
  }
}

module app 'modules/app.bicep' = {
  name: 'app'
  params: {
    planName: 'plan-${name}'
    siteName: siteName
    location: location
    profile: profile
    image: image
    sqlServerFqdn: '${sqlServerName}${environment().suffixes.sqlServerHostname}'
    databaseName: appDatabaseName
    appInsightsConnectionString: observability.outputs.appInsightsConnectionString
    keyVaultName: vaultName
    demoSecretName: demoSecretName
    pageOrigin: 'https://${page.outputs.hostName}'
  }
}

// The vault waits for the web app, whose identity it lets read the value. The app's reference to it is built from
// names alone, so the app does not wait for the vault: at the first deployment the app starts before its role exists,
// and the deploy workflow asks App Service to resolve the reference again afterwards.
module keyVault 'modules/keyvault.bicep' = {
  name: 'keyvault'
  params: {
    vaultName: vaultName
    location: location
    secretName: demoSecretName
    appName: siteName
    appPrincipalId: app.outputs.principalId
  }
}

// The alert watches the database the app uses; a database move's switch moves it with the app. The database's id is
// built from its names, known before the deployment runs, so the preview shows the alert's scope; the module waits for
// the database itself.
module alerts 'modules/alerts.bicep' = {
  name: 'alerts'
  params: {
    name: name
    databaseId: resourceId('Microsoft.Sql/servers/databases', sqlServerName, appDatabaseName)
    profile: profile
    alertEmail: alertEmail
  }
  dependsOn: [
    sql
  ]
}

@description('The web app\'s default host name.')
output appHostName string = app.outputs.hostName

@description('The SQL server\'s name.')
output sqlServerName string = sqlServerName

@description('The name of the database the web app uses.')
output databaseName string = appDatabaseName

@description('The principal id of the web app\'s system-assigned identity, which the deploy workflow makes a database user in a later step; this template creates no database user.')
output appPrincipalId string = app.outputs.principalId

@description('The page\'s Static Web App\'s default host name, the page\'s origin without https://.')
output pageHostName string = page.outputs.hostName

@description('The page\'s Static Web App\'s name, which the deploy workflow reads the deployment token of.')
output pageName string = page.outputs.name
