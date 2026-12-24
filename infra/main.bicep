// kilian environment (T077): Container App on a consumption environment, monitoring, identity for ACR pull,
// prod alerts and a budget. One deployment per environment into its own resource group:
//   az deployment group create -g rg-kilian-<env> -f infra/main.bicep -p infra/env/<env>.bicepparam
// The registry lives in infra/shared.bicep. The Entra app registration lives in infra/identity.bicep.
// No secrets: the image is pulled with a managed identity; tenant/client ids and the App Insights
// connection string are configuration. The E2E test-auth switches are intentionally never set here.
targetScope = 'resourceGroup'

@allowed(['dev', 'prod'])
param environmentName string
param location string = resourceGroup().location

@description('Resource group and name of the shared registry (infra/shared.bicep).')
param sharedResourceGroupName string
param acrName string

@description('Full image reference, e.g. <acr>.azurecr.io/kilian:<git-sha>.')
param image string
@description('Value of RELEASE_VERSION; normally the git SHA.')
param releaseVersion string

@description('Entra tenant id (non-secret).')
param tenantId string
@description('Client id of the kilian-<env> app registration (non-secret).')
param clientId string

@minValue(0)
param minReplicas int = 0
@minValue(1)
param maxReplicas int = 2
param cpu string = '0.25'
param memory string = '0.5Gi'

@description('Log Analytics daily cap in GB.')
param logDailyCapGb string = '0.5'

@description('Custom domain for prod; empty for none. Create the CNAME/TXT DNS records first.')
param customDomain string = ''

@description('Deploy the three alert rules (prod only).')
param deployAlerts bool = false
@description('Recipient of alert and budget e-mails.')
param alertEmail string
param budgetAmountEur int = 10

@description('Database tier (002 research R1): Basic 5 DTU by default; ServerlessFree only where the free offer exists (not Austria East).')
@allowed(['Basic', 'ServerlessFree'])
param sqlTier string
@description('Serverless only: vCore range and auto-pause delay in minutes.')
param sqlServerlessMinVCores string = '0.5'
param sqlServerlessMaxVCores int = 1
param sqlAutoPauseDelayMinutes int = 60

@description('Deploy the Web PubSub relay for label printing (006). Off by default; switch on per environment that has a connector.')
param deployLabelRelay bool = false
@description('Web PubSub SKU (006 research R2). Free_F1 costs nothing; check its availability for the region and subscription before enabling.')
@allowed(['Free_F1', 'Standard_S1'])
param labelRelaySku string = 'Free_F1'

@description('Object id of the connector app registration (output labelConnectorObjectId of identity.bicep). Empty before identity.bicep ran: certificates are then kept in the database only and nothing is written to Entra.')
param labelConnectorObjectId string = ''
@description('Client id of the connector app registration (output labelConnectorClientId of identity.bicep); shown in the install command of the printer page.')
param labelConnectorClientId string = ''

@description('SumUp card payments (013): set to true only after the Key Vault secrets sumup-api-key and sumup-affiliate-key exist. Container Apps fails to start a revision that references a missing Key Vault secret.')
param sumUpEnabled bool = false
@description('SumUp merchant code (plain app setting, not a secret).')
param sumUpMerchantCode string = ''

@description('Fiscalization (012): set to true only after the Key Vault secrets fiskaltrust-cashbox-id and fiskaltrust-access-token exist. Container Apps fails to start a revision that references a missing Key Vault secret.')
param fiscalEnabled bool = false
@description('fiskaltrust POS system id (plain app setting, not a secret).')
param fiscalPosSystemId string = ''
@description('fiskaltrust PosSystem API v2 base URL (sandbox or production, https, host under fiskaltrust.eu).')
param fiscalBaseUrl string = ''

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = {
  name: acrName
  scope: resourceGroup(sharedResourceGroupName)
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-kilian-${environmentName}'
  location: location
}

module acrPull 'modules/acrpull.bicep' = {
  name: 'acrpull-${environmentName}'
  scope: resourceGroup(sharedResourceGroupName)
  params: {
    acrName: acrName
    principalId: identity.properties.principalId
  }
}

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring'
  params: {
    environmentName: environmentName
    location: location
    dailyCapGb: logDailyCapGb
  }
}

module sql 'modules/sql.bicep' = {
  name: 'sql'
  params: {
    environmentName: environmentName
    location: location
    administratorPrincipalId: identity.properties.principalId
    administratorName: identity.name
    tenantId: tenantId
    sqlTier: sqlTier
    serverlessMinVCores: sqlServerlessMinVCores
    serverlessMaxVCores: sqlServerlessMaxVCores
    autoPauseDelayMinutes: sqlAutoPauseDelayMinutes
  }
}

