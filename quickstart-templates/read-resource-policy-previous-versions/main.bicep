// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

extension 'br:mcr.microsoft.com/bicep/extensions/microsoftgraph/beta:1.0.0'

param policyDefinitionUniqueName string = 'test-policy'
param builtInPolicyDefinitionUniqueName string = 'test-built-in-policy'
param policyVersion string = '1.2.3'

resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {
  policyDefinitionUniqueName: policyDefinitionUniqueName
  version: policyVersion
}

resource builtin 'Microsoft.Graph/resourcePolicyBuiltInDefinitions/previousVersions@beta' existing = {
  policyDefinitionUniqueName: builtInPolicyDefinitionUniqueName
  version: policyVersion
}

output customVersion string = custom.version
output builtinVersion string = builtin.version
output customPolicy string = custom.policy
output builtinPolicy string = builtin.policy
