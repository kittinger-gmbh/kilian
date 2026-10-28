// Azure SQL logical server + database (002 research R1, R3).
// Entra-only authentication: SQL logins are disabled and the app's user-assigned managed identity is the Entra
// administrator, so the app creates its own schema at startup and no password or Key Vault exists.
param environmentName string
param location string

@description('Object (principal) id of the app\'s user-assigned managed identity.')
param administratorPrincipalId string
@description('Display name of that identity; used as the administrator login name.')
param administratorName string
param tenantId string

@description('Basic = DTU Basic 5 DTU / 2 GB, always on (prod). ServerlessFree = General Purpose serverless on the free offer (dev).')
@allowed(['Basic', 'ServerlessFree'])
param sqlTier string

@description('Serverless only: vCore range and auto-pause delay.')
param serverlessMinVCores string = '0.5'
param serverlessMaxVCores int = 1
param autoPauseDelayMinutes int = 60

var serverName = 'sql-kilian-${environmentName}-${uniqueString(resourceGroup().id)}'
var isBasic = sqlTier == 'Basic'

resource server 'Microsoft.Sql/servers@2023-08-01' = {
  name: serverName
  location: location
  properties: {
    version: '12.0'
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled' // Container Apps consumption has no fixed outbound IP; auth is Entra-only
    administrators: {
      administratorType: 'ActiveDirectory'
      login: administratorName
      sid: administratorPrincipalId
      tenantId: tenantId
      principalType: 'Application'
      azureADOnlyAuthentication: true
    }
  }
}

// "Allow Azure services": the special 0.0.0.0 - 0.0.0.0 rule.
resource allowAzure 'Microsoft.Sql/servers/firewallRules@2023-08-01' = {
  parent: server
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource database 'Microsoft.Sql/servers/databases@2024-05-01-preview' = {
  parent: server
  name: 'kilian'
  location: location
  sku: isBasic ? {
    name: 'Basic'
    tier: 'Basic'
    capacity: 5
  } : {
    name: 'GP_S_Gen5'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: serverlessMaxVCores
  }
  properties: union({
    collation: 'SQL_Latin1_General_CP1_CI_AS'
    requestedBackupStorageRedundancy: 'Local'
  }, isBasic ? {
    maxSizeBytes: 2147483648 // 2 GB
  } : {
    maxSizeBytes: 34359738368 // 32 GB (free offer allowance)
    minCapacity: json(serverlessMinVCores)
    autoPauseDelay: autoPauseDelayMinutes
    useFreeLimit: true
    freeLimitExhaustionBehavior: 'AutoPause'
  })
}

output serverName string = server.name
output serverFqdn string = server.properties.fullyQualifiedDomainName
output databaseName string = database.name
