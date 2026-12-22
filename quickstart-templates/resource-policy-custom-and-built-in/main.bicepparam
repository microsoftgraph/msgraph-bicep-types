using './main.bicep'

// Choose unused assignment names, then keep them stable for redeployments.
param customAssignmentUniqueName = 'quickstart_application_owner'
param builtInAssignmentUniqueName = 'quickstart_application_naming'

param builtInPolicyUniqueName = 'ms_catalog_enforce_application_name_prefix'
param allowedDepartments = [
  'Sales-'
  'Engineering-'
]
param bannedWords = []

// Keep version changes and enforcement explicit.
param builtInPolicyVersion = '1.0.0'
param enforcementMode = 'doNotEnforce'
