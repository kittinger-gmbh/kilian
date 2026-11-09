// Azure Web PubSub relay for label printing (006 research R2): a doorbell from KILIAN to the connector in the shop.
// No access keys (disableLocalAuth); the app's managed identity gets "Web PubSub Service Owner".
param environmentName string
param location string
@description('Principal id of the app\'s user-assigned managed identity.')
param principalId string

@description('SKU (006 research R2): Free_F1 = 1 unit, 20 connections, 20.000 messages a day, EUR 0. Standard_S1 is never needed for one printer.')
@allowed(['Free_F1', 'Standard_S1'])
param skuName string
@description('Hub the connector connects to; must match LabelPrinting__Hub.')
param hubName string = 'labels'

var webPubSubServiceOwnerRoleId = '12cf5a90-567b-43ae-8102-96cf46c7d9b4'

resource webPubSub 'Microsoft.SignalRService/webPubSub@2024-03-01' = {
  name: 'wps-kilian-${environmentName}-${uniqueString(resourceGroup().id)}'
  location: location
  sku: {
    name: skuName
    tier: startsWith(skuName, 'Free') ? 'Free' : 'Standard'
    capacity: 1
  }
  properties: {
    disableLocalAuth: true
    disableAadAuth: false
    publicNetworkAccess: 'Enabled'
    tls: { clientCertEnabled: false }
  }
}

resource hub 'Microsoft.SignalRService/webPubSub/hubs@2024-03-01' = {
  parent: webPubSub
  name: hubName
  properties: {
    anonymousConnectPolicy: 'deny'
  }
}

resource assignment 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: webPubSub
  name: guid(webPubSub.id, principalId, webPubSubServiceOwnerRoleId)
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', webPubSubServiceOwnerRoleId)
    principalId: principalId
    principalType: 'ServicePrincipal'
  }
}

output endpoint string = 'https://${webPubSub.properties.hostName}'
output hubName string = hub.name
