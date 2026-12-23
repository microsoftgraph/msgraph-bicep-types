# Create and assign custom and built-in Microsoft Entra resource policies (preview)

This sample creates a custom policy from a local Rego file, assigns it, then reads and assigns a built-in policy. 

It uses Microsoft Graph beta types.

## Details

| Policy | Behavior |
|---|---|
| Custom: **Require an initial application owner** | Requires at least one `owners@odata.bind` entry when creating an application. It doesn't check owner retention on updates or validate the referenced owners; Microsoft Graph validates those references. |
| Built-in: **Require a department prefix for application names** | Requires supplied application names to start with an allowed, case-sensitive prefix and contain no banned words. Applies to application creation and updates that supply a display name. |

`main.bicep` loads `require-application-owner.rego` with `loadTextContent()`. By default, it reads `ms_catalog_enforce_application_name_prefix` through an `existing` Bicep resource and creates a separate assignment for each policy. Neither policy needs a privileged-read app.

Both assignments are enabled at tenant scope (`/`) and default to **report-only** (`doNotEnforce`). Review their effects before choosing `enforce`, which can block application operations across the tenant.

## Prerequisites

- A valid **Azure subscription**: If you don't own an Azure subscription, [create a free account](https://azure.microsoft.com/free/) before you begin.
- An **Azure resource group** that you can deploy to in the target Microsoft Entra tenant, or [deploy without an Azure subscription](https://learn.microsoft.com/graph/templates/how-to-deploy-without-azure-sub?view=graph-bicep-1.0&tabs=CLI).
- A valid **Microsoft Entra Identity Governance license** in the target Microsoft Entra tenant.
- [Bicep tools for authoring and deployment](https://learn.microsoft.com/graph/templates/quickstart-install-bicep-tools). The minimum required Bicep CLI version for this sample is [v0.50.24](https://github.com/Azure/bicep/releases/tag/v0.50.24). The sample pins the Microsoft Graph beta extension to `1.0.0` in `bicepconfig.json`.
- Have the requisite **Microsoft Entra roles** to deploy this template interactively:

  - [Resource Policy Administrator](https://learn.microsoft.com/entra/identity/role-based-access-control/permissions-reference#resource-policy-administrator) to create the custom policy definition, read the built-in definition, and manage both policy assignments.

Activate eligible roles before signing in. For app-only deployments, see the [Graph Bicep permissions guidance](https://learn.microsoft.com/graph/templates/permissions-reference).

Check that the custom definition name `quickstart_require_application_owner` and your chosen assignment names are unused in active and deleted resources. Reusing an existing name can update that resource.

## Configure the parameters

Edit `main.bicepparam`:

| Parameter | Guidance |
|---|---|
| `customAssignmentUniqueName` | An unused, stable name for the custom policy assignment. |
| `builtInAssignmentUniqueName` | A different unused, stable name for the built-in policy assignment. |
| `builtInPolicyUniqueName` | The built-in policy to read and assign. Defaults to `ms_catalog_enforce_application_name_prefix`. |
| `allowedDepartments` | Nonempty, case-sensitive application name prefixes. The example uses `Sales-` and `Engineering-`. |
| `bannedWords` | Case-insensitive substrings to reject in application names. An empty array adds no banned words. |
| `builtInPolicyVersion` | The exact built-in version to assign; initially `1.0.0`. Review its parameter schema before changing versions. |
| `enforcementMode` | Keep `doNotEnforce` to observe decisions. Select `enforce` only when ready to apply both policies. |

Custom definition and assignment names start with an ASCII letter, contain only ASCII letters, digits or underscores, and have at most 128 characters. The prefixes `microsoft` and `ms` are reserved regardless of case; custom definition names `utils` and `input` are also reserved.

The custom definition's `uniqueName` matches the Rego package name. If you rename it, change both the Bicep declaration and Rego package. For policy-content changes, increase the Rego package version and update the custom assignment's pinned version in `main.bicep`.

The built-in assignment stays pinned to `builtInPolicyVersion`; a newer catalog version doesn't automatically update it. If you select a different built-in policy, choose its version and adjust the assignment's `params` in `main.bicep` to match its parameter schema.

## Deploy the Bicep template

Run these commands from this sample's directory:

```powershell
az login --tenant <tenant-id>
az account set --subscription <subscription-id>
```

Compile the template and parameter file without deploying:

```powershell
az bicep build --file .\main.bicep
az bicep build-params --file .\main.bicepparam
```

Deploy with the edited parameters:

```powershell
az deployment group create --resource-group <resource-group> --name resource-policy-custom-and-built-in --parameters .\main.bicepparam
```

The outputs identify the custom definition, the built-in definition's current catalog version, and both assignments with their assigned versions and enforcement modes.

## Verify the deployment

Confirm both assignments have the intended policy name, pinned version, parameters and enforcement mode. Follow the [resource policy testing guidance](https://learn.microsoft.com/entra/id-governance/tenant-governance/resource-policy-test-troubleshoot) to simulate application-creation requests without creating applications.

With the example prefixes and no banned words, compare these cases using valid owner references:

| Application name | Initial owners | Custom policy | Built-in policy |
|---|---|---|---|
| `Sales-Inventory` | At least one | Compliant | Compliant |
| `Inventory` | At least one | Compliant | Violation |
| `Sales-Inventory` | Omitted | Violation | Compliant |
| `Inventory` | Omitted | Violation | Violation |

In report-only mode, a violation doesn't block the request. When testing assigned policies, inspect each assignment's decision rather than relying only on `isBlocked`; other tenant assignments can also apply.

## Clean up a test deployment

1. Delete the two test assignments using their unique names and `DELETE /beta/admin/resourcePolicy/assignments/<assignment-unique-name>`.
2. Delete the test custom definition with `DELETE /beta/admin/resourcePolicy/definitions/quickstart_require_application_owner`, after confirming no remaining assignment references it.
3. Verify that only the intended test resources were removed. Don't delete the Microsoft-managed built-in definition.
