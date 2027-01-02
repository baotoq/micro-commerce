import { afterEach, describe, expect, it } from 'vitest'
import { WebStorageStateStore } from 'oidc-client-ts'
import { dropUsedAnswer, returnHere, returnPath } from './returnPath'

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

describe('dropUsedAnswer', () => {
  const requests = new WebStorageStateStore({ store: window.localStorage })
  afterEach(() => {
    window.localStorage.clear()
    window.history.replaceState({}, '', '/')
  })

  it.each([
    ['an answer that a sign-in waits for', '/?code=1&state=waiting', '/?code=1&state=waiting'],
    ['an answer that was used before', '/?code=2&state=used', '/'],
    ['a refusal that was used before', '/?error=access_denied&state=used', '/'],
    ['an address without an answer', '/?query=mug&state=used', '/?query=mug&state=used'],
  ])('handles %s', async (_, address, expected) => {
    await requests.set('waiting', '{}')
    window.history.replaceState({}, '', address)

    await dropUsedAnswer(requests)

    expect(window.location.pathname + window.location.search).toBe(expected)
  })
})

describe('returnPath', () => {
  it('accepts a path on this site', () => {
    expect(returnPath({ returnTo: '/products/1?a=b' })).toBe('/products/1?a=b')
  })

  it.each([
    undefined,
    null,
    {},
    { returnTo: 1 },
    { returnTo: 'https://evil.test' },
    { returnTo: '//evil.test' },
    { returnTo: '/\\evil.test' },
  ])('ignores %j', (state) => {
    expect(returnPath(state)).toBeUndefined()
  })
})