// SumUp keys and card-terminal PINs (feature 013). Created empty; the operator adds the SumUp secrets.
module keyVault 'modules/keyvault.bicep' = {
  name: 'keyvault'
  params: {
    environmentName: environmentName
    location: location
  }
}

// "Key Vault Secrets Officer" for the app identity: reads the SumUp keys and writes the menu PINs (feature 013).
resource keyVaultRef 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: 'kv-kilian-${environmentName}'
}

resource keyVaultSecretsOfficer 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: keyVaultRef
  name: guid(keyVaultRef.id, identity.id, 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7')
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b86a8fe4-44ce-4948-aee5-eccb2c155cd7')
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
  }
  dependsOn: [keyVault]
}

module labelRelay 'modules/webpubsub.bicep' = if (deployLabelRelay) {
  name: 'webpubsub'
  params: {
    environmentName: environmentName
    location: location
    principalId: identity.properties.principalId
    skuName: labelRelaySku
  }
}

module app 'modules/containerapp.bicep' = {
  name: 'containerapp'
  dependsOn: [acrPull, keyVaultSecretsOfficer] // roles must exist before the first image pull and before Key Vault references are resolved
  params: {
    environmentName: environmentName
    location: location
    acrLoginServer: registry.properties.loginServer
    userAssignedIdentityId: identity.id
    image: image
    releaseVersion: releaseVersion
    tenantId: tenantId
    clientId: clientId
    appInsightsConnectionString: monitoring.outputs.connectionString
    // No secret: the app authenticates to SQL with its managed identity (002 research R3).
    sqlConnectionString: 'Server=tcp:${sql.outputs.serverFqdn};Database=${sql.outputs.databaseName};Authentication=Active Directory Managed Identity;User Id=${identity.properties.clientId};Encrypt=True'
    minReplicas: minReplicas
    maxReplicas: maxReplicas
    cpu: cpu
    memory: memory
    customDomain: customDomain
    // Empty without the relay: the app then runs with Relay = None (006 research R2).
    labelRelayEndpoint: deployLabelRelay ? labelRelay!.outputs.endpoint : ''
    labelRelayHub: deployLabelRelay ? labelRelay!.outputs.hubName : 'labels'
    // Printer management (011): written to Entra through Graph with the app's managed identity (research R3).
    userAssignedIdentityClientId: identity.properties.clientId
    connectorApplicationObjectId: labelConnectorObjectId
    connectorClientId: labelConnectorClientId
    // SumUp (013): secrets come from Key Vault through the same identity; enabled only when the secrets exist.
    keyVaultUri: keyVault.outputs.keyVaultUri
    sumUpEnabled: sumUpEnabled
    sumUpMerchantCode: sumUpMerchantCode
    // fiskaltrust (012): cashbox id and access token come from Key Vault through the same identity; enabled only when the secrets exist.
    fiscalEnabled: fiscalEnabled
    fiscalPosSystemId: fiscalPosSystemId
    fiscalBaseUrl: fiscalBaseUrl
  }
}

// Customer retention sweep (feature 015, R1): same image and identity as the app, run daily with `--job maintenance`.
module maintenanceJob 'modules/maintenancejob.bicep' = {
  name: 'maintenancejob'
  dependsOn: [acrPull] // the registry role must exist before the first image pull
  params: {
    environmentName: environmentName
    location: location
    managedEnvironmentId: app.outputs.managedEnvironmentId
    acrLoginServer: registry.properties.loginServer
    userAssignedIdentityId: identity.id
    image: image
    releaseVersion: releaseVersion
    sqlConnectionString: 'Server=tcp:${sql.outputs.serverFqdn};Database=${sql.outputs.databaseName};Authentication=Active Directory Managed Identity;User Id=${identity.properties.clientId};Encrypt=True'
    appInsightsConnectionString: monitoring.outputs.connectionString
    userAssignedIdentityClientId: identity.properties.clientId
  }
}

module alerts 'modules/alerts.bicep' = if (deployAlerts) {
  name: 'alerts'
  params: {
    environmentName: environmentName
    location: location
    containerAppId: app.outputs.appId
    appInsightsId: monitoring.outputs.insightsId
    alertEmail: alertEmail
  }
}

module budget 'modules/budget.bicep' = {
  name: 'budget'
  params: {
    environmentName: environmentName
    amount: budgetAmountEur
    contactEmail: alertEmail
  }
}

output appName string = app.outputs.appName
output fqdn string = app.outputs.fqdn
output labelRelayEndpoint string = deployLabelRelay ? labelRelay!.outputs.endpoint : ''
output keyVaultUri string = keyVault.outputs.keyVaultUri
