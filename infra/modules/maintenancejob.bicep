// Daily maintenance job (feature 015, research R1): a Container Apps Job in the app's environment that runs the same image with
// `--job maintenance` (customer retention sweep, FR-046a). The web app scales to zero, so it cannot do scheduled work. Same user-assigned
// identity (SQL access, ACR pull) and the same settings as the app; no migrations (the web app owns them). Free within the monthly
// Container Apps grant (about 31 runs of about one minute at 0.5 vCPU).
param environmentName string
param location string
@description('Resource id of the Container Apps environment of the app (output managedEnvironmentId of containerapp.bicep).')
param managedEnvironmentId string
param acrLoginServer string
param userAssignedIdentityId string
@description('Same image as the app.')
param image string
param releaseVersion string
@description('Connection string using Entra managed identity authentication; contains no secret.')
param sqlConnectionString string
param appInsightsConnectionString string
@description('Client id of the user-assigned identity: DefaultAzureCredential needs it (AZURE_CLIENT_ID) to pick that identity.')
param userAssignedIdentityClientId string
@description('UTC cron; 02:17 UTC is 03:17 or 04:17 in Vienna.')
param cronExpression string = '17 2 * * *'

resource job 'Microsoft.App/jobs@2024-03-01' = {
  name: 'kilian-maintenance-${environmentName}'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${userAssignedIdentityId}': {} }
  }
  properties: {
    environmentId: managedEnvironmentId
    workloadProfileName: 'Consumption'
    configuration: {
      triggerType: 'Schedule'
      replicaTimeout: 600
      replicaRetryLimit: 1
      scheduleTriggerConfig: {
        cronExpression: cronExpression
        parallelism: 1
        replicaCompletionCount: 1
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
          name: 'maintenance'
          image: image
          // The image entrypoint is `dotnet Kilian.Api.dll`; the arguments select the job.
          args: ['--job', 'maintenance']
          resources: {
            cpu: json('0.5')
            memory: '1Gi'
          }
          // Deliberately NOT set: ASPNETCORE_ENVIRONMENT and Maintenance__Now (the fake clock is for tests only).
          env: [
            { name: 'ConnectionStrings__Kilian', value: sqlConnectionString }
            { name: 'RELEASE_VERSION', value: releaseVersion }
            { name: 'APPLICATIONINSIGHTS_CONNECTION_STRING', value: appInsightsConnectionString }
            { name: 'AZURE_CLIENT_ID', value: userAssignedIdentityClientId }
          ]
        }
      ]
    }
  }
}

output jobName string = job.name
