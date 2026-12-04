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

describe.each(['beta', 'v1.0'])('%s stable patch contracts', apiVersion => {
  let csdl: CSDL;
  let config: Config;
  let swagger: Swagger;

  beforeAll(async () => {
    config = new Config(apiVersion, '1.0.1');
    csdl = await parseXML(config.MetadataFilePath);
    swagger = generateSwagger(csdl, config);
  });

  it('changes only the supported write guards and versioned documentation', () => {
    const expected = generateSwagger(csdl, new Config(apiVersion, '1.0.0'));
    for (const [entityName, properties] of Object.entries(readOnlyProperties)) {
      for (const propertyName of properties) {
        getDefinition(expected, entityName).properties[propertyName].readOnly = true;
      }
    }
    for (const [entityName, entityConfig] of config.EntityTypes) {
      for (const [propertyName, description] of Object.entries(entityConfig.PropertyDescriptions ?? {})) {
        getDefinition(expected, entityName).properties[propertyName].description = description;
      }
    }

    expect(swagger).toEqual(expected);
    expect(JSON.parse(readFileSync(`output/microsoftgraph-${apiVersion}-1.0.1.json`, 'utf8')))
      .toEqual(JSON.parse(JSON.stringify(swagger)));
  });

  it('publishes the same generated type graph with only the supported mutability corrections', () => {
    const root = `../../generated/microsoftgraph/microsoft.graph/${apiVersion}`;
    const baseline: SerializedType[] = JSON.parse(readFileSync(`${root}/1.0.0/types.json`, 'utf8'));
    const published: SerializedType[] = JSON.parse(readFileSync(`${root}/1.0.1/types.json`, 'utf8'));
    const objectNames: Record<string, string> = {
      'microsoft.graph.group': 'Microsoft.Graph/groups',
      'microsoft.graph.application': 'Microsoft.Graph/applications',
      'microsoft.graph.servicePrincipal': 'Microsoft.Graph/servicePrincipals',
    };
    for (const [entityName, properties] of Object.entries(readOnlyProperties)) {
      const body = baseline.find(type => type.name === objectNames[entityName])!;
      for (const propertyName of properties) {
        body.properties![propertyName].flags |= 2;
      }
    }
    for (const types of [baseline, published]) {
      for (const type of types) {
        for (const property of Object.values(type.properties ?? {})) {
          delete property.description;
        }
      }
    }
    expect(published).toEqual(baseline);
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
    const invalidConfig = new Config(apiVersion, '1.0.1');
    invalidConfig.EntityTypes.get('microsoft.graph.group')!.PropertyDescriptions = {
      isManagementRestrictedd: 'Invalid override',
    };
    expect(() => generateSwagger(csdl, invalidConfig)).toThrow(
      'Property description isManagementRestrictedd from config.yml is not present in microsoft.graph.group',
    );
  });
});
