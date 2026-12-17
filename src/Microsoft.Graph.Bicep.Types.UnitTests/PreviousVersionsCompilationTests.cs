// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System;
using System.Diagnostics;
using System.IO;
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
                "{\"experimentalFeaturesEnabled\":{\"extensibility\":true},\"analyzers\":{\"core\":{\"enabled\":false}}}");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_GeneratedType_PreservesReadOnlyCompositeIdentity(string parent)
        {
            var loader = new PublicBetaTypeLoader();
            var index = loader.LoadTypeIndex();
            var key = $"Microsoft.Graph/{parent}/previousVersions@beta";
            index.Resources.Should().ContainKey(key);
            var resource = loader.LoadResourceType(index.Resources[key]);
            resource.Flags.Should().HaveFlag(ResourceFlags.ReadOnly);
            var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
            body.Properties["name"].Flags.Should().HaveFlag(ObjectTypePropertyFlags.Required);
            body.Properties["name"].Flags.Should().HaveFlag(ObjectTypePropertyFlags.Identifier);
            body.Properties["name"].Flags.Should().HaveFlag(ObjectTypePropertyFlags.DeployTimeConstant);
            body.Properties["name"].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.ReadOnly);
            foreach (var property in new[] { "version", "policy", "paramsSchema", "lastModifiedDateTime", "id" })
            {
                body.Properties[property].Flags.Should().HaveFlag(ObjectTypePropertyFlags.ReadOnly);
                body.Properties[property].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.Identifier);
                body.Properties[property].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.Required);
            }
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_ExistingCompositeName_CompilesAndPreservesWireContract(string parent)
        {
            var result = Compile(parent, "existing", "name: '${policyName}/${policyVersion}'", "existing");
            result.ExitCode.Should().Be(0, result.Diagnostics);
            result.Diagnostics.Should().NotContain("BCP081", "the real generated type must be recognized");

            using var template = JsonDocument.Parse(File.ReadAllText(result.Template));
            var resource = template.RootElement.GetProperty("resources").GetProperty("previous");
            resource.GetProperty("existing").GetBoolean().Should().BeTrue();
            resource.GetProperty("type").GetString().Should().Be($"Microsoft.Graph/{parent}/previousVersions@beta");
            resource.GetProperty("import").GetString().Should().Be("MicrosoftGraphBeta");
            var properties = resource.GetProperty("properties");
            properties.GetProperty("name").GetString().Should().Be("[format('{0}/{1}', parameters('policyName'), parameters('policyVersion'))]");
            properties.TryGetProperty("version", out _).Should().BeFalse();
            template.RootElement.GetProperty("outputs").GetProperty("version").GetProperty("value")
                .GetString().Should().Contain(".version");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions", "missing-name", "")]
        [DataRow("resourcePolicyBuiltInDefinitions", "missing-name", "")]
        [DataRow("resourcePolicyDefinitions", "version-only", "version: policyVersion")]
        [DataRow("resourcePolicyBuiltInDefinitions", "version-only", "version: policyVersion")]
        [DataRow("resourcePolicyDefinitions", "uniqueName-only", "uniqueName: policyName")]
        [DataRow("resourcePolicyBuiltInDefinitions", "uniqueName-only", "uniqueName: policyName")]
        public void PreviousVersions_WithoutCompositeName_ReportsMissingIdentifier(string parent, string scenario, string properties)
        {
            var result = Compile(parent, scenario, properties, "existing");
            result.Diagnostics.Should().Contain("BCP035").And.Contain("\"name\"");
            result.Diagnostics.Should().NotContain("BCP081");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_NonExistingDeclaration_ReportsReadOnlyResource(string parent)
        {
            var result = Compile(parent, "create", "name: '${policyName}/${policyVersion}'", "");
            result.Diagnostics.Should().Contain("BCP245");
            result.Diagnostics.Should().NotContain("BCP081");
        }

        [DataTestMethod]
        [DataRow("resourcePolicyDefinitions")]
        [DataRow("resourcePolicyBuiltInDefinitions")]
        public void PreviousVersions_VersionAlongsideName_FailsCompilation(string parent)
        {
            var result = Compile(parent, "write-version", "name: '${policyName}/${policyVersion}'\n  version: policyVersion", "existing");
            result.ExitCode.Should().NotBe(0);
            result.Diagnostics.Should().Contain("BCP173").And.Contain("\"version\"");
            result.Diagnostics.Should().NotContain("BCP081");
        }

        private static (int ExitCode, string Diagnostics, string Template) Compile(string parent, string scenario, string properties, string existing)
        {
            var source = Path.Combine(ArtifactDirectory, $"{parent}-{scenario}.bicep");
            File.WriteAllText(source,
                "extension './graph.tgz'\n" +
                "param policyName string = 'test-policy'\nparam policyVersion string = '1.2.3'\n" +
                $"resource previous 'Microsoft.Graph/{parent}/previousVersions@beta' {existing} = {{\n  {properties}\n}}\n" +
                "output version string = previous.version\noutput policy string = previous.policy\n");
            var template = Path.ChangeExtension(source, ".json");
            var result = Run("build", source, "--outfile", template);
            File.WriteAllText(Path.ChangeExtension(source, ".diagnostics.txt"), result.Diagnostics);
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
