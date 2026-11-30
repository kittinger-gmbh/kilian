// Entra app registration as code (T076, research R8) using the Microsoft Graph Bicep extension.
// Deployed by the maintainer (Entra "Application Administrator"); CI holds no directory rights.
//   az deployment group create -g rg-kilian-dev -n identity-<n> -f infra/identity.bicep -p environmentName=dev \
//     appHost=kilian-dev.kittinger.at selfClientId=<clientId of kilian-dev> appIdentityPrincipalId=<principalId of id-kilian-dev>
// appHost is the custom domain when one is configured, otherwise the container app fqdn. selfClientId is required once the
// app registration exists (see below). Verified against dev (idempotent, leaves roles, redirect URIs, pre-authorisation, owners
// and the connector's keyCredentials unchanged).
// The extension finds an existing registration ONLY by uniqueName (kilian-<env>, kilian-label-connector-<env>). A registration
// created in the portal or by identity-fallback.sh has no uniqueName: the extension then creates a NEW application with another
// appId and Graph rejects identifierUris api://<selfClientId> with InvalidIdentifierUri (the URI must carry the new app's own
// appId). Fix once per such registration by setting the uniqueName:
//   az rest --method PATCH --uri "https://graph.microsoft.com/beta/applications/<objectId>" --body '{"uniqueName":"kilian-dev"}'
// (and likewise for the connector registration); afterwards this template updates the existing registration.
// Label printing (006 research R7, feature 011 research R1/R3): app role LabelConnector, a second app registration
// for the connector in the shop (one for all printers) and its role assignment. This template declares NO keyCredentials
// on it: KILIAN itself writes one certificate credential per printer (kilian-printer-<id>) through Microsoft Graph, and a
// redeploy must not overwrite them. For that KILIAN's managed identity (appIdentityPrincipalId, id-kilian-<env> from
// main.bicep) becomes an owner of the connector registration and gets the Graph application permission
// Application.ReadWrite.OwnedBy, which reaches only applications it owns. Deploy order: main.bicep first (it creates the
// identity), then this template with appIdentityPrincipalId=<principalId of id-kilian-<env>>, then main.bicep again with the
// output labelConnectorObjectId. Needs "Application Administrator" and "Privileged Role Administrator" (Graph app role).
// Check after a redeploy that the printers' credentials are still there (specs/011-printer-selection/quickstart.md).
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

@description('Principal (object) id of KILIAN\'s user-assigned managed identity, id-kilian-<env> (output principalId of its resource). It becomes owner of the connector registration and gets Application.ReadWrite.OwnedBy.')
param appIdentityPrincipalId string

// Fixed ids: they must stay stable across deployments and must match identity-fallback.sh.
var scopeId = '15656cfc-3848-4e99-9090-63d6f427edde'
var adminRoleId = '5a886294-69d1-4eb3-baec-7de0e5ee6e27'
var userRoleId = 'a2fbc867-87cd-4111-9109-c38e244c30b6'
var labelConnectorRoleId = '3c1f5b0e-7a52-4d3b-9b6e-2f8a41d0c7e9'

// Microsoft Graph (well-known ids): the resource app and its application role Application.ReadWrite.OwnedBy.
var microsoftGraphAppId = '00000003-0000-0000-c000-000000000000'
var applicationReadWriteOwnedByRoleId = '18a4783c-866b-4cc7-a460-3d5e5662c884'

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
    {
      id: labelConnectorRoleId
      value: 'LabelConnector'
      displayName: 'Etikettendrucker-Connector'
      description: 'Lets the label connector in the shop fetch print jobs and report results.'
      allowedMemberTypes: ['Application']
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

// Enterprise application of kilian: the resource the connector's role is assigned on.
resource appServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: app.appId
}

resource connectorApp 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: 'kilian-label-connector-${environmentName}'
  displayName: 'kilian-label-connector-${environmentName}'
  signInAudience: 'AzureADMyOrg'
  // keyCredentials is deliberately omitted (see the header): KILIAN owns that collection, one entry per printer.
  // 'append' adds the owner and never removes others.
  owners: {
    relationships: [appIdentityPrincipalId]
    relationshipSemantics: 'append'
  }
}

resource connectorServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: connectorApp.appId
}

resource connectorRoleAssignment 'Microsoft.Graph/appRoleAssignedTo@v1.0' = {
  appRoleId: labelConnectorRoleId
  principalId: connectorServicePrincipal.id
  resourceId: appServicePrincipal.id
}

// Microsoft Graph's enterprise application in this tenant: the resource of the permission below.
resource graphServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' existing = {
  appId: microsoftGraphAppId
}

// KILIAN's identity may change the applications it owns (and only those): the connector registration.
resource appIdentityGraphRole 'Microsoft.Graph/appRoleAssignedTo@v1.0' = {
  appRoleId: applicationReadWriteOwnedByRoleId
  principalId: appIdentityPrincipalId
  resourceId: graphServicePrincipal.id
}

output clientId string = app.appId
output objectId string = app.id
output labelConnectorClientId string = connectorApp.appId
// Object id of the connector registration: main.bicep passes it to the app as Printers__ConnectorApplicationObjectId.
output labelConnectorObjectId string = connectorApp.id
