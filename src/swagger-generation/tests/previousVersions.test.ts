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
  it('carries both explicit required keys from additions through the real merge into both snapshots', () => {
    const body = additions.definitions[definitionName].allOf[1]
    expect(body.required).toEqual(['policyDefinitionUniqueName', 'version'])
    expect(body.properties).not.toHaveProperty('name')
    for (const key of ['policyDefinitionUniqueName', 'version']) {
      expect(body.properties[key]).toMatchObject({
        type: 'string',
        'x-ms-graph-key': true,
        'x-constant-key': true,
      })
      expect(body.properties[key].readOnly).not.toBe(true)
    }
    for (const property of ['policy', 'paramsSchema', 'lastModifiedDateTime']) {
      expect(body.properties[property].readOnly).toBe(true)
    }
    const merged = mergeSwaggerAdditions({ definitions: {}, paths: {} }, additions)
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
      }
    },
  )

  it.each(['resourcePolicyDefinitions', 'resourcePolicyBuiltInDefinitions'])(
    'generates exactly the approved identity and read-only outputs for %s',
    parent => {
      const types = JSON.parse(fs.readFileSync(path.join(root, 'generated/microsoftgraph/microsoft.graph/beta/1.0.0/types.json'), 'utf8'))
      const resource = types.find((type: { $type: string; name: string }) =>
        type.$type === 'ResourceType' && type.name === `Microsoft.Graph/${parent}/previousVersions@beta`)
      expect(resource.flags).toBe(1)
      const body = types[Number(resource.body.$ref.split('/')[1])]
      expect(Object.keys(body.properties).sort()).toEqual([
        'type', 'apiVersion', 'policyDefinitionUniqueName', 'version', 'policy', 'paramsSchema', 'lastModifiedDateTime', 'id',
      ].sort())
      for (const key of ['policyDefinitionUniqueName', 'version']) {
        expect(body.properties[key].flags).toBe(25) // Required | Identifier | DeployTimeConstant
      }
      for (const property of ['policy', 'paramsSchema', 'lastModifiedDateTime', 'id']) {
        expect(body.properties[property].flags).toBe(2) // ReadOnly
      }
    },
  )
})
