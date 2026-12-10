@description('Name of the existing Log Analytics workspace.')
param workspaceName string

@description('Name shared by the API and MCP Function Apps, without their -api or -mcp suffix.')
param applicationPrefix string

@description('Azure region of the existing Log Analytics workspace.')
param location string

@description('Name for the workspace transformation data collection rule.')
param ruleName string = '${workspaceName}-request-outcomes'

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = {
  name: workspaceName
}

// Scope the transformation to these Function Apps; retain all other records and outcomes.
var transform = 'source | extend Success = iif((AppRoleName =~ \'${applicationPrefix}-api\' or AppRoleName =~ \'${applicationPrefix}-mcp\') and toint(ResultCode) >= 400 and toint(ResultCode) < 600, false, Success)'

resource requestOutcomeRule 'Microsoft.Insights/dataCollectionRules@2022-06-01' = {
  name: ruleName
  location: location
  kind: 'WorkspaceTransforms'
  properties: {
    destinations: {
      logAnalytics: [
        {
          name: 'workspace'
          workspaceResourceId: workspace.id
        }
      ]
    }
    dataFlows: [
      {
        streams: [
          'Microsoft-Table-AppRequests'
        ]
        destinations: [
          'workspace'
        ]
        transformKql: transform
      }
    ]
  }
}

output ruleId string = requestOutcomeRule.id
output transformKql string = transform
