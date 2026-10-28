using '../main.bicep'

// Non-secret values only. Ids come from the environment (GitHub variables in deploy.yml, shell locally).
param environmentName = 'dev'
param location = 'westeurope'
param sharedResourceGroupName = readEnvironmentVariable('SHARED_RG', 'rg-kilian-shared')
param acrName = readEnvironmentVariable('ACR_NAME', 'crkiliandev0000')
param image = readEnvironmentVariable('IMAGE', 'crkiliandev0000.azurecr.io/kilian:dev')
param releaseVersion = readEnvironmentVariable('RELEASE_VERSION', 'dev')
param tenantId = readEnvironmentVariable('AUTH_TENANT_ID', '00000000-0000-0000-0000-000000000000')
param clientId = readEnvironmentVariable('AUTH_CLIENT_ID', '00000000-0000-0000-0000-000000000000')
param alertEmail = readEnvironmentVariable('ALERT_EMAIL', 'alerts@example.invalid')

// Cost-relevant settings, explicit (research R6): scale to zero, smallest size, capped logs, EUR 10 budget.
param minReplicas = 0
param maxReplicas = 2
param cpu = '0.25'
param memory = '0.5Gi'
param logDailyCapGb = '0.5'
param budgetAmountEur = 10
// Database (research R1): free serverless offer; pauses instead of billing when the monthly allowance is used up.
param sqlTier = 'ServerlessFree'
param sqlServerlessMinVCores = '0.5'
param sqlServerlessMaxVCores = 1
param sqlAutoPauseDelayMinutes = 60
param deployAlerts = false
param customDomain = readEnvironmentVariable('CUSTOM_DOMAIN', '')
