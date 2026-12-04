// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using FluentAssertions;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Azure.Bicep.Types.Concrete;

namespace Microsoft.Graph.Bicep.Types.UnitTests
{
    [TestClass]
    public class MicrosoftGraphTypeLoaderTests
    {
        private class VersionedTypeLoader : MicrosoftGraphTypeLoader
        {
            private readonly string apiVersion;
            private readonly string extensionVersion;

            public VersionedTypeLoader(string apiVersion, string extensionVersion)
            {
                this.apiVersion = apiVersion;
                this.extensionVersion = extensionVersion;
            }

            protected override Stream GetContentStreamAtPath(string path)
                => base.GetContentStreamAtPath($"microsoftgraph/microsoft.graph/{apiVersion}/{extensionVersion}/{path}");
        }

        private IEnumerable<string> minTypes = new List<string>
        {
            "Microsoft.Graph/applications@beta",
            "Microsoft.Graph/servicePrincipals@beta",
            "Microsoft.Graph/groups@beta",
            "Microsoft.Graph/appRoleAssignedTo@beta",
            "Microsoft.Graph/oauth2PermissionGrants@beta",
            "Microsoft.Graph/applications@v1.0",
            "Microsoft.Graph/servicePrincipals@v1.0",
            "Microsoft.Graph/groups@v1.0",
            "Microsoft.Graph/appRoleAssignedTo@v1.0",
            "Microsoft.Graph/oauth2PermissionGrants@v1.0",
            "Microsoft.Graph/applications/federatedIdentityCredentials@beta",
            "Microsoft.Graph/applications/federatedIdentityCredentials@v1.0",
        };

        private IReadOnlyDictionary<string, string> typesWithRequiredKey = new Dictionary<string, string>
        {
            ["Microsoft.Graph/applications@beta"] = "uniqueName",
            ["Microsoft.Graph/groups@beta"] = "uniqueName",
            ["Microsoft.Graph/servicePrincipals@beta"] = "appId",
            ["Microsoft.Graph/applications@v1.0"] = "uniqueName",
            ["Microsoft.Graph/groups@v1.0"] = "uniqueName",
            ["Microsoft.Graph/servicePrincipals@v1.0"] = "appId",
            ["Microsoft.Graph/applications/federatedIdentityCredentials@beta"] = "name",
            ["Microsoft.Graph/applications/federatedIdentityCredentials@v1.0"] = "name",
        };

        private IReadOnlyDictionary<string, string> typesWithConstantKey = new Dictionary<string, string>
        {
            ["Microsoft.Graph/applications@beta"] = "uniqueName",
            ["Microsoft.Graph/groups@beta"] = "uniqueName",
            ["Microsoft.Graph/applications@v1.0"] = "uniqueName",
            ["Microsoft.Graph/groups@v1.0"] = "uniqueName",
        };

        private IReadOnlySet<string> directoryObjects = new HashSet<string>
        {
            "Microsoft.Graph/applications@beta",
            "Microsoft.Graph/servicePrincipals@beta",
            "Microsoft.Graph/groups@beta",
        };

        [TestMethod]
        public void MSGraphTypeLoader_can_load_all_types_without_throwing()
        {
            var typeLoader = new MicrosoftGraphTypeLoader();
            var index = typeLoader.LoadTypeIndex();

            index.Resources.Keys.Should().NotBeEmpty();

            foreach (var kvp in index.Resources)
            {
                var resourceType = typeLoader.LoadResourceType(kvp.Value);
            }

            foreach (var (resourceType, functionsByApiVersion) in index.ResourceFunctions)
            {
                foreach (var (apiVersion, functions) in functionsByApiVersion)
                {
                    foreach (var functionLocation in functions)
                    {
                        var resourceFunctionType = typeLoader.LoadResourceFunctionType(functionLocation);
                    }
                }
            }
        }

