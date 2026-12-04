// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

import { readFileSync } from 'fs';
import { Config } from '../src/config';
import { constructDataStructure } from '../src/deserializer';
import { DefinitionMap } from '../src/definitions/DefinitionMap';
import { CSDL } from '../src/definitions/RawTypes';
import { Definition, Swagger } from '../src/definitions/Swagger';
import { parseXML } from '../src/parser';
import { writeSwagger } from '../src/swaggerWriter';
import { validateReferences } from '../src/validator';

const readOnlyProperties: Record<string, string[]> = {
  'microsoft.graph.group': ['isManagementRestricted', 'serviceProvisioningErrors'],
  'microsoft.graph.application': ['disabledByMicrosoftStatus', 'verifiedPublisher'],
  'microsoft.graph.servicePrincipal': ['disabledByMicrosoftStatus'],
};

interface SerializedType {
  $type: string;
  name?: string;
  properties?: Record<string, { flags: number; description?: string }>;
}

function getDefinition(swagger: Swagger, name: string): Definition {
  const definition = swagger.definitions[name];
  if ('allOf' in definition) {
    const body = definition.allOf.find((item): item is Definition => 'properties' in item);
    if (body) {
      return body;
    }
  } else if ('properties' in definition) {
    return definition;
  }
  throw new Error(`Missing object definition ${name}`);
}

function generateSwagger(csdl: CSDL, config: Config): Swagger {
  const definitions = constructDataStructure(csdl, new DefinitionMap(), config);
  return writeSwagger(validateReferences(definitions, config), config);
}

describe.each([
  ['beta', '1.0.0'], ['v1.0', '1.0.0'],
  ['beta', '1.1.0-preview'], ['v1.0', '1.1.0-preview'],
])('%s/%s corrected contracts', (apiVersion, extensionVersion) => {
  let csdl: CSDL;
  let config: Config;
  let swagger: Swagger;

  beforeAll(async () => {
    config = new Config(apiVersion, extensionVersion);
    csdl = await parseXML(config.MetadataFilePath);
    swagger = generateSwagger(csdl, config);
  });

  it('carries the real CSDL producer guards through both Swagger snapshots and serialized types', () => {
    const output: Swagger = JSON.parse(readFileSync(`output/microsoftgraph-${apiVersion}-${extensionVersion}.json`, 'utf8'));
    const releaseType = extensionVersion.endsWith('preview') ? 'preview' : 'official';
    const specification: Swagger = JSON.parse(readFileSync(
      `../../swagger/specification/microsoftgraph/resource-manager/microsoftgraph/${releaseType}/${apiVersion}/${extensionVersion}.json`, 'utf8',
    ));
    const types: SerializedType[] = JSON.parse(readFileSync(
      `../../generated/microsoftgraph/microsoft.graph/${apiVersion}/${extensionVersion}/types.json`, 'utf8',
    ));
    const objectNames: Record<string, string> = {
      'microsoft.graph.group': 'Microsoft.Graph/groups',
      'microsoft.graph.application': 'Microsoft.Graph/applications',
      'microsoft.graph.servicePrincipal': 'Microsoft.Graph/servicePrincipals',
    };
    for (const [entityName, properties] of Object.entries(readOnlyProperties)) {
      for (const propertyName of properties) {
        const produced = getDefinition(swagger, entityName).properties[propertyName];
        expect(produced.readOnly).toBe(true);
        expect(getDefinition(output, entityName).properties[propertyName].readOnly).toBe(produced.readOnly);
        expect(getDefinition(specification, entityName).properties[propertyName].readOnly).toBe(produced.readOnly);
        const property = types.find(type => type.name === objectNames[entityName])!.properties![propertyName];
        expect(property.flags & 2).toBe(2);
        expect(property.flags & 4).toBe(0);
      }
    }
    for (const [entityName, entityConfig] of config.EntityTypes) {
      for (const [propertyName, description] of Object.entries(entityConfig.PropertyDescriptions ?? {})) {
        expect(getDefinition(swagger, entityName).properties[propertyName].description).toBe(description);
        expect(getDefinition(output, entityName).properties[propertyName].description).toBe(description);
        expect(getDefinition(specification, entityName).properties[propertyName].description).toBe(description);
        expect(types.find(type => type.name === objectNames[entityName])!.properties![propertyName].description)
          .toBe(description);
      }
    }
  });

  it('retains the version-specific relationship representation', () => {
    const types: SerializedType[] = JSON.parse(readFileSync(
      `../../generated/microsoftgraph/microsoft.graph/${apiVersion}/${extensionVersion}/types.json`, 'utf8',
    ));
    const member = types.find(type => type.name === 'MicrosoftGraphRelationshipMember');
    if (extensionVersion === '1.1.0-preview') {
      expect(Object.keys(member!.properties!)).toEqual([
        'id', 'type', 'displayName', 'userPrincipalName', 'appId', 'uniqueName',
      ]);
    } else {
      expect(member).toBeUndefined();
    }
  });

  it('preserves readable values and writable or conditionally writable service-principal inputs', () => {
    for (const [entityName, properties] of Object.entries(readOnlyProperties)) {
      for (const propertyName of properties) {
        expect(getDefinition(swagger, entityName).properties[propertyName].readOnly).toBe(true);
      }
    }
    const servicePrincipal = getDefinition(swagger, 'microsoft.graph.servicePrincipal');
    for (const propertyName of [
      'addIns', 'appRoles', 'homepage', 'logoutUrl', 'replyUrls', 'servicePrincipalNames',
      'appDescription', 'appDisplayName', 'servicePrincipalType', 'info', 'loginUrl', 'verifiedPublisher',
    ]) {
      expect(servicePrincipal.properties[propertyName].readOnly).toBe(false);
    }
    expect(getDefinition(swagger, 'microsoft.graph.appRole').properties.origin.readOnly).toBe(true);
    expect(getDefinition(swagger, 'microsoft.graph.application').properties.info.readOnly).toBe(false);
  });

  it('preserves the versioned guidance through metadata deserialization and Swagger serialization', () => {
    const property = getDefinition(swagger, 'microsoft.graph.group').properties.isManagementRestricted;
    expect(property.description).toContain('Read-only.');
    expect(property.description).toContain(
      '[restricted management administrative units](https://learn.microsoft.com/en-us/entra/identity/role-based-access-control/admin-units-restricted-management)',
    );
    expect(property.description).not.toContain('default value');
  });

  it('rejects a misspelled description override instead of silently publishing missing guidance', () => {
    const invalidConfig = new Config(apiVersion, extensionVersion);
    invalidConfig.EntityTypes.get('microsoft.graph.group')!.PropertyDescriptions = {
      isManagementRestrictedd: 'Invalid override',
    };
    expect(() => generateSwagger(csdl, invalidConfig)).toThrow(
      'Property description isManagementRestrictedd from config.yml is not present in microsoft.graph.group',
    );
  });
});
