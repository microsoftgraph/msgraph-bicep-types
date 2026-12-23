// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

import fs from 'fs'
import path from 'path'
import { mergeSwaggerAdditions } from '../src/swaggerAdditions'

const root = path.resolve(__dirname, '../../..')
const read = (file: string) => JSON.parse(fs.readFileSync(path.join(root, file), 'utf8'))
const additions = read('src/swagger-generation/additions/beta/1.0.0.json')
const snapshots = [
  'src/swagger-generation/output/microsoftgraph-beta-1.0.0.json',
  'swagger/specification/microsoftgraph/resource-manager/microsoftgraph/official/beta/1.0.0.json',
]
const definitionName = 'microsoft.graph.resourcePolicyDefinitionVersion'
const parentName = 'microsoft.graph.resourcePolicyDefinitionParent'

describe('public beta/1.0.0 previousVersions object-parent identity', () => {
  it('produces the explicit object parent through ordinary Swagger definitions', () => {
    const body = additions.definitions[definitionName].allOf[1]
    expect(body.required).toEqual(['parent', 'version'])
    expect(body.properties).not.toHaveProperty('name')
    expect(body.properties).not.toHaveProperty('policyDefinitionUniqueName')
    expect(body.properties.parent).toMatchObject({
      $ref: `#/definitions/${parentName}`,
      'x-ms-graph-key': true,
    })
    expect(body.properties.parent).not.toHaveProperty('x-constant-key')
    expect(additions.definitions[parentName]).toMatchObject({
      type: 'object',
      properties: { uniqueName: { type: 'string' } },
      required: ['uniqueName'],
    })
    expect(body.properties.version).toMatchObject({
      type: 'string', readOnly: true, 'x-ms-graph-key': true, 'x-constant-key': true,
    })
    const merged = mergeSwaggerAdditions({ definitions: {}, paths: {} }, additions)
    for (const snapshotPath of snapshots) {
      for (const name of [definitionName, parentName]) {
        expect(read(snapshotPath).definitions[name]).toEqual(
          (merged.definitions as Record<string, unknown>)[name],
        )
      }
    }
  })

  it.each(['resourcePolicyDefinitions', 'resourcePolicyBuiltInDefinitions'])(
    'retains only GET routes for %s/previousVersions',
    parent => {
      for (const swagger of [additions, ...snapshots.map(read)]) {
        const prefix = `/{rootScope}/providers/Microsoft.Graph/${parent}/`
        const routes = Object.entries(swagger.paths).filter(([route]) => route.startsWith(prefix) && route.includes('/previousVersions'))
        expect(routes).toHaveLength(2)
        for (const [, operations] of routes) {
          expect(Object.keys(operations as object)).toEqual(['get'])
          expect(JSON.stringify(operations)).not.toContain('x-ms-bicep-parent')
        }
      }
    },
  )

  it.each(['resourcePolicyDefinitions', 'resourcePolicyBuiltInDefinitions'])(
    'generates supported object identity and read-only outputs for %s',
    parent => {
      const types = read('generated/microsoftgraph/microsoft.graph/beta/1.0.0/types.json')
      const resolve = (ref: { $ref: string }) => types[Number(ref.$ref.split('/')[1])]
      const resource = types.find((type: { $type: string; name: string }) =>
        type.$type === 'ResourceType' && type.name === `Microsoft.Graph/${parent}/previousVersions@beta`)
      expect(resource.flags).toBe(1)
      const body = resolve(resource.body)
      expect(Object.keys(body.properties).sort()).toEqual([
        'type', 'apiVersion', 'parent', 'version', 'policy', 'paramsSchema', 'lastModifiedDateTime', 'id',
      ].sort())
      expect(body.properties.version.flags).toBe(25)
      expect(body.properties.parent.flags).toBe(17)
      const parentObject = resolve(body.properties.parent.type)
      expect(parentObject.$type).toBe('ObjectType')
      expect(Object.keys(parentObject.properties)).toEqual(['uniqueName'])
      expect(parentObject.properties.uniqueName.flags).toBe(1)
      expect(resolve(parentObject.properties.uniqueName.type).$type).toBe('StringType')
      for (const property of ['policy', 'paramsSchema', 'lastModifiedDateTime', 'id']) {
        expect(body.properties[property].flags).toBe(2)
      }
      expect(types.some((type: { $type: string }) => type.$type === 'ResourceParentType')).toBe(false)
    },
  )

  it.each(['beta', 'v1.0'])('keeps the existing composite-name FIC contract in %s', apiVersion => {
    const types = read(`generated/microsoftgraph/microsoft.graph/${apiVersion}/1.0.0/types.json`)
    const resource = types.find((type: { $type: string; name: string }) =>
      type.$type === 'ResourceType' && type.name === `Microsoft.Graph/applications/federatedIdentityCredentials@${apiVersion}`)
    expect(resource.flags).toBe(0)
    const body = types[Number(resource.body.$ref.split('/')[1])]
    expect(body.properties.name.flags).toBe(17)
    expect(body.properties).not.toHaveProperty('parent')
    expect(body.properties).not.toHaveProperty('uniqueName')
  })
})
