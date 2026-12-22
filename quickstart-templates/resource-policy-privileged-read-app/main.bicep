extension microsoftGraphBeta

// Provision a privileged-read app and activate it for resource policies.
// The deployment identity's setup permissions are separate from the app's read permissions.

@description('An unused, stable application unique name in the tenant.')
@minLength(1)
param applicationUniqueName string

@description('Display name for the privileged-read application.')
@minLength(1)
param applicationDisplayName string

@description('Distinct Microsoft Graph application-permission names required by the policies, such as Application.Read.All.')
@minLength(1)
param graphReadPermissionNames string[]

var graphAppId = '00000003-0000-0000-c000-000000000000'
var graphAppRoles = microsoftGraph.appRoles

// Resolve application-permission names against the tenant's Microsoft Graph service principal.
resource microsoftGraph 'Microsoft.Graph/servicePrincipals@beta' existing = {
  appId: graphAppId
}

resource privilegedApp 'Microsoft.Graph/applications@beta' = {
  uniqueName: applicationUniqueName
  displayName: applicationDisplayName
  signInAudience: 'AzureADMyOrg'

  // Trust only this app's computed ERP subject, using the global service's issuer and audience.
  resource privilegedReadFic 'federatedIdentityCredentials@beta' = {
    name: '${privilegedApp.uniqueName}/entra-resource-policy'
    issuer: '${environment().authentication.loginEndpoint}${tenant().tenantId}/v2.0'
    subject: privilegedReadSubject.value
    audiences: [
      'api://AzureADTokenExchange'
    ]
  }
}

// Compute the subject from the app's client ID; do not construct it or output its value.
resource privilegedReadSubject 'Microsoft.Graph/resourcePolicyFederatedIdentityCredentialSubject@beta' existing = {
  appId: privilegedApp.appId
}

// Permission grants target the app's service principal, not the application object.
resource privilegedAppSp 'Microsoft.Graph/servicePrincipals@beta' = {
  appId: privilegedApp.appId
}

// Grant only the explicitly selected Microsoft Graph application permissions.
resource graphRoleGrants 'Microsoft.Graph/appRoleAssignedTo@beta' = [for permissionName in graphReadPermissionNames: {
  appRoleId: filter(graphAppRoles, role => role.value == permissionName && role.isEnabled && contains(role.allowedMemberTypes, 'Application'))[0].id
  principalId: privilegedAppSp.id
  resourceId: microsoftGraph.id
}]

// Activation changes tenant-wide configuration. Prepare the credential and grants first.
resource policyConfig 'Microsoft.Graph/resourcePolicyConfiguration@beta' = {
  name: 'default'
  privilegedReadSetting: {
    appId: privilegedApp.appId
  }
  dependsOn: [
    privilegedApp::privilegedReadFic
    graphRoleGrants
  ]
}

output applicationClientId string = privilegedApp.appId
output applicationObjectId string = privilegedApp.id
output servicePrincipalObjectId string = privilegedAppSp.id
