// The Key Vault that holds one demonstration value, and the web app's right to read it. The service needs no secret:
// the value is there to show a vault in RBAC mode read by the app's own managed identity, through an App Service Key
// Vault reference, so the app needs no package and no code to fetch it.
//
// The app setting that holds the reference, Demo__VaultValue, is in app.bicep's appSettings list, not here: a
// Microsoft.Web/sites/config 'appsettings' resource in this module would replace the app's whole set of settings.

@description('The vault\'s name, unique across Azure: 3 to 24 letters, digits and hyphens.')
param vaultName string

@description('The Azure region of the vault.')
param location string

@description('The name of the secret that holds the demonstration value.')
param secretName string

@description('The web app\'s name, which names its role assignment.')
param appName string

@description('The principal id of the web app\'s system-assigned identity, which may read the vault\'s secrets.')
param appPrincipalId string

// The demonstration value is generated at deploy time, so no file of the repository holds it. newGuid() is evaluated
// at each deployment: each deploy writes a new version of the secret, and the app's reference, which names no version,
// reads the latest. Secure, so a deployment's record keeps no copy of it. Nothing passes it: the default is the point.
@secure()
@description('The demonstration value. Leave it to its default, a new GUID at each deployment.')
param demoValue string = newGuid()

// Key Vault Secrets User reads a secret's value and nothing more. It is the one role the deploy identity may assign,
// and only to a service principal, so the assignment below names both.
var readRoleId = '4633458b-17de-408a-b874-0445c86b69e6'

resource vault 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: vaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    // RBAC mode: reading the value takes a role assignment; the vault holds no access policy.
    enableRbacAuthorization: true
    accessPolicies: []
    // A deleted vault is kept for 7 days, the shortest Azure allows, and its name stays taken for those 7 days: a vault
    // of the same name cannot be created until then. Purge protection is left off (once on, it cannot be turned off,
    // and the deleted vault could not be purged early), so a value that is only a demonstration keeps nothing longer.
    enableSoftDelete: true
    softDeleteRetentionInDays: 7
    // The free App Service plan has no virtual network, so the app reaches the vault on its public endpoint; only an
    // identity holding a role on the vault can read the value.
    publicNetworkAccess: 'Enabled'
  }
}

resource demoSecret 'Microsoft.KeyVault/vaults/secrets@2024-11-01' = {
  parent: vault
  name: secretName
  properties: {
    value: demoValue
  }
}

// The web app's identity may read the vault's secrets, scoped to this vault alone. The assignment is named from the
// vault, the app's name and the role, which are known before the deployment runs, so a preview shows it; the
// principal id is known only once the app exists. A web app deleted and made again under the same name has a new
// identity, and this assignment, which cannot be moved to another principal, is then deleted first.
resource appReadsSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: vault
  name: guid(vault.id, appName, readRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', readRoleId)
    principalId: appPrincipalId
    principalType: 'ServicePrincipal'
  }
}
