// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Bicep.Types.Concrete;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.Graph.Bicep.Types.UnitTests
{
    [TestClass]
    public class PreviousVersionsCompilationTests
    {
        private static readonly string Bicep = Environment.GetEnvironmentVariable("BICEP_CLI_PATH") ??
            (OperatingSystem.IsWindows() ? "bicep.exe" : "bicep");
        private static readonly string ArtifactDirectory = Path.GetFullPath(
            Environment.GetEnvironmentVariable("BICEP_COMPILATION_ARTIFACTS") ??
            Path.Combine(AppContext.BaseDirectory, "artifacts", "previousVersions"));
        private const string HistoricalExtensionVersion = "0.2.0-preview";
        private const string NativeIdentifiers = "parent: definition\n  version: '1.0.0'";
        private const string FicWriteProperties =
            "  audiences: ['api://AzureADTokenExchange']\n" +
            "  issuer: 'https://issuer.example.test'\n" +
            "  subject: 'synthetic-subject'\n";

        [ClassInitialize]
        public static void Initialize(TestContext context)
        {
            Directory.CreateDirectory(ArtifactDirectory);
            var version = Run("--version");
            version.ExitCode.Should().Be(0, version.Diagnostics);
            File.WriteAllText(Path.Combine(ArtifactDirectory, "compiler-version.txt"),
                $"{Bicep}{Environment.NewLine}{version.Diagnostics}", Encoding.UTF8);
            File.WriteAllText(Path.Combine(ArtifactDirectory, "bicepconfig.json"),
                "{\"experimentalFeaturesEnabled\":{\"extensibility\":true},\"analyzers\":{\"core\":{\"enabled\":false}}}", Encoding.UTF8);

            foreach (var apiVersion in new[] { "beta", "v1.0" })
            {
                PackageExtension(apiVersion, "1.0.0", Path.Combine(ArtifactDirectory, apiVersion));
                PackageExtension(apiVersion, HistoricalExtensionVersion, Path.Combine(ArtifactDirectory, "historical", apiVersion));
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_GeneratedType_RequiresNativeParentAndLeafVersion(string parent)
        {
            var loader = new PublicTypeLoader("beta");
            var index = loader.LoadTypeIndex();
            var key = $"Microsoft.Graph/{parent}/previousVersions@beta";
            index.Resources.Should().ContainKey(key);
            // Loading the actual graph also exercises the shared library's ResourceParentType reader.
            var resource = loader.LoadResourceType(index.Resources[key]);
            resource.ReadableScopes.Should().Be(ScopeType.All);
            resource.WritableScopes.Should().Be(ScopeType.None);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties.Should().NotContainKey("name").And.NotContainKey("uniqueName")
                .And.NotContainKey("policyDefinitionUniqueName");
            body.Properties["version"].Flags.Should().Be(ObjectTypePropertyFlags.Required |
                ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.DeployTimeConstant);
            body.Properties["parent"].Flags.Should().Be(ObjectTypePropertyFlags.Required |
                ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.DeployTimeConstant | ObjectTypePropertyFlags.WriteOnly);
            AssertSerializedParent(loader, key, $"Microsoft.Graph/{parent}", "policyDefinitionUniqueName");
            foreach (var property in new[] { "policy", "paramsSchema", "lastModifiedDateTime", "id" })
            {
                body.Properties[property].Flags.Should().HaveFlag(ObjectTypePropertyFlags.ReadOnly);
                body.Properties[property].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.Identifier);
                body.Properties[property].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.Required);
            }
        }

        [DataTestMethod]
        [DataRow("explicit", false)]
        [DataRow("nested", false)]
        [DataRow("explicit", true)]
        [DataRow("nested", true)]
        public void PreviousVersions_NativeParents_CompileWithDirectIdentifierProjection(string form, bool literal)
        {
            var stem = form == "explicit" ? "previousVersions-both-parents" : "previousVersions-both-parents-nested";
            var fixture = form == "explicit" ? "previousVersions.bicep" : "previousVersions-nested.bicep";
            var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture), Encoding.UTF8);
            const string registry = "br:mcr.microsoft.com/bicep/extensions/microsoftgraph/beta:1.0.0";
            source.Should().Contain(registry);
            source = source.Replace(registry, "./beta/graph.tgz", StringComparison.Ordinal);
            if (literal)
            {
                stem += "-literal";
                source = source
                    .Replace("param policyDefinitionUniqueName string = 'synthetic-policy'", "", StringComparison.Ordinal)
                    .Replace("param builtInPolicyDefinitionUniqueName string = 'synthetic-policy'", "", StringComparison.Ordinal)
                    .Replace("param policyVersion string = '1.0.0'", "", StringComparison.Ordinal)
                    .Replace("uniqueName: policyDefinitionUniqueName", "uniqueName: 'synthetic-policy'", StringComparison.Ordinal)
                    .Replace("uniqueName: builtInPolicyDefinitionUniqueName", "uniqueName: 'synthetic-policy'", StringComparison.Ordinal)
                    .Replace("version: policyVersion", "version: '1.0.0'", StringComparison.Ordinal);
            }

            var result = Compile(stem, source);
            AssertSuccess(result);
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            AssertImport(template.RootElement, "beta");
            if (literal)
            {
                template.RootElement.TryGetProperty("parameters", out _).Should().BeFalse();
            }
            foreach (var symbol in new[] { "custom", "builtin" })
            {
                var parent = symbol == "custom" ? "resourcePolicyDefinitions" : "resourcePolicyBuiltInDefinitions";
                var emittedSymbol = form == "nested" ? $"{symbol}Definition::{symbol}" : symbol;
                var policyValue = literal ? "synthetic-policy" :
                    symbol == "custom" ? "[parameters('policyDefinitionUniqueName')]" : "[parameters('builtInPolicyDefinitionUniqueName')]";
                var versionValue = literal ? "1.0.0" : "[parameters('policyVersion')]";
                AssertPreviousVersion(template.RootElement.GetProperty("resources").GetProperty(emittedSymbol), parent, policyValue, versionValue);
                AssertReadOutput(template.RootElement, $"{symbol}Policy", emittedSymbol, "policy");
                AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/{parent}@beta", "previousVersions");
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "missing-both", "", "parent", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-both", "", "parent", "version")]
        [DataRow("resourcePolicyDefinitions", "missing-parent", "version: '1.0.0'", "parent", "parent")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-parent", "version: '1.0.0'", "parent", "parent")]
        [DataRow("resourcePolicyDefinitions", "missing-version", "parent: definition", "version", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-version", "parent: definition", "version", "version")]
        public void PreviousVersions_MissingNativeIdentifier_ReportsRequiredProperties(
            string parent, string scenario, string properties, string missing, string alsoMissing)
        {
            var result = CompilePreviousVersion(parent, scenario, properties);
            result.Diagnostics.Should().Contain("BCP035").And.Contain(missing).And.Contain(alsoMissing);
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_OldTwoSelectorBody_IsRejectedRatherThanTreatedAsNativeParent(string parent)
        {
            var result = CompilePreviousVersion(parent, "old-selectors",
                "policyDefinitionUniqueName: 'synthetic-policy'\n  version: '1.0.0'");
            result.Diagnostics.Should().Contain("BCP035").And.Contain("parent");
            result.Diagnostics.Should().Contain("BCP037").And.Contain("\"policyDefinitionUniqueName\"");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "policyDefinitionUniqueName", "'synthetic-policy'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "policyDefinitionUniqueName", "'synthetic-policy'")]
        [DataRow("resourcePolicyDefinitions", "name", "'synthetic-policy/1.0.0'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "name", "'synthetic-policy/1.0.0'")]
        [DataRow("resourcePolicyDefinitions", "uniqueName", "'synthetic-policy'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "uniqueName", "'synthetic-policy'")]
        public void PreviousVersions_WireOrCompositeIdentity_IsNotAuthorable(string parent, string property, string value)
        {
            var result = CompilePreviousVersion(parent, $"extra-{property}", $"{NativeIdentifiers}\n  {property}: {value}");
            result.Diagnostics.Should().Contain("BCP037").And.Contain($"\"{property}\"");
            result.Diagnostics.Should().NotContain("BCP035");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "resourcePolicyBuiltInDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions", "resourcePolicyDefinitions")]
        public void PreviousVersions_WrongParentFamily_IsRejected(string parent, string wrongParent)
        {
            var result = CompilePreviousVersion(parent, "wrong-parent", NativeIdentifiers, parentType: wrongParent);
            result.Diagnostics.Should().NotBeNullOrWhiteSpace().And.Contain("parent").And.Contain($"Microsoft.Graph/{parent}");
            result.Diagnostics.Should().NotContain("BCP035").And.NotContain("BCP037");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_ObjectInsteadOfResourceParent_IsRejected(string parent)
        {
            var result = CompilePreviousVersion(parent, "object-parent", "parent: {}\n  version: '1.0.0'");
            result.Diagnostics.Should().Contain("BCP036").And.Contain("parent");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_NonExistingDeclaration_ReportsReadOnlyResource(string parent)
        {
            var result = CompilePreviousVersion(parent, "create", NativeIdentifiers, existing: false);
            // A read-only resource diagnostic can be a warning; runtime must independently reject writes.
            result.Diagnostics.Should().Contain("BCP245");
            result.Diagnostics.Should().NotContain("BCP035").And.NotContain("BCP037");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "policy", "'not-writable'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "policy", "'not-writable'")]
        [DataRow("resourcePolicyDefinitions", "paramsSchema", "{}")]
        [DataRow("resourcePolicyBuiltInDefinitions", "paramsSchema", "{}")]
        [DataRow("resourcePolicyDefinitions", "lastModifiedDateTime", "'2026-01-01T00:00:00Z'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "lastModifiedDateTime", "'2026-01-01T00:00:00Z'")]
        [DataRow("resourcePolicyDefinitions", "id", "'not-writable'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "id", "'not-writable'")]
        public void PreviousVersions_ExistingReadOnlyOutputs_FailCompilation(string parent, string property, string value)
        {
            var result = CompilePreviousVersion(parent, $"write-{property}", $"{NativeIdentifiers}\n  {property}: {value}");
            result.ExitCode.Should().NotBe(0);
            result.Diagnostics.Should().Contain("BCP173").And.Contain($"\"{property}\"");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("beta")]
        [DataRow("v1.0")]
        public void FederatedIdentityCredentials_GeneratedType_AddsOptionalNativeParent(string apiVersion)
        {
            var loader = new PublicTypeLoader(apiVersion);
            var index = loader.LoadTypeIndex();
            var key = $"Microsoft.Graph/applications/federatedIdentityCredentials@{apiVersion}";
            var resource = loader.LoadResourceType(index.Resources[key]);
            resource.ReadableScopes.Should().Be(ScopeType.All);
            resource.WritableScopes.Should().Be(ScopeType.All);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties["parent"].Flags.Should().Be(ObjectTypePropertyFlags.Identifier |
                ObjectTypePropertyFlags.DeployTimeConstant | ObjectTypePropertyFlags.WriteOnly);
            body.Properties["name"].Flags.Should().HaveFlag(ObjectTypePropertyFlags.Required | ObjectTypePropertyFlags.Identifier);
            body.Properties.Should().NotContainKey("uniqueName");
            AssertSerializedParent(loader, key, "Microsoft.Graph/applications", "uniqueName");
        }

        [DataTestMethod]
        [DataRow("beta", "explicit", false, false)]
        [DataRow("beta", "nested", false, false)]
        [DataRow("beta", "explicit", true, false)]
        [DataRow("beta", "nested", true, false)]
        [DataRow("v1.0", "explicit", false, false)]
        [DataRow("v1.0", "nested", false, false)]
        [DataRow("v1.0", "explicit", true, false)]
        [DataRow("v1.0", "nested", true, false)]
        [DataRow("beta", "explicit", false, true)]
        [DataRow("beta", "nested", false, true)]
        [DataRow("beta", "explicit", true, true)]
        [DataRow("beta", "nested", true, true)]
        [DataRow("v1.0", "explicit", false, true)]
        [DataRow("v1.0", "nested", false, true)]
        [DataRow("v1.0", "explicit", true, true)]
        [DataRow("v1.0", "nested", true, true)]
        public void FederatedIdentityCredentials_NativeReadAndWrite_UseLeafNameAndIndependentChild(
            string apiVersion, string form, bool write, bool literal)
        {
            var result = CompileFic(apiVersion, form, write, literal);
            AssertSuccess(result);
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            AssertImport(template.RootElement, apiVersion);
            var symbol = form == "nested" ? "application::credential" : "credential";
            var credential = template.RootElement.GetProperty("resources").GetProperty(symbol);
            AssertFicResource(credential, apiVersion, write);
            var properties = credential.GetProperty("properties");
            properties.GetProperty("name").GetString().Should().Be(literal ? "synthetic-credential" : "[parameters('credentialName')]");
            properties.GetProperty("uniqueName").GetString().Should().Be(literal ? "synthetic-application" : "[parameters('applicationName')]");
            properties.TryGetProperty("parent", out _).Should().BeFalse();
            properties.EnumerateObject().Should().HaveCount(write ? 5 : 2);
            AssertReadOutput(template.RootElement, "credentialId", symbol, "id");
            AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/applications@{apiVersion}", "federatedIdentityCredentials");
            if (write)
            {
                var application = template.RootElement.GetProperty("resources").GetProperty("application");
                AssertExisting(application, false);
                credential.GetProperty("dependsOn").EnumerateArray().Should().Contain(value => value.GetString() == "application");
                AssertFicWriteProperties(properties);
            }
            if (literal)
            {
                template.RootElement.TryGetProperty("parameters", out _).Should().BeFalse();
            }
        }

        [DataTestMethod]
        [DataRow("beta", "legacy", false)]
        [DataRow("beta", "legacy", true)]
        [DataRow("beta", "legacy-nested", false)]
        [DataRow("beta", "legacy-nested", true)]
        [DataRow("v1.0", "legacy", false)]
        [DataRow("v1.0", "legacy", true)]
        [DataRow("v1.0", "legacy-nested", false)]
        [DataRow("v1.0", "legacy-nested", true)]
        public void FederatedIdentityCredentials_LegacyCompositeTemplates_CompileUnchanged(string apiVersion, string form, bool write)
        {
            var result = CompileFic(apiVersion, form, write, literal: true);
            AssertSuccess(result);
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            AssertImport(template.RootElement, apiVersion);
            var nested = form == "legacy-nested";
            var symbol = nested ? "application::credential" : "credential";
            var credential = template.RootElement.GetProperty("resources").GetProperty(symbol);
            AssertFicResource(credential, apiVersion, write);
            var properties = credential.GetProperty("properties");
            properties.GetProperty("name").GetString().Should().Be("synthetic-application/synthetic-credential");
            properties.TryGetProperty("parent", out _).Should().BeFalse();
            if (nested)
            {
                properties.GetProperty("uniqueName").GetString().Should().Be("synthetic-application",
                    "lexical parenting projects the verified parent key while preserving the legacy composite name");
            }
            else
            {
                properties.TryGetProperty("uniqueName", out _).Should().BeFalse();
            }
            properties.EnumerateObject().Should().HaveCount((write ? 4 : 1) + (nested ? 1 : 0));
            AssertReadOutput(template.RootElement, "credentialId", symbol, "id");
            AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/applications@{apiVersion}", "federatedIdentityCredentials");
            if (write)
            {
                AssertFicWriteProperties(properties);
            }
        }

        [DataTestMethod]
        [DataRow("beta", false)]
        [DataRow("beta", true)]
        [DataRow("v1.0", false)]
        [DataRow("v1.0", true)]
        public void FederatedIdentityCredentials_LegacyNestedInterpolation_PreservesExistingTemplate(string apiVersion, bool write)
        {
            var result = CompileFic(apiVersion, "legacy-nested", write, literal: true, legacyInterpolation: true);
            AssertSuccess(result);
            File.ReadAllText(Path.ChangeExtension(result.Template, ".bicep"), Encoding.UTF8).Should()
                .Contain("name: '${application.uniqueName}/synthetic-credential'");
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            const string symbol = "application::credential";
            var credential = template.RootElement.GetProperty("resources").GetProperty(symbol);
            AssertFicResource(credential, apiVersion, write);
            var properties = credential.GetProperty("properties");
            properties.GetProperty("name").GetString().Should().Be(
                "[format('{0}/synthetic-credential', reference('application').uniqueName)]",
                "generic parent projection must preserve the baseline legacy name expression exactly");
            properties.TryGetProperty("parent", out _).Should().BeFalse();
            properties.GetProperty("uniqueName").GetString().Should().Be("synthetic-application",
                "generic lexical parenting projects the declared parent identifier independently of name evaluation");
            properties.EnumerateObject().Should().HaveCount(write ? 5 : 2);
            AssertReadOutput(template.RootElement, "credentialId", symbol, "id");
            AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/applications@{apiVersion}", "federatedIdentityCredentials");
        }

        [DataTestMethod]
        [DataRow("beta", false, false)]
        [DataRow("beta", true, false)]
        [DataRow("beta", false, true)]
        [DataRow("beta", true, true)]
        [DataRow("v1.0", false, false)]
        [DataRow("v1.0", true, false)]
        [DataRow("v1.0", false, true)]
        [DataRow("v1.0", true, true)]
        public void FederatedIdentityCredentials_HistoricalArchive_LexicalLegacyNestingCompilesWithoutNativeOptIn(
            string apiVersion, bool write, bool interpolate)
        {
            // These preserved generated graphs predate ResourceParentType. Native-parent
            // validation must not reject ordinary lexical nesting in an unopted archive.
            var loader = new PublicTypeLoader(apiVersion, HistoricalExtensionVersion);
            var index = loader.LoadTypeIndex();
            var resource = loader.LoadResourceType(index.Resources[$"Microsoft.Graph/applications/federatedIdentityCredentials@{apiVersion}"]);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties.Should().NotContainKey("parent").And.NotContainKey("uniqueName");

            var result = CompileFic(apiVersion, "legacy-nested", write, literal: true,
                legacyInterpolation: interpolate, extensionVersion: HistoricalExtensionVersion);
            AssertSuccess(result);
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            AssertImport(template.RootElement, apiVersion, HistoricalExtensionVersion);
            const string symbol = "application::credential";
            var credential = template.RootElement.GetProperty("resources").GetProperty(symbol);
            AssertFicResource(credential, apiVersion, write);
            var properties = credential.GetProperty("properties");
            properties.GetProperty("name").GetString().Should().Be(interpolate
                ? "[format('{0}/synthetic-credential', reference('application').uniqueName)]"
                : "synthetic-application/synthetic-credential");
            properties.TryGetProperty("parent", out _).Should().BeFalse();
            properties.TryGetProperty("uniqueName", out _).Should().BeFalse(
                "historical archives without native-parent metadata retain their original composite-name wire contract");
            properties.EnumerateObject().Should().HaveCount(write ? 4 : 1);
            AssertReadOutput(template.RootElement, "credentialId", symbol, "id");
            AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/applications@{apiVersion}", "federatedIdentityCredentials");
            if (write)
            {
                AssertFicWriteProperties(properties);
                AssertExisting(template.RootElement.GetProperty("resources").GetProperty("application"), false);
                credential.GetProperty("dependsOn").EnumerateArray().Should().Contain(value => value.GetString() == "application");
            }
        }

        [DataTestMethod]
        [DataRow("beta")]
        [DataRow("v1.0")]
        public void FederatedIdentityCredentials_WrongParent_IsRejected(string apiVersion)
        {
            var source = $"extension './{apiVersion}/graph.tgz'\n" +
                $"resource definition 'Microsoft.Graph/groups@{apiVersion}' existing = {{ uniqueName: 'synthetic-group' }}\n" +
                $"resource credential 'Microsoft.Graph/applications/federatedIdentityCredentials@{apiVersion}' existing = {{\n" +
                "  parent: definition\n  name: 'synthetic-credential'\n}\noutput credentialId string = credential.id\n";
            var result = Compile($"fic-{apiVersion}-wrong-parent", source);
            result.Diagnostics.Should().NotBeNullOrWhiteSpace().And.Contain("parent").And.Contain("Microsoft.Graph/applications");
            result.Diagnostics.Should().NotContain("BCP035").And.NotContain("BCP037");
            AssertKnownType(result.Diagnostics);
        }

        private static void AssertSerializedParent(PublicTypeLoader loader, string key, string parentType, string wireProperty)
        {
            // Check the serialized producer contract without coupling to the new concrete type's C# API.
            using var indexStream = loader.Open("index.json");
            using var index = JsonDocument.Parse(indexStream);
            using var typesStream = loader.Open("types.json");
            using var types = JsonDocument.Parse(typesStream);
            var resource = Resolve(types.RootElement, index.RootElement.GetProperty("resources").GetProperty(key));
            var body = Resolve(types.RootElement, resource.GetProperty("body"));
            var parent = Resolve(types.RootElement, body.GetProperty("properties").GetProperty("parent").GetProperty("type"));
            parent.GetProperty("$type").GetString().Should().Be("ResourceParentType");
            parent.GetProperty("resourceType").GetString().Should().Be(parentType);
            var bindings = parent.GetProperty("identifierBindings");
            bindings.EnumerateObject().Should().HaveCount(1);
            bindings.GetProperty(wireProperty).GetString().Should().Be("uniqueName");
        }

        private static JsonElement Resolve(JsonElement types, JsonElement reference)
        {
            var path = reference.GetProperty("$ref").GetString() ?? throw new InvalidDataException("A type reference must be a string.");
            return types[int.Parse(path.Substring(path.LastIndexOf('/') + 1), System.Globalization.CultureInfo.InvariantCulture)];
        }

        private static void AssertPreviousVersion(JsonElement resource, string parent, string policyValue, string versionValue)
        {
            AssertExisting(resource, true);
            resource.GetProperty("type").GetString().Should().Be($"Microsoft.Graph/{parent}/previousVersions@beta");
            resource.GetProperty("import").GetString().Should().Be("MicrosoftGraphBeta");
            var properties = resource.GetProperty("properties");
            properties.EnumerateObject().Should().HaveCount(2);
            properties.GetProperty("policyDefinitionUniqueName").GetString().Should().Be(policyValue,
                "the compiler must project the known parent identifier, not reference or serialize whole parent state");
            properties.GetProperty("version").GetString().Should().Be(versionValue);
            properties.TryGetProperty("parent", out _).Should().BeFalse();
            properties.TryGetProperty("name", out _).Should().BeFalse();
            properties.TryGetProperty("uniqueName", out _).Should().BeFalse();
        }

        private static void AssertFicResource(JsonElement resource, string apiVersion, bool write)
        {
            AssertExisting(resource, !write);
            resource.GetProperty("type").GetString().Should().Be($"Microsoft.Graph/applications/federatedIdentityCredentials@{apiVersion}");
            resource.GetProperty("import").GetString().Should().Be(ImportAlias(apiVersion));
        }

        private static void AssertExisting(JsonElement resource, bool existing)
        {
            var isExisting = resource.TryGetProperty("existing", out var value) && value.GetBoolean();
            isExisting.Should().Be(existing);
        }

        private static void AssertFicWriteProperties(JsonElement properties)
        {
            properties.GetProperty("issuer").GetString().Should().Be("https://issuer.example.test");
            properties.GetProperty("subject").GetString().Should().Be("synthetic-subject");
            properties.GetProperty("audiences").GetArrayLength().Should().Be(1);
            properties.GetProperty("audiences")[0].GetString().Should().Be("api://AzureADTokenExchange");
        }

        private static void AssertReadOutput(JsonElement template, string output, string symbol, string property)
            => template.GetProperty("outputs").GetProperty(output).GetProperty("value").GetString()
                .Should().Be($"[reference('{symbol}').{property}]", "a Graph-dependent read must survive identifier constant folding");

        private static void AssertNoDeepInsert(JsonElement template, string parentType, string collection)
        {
            foreach (var resource in template.GetProperty("resources").EnumerateObject())
            {
                if (resource.Value.GetProperty("type").GetString() == parentType)
                {
                    resource.Value.GetProperty("properties").TryGetProperty(collection, out _).Should().BeFalse(
                        "lexical nesting must emit independent child operations, not a Graph deep insert");
                    resource.Value.TryGetProperty("resources", out _).Should().BeFalse();
                }
            }
        }

        private static string ImportAlias(string apiVersion) => apiVersion == "beta" ? "MicrosoftGraphBeta" : "MicrosoftGraph";

        private static void AssertImport(JsonElement template, string apiVersion, string extensionVersion = "1.0.0")
        {
            var import = template.GetProperty("imports").GetProperty(ImportAlias(apiVersion));
            import.GetProperty("provider").GetString().Should().Be("MicrosoftGraph");
            import.GetProperty("version").GetString().Should().Be(extensionVersion);
        }

        private static void PackageExtension(string apiVersion, string extensionVersion, string directory)
        {
            Directory.CreateDirectory(directory);
            var loader = new PublicTypeLoader(apiVersion, extensionVersion);
            foreach (var file in new[] { "index.json", "types.json" })
            {
                using var input = loader.Open(file);
                using var output = File.Create(Path.Combine(directory, file));
                input.CopyTo(output);
            }

            var archive = Path.Combine(directory, "graph.tgz");
            var package = Run("publish-extension", Path.Combine(directory, "index.json"), "--target", archive, "--force");
            package.ExitCode.Should().Be(0, package.Diagnostics);
            using var archiveStream = File.OpenRead(archive);
            using var sha256 = SHA256.Create();
            File.WriteAllText(Path.Combine(directory, "graph.sha256.txt"),
                Convert.ToHexString(sha256.ComputeHash(archiveStream)), Encoding.UTF8);
        }

        private static void AssertSuccess((int ExitCode, string Diagnostics, string Template) result)
        {
            result.ExitCode.Should().Be(0, result.Diagnostics);
            result.Diagnostics.Should().BeNullOrWhiteSpace("positive native and legacy cases must have ZERO diagnostics");
            File.Exists(result.Template).Should().BeTrue();
        }

        private static void AssertKnownType(string diagnostics)
            => diagnostics.Should().NotContain("BCP081").And.NotContain("BCP029");

        private static (int ExitCode, string Diagnostics, string Template) CompilePreviousVersion(
            string parent, string scenario, string properties, bool existing = true, string? parentType = null)
        {
            var family = parent == "resourcePolicyDefinitions" ? "custom" : "builtin";
            var source = "extension './beta/graph.tgz'\n" +
                $"resource definition 'Microsoft.Graph/{parentType ?? parent}@beta' existing = {{ uniqueName: 'synthetic-policy' }}\n" +
                $"resource previous 'Microsoft.Graph/{parent}/previousVersions@beta' {(existing ? "existing" : "")} = {{\n  {properties}\n}}\n" +
                "output policy string = previous.policy\n";
            return Compile($"erp-{family}-{scenario}", source);
        }

        private static (int ExitCode, string Diagnostics, string Template) CompileFic(
            string apiVersion, string form, bool write, bool literal, bool legacyInterpolation = false, string extensionVersion = "1.0.0")
        {
            var legacy = form == "legacy" || form == "legacy-nested";
            var nested = form == "nested" || form == "legacy-nested";
            var packageDirectory = extensionVersion == HistoricalExtensionVersion ? $"historical/{apiVersion}" : apiVersion;
            var source = new StringBuilder($"extension './{packageDirectory}/graph.tgz'\n");
            if (!literal)
            {
                source.AppendLine("param applicationName string = 'synthetic-application'");
                source.AppendLine("param credentialName string = 'synthetic-credential'");
            }
            if (!legacy || nested)
            {
                source.AppendLine($"resource application 'Microsoft.Graph/applications@{apiVersion}' {(write ? "" : "existing")} = {{");
                source.AppendLine($"  uniqueName: {(literal ? "'synthetic-application'" : "applicationName")}");
                if (write)
                {
                    source.AppendLine("  displayName: 'Synthetic application'");
                }
                if (!nested)
                {
                    source.AppendLine("}");
                }
            }
            var resourceType = nested ? $"federatedIdentityCredentials@{apiVersion}" :
                $"Microsoft.Graph/applications/federatedIdentityCredentials@{apiVersion}";
            var indent = nested ? "  " : "";
            source.AppendLine($"{indent}resource credential '{resourceType}' {(write ? "" : "existing")} = {{");
            if (!legacy && !nested)
            {
                source.AppendLine("  parent: application");
            }
            // The legacy nested form deliberately keeps the pre-existing sample's interpolation.
            var name = legacy ? legacyInterpolation ? "'${application.uniqueName}/synthetic-credential'" : "'synthetic-application/synthetic-credential'" :
                literal ? "'synthetic-credential'" : "credentialName";
            source.AppendLine($"{indent}  name: {name}");
            if (write)
            {
                source.Append(FicWriteProperties.Replace("  ", $"{indent}  ", StringComparison.Ordinal));
            }
            source.AppendLine($"{indent}}}");
            if (nested)
            {
                source.AppendLine("}");
            }
            source.AppendLine($"output credentialId string = {(nested ? "application::credential" : "credential")}.id");
            var stem = $"fic-{apiVersion}-{form}-{(write ? "write" : "read")}-{(legacyInterpolation ? "interpolated" : literal ? "literal" : "params")}";
            if (extensionVersion == HistoricalExtensionVersion)
            {
                stem = $"historical-{stem}";
            }
            return Compile(stem, source.ToString());
        }

        private static (int ExitCode, string Diagnostics, string Template) Compile(string stem, string content)
        {
            var source = Path.Combine(ArtifactDirectory, $"{stem}.bicep");
            var template = Path.ChangeExtension(source, ".json");
            // Never hand a runtime test a stale template left by a failed compilation.
            File.Delete(template);
            File.WriteAllText(source, content, Encoding.UTF8);
            var result = Run("build", source, "--outfile", template);
            File.WriteAllText(Path.ChangeExtension(source, ".diagnostics.txt"), result.Diagnostics, Encoding.UTF8);
            return (result.ExitCode, result.Diagnostics, template);
        }

        private static (int ExitCode, string Diagnostics) Run(params string[] arguments)
        {
            var start = new ProcessStartInfo(Bicep) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start Bicep CLI.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("Bicep CLI exceeded 60 seconds.");
            }
            return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }

        private sealed class PublicTypeLoader : MicrosoftGraphTypeLoader
        {
            private readonly string apiVersion;
            private readonly string extensionVersion;

            public PublicTypeLoader(string apiVersion, string extensionVersion = "1.0.0")
                => (this.apiVersion, this.extensionVersion) = (apiVersion, extensionVersion);

            public Stream Open(string path) => GetContentStreamAtPath(path);

            protected override Stream GetContentStreamAtPath(string path)
                => base.GetContentStreamAtPath($"microsoftgraph/microsoft.graph/{this.apiVersion}/{this.extensionVersion}/{path}");
        }
    }
}
