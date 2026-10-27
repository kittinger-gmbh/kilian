// Shared resources (T075): one Azure Container Registry for all environments (research R6).
// Deploy once, e.g.: az deployment group create -g rg-kilian-shared -f infra/shared.bicep -p acrName=<globally-unique-name>
targetScope = 'resourceGroup'

@description('Globally unique registry name: 5-50 lowercase letters and digits.')
@minLength(5)
@maxLength(50)
param acrName string

param location string = resourceGroup().location

resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: acrName
  location: location
  sku: {
    name: 'Basic'
  }
  properties: {
    // No static credentials (Principle IV): pulls use a managed identity, pushes use OIDC + AcrPush.
    adminUserEnabled: false
    publicNetworkAccess: 'Enabled'
  }
}

output acrName string = registry.name
output acrId string = registry.id
output loginServer string = registry.properties.loginServer
