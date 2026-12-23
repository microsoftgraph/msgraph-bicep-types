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
        private const string Identifiers = "version: 'synthetic-policy/1.0.0'";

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
        public void PreviousVersions_GeneratedType_RequiresOnlyFullyQualifiedVersion(string family)
        {
            var loader = new PublicTypeLoader("beta");
            var index = loader.LoadTypeIndex();
            var resource = loader.LoadResourceType(index.Resources[$"Microsoft.Graph/{family}/previousVersions@beta"]);
            resource.Flags.Should().HaveFlag(ResourceFlags.ReadOnly);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties.Should().NotContainKey("parent").And.NotContainKey("name").And.NotContainKey("uniqueName")
                .And.NotContainKey("policyDefinitionUniqueName");
            body.Properties["version"].Flags.Should().Be(ObjectTypePropertyFlags.Required |
                ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.DeployTimeConstant);
            body.Properties["version"].Type.Type.Should().BeOfType<StringType>().Subject.Pattern.Should().NotBeNullOrEmpty();
            foreach (var property in new[] { "policy", "paramsSchema", "lastModifiedDateTime", "id" })
            {
                body.Properties[property].Flags.Should().Be(ObjectTypePropertyFlags.ReadOnly);
            }
        }

        [DataTestMethod]
        [DataRow("explicit", "literal")]
        [DataRow("nested", "literal")]
        [DataRow("explicit", "params")]
        [DataRow("nested", "params")]
        [DataRow("explicit", "reference")]
        [DataRow("nested", "reference")]
        public void PreviousVersions_FullyQualifiedIdentifier_CompilesWithoutParent(string form, string identity)
        {
            var nested = form == "nested";
            var stem = $"previousVersions-both-parents-{form}-{identity}";
            var fixture = nested ? "previousVersions-nested.bicep" : "previousVersions.bicep";
            var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture), Encoding.UTF8);
            const string registry = "br:mcr.microsoft.com/bicep/extensions/microsoftgraph/beta:1.0.0";
            source.Should().Contain(registry);
            source = source.Replace(registry, "./beta/graph.tgz", StringComparison.Ordinal);
            if (identity == "literal")
            {
                source = source
                    .Replace("param policyDefinitionUniqueName string = 'synthetic-policy'", "", StringComparison.Ordinal)
                    .Replace("param builtInPolicyDefinitionUniqueName string = 'synthetic-policy'", "", StringComparison.Ordinal)
                    .Replace("param policyVersion string = '1.0.0'", "", StringComparison.Ordinal)
                    .Replace("uniqueName: policyDefinitionUniqueName", "uniqueName: 'synthetic-policy'", StringComparison.Ordinal)
                    .Replace("uniqueName: builtInPolicyDefinitionUniqueName", "uniqueName: 'synthetic-policy'", StringComparison.Ordinal)
                    .Replace("version: '${customDefinition.uniqueName}/${policyVersion}'",
                        "version: 'synthetic-policy/1.0.0'", StringComparison.Ordinal)
                    .Replace("version: '${builtinDefinition.uniqueName}/${policyVersion}'",
                        "version: 'synthetic-policy/1.0.0'", StringComparison.Ordinal);
            }
            else if (identity == "params")
            {
                source = source
                    .Replace("version: '${customDefinition.uniqueName}/${policyVersion}'",
                        "version: '${policyDefinitionUniqueName}/${policyVersion}'", StringComparison.Ordinal)
                    .Replace("version: '${builtinDefinition.uniqueName}/${policyVersion}'",
                        "version: '${builtInPolicyDefinitionUniqueName}/${policyVersion}'", StringComparison.Ordinal);
            }
            var result = Compile(stem, source);
            AssertSuccess(result);
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            AssertImport(template.RootElement, "beta");
            if (identity == "literal")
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
                properties.EnumerateObject().Should().HaveCount(1);
                properties.TryGetProperty("parent", out _).Should().BeFalse();
                var parameter = symbol == "custom" ? "policyDefinitionUniqueName" : "builtInPolicyDefinitionUniqueName";
                var expectedVersion = identity switch
                {
                    "literal" => "synthetic-policy/1.0.0",
                    "params" => $"[format('{{0}}/{{1}}', parameters('{parameter}'), parameters('policyVersion'))]",
                    _ => $"[format('{{0}}/{{1}}', reference('{parentSymbol}').uniqueName, parameters('policyVersion'))]",
                };
                properties.GetProperty("version").GetString().Should().Be(expectedVersion);
                var hasDependencies = resource.TryGetProperty("dependsOn", out var dependencies);
                hasDependencies.Should().Be(identity == "reference",
                    "resource references imply a dependency; nesting alone does not order independent existing reads");
                if (hasDependencies)
                {
                    dependencies.EnumerateArray().Should().Contain(value => value.GetString() == parentSymbol);
                }
                AssertReadOutput(template.RootElement, $"{symbol}Policy", childSymbol, "policy");
                AssertNoDeepInsert(template.RootElement, $"Microsoft.Graph/{family}@beta", "previousVersions");
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_Collection_PreservesFullyQualifiedReference(string family)
        {
            var source = "extension './beta/graph.tgz'\nparam policyNames array = ['synthetic-policy']\n" +
                $"resource definitions 'Microsoft.Graph/{family}@beta' existing = [for policyName in policyNames: {{ uniqueName: policyName }}]\n" +
                $"resource previous 'Microsoft.Graph/{family}/previousVersions@beta' existing = [for (policyName, i) in policyNames: {{\n" +
                " version: '${definitions[i].uniqueName}/1.0.0'\n}]\noutput policies array = [for (policyName, i) in policyNames: previous[i].policy]\n";
            var result = Compile($"erp-{family}-loop", source);
            AssertSuccess(result);
            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            var previous = template.RootElement.GetProperty("resources").GetProperty("previous");
            previous.GetProperty("properties").GetProperty("version").GetString().Should()
                .Be("[format('{0}/1.0.0', reference(format('definitions[{0}]', copyIndex())).uniqueName)]");
            previous.GetProperty("properties").TryGetProperty("parent", out _).Should().BeFalse();
            previous.GetProperty("dependsOn").EnumerateArray().Should()
                .Contain(value => value.GetString() == "[format('definitions[{0}]', copyIndex())]");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "missing-version", "", "BCP035", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-version", "", "BCP035", "version")]
        [DataRow("resourcePolicyDefinitions", "wrong-version", "version: 42", "BCP036", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "wrong-version", "version: 42", "BCP036", "version")]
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
        public void PreviousVersions_NestedWithoutVersion_ReportsMissingVersion(string family)
        {
            var source = "extension './beta/graph.tgz'\n" +
                $"resource definition 'Microsoft.Graph/{family}@beta' existing = {{\n uniqueName: 'synthetic-policy'\n" +
                " resource previous 'previousVersions@beta' existing = {}\n}\n" +
                "output policy string = definition::previous.policy\n";
            var result = Compile($"erp-{family}-nested-missing-version", source);
            result.Diagnostics.Should().Contain("BCP035").And.Contain("version");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", false)]
        [DataRow("resourcePolicyBuiltInDefinitions", false)]
        [DataRow("resourcePolicyDefinitions", true)]
        [DataRow("resourcePolicyBuiltInDefinitions", true)]
        public void PreviousVersions_ParentProperty_IsRejected(string family, bool nested)
        {
            var source = "extension './beta/graph.tgz'\n" +
                $"resource definition 'Microsoft.Graph/{family}@beta' existing = {{\n uniqueName: 'synthetic-policy'\n";
            if (!nested) source += "}\n";
            var type = nested ? "previousVersions@beta" : $"Microsoft.Graph/{family}/previousVersions@beta";
            source += $"resource previous '{type}' existing = {{\n {Identifiers}\n parent: definition\n}}\n";
            if (nested) source += "}\n";
            source += $"output policy string = {(nested ? "definition::previous" : "previous")}.policy\n";
            var result = Compile($"erp-{family}-{(nested ? "nested" : "explicit")}-unsupported-parent", source);
            result.Diagnostics.Should().Contain("BCP037").And.Contain("\"parent\"");
            AssertKnownType(result.Diagnostics);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "1.0.0")]
        [DataRow("resourcePolicyBuiltInDefinitions", "1.0.0")]
        [DataRow("resourcePolicyDefinitions", "")]
        [DataRow("resourcePolicyBuiltInDefinitions", "")]
        [DataRow("resourcePolicyDefinitions", "/1.0.0")]
        [DataRow("resourcePolicyBuiltInDefinitions", "/1.0.0")]
        [DataRow("resourcePolicyDefinitions", "synthetic-policy/")]
        [DataRow("resourcePolicyBuiltInDefinitions", "synthetic-policy/")]
        [DataRow("resourcePolicyDefinitions", "synthetic-policy/1.0.0/extra")]
        [DataRow("resourcePolicyBuiltInDefinitions", "synthetic-policy/1.0.0/extra")]
        public void PreviousVersions_MalformedIdentifier_ReportsFormatDiagnostic(string family, string version)
        {
            var result = CompilePreviousVersion(family, $"malformed-{Convert.ToHexString(Encoding.UTF8.GetBytes(version))}",
                $"version: '{version}'");
            result.Diagnostics.Should().Contain("BCP416");
            AssertKnownType(result.Diagnostics);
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
            string family, string scenario, string properties, bool existing = true)
        {
            var source = "extension './beta/graph.tgz'\n" +
                $"resource definition 'Microsoft.Graph/{family}@beta' existing = {{ uniqueName: 'synthetic-policy' }}\n" +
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
