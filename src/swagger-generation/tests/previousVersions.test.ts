// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

import fs from 'fs'
import path from 'path'
import { mergeSwaggerAdditions } from '../src/swaggerAdditions'

const root = path.resolve(__dirname, '../../..')
const additions = JSON.parse(fs.readFileSync(path.join(root, 'src/swagger-generation/additions/beta/1.0.0.json'), 'utf8'))
const snapshots = [
  'src/swagger-generation/output/microsoftgraph-beta-1.0.0.json',
  'swagger/specification/microsoftgraph/resource-manager/microsoftgraph/official/beta/1.0.0.json',
]
const definitionName = 'microsoft.graph.resourcePolicyDefinitionVersion'

describe('public beta/1.0.0 previousVersions natural identity', () => {
  it('preserves the natural Graph key without adding parent selectors to the REST body', () => {
    const body = additions.definitions[definitionName].allOf[1]
    expect(body.required).toEqual(['version'])
    expect(body.properties).not.toHaveProperty('name')
    expect(body.properties).not.toHaveProperty('parent')
    expect(body.properties).not.toHaveProperty('policyDefinitionUniqueName')
    expect(body.properties.version).toMatchObject({
      type: 'string',
      readOnly: true,
      'x-ms-graph-key': true,
      'x-constant-key': true,
    })
    for (const property of ['policy', 'paramsSchema', 'lastModifiedDateTime']) {
      expect(body.properties[property].readOnly).toBe(true)
    }
    const merged = mergeSwaggerAdditions({
      definitions: {},
      paths: {
        '/{rootScope}/providers/Microsoft.Graph/applications/{applicationsId}/federatedIdentityCredentials/{federatedIdentityCredentialId}': { get: {}, put: {} },
      },
    }, additions)
    for (const snapshotPath of snapshots) {
      const snapshot = JSON.parse(fs.readFileSync(path.join(root, snapshotPath), 'utf8'))
      expect(snapshot.definitions[definitionName]).toEqual(
        (merged.definitions as Record<string, unknown>)[definitionName],
      )
    }
  })

  it.each(['resourcePolicyDefinitions', 'resourcePolicyBuiltInDefinitions'])(
    'retains only GET routes for %s/previousVersions in additions and both snapshots',
    parent => {
      for (const swagger of [additions, ...snapshots.map(file => JSON.parse(fs.readFileSync(path.join(root, file), 'utf8')))]) {
        const prefix = `/{rootScope}/providers/Microsoft.Graph/${parent}/`
        const routes = Object.entries(swagger.paths).filter(([route]) => route.startsWith(prefix) && route.includes('/previousVersions'))
        expect(routes).toHaveLength(2)
        for (const [, operations] of routes) {
          expect(Object.keys(operations as object)).toEqual(['get'])
        }
        const leaf = swagger.paths[`${prefix}{${parent === 'resourcePolicyDefinitions' ? 'resourcePolicyDefinitionName' : 'resourcePolicyBuiltInDefinitionName'}}/previousVersions/{versionName}`]
        expect(leaf.get.responses['200'].schema.$ref).toBe(`#/definitions/${definitionName}`)
        if (swagger !== additions) {
          expect(leaf.get['x-ms-bicep-parent']).toEqual({
            resourceType: `Microsoft.Graph/${parent}`,
            identifierBindings: { policyDefinitionUniqueName: 'uniqueName' },
            required: true,
          })
        }
      }
    },
  )

  it.each(['resourcePolicyDefinitions', 'resourcePolicyBuiltInDefinitions'])(
    'generates exactly the approved identity and read-only outputs for %s',
    parent => {
      const types = JSON.parse(fs.readFileSync(path.join(root, 'generated/microsoftgraph/microsoft.graph/beta/1.0.0/types.json'), 'utf8'))
      const resource = types.find((type: { $type: string; name: string }) =>
        type.$type === 'ResourceType' && type.name === `Microsoft.Graph/${parent}/previousVersions@beta`)
      expect(resource.readableScopes).toBe(31)
      expect(resource.writableScopes).toBe(0)
      const body = types[Number(resource.body.$ref.split('/')[1])]
      expect(Object.keys(body.properties).sort()).toEqual([
        'type', 'apiVersion', 'parent', 'version', 'policy', 'paramsSchema', 'lastModifiedDateTime', 'id',
      ].sort())
      expect(body.properties.version.flags).toBe(25) // Required | Identifier | DeployTimeConstant
      expect(body.properties.parent.flags).toBe(29) // Required | Identifier | DeployTimeConstant | WriteOnly
      expect(types[Number(body.properties.parent.type.$ref.split('/')[1])]).toEqual({
        $type: 'ResourceParentType',
        resourceType: `Microsoft.Graph/${parent}`,
        identifierBindings: { policyDefinitionUniqueName: 'uniqueName' },
      })
      for (const property of ['policy', 'paramsSchema', 'lastModifiedDateTime', 'id']) {
        expect(body.properties[property].flags).toBe(2) // ReadOnly
      }
    },
  )

  it.each(['beta', 'v1.0'])('adds optional native FIC parenting without changing its Graph name key in %s', apiVersion => {
    const snapshot = JSON.parse(fs.readFileSync(path.join(root,
      `swagger/specification/microsoftgraph/resource-manager/microsoftgraph/official/${apiVersion}/1.0.0.json`), 'utf8'))
    const operation = snapshot.paths[
      '/{rootScope}/providers/Microsoft.Graph/applications/{applicationsId}/federatedIdentityCredentials/{federatedIdentityCredentialId}'
    ]
    expect(Object.keys(operation)).toEqual(['put'])
    expect(operation.put['x-ms-bicep-parent']).toEqual({
      resourceType: 'Microsoft.Graph/applications',
      identifierBindings: { uniqueName: 'uniqueName' },
      required: false,
    })
    const types = JSON.parse(fs.readFileSync(path.join(root,
      `generated/microsoftgraph/microsoft.graph/${apiVersion}/1.0.0/types.json`), 'utf8'))
    const resource = types.find((type: { $type: string; name: string }) =>
      type.$type === 'ResourceType' && type.name === `Microsoft.Graph/applications/federatedIdentityCredentials@${apiVersion}`)
    expect(resource.readableScopes).toBe(31)
    expect(resource.writableScopes).toBe(31)
    const body = types[Number(resource.body.$ref.split('/')[1])]
    expect(body.properties.name.flags).toBe(17) // Required | Identifier (unchanged)
    expect(body.properties).not.toHaveProperty('uniqueName')
    expect(body.properties.parent.flags).toBe(28) // Identifier | DeployTimeConstant | WriteOnly
    expect(types[Number(body.properties.parent.type.$ref.split('/')[1])]).toEqual({
      $type: 'ResourceParentType',
      resourceType: 'Microsoft.Graph/applications',
      identifierBindings: { uniqueName: 'uniqueName' },
    })
  })
})
