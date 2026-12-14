// The SQL server, signed in to through Microsoft Entra only, and the settlement database on the free tier.

@description('The SQL server\'s name, unique across Azure.')
param serverName string

@description('The settlement database\'s name.')
param databaseName string

@description('The Azure region of the server and its database.')
param location string

@description('The object id of the Microsoft Entra group that administers the server.')
param adminGroupId string

@description('The display name of that Microsoft Entra group.')
param adminGroupName string

resource sqlServer 'Microsoft.Sql/servers@2023-08-01' = {
  name: serverName
  location: location
  properties: {
    // No SQL login exists: the administrator is the Entra group, and Entra is the only way in.
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      login: adminGroupName
      sid: adminGroupId
      principalType: 'Group'
      tenantId: subscription().tenantId
    }
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
  }
}

// The start and end address 0.0.0.0 is Azure's rule for "any Azure service", which lets the web app in.
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01' = {
  parent: sqlServer
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

// The free tier: serverless General Purpose with a monthly allowance. When the allowance runs out the database pauses
// until the next month, rather than billing the overage.
resource database 'Microsoft.Sql/servers/databases@2023-08-01' = {
  parent: sqlServer
  name: databaseName
  location: location
  sku: {
    name: 'GP_S_Gen5'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 2
  }
  properties: {
    useFreeLimit: true
    freeLimitExhaustionBehavior: 'AutoPause'
  }
}
