// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Use the full parent/child identifier and no parent property; see README.md.
extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/beta:1.0.0'

param policyDefinitionUniqueName string = 'synthetic-policy'
param builtInPolicyDefinitionUniqueName string = 'synthetic-policy'
param policyVersion string = '1.0.0'

resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName
}

resource builtinDefinition 'Microsoft.Graph/resourcePolicyBuiltInDefinitions@beta' existing = {
  uniqueName: builtInPolicyDefinitionUniqueName
}

resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {
  version: '${customDefinition.uniqueName}/${policyVersion}'
}

resource builtin 'Microsoft.Graph/resourcePolicyBuiltInDefinitions/previousVersions@beta' existing = {
  version: '${builtinDefinition.uniqueName}/${policyVersion}'
}

output customVersion string = custom.version
output builtinVersion string = builtin.version
output customPolicy string = custom.policy
output builtinPolicy string = builtin.policy
