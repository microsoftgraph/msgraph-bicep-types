# Read previous resource policy versions

These examples read existing versions of custom and built-in policy definitions
using public Microsoft Graph `beta/1.0.0` types. Both families are GET-only.

## Explicit object parent

[`main.bicep`](main.bicep) passes the containing definition as an ordinary typed
object with a required string `uniqueName`:

```bicep
resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName
}

resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {
  parent: customDefinition
  version: policyVersion
}
```

[`nested.bicep`](nested.bicep) uses the same explicit property inside the parent:

```bicep
resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName

  resource custom 'previousVersions@beta' existing = {
    parent: customDefinition
    version: policyVersion
  }
}

output customPolicy string = customDefinition::custom.policy
```

The explicit `parent:` is required **even when nested**. Stock Bicep requires a
direct resource reference for this property; do not replace it with an object
literal. Compilation does not prove that the referenced resource has the
required `uniqueName` or belongs to the expected policy family. The provider
validates the evaluated `uniqueName`. Choose the correct parent;
the child's resource type selects the custom or built-in Graph collection.

Use the natural leaf `version`, such as `1.0.0`, not a composite policy/version
name. Do not author child `name`, `uniqueName`, or
`policyDefinitionUniqueName`. `policy`, `paramsSchema`,
`lastModifiedDateTime`, and `id` are read-only.

## Compilation and runtime boundary

The supported stock Bicep **0.48.1** compiler emits
`parent: "[reference('customDefinition')]"` and a dependency on that parent.
It reads the **whole parent**, not an identifier projection. ARM must evaluate
that expression before dispatching the child to the provider.

The provider's identity contract is `parent: { uniqueName: '...' }` plus leaf
`version` on readback and subsequent identifiers. It must not return the full
parent policy snapshot. Local compilation does not verify ARM evaluation,
dispatch, deployed provider support, Graph permissions, or tenant state.
The registry reference does not prove that corrected types are published.
Use real tenant policy names only after those separate release gates are met.

FIC authoring is unchanged: continue using the existing composite
`name: 'application-unique-name/credential-name'` contract. These changes add
neither native FIC parents nor compiler/shared-type dependencies.

## Offline acceptance

The tests package the real generated type graphs using the pinned shared
submodule and released `Azure.Bicep.Types` dependency. Every positive case must
compile with zero diagnostics using stock Bicep 0.48.1. Negative controls cover
missing/malformed identity, omitted nested parents, forbidden flat selectors,
read-only outputs, and non-`existing` declarations. Historical and current FIC
composite-name controls preserve independent child operations.

Actual compiler inputs, untouched ARM templates, diagnostics, compiler identity,
and archive hashes are retained under the test output's
`artifacts/previousVersions/`:

| Fixture | Symbols |
|---|---|
| `previousVersions-both-parents[-literal].json` | `custom`, `builtin` |
| `previousVersions-both-parents-nested[-literal].json` | `customDefinition::custom`, `builtinDefinition::builtin` |

Literal fixtures use `synthetic-policy` / `1.0.0` and no parameters. Their parent
properties **remain ARM expressions**; they are not evaluated runtime requests.
Feed the unchanged producer output through a real ARM expression evaluator and
both runtime hosts separately. Offline evaluation with synthetic parent readback
does not establish live ARM service behavior or authorize deployment.

See [CONTRIBUTING.md](../../CONTRIBUTING.md#validate-generated-object-parent-types).
