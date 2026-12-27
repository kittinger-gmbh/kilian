using '../main.bicep'

// Non-secret values only. Ids come from the environment (GitHub variables in deploy.yml, shell locally).
param environmentName = 'dev'
param sharedResourceGroupName = readEnvironmentVariable('SHARED_RG', 'rg-kilian-shared')
param acrName = readEnvironmentVariable('ACR_NAME', 'crkiliandev0000')
param image = readEnvironmentVariable('IMAGE', 'crkiliandev0000.azurecr.io/kilian:dev')
param releaseVersion = readEnvironmentVariable('RELEASE_VERSION', 'dev')
param tenantId = readEnvironmentVariable('AUTH_TENANT_ID', '00000000-0000-0000-0000-000000000000')
param clientId = readEnvironmentVariable('AUTH_CLIENT_ID', '00000000-0000-0000-0000-000000000000')
// Printer management (011): outputs of infra/identity.bicep; empty until it has been deployed.
param labelConnectorObjectId = readEnvironmentVariable('LABEL_CONNECTOR_OBJECT_ID', '')
param labelConnectorClientId = readEnvironmentVariable('LABEL_CONNECTOR_CLIENT_ID', '')
param alertEmail = readEnvironmentVariable('ALERT_EMAIL', 'alerts@example.invalid')

// Cost-relevant settings, explicit (research R6): scale to zero, smallest size, capped logs, EUR 10 budget.
param minReplicas = 0
param maxReplicas = 2
param cpu = '0.25'
param memory = '0.5Gi'
param logDailyCapGb = '0.5'
param budgetAmountEur = 10
// Database (research R1): Basic 5 DTU as in prod. The free serverless offer is not available in Austria East.
param sqlTier = 'Basic'
// Label printing relay (006): Azure Web PubSub Free_F1 (EUR 0). Switch on per environment with a shop connector;
// check Free_F1 availability for the region and subscription first.
param deployLabelRelay = true
// SumUp card payments (feature 013). Set sumUpMerchantCode and sumUpEnabled (true) only after the Key Vault secrets sumup-api-key and
// sumup-affiliate-key exist (quickstart "Azure setup"): earlier, the Container App cannot start a revision.
param sumUpEnabled = true
param sumUpMerchantCode = 'M35NRZA7' // SumUp sandbox merchant (Virtual Solo tests)
// fiskaltrust cloud cashbox (feature 012). Set fiscalPosSystemId and fiscalEnabled (true) only after the Key Vault secrets
// fiskaltrust-cashbox-id and fiskaltrust-access-token exist (quickstart "Azure setup"): earlier, the Container App cannot start a revision.
param fiscalEnabled = true
param fiscalPosSystemId = '5395b3e9-0d51-4f63-af5a-26d80d7e806a'
param fiscalBaseUrl = 'https://possystem-api-sandbox.fiskaltrust.eu/v2' // sandbox: signatures are not fiscally valid
param deployAlerts = false
param customDomain = readEnvironmentVariable('CUSTOM_DOMAIN', '')