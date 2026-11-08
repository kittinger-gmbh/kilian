// Monthly budget for the environment's resource group with alerts at 80/100 % (research R6).
param environmentName string
param amount int = 10
param contactEmail string
@description('First day of a month, yyyy-MM-01. Azure rejects changes to the start date of an existing budget, so this must be a fixed value (never utcNow()).')
param startDate string = '2026-10-01'

var thresholds = [80, 100]

resource budget 'Microsoft.Consumption/budgets@2023-05-01' = {
  name: 'budget-kilian-${environmentName}'
  properties: {
    category: 'Cost'
    amount: amount
    timeGrain: 'Monthly'
    timePeriod: { startDate: startDate }
    notifications: toObject(thresholds, t => 'actual-${t}', t => {
      enabled: true
      operator: 'GreaterThanOrEqualTo'
      threshold: t
      thresholdType: 'Actual'
      contactEmails: [contactEmail]
    })
  }
}
