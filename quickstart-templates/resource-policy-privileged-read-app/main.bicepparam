using './main.bicep'

// Replace this value with an unused name, then keep it stable for redeployments.
param applicationUniqueName = 'replace-with-unused-application-unique-name'
param applicationDisplayName = 'Resource policy privileged-read app'

// Illustrative only: select the read permissions required by your policies.
param graphReadPermissionNames = [
  'Application.Read.All'
]
