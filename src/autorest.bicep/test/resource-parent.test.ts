// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

import { parseResourceParent } from '../src/resources';

describe('resource parent metadata', () => {
  const binding = {
    resourceType: 'Example/parents',
    identifierBindings: { parentIdentifier: 'uniqueName' },
    required: true,
  };

  it('requires explicit opt-in and preserves required versus additive relationships', () => {
    expect(parseResourceParent(undefined)).toBeUndefined();
    expect(parseResourceParent(binding)).toEqual(binding);
    expect(parseResourceParent({ ...binding, required: false })?.required).toBe(false);
  });

  it.each([
    null,
    [],
    'Example/parents',
    { ...binding, resourceType: undefined },
    { ...binding, required: undefined },
    { ...binding, identifierBindings: {} },
    { ...binding, identifierBindings: [] },
    { ...binding, identifierBindings: { parentIdentifier: 1 } },
    { ...binding, identifierBindings: { parent: 'uniqueName' } },
  ])('rejects invalid metadata rather than dropping the parent relationship: %p', value => {
    expect(() => parseResourceParent(value)).toThrow();
  });
});
