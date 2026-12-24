// Key Vault for the secrets the app reads at runtime (feature 013, research R2 and R3): the SumUp API key and
// affiliate key, the fiskaltrust cashbox id and access token (feature 012), and the card-terminal menu PINs. Bicep creates no secrets: the operator adds the SumUp keys
// (quickstart "Azure setup"), the app writes the PINs itself. Access is RBAC only; the role assignment for the app's
// identity ("Key Vault Secrets Officer") is in main.bicep. Purge protection stays on: once set it cannot be turned off.
param environmentName string
param location string

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: 'kv-kilian-${environmentName}'
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true
    softDeleteRetentionInDays: 7
    enablePurgeProtection: true
    // Container Apps resolves Key Vault references over the public endpoint; no private networking in this setup.
    publicNetworkAccess: 'Enabled'
  }
}

// Trailing slash included: container app secret references append 'secrets/<name>' to it.
output keyVaultUri string = vault.properties.vaultUri
