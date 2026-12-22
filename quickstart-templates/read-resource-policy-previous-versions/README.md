# Read previous resource policy versions

This example reads an existing version of both a custom policy definition and a
built-in policy definition using the public Microsoft Graph `beta/1.0.0` types.
It does not create or update policy versions.

Each child requires two separate identifiers:

```bicep
resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {
  policyDefinitionUniqueName: policyDefinitionUniqueName
  version: policyVersion
}
```

`policyDefinitionUniqueName` identifies the containing policy; `version` is the
natural Graph leaf version, for example `1.2.3`, including on readback. The same
properties are required for `resourcePolicyBuiltInDefinitions/previousVersions`.
Do not supply `name`, `uniqueName`, or `parent`, and do not combine the policy name
and version into one selector. Native Bicep nesting does not supply the parent
identifier for this extension.

`main.bicep` contains both resource types and returns their versions and policy
text. Supply the unique names and an existing version for policies in your
tenant. Use only a registry package and runtime that contain this corrected
contract: the registry reference in this example alone does not establish that
the correction has been published or deployed.

The compiler tests compile this exact example against the locally generated
types, substituting only the extension archive reference. They preserve the
resulting `previousVersions-both-parents.json` as a producer fixture; they do not
contact Graph or deploy anything.

The resources are GET-only. Bicep 0.48.1 reports several Graph contract violations,
including non-`existing` declarations, as warnings rather than hard compilation
failures. Runtime validation is still required; an emitted template is not
evidence that a write or an invalid selector is supported.
