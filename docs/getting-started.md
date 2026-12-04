# Getting started

Go to [Bicep templates for Microsoft Graph](https://aka.ms/graphbicep).

## Read-only authoring corrections in 1.0.0 and 1.1.0-preview

The 1.0.0 and 1.1.0-preview type definitions correct ordinary resource-body writes for these properties in both the `v1.0` and `beta` API versions:

| Resource | Read-only properties |
|---|---|
| `Microsoft.Graph/groups` | `isManagementRestricted`, `serviceProvisioningErrors` |
| `Microsoft.Graph/applications` | `disabledByMicrosoftStatus`, `verifiedPublisher` |
| `Microsoft.Graph/servicePrincipals` | `disabledByMicrosoftStatus` |

These properties remain available for reads and outputs. Assignments produce read-only warnings with Bicep 0.48.1; builds still succeed, but custom gates that reject warnings can fail. Remove these assignments from resource declarations. This corrects the authoring contract, not the underlying service behavior or permissions, and preserves each version's existing relationship shapes. Updating these source artifacts does not replace already-published or cached extension packages.

`isManagementRestricted` reflects restricted-management administrative-unit membership; it is not a switch for placing a group in an administrative unit. `serviceProvisioningErrors` is service-produced diagnostic state. See the [group contract](https://learn.microsoft.com/en-us/graph/api/resources/group?view=graph-rest-1.0) and the [confirmed provisioning-error annotation gap](https://github.com/microsoftgraph/msgraph-bicep-types/issues/257#issuecomment-3184478843).

`disabledByMicrosoftStatus` is Microsoft-controlled status, not a way to enable or disable an application. See [application](https://learn.microsoft.com/en-us/graph/api/resources/application?view=graph-rest-1.0) and [service principal](https://learn.microsoft.com/en-us/graph/api/resources/serviceprincipal?view=graph-rest-1.0) contracts and the [confirmed read-only behavior](https://github.com/microsoftgraph/msgraph-bicep-types/issues/260).

Application publisher verification requires the separate [setVerifiedPublisher action](https://learn.microsoft.com/en-us/graph/api/application-setverifiedpublisher?view=graph-rest-1.0); setting `verifiedPublisher` in a Bicep resource body is not supported. This patch does not add that action or app-only verification.

Service-principal `appRoles`, `addIns`, supported URLs, and `servicePrincipalNames` are deliberately not made globally read-only. Writability depends on the property, service-principal type, and whether values originate from the backing application. In particular, inherited application roles differ from service-principal-local roles, and additional service-principal names have hybrid-application restrictions. See [update servicePrincipal](https://learn.microsoft.com/en-us/graph/api/serviceprincipal-update?view=graph-rest-1.0) and [appRole](https://learn.microsoft.com/en-us/graph/api/resources/approle?view=graph-rest-1.0).
