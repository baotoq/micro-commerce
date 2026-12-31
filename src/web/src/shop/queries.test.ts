import { afterEach, expect, it, vi } from 'vitest'
import { QueryClient } from '@tanstack/react-query'
import { productsQuery, type ProductFilter } from './queries'

const fetched = vi.fn<typeof fetch>(() => Promise.resolve(Response.json({ items: [], page: 1, pageSize: 20, totalCount: 0 })))

/** The Visitor-Id that a list asks with. */
async function visitorOf(filter: ProductFilter) {
  vi.stubGlobal('fetch', fetched)
  await new QueryClient().query(productsQuery(filter, 1))
  return new Headers(fetched.mock.lastCall?.[1]?.headers).get('Visitor-Id')
}

afterEach(() => {
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

it('searches as the same visitor each time, and as another one in another browser', async () => {
  const visitor = await visitorOf({ query: 'mug' })
  expect(visitor).toMatch(/^[\da-f-]{36}$/)
  expect(await visitorOf({ query: 'bowl' })).toBe(visitor)

  localStorage.clear()
  expect(await visitorOf({ query: 'mug' })).not.toBe(visitor)
})

it('says nothing about the visitor when nothing is searched', async () => {
  expect(await visitorOf({ categoryId: 'c1' })).toBeNull()
  expect(localStorage.getItem('visitor')).toBeNull()
})

it('also searches when the browser keeps nothing', async () => {
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
    throw new DOMException('Denied', 'SecurityError')
  })
  expect(await visitorOf({ query: 'mug' })).toBe('nobody')
})
