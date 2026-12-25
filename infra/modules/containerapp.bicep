// Container Apps consumption environment + app (research R6, R9, R14).
param environmentName string
param location string
param acrLoginServer string
param userAssignedIdentityId string
param image string
param releaseVersion string
param tenantId string
param clientId string
param appInsightsConnectionString string
@description('Connection string using Entra managed identity authentication; contains no secret.')
param sqlConnectionString string
@minValue(0)
param minReplicas int = 0
@minValue(1)
param maxReplicas int = 2
param cpu string = '0.25'
param memory string = '0.5Gi'
@description('Optional custom domain (prod). Needs DNS records first; see infra/env/prod.bicepparam.')
param customDomain string = ''
@description('Web PubSub endpoint for label printing (https://<name>.webpubsub.azure.com); empty when the relay is not deployed.')
param labelRelayEndpoint string = ''
param labelRelayHub string = 'labels'
@description('Client id of the user-assigned identity: DefaultAzureCredential needs it (AZURE_CLIENT_ID) to pick that identity for Web PubSub and Microsoft Graph.')
param userAssignedIdentityClientId string
@description('Object id of the connector app registration; empty before identity.bicep ran (then Printers__ConnectorApplicationObjectId is not set and no credential is written to Entra).')
param connectorApplicationObjectId string = ''
@description('Client id of the connector app registration, for the install command; empty when unknown.')
param connectorClientId string = ''
@description('Key Vault URI with trailing slash (https://kv-kilian-<env>.vault.azure.net/), output of keyvault.bicep.')
param keyVaultUri string
@description('SumUp card payments (013): true only after the Key Vault secrets sumup-api-key and sumup-affiliate-key exist (quickstart "Azure setup"). Container Apps fails to start a revision that references a missing Key Vault secret.')
param sumUpEnabled bool = false
@description('SumUp merchant code (plain app setting).')
param sumUpMerchantCode string = ''
@description('Fiscalization (012): true only after the Key Vault secrets fiskaltrust-cashbox-id and fiskaltrust-access-token exist (quickstart "Azure setup"). Container Apps fails to start a revision that references a missing Key Vault secret.')
param fiscalEnabled bool = false
@description('fiskaltrust POS system id (plain app setting, not a secret).')
param fiscalPosSystemId string = ''
@description('fiskaltrust PosSystem API v2 base URL: https://possystem-api-sandbox.fiskaltrust.eu/v2 (sandbox) or https://possystem-api.fiskaltrust.eu/v2 (production).')
param fiscalBaseUrl string = ''

// SumUp (feature 013, research R2). Keys are Key Vault references read with the user-assigned identity; the
// merchant code, app id and vault URI are plain settings. Nothing is added while sumUpEnabled is false.
var sumUpSecrets = sumUpEnabled ? [
  { name: 'sumup-api-key', keyVaultUrl: '${keyVaultUri}secrets/sumup-api-key', identity: userAssignedIdentityId }
  { name: 'sumup-affiliate-key', keyVaultUrl: '${keyVaultUri}secrets/sumup-affiliate-key', identity: userAssignedIdentityId }
] : []
var sumUpSettings = sumUpEnabled ? [
  { name: 'SumUp__ApiKey', secretRef: 'sumup-api-key' }
  { name: 'SumUp__AffiliateKey', secretRef: 'sumup-affiliate-key' }
  { name: 'SumUp__MerchantCode', value: sumUpMerchantCode }
  { name: 'SumUp__AffiliateAppId', value: 'at.kittinger.kilian' }
  { name: 'CardTerminals__KeyVaultUri', value: keyVaultUri }
] : []

