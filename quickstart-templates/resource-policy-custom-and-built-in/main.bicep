extension microsoftGraphBeta

// Create and assign a custom policy, then read and assign a Microsoft-managed policy.
// Both assignments use report-only mode unless you explicitly select enforcement.

@description('An unused, stable unique name for the custom policy assignment.')
@minLength(1)
@maxLength(128)
param customAssignmentUniqueName string

@description('An unused, stable unique name for the built-in policy assignment.')
@minLength(1)
@maxLength(128)
param builtInAssignmentUniqueName string

@description('The built-in policy to read and assign. Assignment parameters must match its schema.')
@minLength(1)
param builtInPolicyUniqueName string = 'ms_catalog_enforce_application_name_prefix'

@description('Case-sensitive application name prefixes allowed by the built-in policy.')
@minLength(1)
param allowedDepartments string[]

@description('Case-insensitive substrings the built-in policy disallows in application names.')
param bannedWords string[] = []

@description('The exact built-in policy version to assign. Changing the catalog version does not update this pin.')
param builtInPolicyVersion string = '1.0.0'

@description('Use doNotEnforce to observe policy decisions before choosing enforce.')
@allowed([
  'doNotEnforce'
  'enforce'
])
param enforcementMode string = 'doNotEnforce'

// The definition name and assignment version must match the package in the Rego file.
resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' = {
  uniqueName: 'quickstart_require_application_owner'
  rule: {
    policy: loadTextContent('./require-application-owner.rego')
  }
}

resource customAssignment 'Microsoft.Graph/resourcePolicyAssignments@beta' = {
  uniqueName: customAssignmentUniqueName
  isEnabled: true
  enforcementMode: enforcementMode
  scope: '/'
  assignedPolicy: {
    kind: 'policyDefinition'
    policyUniqueName: customDefinition.uniqueName
    version: '1.0.0'
  }
}

// Read the built-in definition; do not create or modify the Microsoft-managed policy.
resource builtInDefinition 'Microsoft.Graph/resourcePolicyBuiltInDefinitions@beta' existing = {
  uniqueName: builtInPolicyUniqueName
}

resource builtInAssignment 'Microsoft.Graph/resourcePolicyAssignments@beta' = {
  uniqueName: builtInAssignmentUniqueName
  isEnabled: true
  enforcementMode: enforcementMode
  scope: '/'
  assignedPolicy: {
    kind: 'policyDefinition'
    policyUniqueName: builtInDefinition.uniqueName
    version: builtInPolicyVersion
  }
  params: {
    allowed_departments: allowedDepartments
    banned_word_list: bannedWords
    client_appid_exclusion_list: []
  }
}

output customPolicy object = {
  uniqueName: customDefinition.uniqueName
  version: customDefinition.version
}

output builtInPolicy object = {
  uniqueName: builtInDefinition.uniqueName
  displayName: builtInDefinition.displayName
  currentVersion: builtInDefinition.version
}

output assignments array = [
  {
    uniqueName: customAssignment.uniqueName
    policyUniqueName: customAssignment.assignedPolicy.policyUniqueName
    version: customAssignment.assignedPolicy.version
    enforcementMode: customAssignment.enforcementMode
  }
  {
    uniqueName: builtInAssignment.uniqueName
    policyUniqueName: builtInAssignment.assignedPolicy.policyUniqueName
    version: builtInAssignment.assignedPolicy.version
    enforcementMode: builtInAssignment.enforcementMode
  }
]
