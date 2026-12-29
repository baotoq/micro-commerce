import { afterEach, describe, expect, it } from 'vitest'
import { returnHere, returnPath } from './returnPath'

describe('returnHere', () => {
  afterEach(() => window.history.replaceState({}, '', '/'))

  it.each([
    ['/orders/1', '/orders/1'],
    ['/?query=mug&page=2', '/?query=mug&page=2'],
    // Keycloak's answer to a sign-in that failed.
    ['/?error=access_denied&state=1', '/'],
  ])('leads from %s back to %s', (address, returnTo) => {
    window.history.replaceState({}, '', address)

    expect(returnHere()).toEqual({ returnTo })
  })
})

describe('returnPath', () => {
  it('accepts a path on this site', () => {
    expect(returnPath({ returnTo: '/products/1?a=b' })).toBe('/products/1?a=b')
  })

  it.each([undefined, null, {}, { returnTo: 1 }, { returnTo: 'https://evil.test' }, { returnTo: '//evil.test' }, { returnTo: '/\\evil.test' }])(
    'ignores %j',
    (state) => {
      expect(returnPath(state)).toBeUndefined()
    },
  )
})
