param name string
param location string

param projectName string = 'flowmate'
param deploymentName string
param modelName string = 'gpt-5.6-luna'
param modelVersion string = '2026-07-09'
param modelFormat string = 'OpenAI'
param deploymentSku string = 'GlobalStandard'

@minValue(1)
param capacity int = 1

resource account 'Microsoft.CognitiveServices/accounts@2025-06-01' = {
  name: name
  location: location
  kind: 'AIServices'
  sku: {
    name: 'S0'
  }
  properties: {
    allowProjectManagement: true
    customSubDomainName: name
    publicNetworkAccess: 'Enabled'
  }
}

resource deployment 'Microsoft.CognitiveServices/accounts/deployments@2024-10-01' = {
  parent: account
  name: deploymentName
  sku: {
    name: deploymentSku
    capacity: capacity
  }
  properties: {
    model: {
      format: modelFormat
      name: modelName
      version: modelVersion
    }
  }
}

resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' = {
  parent: account
  name: projectName
  location: location
  properties: {
    displayName: projectName
  }
}

output endpoint string = 'https://${name}.services.ai.azure.com/api/projects/${project.name}'
output name string = account.name
