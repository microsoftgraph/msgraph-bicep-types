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

## Validate generated fully qualified child types

ERP previous versions in public `beta/1.0.0` require a fully qualified `version`
of the form `<parentUniqueName>/<version>` in standalone **and nested**
declarations. Do not specify `parent`: Microsoft Graph child resources do not
support that property. This follows the
[documented child-resource convention](https://learn.microsoft.com/en-us/graph/templates/bicep/known-issues-graph-bicep#child-resources).
Stock Bicep 0.48.1 compiles this contract with the original shared schema and
released dependencies. Keep all package, lockfile, and submodule pins unchanged.
The generator explicitly selects its installed core and modeler dependencies;
it does not select a newer AutoRest core or modeler from the global cache.

For this existing-version correction, apply the additions to the historical
Swagger snapshots rather than regenerating them from current CSDL:

```powershell
Push-Location src\swagger-generation
.\node_modules\.bin\ts-node.cmd -e "import { applyVersionedSwaggerAdditions } from './src/swaggerAdditions'; applyVersionedSwaggerAdditions('../../swagger/specification/microsoftgraph/resource-manager/microsoftgraph');"
Pop-Location
npm run --prefix src\autorest.bicep build
npm run --prefix src\generator generate -- --specs-dir ..\..\swagger --single-path microsoftgraph --extension-version 1.0.0
$env:BICEP_CLI_PATH = 'C:\path\to\stock-0.48.1\bicep.exe'
dotnet test src\Microsoft.Graph.Bicep.Types.UnitTests\Microsoft.Graph.Bicep.Types.UnitTests.csproj --filter FullyQualifiedName~PreviousVersionsCompilationTests
```

The existing CI entry point runs this suite after type generation and installs
the checksum-verified stock 0.48.1 CLI. The tests package the actual embedded
public graphs into local archives; they do not publish or contact a registry.
Every positive case requires **zero diagnostics**, not merely exit code zero.
Cases cover both ERP families, standalone and nested children, literal,
parameter, and resource-property expressions, collections, missing identities,
unsupported parent properties, read-only outputs, and forbidden writes.
The generated schema describes the full identifier format. Stock Bicep reports
BCP416 for leaf-only and malformed literal strings, but it can still emit a
template after warnings. The runtime must validate evaluated identifiers
independently; compiler emission is not evidence of valid identity.

FIC remains on its original composite-name contract in both APIs. Controls
exercise current `1.0.0` and historical `0.2.0-preview` graphs, standalone and
nested declarations, reads and writes, and literal/interpolated composite names.
There is no native FIC expansion or identifier projection.

Both [explicit](quickstart-templates/read-resource-policy-previous-versions/main.bicep)
and [nested](quickstart-templates/read-resource-policy-previous-versions/nested.bicep)
quickstarts are compiler fixtures. Set `BICEP_COMPILATION_ARTIFACTS` to an
absolute output directory to retain actual `.bicep`, unchanged compiler `.json`,
`.diagnostics.txt`, compiler identity, archives, and archive hashes. Otherwise,
they are retained under `<test-output>/artifacts/previousVersions/`.

The `previousVersions-both-parents-{explicit,nested}-{literal,params,reference}.json`
fixtures preserve the actual full `version` value or ARM expression, with no
parent property. A resource-property expression implies a dependency; nesting
alone does not. Literal/parameter cases are independent existing reads; stock 0.48.1
warns on an explicit `dependsOn` property for these existing ERP resources.
Compilation does not
evaluate expressions or dispatch to ARM. Runtime acceptance must feed unchanged
artifacts through a real ARM expression evaluator, with synthetic parent
readback identified as a test-double boundary, then exercise V1 and V2 separately.

Registry publication, deployed provider support, live ARM evaluation/dispatch,
authorization, Graph operations, and rollout remain separate release gates.
No live deployment or publication is performed by this offline suite.

## Add Quickstart Examples

All quickstart template examples containing Microsoft Graph Bicep types are under [./quickstart-templates](./quickstart-templates). If you would like to contribute to the collection of quickstart examples:

* Fork this repo and checkout locally.
* Create a new folder for your templates under [./quickstart-templates](./quickstart-templates). The folder name should summarize the scenario.
* Add a `README.md` file to describe the scenario and provide instructions to deploy the template.
* Submit a PR against the `main` branch of this repo for review
