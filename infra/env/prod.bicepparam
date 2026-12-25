using '../main.bicep'

// Non-secret values only. Ids come from the environment (GitHub variables in deploy.yml, shell locally).
param environmentName = 'prod'
param sharedResourceGroupName = readEnvironmentVariable('SHARED_RG', 'rg-kilian-shared')
param acrName = readEnvironmentVariable('ACR_NAME', 'crkiliandev0000')
param image = readEnvironmentVariable('IMAGE', 'crkiliandev0000.azurecr.io/kilian:prod')
param releaseVersion = readEnvironmentVariable('RELEASE_VERSION', 'prod')
param tenantId = readEnvironmentVariable('AUTH_TENANT_ID', '00000000-0000-0000-0000-000000000000')
param clientId = readEnvironmentVariable('AUTH_CLIENT_ID', '00000000-0000-0000-0000-000000000000')
// Printer management (011): outputs of infra/identity.bicep; empty until it has been deployed.
param labelConnectorObjectId = readEnvironmentVariable('LABEL_CONNECTOR_OBJECT_ID', '')
param labelConnectorClientId = readEnvironmentVariable('LABEL_CONNECTOR_CLIENT_ID', '')
param alertEmail = readEnvironmentVariable('ALERT_EMAIL', 'alerts@example.invalid')

// Cost-relevant settings, explicit (research R6). Set minReplicas = 1 if SC-003 (cold start) is missed.
param minReplicas = 0
param maxReplicas = 2
param cpu = '0.25'
param memory = '0.5Gi'
param logDailyCapGb = '0.5'
param budgetAmountEur = 10
// Database (research R1): Basic 5 DTU / 2 GB, always on, 7-day point-in-time restore.
param sqlTier = 'Basic'
// Label printing relay (006): Azure Web PubSub Free_F1 (EUR 0). Switch on per environment with a shop connector;
// check Free_F1 availability for the region and subscription first.
param deployLabelRelay = false
// SumUp card payments (feature 013). Set sumUpMerchantCode and sumUpEnabled (true) only after the Key Vault secrets sumup-api-key and
// sumup-affiliate-key exist (quickstart "Azure setup"): earlier, the Container App cannot start a revision.
param sumUpEnabled = false
param sumUpMerchantCode = ''
// fiskaltrust cloud cashbox (feature 012). Set fiscalPosSystemId and fiscalEnabled (true) only after the Key Vault secrets
// fiskaltrust-cashbox-id and fiskaltrust-access-token exist (quickstart "Azure setup"): earlier, the Container App cannot start a revision.
param fiscalEnabled = false
param fiscalPosSystemId = ''
param fiscalBaseUrl = 'https://possystem-api.fiskaltrust.eu/v2'
param deployAlerts = true

// Custom domain with a free managed certificate. Two steps: (1) deploy with '' and create the DNS records
// (CNAME -> app FQDN, TXT asuid.<host> -> customDomainVerificationId); (2) set the CUSTOM_DOMAIN variable and
// redeploy. deploy-env.yml adds the hostname to the app before Bicep creates and binds the certificate.
param customDomain = readEnvironmentVariable('CUSTOM_DOMAIN', '')
