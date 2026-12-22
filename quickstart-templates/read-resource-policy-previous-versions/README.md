# Read previous resource policy versions

These examples demonstrate native-parent authoring for existing versions of
custom and built-in policy definitions in the public Microsoft Graph
`beta/1.0.0` types. They do not create or update policy versions.

## Dependency gates

Use these examples only when **all** of the following are available together:

- Generated extension types containing serialized `ResourceParentType` metadata
  on the child's body `parent` property.
- A Bicep compiler that understands that contract, supplies lexical parents,
  and projects parent identifiers. Bicep **0.48.1 does not satisfy this gate**.
  No minimum released compiler version is established here.
- A Graph extension runtime supporting the emitted ERP previous-version
  selectors. For native FIC authoring below, it must also support a separate
  application `uniqueName` and leaf credential `name`.

The package reference is an authoring target, **not** evidence that the updated
package is published or a compatible runtime is deployed. Local compilation does
not verify Graph permissions, tenant state, or either runtime host.

## Explicit parent

[`main.bicep`](main.bicep) uses an explicit resource parent:

```bicep
resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName
}

resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {
  parent: customDefinition
  version: policyVersion
}
```

## Lexical parent

[`nested.bicep`](nested.bicep) expresses the same relationship by nesting:

```bicep
resource customDefinition 'Microsoft.Graph/resourcePolicyDefinitions@beta' existing = {
  uniqueName: policyDefinitionUniqueName

  resource custom 'previousVersions@beta' existing = {
    version: policyVersion
  }
}

output customPolicy string = customDefinition::custom.policy
```

Both files cover `resourcePolicyDefinitions` and
`resourcePolicyBuiltInDefinitions`. Each child requires its matching parent
resource and the **leaf** `version`, such as `1.0.0`. Do not author
`policyDefinitionUniqueName`, `name`, or `uniqueName` on the ERP child, or use a
composite `policy/version` name. `policyDefinitionUniqueName` is an emitted wire
selector projected from the parent's `uniqueName`, not a public child property.
The author's `parent` is write-only and is not sent as a parent object.

The synthetic defaults are compiler-test constants, not policies provisioned by
these examples. After satisfying the dependency gates, supply actual policy
unique names and an existing leaf version for your tenant. The resources are
GET-only: neither a standalone nor a nested declaration makes writes valid.
`policy`, `paramsSchema`, `lastModifiedDateTime`, and `id` remain read-only.

## FIC compatibility

The same native forms are additive for
`Microsoft.Graph/applications/federatedIdentityCredentials` in public
`beta/1.0.0` and `v1.0/1.0.0`. With a native parent, use only the leaf name:

```bicep
resource application 'Microsoft.Graph/applications@beta' existing = {
  uniqueName: 'synthetic-application'
}

resource credential 'Microsoft.Graph/applications/federatedIdentityCredentials@beta' existing = {
  parent: application
  name: 'synthetic-credential'
}

output credentialId string = credential.id
```

Alternatively, put `resource credential 'federatedIdentityCredentials@beta'`
inside `application` and omit `parent`. Unlike ERP, FIC's native parent is
optional for compatibility: existing templates using a composite
`name: 'application-unique-name/credential-name'`, including existing nested
composite-name templates, must continue to compile unchanged. They do not need
to migrate to leaf names.

For nested legacy declarations, the native-aware compiler preserves the
composite `name` or its exact legacy expression and also emits a hidden
application `uniqueName` selector. These are compiler-produced wire details,
not extra authorable child properties.

This preserves template **source** with the patched compiler/new types, not
compatibility with the old compiler binary. The installed, unmodified 0.48.1 CLI
rejects the whole new-kind archive (exit 1, no ARM JSON), including for legacy
FIC source. No new Graph extension version is introduced; coordinated tool/type
rollout is a release gate, and the compiler must contain the capability.

FIC writes still require their normal credential properties. Native nesting
emits a separate child resource operation, **not** a
`federatedIdentityCredentials` deep insert into the application's Graph payload.

## Offline acceptance

The compiler tests package the real embedded generated types and compile both
examples, replacing only the registry reference with a local archive. Positive
cases require zero diagnostics and a Graph-dependent output (`policy` for ERP,
`id` for FIC); a folded identifier output alone cannot prove a read.

Compiler acceptance does not execute ARM expression evaluation or dispatch.
Both-host runtime equivalence proof currently covers only the literal legacy
mixed-selector cases. It does not validate interpolated runtime compatibility;
the real ARM-evaluator/dispatch boundary remains a separate evidence gap until
that proof is supplied.
The current four-case evaluator probe is blocked at that boundary, with zero
evaluated payloads and zero reference-hook calls. Passing compiler acceptance
must not be represented as interpolated ARM dispatch validation.

Inputs, untouched compiler-produced templates, diagnostics, archive hashes, and
compiler identity are retained under the test output's
`artifacts/previousVersions/`. In particular:

- `previousVersions-both-parents-literal.json`: explicit ERP parents,
  `custom` and `builtin` resource symbols, `synthetic-policy` / `1.0.0`.
- `previousVersions-both-parents-nested-literal.json`: lexical ERP parents,
  `customDefinition::custom` and `builtinDefinition::builtin` symbols.
- `fic-{beta|v1.0}-{explicit|nested|legacy|legacy-nested}-{read|write}-literal.json`:
  synthetic FIC producer variants using `synthetic-application` and
  `synthetic-credential`.

These are artifacts of an actual successful test run, not checked-in or
hand-authored ARM templates. See [CONTRIBUTING.md](../../CONTRIBUTING.md#validate-generated-native-parent-types)
for the tooling and validation gates. Compiler warnings for invalid declarations
are not runtime authorization or validation; the runtime must independently
reject unsupported writes and malformed selectors.
