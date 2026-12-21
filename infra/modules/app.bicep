// The Linux App Service plan and the web app that runs the API's container.

@description('The App Service plan\'s name.')
param planName string

@description('The web app\'s name, unique across Azure.')
param siteName string

@description('The Azure region of the plan and the web app.')
param location string

@description('The hosting profile, which sets the plan\'s sku: free is F1, paid is B1.')
@allowed([
  'free'
  'paid'
])
param profile string

@description('The container image by digest, ghcr.io/<owner>/<name>@sha256:<64 hex digits>.')
param image string

@description('The SQL server\'s fully qualified domain name.')
param sqlServerFqdn string

@description('The settlement database\'s name.')
param databaseName string

@description('The Application Insights connection string the API sends its telemetry with. Secure, so a deployment\'s record keeps no copy of it.')
@secure()
param appInsightsConnectionString string

@description('The name of the Key Vault that holds the demonstration value.')
param keyVaultName string

@description('The name of the vault\'s secret that holds the demonstration value.')
param demoSecretName string

@description('The page\'s origin, https://<the Static Web App\'s host name>, with no trailing slash: the one origin the API answers across origins.')
param pageOrigin string

resource plan 'Microsoft.Web/serverfarms@2024-04-01' = {
  name: planName
  location: location
  kind: 'linux'
  sku: {
    name: profile == 'paid' ? 'B1' : 'F1'
  }
  properties: {
    reserved: true
  }
}

resource site 'Microsoft.Web/sites@2024-04-01' = {
  name: siteName
  location: location
  kind: 'app,linux,container'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOCKER|${image}'
      // The free plan has no always-on; it stays off on the paid plan too, since the profile changes the sku alone.
      alwaysOn: false
      // App Service's health check calls /health once a minute. The API answers it from the host alone, so it never
      // wakes the database. On the free plan it gives the health metric and alerts only: a single instance is never
      // taken out of rotation, and a free plan cannot scale out to replace one.
      healthCheckPath: '/health'
      minTlsVersion: '1.2'
      ftpsState: 'Disabled'
      appSettings: [
        {
          // The API reads configuration's ConnectionStrings:Settlement. The app's own managed identity signs in to the
          // database, so the string holds no secret.
          name: 'ConnectionStrings__Settlement'
          value: 'Server=tcp:${sqlServerFqdn},1433;Database=${databaseName};Authentication=Active Directory Managed Identity;Encrypt=True'
        }
        {
          // The API sends its traces, metrics and logs to Application Insights when this is set, and nothing without
          // it.
          name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
          value: appInsightsConnectionString
        }
        {
          // Statsbeat is the exporter's report on itself (its version, the runtime, the operating system, the hosting
          // resource, its send counts), sent to Microsoft's own Application Insights rather than this workspace. Off,
          // on the same footing as live metrics: the telemetry goes to this workspace and nowhere else. The exporter
          // reads this name from the process's environment, which an app setting is.
          name: 'APPLICATIONINSIGHTS_STATSBEAT_DISABLED'
          value: 'true'
        }
        {
          // A Key Vault reference: App Service reads the secret with the app's system-assigned identity and gives the
          // app its value as Demo:VaultValue, or this text itself while it cannot. It names no version, so the latest
          // is read, at the app's start and every 24 hours. The value is a demonstration; the service needs no secret.
          name: 'Demo__VaultValue'
          value: '@Microsoft.KeyVault(VaultName=${keyVaultName};SecretName=${demoSecretName})'
        }
        {
          // The API reads configuration's Cors:PageOrigin: the page's origin, the one origin whose cross-origin reads
          // it allows.
          name: 'Cors__PageOrigin'
          value: pageOrigin
        }
        {
          // The port the container listens on.
          name: 'WEBSITES_PORT'
          value: '8080'
        }
      ]
    }
  }
}

// No basic-auth publishing: turning FTP off leaves the SCM site's user name and secret sign-in on, so both are refused
// here. A deployment goes through Azure Resource Manager with an Entra identity and needs neither.
resource scmBasicAuth 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: site
  name: 'scm'
  properties: {
    allow: false
  }
}

resource ftpBasicAuth 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-04-01' = {
  parent: site
  name: 'ftp'
  properties: {
    allow: false
  }
}

@description('The web app\'s default host name.')
output hostName string = site.properties.defaultHostName

@description('The principal id of the web app\'s system-assigned identity.')
output principalId string = site.identity.principalId
