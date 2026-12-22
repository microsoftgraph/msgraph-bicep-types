# Contributing to the Microsoft Graph Bicep Extension
Thanks for considering making a contribution! We are happy to accept community contributions to the Microsoft Graph Bicep extension. There are a few different recommended paths to make contributions.

## File Issues
The best way to get started with a contribution is to start a dialog with us. Sometimes features will be under development or out of scope for this project and it's best to check before starting work on contribution, especially for large work items.

### New Microsoft Graph Bicep Type Requests

* Please first search existing "new type" requests [here](https://github.com/microsoftgraph/msgraph-bicep-types/labels/new%20type) before opening an issue, to see if the new type has already been requested. If it has already been requested, please indicate your interest by adding a "thumbs-up" to the item. This will be used to help prioritize the request. Also feel free to leave any further clarifying comments.
* Ensure you have included the scenarios that the new Microsoft Graph Bicep type is used for.
* Use the "New Microsoft Graph Bicep type request" issue template [here](https://github.com/microsoftgraph/msgraph-bicep-types/issues/new/choose) to submit your request.

### Feature Suggestions

* Please first search [Open Issues](https://github.com/microsoftgraph/msgraph-bicep-types/issues) before opening an issue to check whether your feature has already been suggested. If it has, feel free to add your own comments to the existing issue.
* Ensure you have included a "What?" - what your feature entails, being as specific as possible, and giving mocked-up syntax examples where possible.
* Ensure you have included a "Why?" - what the benefit of including this feature will be.
* Use the "Feature Request" issue template [here](https://github.com/microsoftgraph/msgraph-bicep-types/issues/new/choose) to submit your request.

### Bug Reports

* Please first search [Open Issues](https://github.com/microsoftgraph/msgraph-bicep-types/issues) before opening an issue, to see if it has already been reported.
* Try to be as specific as possible, including the version of the Bicep CLI used to reproduce the issue, and any example files or snippets of Bicep code needed to reproduce it.
* Include deployment correlation id, Microsoft Graph client request id, and deployment timestamp if it's related to deployment failures.
* Use the "Bug Report" issue template [here](https://github.com/microsoftgraph/msgraph-bicep-types/issues/new/choose) to submit your request.

## Validate generated native-parent types

The public native-parent contract requires coordinated type-schema, generator,
compiler, and runtime support. Before running acceptance:

- Use the shared type schema/serializer that understands the new serialized
  `ResourceParentType(resourceType, identifierBindings)`. Both the JavaScript
  factory and the C# type loader must support it. The existing
  `Azure.Bicep.Types` 0.5.6 reference is not sufficient; the matching upstream or
  approved local-build wiring is a prerequisite, not supplied by these tests.
- Build the generator against that schema, apply the versioned additions, and
  generate the actual public `1.0.0` artifacts. Do not hand-author substitute
  type graphs or ARM templates.
- Set `BICEP_CLI_PATH` to an actual compiler build supporting resource-parent
  typing, lexical parents, and identifier projection. **Bicep 0.48.1 is the
  discriminating unsupported baseline**, not a suitable acceptance compiler.
  No minimum released compiler version is claimed here.
- Independently verify compatible runtime support before deployment. An archive
  or compiler build does not prove a registry publication, runtime rollout,
  authorization, or successful Graph operation.

Keep project pins unchanged unless explicitly authorized. In particular, do
not move submodule revisions or update package/lock manifests merely to get
these tests running. Exact upstream/local dependency wiring must be supplied
before the focused execution is considered unblocked.

Once these prerequisites are satisfied, apply the additions and generate the
stable types. For this existing-version correction, avoid regenerating
historical Swagger from current CSDL:

```powershell
Push-Location src\swagger-generation
.\node_modules\.bin\ts-node.cmd -e "import { applyVersionedSwaggerAdditions } from './src/swaggerAdditions'; applyVersionedSwaggerAdditions('../../swagger/specification/microsoftgraph/resource-manager/microsoftgraph');"
Pop-Location
npm run --prefix src\autorest.bicep build
npm run --prefix src\generator generate -- --specs-dir ..\..\swagger --single-path microsoftgraph --extension-version 1.0.0
$env:BICEP_CLI_PATH = 'C:\path\to\native-parent-build\bicep.exe'
dotnet test src\Microsoft.Graph.Bicep.Types.UnitTests\Microsoft.Graph.Bicep.Types.UnitTests.csproj --filter FullyQualifiedName~PreviousVersionsCompilationTests
```

The existing CI entry point runs this test project after latest and stable type
generation. Its current 0.48.1 compiler install is also a dependency gate that
must be updated through the owning compiler/CI work; native positives must not
be skipped or weakened to make that pin pass.

The suite packages the actual embedded public `beta/1.0.0` and `v1.0/1.0.0`
graphs into local archives; it does not contact a registry or deploy resources.
ERP previous versions are tested in **beta** under both custom and built-in
parents. FIC is tested in **both APIs**. These changes do not opt other extension
versions into the new contract.

ERP acceptance uses explicit `parent:` or lexical nesting and a leaf `version`.
The required body `parent` is a write-only, deploy-time-constant identifier;
its `ResourceParentType` binds wire `policyDefinitionUniqueName` to parent
`uniqueName`. The old two-selector child body is rejected. Child `name`,
`uniqueName`, and author-supplied `policyDefinitionUniqueName` are not workarounds.
`policy`, `paramsSchema`, `lastModifiedDateTime`, and `id` remain read-only;
non-`existing` ERP declarations must produce a read-only-resource diagnostic.

FIC adds the same write-only identifier parent **optionally**, binding wire
`uniqueName` to application `uniqueName`. Native reads and writes use a leaf
`name`; top-level and nested legacy composite-name templates remain controls
with their composite names preserved. Nested legacy declarations also emit the
projected hidden application `uniqueName`; compiler acceptance requires that
exact mixed selector shape, preserving the legacy name expression when
interpolated. Writes must emit independent child resources, not application
deep inserts.

This is **legacy template-source compatibility with the patched compiler and
new types**, not old-tool binary compatibility. The installed, unmodified
0.48.1 CLI rejects an archive containing the new `ResourceParentType` kind
(exit 1, no ARM JSON), even when the template uses only legacy FIC syntax.
There is no new Graph extension version for this correction: the supported
compiler must contain the capability. Coordinated tool/type rollout is a
release gate; the `1.0.0` reference alone does not establish compatibility.

Every positive case requires **zero diagnostics**, not merely exit code zero.
Missing/wrong ERP parents, wrong FIC parents, forbidden identity properties,
and readonly operations have negative assertions. Some invalid declarations
produce compiler warnings rather than errors; the runtime must independently
reject invalid selectors and writes. Outputs read ERP `policy` or FIC `id` so
identifier folding cannot eliminate the Graph-dependent read.

Compiler and runtime acceptance are separate gates. The interpolated legacy
controls assert the unchanged source/name expression, projected parent key,
exact property count, readback expression, and absence of deep inserts. They
do not execute ARM expression evaluation or ARM dispatch. Both-host runtime
equivalence evidence currently covers the **literal** mixed-selector cases
only; it does not validate interpolated runtime compatibility. Real-evaluator
and ARM-dispatch evidence for interpolation remains an explicit gap until
separately supplied, even when all compiler cases pass.
The existing four-case evaluator probe was blocked before evaluating any
payload or invoking any reference hook: its top-level ARM `name` assumption
and symbolic-reference API-version hook do not support this produced template
shape. That is **4 blocked, 0 evaluated payloads, 0 reference-hook calls**,
not interpolated dispatch proof or a passed runtime gate.

The 0.48.1 baseline with the pre-native generated graph demonstrates why both
diagnostic and wire assertions are required: native ERP reports warnings, while
nested FIC can emit zero diagnostics but omit the parent `uniqueName` selector.
An emitted template or a zero exit code is not proof of native support.

Both [explicit](quickstart-templates/read-resource-policy-previous-versions/main.bicep)
and [nested](quickstart-templates/read-resource-policy-previous-versions/nested.bicep)
quickstarts are compiler fixtures. The suite retains actual compiler output
unchanged under `<test-output>/artifacts/previousVersions/`:

| Artifact | Purpose |
|---|---|
| `compiler-version.txt` | Executed CLI path and reported version |
| `{beta,v1.0}/graph.tgz`, `graph.sha256.txt` | Actual generated extension archives and hashes |
| `previousVersions-both-parents[-literal].json` | Explicit ERP; `custom` / `builtin` symbols |
| `previousVersions-both-parents-nested[-literal].json` | Lexical ERP; `customDefinition::custom` / `builtinDefinition::builtin` symbols |
| `fic-{beta,v1.0}-{explicit,nested,legacy,legacy-nested}-{read,write}-literal.json` | Literal FIC producer variants |
| `fic-{beta,v1.0}-{explicit,nested}-{read,write}-params.json` | Direct parameter-projection controls |
| `fic-{beta,v1.0}-legacy-nested-{read,write}-interpolated.json` | Existing composite-name interpolation controls; not literal runtime fixtures |

Literal fixtures use `synthetic-policy` / `1.0.0` and
`synthetic-application` / `synthetic-credential`, with no input parameters.
Each build also retains its `.bicep` input and `.diagnostics.txt`; stale output
for that build is removed before compilation. Hand off these **actual producer
files**, not reconstructed JSON, for separate V1/V2 runtime verification.
Set `BICEP_COMPILATION_ARTIFACTS` to an absolute directory to retain a deliberately
unsupported-compiler baseline separately from the native acceptance run.
Without the compatible schema/library, regenerated archives, and actual new
CLI, execution and producer handoff remain blocked, not passed.

## Add Quickstart Examples

All quickstart template examples containing Microsoft Graph Bicep types are under [./quickstart-templates](./quickstart-templates). If you would like to contribute to the collection of quickstart examples:

* Fork this repo and checkout locally.
* Create a new folder for your templates under [./quickstart-templates](./quickstart-templates). The folder name should summarize the scenario.
* Add a `README.md` file to describe the scenario and provide instructions to deploy the template.
* Submit a PR against the `main` branch of this repo for review