// Fiscalization (feature 012, research R26). Cashbox id and access token are Key Vault references read with the
// user-assigned identity; POS system id and base URL are plain settings. Nothing is added while fiscalEnabled is false.
var fiscalSecrets = fiscalEnabled ? [
  { name: 'fiskaltrust-cashbox-id', keyVaultUrl: '${keyVaultUri}secrets/fiskaltrust-cashbox-id', identity: userAssignedIdentityId }
  { name: 'fiskaltrust-access-token', keyVaultUrl: '${keyVaultUri}secrets/fiskaltrust-access-token', identity: userAssignedIdentityId }
] : []
var fiscalSettings = fiscalEnabled ? [
  { name: 'Fiscal__CashBoxId', secretRef: 'fiskaltrust-cashbox-id' }
  { name: 'Fiscal__AccessToken', secretRef: 'fiskaltrust-access-token' }
  { name: 'Fiscal__PosSystemId', value: fiscalPosSystemId }
  { name: 'Fiscal__BaseUrl', value: fiscalBaseUrl }
  { name: 'Fiscal__Enabled', value: 'true' }
] : []

// Label printing settings only when the relay exists. Relay mode itself is code, never set here (CI guard).
var labelSettings = empty(labelRelayEndpoint) ? [] : [
  { name: 'LabelPrinting__WebPubSubEndpoint', value: labelRelayEndpoint }
  { name: 'LabelPrinting__Hub', value: labelRelayHub }
]

// Printer management (feature 011). Printers__PublicBaseUrl is the audience of the printer assertion and the base URL in the install command.
var publicBaseUrl = 'https://${empty(customDomain) ? '${appName}.${env.properties.defaultDomain}' : customDomain}'
var appName = 'ca-kilian-${environmentName}'
var printerSettings = concat([
  { name: 'AZURE_CLIENT_ID', value: userAssignedIdentityClientId }
  { name: 'Printers__TenantId', value: tenantId }
  { name: 'Printers__KilianClientId', value: clientId }
  { name: 'Printers__PublicBaseUrl', value: publicBaseUrl }
], empty(connectorApplicationObjectId) ? [] : [
  { name: 'Printers__ConnectorApplicationObjectId', value: connectorApplicationObjectId }
], empty(connectorClientId) ? [] : [
  { name: 'Printers__ConnectorClientId', value: connectorClientId }
])

resource env 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: 'cae-kilian-${environmentName}'
  location: location
  properties: {
    // Console logs are not duplicated into Log Analytics (no appLogsConfiguration destination);
    // telemetry goes to Application Insights via OpenTelemetry.
    workloadProfiles: [
      { name: 'Consumption', workloadProfileType: 'Consumption' }
    ]
  }
}

resource certificate 'Microsoft.App/managedEnvironments/managedCertificates@2024-03-01' = if (!empty(customDomain)) {
  parent: env
  name: 'cert-${replace(customDomain, '.', '-')}'
  location: location
  properties: {
    subjectName: customDomain
    domainControlValidation: 'HTTP'
  }
}

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: appName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${userAssignedIdentityId}': {} }
  }
  properties: {
    managedEnvironmentId: env.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      secrets: concat(sumUpSecrets, fiscalSecrets)
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
        customDomains: empty(customDomain) ? [] : [
          {
            name: customDomain
            bindingType: 'SniEnabled'
            certificateId: certificate.id
          }
        ]
      }
      registries: [
        {
          server: acrLoginServer
          identity: userAssignedIdentityId
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'kilian'
          image: image
          resources: {
            cpu: json(cpu)
            memory: memory
          }
          // Deliberately NOT set: ASPNETCORE_ENVIRONMENT=E2E and Testing__EnableTestAuth (research R15).
          env: concat([
            { name: 'Auth__TenantId', value: tenantId }
            { name: 'Auth__ClientId', value: clientId }
            { name: 'ConnectionStrings__Kilian', value: sqlConnectionString }
            { name: 'RELEASE_VERSION', value: releaseVersion }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
          ], labelSettings, printerSettings, sumUpSettings, fiscalSettings)
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/health/live', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: { path: '/health/ready', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: minReplicas
        maxReplicas: maxReplicas
        rules: [
          {
            name: 'http'
            http: { metadata: { concurrentRequests: '50' } }
          }
        ]
      }
    }
  }
}

output appId string = app.id
output managedEnvironmentId string = env.id
output appName string = app.name
output fqdn string = app.properties.configuration.ingress.fqdn
