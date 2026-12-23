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

describe('public beta/1.0.0 previousVersions fully qualified identity', () => {
  it('requires only the fully qualified version and removes the unsupported parent', () => {
    const body = additions.definitions[definitionName].allOf[1]
    expect(body.required).toEqual(['version'])
    expect(body.properties).not.toHaveProperty('name')
    expect(body.properties).not.toHaveProperty('parent')
    expect(body.properties).not.toHaveProperty('policyDefinitionUniqueName')
    expect(additions.definitions).not.toHaveProperty('microsoft.graph.resourcePolicyDefinitionParent')
    expect(body.properties.version).toMatchObject({
      type: 'string', readOnly: true, 'x-ms-graph-key': true, 'x-constant-key': true,
    })
    const merged = mergeSwaggerAdditions({ definitions: {}, paths: {} }, additions)
    for (const snapshotPath of snapshots) {
      expect(read(snapshotPath).definitions[definitionName]).toEqual(
        (merged.definitions as Record<string, unknown>)[definitionName],
      )
      expect(read(snapshotPath).definitions).not.toHaveProperty('microsoft.graph.resourcePolicyDefinitionParent')
    }
  })

  it.each(['synthetic-policy/1.0.0', 'policy_2/1.2.3-preview', "policy'quoted/1.0.0"])(
    'accepts the full identifier %s in the authored schema',
    version => expect(version).toMatch(new RegExp(additions.definitions[definitionName].allOf[1].properties.version.pattern)),
  )

  it.each(['1.0.0', '', '/1.0.0', 'synthetic-policy/', 'synthetic-policy/1.0.0/extra', 'policy\\name/1.0.0', 'policy/1.0.0?query', 'policy/1.0.0#fragment', 'policy name/1.0.0'])(
    'rejects the malformed identifier %s in the authored schema',
    version => expect(version).not.toMatch(new RegExp(additions.definitions[definitionName].allOf[1].properties.version.pattern)),
  )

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
    'generates only the full version identity and read-only outputs for %s',
    parent => {
      const types = read('generated/microsoftgraph/microsoft.graph/beta/1.0.0/types.json')
      const resolve = (ref: { $ref: string }) => types[Number(ref.$ref.split('/')[1])]
      const resource = types.find((type: { $type: string; name: string }) =>
        type.$type === 'ResourceType' && type.name === `Microsoft.Graph/${parent}/previousVersions@beta`)
      expect(resource.flags).toBe(1)
      const body = resolve(resource.body)
      expect(Object.keys(body.properties).sort()).toEqual([
        'type', 'apiVersion', 'version', 'policy', 'paramsSchema', 'lastModifiedDateTime', 'id',
      ].sort())
      expect(body.properties.version.flags).toBe(25)
      expect(resolve(body.properties.version.type)).toMatchObject({
        $type: 'StringType',
        pattern: additions.definitions[definitionName].allOf[1].properties.version.pattern,
      })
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
