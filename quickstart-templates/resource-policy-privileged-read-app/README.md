# Configure a privileged-read app for Microsoft Entra resource policy (preview)

This sample configures a customer-owned application for Microsoft Graph reads made by resource policies through `fetchAsPolicy()`, independently of the caller's read permissions. It implements the [privileged-read app setup](https://learn.microsoft.com/entra/id-governance/tenant-governance/resource-policy-privileged-read-app) in a single Bicep template.

Use this sample in the global cloud with a tenant enabled for the Microsoft Entra resource policy preview. It uses Microsoft Graph beta types.

## Details

The template creates a single-tenant application, service principal, federated identity credential, and selected Microsoft Graph application-permission grants. It obtains the credential subject through `Microsoft.Graph/resourcePolicyFederatedIdentityCredentialSubject`, then sets `privilegedReadSetting.appId` after the credential and grants are deployed.

It doesn't create a client secret, output the credential subject, or deploy policy definitions or assignments.

> [!IMPORTANT]
> Activation changes tenant-wide configuration and can affect every policy that uses `fetchAsPolicy()`. Record the current configuration before deployment and coordinate the change with the administrators responsible for those policies. The template doesn't provide an `If-Match` condition or automatic rollback.

## Prerequisites

- A valid **Azure subscription**: If you don't own an Azure subscription, [create a free account](https://azure.microsoft.com/free/) before you begin.
- An **Azure resource group** in the target Microsoft Entra tenant, with permission to deploy to it, such as the Azure Contributor role at that scope.
- [Bicep tools for authoring and deployment](https://learn.microsoft.com/graph/templates/quickstart-install-bicep-tools), with Bicep CLI [v0.50.24](https://github.com/Azure/bicep/releases/tag/v0.50.24) or later. The sample pins the Microsoft Graph beta extension to `1.0.0` in `bicepconfig.json`.
- For an interactive deployment, the required **Microsoft Entra roles**:

  - Permission to create applications. [Users have this permission by default](https://learn.microsoft.com/entra/fundamentals/users-default-permissions#compare-member-and-guest-default-permissions). If [admins have disabled this default](https://learn.microsoft.com/entra/fundamentals/users-default-permissions#restrict-member-users-default-permissions), you need at least the [Application Developer](https://learn.microsoft.com/entra/identity/role-based-access-control/permissions-reference#application-developer) role.
  - [Privileged Role Administrator](https://learn.microsoft.com/entra/identity/role-based-access-control/permissions-reference#privileged-role-administrator) to grant Microsoft Graph application permissions to the privileged-read app.
  - **Resource Policy Administrator** to read and update resource policy configuration. See the [privileged-read app setup prerequisites](https://learn.microsoft.com/entra/id-governance/tenant-governance/resource-policy-privileged-read-app#prerequisites).

Activate eligible roles before signing in. For app-only deployments, the deployment identity needs the applicable consented [Microsoft Graph application permissions](https://learn.microsoft.com/graph/templates/permissions-reference).

The deployment identity's setup permissions are separate from the new application's read permissions. Don't grant application-management or policy-management permissions to the privileged-read application.

## Configure the parameters

Edit `main.bicepparam` before deployment:

| Parameter | Guidance |
|---|---|
| `applicationUniqueName` | Replace the example with an unused name in the target tenant. Check both active and deleted applications. Keep this immutable name stable for retries and redeployments; reusing another application's name can target that application. |
| `applicationDisplayName` | Choose a recognizable display name. It doesn't need to be unique. |
| `graphReadPermissionNames` | Supply a nonempty list of distinct Microsoft Graph **application** permission names, limited to the read access required by your policies. |

`Application.Read.All` is an example. Select only the read permissions required by your policies, using the API reference for each read. Permission names must exactly match enabled Microsoft Graph application roles. The template doesn't check whether a permission is read-only or least privileged. Removing a permission from the parameter list doesn't revoke an existing grant.

## Record the current configuration

Using an authorized Microsoft Graph client in the target tenant, read:

```http
GET https://graph.microsoft.com/beta/admin/resourcePolicy/configuration
```

Save `privilegedReadSetting.appId`, including a possible `null` value, and `@odata.etag` if present, so you can restore the configuration if needed.

## Deploy the Bicep template

Run these commands from this sample's directory. Sign in to the target tenant and select the subscription associated with the resource group:

```powershell
az login --tenant <tenant-id>
az account set --subscription <subscription-id>
```

You can compile the template and parameter file without deploying:

```powershell
az bicep build --file .\main.bicep
az bicep build-params --file .\main.bicepparam
```

Deploy the complete template with the edited parameters:

```powershell
az deployment group create --resource-group <resource-group> --name resource-policy-privileged-read-app --parameters .\main.bicepparam
```

The parameter file's `using` declaration selects `main.bicep`. The outputs are `applicationClientId`, `applicationObjectId`, and `servicePrincipalObjectId`.

### If configuration activation fails

You might receive a `BadRequest` stating that the application couldn't be used for privileged read and must have a federated identity credential (FIC). Immediately after creating the app and credential, this is likely due to a propagation delay.

Wait briefly, then rerun the same deployment command with the **unchanged template and parameters**, including the same application unique name. Before retrying, check that another administrator hasn't changed the configuration. If the error persists, verify the credential's issuer, audience and computed subject against the [setup guidance](https://learn.microsoft.com/entra/id-governance/tenant-governance/resource-policy-privileged-read-app#create-the-federated-identity-credential) and capture deployment diagnostics for support.

## Verify the deployment

Before deploying dependent policies, perform the [live privileged-read validation](https://learn.microsoft.com/entra/id-governance/tenant-governance/resource-policy-privileged-read-app#validate-a-live-privileged-read) for the actual reads your policies require. Saving the app ID alone doesn't verify read permissions or end-to-end privileged reads.

## Restore and clean up a test deployment

1. Read the current configuration again. Confirm it still refers to this sample's application, rather than a concurrent administrator's replacement.
2. Restore the previously recorded app ID, or `null` if it was unconfigured, with `PATCH /beta/admin/resourcePolicy/configuration`. Set `privilegedReadSetting.appId` to that value and pass the exact **current** ETag in `If-Match` when present. Follow the [configuration update API](https://learn.microsoft.com/graph/api/resourcepolicyconfiguration-update?view=graph-rest-beta). After `412 Precondition Failed`, reread the configuration and resolve the concurrent change before proceeding.
3. Read back the configuration and verify restoration **before** deleting the test application or its credentials.
4. Delete only the test-owned application and verify that its service principal and grants are also removed. Application soft deletion can reserve its unique name during the retention period.
