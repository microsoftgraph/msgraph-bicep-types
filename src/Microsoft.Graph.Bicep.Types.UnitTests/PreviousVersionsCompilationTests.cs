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
        private const string Identifiers = "parent: definition\n  version: '1.0.0'";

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
            foreach (var api in new[] { "beta", "v1.0" })
            {
                foreach (var extension in new[] { "1.0.0", "0.2.0-preview" })
                {
                    PackageExtension(api, extension);
                }
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_GeneratedType_RequiresObjectParentAndLeafVersion(string family)
        {
            var loader = new PublicTypeLoader("beta");
            var index = loader.LoadTypeIndex();
            var resource = loader.LoadResourceType(index.Resources[$"Microsoft.Graph/{family}/previousVersions@beta"]);
            resource.Flags.Should().HaveFlag(ResourceFlags.ReadOnly);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties.Should().NotContainKey("name").And.NotContainKey("uniqueName")
                .And.NotContainKey("policyDefinitionUniqueName");
            body.Properties["version"].Flags.Should().Be(ObjectTypePropertyFlags.Required |
                ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.DeployTimeConstant);
            body.Properties["parent"].Flags.Should().Be(ObjectTypePropertyFlags.Required | ObjectTypePropertyFlags.Identifier);
            var parent = body.Properties["parent"].Type.Type.Should().BeOfType<ObjectType>().Subject;
            parent.Properties.Should().ContainSingle().Which.Key.Should().Be("uniqueName");
            parent.Properties["uniqueName"].Flags.Should().Be(ObjectTypePropertyFlags.Required);
            foreach (var property in new[] { "policy", "paramsSchema", "lastModifiedDateTime", "id" })
            {
                body.Properties[property].Flags.Should().Be(ObjectTypePropertyFlags.ReadOnly);
            }
        }

        [DataTestMethod]
        [DataRow("explicit", false)]
        [DataRow("nested", false)]
        [DataRow("explicit", true)]
        [DataRow("nested", true)]
        public void PreviousVersions_ExplicitObjectParents_PreserveWholeParentReference(string form, bool literal)
        {
            var nested = form == "nested";
            var stem = nested ? "previousVersions-both-parents-nested" : "previousVersions-both-parents";
            var fixture = nested ? "previousVersions-nested.bicep" : "previousVersions.bicep";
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
                var family = symbol == "custom" ? "resourcePolicyDefinitions" : "resourcePolicyBuiltInDefinitions";
                var parentSymbol = $"{symbol}Definition";
                var childSymbol = nested ? $"{parentSymbol}::{symbol}" : symbol;
                var resource = template.RootElement.GetProperty("resources").GetProperty(childSymbol);
                resource.GetProperty("existing").GetBoolean().Should().BeTrue();
                resource.GetProperty("type").GetString().Should().Be($"Microsoft.Graph/{family}/previousVersions@beta");
                var properties = resource.GetProperty("properties");
                properties.EnumerateObject().Should().HaveCount(2);
                properties.GetProperty("parent").GetString().Should().Be($"[reference('{parentSymbol}')]",
                    "stock Bicep reads the whole parent; ARM evaluation must not be replaced with identifier projection");
                properties.GetProperty("version").GetString().Should().Be(literal ? "1.0.0" : "[parameters('policyVersion')]");
                resource.GetProperty("dependsOn").EnumerateArray().Should().Contain(value => value.GetString() == parentSymbol);
                AssertReadOutput(template.RootElement, $"{symbol}Policy", childSymbol, "policy");
                AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/{family}@beta", "previousVersions");
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "resourcePolicyBuiltInDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions", "resourcePolicyDefinitions")]
        [DataRow("resourcePolicyDefinitions", "applications")]
        public void PreviousVersions_StructurallyCompatibleParent_DoesNotEnforceSourceFamily(string family, string parentFamily)
        {
            AssertSuccess(CompilePreviousVersion(family, $"structural-{parentFamily}", Identifiers, parentFamily: parentFamily));
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_ParentCollection_PreservesIndexedReference(string family)
        {
            var source = "extension './beta/graph.tgz'\nparam policyNames array = ['synthetic-policy']\n" +
                $"resource definitions 'Microsoft.Graph/{family}@beta' existing = [for policyName in policyNames: {{ uniqueName: policyName }}]\n" +
                $"resource previous 'Microsoft.Graph/{family}/previousVersions@beta' existing = [for (policyName, i) in policyNames: {{\n" +
                " parent: definitions[i]\n version: '1.0.0'\n}]\noutput policies array = [for (policyName, i) in policyNames: previous[i].policy]\n";
            var result = Compile($"erp-{family}-loop", source);
            AssertSuccess(result);
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            var previous = template.RootElement.GetProperty("resources").GetProperty("previous");
            previous.GetProperty("properties").GetProperty("parent").GetString().Should()
                .Be("[reference(format('definitions[{0}]', copyIndex()))]");
            previous.GetProperty("dependsOn").EnumerateArray().Should()
                .Contain(value => value.GetString() == "[format('definitions[{0}]', copyIndex())]");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "missing-both", "", "BCP035", "parent")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-both", "", "BCP035", "version")]
        [DataRow("resourcePolicyDefinitions", "missing-parent", "version: '1.0.0'", "BCP035", "parent")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-parent", "version: '1.0.0'", "BCP035", "parent")]
        [DataRow("resourcePolicyDefinitions", "missing-version", "parent: definition", "BCP035", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-version", "parent: definition", "BCP035", "version")]
        [DataRow("resourcePolicyDefinitions", "empty-parent", "parent: {}\n version: '1.0.0'", "BCP240", "parent")]
        [DataRow("resourcePolicyBuiltInDefinitions", "empty-parent", "parent: {}\n version: '1.0.0'", "BCP240", "parent")]
        [DataRow("resourcePolicyDefinitions", "string-parent", "parent: 'policy'\n version: '1.0.0'", "BCP036", "parent")]
        [DataRow("resourcePolicyBuiltInDefinitions", "string-parent", "parent: 'policy'\n version: '1.0.0'", "BCP036", "parent")]
        [DataRow("resourcePolicyDefinitions", "literal-parent", "parent: { uniqueName: 'synthetic-policy' }\n version: '1.0.0'", "BCP240", "parent")]
        [DataRow("resourcePolicyBuiltInDefinitions", "literal-parent", "parent: { uniqueName: 'synthetic-policy' }\n version: '1.0.0'", "BCP240", "parent")]
        [DataRow("resourcePolicyDefinitions", "wrong-version", "parent: definition\n version: 42", "BCP036", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "wrong-version", "parent: definition\n version: 42", "BCP036", "version")]
        public void PreviousVersions_InvalidIdentity_ReportsTypeDiagnostic(
            string family, string scenario, string properties, string diagnostic, string property)
        {
            var result = CompilePreviousVersion(family, scenario, properties);
            result.Diagnostics.Should().Contain(diagnostic).And.Contain(property);
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_NestedWithoutExplicitParent_ReportsMissingParent(string family)
        {
            var source = "extension './beta/graph.tgz'\n" +
                $"resource definition 'Microsoft.Graph/{family}@beta' existing = {{\n uniqueName: 'synthetic-policy'\n" +
                " resource previous 'previousVersions@beta' existing = { version: '1.0.0' }\n}\n" +
                "output policy string = definition::previous.policy\n";
            var result = Compile($"erp-{family}-nested-missing-parent", source);
            result.Diagnostics.Should().Contain("BCP035").And.Contain("parent");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_ResourceParentShape_RequiresRuntimeValidation(string family)
        {
            var source = "extension './beta/graph.tgz'\n" +
                "resource definition 'Microsoft.Graph/servicePrincipals@beta' existing = { appId: '00000000-0000-0000-0000-000000000001' }\n" +
                $"resource previous 'Microsoft.Graph/{family}/previousVersions@beta' existing = {{\n {Identifiers}\n}}\n" +
                "output policy string = previous.policy\n";
            // Stock Bicep's resource-reference handling does not enforce the object's
            // required uniqueName on a referenced resource. The provider must validate it.
            AssertSuccess(Compile($"erp-{family}-parent-without-uniqueName", source));
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "policyDefinitionUniqueName", "'synthetic-policy'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "policyDefinitionUniqueName", "'synthetic-policy'")]
        [DataRow("resourcePolicyDefinitions", "name", "'synthetic-policy/1.0.0'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "name", "'synthetic-policy/1.0.0'")]
        [DataRow("resourcePolicyDefinitions", "uniqueName", "'synthetic-policy'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "uniqueName", "'synthetic-policy'")]
        public void PreviousVersions_FlatOrCompositeIdentity_IsNotAuthorable(string family, string property, string value)
        {
            var result = CompilePreviousVersion(family, $"extra-{property}", $"{Identifiers}\n {property}: {value}");
            result.Diagnostics.Should().Contain("BCP037").And.Contain($"\"{property}\"").And.NotContain("BCP035");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_NonExistingDeclaration_ReportsReadOnlyResource(string family)
        {
            var result = CompilePreviousVersion(family, "create", Identifiers, existing: false);
            result.Diagnostics.Should().Contain("BCP245").And.NotContain("BCP035").And.NotContain("BCP037");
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
        public void PreviousVersions_ExistingReadOnlyOutputs_FailCompilation(string family, string property, string value)
        {
            var result = CompilePreviousVersion(family, $"write-{property}", $"{Identifiers}\n {property}: {value}");
            result.ExitCode.Should().NotBe(0);
            result.Diagnostics.Should().Contain("BCP173").And.Contain($"\"{property}\"");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("beta", "1.0.0", false)]
        [DataRow("beta", "1.0.0", true)]
        [DataRow("v1.0", "1.0.0", false)]
        [DataRow("v1.0", "1.0.0", true)]
        [DataRow("beta", "0.2.0-preview", false)]
        [DataRow("beta", "0.2.0-preview", true)]
        [DataRow("v1.0", "0.2.0-preview", false)]
        [DataRow("v1.0", "0.2.0-preview", true)]
        public void FederatedIdentityCredentials_CompositeNameControls_PreserveHistoricalWireContract(
            string api, string extension, bool nested)
        {
            var loader = new PublicTypeLoader(api, extension);
            var index = loader.LoadTypeIndex();
            var resource = loader.LoadResourceType(index.Resources[$"Microsoft.Graph/applications/federatedIdentityCredentials@{api}"]);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties.Should().NotContainKey("parent").And.NotContainKey("uniqueName");
            foreach (var write in new[] { false, true })
            {
                foreach (var interpolate in new[] { false, true })
                {
                    var source = $"extension './{PackageDirectory(api, extension)}/graph.tgz'\n";
                    source += $"resource application 'Microsoft.Graph/applications@{api}' {(write ? "" : "existing")} = {{\n uniqueName: 'synthetic-application'\n";
                    if (write) source += " displayName: 'Synthetic application'\n";
                    if (!nested) source += "}\n";
                    var type = nested ? $"federatedIdentityCredentials@{api}" : $"Microsoft.Graph/applications/federatedIdentityCredentials@{api}";
                    source += $"resource credential '{type}' {(write ? "" : "existing")} = {{\n name: " +
                        (interpolate ? "'${application.uniqueName}/synthetic-credential'\n" : "'synthetic-application/synthetic-credential'\n");
                    if (write) source += " audiences: ['api://AzureADTokenExchange']\n issuer: 'https://issuer.example.test'\n subject: 'synthetic-subject'\n";
                    source += "}\n" + (nested ? "}\n" : "");
                    var symbol = nested ? "application::credential" : "credential";
                    source += $"output credentialId string = {symbol}.id\n";
                    var result = Compile($"fic-{api}-{extension}-{(nested ? "nested" : "explicit")}-{(write ? "write" : "read")}-{(interpolate ? "interpolated" : "literal")}", source);
                    AssertSuccess(result);
                    using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
                    AssertImport(template.RootElement, api, extension);
                    var credential = template.RootElement.GetProperty("resources").GetProperty(symbol);
                    var properties = credential.GetProperty("properties");
                    properties.GetProperty("name").GetString().Should().Be(interpolate
                        ? "[format('{0}/synthetic-credential', reference('application').uniqueName)]"
                        : "synthetic-application/synthetic-credential");
                    properties.EnumerateObject().Should().HaveCount(write ? 4 : 1);
                    properties.TryGetProperty("parent", out _).Should().BeFalse();
                    properties.TryGetProperty("uniqueName", out _).Should().BeFalse();
                    var existing = credential.TryGetProperty("existing", out var value) && value.GetBoolean();
                    existing.Should().Be(!write);
                    AssertReadOutput(template.RootElement, "credentialId", symbol, "id");
                    AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/applications@{api}", "federatedIdentityCredentials");
                }
            }
        }

        private static void AssertNoDeepInsert(JsonElement template, string parentType, string collection)
        {
            foreach (var resource in template.GetProperty("resources").EnumerateObject())
            {
                if (resource.Value.GetProperty("type").GetString() == parentType)
                {
                    resource.Value.GetProperty("properties").TryGetProperty(collection, out _).Should().BeFalse();
                    resource.Value.TryGetProperty("resources", out _).Should().BeFalse();
                }
            }
        }

        private static void AssertReadOutput(JsonElement template, string output, string symbol, string property)
            => template.GetProperty("outputs").GetProperty(output).GetProperty("value").GetString()
                .Should().Be($"[reference('{symbol}').{property}]");

        private static void AssertImport(JsonElement template, string api, string extension = "1.0.0")
        {
            var import = template.GetProperty("imports").GetProperty(api == "beta" ? "MicrosoftGraphBeta" : "MicrosoftGraph");
            import.GetProperty("provider").GetString().Should().Be("MicrosoftGraph");
            import.GetProperty("version").GetString().Should().Be(extension);
        }

        private static string PackageDirectory(string api, string extension)
            => extension == "1.0.0" ? api : $"historical/{api}";

        private static void PackageExtension(string api, string extension)
        {
            var directory = Path.Combine(ArtifactDirectory, PackageDirectory(api, extension));
            Directory.CreateDirectory(directory);
            var loader = new PublicTypeLoader(api, extension);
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
            result.Diagnostics.Should().BeNullOrWhiteSpace("every positive case requires zero diagnostics");
            File.Exists(result.Template).Should().BeTrue();
        }

        private static void AssertKnownType(string diagnostics)
            => diagnostics.Should().NotContain("BCP081").And.NotContain("BCP029");

        private static (int ExitCode, string Diagnostics, string Template) CompilePreviousVersion(
            string family, string scenario, string properties, bool existing = true, string? parentFamily = null)
        {
            var source = "extension './beta/graph.tgz'\n" +
                $"resource definition 'Microsoft.Graph/{parentFamily ?? family}@beta' existing = {{ uniqueName: 'synthetic-policy' }}\n" +
                $"resource previous 'Microsoft.Graph/{family}/previousVersions@beta' {(existing ? "existing" : "")} = {{\n {properties}\n}}\n" +
                "output policy string = previous.policy\n";
            return Compile($"erp-{family}-{scenario}", source);
        }

        private static (int ExitCode, string Diagnostics, string Template) Compile(string stem, string content)
        {
            var source = Path.Combine(ArtifactDirectory, $"{stem}.bicep");
            var template = Path.ChangeExtension(source, ".json");
            File.Delete(template);
            File.WriteAllText(source, content, Encoding.UTF8);
            var result = Run("build", source, "--outfile", template);
            File.WriteAllText(Path.ChangeExtension(source, ".diagnostics.txt"), result.Diagnostics, Encoding.UTF8);
            return (result.ExitCode, result.Diagnostics, template);
        }

        private static (int ExitCode, string Diagnostics) Run(params string[] arguments)
        {
            var start = new ProcessStartInfo(Bicep) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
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
            private readonly string api;
            private readonly string extension;
            public PublicTypeLoader(string api, string extension = "1.0.0") => (this.api, this.extension) = (api, extension);
            public Stream Open(string path) => GetContentStreamAtPath(path);
            protected override Stream GetContentStreamAtPath(string path)
                => base.GetContentStreamAtPath($"microsoftgraph/microsoft.graph/{this.api}/{this.extension}/{path}");
        }
    }
}
