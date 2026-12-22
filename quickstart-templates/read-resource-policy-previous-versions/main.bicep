// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

// Requires coordinated native-parent types, compiler, and runtime support; see README.md.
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
  parent: customDefinition
  version: policyVersion
}

resource builtin 'Microsoft.Graph/resourcePolicyBuiltInDefinitions/previousVersions@beta' existing = {
  parent: builtinDefinition
  version: policyVersion
}

output customVersion string = custom.version
output builtinVersion string = builtin.version
output customPolicy string = custom.policy
output builtinPolicy string = builtin.policy
