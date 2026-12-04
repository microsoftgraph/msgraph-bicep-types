This document describes the steps to setup development tools and run Bicep types generation locally.

## Directory Structure

`generated`: Generated artifacts, including types and index. See [/generated/index.md](../generated/index.md) for a searchable list of all the available types. You can view individual type definitions by clicking on api versions.

`src`: Source code for autorest, type generation script, and the type loader

`swagger/specification`: Swagger API Specification for Microsoft Graph resources

`msgraph-metadata`: A submodule that links to the microsoftgraph/msgraph-metadata repo, which contains all the latest sanitized versions of the metadata (including descriptions, annotations and errors)


## Running Generation Locally

### Pre-requisites

1. NPM version 11.0 or later
1. Node version 22.0 or later

### Initial Setup

1. Clone this repo
1. Check out submodules:

    ```sh
    git submodule update --init --recursive
    ```

### Configuration setup

#### Update the YML config files, if necessary

If you are adding new types or changing property annotations like `readOnly` or `required`, you'll need to update the yml config that controls what is generated.

```sh
cd  ../swagger-generation/configs
```

Create new yml files (following the existing naming convention and a new semantic version) under the `beta` and `v1.0` folders.
Edit the new yml files, with new types, properties and/or property annotation changes.


### Generate the new types

From the root folder `/msgraph-bicep-types` run the following PowerShell script to generate types for the latest version

```sh
.\scripts\UpdateGeneratedTypes.ps1
```

After running the scripts the new types will be available in [/generated](./generated) folder.

### Regenerate an existing version from its Swagger snapshot

For an explicitly approved correction to an existing version, update that version's
YAML configuration and the corresponding versioned Swagger snapshots under both
`src/swagger-generation/output` and `swagger/specification`. Preserve unrelated
schema shapes: regenerating historical Swagger from the current metadata can
introduce unrelated changes.

After building `src/autorest.bicep`, run from `src/generator`:

```powershell
npm run generate -- --specs-dir ..\..\swagger --single-path microsoftgraph --extension-version 1.0.0
npm run generate -- --specs-dir ..\..\swagger --single-path microsoftgraph --extension-version 1.1.0-preview
```

Omitting `--extension-version` retains the default latest-configured-version
behavior. Explicit selection supports `1.0.0` and `1.1.0-preview` only; older
versions can have incompatible index shapes. Compare the resulting serialized graphs with the original versions,
test both API versions, and validate compiler diagnostics and emitted deployment
inputs before publishing. Source changes do not replace published packages.
