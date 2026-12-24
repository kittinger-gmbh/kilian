// Prod alert rules (research R13): HTTP 5xx, client-error reports, container restarts.
param environmentName string
param location string
param containerAppId string
param appInsightsId string
param alertEmail string

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'ag-kilian-${environmentName}'
  location: 'global'
  properties: {
    groupShortName: 'kilian'
    enabled: true
    emailReceivers: [
      { name: 'maintainer', emailAddress: alertEmail, useCommonAlertSchema: true }
    ]
  }
}

resource http5xx 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-kilian-${environmentName}-http-5xx'
  location: 'global'
  properties: {
    description: 'More than 5 HTTP 5xx responses in 5 minutes.'
    severity: 2
    enabled: true
    scopes: [containerAppId]
    evaluationFrequency: 'PT1M'
    windowSize: 'PT5M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'http5xx'
          criterionType: 'StaticThresholdCriterion'
          metricNamespace: 'Microsoft.App/containerApps'
          metricName: 'Requests'
          dimensions: [
            { name: 'statusCodeCategory', operator: 'Include', values: ['5xx'] }
          ]
          operator: 'GreaterThan'
          threshold: 5
          timeAggregation: 'Total'
        }
      ]
    }
    actions: [{ actionGroupId: actionGroup.id }]
  }
}

resource restarts 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: 'alert-kilian-${environmentName}-restarts'
  location: 'global'
  properties: {
    description: 'More than 3 container restarts in 15 minutes.'
    severity: 2
    enabled: true
    scopes: [containerAppId]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          name: 'restarts'
          criterionType: 'StaticThresholdCriterion'
          metricNamespace: 'Microsoft.App/containerApps'
          metricName: 'RestartCount'
          operator: 'GreaterThan'
          threshold: 3
          timeAggregation: 'Total'
        }
      ]
    }
    actions: [{ actionGroupId: actionGroup.id }]
  }
}

// Client-error reports arrive as requests to POST /api/client-errors (research R13).
resource clientErrors 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-kilian-${environmentName}-client-errors'
  location: location
  kind: 'LogAlert'
  properties: {
    displayName: 'kilian ${environmentName}: client-error reports'
    description: 'More than 20 client-error reports in 15 minutes.'
    severity: 3
    enabled: true
    scopes: [appInsightsId]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: 'requests | where name has "client-errors"'
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 20
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: { actionGroups: [actionGroup.id] }
  }
}

// Card payments (feature 013, research R14): SumUp rejects the API or affiliate key (401/403), or more than 3
// payments end as "unclear" (outcome unknown, needs a look at SumUp), within 15 minutes. Logs are written by the
// OpenTelemetry exporter into the traces table: the message template sits in customDimensions["{OriginalFormat}"],
// structured values in customDimensions (unlike the requests table used above). Each branch returns a row only when
// its condition holds, so the rule fires on any row.
resource cardPayments 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-kilian-${environmentName}-card-payments'
  location: location
  kind: 'LogAlert'
  properties: {
    displayName: 'kilian ${environmentName}: card payments'
    description: 'SumUp rejected a key (401/403) or more than 3 card payments are unclear, in 15 minutes.'
    severity: 2
    enabled: true
    scopes: [appInsightsId]
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: '''
let keyRejected = traces
| where timestamp > ago(15m)
| where message startswith "SumUpCall" or tostring(customDimensions["{OriginalFormat}"]) startswith "SumUpCall"
| where tostring(customDimensions.StatusCode) in ("401", "403")
| summarize Count = count()
| where Count >= 1
| extend Reason = "SumUp rejected a key (401/403)";
let unclear = traces
| where timestamp > ago(15m)
| where message startswith "CardPaymentSettled" or tostring(customDimensions["{OriginalFormat}"]) startswith "CardPaymentSettled"
| where tostring(customDimensions.Status) == "unclear"
| summarize Count = count()
| where Count > 3
| extend Reason = "more than 3 card payments unclear";
union keyRejected, unclear
'''
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: { actionGroups: [actionGroup.id] }
  }
}

// Maintenance job (feature 015, research R1, R15): the job logs "Maintenance job failed" or "RetentionFailed" when the run or a customer
// fails, and "Maintenance job finished {Failed}" at the end (Failed = 0 on success). Alerts on a failure in the last 2 hours, or on no
// successful run in 36 hours (the job runs daily; a missed run or a job that never starts has no failure line). Console logs are not
// shipped to Log Analytics, so the rule reads the OpenTelemetry traces like the card-payment rule above.
resource maintenanceJob 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-kilian-${environmentName}-maintenance'
  location: location
  kind: 'LogAlert'
  properties: {
    displayName: 'kilian ${environmentName}: maintenance job'
    description: 'The maintenance job failed, or no run succeeded within 36 hours.'
    severity: 2
    enabled: true
    scopes: [appInsightsId]
    evaluationFrequency: 'PT1H'
    windowSize: 'PT36H'
    criteria: {
      allOf: [
        {
          query: '''
let lines = traces
| where timestamp > ago(36h)
| extend Template = coalesce(tostring(customDimensions["{OriginalFormat}"]), message);
let failed = lines
| where timestamp > ago(2h)
| where Template startswith "Maintenance job failed" or Template startswith "RetentionFailed"
| summarize Count = count()
| where Count >= 1
| extend Reason = "maintenance job failed";
let succeeded = lines
| where Template startswith "Maintenance job finished" and tostring(customDimensions.Failed) == "0"
| summarize Count = count()
| where Count == 0
| extend Reason = "no successful maintenance run in 36 hours";
union failed, succeeded
'''
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: { actionGroups: [actionGroup.id] }
  }
}

// Fiscal outages (012, research R6): an outage opened more than 4 h ago without a matching end event. The app logs
// `FiscalOutage opened` and `FiscalOutage ended` with the properties RegisterId and OutageId; as for the card payment
// alert, the template is matched in `message` or in customDimensions["{OriginalFormat}"] (OpenTelemetry exporter). The lookback is the
// maximum window of a log alert (2 days); an outage open longer is reported by the 48 h warning in the app.
resource fiscalOutageOpen 'Microsoft.Insights/scheduledQueryRules@2023-03-15-preview' = {
  name: 'alert-kilian-${environmentName}-fiscal-outage'
  location: location
  kind: 'LogAlert'
  properties: {
    displayName: 'kilian ${environmentName}: fiscal outage without end'
    description: 'A fiscal outage opened more than 4 hours ago has no matching end event.'
    severity: 2
    enabled: true
    scopes: [appInsightsId]
    evaluationFrequency: 'PT1H'
    windowSize: 'P2D'
    criteria: {
      allOf: [
        {
          query: '''
let opened = traces
| where timestamp > ago(2d) and timestamp < ago(4h)
| where message startswith "FiscalOutage opened" or tostring(customDimensions["{OriginalFormat}"]) startswith "FiscalOutage opened"
| extend RegisterId = tostring(customDimensions.RegisterId), OutageId = tostring(customDimensions.OutageId)
| project timestamp, RegisterId, OutageId;
let ended = traces
| where timestamp > ago(2d)
| where message startswith "FiscalOutage ended" or tostring(customDimensions["{OriginalFormat}"]) startswith "FiscalOutage ended"
| extend OutageId = tostring(customDimensions.OutageId)
| distinct OutageId;
opened
| join kind=leftanti ended on OutageId
'''
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
        }
      ]
    }
    actions: { actionGroups: [actionGroup.id] }
  }
}
