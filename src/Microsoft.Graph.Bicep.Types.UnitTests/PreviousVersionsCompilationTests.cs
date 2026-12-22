// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System;
using System.Diagnostics;
using System.IO;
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
        private static readonly string Bicep = Environment.GetEnvironmentVariable("BICEP_CLI_PATH") ?? "bicep";
        private static readonly string ArtifactDirectory = Path.Combine(AppContext.BaseDirectory, "artifacts", "previousVersions");
        private const string Identifiers = "policyDefinitionUniqueName: policyName\n  version: policyVersion";

        [ClassInitialize]
        public static void Initialize(TestContext context)
        {
            Directory.CreateDirectory(ArtifactDirectory);
            var loader = new PublicBetaTypeLoader();
            foreach (var file in new[] { "index.json", "types.json" })
            {
                using var input = loader.Open(file);
                using var output = File.Create(Path.Combine(ArtifactDirectory, file));
                input.CopyTo(output);
            }

            var package = Run("publish-extension", Path.Combine(ArtifactDirectory, "index.json"),
                "--target", Path.Combine(ArtifactDirectory, "graph.tgz"), "--force");
            package.ExitCode.Should().Be(0, package.Diagnostics);
            File.WriteAllText(Path.Combine(ArtifactDirectory, "bicepconfig.json"),
                "{\"experimentalFeaturesEnabled\":{\"extensibility\":true},\"analyzers\":{\"core\":{\"enabled\":false}}}", Encoding.UTF8);
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_GeneratedType_PreservesReadOnlyNaturalIdentity(string parent)
        {
            var loader = new PublicBetaTypeLoader();
            var index = loader.LoadTypeIndex();
            var key = $"Microsoft.Graph/{parent}/previousVersions@beta";
            index.Resources.Should().ContainKey(key);
            var resource = loader.LoadResourceType(index.Resources[key]);
            resource.Flags.Should().HaveFlag(ResourceFlags.ReadOnly);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties.Should().NotContainKey("name");
            body.Properties.Should().NotContainKey("parent");
            body.Properties.Should().NotContainKey("uniqueName");
            foreach (var identifier in new[] { "policyDefinitionUniqueName", "version" })
            {
                body.Properties[identifier].Flags.Should().Be(ObjectTypePropertyFlags.Required |
                    ObjectTypePropertyFlags.Identifier | ObjectTypePropertyFlags.DeployTimeConstant);
            }
            foreach (var property in new[] { "policy", "paramsSchema", "lastModifiedDateTime", "id" })
            {
                body.Properties[property].Flags.Should().HaveFlag(ObjectTypePropertyFlags.ReadOnly);
                body.Properties[property].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.Identifier);
                body.Properties[property].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.Required);
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_ExistingNaturalIdentity_CompilesAndPreservesWireContract(string parent)
        {
            var result = Compile(parent, "existing", Identifiers, "existing");
            result.ExitCode.Should().Be(0, result.Diagnostics);
            result.Diagnostics.Should().BeNullOrWhiteSpace("the real generated type must accept both explicit identifiers without warnings");

            using var template = JsonDocument.Parse(File.ReadAllText(result.Template, Encoding.UTF8));
            var resource = template.RootElement.GetProperty("resources").GetProperty("previous");
            AssertCompiledResource(resource, parent, "[parameters('policyName')]", "[parameters('policyVersion')]");
        }

        [TestMethod]
        public void PreviousVersions_Quickstart_ProducesBothParentRuntimeFixture()
        {
            var source = Path.Combine(ArtifactDirectory, "previousVersions-both-parents.bicep");
            var quickstart = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "previousVersions.bicep"), Encoding.UTF8);
            quickstart.Should().Contain("br:mcr.microsoft.com/bicep/extensions/microsoftgraph/beta:1.0.0");
            File.WriteAllText(source, quickstart.Replace(
                "br:mcr.microsoft.com/bicep/extensions/microsoftgraph/beta:1.0.0", "./graph.tgz"), Encoding.UTF8);
            var templatePath = Path.ChangeExtension(source, ".json");
            var result = Run("build", source, "--outfile", templatePath);
            File.WriteAllText(Path.ChangeExtension(source, ".diagnostics.txt"), result.Diagnostics, Encoding.UTF8);
            result.ExitCode.Should().Be(0, result.Diagnostics);
            result.Diagnostics.Should().BeNullOrWhiteSpace();

            using var template = JsonDocument.Parse(File.ReadAllText(templatePath, Encoding.UTF8));
            var resources = template.RootElement.GetProperty("resources");
            resources.EnumerateObject().Should().HaveCount(2);
            AssertCompiledResource(resources.GetProperty("custom"), "resourcePolicyDefinitions", "[parameters('policyDefinitionUniqueName')]", "[parameters('policyVersion')]");
            AssertCompiledResource(resources.GetProperty("builtin"), "resourcePolicyBuiltInDefinitions", "[parameters('builtInPolicyDefinitionUniqueName')]", "[parameters('policyVersion')]");
            template.RootElement.GetProperty("imports").GetProperty("MicrosoftGraphBeta").GetProperty("version").GetString().Should().Be("1.0.0");
            foreach (var symbol in new[] { "custom", "builtin" })
            {
                template.RootElement.GetProperty("outputs").GetProperty($"{symbol}Version").GetProperty("value")
                    .GetString().Should().Be($"[reference('{symbol}').version]");
            }
        }

        [TestMethod]
        public void PreviousVersions_LiteralSelectors_ProduceRuntimeFixture()
        {
            var source = Path.Combine(ArtifactDirectory, "previousVersions-both-parents-literal.bicep");
            File.WriteAllText(source,
                "extension './graph.tgz'\n" +
                "resource custom 'Microsoft.Graph/resourcePolicyDefinitions/previousVersions@beta' existing = {\n" +
                "  policyDefinitionUniqueName: 'synthetic-policy'\n  version: '1.0.0'\n}\n" +
                "resource builtin 'Microsoft.Graph/resourcePolicyBuiltInDefinitions/previousVersions@beta' existing = {\n" +
                "  policyDefinitionUniqueName: 'synthetic-policy'\n  version: '1.0.0'\n}\n" +
                "output customVersion string = custom.version\noutput builtinVersion string = builtin.version\n", Encoding.UTF8);
            var templatePath = Path.ChangeExtension(source, ".json");
            var result = Run("build", source, "--outfile", templatePath);
            File.WriteAllText(Path.ChangeExtension(source, ".diagnostics.txt"), result.Diagnostics, Encoding.UTF8);
            result.ExitCode.Should().Be(0, result.Diagnostics);
            result.Diagnostics.Should().BeNullOrWhiteSpace();

            using var template = JsonDocument.Parse(File.ReadAllText(templatePath, Encoding.UTF8));
            template.RootElement.TryGetProperty("parameters", out _).Should().BeFalse();
            var resources = template.RootElement.GetProperty("resources");
            resources.EnumerateObject().Should().HaveCount(2);
            AssertCompiledResource(resources.GetProperty("custom"), "resourcePolicyDefinitions", "synthetic-policy", "1.0.0");
            AssertCompiledResource(resources.GetProperty("builtin"), "resourcePolicyBuiltInDefinitions", "synthetic-policy", "1.0.0");
            template.RootElement.GetProperty("imports").GetProperty("MicrosoftGraphBeta").GetProperty("version").GetString().Should().Be("1.0.0");
            foreach (var symbol in new[] { "custom", "builtin" })
            {
                template.RootElement.GetProperty("outputs").GetProperty($"{symbol}Version").GetProperty("value")
                    .GetString().Should().Be($"[reference('{symbol}').version]");
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "missing-both", "", "policyDefinitionUniqueName", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-both", "", "policyDefinitionUniqueName", "version")]
        [DataRow("resourcePolicyDefinitions", "version-only", "version: policyVersion", "policyDefinitionUniqueName", "policyDefinitionUniqueName")]
        [DataRow("resourcePolicyBuiltInDefinitions", "version-only", "version: policyVersion", "policyDefinitionUniqueName", "policyDefinitionUniqueName")]
        [DataRow("resourcePolicyDefinitions", "parent-only", "policyDefinitionUniqueName: policyName", "version", "version")]
        [DataRow("resourcePolicyBuiltInDefinitions", "parent-only", "policyDefinitionUniqueName: policyName", "version", "version")]
        public void PreviousVersions_MissingNaturalIdentifier_ReportsRequiredProperties(string parent, string scenario, string properties, string missing, string alsoMissing)
        {
            var result = Compile(parent, scenario, properties, "existing");
            result.Diagnostics.Should().Contain("BCP035").And.Contain(missing).And.Contain(alsoMissing);
            result.Diagnostics.Should().NotContain("BCP081");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_LegacyCompositeName_IsNotAnIdentifier(string parent)
        {
            var result = Compile(parent, "legacy-name", "name: '${policyName}/${policyVersion}'", "existing");
            result.Diagnostics.Should().Contain("BCP035").And.Contain("policyDefinitionUniqueName").And.Contain("version");
            result.Diagnostics.Should().Contain("BCP037").And.Contain("\"name\"");
            result.Diagnostics.Should().NotContain("BCP081");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "name", "name: '${policyName}/${policyVersion}'")]
        [DataRow("resourcePolicyBuiltInDefinitions", "name", "name: '${policyName}/${policyVersion}'")]
        [DataRow("resourcePolicyDefinitions", "parent", "parent: {}")]
        [DataRow("resourcePolicyBuiltInDefinitions", "parent", "parent: {}")]
        [DataRow("resourcePolicyDefinitions", "uniqueName", "uniqueName: policyName")]
        [DataRow("resourcePolicyBuiltInDefinitions", "uniqueName", "uniqueName: policyName")]
        public void PreviousVersions_UndeclaredIdentityProperties_ReportUnsupportedProperty(string parent, string property, string assignment)
        {
            var result = Compile(parent, $"unsupported-{property}", $"{Identifiers}\n  {assignment}", "existing");
            result.Diagnostics.Should().Contain("BCP037").And.Contain($"\"{property}\"");
            result.Diagnostics.Should().NotContain("BCP035").And.NotContain("BCP081");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_NonExistingDeclaration_ReportsReadOnlyResource(string parent)
        {
            var result = Compile(parent, "create", Identifiers, "");
            // Graph resource validation reports BCP245 as a warning in this compiler.
            // GET-only Swagger and ResourceFlags.ReadOnly are the producer contract;
            // runtime must still reject non-existing writes.
            result.Diagnostics.Should().Contain("BCP245");
            result.Diagnostics.Should().NotContain("BCP081");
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
            var result = Compile(parent, $"write-{property}", $"{Identifiers}\n  {property}: {value}", "existing");
            result.ExitCode.Should().NotBe(0);
            result.Diagnostics.Should().Contain("BCP173").And.Contain($"\"{property}\"");
            result.Diagnostics.Should().NotContain("BCP081");
        }

        private static void AssertCompiledResource(JsonElement resource, string parent, string policyValue, string versionValue)
        {
            resource.GetProperty("existing").GetBoolean().Should().BeTrue();
            resource.GetProperty("type").GetString().Should().Be($"Microsoft.Graph/{parent}/previousVersions@beta");
            resource.GetProperty("import").GetString().Should().Be("MicrosoftGraphBeta");
            var properties = resource.GetProperty("properties");
            properties.EnumerateObject().Should().HaveCount(2);
            properties.GetProperty("policyDefinitionUniqueName").GetString().Should().Be(policyValue);
            properties.GetProperty("version").GetString().Should().Be(versionValue);
            properties.TryGetProperty("name", out _).Should().BeFalse();
        }

        private static (int ExitCode, string Diagnostics, string Template) Compile(string parent, string scenario, string properties, string existing)
        {
            var source = Path.Combine(ArtifactDirectory, $"{parent}-{scenario}.bicep");
            File.WriteAllText(source,
                "extension './graph.tgz'\n" +
                "param policyName string = 'test-policy'\nparam policyVersion string = '1.2.3'\n" +
                $"resource previous 'Microsoft.Graph/{parent}/previousVersions@beta' {existing} = {{\n  {properties}\n}}\n" +
                "output version string = previous.version\noutput policy string = previous.policy\n", Encoding.UTF8);
            var template = Path.ChangeExtension(source, ".json");
            var result = Run("build", source, "--outfile", template);
            File.WriteAllText(Path.ChangeExtension(source, ".diagnostics.txt"), result.Diagnostics, Encoding.UTF8);
            return (result.ExitCode, result.Diagnostics, template);
        }

        private static (int ExitCode, string Diagnostics) Run(params string[] arguments)
        {
            var start = new ProcessStartInfo(Bicep) { RedirectStandardOutput = true, RedirectStandardError = true };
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

        private sealed class PublicBetaTypeLoader : MicrosoftGraphTypeLoader
        {
            public Stream Open(string path) => GetContentStreamAtPath(path);

            protected override Stream GetContentStreamAtPath(string path)
                => base.GetContentStreamAtPath($"microsoftgraph/microsoft.graph/beta/1.0.0/{path}");
        }
    }
}
