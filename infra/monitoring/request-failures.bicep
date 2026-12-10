// Review and merge with any existing workspace transformation DCR before deployment.
param name string
param location string = resourceGroup().location
param workspaceResourceId string
@description('Application Insights cloud role names for the API and MCP Function Apps.')
param apiRoleName string
param mcpRoleName string

resource rule 'Microsoft.Insights/dataCollectionRules@2023-03-11' = {
  name: name
  location: location
  kind: 'WorkspaceTransforms'
  properties: {
    destinations: {
      logAnalytics: [
        {
          name: 'workspace'
          workspaceResourceId: workspaceResourceId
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
        transformKql: 'source | extend Success = iff(AppRoleName in (\'${apiRoleName}\', \'${mcpRoleName}\') and toint(ResultCode) >= 400 and toint(ResultCode) < 600, false, Success)'
      }
    ]
  }
}

output ruleId string = rule.id