        [TestMethod]
        public void MSGraphTypeLoader_can_load_resources_and_properties()
        {
            var typeLoader = new MicrosoftGraphTypeLoader();
            var index = typeLoader.LoadTypeIndex();
            var keys = index.Resources.Keys;

            // Loaded types should at least contain the minimum list of types
            foreach (var type in minTypes)
            {
                keys.Should().Contain(type);
            }

            foreach (var kvp in index.Resources)
            {
                var resourceType = typeLoader.LoadResourceType(kvp.Value);
                resourceType.Body.Should().NotBeNull();

                var objectType = resourceType.Body.Type as ObjectType;
                objectType.Should().NotBeNull();

                // check count of properties in body type
                var properties = objectType!.Properties;
                properties.Should().NotBeNull();
                properties.Should().HaveCountGreaterThan(4); // Should at least have id, <identifier>, type, and apiVersion

                // Check identifiers has correct flags
                if (typesWithRequiredKey.ContainsKey(kvp.Key))
                {
                    var identifier = typesWithRequiredKey[kvp.Key];
                    var expectedFlags = typesWithConstantKey.ContainsKey(kvp.Key)
                        ? ObjectTypePropertyFlags.Required | ObjectTypePropertyFlags.DeployTimeConstant
                        : ObjectTypePropertyFlags.Required;

                    properties[identifier].Flags.Should().HaveFlag(expectedFlags);
                }

                // Check directory objects have "id" and "deletedDateTime" properties
                if (directoryObjects.Contains(kvp.Key))
                {
                    properties["id"].Flags.Should().HaveFlag(ObjectTypePropertyFlags.ReadOnly);
                    properties["deletedDateTime"].Flags.Should().HaveFlag(ObjectTypePropertyFlags.ReadOnly);
                }
            }
        }

        [TestMethod]
        public void MSGraphTypeLoader_type_keys_are_insensitively_unique()
        {
            var typeLoader = new MicrosoftGraphTypeLoader();
            var index = typeLoader.LoadTypeIndex();

            index.Resources.Keys.Select(x => x.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
            index.ResourceFunctions.Keys.Select(x => x.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
            foreach (var functionsByApiVersion in index.ResourceFunctions.Values)
            {
                functionsByApiVersion.Keys.Select(x => x.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
            }

        }

        [DataTestMethod]
        [DataRow("beta", "1.0.0")]
        [DataRow("v1.0", "1.0.0")]
        [DataRow("beta", "1.1.0-preview")]
        [DataRow("v1.0", "1.1.0-preview")]
        public void MSGraphTypeLoader_corrections_preserve_reads_and_conditional_writes(string apiVersion, string extensionVersion)
        {
            var loader = new VersionedTypeLoader(apiVersion, extensionVersion);
            var index = loader.LoadTypeIndex();
            var readOnlyProperties = new Dictionary<string, string[]>
            {
                ["groups"] = new[] { "isManagementRestricted", "serviceProvisioningErrors" },
                ["applications"] = new[] { "disabledByMicrosoftStatus", "verifiedPublisher" },
                ["servicePrincipals"] = new[] { "disabledByMicrosoftStatus" },
            };

            foreach (var (resourceName, propertyNames) in readOnlyProperties)
            {
                var resource = loader.LoadResourceType(index.Resources[$"Microsoft.Graph/{resourceName}@{apiVersion}"]);
                var body = resource.Body.Type.Should().BeOfType<ObjectType>().Subject;
                foreach (var propertyName in propertyNames)
                {
                    var property = body.Properties[propertyName];
                    property.Flags.Should().HaveFlag(ObjectTypePropertyFlags.ReadOnly);
                    property.Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.WriteOnly);
                    property.Type.Type.Should().NotBeNull();
                }
            }

            var servicePrincipal = loader.LoadResourceType(index.Resources[$"Microsoft.Graph/servicePrincipals@{apiVersion}"]);
            var servicePrincipalBody = servicePrincipal.Body.Type.Should().BeOfType<ObjectType>().Subject;
            foreach (var propertyName in new[] { "addIns", "appRoles", "homepage", "logoutUrl", "replyUrls", "servicePrincipalNames" })
            {
                servicePrincipalBody.Properties[propertyName].Flags.Should().NotHaveFlag(ObjectTypePropertyFlags.ReadOnly);
            }

            var group = loader.LoadResourceType(index.Resources[$"Microsoft.Graph/groups@{apiVersion}"]);
            var groupBody = group.Body.Type.Should().BeOfType<ObjectType>().Subject;
            groupBody.Properties["isManagementRestricted"].Description.Should().Contain(
                "[restricted management administrative units](https://learn.microsoft.com/en-us/entra/identity/role-based-access-control/admin-units-restricted-management)");
        }
    }
}
