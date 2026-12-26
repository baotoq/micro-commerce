import { describe, expect, it } from 'vitest'
import { returnPath } from './returnPath'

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
