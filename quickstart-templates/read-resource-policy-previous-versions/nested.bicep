// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Nested declarations still require the full parent/child identifier; see README.md.
extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/beta:1.0.0'

param policyDefinitionUniqueName string = 'synthetic-policy'
param builtInPolicyDefinitionUniqueName string = 'synthetic-policy'
param policyVersion string = '1.0.0'

resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName

  resource custom 'previousVersions@beta' existing = {
    version: '${customDefinition.uniqueName}/${policyVersion}'
  }
}

resource builtinDefinition 'Microsoft.Graph/resourcePolicyBuiltInDefinitions@beta' existing = {
  uniqueName: builtInPolicyDefinitionUniqueName

  resource builtin 'previousVersions@beta' existing = {
    version: '${builtinDefinition.uniqueName}/${policyVersion}'
  }
}

output customVersion string = customDefinition::custom.version
output builtinVersion string = builtinDefinition::builtin.version
output customPolicy string = customDefinition::custom.policy
output builtinPolicy string = builtinDefinition::builtin.policy
