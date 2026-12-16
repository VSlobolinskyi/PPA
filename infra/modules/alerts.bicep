// The operator hears before the free database's monthly allowance is gone: an action group that writes to the
// operator's address, and a metric alert on the allowance left.

@description('The name stem of the alert resources.')
param name string

@description('The resource id of the settlement database the allowance alert watches.')
param databaseId string

@description('The hosting profile: the allowance alert exists on the free profile only, since the paid database has no free allowance.')
@allowed([
  'free'
  'paid'
])
param profile string

@secure()
@description('The address the action group writes to. Secure, so a deployment\'s record keeps no copy of it.')
param alertEmail string

// The free tier gives each database 100,000 vCore-seconds of compute a month ("Build and test apps with the Azure SQL
// Database free tier", Microsoft Learn). The alert fires when less than half of that is left.
var freeAllowanceVCoreSeconds = 100000
var alertBelowVCoreSeconds = freeAllowanceVCoreSeconds / 2

resource operator 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: 'ag-${name}-operator'
  // Action groups are global resources.
  location: 'global'
  properties: {
    groupShortName: '${name}-ops'
    enabled: true
    emailReceivers: [
      {
        name: 'operator'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]
  }
}

// free_amount_remaining is the database's "Free amount remaining": vCore-seconds left this month, a count, sampled
// every 15 minutes at the finest (Azure Monitor's supported metrics for Microsoft.Sql/servers/databases). The lowest
// value in each hour is compared with the threshold, once an hour. The alert resolves itself once the allowance
// resets at the start of the next month.
resource allowanceAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = if (profile == 'free') {
  name: 'alert-${name}-free-allowance-half'
  location: 'global'
  properties: {
    description: 'The free database has used half of its monthly allowance of 100,000 vCore-seconds. When it is spent, the database pauses until the start of the next calendar month and the data routes answer 503.'
    severity: 2
    enabled: true
    scopes: [
      databaseId
    ]
    evaluationFrequency: 'PT1H'
    windowSize: 'PT1H'
    autoMitigate: true
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          criterionType: 'StaticThresholdCriterion'
          name: 'HalfTheFreeAllowanceLeft'
          metricNamespace: 'Microsoft.Sql/servers/databases'
          metricName: 'free_amount_remaining'
          operator: 'LessThan'
          threshold: alertBelowVCoreSeconds
          timeAggregation: 'Minimum'
        }
      ]
    }
    actions: [
      {
        actionGroupId: operator.id
      }
    ]
  }
}
