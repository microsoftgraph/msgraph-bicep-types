# Read previous resource policy versions

These examples read existing versions of custom and built-in policy definitions
using public Microsoft Graph `beta/1.0.0` types. Both families are GET-only.

## Fully qualified child identifier

The required `version` uses the full `<parentUniqueName>/<version>` format,
for example `synthetic-policy/1.0.0`. The `parent` property is **not supported**.
This follows the
[Microsoft Graph child-resource convention](https://learn.microsoft.com/en-us/graph/templates/bicep/known-issues-graph-bicep#child-resources).

[`main.bicep`](main.bicep) declares the child outside its parent:

```bicep
resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName
}

resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {
  version: '${customDefinition.uniqueName}/${policyVersion}'
}
```

[`nested.bicep`](nested.bicep) declares the child inline:

```bicep
resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName

  resource custom 'previousVersions@beta' existing = {
    version: '${customDefinition.uniqueName}/${policyVersion}'
  }
}

output customPolicy string = customDefinition::custom.policy
```

**Nesting does not qualify a leaf-only version.** Both forms must explicitly
include the parent identifier in `version`. The same rule applies to
`resourcePolicyBuiltInDefinitions/previousVersions`.

Literal or parameter-only identifiers are also supported:

```bicep
resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {
  version: '${policyDefinitionUniqueName}/${policyVersion}'
}
```

A resource-property reference implies its dependency; nesting alone does not.
Literal/parameter forms are independent reads of existing
resources. A literal full identifier uses `version: 'synthetic-policy/1.0.0'`.
The general Learn guidance recommends explicit dependencies for plain-text
identifiers when dependency ordering is required. However, stock 0.48.1 warns
on `dependsOn` for these `existing` ERP declarations; use the reference-based
quickstarts when ordering is required, rather than suppressing that warning.

Do not author child `parent`, `name`, `uniqueName`, or
`policyDefinitionUniqueName`. `policy`, `paramsSchema`,
`lastModifiedDateTime`, and `id` are read-only. The synthetic defaults are test
identifiers, not provisioned tenant resources.

## Compilation and runtime boundary

Stock Bicep **0.48.1** compiles these forms using the original shared types and
released dependencies. It emits only the full `version` identifier, preserving
actual `format`, `parameters`, and `reference` expressions. It does not infer the
parent's source family. Malformed literal identifiers produce BCP416 pattern
warnings, which do not prevent template emission. The provider must independently
reject leaf-only and malformed evaluated identities before calling Graph.

FIC authoring is unchanged: continue using its existing composite
`name: 'application-unique-name/credential-name'` contract. No compiler fork,
native parent type, or new Graph extension version is introduced.

## Offline acceptance

The compiler suite packages the real generated type graphs. Every supported
positive case requires zero diagnostics; controls cover missing identity,
unsupported parent properties, read-only outputs, and non-`existing` resources.
Malformed-string controls demonstrate the compiler/runtime validation boundary.
Current and historical FIC controls preserve their existing wire format.

| Actual producer fixture | Resource symbols |
|---|---|
| `previousVersions-both-parents-explicit-{literal,params,reference}.json` | `custom`, `builtin` |
| `previousVersions-both-parents-nested-{literal,params,reference}.json` | `customDefinition::custom`, `builtinDefinition::builtin` |

Inputs, unchanged compiler templates, diagnostics, compiler identity, and archive
hashes are retained under the test output's `artifacts/previousVersions/`, or the
directory specified by `BICEP_COMPILATION_ARTIFACTS`. Literal fixtures contain
`synthetic-policy/1.0.0` and no parameters; parameter/reference fixtures retain
synthetic parameter defaults and actual ARM expressions.

Feed unchanged producer output through a real ARM expression evaluator and both
runtime hosts separately. Offline evaluation with synthetic parent readback
does not prove live ARM dispatch, provider rollout, permissions, Graph behavior,
or registry publication. No deployment or publication is performed by the suite.

See [CONTRIBUTING.md](../../CONTRIBUTING.md#validate-generated-fully-qualified-child-types).
