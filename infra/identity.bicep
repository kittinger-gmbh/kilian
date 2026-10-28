// Entra app registration as code (T076, research R8) using the Microsoft Graph Bicep extension.
// Deployed by the maintainer (Entra "Application Administrator"); CI holds no directory rights.
//   az deployment group create -g rg-kilian-dev -f infra/identity.bicep -p environmentName=dev appHost=<container-app-fqdn>
// Fallback when the extension is unavailable: infra/identity-fallback.sh (same result, idempotent).
//
// Self pre-authorisation needs the app's own appId, which only exists after the first deployment.
// Pass 1: leave selfClientId empty. Pass 2: re-run with selfClientId=<output clientId>; this also sets
// the identifier URI api://<clientId> and pre-authorises the SPA for access_as_user.
targetScope = 'resourceGroup'

extension microsoftGraphV1

@allowed(['dev', 'prod'])
param environmentName string

@description('Host name of the deployed app (no scheme), e.g. ca-kilian-dev.<hash>.austriaeast.azurecontainerapps.io or the prod custom domain.')
param appHost string

@description('The app registration\'s own client id (output of a previous deployment). Empty on the first run.')
param selfClientId string = ''

// Fixed ids: they must stay stable across deployments and must match identity-fallback.sh.
var scopeId = '15656cfc-3848-4e99-9090-63d6f427edde'
var adminRoleId = '5a886294-69d1-4eb3-baec-7de0e5ee6e27'
var userRoleId = 'a2fbc867-87cd-4111-9109-c38e244c30b6'

resource app 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: 'kilian-${environmentName}'
  displayName: 'kilian-${environmentName}'
  signInAudience: 'AzureADMyOrg' // single tenant
  identifierUris: empty(selfClientId) ? [] : ['api://${selfClientId}']
  api: {
    requestedAccessTokenVersion: 2
    oauth2PermissionScopes: [
      {
        id: scopeId
        value: 'access_as_user'
        type: 'User'
        isEnabled: true
        adminConsentDisplayName: 'Access kilian as the signed-in user'
        adminConsentDescription: 'Allows the app to call the kilian API on behalf of the signed-in user.'
        userConsentDisplayName: 'Access kilian as you'
        userConsentDescription: 'Allows the app to call the kilian API on your behalf.'
      }
    ]
    preAuthorizedApplications: empty(selfClientId) ? [] : [
      {
        appId: selfClientId
        delegatedPermissionIds: [scopeId]
      }
    ]
  }
  appRoles: [
    {
      id: adminRoleId
      value: 'Admin'
      displayName: 'Administrator'
      description: 'Full access to kilian, including administration.'
      allowedMemberTypes: ['User']
      isEnabled: true
    }
    {
      id: userRoleId
      value: 'User'
      displayName: 'Benutzer'
      description: 'Standard access to kilian.'
      allowedMemberTypes: ['User']
      isEnabled: true
    }
  ]
  spa: {
    redirectUris: [
      'https://${appHost}/'
      'http://localhost:5173/'
      'http://localhost:8080/'
    ]
  }
}

output clientId string = app.appId
output objectId string = app.id
